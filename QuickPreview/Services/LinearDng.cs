namespace QuickPreview.Services;

// Builds a viewable picture from a linear DNG stored as JPEG XL tiles (Topaz,
// Lightroom Enhance...). The pixels are camera-space raw values, so their colours
// are matched against the small rendered thumbnail the file also carries.
public static class LinearDng
{
    public sealed record Tiles(int Width, int Height, int TileWidth, int TileHeight, long[] Offsets, long[] Lengths);

    // A decoded tile: 16-bit RGB, three values per pixel.
    public sealed record Pixels(int Width, int Height, ushort[] Rgb);

    public sealed record Picture(int Width, int Height, ushort[] Rgb);

    // Decodes every tile and box-averages the result so its long side fits maxSide.
    public static Picture Assemble(Tiles t, Func<long, long, byte[]> read, Func<byte[], Pixels> decode, int maxSide = 4096)
    {
        int step = Math.Max(1, (Math.Max(t.Width, t.Height) + maxSide - 1) / maxSide);
        int width = t.Width / step, height = t.Height / step;
        int across = (t.Width + t.TileWidth - 1) / t.TileWidth;
        var sum = new int[width * height * 3];
        var count = new ushort[width * height];
        var gate = new object();

        Parallel.For(0, t.Offsets.Length, i =>
        {
            byte[] data;
            lock (gate) data = read(t.Offsets[i], t.Lengths[i]);
            var tile = decode(data);
            int left = i % across * t.TileWidth, top = i / across * t.TileHeight;

            lock (gate)
                for (int y = 0; y < tile.Height && top + y < height * step; y++)
                    for (int x = 0; x < tile.Width && left + x < width * step; x++)
                    {
                        int o = (top + y) / step * width + (left + x) / step;
                        count[o]++;
                        for (int c = 0; c < 3; c++) sum[o * 3 + c] += tile.Rgb[(y * tile.Width + x) * 3 + c];
                    }
        });

        var rgb = new ushort[sum.Length];
        for (int i = 0; i < sum.Length; i++) rgb[i] = (ushort)(sum[i] / Math.Max(1, (int)count[i / 3]));
        return new Picture(width, height, rgb);
    }

    // Returns BGRA. reference is the thumbnail as BGRA, showing the same frame.
    public static byte[] Match(Picture p, byte[] reference, int refWidth, int refHeight)
    {
        const int Levels = 4096;
        static int Level(double v) => (int)(Math.Sqrt(v / 65535.0) * (Levels - 1));   // more steps in the shadows

        // The picture reduced to the thumbnail's size.
        int n = refWidth * refHeight;
        var small = new double[n * 3];
        var hits = new int[n];
        for (int y = 0; y < p.Height; y++)
            for (int x = 0; x < p.Width; x++)
            {
                int o = y * refHeight / p.Height * refWidth + x * refWidth / p.Width;
                hits[o]++;
                for (int c = 0; c < 3; c++) small[o * 3 + c] += p.Rgb[(y * p.Width + x) * 3 + c];
            }

        // One rising tone curve per channel: raw level -> thumbnail value.
        var curves = new double[3][];
        for (int c = 0; c < 3; c++)
        {
            var total = new double[Levels];
            var weight = new double[Levels];
            for (int i = 0; i < n; i++)
            {
                if (hits[i] == 0) continue;
                int level = Level(small[i * 3 + c] / hits[i]);
                total[level] += reference[i * 4 + 2 - c];
                weight[level]++;
            }
            curves[c] = Rising(total, weight);
        }

        // A second-order colour correction (least squares) restores the mixing between
        // channels, which per-channel curves cannot.
        var normal = new double[Terms, Terms + 3];
        var v = new double[Terms];
        for (int i = 0; i < n; i++)
        {
            if (hits[i] == 0) continue;
            double r = curves[0][Level(small[i * 3] / hits[i])], g = curves[1][Level(small[i * 3 + 1] / hits[i])],
                   b = curves[2][Level(small[i * 3 + 2] / hits[i])];
            Expand(r, g, b, v);
            for (int row = 0; row < Terms; row++)
            {
                for (int k = 0; k < Terms; k++) normal[row, k] += v[row] * v[k];
                for (int c = 0; c < 3; c++) normal[row, Terms + c] += v[row] * reference[i * 4 + 2 - c];
            }
        }
        var m = Solve(normal);

        var bgra = new byte[p.Width * p.Height * 4];
        Parallel.For(0, p.Height, y =>
        {
            Span<double> t = stackalloc double[Terms];
            for (int x = 0; x < p.Width; x++)
            {
                int i = (y * p.Width + x) * 3, o = (y * p.Width + x) * 4;
                Expand(curves[0][Level(p.Rgb[i])], curves[1][Level(p.Rgb[i + 1])], curves[2][Level(p.Rgb[i + 2])], t);
                for (int c = 0; c < 3; c++)
                {
                    double value = 0;
                    for (int k = 0; k < Terms; k++) value += m[k, c] * t[k];
                    bgra[o + 2 - c] = (byte)Math.Clamp(value + 0.5, 0, 255);
                }
                bgra[o + 3] = 255;
            }
        });
        return bgra;
    }

