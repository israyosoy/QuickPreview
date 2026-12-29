using QuickPreview.Services;
using LruBitmapCache = QuickPreview.Services.BitmapCache;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfColor = System.Windows.Media.Color;
using WpfFontFamily = System.Windows.Media.FontFamily;

namespace QuickPreview.Handlers;

public class ImageHandler : IPreviewHandler
{
    public async Task<UIElement> CreatePreviewAsync(string filePath)
    {
        try
        {
            BitmapSource source = await Task.Run(() => LoadBitmapCached(filePath));

            var view = new ZoomView(source);
            if (_notes.TryGetValue(source, out var note))
            {
                var text = MakeText(note, WpfColor.FromRgb(230, 200, 90));
                text.VerticalAlignment = VerticalAlignment.Bottom;
                text.Margin = new Thickness(8);
                view.Children.Add(text);
            }
            return view;
        }
        catch (Exception ex) when (ex is NotSupportedException || IsRaw(filePath))
        {
            return NoCodecPanel(filePath);
        }
        catch (Exception ex)
        {
            return MakeText(L.T($"No se pudo cargar la imagen.\n\n{ex.Message}", $"Could not load the image.\n\n{ex.Message}"),
                WpfColor.FromRgb(180, 80, 80));
        }
    }

    // Public so App.xaml.cs can warm the cache for adjacent files
    public static BitmapSource LoadBitmapCached(string filePath)
    {
        var cached = LruBitmapCache.Instance.Get(filePath);
        if (cached != null) return cached;

        var bitmap = LoadBitmap(filePath);
        LruBitmapCache.Instance.Put(filePath, bitmap);
        return bitmap;
    }

    // Pictures shown from a reduced copy still report their real size.
    private static readonly ConditionalWeakTable<BitmapSource, Tuple<int, int>> _originalSizes = new();

    // Explains why only a small picture is being shown.
    private static readonly ConditionalWeakTable<BitmapSource, string> _notes = new();

    public static (int Width, int Height) OriginalSize(BitmapSource source) =>
        _originalSizes.TryGetValue(source, out var size)
            ? (size.Item1, size.Item2)
            : (source.PixelWidth, source.PixelHeight);

