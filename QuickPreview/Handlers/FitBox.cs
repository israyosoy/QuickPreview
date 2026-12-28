using System.Windows.Controls;
using Size = System.Windows.Size;

namespace QuickPreview.Handlers;

// Content that asks for a preferred size but shrinks or grows with whatever the
// window gives it. No scrollbars, in the window or in fullscreen.
internal class FitBox : Grid
{
    private Size _preferred = new(854, 520);

    public Size Preferred
    {
        get => _preferred;
        set
        {
            var work = System.Windows.SystemParameters.WorkArea;
            double scale = Math.Min(1.0, Math.Min((work.Width - 40) / value.Width,
                                                  (work.Height - 120) / value.Height));
            _preferred = new Size(value.Width * scale, value.Height * scale);
            InvalidateMeasure();
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        double scale = Math.Min(1.0, Math.Min(available.Width / _preferred.Width,
                                              available.Height / _preferred.Height));
        var wanted = new Size(_preferred.Width * scale, _preferred.Height * scale);
        base.MeasureOverride(wanted);
        return wanted;
    }
}
