using System.IO;
using System.Text;

namespace QuickPreview.Handlers.Documents;

// BOM → that encoding; otherwise UTF-8 if the bytes are valid, else Windows-1252 (ANSI).
internal static class TextEncodingDetector
{
    public static StreamReader Open(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        var sample = new byte[64 * 1024];
        int read = stream.ReadAtLeast(sample, sample.Length, throwOnEndOfStream: false);
        stream.Position = 0;

        Encoding fallback = Encoding.UTF8;
        try
        {
            // flush:false tolerates a character cut in half at the end of the sample.
            var decoder = new UTF8Encoding(false, throwOnInvalidBytes: true).GetDecoder();
            decoder.GetCharCount(sample, 0, read, flush: false);
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            fallback = Encoding.GetEncoding(1252);
        }

        return new StreamReader(stream, fallback, detectEncodingFromByteOrderMarks: true);
    }
}
