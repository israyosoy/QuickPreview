using QuickPreview.Handlers;
using QuickPreview.Services;
using LruBitmapCache = QuickPreview.Services.BitmapCache;
using QuickPreview.Windows;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Forms;

namespace QuickPreview;

public partial class App : System.Windows.Application
{
    private NotifyIcon _trayIcon = null!;
    private GlobalKeyboardHook _keyboardHook = null!;
    private PreviewStacking? _stacking;
    private System.Windows.Threading.DispatcherTimer? _selectionWatch;
    private string? _lastSelection;  // only a change of selection switches the preview
    private Window? _currentPreview;
    private string? _currentFilePath;
    private IntPtr _sourceWindow;   // Explorer window / desktop the preview came from
    private volatile bool _hasPreview;
    private Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Prevent duplicate instances (e.g. Startup shortcut + manual launch)
        _singleInstanceMutex = new Mutex(true, @"Local\QuickPreview_SingleInstance_BorntoStream", out bool isNew);
        if (!isNew)
        {
            Shutdown();
            return;
        }

        // Catch all unhandled exceptions so the app never vanishes silently
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            ErrorLog.Write("AppDomain", ex.ExceptionObject);
            ShowFatalError(ex.ExceptionObject?.ToString() ?? "Error desconocido");
        };
        DispatcherUnhandledException += (_, ex) =>
        {
            ex.Handled = true;
            ErrorLog.Write("Dispatcher", ex.Exception);
            ShowFatalError(ex.Exception.Message);
        };
        TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            ex.SetObserved();
            ErrorLog.Write("Task", ex.Exception);
        };

        InitializeTrayIcon();
        _stacking = new PreviewStacking(() => _currentPreview);
        _selectionWatch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _selectionWatch.Tick += (_, _) => FollowSelection();
        _keyboardHook = new GlobalKeyboardHook();
        _keyboardHook.IsPreviewOpen = () => _hasPreview;
        _keyboardHook.SpacePressed += () => Dispatcher.BeginInvoke(OnSpacePressed);
        _keyboardHook.EscapePressed += () => Dispatcher.BeginInvoke(OnEscapePressed);
        _keyboardHook.PrevFileRequested += () => Dispatcher.BeginInvoke(() => NavigatePreview(-1));
        _keyboardHook.NextFileRequested += () => Dispatcher.BeginInvoke(() => NavigatePreview(+1));
        _keyboardHook.FullscreenToggleRequested += () => Dispatcher.BeginInvoke(OnFullscreenToggle);

        ShowFirstRunNotificationIfNeeded();
    }

    // ── First-run notification ──────────────────────────────────────────────
    // Shown exactly once, ever — not on every login. Auto-dismisses on its own
    // (native NotifyIcon balloon behavior); no click required to close it.

    private static string FirstRunFlagPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "QuickPreview", "firstrun.done");

    private void ShowFirstRunNotificationIfNeeded()
    {
        try
        {
            if (File.Exists(FirstRunFlagPath)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(FirstRunFlagPath)!);
            File.WriteAllText(FirstRunFlagPath, DateTime.UtcNow.ToString("o"));
        }
        catch { return; }

        _trayIcon.BalloonTipTitle = "QuickPreview está activo";
        _trayIcon.BalloonTipText  = "Selecciona un archivo en el Explorador de Windows y presiona Espacio para previsualizarlo.";
        _trayIcon.BalloonTipIcon  = ToolTipIcon.Info;
        _trayIcon.ShowBalloonTip(5000);
    }

    // ── Tray icon ─────────────────────────────────────────────────────────────

    private void InitializeTrayIcon()
    {
        _trayIcon = new NotifyIcon
        {
            Text = "QuickPreview — Presiona Espacio en Explorer para previsualizar",
            Visible = true,
            Icon = CreateTrayIcon()
        };

        var menu = new ContextMenuStrip();

        var autoStartItem = new ToolStripMenuItem("Iniciar con Windows")
        {
            CheckOnClick = true,
            Checked = IsAutoStartEnabled()
        };
        autoStartItem.CheckedChanged += (_, _) => SetAutoStart(autoStartItem.Checked);
        menu.Items.Add(autoStartItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Acerca de QuickPreview...", null, (_, _) => ShowAbout());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Salir", null, (_, _) => Shutdown());
        _trayIcon.ContextMenuStrip = menu;
    }

    private static void ShowAbout()
    {
        string ver = System.Reflection.Assembly.GetExecutingAssembly()
                         .GetName().Version?.ToString(3) ?? "1.0.0";
        System.Windows.MessageBox.Show(
            $"QuickPreview  v{ver}\n\n" +
            "Previsualiza cualquier archivo al instante\n" +
            "con solo presionar Espacio en el Explorador.\n\n" +
            "Teclas:\n" +
            "  Espacio / Esc — abrir · cerrar\n" +
            "  ↑↓←→          — navegar entre archivos\n" +
            "  F              — pantalla completa\n" +
            "  ↗ (barra)      — abrir con app predeterminada\n\n" +
            "Código abierto · Licencia MIT · Uso libre\n" +
            "github.com/israyosoy/QuickPreview",
            "QuickPreview",
            System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Information);
    }

    private static void ShowFatalError(string message)
    {
        System.Windows.MessageBox.Show(
            $"QuickPreview encontró un error inesperado:\n\n{message}\n\n" +
            "El preview se cerrará pero la aplicación seguirá activa en la bandeja.",
            "QuickPreview — Error",
            System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Warning);
    }

    private static Icon CreateTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        using var bgBrush = new SolidBrush(Color.FromArgb(60, 130, 220));
        g.FillEllipse(bgBrush, 1, 1, 30, 30);
        using var font = new Font("Segoe UI", 14, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(Color.White);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("Q", font, textBrush, new RectangleF(0, 0, 32, 32), sf);
        return Icon.FromHandle(bmp.GetHicon());
    }

    // ── Auto-start ───────────────────────────────────────────────────────────
    // Registry HKCU\Run is virtualized inside MSIX packages and never read by
    // Windows at startup. The Startup folder is not virtualized and works for
    // both packaged and unpackaged scenarios.

    private static string StartupLnkPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            "QuickPreview.lnk");

    private static bool IsAutoStartEnabled() => File.Exists(StartupLnkPath);

    private static void SetAutoStart(bool enabled)
    {
        string lnk = StartupLnkPath;
        if (!enabled)
        {
            try { if (File.Exists(lnk)) File.Delete(lnk); } catch { }
            return;
        }

        string? exe = Environment.ProcessPath
                     ?? Process.GetCurrentProcess().MainModule?.FileName;
        if (string.IsNullOrEmpty(exe)) return;

        try
        {
            // WScript.Shell creates a proper .lnk shortcut without extra dependencies
            Type? t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return;
            dynamic wsh = Activator.CreateInstance(t)!;
            dynamic sc  = wsh.CreateShortcut(lnk);
            sc.TargetPath       = exe;
            sc.WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty;
            sc.Description      = "QuickPreview — Instant File Preview";
            sc.Save();
        }
        catch { }
    }

    // ── Keyboard events ──────────────────────────────────────────────────────

    private void OnSpacePressed()
    {
        if (_hasPreview) { CloseCurrentPreview(); return; }

        var selection = ExplorerFileDetector.GetSelection();
        if (selection == null || !File.Exists(selection.Path)) return;

        _sourceWindow = selection.Window;
        _lastSelection = selection.Path;
        OpenPreview(selection.Path);
    }

    private void OnEscapePressed() => CloseCurrentPreview();

    private void OnFullscreenToggle()
    {
        if (_currentPreview is PreviewWindow pw) pw.ToggleFullscreen();
    }

    private void NavigatePreview(int delta)
    {
        if (_currentFilePath == null) return;

        // Read the view again on every step so a re-sort in Explorer is respected.
        var files = ExplorerFileDetector.GetItemsInViewOrder(_sourceWindow)
            .Where(f => File.Exists(f) && IsSupported(f))
            .ToList();

        // Source window closed or navigated elsewhere: fall back to the folder by name.
        if (!files.Contains(_currentFilePath, StringComparer.OrdinalIgnoreCase))
        {
            string dir = Path.GetDirectoryName(_currentFilePath) ?? "";
            if (!Directory.Exists(dir)) return;
            files = Directory.EnumerateFiles(dir)
                .Where(IsSupported)
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        int idx = files.FindIndex(f => string.Equals(f, _currentFilePath, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return;

        int next = idx + delta;
        if (next < 0 || next >= files.Count) return;

        ShowFile(files[next]);
        PreloadAdjacentImages(files, next);
    }

    // Follow the Explorer selection (mouse or keyboard) while a preview is open.
    private void FollowSelection()
    {
        if (!_hasPreview || !GlobalKeyboardHook.IsExplorerActive()) return;

        var selection = ExplorerFileDetector.GetSelection();
        if (selection == null || selection.Path == _lastSelection) return;
        _lastSelection = selection.Path;

        if (selection.Path == _currentFilePath || !File.Exists(selection.Path) || !IsSupported(selection.Path)) return;

        _sourceWindow = selection.Window;
        ShowFile(selection.Path);

        var items = ExplorerFileDetector.GetItemsInViewOrder(_sourceWindow);
        PreloadAdjacentImages(items, items.FindIndex(f => string.Equals(f, selection.Path, StringComparison.OrdinalIgnoreCase)));
    }

    // Reuses the current window when it can host the file (no flash).
    private void ShowFile(string path)
    {
        var imageHandler = FileTypeRouter.GetImageVideoHandler(path);
        if (imageHandler != null)
        {
            // A transparent window cannot be reused for video (software rendering).
            if (_currentPreview is PreviewWindow pw && pw.CanHost(imageHandler))
            {
                _currentFilePath = path;
                _ = pw.NavigateAsync(path, imageHandler);
            }
            else OpenPreview(path);
            return;
        }

        var docHandler = FileTypeRouter.GetDocumentHandler(path);
        if (docHandler == null) return;
        if (_currentPreview is DocumentPreviewWindow dpw)
        {
            _currentFilePath = path;
            _ = dpw.NavigateAsync(path, docHandler);
        }
        else OpenPreview(path);
    }

    // ── Preview lifecycle ─────────────────────────────────────────────────────

    private static bool IsSupported(string path) =>
        FileTypeRouter.GetImageVideoHandler(path) != null
        || FileTypeRouter.GetDocumentHandler(path) != null;

    private void OpenPreview(string filePath)
    {
        Window? win = null;
        try
        {
            var imageHandler = FileTypeRouter.GetImageVideoHandler(filePath);
            var docHandler = FileTypeRouter.GetDocumentHandler(filePath);
            if (imageHandler != null) win = new PreviewWindow(filePath, imageHandler);
            else if (docHandler != null) win = new DocumentPreviewWindow(filePath, docHandler);
            else return;

            RegisterPreview(win, filePath);
            win.Show();
            _stacking?.Raise(win);
        }
        catch (Exception ex)
        {
            // Never leave a half-open preview that keeps capturing keys.
            ErrorLog.Write("OpenPreview", ex);
            win?.Close();
            ShowFatalError(ex.Message);
        }
    }

    private void RegisterPreview(Window win, string filePath)
    {
        CloseCurrentPreview(restoreFocus: false);
        _currentPreview = win;
        _currentFilePath = filePath;
        _hasPreview = true;
        _selectionWatch?.Start();
        win.Closed += (_, _) =>
        {
            if (!ReferenceEquals(_currentPreview, win)) return;
            _currentPreview = null;
            _currentFilePath = null;
            _hasPreview = false;
            _selectionWatch?.Stop();
        };
        var items = ExplorerFileDetector.GetItemsInViewOrder(_sourceWindow);
        PreloadAdjacentImages(items, items.FindIndex(f => string.Equals(f, filePath, StringComparison.OrdinalIgnoreCase)));
    }

    // Warm the bitmap cache for the 2 files before and after the current one,
    // in the same order the user sees. Errors are silently ignored.
    private static void PreloadAdjacentImages(List<string> files, int idx)
    {
        if (idx < 0) return;

        foreach (int offset in new[] { 1, -1, 2, -2 })
        {
            int ni = idx + offset;
            if (ni < 0 || ni >= files.Count) continue;
            string path = files[ni];
            if (FileTypeRouter.GetImageVideoHandler(path) is not ImageHandler) continue;
            if (LruBitmapCache.Instance.Contains(path)) continue;
            Task.Run(() =>
            {
                try { ImageHandler.LoadBitmapCached(path); }
                catch { /* file disappeared or codec missing — ignore */ }
            });
        }
    }

    private void CloseCurrentPreview(bool restoreFocus = true)
    {
        if (_currentPreview == null) return;
        bool wasForeground = WindowFocus.IsOurProcessForeground();
        _currentPreview.Close();
        _currentPreview = null;
        _currentFilePath = null;
        _hasPreview = false;
        _selectionWatch?.Stop();
        // Give the keyboard back to Explorer, only if we were the ones holding it.
        if (restoreFocus && wasForeground) WindowFocus.Restore(_sourceWindow);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _keyboardHook?.Dispose();
        _stacking?.Dispose();
        if (_singleInstanceMutex != null)
        {
            try { _singleInstanceMutex.ReleaseMutex(); } catch { }
            _singleInstanceMutex.Dispose();
        }
        base.OnExit(e);
    }
}
