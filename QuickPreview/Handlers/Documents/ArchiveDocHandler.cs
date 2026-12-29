using QuickPreview.Services;
using SharpCompress.Archives;
using SharpCompress.Readers;
using System.IO;
using System.Text;

namespace QuickPreview.Handlers.Documents;

public class ArchiveDocHandler : IDocumentHandler
{
    public Task<DocumentContent> PrepareAsync(string filePath) => Task.Run(() =>
    {
        try
        {
            using var fs = File.OpenRead(filePath);
            using var archive = ArchiveFactory.OpenArchive(fs, new ReaderOptions { LookForHeader = true });

            string formatName = archive.Type.ToString().ToUpperInvariant();

            var entries = archive.Entries
                .OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
                .ToList();

            long totalUncompressed = entries.Where(e => !e.IsDirectory).Sum(e => e.Size);
            long totalCompressed   = entries.Where(e => !e.IsDirectory).Sum(e => e.CompressedSize);
            int fileCount = entries.Count(e => !e.IsDirectory);

            var sb = new StringBuilder();
            sb.Append($"<p class='info'>{formatName}  ·  {fileCount} {L.T("archivo", "file")}{(fileCount != 1 ? "s" : "")}");
            if (totalUncompressed > 0)
                sb.Append(L.T($"  ·  {Fmt(totalUncompressed)} sin comprimir  ·  {Fmt(totalCompressed)} comprimido", $"  ·  {Fmt(totalUncompressed)} uncompressed  ·  {Fmt(totalCompressed)} compressed"));
            sb.Append("</p>");

            sb.Append(L.T("<table><tr><th>Nombre</th><th>Tamaño</th><th>Modificado</th></tr>", "<table><tr><th>Name</th><th>Size</th><th>Modified</th></tr>"));
            foreach (var e in entries)
            {
                bool isDir = e.IsDirectory;
                string icon = isDir ? "📁" : FileIcon(e.Key ?? "");
                string name = HtmlBuilder.Encode(e.Key ?? "");
                string size = isDir ? "" : Fmt(e.Size);
                string date = e.LastModifiedTime.HasValue
                    ? e.LastModifiedTime.Value.ToString("dd/MM/yyyy  HH:mm")
                    : "";
                sb.Append($"<tr><td class='n'>{icon} {name}</td><td class='r'>{size}</td><td class='r'>{date}</td></tr>");
            }
            sb.Append("</table>");

            string css = """
                .info { color:#666; font-size:11px; margin-bottom:14px; font-family:Consolas; }
                table { width:100%; border-collapse:collapse; font-size:12px; }
                th { background:#252525; color:#aaa; text-align:left; padding:6px 10px; border-bottom:1px solid #333; position:sticky; top:0; }
                td { padding:4px 10px; border-bottom:1px solid #222; }
                .n { color:#d4d4d4; font-family:Consolas; }
                .r { text-align:right; color:#666; font-family:Consolas; white-space:nowrap; }
                tr:hover td { background:#252525; }
                """;

            return new DocumentContent(HtmlBuilder.Wrap(sb.ToString(), css), null);
        }
        catch (Exception ex)
        {
            return new DocumentContent(
                HtmlBuilder.Error(L.T($"No se pudo abrir el archivo.\n{ex.Message}", $"Could not open the file.\n{ex.Message}")), null);
        }
    });

    private static string Fmt(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):F1} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):F1} GB"
    };

    private static string FileIcon(string name)
    {
        string ext = Path.GetExtension(name).ToLowerInvariant();
        return ext switch
        {
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".svg" => "🖼",
            ".mp4" or ".mov" or ".avi" or ".mkv" or ".wmv" => "🎬",
            ".mp3" or ".wav" or ".flac" or ".aac" or ".m4a" => "🎵",
            ".pdf" => "📄",
            ".docx" or ".doc" => "📝",
            ".xlsx" or ".xls" => "📊",
            ".pptx" or ".ppt" => "📋",
            ".zip" or ".7z" or ".rar" or ".tar" or ".gz" => "📦",
            ".exe" or ".msi" => "⚙",
            ".txt" or ".md" or ".log" => "📃",
            _ => "📄"
        };
    }
}
