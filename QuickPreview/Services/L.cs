using System.Globalization;
using System.IO;

namespace QuickPreview.Services;

// Spanish / English. "Auto" follows the Windows display language.
public static class L
{
    public enum Choice { Auto, Es, En }

    private static readonly string Windows = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    private static string SettingPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "QuickPreview", "language.txt");

    public static Choice Selected { get; private set; } = Load();

    public static bool Spanish => Selected == Choice.Es || (Selected == Choice.Auto && Windows == "es");

    public static string T(string es, string en) => Spanish ? es : en;

    public static event Action? Changed;

    public static void Select(Choice choice)
    {
        if (choice == Selected) return;
        Selected = choice;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingPath)!);
            File.WriteAllText(SettingPath, choice.ToString());
        }
        catch { }   // the choice still applies until the app exits
        Changed?.Invoke();
    }

    private static Choice Load()
    {
        try { return Enum.TryParse(File.ReadAllText(SettingPath), out Choice saved) ? saved : Choice.Auto; }
        catch { return Choice.Auto; }
    }
}
