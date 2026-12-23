using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
// Aliases to resolve System.Drawing / System.Windows.Forms conflicts
using WpfButton = System.Windows.Controls.Button;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfCursors = System.Windows.Input.Cursors;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfVerticalAlignment = System.Windows.VerticalAlignment;

namespace QuickPreview.Handlers;

public class VideoHandler : IPreviewHandler
{
    public Task<UIElement> CreatePreviewAsync(string filePath)
        => Task.FromResult(CreateVideoUI(filePath));

    private UIElement CreateVideoUI(string filePath)
    {
        var container = new VideoView();
        container.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        container.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Black background behind the video
        var videoBg = new Border { Background = new SolidColorBrush(Colors.Black) };

        var media = new MediaElement
        {
            Source = new Uri(filePath),
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Manual,
            Stretch = Stretch.Uniform,
            Width = 854,
            Height = 480,
            SnapsToDevicePixels = true
        };

        // iPhone and most phones store portrait video sideways plus a rotation tag,
        // which MediaElement ignores.
        int rotation = ReadRotation(filePath);
        if (rotation != 0) media.LayoutTransform = new RotateTransform(rotation);

        videoBg.Child = media;
        container.Media = media;

        // ── Controls ────────────────────────────────────────────────────────
        var playBtn = BuildButton("▶");
        var muteBtn = BuildButton("🔊");

        var slider = new SeekBar();

        var timeLabel = new TextBlock
        {
            Text = "0:00 / 0:00",
            Foreground = new SolidColorBrush(WpfColor.FromRgb(160, 160, 160)),
            FontSize = 11,
            FontFamily = new WpfFontFamily("Consolas"),
            VerticalAlignment = WpfVerticalAlignment.Center,
            MinWidth = 96
        };

        var controlPanel = new Border
        {
            Background = new SolidColorBrush(WpfColor.FromRgb(28, 28, 28)),
            Padding = new Thickness(8, 5, 8, 5),
            Child = BuildControlRow(playBtn, slider, timeLabel, muteBtn)
        };

        Grid.SetRow(videoBg, 0);
        Grid.SetRow(controlPanel, 1);
        container.Children.Add(videoBg);
        container.Children.Add(controlPanel);

        // ── State ────────────────────────────────────────────────────────────
        bool isPlaying = false;
        bool isMuted = false;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };

        // ── MediaElement events ──────────────────────────────────────────────
        media.MediaOpened += (_, _) =>
        {
            // Resize to actual video dimensions (capped at max)
            if (media.NaturalVideoWidth > 0)
            {
                const double MaxW = 928, MaxH = 640;   // 960 viewport - 2×16 margin
                bool sideways = rotation is 90 or 270;
                double shownW = sideways ? media.NaturalVideoHeight : media.NaturalVideoWidth;
                double shownH = sideways ? media.NaturalVideoWidth : media.NaturalVideoHeight;
                double scale = Math.Min(MaxW / shownW, MaxH / shownH);
                scale = Math.Min(scale, 1.0);
                container.SetWindowedSize(media.NaturalVideoWidth * scale, media.NaturalVideoHeight * scale);
            }

            if (media.NaturalDuration.HasTimeSpan)
                slider.Maximum = media.NaturalDuration.TimeSpan.TotalSeconds;

            media.Play();
            isPlaying = true;
            playBtn.Content = "⏸";
            timer.Start();
        };

        media.MediaEnded += (_, _) =>
        {
            isPlaying = false;
            playBtn.Content = "▶";
            media.Position = TimeSpan.Zero;
            slider.Value = 0;
        };

        media.MediaFailed += (_, e) =>
        {
            timer.Stop();
            var msg = new TextBlock
            {
                Text = $"No se pudo reproducir el video.\n{e.ErrorException?.Message}\n\n" +
                       "Puede faltar un codec. Instala K-Lite Codec Pack para soporte extendido.",
                Foreground = new SolidColorBrush(WpfColor.FromRgb(180, 80, 80)),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(24),
                MaxWidth = 480
            };
            container.Children.Remove(videoBg);
            Grid.SetRow(msg, 0);
            container.Children.Insert(0, msg);
        };

        // ── Timer ────────────────────────────────────────────────────────────
        timer.Tick += (_, _) =>
        {
            if (slider.IsDragging || !media.NaturalDuration.HasTimeSpan) return;
            slider.Value = media.Position.TotalSeconds;
            timeLabel.Text = $"{FormatTime(media.Position)} / {FormatTime(media.NaturalDuration.TimeSpan)}";
        };

