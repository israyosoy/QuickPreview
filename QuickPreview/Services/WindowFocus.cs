using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace QuickPreview.Services;

// Windows does not let a background (tray) process take the foreground just by
// showing a window, so previews opened behind Explorer. This forces them up once
// without leaving them "always on top".
public static class WindowFocus
{
    public static void BringToFront(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        // Z-order: topmost then immediately not-topmost leaves it above everything else.
        SetWindowPos(hwnd, HWND_TOPMOST,   0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
        SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);

        // Keyboard focus: borrow the input queue of the current foreground thread.
        uint foreThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        uint thisThread = GetCurrentThreadId();
        bool attached = foreThread != 0 && foreThread != thisThread
                        && AttachThreadInput(thisThread, foreThread, true);
        try
        {
            SetForegroundWindow(hwnd);
            window.Activate();
        }
        finally
        {
            if (attached) AttachThreadInput(thisThread, foreThread, false);
        }
    }

    // True only if the OS foreground window belongs to this process. WPF's
    // Window.IsActive can stay true while another application has the keyboard.
    public static bool IsOurProcessForeground()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    public static void Restore(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
    }

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);
    private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_SHOWWINDOW = 0x0040;

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
