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

            return new ZoomView(source);
        }
        catch (Exception ex) when (ex is NotSupportedException || IsRaw(filePath))
        {
            return NoCodecPanel(filePath);
        }
        catch (Exception ex)
        {
            return MakeText($"No se pudo cargar la imagen.\n\n{ex.Message}",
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
        BitmapSource? embedded = LoadEmbedded(stream);
        if (embedded != null && Math.Max(embedded.PixelWidth, embedded.PixelHeight) >= 1500) return embedded;

        try
        {
            stream.Position = 0;
            BitmapSource decoded = Decode(stream);
            return embedded == null || decoded.PixelWidth * (long)decoded.PixelHeight
                > embedded.PixelWidth * (long)embedded.PixelHeight ? decoded : embedded;
        }
        catch when (embedded != null) { return embedded; }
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

    private static BitmapSource? LoadEmbedded(Stream stream)
    {
        try
        {
            if (RawPreview.Read(stream) is not { } preview) return null;
            using var jpeg = new MemoryStream(preview.Jpeg);
            var frame = BitmapDecoder.Create(jpeg, BitmapCreateOptions.IgnoreColorProfile,
                                             BitmapCacheOption.OnLoad).Frames[0];
            frame.Freeze();
            return Rotate(frame, preview.Orientation);
        }
        catch { return null; }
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

        string hint = ext switch
        {
            "HEIC" or "HEIF" =>
                "Instala  \"HEIF Image Extensions\"  desde Microsoft Store\n" +
                "(busca 'heif image extensions microsoft')",
            "ARW" or "SRF" or "SR2" =>
                "Sony RAW → instala  \"Microsoft Raw Image Extension\"  (Microsoft Store)\n" +
                "o el codec oficial de Sony.",
            "CR2" or "CR3" or "CRW" =>
                "Canon RAW → instala el  \"Canon RAW Codec\"  desde support.canon.com\n" +
                "o  \"Microsoft Raw Image Extension\"  (Microsoft Store).",
            "NEF" or "NRW" =>
                "Nikon RAW → instala el  \"Nikon Codec\"  desde downloadcenter.nikonimglib.com\n" +
                "o  \"Microsoft Raw Image Extension\"  (Microsoft Store).",
            _ =>
                "Instala  \"Microsoft Raw Image Extension\"  desde Microsoft Store\n" +
                "para obtener soporte de la mayoría de formatos RAW."
        };

        return MakeText(
            $"Codec no instalado para .{ext}\n\n{hint}",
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