    private const int Terms = 10;

    private static void Expand(double r, double g, double b, Span<double> t)
    {
        r /= 255; g /= 255; b /= 255;
        t[0] = 1; t[1] = r; t[2] = g; t[3] = b;
        t[4] = r * r; t[5] = g * g; t[6] = b * b;
        t[7] = r * g; t[8] = r * b; t[9] = g * b;
    }

    // Weighted isotonic regression, then gaps filled by interpolation.
    private static double[] Rising(double[] total, double[] weight)
    {
        var blocks = new List<(double Sum, double Weight, int First, int Last)>();
        for (int i = 0; i < total.Length; i++)
        {
            if (weight[i] == 0) continue;
            var block = (Sum: total[i], Weight: weight[i], First: i, Last: i);
            while (blocks.Count > 0 && blocks[^1].Sum / blocks[^1].Weight >= block.Sum / block.Weight)
            {
                var previous = blocks[^1];
                blocks.RemoveAt(blocks.Count - 1);
                block = (previous.Sum + block.Sum, previous.Weight + block.Weight, previous.First, block.Last);
            }
            blocks.Add(block);
        }

        var points = blocks.Select(b => (X: (b.First + b.Last) / 2.0, Y: b.Sum / b.Weight)).ToList();
        if (points.Count == 0 || points[0].X > 0) points.Insert(0, (0, 0));
        var curve = new double[total.Length];
        for (int i = 0, k = 0; i < curve.Length; i++)
        {
            while (k + 1 < points.Count && points[k + 1].X <= i) k++;
            if (k + 1 == points.Count) curve[i] = points[k].Y;
            else curve[i] = points[k].Y + (points[k + 1].Y - points[k].Y) * (i - points[k].X) / (points[k + 1].X - points[k].X);
        }
        return curve;
    }

    // Gauss-Jordan on [A | B]; the tiny ridge keeps flat pictures solvable.
    private static double[,] Solve(double[,] a)
    {
        for (int i = 0; i < Terms; i++) a[i, i] += 1e-4;
        for (int col = 0; col < Terms; col++)
        {
            double pivot = a[col, col];
            for (int k = 0; k < Terms + 3; k++) a[col, k] /= pivot;
            for (int row = 0; row < Terms; row++)
            {
                if (row == col) continue;
                double f = a[row, col];
                for (int k = 0; k < Terms + 3; k++) a[row, k] -= f * a[col, k];
            }
        }
        var x = new double[Terms, 3];
        for (int r = 0; r < Terms; r++)
            for (int c = 0; c < 3; c++) x[r, c] = a[r, Terms + c];
        return x;
    }
}
