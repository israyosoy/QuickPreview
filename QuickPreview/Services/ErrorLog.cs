using System.IO;

namespace QuickPreview.Services;

// Local-only log so a crash can be diagnosed afterwards. Never leaves the machine.
public static class ErrorLog
{
    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "QuickPreview", "error.log");

    public static void Write(string source, object? error)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 512 * 1024)
                File.Delete(FilePath);
            File.AppendAllText(FilePath, $"{DateTime.Now:s} [{source}] {error}{Environment.NewLine}");
        }
        catch { /* logging must never take the app down */ }
    }
}
