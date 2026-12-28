using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Windows.ApplicationModel;

namespace QuickPreview.Services;

// Store (MSIX) installs must use a StartupTask declared in the manifest: a .lnk
// pointing into WindowsApps does not start the app. The ZIP version keeps the .lnk.
public static class AutoStart
{
    private const string TaskId = "QuickPreviewStartup";   // same id as AppxManifest.xml

    private static string LinkPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), "QuickPreview.lnk");

    public static bool IsPackaged
    {
        get
        {
            int length = 0;
            return GetCurrentPackageFullName(ref length, null) != 15700;   // APPMODEL_ERROR_NO_PACKAGE
        }
    }

    public static async Task<bool> IsEnabledAsync()
    {
        try
        {
            if (IsPackaged)
            {
                var state = (await StartupTask.GetAsync(TaskId)).State;
                // Carry over the old shortcut-based choice once.
                if (File.Exists(LinkPath))
                {
                    bool on = await SetAsync(true, openSettings: false);
                    File.Delete(LinkPath);
                    return on;
                }
                return state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
            }

            if (!File.Exists(LinkPath)) return false;
            RepairLink();
            return true;
        }
        catch (Exception ex)
        {
            ErrorLog.Write("AutoStart", ex);
            return false;
        }
    }

    // Returns the state that actually resulted.
    public static async Task<bool> SetAsync(bool enabled, bool openSettings = true)
    {
        try
        {
            if (!IsPackaged)
            {
                if (enabled) WriteLink();
                else File.Delete(LinkPath);
                return File.Exists(LinkPath);
            }

            var task = await StartupTask.GetAsync(TaskId);
            if (!enabled)
            {
                task.Disable();
                return false;
            }

            var state = await task.RequestEnableAsync();
            // Once the user turns it off in Windows, only Windows can turn it back on.
            if (state == StartupTaskState.DisabledByUser && openSettings)
                Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
            return state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
        }
        catch (Exception ex)
        {
            ErrorLog.Write("AutoStart", ex);
            return false;
        }
    }

    private static dynamic Shortcut()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        return shell.CreateShortcut(LinkPath);
    }

    private static void WriteLink()
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;
        dynamic link = Shortcut();
        link.TargetPath = exe;
        link.WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty;
        link.Description = "QuickPreview — Instant File Preview";
        link.Save();
    }

    // The folder of a ZIP copy may have been moved or deleted since.
    private static void RepairLink()
    {
        string target = (string)Shortcut().TargetPath;
        if (!File.Exists(target)) WriteLink();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int length, System.Text.StringBuilder? name);
}
