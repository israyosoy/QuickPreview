using System.IO;

namespace QuickPreview.Handlers.Documents;

// Adobe Illustrator: modern Illustrator saves with PDF compatibility enabled by default.
// Files that start with %PDF- can be rendered by WebView2's built-in PDF viewer
// after copying to a .pdf temp file (WebView2 uses extension to pick the renderer).
// Older .ai files without PDF compatibility fall back to the "unsupported" message.
public class AiDocHandler : IDocumentHandler
{
    private static readonly UnsupportedFormatDocHandler _unsupported = new();

    public async Task<DocumentContent> PrepareAsync(string filePath)
    {
        if (IsPdfCompatible(filePath))
        {
            string tmp = Path.Combine(Path.GetTempPath(),
                $"qp_{Path.GetFileNameWithoutExtension(filePath)}_{Guid.NewGuid():N}.pdf");
            try { File.Copy(filePath, tmp, overwrite: true); }
            catch { return await _unsupported.PrepareAsync(filePath); }

            return new DocumentContent(null, "file:///" + tmp.Replace('\\', '/'));
        }

        return await _unsupported.PrepareAsync(filePath);
    }

    private static bool IsPdfCompatible(string path)
    {
        try
        {
            Span<byte> buf = stackalloc byte[5];
            using var fs = File.OpenRead(path);
            return fs.Read(buf) == 5
                && buf[0] == '%' && buf[1] == 'P' && buf[2] == 'D'
                && buf[3] == 'F' && buf[4] == '-';
        }
        catch { return false; }
    }
}
