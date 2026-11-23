using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

public readonly record struct DesktopSpinnerFrame(double RotationDegrees, double DashLength, double DashOffset);

/// <summary>The original 24px Masa progress circle, advanced by the preview's frame clock.</summary>
public sealed class DesktopLoadingSpinner : Control
{
    public static readonly StyledProperty<TimeSpan> ElapsedProperty =
        AvaloniaProperty.Register<DesktopLoadingSpinner, TimeSpan>(nameof(Elapsed));
    private static readonly IBrush Stroke = new SolidColorBrush(Color.Parse("#4318FF"));
    private const double ViewBoxSize = 43.63636363636364, StrokeWidth = 3.6363636363636367;
    private readonly EllipseGeometry circle = new(new Rect(ViewBoxSize - 20, ViewBoxSize - 20, 40, 40));

    static DesktopLoadingSpinner() => AffectsRender<DesktopLoadingSpinner>(ElapsedProperty);
    public DesktopLoadingSpinner()
    {
        Width = Height = 24; IsHitTestVisible = false; UseLayoutRounding = false;
    }
    public TimeSpan Elapsed { get => GetValue(ElapsedProperty); set => SetValue(ElapsedProperty, value); }
    public DesktopSpinnerFrame Frame
    {
        get
        {
            var phase = Math.Max(0, Elapsed.TotalMilliseconds) % 1400 / 1400;
            var firstHalf = phase < .5;
            var eased = CssEaseInOut(firstHalf ? phase * 2 : (phase - .5) * 2);
            return new(phase * 360, firstHalf ? 1 + 99 * eased : 100, firstHalf ? -15 * eased : -15 - 109 * eased);
        }
    }
    private static double CssEaseInOut(double progress)
    {
        // CSS cubic-bezier(.42,0,.58,1). Its x derivative is at least .87,
        // so Newton iteration converges without the loose KeySpline tolerance.
        var t = progress;
        for (var i = 0; i < 6; i++)
            t -= (((.52 * t - .78) * t + 1.26) * t - progress) / ((1.56 * t - 1.56) * t + 1.26);
        return t * t * (3 - 2 * t);
    }
    public override void Render(DrawingContext context)
    {
        var frame = Frame;
        var pen = new Pen { Brush = Stroke, Thickness = StrokeWidth, LineCap = PenLineCap.Round,
            DashStyle = new DashStyle([frame.DashLength / StrokeWidth, 200 / StrokeWidth], frame.DashOffset / StrokeWidth) };
        var transform = Matrix.CreateTranslation(-ViewBoxSize, -ViewBoxSize) * Matrix.CreateRotation(frame.RotationDegrees * Math.PI / 180)
            * Matrix.CreateTranslation(ViewBoxSize / 2, ViewBoxSize / 2) * Matrix.CreateScale(24 / ViewBoxSize, 24 / ViewBoxSize);
        using (context.PushTransform(transform)) context.DrawGeometry(null, pen, circle);
    }
}
