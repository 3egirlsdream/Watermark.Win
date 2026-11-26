using Avalonia;
using Avalonia.Media;
using Avalonia.Skia;
using Watermark.Shared.Models;
using MediaColor = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private bool UsesDesktopSelectionShadow => DesktopDesignerViewport && !MobileStyle;

    private void DrawDesktopSelection(DrawingContext context, WMDesignSceneLayer selected)
    {
        var viewport = new Rect(Bounds.Size);
        var bounds = DesktopOverlayBounds(selected.Bounds);
        var matrix = SelectionMatrix(bounds);
        // Leave room for the handle shadows and the filter to reach the viewport at its edge.
        const double outset = 24;
        var clip = viewport.Inflate(outset);
        if (snapGuides.Count == 0)
        {
            var selection = new Rect(0, 0, bounds.Width, bounds.Height).TransformToAABB(matrix);
            if (!IsLocked(selected) && LiveControl(bounds.ControlId)?.Style.Position == WMPosition.Absolute)
                selection = selection.Union(new Rect(RotationPoint(bounds).Transform(matrix), new Size(1, 1)));
            clip = clip.Intersect(selection.Inflate(outset));
        }
        if (clip.Width <= 0 || clip.Height <= 0) return;

        var interacting = gestureBounds is not null;
        var color = interacting ? MediaColor.FromArgb(41, 15, 48, 92) : MediaColor.FromArgb(184, 255, 255, 255);
        var deviation = interacting ? 2f : 1f;
        WatermarkDrawingContext.DrawWithDropShadow(context, clip, new Vector(0, deviation), deviation, color, drawing =>
        {
            DrawSnapGuides(drawing);
            DrawSelection(drawing, selected);
        });
    }
}
