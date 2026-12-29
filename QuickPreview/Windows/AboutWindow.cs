using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using QuickPreview.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using RadioButton = System.Windows.Controls.RadioButton;
using Orientation = System.Windows.Controls.Orientation;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace QuickPreview.Windows;

// "About" plus the language selector.
public sealed class AboutWindow : Window
{
    public AboutWindow()
    {
        Title = "QuickPreview";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Gray(0x1E);
        FontFamily = new FontFamily("Segoe UI");
        L.Changed += Build;
        Closed += (_, _) => L.Changed -= Build;
        Build();
    }

    private void Build()
    {
        string version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
        var panel = new StackPanel { Margin = new Thickness(28, 22, 28, 22), Width = 360 };

        panel.Children.Add(Text($"QuickPreview  v{version}", 20, 0xEE, bottom: 8));
        panel.Children.Add(Text(L.T("Previsualiza cualquier archivo al instante con solo presionar Espacio en el Explorador.",
                                    "Preview any file instantly by pressing Space in File Explorer."), 13, 0xBB, bottom: 16));
        panel.Children.Add(Text(L.T(
            "Espacio / Esc — abrir · cerrar\n↑↓←→ — navegar entre archivos\nF — pantalla completa\n↗ — abrir con la app predeterminada",
            "Space / Esc — open · close\n↑↓←→ — move between files\nF — full screen\n↗ — open with the default app"), 13, 0xBB, bottom: 18));

        panel.Children.Add(Text(L.T("Idioma", "Language"), 12, 0x88, bottom: 6));
        var languages = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 18) };
        foreach (var (choice, label) in new[]
        {
            (L.Choice.Auto, L.T("Automático", "Automatic")),
            (L.Choice.Es, "Español"),
            (L.Choice.En, "English"),
        })
        {
            var option = new RadioButton
            {
                Content = label,
                IsChecked = L.Selected == choice,
                Foreground = Gray(0xEE),
                Margin = new Thickness(0, 0, 18, 0)
            };
            // Deferred: changing the language rebuilds these very controls.
            option.Checked += (_, _) => Dispatcher.BeginInvoke(() => L.Select(choice));
            languages.Children.Add(option);
        }
        panel.Children.Add(languages);

        panel.Children.Add(Text(L.T("Código abierto · Licencia MIT · Uso libre", "Open source · MIT License · Free to use"),
                                12, 0x88, bottom: 2));
        var link = Text("github.com/israyosoy/QuickPreview", 12, 0xEE, bottom: 0);
        link.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0x90, 0xF3));
        link.Cursor = System.Windows.Input.Cursors.Hand;
        link.HorizontalAlignment = HorizontalAlignment.Left;
        link.MouseLeftButtonUp += (_, _) =>
            Process.Start(new ProcessStartInfo("https://github.com/israyosoy/QuickPreview") { UseShellExecute = true });
        panel.Children.Add(link);

        Content = panel;
    }

    private static Brush Gray(byte level) => new SolidColorBrush(Color.FromRgb(level, level, level));

    private static TextBlock Text(string text, double size, byte level, double bottom) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = Gray(level),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, bottom)
    };
}
