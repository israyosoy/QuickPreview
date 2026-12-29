using QuickPreview.Services;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using System.IO;

namespace QuickPreview.Handlers.Documents;

public class MarkdownDocHandler : IDocumentHandler
{
    private static readonly MarkdownPipeline _pipeline = new MarkdownPipelineBuilder()
        .UseAutoLinks()
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
        .UsePipeTables()
        .UseGridTables()
        .UseTaskLists()
        .UseEmphasisExtras()
        .UseGenericAttributes()
        .UseSoftlineBreakAsHardlineBreak()
        .Build();

    public Task<DocumentContent> PrepareAsync(string filePath) => Task.Run(() =>
    {
        try
        {
            using var sr = new StreamReader(filePath, detectEncodingFromByteOrderMarks: true);
            string markdown = sr.ReadToEnd();
            string html = Markdown.ToHtml(markdown, _pipeline);

            string css = """
                body { max-width: 860px; margin: 0 auto; }
                h1, h2 { border-bottom: 1px solid #333; padding-bottom: 0.3em; }
                h1 { font-size: 1.8em; color: #f0f0f0; margin-top: 0.8em; }
                h2 { font-size: 1.4em; color: #e0e0e0; }
                h3, h4, h5, h6 { color: #d0d0d0; }
                code {
                    background: #2d2d2d; color: #ce9178;
                    padding: 2px 5px; border-radius: 3px;
                    font-family: 'Cascadia Code', Consolas, monospace; font-size: 0.88em;
                }
                pre {
                    background: #1a1a1a; border: 1px solid #2e2e2e; border-radius: 6px;
                    padding: 16px; overflow-x: auto; margin: 1em 0;
                }
                pre > code { background: none; color: #d4d4d4; padding: 0; font-size: 0.9em; }
                blockquote {
                    border-left: 3px solid #555; margin: 1em 0;
                    padding: 4px 16px; color: #999;
                }
                table { border-collapse: collapse; width: 100%; margin: 1em 0; font-size: 13px; }
                th { background: #252525; color: #bbb; padding: 7px 12px; border: 1px solid #444; }
                td { padding: 6px 12px; border: 1px solid #333; }
                tr:nth-child(even) { background: #1a1a1a; }
                img { max-width: 100%; border-radius: 4px; }
                hr { border: none; border-top: 1px solid #444; margin: 1.5em 0; }
                ul, ol { padding-left: 1.5em; }
                li { margin: 0.2em 0; }
                input[type='checkbox'] { margin-right: 0.4em; accent-color: #4c90f3; }
                a { color: #6ab0f5; pointer-events: none; cursor: default; }
                """;

            return new DocumentContent(HtmlBuilder.Wrap(html, css), null);
        }
        catch (Exception ex)
        {
            return new DocumentContent(
                HtmlBuilder.Error(L.T($"No se pudo procesar el archivo Markdown.\n{ex.Message}", $"Could not process the Markdown file.\n{ex.Message}")), null);
        }
    });
}
