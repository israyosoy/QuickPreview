namespace QuickPreview.Handlers.Documents;

// .doc and .ppt are the pre-2007 binary formats; the libraries we ship only read
// the XML ones. Say so instead of failing with a parser error.
public class LegacyOfficeDocHandler : IDocumentHandler
{
    public Task<DocumentContent> PrepareAsync(string filePath) => Task.FromResult(new DocumentContent(
        HtmlBuilder.Error("Formato de Office anterior a 2007: todavía no hay vista previa.\n" +
                          "Usa el botón ↗ para abrirlo con su aplicación."), null));
}
