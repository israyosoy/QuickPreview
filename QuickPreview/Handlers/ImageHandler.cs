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
        BitmapSource? embedded = LoadEmbedded(stream, report);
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
            ErrorLog.Write("RAW", $"{Path.GetFileName(filePath)}\n" + string.Join("\n", report));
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

    private static BitmapSource? LoadEmbedded(Stream stream, List<string> report)
    {
        try
        {
            if (RawPreview.Read(stream, report) is not { } preview) return null;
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
