using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Gallery;

namespace Watermark.MobileUI.Studios;

internal sealed class MobileRgbHistogramView : Control
{
    private static readonly IBrush Red = MobileVisuals.Brush("#B8EF4444");
    private static readonly IBrush Green = MobileVisuals.Brush("#B822C55E");
    private static readonly IBrush Blue = MobileVisuals.Brush("#C73B82F6");
    private MobileRgbHistogram? histogram;

    public MobileRgbHistogramView()
    {
        Width = 138;
        Height = 58;
        IsHitTestVisible = false;
        ClipToBounds = false;
        AutomationProperties.SetName(this, "RGB 直方图");
    }

    public void Present(MobileRgbHistogram? value)
    {
        histogram = value;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        FrostedGlassBackdrop.Draw(context, bounds, new CornerRadius(10),
            FrostedGlassTone.DarkGlass, FrostedShadowLevel.Floating, liveBlur: true, blurSigma: 14, dark: true);
        if (histogram is not { } rgb) return;
        Draw(rgb.Red, Red);
        Draw(rgb.Green, Green);
        Draw(rgb.Blue, Blue);

        void Draw(float[] values, IBrush brush)
        {
            var plot = bounds.Deflate(4);
            var path = new StreamGeometry();
            using (var points = path.Open())
            {
                points.BeginFigure(plot.BottomLeft, true);
                for (var index = 0; index < values.Length; index++)
                    points.LineTo(new Point(plot.X + plot.Width * index / (values.Length - 1), plot.Bottom - plot.Height * values[index]));
                points.LineTo(plot.BottomRight);
                points.EndFigure(true);
            }
            context.DrawGeometry(brush, null, path);
        }
    }
}