    private static readonly HashSet<string> _rawExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dng", ".raw", ".arw", ".srf", ".sr2", ".cr2", ".cr3", ".crw", ".nef", ".nrw", ".orf", ".rw2", ".raf", ".pef", ".srw"
    };

    private static bool IsRaw(string filePath) => _rawExtensions.Contains(Path.GetExtension(filePath));

    private static BitmapSource LoadBitmap(string filePath)
    {
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext is ".psd" or ".psb") return LoadPsd(stream);
        if (!IsRaw(filePath)) return Decode(stream);

        // RAW: the JPEG inside the file is fast and needs no codec. If it is missing
        // or only a small one, ask Windows too and keep whichever is larger.
        var report = new List<string>();
        var linear = new List<LinearDng.Tiles>();
        BitmapSource? embedded = LoadEmbedded(stream, report, linear);
        string? note = null;
        if (embedded != null && linear.Count > 0)
        {
            try { return LoadLinear(stream, linear[0], embedded); }
            catch (Exception ex)
            {
                report.Add($"JPEG XL: {(ex as AggregateException)?.InnerException?.Message ?? ex.Message}");
                note = L.T("Solo se ve la miniatura. Para ver este DNG instala \"JPEG XL Image Extension\" desde Microsoft Store y reinicia QuickPreview.",
                           "Thumbnail only. To view this DNG install \"JPEG XL Image Extension\" from Microsoft Store and restart QuickPreview.");
            }
        }
        if (embedded != null && Math.Max(embedded.PixelWidth, embedded.PixelHeight) >= 1500) return embedded;

        BitmapSource? best = embedded;
        try
        {
            stream.Position = 0;
            BitmapSource decoded = Decode(stream);
            report.Add($"Windows: {decoded.PixelWidth}x{decoded.PixelHeight}");
            if (best == null || decoded.PixelWidth * (long)decoded.PixelHeight > best.PixelWidth * (long)best.PixelHeight)
                best = decoded;
        }
        catch (Exception ex) when (best != null) { report.Add($"Windows: {ex.Message}"); }

        // Only a thumbnail: record how the file is built, to be able to support it.
        if (Math.Max(best!.PixelWidth, best.PixelHeight) < 1000)
        {
            ErrorLog.Write("RAW", $"{Path.GetFileName(filePath)}\n" + string.Join("\n", report));
            if (note != null) _notes.AddOrUpdate(best, note);
        }
        return best;
    }

    private static BitmapSource Decode(Stream stream)
    {
        var decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        frame.Freeze();
        return ApplyExifRotation(frame);
    }

    private static BitmapSource? LoadEmbedded(Stream stream, List<string> report, List<LinearDng.Tiles> linear)
    {
        try
        {
            if (RawPreview.Read(stream, report, linear) is not { } preview) return null;
            using var jpeg = new MemoryStream(preview.Jpeg);
            var frame = BitmapDecoder.Create(jpeg, BitmapCreateOptions.IgnoreColorProfile,
                                             BitmapCacheOption.OnLoad).Frames[0];
            frame.Freeze();
            var picture = Rotate(frame, preview.Orientation);
            _orientations.AddOrUpdate(picture, Tuple.Create((BitmapSource)frame, preview.Orientation));
            return picture;
        }
        catch { return null; }
    }

    // The unrotated thumbnail, needed to line it up with the raw data.
    private static readonly ConditionalWeakTable<BitmapSource, Tuple<BitmapSource, int>> _orientations = new();

    private static BitmapSource LoadLinear(Stream stream, LinearDng.Tiles tiles, BitmapSource embedded)
    {
        var (thumbnail, orientation) = _orientations.TryGetValue(embedded, out var stored)
            ? (stored.Item1, stored.Item2) : (embedded, 1);

        var picture = LinearDng.Assemble(tiles, (offset, length) =>
        {
            var data = new byte[length];
            stream.Position = offset;
            stream.ReadExactly(data);
            return data;
        }, DecodeTile);

        var converted = new FormatConvertedBitmap(thumbnail, PixelFormats.Bgra32, null, 0);
        var reference = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(reference, converted.PixelWidth * 4, 0);

        var bgra = LinearDng.Match(picture, reference, converted.PixelWidth, converted.PixelHeight);
        var bitmap = BitmapSource.Create(picture.Width, picture.Height, 96, 96, PixelFormats.Bgra32,
                                         null, bgra, picture.Width * 4);
        bitmap.Freeze();
        var result = Rotate(bitmap, orientation);
        bool sideways = orientation is 6 or 8;
        _originalSizes.Add(result, sideways ? Tuple.Create(tiles.Height, tiles.Width)
                                            : Tuple.Create(tiles.Width, tiles.Height));
        return result;
    }

    // Each tile is a complete JPEG XL image; Windows decodes it if the codec is installed.
    private static LinearDng.Pixels DecodeTile(byte[] data)
    {
        using var stream = new MemoryStream(data);
        var frame = BitmapDecoder.Create(stream,
            BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.OnLoad).Frames[0];
        var converted = new FormatConvertedBitmap(frame, PixelFormats.Rgb48, null, 0);
        var rgb = new ushort[converted.PixelWidth * converted.PixelHeight * 3];
        converted.CopyPixels(rgb, converted.PixelWidth * 6, 0);
        return new LinearDng.Pixels(converted.PixelWidth, converted.PixelHeight, rgb);
    }

    private static BitmapSource LoadPsd(Stream stream)
    {
        var psd = PsdReader.Read(stream);
        var bitmap = BitmapSource.Create(psd.Width, psd.Height, 96, 96, PixelFormats.Bgra32,
                                         null, psd.Bgra, psd.Width * 4);
        bitmap.Freeze();
        _originalSizes.Add(bitmap, Tuple.Create(psd.SourceWidth, psd.SourceHeight));
        return bitmap;
    }

    private static BitmapSource ApplyExifRotation(BitmapFrame frame) =>
        Rotate(frame, GetExifOrientation(frame.Metadata as BitmapMetadata));

    private static BitmapSource Rotate(BitmapSource frame, int orientation)
    {
        double angle = orientation switch
        {
            3 => 180,
            6 => 90,
            8 => 270,
            _ => 0
        };
        if (angle == 0) return frame;

        var rotated = new TransformedBitmap(frame, new RotateTransform(angle));
        rotated.Freeze();
        return rotated;
    }

    private static int GetExifOrientation(BitmapMetadata? meta)
    {
        if (meta == null) return 1;
        try
        {
            // JPEG stores orientation in /app1/ifd; TIFF/RAW stores it in /ifd
            if (meta.GetQuery("/app1/ifd/{ushort=274}") is ushort v1) return v1;
            if (meta.GetQuery("/ifd/{ushort=274}") is ushort v2) return v2;
        }
        catch { }
        return 1;
    }

    private static UIElement NoCodecPanel(string filePath)
    {
        string ext = Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant();

        string store = "\"Microsoft Raw Image Extension\"  (Microsoft Store)";
        string hint = ext switch
        {
            "HEIC" or "HEIF" => L.T("Instala  \"HEIF Image Extensions\"  desde Microsoft Store.",
                                    "Install  \"HEIF Image Extensions\"  from Microsoft Store."),
            "ARW" or "SRF" or "SR2" => L.T($"Sony RAW → instala  {store}\no el codec oficial de Sony.",
                                           $"Sony RAW → install  {store}\nor Sony's official codec."),
            "CR2" or "CR3" or "CRW" => L.T($"Canon RAW → instala el  \"Canon RAW Codec\"  desde support.canon.com\no  {store}.",
                                           $"Canon RAW → install  \"Canon RAW Codec\"  from support.canon.com\nor  {store}."),
            "NEF" or "NRW" => L.T($"Nikon RAW → instala el  \"Nikon Codec\"  desde downloadcenter.nikonimglib.com\no  {store}.",
                                  $"Nikon RAW → install  \"Nikon Codec\"  from downloadcenter.nikonimglib.com\nor  {store}."),
            _ => L.T($"Instala  {store}\npara obtener soporte de la mayoría de formatos RAW.",
                     $"Install  {store}\nto support most RAW formats.")
        };

        return MakeText(
            L.T($"Codec no instalado para .{ext}\n\n{hint}", $"No codec installed for .{ext}\n\n{hint}"),
            WpfColor.FromRgb(160, 140, 60));
    }

    private static TextBlock MakeText(string text, WpfColor color) => new()
    {
        Text = text,
        Foreground = new SolidColorBrush(color),
        FontSize = 13,
        FontFamily = new WpfFontFamily("Segoe UI"),
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center,
        Margin = new Thickness(32),
        MaxWidth = 500,
        VerticalAlignment = VerticalAlignment.Center
    };
}
