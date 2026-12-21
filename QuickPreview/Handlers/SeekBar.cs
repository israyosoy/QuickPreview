using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace QuickPreview.Handlers;

// Drives the slider from the mouse position directly: click or drag anywhere on
// the bar and the media follows, without relying on the default thumb behaviour.
internal static class SeekBar
{
    public static void Attach(Slider slider, MediaElement media, Action<bool> setSeeking)
    {
        media.ScrubbingEnabled = true;       // show the frame while paused
        slider.MinWidth = 160;
        slider.MinHeight = 22;
        slider.Background = System.Windows.Media.Brushes.Transparent; // full-height hit area
        slider.Focusable = false;

        void SeekTo(MouseEventArgs e)
        {
            if (!media.NaturalDuration.HasTimeSpan || slider.ActualWidth <= 0) return;
            double ratio = Math.Clamp(e.GetPosition(slider).X / slider.ActualWidth, 0, 1);
            slider.Value = slider.Minimum + ratio * (slider.Maximum - slider.Minimum);
            media.Position = TimeSpan.FromSeconds(slider.Value);
        }

        slider.PreviewMouseLeftButtonDown += (_, e) =>
        {
            setSeeking(true);
            slider.CaptureMouse();
            SeekTo(e);
            e.Handled = true;
        };
        slider.PreviewMouseMove += (_, e) =>
        {
            if (slider.IsMouseCaptured) SeekTo(e);
        };
        slider.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!slider.IsMouseCaptured) return;
            SeekTo(e);
            slider.ReleaseMouseCapture();
            e.Handled = true;
        };
        slider.LostMouseCapture += (_, _) => setSeeking(false);
    }
}
