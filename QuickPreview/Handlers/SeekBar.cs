using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace QuickPreview.Handlers;

// Own-drawn timeline instead of a WPF Slider: every pixel is clickable and a
// click and a drag go through exactly the same path.
internal sealed class SeekBar : FrameworkElement
{
    private static readonly SolidColorBrush Track = new(Color.FromRgb(70, 70, 70));
    private static readonly SolidColorBrush Accent = new(Color.FromRgb(76, 144, 243));

    private double _value, _maximum = 1;

    public bool IsDragging { get; private set; }
    public event Action? DragStarted;
    public event Action<double>? Dragging;
    public event Action<double>? DragCompleted;

    public double Maximum { get => _maximum; set { _maximum = Math.Max(value, 0.001); InvalidateVisual(); } }
    public double Value { get => _value; set { _value = Math.Clamp(value, 0, _maximum); InvalidateVisual(); } }

    public SeekBar()
    {
        Cursor = System.Windows.Input.Cursors.Hand;
        Margin = new Thickness(10, 0, 10, 0);
        VerticalAlignment = System.Windows.VerticalAlignment.Center;
    }

    protected override Size MeasureOverride(Size available) => new(160, 24);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, x = w * _value / _maximum;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));   // hit area
        dc.DrawRoundedRectangle(Track, null, new Rect(0, h / 2 - 2, w, 4), 2, 2);
        dc.DrawRoundedRectangle(Accent, null, new Rect(0, h / 2 - 2, x, 4), 2, 2);
        dc.DrawEllipse(Brushes.White, null, new Point(x, h / 2), 6, 6);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!CaptureMouse()) return;
        IsDragging = true;
        DragStarted?.Invoke();
        MoveTo(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsDragging) MoveTo(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsDragging) return;
        MoveTo(e);
        ReleaseMouseCapture();   // ends the drag in OnLostMouseCapture
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (!IsDragging) return;
        IsDragging = false;
        DragCompleted?.Invoke(_value);
    }

    private void MoveTo(MouseEventArgs e)
    {
        if (ActualWidth <= 0) return;
        Value = _maximum * e.GetPosition(this).X / ActualWidth;
        Dragging?.Invoke(_value);
    }

    // Seeking on every mouse move floods the Windows media pipeline (MOV audio
    // breaks). Pause while dragging, seek a few times a second, resume on release.
    public void Bind(MediaElement media, Func<bool> isPlaying, Action<TimeSpan> showTime)
    {
        media.ScrubbingEnabled = true;
        double? pending = null;
        var throttle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        throttle.Tick += (_, _) =>
        {
            if (pending is not double seconds) return;
            pending = null;
            media.Position = TimeSpan.FromSeconds(seconds);
        };

        DragStarted += () =>
        {
            if (isPlaying()) media.Pause();
            throttle.Start();
        };
        Dragging += seconds =>
        {
            pending = seconds;
            showTime(TimeSpan.FromSeconds(seconds));
        };
        DragCompleted += seconds =>
        {
            throttle.Stop();
            pending = null;
            if (!media.NaturalDuration.HasTimeSpan) return;
            media.Position = TimeSpan.FromSeconds(seconds);
            if (isPlaying()) media.Play();
        };
        media.Unloaded += (_, _) => throttle.Stop();
    }
}
