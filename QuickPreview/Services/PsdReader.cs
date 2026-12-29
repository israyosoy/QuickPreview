using QuickPreview.Services;
using System.Buffers.Binary;
using System.IO;

namespace QuickPreview.Services;

// Reads the flattened image Photoshop stores at the end of a PSD/PSB ("Maximize
// Compatibility"). No layers are interpreted. RGB, grayscale and CMYK, 8/16 bit.
public static class PsdReader
{
    public sealed record Picture(int Width, int Height, byte[] Bgra, int SourceWidth, int SourceHeight);

    public static Picture Read(Stream s, int maxSide = 4096)
    {
        var head = Bytes(s, 26);
        if (head[0] != '8' || head[1] != 'B' || head[2] != 'P' || head[3] != 'S')
            throw new InvalidDataException(L.T("No es un archivo de Photoshop.", "Not a Photoshop file."));

        int version  = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(4));
        int channels = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(12));
        int height   = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(14));
        int width    = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(18));
        int depth    = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(22));
        int mode     = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(24));

        int colors = mode switch { 1 or 8 => 1, 3 => 3, 4 => 4, _ => 0 };   // gray/duotone, RGB, CMYK
        if (colors == 0 || depth is not (8 or 16) || channels < colors
            || width is < 1 or > 300_000 || height is < 1 or > 300_000)
            throw new InvalidDataException(L.T("Este tipo de PSD todavía no tiene vista previa.", "This kind of PSD has no preview yet."));

        Skip(s, UInt32(s));                                    // color mode data
        Skip(s, UInt32(s));                                    // image resources
        Skip(s, version == 2 ? Int64(s) : UInt32(s));          // layers and masks

        int compression = UInt16(s);
        if (compression > 1) throw new InvalidDataException(L.T("Compresión de PSD no compatible.", "Unsupported PSD compression."));

        long[]? rowLengths = null;
        if (compression == 1)
        {
            rowLengths = new long[(long)height * channels];
            for (int i = 0; i < rowLengths.Length; i++)
                rowLengths[i] = version == 2 ? UInt32(s) : UInt16(s);
        }

        // Large files are sampled down while reading so memory stays bounded.
        int step = Math.Max(1, (Math.Max(width, height) + maxSide - 1) / maxSide);
        int outW = (width + step - 1) / step, outH = (height + step - 1) / step;
        int rowBytes = width * (depth / 8);

        var planes = new byte[colors][];
        var row = new byte[rowBytes];
        for (int c = 0; c < colors; c++)
        {
            planes[c] = new byte[outW * outH];
            for (int y = 0; y < height; y++)
            {
                long packed = rowLengths?[(long)c * height + y] ?? rowBytes;
                if (y % step != 0) { Skip(s, packed); continue; }

                if (compression == 0) s.ReadExactly(row);
                else Unpack(Bytes(s, checked((int)packed)), row);

                int target = y / step * outW;
                for (int x = 0; x < outW; x++)
                    planes[c][target + x] = row[x * step * (depth / 8)];   // high byte when 16 bit
            }
        }

        var bgra = new byte[outW * outH * 4];
        for (int i = 0, o = 0; i < outW * outH; i++, o += 4)
        {
            byte r, g, b;
            if (colors == 3) (r, g, b) = (planes[0][i], planes[1][i], planes[2][i]);
            else if (colors == 1) r = g = b = planes[0][i];
            else
            {
                int k = planes[3][i];                          // CMYK is stored inverted
                (r, g, b) = ((byte)(planes[0][i] * k / 255), (byte)(planes[1][i] * k / 255), (byte)(planes[2][i] * k / 255));
            }
            bgra[o] = b; bgra[o + 1] = g; bgra[o + 2] = r; bgra[o + 3] = 255;
        }
        return new Picture(outW, outH, bgra, width, height);
    }

    // PackBits
    private static void Unpack(byte[] source, byte[] target)
    {
        int i = 0, o = 0;
        while (i < source.Length && o < target.Length)
        {
            int n = (sbyte)source[i++];
            if (n >= 0)
            {
                int count = Math.Min(n + 1, Math.Min(source.Length - i, target.Length - o));
                Array.Copy(source, i, target, o, count);
                i += n + 1; o += count;
            }
            else if (n != -128 && i < source.Length)
            {
                int count = Math.Min(1 - n, target.Length - o);
                Array.Fill(target, source[i++], o, count);
                o += count;
            }
        }
    }

    private static byte[] Bytes(Stream s, int count)
    {
        var buffer = new byte[count];
        s.ReadExactly(buffer);
        return buffer;
    }

    private static void Skip(Stream s, long count) => s.Seek(count, SeekOrigin.Current);
    private static int UInt16(Stream s) => BinaryPrimitives.ReadUInt16BigEndian(Bytes(s, 2));
    private static long UInt32(Stream s) => BinaryPrimitives.ReadUInt32BigEndian(Bytes(s, 4));
    private static long Int64(Stream s) => BinaryPrimitives.ReadInt64BigEndian(Bytes(s, 8));
}
