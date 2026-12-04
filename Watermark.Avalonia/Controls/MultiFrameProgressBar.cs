using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

public sealed class MultiFrameProgressBar : ProgressBar
{
    public static readonly StyledProperty<double> CyclePositionProperty =
        AvaloniaProperty.Register<MultiFrameProgressBar, double>(nameof(CyclePosition));

    private const double SegmentSwitch = .6;
    private static readonly SplineEasing SegmentEasing = new() { X1 = .25, Y1 = .1, X2 = .25, Y2 = 1 };

    static MultiFrameProgressBar() =>
        AffectsRender<MultiFrameProgressBar>(BackgroundProperty, ForegroundProperty, CornerRadiusProperty,
            IsIndeterminateProperty, CyclePositionProperty, ValueProperty);

    public double CyclePosition
    {
        get => GetValue(CyclePositionProperty);
        set => SetValue(CyclePositionProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        var track = new RoundedRect(bounds, CornerRadius.TopLeft);
        using var clip = context.PushClip(track);
        context.DrawRectangle(Background, null, bounds);
        if (!IsIndeterminate)
        {
            var fraction = Maximum > Minimum ? Math.Clamp((Value - Minimum) / (Maximum - Minimum), 0, 1) : 0;
            context.DrawRectangle(Foreground, null, new Rect(0, 0, bounds.Width * fraction, bounds.Height));
            return;
        }

        // Match the two CSS sweeps. The short segment leaves before the long one enters.
        var shortSweep = CyclePosition < SegmentSwitch;
        var progress = SegmentEasing.Ease(shortSweep
            ? CyclePosition / SegmentSwitch
            : (CyclePosition - SegmentSwitch) / (1 - SegmentSwitch));
        var left = shortSweep ? -2 + 3.07 * progress : -.9 + 1.9 * progress;
        var right = (shortSweep ? 1.08 : 1.35) * progress;
        context.DrawRectangle(Foreground, null,
            new Rect(left * bounds.Width, 0, (right - left) * bounds.Width, bounds.Height));
    }
}