        // ── Play / Pause ─────────────────────────────────────────────────────
        playBtn.Click += (_, _) =>
        {
            if (isPlaying) { media.Pause(); playBtn.Content = "▶"; }
            else { media.Play(); playBtn.Content = "⏸"; }
            isPlaying = !isPlaying;
        };

        // ── Mute ─────────────────────────────────────────────────────────────
        muteBtn.Click += (_, _) =>
        {
            isMuted = !isMuted;
            media.IsMuted = isMuted;
            muteBtn.Content = isMuted ? "🔇" : "🔊";
        };

        // ── Seek ─────────────────────────────────────────────────────────────
        slider.Bind(media, () => isPlaying, position =>
        {
            if (media.NaturalDuration.HasTimeSpan)
                timeLabel.Text = $"{FormatTime(position)} / {FormatTime(media.NaturalDuration.TimeSpan)}";
        });

        // Without this, audio keeps playing after moving to another file with the arrows.
        media.Unloaded += (_, _) => { timer.Stop(); media.Stop(); media.Close(); };

        // ── Cleanup ──────────────────────────────────────────────────────────
        // Unloaded fires too late / unreliably on window close; hook Window.Closed instead.
        media.Loaded += (_, _) =>
        {
            var win = Window.GetWindow(media);
            if (win != null)
                win.Closed += (_, _) => { timer.Stop(); media.Stop(); media.Close(); };
            // Trigger media open in Manual mode — MediaOpened will call Play() for real autoplay
            media.Play();
        };

        return container;
    }

    // The video keeps a fixed size in the window and stretches in fullscreen.
    private sealed class VideoView : Grid, IScalablePreview
    {
        public MediaElement? Media;
        private double _width = 854, _height = 480;
        private bool _fullscreen;

        public void SetWindowedSize(double width, double height)
        {
            (_width, _height) = (width, height);
            SetFullscreen(_fullscreen);
        }

        public void SetFullscreen(bool fullscreen)
        {
            _fullscreen = fullscreen;
            if (Media == null) return;
            Media.Width = fullscreen ? double.NaN : _width;
            Media.Height = fullscreen ? double.NaN : _height;
        }
    }

    // Same value Explorer shows; 0 when the file has no rotation tag.
    private static int ReadRotation(string filePath)
    {
        try
        {
            Type? type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null) return 0;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic folder = shell.NameSpace(System.IO.Path.GetDirectoryName(filePath));
            dynamic item = folder.ParseName(System.IO.Path.GetFileName(filePath));
            object? value = item.ExtendedProperty("System.Video.Orientation");
            int degrees = value == null ? 0 : Convert.ToInt32(value);
            return degrees is 90 or 180 or 270 ? degrees : 0;
        }
        catch { return 0; }
    }

    private static Grid BuildControlRow(WpfButton playBtn, SeekBar slider, TextBlock timeLabel, WpfButton muteBtn)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(playBtn, 0);
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(timeLabel, 2);
        Grid.SetColumn(muteBtn, 3);

        g.Children.Add(playBtn);
        g.Children.Add(slider);
        g.Children.Add(timeLabel);
        g.Children.Add(muteBtn);
        return g;
    }

    private static WpfButton BuildButton(string content)
    {
        var btn = new WpfButton
        {
            Content = content,
            FontSize = 14,
            Width = 32,
            Height = 28,
            Cursor = WpfCursors.Hand,
            VerticalAlignment = WpfVerticalAlignment.Center,
            Padding = new Thickness(0)
        };

        var template = new ControlTemplate(typeof(WpfButton));
        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "bd";
        border.SetValue(Border.BackgroundProperty, WpfBrushes.Transparent);
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, WpfHorizontalAlignment.Center);
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, WpfVerticalAlignment.Center);
        border.AppendChild(cp);
        template.VisualTree = border;

        var hover = new Trigger { Property = WpfButton.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty,
            new SolidColorBrush(WpfColor.FromArgb(60, 255, 255, 255)), "bd"));
        template.Triggers.Add(hover);

        btn.Template = template;
        btn.Foreground = new SolidColorBrush(WpfColor.FromRgb(200, 200, 200));
        return btn;
    }

    private static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}"
            : $"{t.Minutes}:{t.Seconds:D2}";
}
