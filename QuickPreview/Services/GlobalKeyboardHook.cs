using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace QuickPreview.Services;

public sealed class GlobalKeyboardHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int VK_SPACE = 0x20;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_LEFT = 0x25;
    private const int VK_UP = 0x26;
    private const int VK_RIGHT = 0x27;
    private const int VK_DOWN = 0x28;
    private const int VK_F = 0x46;
    private const string EXPLORER_CLASS = "CabinetWClass";

    public event Action? SpacePressed;
    public event Action? EscapePressed;
    public event Action? PrevFileRequested;
    public event Action? NextFileRequested;
    public event Action? FullscreenToggleRequested;

    public Func<bool>? IsPreviewOpen { get; set; }

    private readonly LowLevelKeyboardProc _proc;
    private IntPtr _hookId = IntPtr.Zero;
    private bool _spaceDown;

    public GlobalKeyboardHook()
    {
        _proc = HookCallback;
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int vkCode = Marshal.ReadInt32(lParam);
            bool isKeyDown = wParam == (IntPtr)WM_KEYDOWN;
            bool isKeyUp = wParam == (IntPtr)WM_KEYUP;

            bool isPreviewKey = vkCode is VK_ESCAPE or VK_LEFT or VK_UP or VK_RIGHT or VK_DOWN or VK_F;

            if (vkCode == VK_SPACE)
            {
                if (isKeyUp && _spaceDown)
                {
                    _spaceDown = false;
                    return (IntPtr)1;
                }
                if (_spaceDown)
                    return (IntPtr)1;
                if (isKeyDown && !HasModifier() && OwnsKeyboard())
                {
                    _spaceDown = true;
                    SpacePressed?.Invoke();
                    return (IntPtr)1;
                }
            }
            // Ctrl/Alt/Win shortcuts (Ctrl+F, Alt+←…) always pass through.
            // In Explorer the arrows move the selection and the preview follows it.
            else if (isPreviewKey && isKeyDown && IsPreviewOpen?.Invoke() == true
                     && !HasModifier() && OwnsKeyboard()
                     && (vkCode is VK_ESCAPE or VK_F || WindowFocus.IsOurProcessForeground()))
            {
                if (vkCode == VK_ESCAPE) EscapePressed?.Invoke();
                else if (vkCode == VK_F) FullscreenToggleRequested?.Invoke();
                else if (vkCode is VK_LEFT or VK_UP) PrevFileRequested?.Invoke();
                else NextFileRequested?.Invoke();
                return (IntPtr)1;
            }
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    // Explorer/Desktop (not while renaming or searching) or one of our own windows.
    public static bool IsExplorerActive() => IsForegroundWindowExplorer() && !IsTypingInTextBox();

    private static bool OwnsKeyboard() =>
        WindowFocus.IsOurProcessForeground()
        || (IsForegroundWindowExplorer() && !IsTypingInTextBox());

    private static bool HasModifier() =>
        IsDown(0x11) || IsDown(0x12) || IsDown(0x5B) || IsDown(0x5C);   // Ctrl, Alt, LWin, RWin

    private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private static bool IsForegroundWindowExplorer()
    {
        IntPtr hwnd = GetForegroundWindow();
        var cls = new StringBuilder(256);
        GetClassName(hwnd, cls, cls.Capacity);
        string c = cls.ToString();
        // CabinetWClass = normal Explorer folder window
        // Progman / WorkerW = Windows Desktop
        return c == EXPLORER_CLASS || c == "Progman" || c == "WorkerW";
    }

    private static bool IsTypingInTextBox()
    {
        IntPtr foregroundHwnd = GetForegroundWindow();
        uint threadId = GetWindowThreadProcessId(foregroundHwnd, out _);

        var gui = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(threadId, ref gui) || gui.hwndFocus == IntPtr.Zero)
            return false;

        var cls = new StringBuilder(256);
        GetClassName(gui.hwndFocus, cls, cls.Capacity);
        string focusClass = cls.ToString();
        return focusClass.Contains("Edit", StringComparison.OrdinalIgnoreCase)
            || focusClass.Contains("RichEdit", StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public System.Drawing.Rectangle rcCaret;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);
}
