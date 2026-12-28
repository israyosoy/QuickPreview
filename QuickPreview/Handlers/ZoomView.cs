using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Image = System.Windows.Controls.Image;
using StretchDirection = System.Windows.Controls.StretchDirection;
using Brushes = System.Windows.Media.Brushes;
using Cursors = System.Windows.Input.Cursors;

namespace QuickPreview.Handlers;

// A photo that always fits the window. Wheel zooms toward the cursor, drag pans,
// double click goes back to the fitted view. Zoom is a render transform, so it
// never changes the layout or produces scrollbars.
internal sealed class ZoomView : FitBox
{
    private const double MaxZoom = 12;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly TranslateTransform _move = new();
    private Point? _panFrom;

    public BitmapSource Source { get; }

    public ZoomView(BitmapSource source)
    {
        Source = source;
        double shrink = Math.Min(1.0, Math.Min(928.0 / source.PixelWidth, 640.0 / source.PixelHeight));
        Preferred = new System.Windows.Size(Math.Max(1, source.PixelWidth * shrink),
                                            Math.Max(1, source.PixelHeight * shrink));
        ClipToBounds = true;
        Background = Brushes.Transparent;

        var image = new Image { Source = source, Stretch = Stretch.Uniform };
        image.RenderTransform = new TransformGroup { Children = { _scale, _move } };
        // Icons and other tiny pictures stay at their size instead of turning into blur.
        if (source.PixelWidth < 300 && source.PixelHeight < 200) image.StretchDirection = StretchDirection.DownOnly;
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        Children.Add(image);

        SizeChanged += (_, _) => Reset();
    }

    public void Reset()
    {
        _scale.ScaleX = _scale.ScaleY = 1;
        _move.X = _move.Y = 0;
        Cursor = Cursors.Arrow;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        double old = _scale.ScaleX;
        double zoom = Math.Clamp(e.Delta > 0 ? old * 1.15 : old / 1.15, 1, MaxZoom);
        Point at = e.GetPosition(this);

        // Keep the pixel under the cursor where it is.
        _move.X = at.X - (at.X - _move.X) * zoom / old;
        _move.Y = at.Y - (at.Y - _move.Y) * zoom / old;
        _scale.ScaleX = _scale.ScaleY = zoom;
        ClampPan();
        Cursor = zoom > 1 ? Cursors.SizeAll : Cursors.Arrow;
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) Reset();
        else if (_scale.ScaleX > 1 && CaptureMouse()) _panFrom = e.GetPosition(this);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_panFrom is not Point from) return;
        Point to = e.GetPosition(this);
        _move.X += to.X - from.X;
        _move.Y += to.Y - from.Y;
        _panFrom = to;
        ClampPan();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnLostMouseCapture(MouseEventArgs e) => _panFrom = null;

    private void ClampPan()
    {
        _move.X = Math.Clamp(_move.X, ActualWidth * (1 - _scale.ScaleX), 0);
        _move.Y = Math.Clamp(_move.Y, ActualHeight * (1 - _scale.ScaleY), 0);
    }
}
