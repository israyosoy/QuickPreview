using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace QuickPreview.Services;

// Asks the shell view itself (folder window, Windows 11 tab or Desktop) for the
// selection and for the items in the order the user currently sees them.
// Must be called from the UI (STA) thread.
public static class ExplorerFileDetector
{
    public sealed record Selection(IntPtr Window, string Path);

    public static Selection? GetSelection()
    {
        IntPtr hwnd = GetForegroundWindow();
        var paths = ReadView(hwnd, SVGIO_SELECTION);
        return paths.Count > 0 ? new Selection(hwnd, paths[0]) : null;
    }

    // Every item of the view, respecting the user's sort (name, date, size, type…).
    public static List<string> GetItemsInViewOrder(IntPtr hwnd) =>
        ReadView(hwnd, SVGIO_ALLVIEW | SVGIO_FLAG_VIEWORDER);

    private static List<string> ReadView(IntPtr hwnd, uint flags)
    {
        var result = new List<string>();
        try
        {
            var view = FindFolderView(hwnd);
            if (view == null) return result;

            var iid = typeof(IShellItemArray).GUID;
            if (view.Items(flags, ref iid, out object obj) != 0 || obj is not IShellItemArray items)
                return result;

            items.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                if (items.GetItemAt(i, out IShellItem item) != 0) continue;
                // Virtual items (This PC, inside a ZIP…) have no file system path.
                if (item.GetDisplayName(SIGDN_FILESYSPATH, out IntPtr name) != 0) continue;
                string? path = Marshal.PtrToStringUni(name);
                Marshal.FreeCoTaskMem(name);
                if (!string.IsNullOrEmpty(path)) result.Add(path);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write("ExplorerFileDetector", ex);
        }
        return result;
    }

    private static IFolderView? FindFolderView(IntPtr hwnd)
    {
        var cls = new StringBuilder(256);
        GetClassName(hwnd, cls, cls.Capacity);
        string name = cls.ToString();

        Type? type = Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"));
        if (type == null || Activator.CreateInstance(type) is not IShellWindows windows) return null;

        if (name is "Progman" or "WorkerW")
        {
            object loc = 0, root = Type.Missing;
            windows.FindWindowSW(ref loc, ref root, SWC_DESKTOP, out _, SWFO_NEEDDISPATCH, out object desktop);
            return ViewOf(desktop, out _);
        }

        if (name != "CabinetWClass") return null;

        // Windows 11 tabs share one top-level HWND; the first ShellTabWindowClass child is the active tab.
        IntPtr activeTab = FindWindowEx(hwnd, IntPtr.Zero, "ShellTabWindowClass", null);

        int count = windows.Count;
        for (int i = 0; i < count; i++)
        {
            try
            {
                object? window = windows.Item(i);
                if (window == null) continue;
                dynamic d = window;
                if (new IntPtr(Convert.ToInt64(d.HWND)) != hwnd) continue;

                var view = ViewOf(window, out IntPtr browserWindow);
                if (view != null && (activeTab == IntPtr.Zero || browserWindow == activeTab))
                    return view;
            }
            catch (COMException) { /* a window closing while we enumerate */ }
        }
        return null;
    }

    private static IFolderView? ViewOf(object window, out IntPtr browserWindow)
    {
        browserWindow = IntPtr.Zero;
        if (window is not IServiceProviderCom provider) return null;

        var service = SID_STopLevelBrowser;
        var iid = typeof(IShellBrowser).GUID;
        if (provider.QueryService(ref service, ref iid, out object obj) != 0 || obj is not IShellBrowser browser)
            return null;

        browser.GetWindow(out browserWindow);
        return browser.QueryActiveShellView(out object view) == 0 ? view as IFolderView : null;
    }

    // ── COM / P-Invoke ────────────────────────────────────────────────────────

    private const uint SVGIO_SELECTION = 1, SVGIO_ALLVIEW = 2, SVGIO_FLAG_VIEWORDER = 0x80000000;
    private const uint SIGDN_FILESYSPATH = 0x80058000;
    private const int SWC_DESKTOP = 8, SWFO_NEEDDISPATCH = 1;
    private static readonly Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");

    // Method order below mirrors the native vtables; unused slots are placeholders.
    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        int Count { get; }
        [return: MarshalAs(UnmanagedType.IDispatch)] object Item([In, MarshalAs(UnmanagedType.Struct)] object index);
        void _NewEnum();
        void Register();
        void RegisterPending();
        void Revoke();
        void OnNavigate();
        void OnActivated();
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object FindWindowSW([In, MarshalAs(UnmanagedType.Struct)] ref object loc,
                            [In, MarshalAs(UnmanagedType.Struct)] ref object root,
                            int swClass, out int hwnd, int options);
    }

    [ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProviderCom
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        [PreserveSig] int GetWindow(out IntPtr hwnd);
        void ContextSensitiveHelp();
        void InsertMenusSB();
        void SetMenuSB();
        void RemoveMenusSB();
        void SetStatusTextSB();
        void EnableModelessSB();
        void TranslateAcceleratorSB();
        void BrowseObject();
        void GetViewStateStream();
        void GetControlWindow();
        void SendControlMsg();
        [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object view);
    }

    [ComImport, Guid("cde725b0-ccc9-4519-917e-325d72fab4ce"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView
    {
        void GetCurrentViewMode();
        void SetCurrentViewMode();
        void GetFolder();
        void Item();
        void ItemCount();
        [PreserveSig] int Items(uint flags, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object items);
    }

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        void BindToHandler();
        void GetPropertyStore();
        void GetPropertyDescriptionList();
        void GetAttributes();
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetItemAt(uint index, out IShellItem item);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler();
        void GetParent();
        [PreserveSig] int GetDisplayName(uint sigdn, out IntPtr name);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string cls, string? title);
}
