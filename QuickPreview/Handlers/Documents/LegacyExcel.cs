using QuickPreview.Services;
using ExcelDataReader;
using System.IO;
using System.Text;

namespace QuickPreview.Handlers.Documents;

// .xls (binary, pre-2007). ClosedXML cannot read it.
internal static class LegacyExcel
{
    private const int MaxRows = 500, MaxCols = 52;

    public static string ToHtml(string path)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = ExcelReaderFactory.CreateReader(stream);

        var body = new StringBuilder();
        do
        {
            body.Append($"<h3>{HtmlBuilder.Encode(reader.Name)}</h3><table>");
            int rows = 0;
            while (rows < MaxRows && reader.Read())
            {
                body.Append("<tr>");
                for (int c = 0; c < Math.Min(reader.FieldCount, MaxCols); c++)
                    body.Append($"<td>{HtmlBuilder.Encode(Convert.ToString(reader.GetValue(c)) ?? "")}</td>");
                body.Append("</tr>");
                rows++;
            }
            body.Append("</table>");
            if (reader.RowCount > MaxRows)
                body.Append(L.T($"<p>Mostrando {MaxRows} de {reader.RowCount} filas.</p>", $"<p>Showing {MaxRows} of {reader.RowCount} rows.</p>"));
        }
        while (reader.NextResult());

        const string css = """
            h3 { margin: 16px 0 8px; }
            table { border-collapse: collapse; font-size: 12px; }
            td { border: 1px solid #333; padding: 4px 12px; white-space: nowrap; }
            """;
        return HtmlBuilder.Wrap(body.ToString(), css);
    }
}
