using QuickPreview.Services;
using QuickPreview.Handlers;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace QuickPreview.Windows;

public partial class PreviewWindow : Window
{
    // Drag state — stored in physical screen pixels so the delta is stable as the window moves
    private System.Windows.Point? _dragScreenOrigin;
    private double _dragOriginLeft, _dragOriginTop;

    // Fullscreen state
    private bool _isFullscreen;
    private SizeToContent _savedSizeToContent;
    private double _savedLeft, _savedTop, _savedWidth, _savedHeight;

    private string _currentFilePath = string.Empty;

    public PreviewWindow(string filePath, IPreviewHandler handler)
    {
        InitializeComponent();
        OpenBtn.ToolTip = L.T("Abrir con programa predeterminado", "Open with the default app");
        HintText.Text = L.T("↑↓←→ navegar  ·  F pantalla  ·  Esp / Esc cerrar", "↑↓←→ move  ·  F full screen  ·  Space / Esc close");

        // AllowsTransparency forces WPF to compose the whole window via software
        // (no DWM hardware path for layered windows), which tanks MediaElement
        // video frame rate to a few fps. Video gets an opaque window instead;
        // every other content type keeps the transparent rounded-corner look.
        if (handler is VideoHandler)
        {
            AllowsTransparency = false;
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1E, 0x1E, 0x1E));
        }

        _currentFilePath = filePath;
        SetFileInfo(filePath);
        Loaded += async (_, _) => await LoadContentAsync(filePath, handler);
        // Once the user picks a size, content may use all of it.
        SizeChanged += (_, _) => FitContent();
    }

    public bool CanHost(IPreviewHandler handler) => handler is not VideoHandler || !AllowsTransparency;

    private int _loadVersion;   // newest navigation wins when arrows are pressed quickly

    // Called by App.xaml.cs to navigate in-place (same window, no flash)
    public async Task NavigateAsync(string filePath, IPreviewHandler handler)
    {
        _currentFilePath = filePath;
        if (_isFullscreen) ExitFullscreen();
        ContentScroll.Visibility = Visibility.Collapsed;
        PreviewContent.Content = null;
        LoadingPane.Visibility = Visibility.Visible;
        LoadingText.Text = L.T("Cargando...", "Loading...");
        SetFileInfo(filePath);
        await LoadContentAsync(filePath, handler);
    }

    private void SetFileInfo(string filePath)
    {
        TitleText.Text = Path.GetFileName(filePath);
        var info = new FileInfo(filePath);
        FileInfoText.Text =
            L.T($"{FormatSize(info.Length)}  ·  {info.LastWriteTime:dd/MM/yyyy  HH:mm}  ·  ", $"{FormatSize(info.Length)}  ·  {info.LastWriteTime:MM/dd/yyyy  HH:mm}  ·  ") +
            $"{Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant()}";
    }

    private async Task LoadContentAsync(string filePath, IPreviewHandler handler)
    {
        try
        {
            int version = ++_loadVersion;
            var content = await handler.CreatePreviewAsync(filePath);
            if (version != _loadVersion) return;
            PreviewContent.Content = content;
            FitContent();

            if (content is ZoomView photo)
            {
                var (width, height) = ImageHandler.OriginalSize(photo.Source);
                FileInfoText.Text = $"{width} × {height}  ·  " + FileInfoText.Text;
            }

            LoadingPane.Visibility = Visibility.Collapsed;
            ContentScroll.Visibility = Visibility.Visible;

            // Re-center on the monitor where the cursor currently is
            CenterOnCurrentMonitor();
        }
        catch (Exception ex)
        {
            LoadingText.Text = $"Error: {ex.Message}";
        }
    }

    // ── Multi-monitor centering ──────────────────────────────────────────────

    private void CenterOnCurrentMonitor()
    {
        UpdateLayout();
        var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
        var src = PresentationSource.FromVisual(this);
        double dpiX = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double dpiY = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
        double workLeft   = screen.WorkingArea.Left   / dpiX;
        double workTop    = screen.WorkingArea.Top    / dpiY;
        double workWidth  = screen.WorkingArea.Width  / dpiX;
        double workHeight = screen.WorkingArea.Height / dpiY;
        Left = workLeft + (workWidth  - ActualWidth)  / 2;
        Top  = workTop  + (workHeight - ActualHeight) / 2;
    }

    // ── Fullscreen toggle ────────────────────────────────────────────────────

    public void ToggleFullscreen()
    {
        if (!_isFullscreen) EnterFullscreen();
        else ExitFullscreen();
    }

    private void EnterFullscreen()
    {
        _savedLeft   = Left;
        _savedTop    = Top;
        _savedWidth  = ActualWidth;
        _savedHeight = ActualHeight;
        _savedSizeToContent = SizeToContent;

        SizeToContent = SizeToContent.Manual;
        _isFullscreen = true;
        FitContent();
        WindowState = WindowState.Maximized;
        RootBorder.CornerRadius = new CornerRadius(0);
        ((DropShadowEffect)RootBorder.Effect).Opacity = 0;
    }

    private void ExitFullscreen()
    {
        WindowState = WindowState.Normal;
        _isFullscreen = false;

        Width  = _savedWidth;
        Height = _savedHeight;
        Left   = _savedLeft;
        Top    = _savedTop;

        RootBorder.CornerRadius = new CornerRadius(10);
        ((DropShadowEffect)RootBorder.Effect).Opacity = 0.6;
        SizeToContent = _savedSizeToContent;
        FitContent();
    }

    // Photos and video fill the window and never scroll. Everything else keeps
    // scrollbars. A scrolling ScrollViewer measures with infinite space, so fitted
    // content needs scrolling turned off.
    private void FitContent()
    {
        bool fit = PreviewContent.Content is FitBox;
        var bars = fit ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        ContentScroll.HorizontalScrollBarVisibility = bars;
        ContentScroll.VerticalScrollBarVisibility = bars;

        bool unlimited = fit || _isFullscreen || SizeToContent == SizeToContent.Manual;
        ContentScroll.MaxWidth  = unlimited ? double.PositiveInfinity : 960;
        ContentScroll.MaxHeight = unlimited ? double.PositiveInfinity : 720;

        PreviewContent.HorizontalAlignment = fit ? System.Windows.HorizontalAlignment.Stretch : System.Windows.HorizontalAlignment.Center;
        PreviewContent.VerticalAlignment = fit ? System.Windows.VerticalAlignment.Stretch : System.Windows.VerticalAlignment.Center;
        PreviewContent.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch;
        PreviewContent.VerticalContentAlignment = System.Windows.VerticalAlignment.Stretch;
        PreviewContent.Margin = new Thickness(fit && _isFullscreen ? 0 : 16);
    }

    // ── Open with default app ────────────────────────────────────────────────

    private void OpenWithBtn_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_currentFilePath)) return;
        try
        {
            Process.Start(new ProcessStartInfo(_currentFilePath) { UseShellExecute = true });
        }
        catch { }
    }

    // ── Resize via WndProc (AllowsTransparency=True needs manual NCHITTEST) ──

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(WndProc);
    }

    private const int WM_NCHITTEST = 0x0084;
    private const int HTLEFT = 10, HTRIGHT = 11, HTTOP = 12;
    private const int HTTOPLEFT = 13, HTTOPRIGHT = 14;
    private const int HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_NCHITTEST)
        {
            int x = unchecked((short)(lParam.ToInt64() & 0xFFFF));
            int y = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));
            GetWindowRect(hwnd, out var r);
            const int b = 8;
            bool l = x - r.Left < b, ri = r.Right - x < b;
            bool t = y - r.Top < b, bo = r.Bottom - y < b;
            if (t && l)  { handled = true; return (IntPtr)HTTOPLEFT; }
            if (t && ri) { handled = true; return (IntPtr)HTTOPRIGHT; }
            if (bo && l) { handled = true; return (IntPtr)HTBOTTOMLEFT; }
            if (bo && ri){ handled = true; return (IntPtr)HTBOTTOMRIGHT; }
            if (l)  { handled = true; return (IntPtr)HTLEFT; }
            if (ri) { handled = true; return (IntPtr)HTRIGHT; }
            if (t)  { handled = true; return (IntPtr)HTTOP; }
            if (bo) { handled = true; return (IntPtr)HTBOTTOM; }
        }
        return IntPtr.Zero;
    }

    // ── Title bar drag ───────────────────────────────────────────────────────

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        // Capture initial position in physical screen pixels; window-relative coords drift as we move the window.
        _dragScreenOrigin = PointToScreen(e.GetPosition(this));
        _dragOriginLeft = Left; _dragOriginTop = Top;
        ((IInputElement)sender).CaptureMouse();
    }

    private void TitleBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragScreenOrigin is null || e.LeftButton != MouseButtonState.Pressed) return;
        var cur = PointToScreen(e.GetPosition(this));
        var src = PresentationSource.FromVisual(this);
        double dpiX = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double dpiY = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
        Left = _dragOriginLeft + (cur.X - _dragScreenOrigin.Value.X) / dpiX;
        Top  = _dragOriginTop  + (cur.Y - _dragScreenOrigin.Value.Y) / dpiY;
    }

    private void TitleBar_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        _dragScreenOrigin = null;
        ((IInputElement)sender).ReleaseMouseCapture();
    }

    private static string FormatSize(long b) => b switch
    {
        < 1024 => $"{b} B",
        < 1024 * 1024 => $"{b / 1024.0:F1} KB",
        _ => $"{b / (1024.0 * 1024):F1} MB"
    };
}
