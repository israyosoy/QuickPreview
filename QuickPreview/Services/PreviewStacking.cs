using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace QuickPreview.Services;

// The preview floats above everything while the user is in Explorer (or in the
// preview itself) and steps behind as soon as another app is activated. It never
// takes the keyboard focus: a background process cannot raise a normal window
// above Explorer without stealing focus, but it can make it topmost.
public sealed class PreviewStacking : IDisposable
{
    private readonly Func<Window?> _current;
    private readonly WinEventProc _callback;   // kept alive for the unmanaged hook
    private IntPtr _hook;

    public PreviewStacking(Func<Window?> current)
    {
        _current = current;
        _callback = (_, _, hwnd, _, _, _, _) => Restack(hwnd);
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
                                IntPtr.Zero, _callback, 0, 0, WINEVENT_OUTOFCONTEXT);
    }

    // Call right after showing a preview.
    public void Raise(Window window) => Place(window, HWND_TOPMOST);

    private void Restack(IntPtr foreground)
    {
        var window = _current();
        if (window == null || foreground == IntPtr.Zero) return;

        GetWindowThreadProcessId(foreground, out uint pid);
        var cls = new StringBuilder(256);
        GetClassName(foreground, cls, cls.Capacity);

        if (pid == (uint)Environment.ProcessId || cls.ToString() is "CabinetWClass" or "Progman" or "WorkerW")
        {
            Place(window, HWND_TOPMOST);
        }
        else if ((GetWindowLong(foreground, GWL_EXSTYLE) & WS_EX_TOPMOST) == 0)
        {
            // Drop out of topmost, then go right behind the newly activated app.
            // Topmost windows (taskbar, screen snipping) are left alone.
            Place(window, HWND_NOTOPMOST);
            Place(window, foreground);
        }
    }

    private static void Place(Window window, IntPtr after)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
            SetWindowPos(hwnd, after, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public void Dispose()
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
    }

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);
    private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010;
    private const uint EVENT_SYSTEM_FOREGROUND = 3, WINEVENT_OUTOFCONTEXT = 0;
    private const int GWL_EXSTYLE = -20, WS_EX_TOPMOST = 0x8;

    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int index);
}
