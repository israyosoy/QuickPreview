using Microsoft.Web.WebView2.Core;
using QuickPreview.Handlers.Documents;
using QuickPreview.Services;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;

namespace QuickPreview.Windows;

public partial class DocumentPreviewWindow : Window
{
    private string _filePath;
    private IDocumentHandler _handler;

    // Generated HTML is served from memory under this origin; it never touches the network.
    private const string Origin = "https://quickpreview.invalid/";
    private byte[] _page = [];
    private Uri? _expected;          // the only navigation we allow
    private int _loadVersion;        // newest request wins
    private bool _closed;   // closing while WebView2 starts aborts it (E_ABORT)
    private bool _ready;

    public DocumentPreviewWindow(string filePath, IDocumentHandler handler)
    {
        InitializeComponent();
        OpenBtn.ToolTip = L.T("Abrir con programa predeterminado", "Open with the default app");
        HintText.Text = L.T("↑↓←→ navegar  ·  Esc cerrar", "↑↓←→ move  ·  Esc close");
        _filePath = filePath;
        _handler = handler;
        SetFileInfo(filePath);
    }

    // Called by App.xaml.cs for in-place navigation (same window, no flash)
    public async Task NavigateAsync(string filePath, IDocumentHandler handler)
    {
        _filePath = filePath;
        _handler = handler;
        WebView.Visibility = Visibility.Collapsed;
        LoadingPane.Visibility = Visibility.Visible;
        LoadingText.Text = L.T("Cargando...", "Loading...");
        SetFileInfo(filePath);
        // Still initializing: Window_Loaded will pick up the new path.
        if (_ready) await LoadDocumentAsync();
    }

    private void SetFileInfo(string filePath)
    {
        TitleText.Text = Path.GetFileName(filePath);
        var info = new FileInfo(filePath);
        FileInfoText.Text =
            L.T($"{FormatSize(info.Length)}  ·  {info.LastWriteTime:dd/MM/yyyy  HH:mm}  ·  ", $"{FormatSize(info.Length)}  ·  {info.LastWriteTime:MM/dd/yyyy  HH:mm}  ·  ") +
            $"{Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant()}";
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            // The default profile folder sits next to the .exe, read-only in a Store install.
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "QuickPreview", "WebView2"));
            if (_closed) return;
            await WebView.EnsureCoreWebView2Async(environment);
            if (_closed) return;

            WebView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(30, 30, 30);

            var settings = WebView.CoreWebView2.Settings;
            settings.IsScriptEnabled = false;
            settings.IsWebMessageEnabled = false;
            settings.AreDevToolsEnabled = false;
            settings.AreDefaultContextMenusEnabled = false;
            settings.AreBrowserAcceleratorKeysEnabled = false;
            settings.IsStatusBarEnabled = false;
            settings.IsPasswordAutosaveEnabled = false;
            settings.IsGeneralAutofillEnabled = false;

            WebView.CoreWebView2.AddWebResourceRequestedFilter(Origin + "*", CoreWebView2WebResourceContext.All);
            WebView.CoreWebView2.WebResourceRequested += (_, e) =>
                e.Response = environment.CreateWebResourceResponse(
                    new MemoryStream(_page), 200, "OK", "Content-Type: text/html; charset=utf-8");

            // Only the document we asked for may load; links and redirects are cancelled.
            WebView.CoreWebView2.NavigationStarting += (_, e) =>
            {
                if (e.Uri == "about:blank") return;
                if (_expected == null || !Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) || !SameTarget(uri, _expected))
                    e.Cancel = true;
            };

            // Block any file downloads
            WebView.CoreWebView2.DownloadStarting += (_, e) => e.Cancel = true;

            // Block popup windows
            WebView.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;

            WebView.CoreWebView2.NavigationCompleted += (_, ne) =>
            {
                if (!ne.IsSuccess)
                {
                    // A superseded navigation also reports OperationCanceled.
                    if (ne.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
                        return;
                    LoadingText.Text = L.T($"No se pudo cargar el archivo (error: {ne.WebErrorStatus}).", $"Could not load the file (error: {ne.WebErrorStatus}).");
                    return;
                }
                WebView.Visibility = Visibility.Visible;
                LoadingPane.Visibility = Visibility.Collapsed;
            };

            _ready = true;
            await LoadDocumentAsync();
        }
        catch (Exception) when (_closed) { }
        catch (Exception ex)
        {
            ErrorLog.Write("WebView2", ex);
            LoadingText.Text =
                L.T($"No se puede inicializar el visor.\nAsegúrate de que Microsoft Edge esté instalado.\n\n{ex.Message}",
                    $"The viewer could not start.\nMake sure Microsoft Edge is installed.\n\n{ex.Message}");
        }
    }

    private async Task LoadDocumentAsync()
    {
        int version = ++_loadVersion;
        try
        {
            var content = await _handler.PrepareAsync(_filePath);
            if (version != _loadVersion) return;

            if (content.FileUrl != null)
            {
                _expected = new Uri(content.FileUrl);
            }
            else
            {
                // No NavigateToString: it has a 2 MB limit and shows up as a data: URI.
                _page = Encoding.UTF8.GetBytes(content.Html ?? "");
                _expected = new Uri($"{Origin}{version}");
            }
            WebView.CoreWebView2.Navigate(_expected.AbsoluteUri);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("LoadDocument", ex);
            if (version == _loadVersion) LoadingText.Text = L.T($"Error al cargar.\n{ex.Message}", $"Loading failed.\n{ex.Message}");
        }
    }

    private static bool SameTarget(Uri a, Uri b) =>
        a.IsFile && b.IsFile
            ? string.Equals(a.LocalPath, b.LocalPath, StringComparison.OrdinalIgnoreCase)
            : a.AbsoluteUri == b.AbsoluteUri;

    // Release the browser process handles; they piled up with every preview.
    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _loadVersion++;
        WebView.Dispose();
        base.OnClosed(e);
    }

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void OpenWithBtn_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_filePath)) return;
        try
        {
            Process.Start(new ProcessStartInfo(_filePath) { UseShellExecute = true });
        }
        catch { }
    }

    private static string FormatSize(long b) => b switch
    {
        < 1024 => $"{b} B",
        < 1024 * 1024 => $"{b / 1024.0:F1} KB",
        _ => $"{b / (1024.0 * 1024):F1} MB"
    };
}
