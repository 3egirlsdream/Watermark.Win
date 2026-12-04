using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Watermark.MobileUI.Gallery;

namespace Watermark.MobileUI.Studios;

internal sealed class MobileRgbHistogramView : Control
{
    private static readonly IBrush Red = MobileVisuals.Brush("#A6F87171");
    private static readonly IBrush Green = MobileVisuals.Brush("#A66EE7A2");
    private static readonly IBrush Blue = MobileVisuals.Brush("#A67CB4FF");
    private static readonly IBrush Background = MobileVisuals.Brush("#CC20242C");
    private MobileRgbHistogram? histogram;

    public MobileRgbHistogramView()
    {
        Width = 132;
        Height = 70;
        IsHitTestVisible = false;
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
        context.DrawRectangle(Background, null, new RoundedRect(bounds, 8));
        if (histogram is not { } rgb) return;
        Draw(rgb.Red, Red);
        Draw(rgb.Green, Green);
        Draw(rgb.Blue, Blue);

        void Draw(float[] values, IBrush brush)
        {
            var plot = bounds.Deflate(6);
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
