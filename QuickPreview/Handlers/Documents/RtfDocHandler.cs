using QuickPreview.Services;
using System.IO;
using System.Text;
using System.Windows.Documents;

namespace QuickPreview.Handlers.Documents;

public class RtfDocHandler : IDocumentHandler
{
    public async Task<DocumentContent> PrepareAsync(string filePath)
    {
        // FlowDocument requires STA; dispatch to the UI thread.
        string html = await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                var doc = new FlowDocument();
                using var fs = File.OpenRead(filePath);
                var range = new TextRange(doc.ContentStart, doc.ContentEnd);
                range.Load(fs, System.Windows.DataFormats.Rtf);
                return BuildHtml(range.Text);
            }
            catch
            {
                try
                {
                    string raw = File.ReadAllText(filePath, new UTF8Encoding(false));
                    return BuildHtml(raw);
                }
                catch (Exception ex2)
                {
                    return HtmlBuilder.Error(L.T($"No se pudo leer el archivo RTF.\n{ex2.Message}", $"Could not read the RTF file.\n{ex2.Message}"));
                }
            }
        });

        return new DocumentContent(html, null);
    }

    private static string BuildHtml(string text)
    {
        string encoded = HtmlBuilder.Encode(text);
        string body = $"<pre class='rtf'>{encoded}</pre>";
        string css = """
            .rtf {
                font-family: 'Segoe UI', system-ui, sans-serif;
                font-size: 14px;
                white-space: pre-wrap;
                word-break: break-word;
                line-height: 1.7;
                color: #d4d4d4;
                margin: 0;
                padding: 0;
            }
            """;
        return HtmlBuilder.Wrap(body, css);
    }
}
