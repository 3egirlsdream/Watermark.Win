using Avalonia;
using Avalonia.Media;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private static readonly IBrush selectionBrush = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#1769E0"));
    private static readonly BoxShadows handleShadow = new(new BoxShadow { Color = global::Avalonia.Media.Color.Parse("#380A2D60"), OffsetY = 1, Blur = 3 });
    private static readonly BoxShadows rotationShadow = new(new BoxShadow { Color = global::Avalonia.Media.Color.Parse("#380A2D60"), OffsetY = 2, Blur = 5 });
    // The 36 DIP CSS blur has sigma 18. Skia's box-shadow radius uses
    // sigma = 0.288675 × radius + 0.5 rather than half the radius.
    private static readonly BoxShadows desktopPaperShadow = BoxShadows.Parse("0 12 60.622 #331F2937, 0 0 0 1 #33525F70");

    private Point RotationPoint(WMDesignBounds bounds)
    {
        var matrix = World(bounds) * ViewMatrix();
        var top = new Point(bounds.Width / 2, 0).Transform(matrix);
        var direction = (Vector)(new Point(0, -1).Transform(matrix) - new Point().Transform(matrix));
        var handlePoint = top + direction / Math.Max(.000001, direction.Length) * 40;
        return handlePoint.Transform(matrix.Invert());
    }

    // Adorners use viewport pixels. Scaling or rotating a parent must not scale
    // the visible grips, their outlines, or the forty-pixel rotation stem.
    private void DrawSelection(DrawingContext context, WMDesignSceneLayer selected)
    {
        var bounds = selected.Bounds; var matrix = World(bounds) * view;
        var corners = new[] { new Point(), new Point(bounds.Width, 0), new Point(bounds.Width, bounds.Height), new Point(0, bounds.Height) }
            .Select(point => point.Transform(matrix)).ToArray();
        var pen = new Pen(selectionBrush, 1);
        for (var index = 0; index < corners.Length; index++) context.DrawLine(pen, corners[index], corners[(index + 1) % corners.Length]);
        if (IsLocked(selected)) return;
        Point? rotationCenter = null;
        var desktopGuides = HasDesktopDragGuides;
        if (LiveControl(bounds.ControlId)?.Style.Position == WMPosition.Absolute)
        {
            rotationCenter = RotationPoint(bounds).Transform(matrix);
            if (desktopGuides) DrawRotationStem(rotationCenter.Value);
        }
        if (desktopGuides) DrawDesktopDragGuides(context);
        foreach (var (name, point) in Handles(bounds, includeRotation: false))
        {
            var center = point.Transform(matrix);
            var width = MobileStyle ? 12 : name is "w" or "e" ? 6 : name is "n" or "s" ? 12 : 9;
            var height = MobileStyle ? 12 : name is "w" or "e" ? 12 : name is "n" or "s" ? 6 : 9;
            var radius = MobileStyle || name.Length == 1 ? 3 : 2;
            var border = MobileStyle ? 2 : 1.5;
            using (context.PushTransform(Matrix.CreateRotation(Math.Atan2(matrix.M12, matrix.M11)) * Matrix.CreateTranslation(center.X, center.Y)))
                context.DrawRectangle(Brushes.White, new Pen(selectionBrush, border),
                    new Rect(-(width - border) / 2, -(height - border) / 2, width - border, height - border), radius - border / 2, radius - border / 2, handleShadow);
        }
        if (rotationCenter is { } rotation)
        {
            if (!desktopGuides) DrawRotationStem(rotation);
            var radius = MobileStyle ? 6 : 5.5;
            var rect = new Rect(rotation.X - radius + 1, rotation.Y - radius + 1, (radius - 1) * 2, (radius - 1) * 2);
            context.DrawRectangle(selectionBrush, new Pen(Brushes.White, 2), rect, radius - 1, radius - 1, rotationShadow);
            context.DrawEllipse(null, pen, rotation, radius + .5, radius + .5);
        }

        void DrawRotationStem(Point rotation) => context.DrawLine(pen, new Point(bounds.Width / 2, 0).Transform(matrix), rotation);
    }
}
