using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private readonly Dictionary<string, int> collageFrameNumbers = new(StringComparer.Ordinal);

    private void DrawCollageRulers(DrawingContext context)
    {
        if (!DesktopDesignerViewport || Editor?.Draft.PosterManifest.Kind != WMTemplateKind.Collage || frame is null) return;
        const double band = 20;
        var layout = frame.ContentViewport;
        var origin = new Point(layout.X, layout.Y).Transform(view);
        var scale = zoom * layout.Width / Editor.Draft.CanvasSizing.ReferenceWidth;
        if (!double.IsFinite(scale) || scale <= 0) return;
        var power = Math.Pow(10, Math.Floor(Math.Log10(70 / scale)));
        var major = new[] { 1, 2, 5, 10 }.Select(n => n * power).First(n => n * scale >= 70);
        var minor = major / 5;
        var pen = new Pen(StudioTheme.InkMuted, 1);
        context.FillRectangle(StudioTheme.PanelSurface, new Rect(0, 0, Bounds.Width, band));
        context.FillRectangle(StudioTheme.PanelSurface, new Rect(0, 0, band, Bounds.Height));
        DrawAxis(true, origin.X, Bounds.Width);
        DrawAxis(false, origin.Y, Bounds.Height);

        void DrawAxis(bool horizontal, double offset, double extent)
        {
            var first = (int)Math.Ceiling((band - offset) / (minor * scale));
            var last = (int)Math.Floor((extent - offset) / (minor * scale));
            for (var i = first; i <= last; i++)
            {
                var position = offset + i * minor * scale;
                var large = i % 5 == 0;
                var tick = large ? 7 : 3;
                context.DrawLine(pen, horizontal ? new Point(position, band - tick) : new Point(band - tick, position),
                    horizontal ? new Point(position, band) : new Point(band, position));
                if (!large) continue;
                var label = new FormattedText((i * minor).ToString("0.##", CultureInfo.InvariantCulture),
                    CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(StudioTheme.MonoFont),
                    9, StudioTheme.InkSecondary);
                if (horizontal) context.DrawText(label, new Point(position + 2, 0));
                else
                {
                    using var transform = context.PushTransform(Matrix.CreateRotation(-Math.PI / 2) * Matrix.CreateTranslation(0, position - 2));
                    context.DrawText(label, new Point());
                }
            }
        }
    }
}
