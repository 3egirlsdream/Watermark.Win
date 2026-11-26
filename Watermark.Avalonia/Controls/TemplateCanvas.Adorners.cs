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

    private Size ResizeHandleSize(string name) => MobileStyle ? new Size(12, 12) : name switch
    {
        "w" or "e" => new Size(6, 12),
        "n" or "s" => new Size(12, 6),
        _ => new Size(9, 9)
    };

    private string? HitHandle(WMDesignBounds bounds, Point point, bool touch)
    {
        bounds = LineOverlayBounds(bounds);
        var matrix = World(bounds) * view;
        var useLineHandleBounds = DesktopDesignerViewport && !MobileStyle && !touch && LiveControl(bounds.ControlId) is WMLine;
        var inverseRotation = useLineHandleBounds ? Matrix.CreateRotation(-Math.Atan2(matrix.M12, matrix.M11)) : Matrix.Identity;
        var radius = touch || MobileStyle ? 22 : 9;
        return Handles(bounds)
            .Select(candidate => (candidate.Name, Offset: (Vector)(point - candidate.Point.Transform(matrix))))
            .Where(candidate => useLineHandleBounds && candidate.Name != "rotate"
                ? IsInsideResizeHandle(candidate.Name, ((Point)candidate.Offset).Transform(inverseRotation))
                : candidate.Offset.Length < radius)
            .OrderBy(candidate => candidate.Offset.Length)
            .FirstOrDefault().Name;
    }

    private bool IsInsideResizeHandle(string name, Point offset)
    {
        var size = ResizeHandleSize(name);
        return Math.Abs(offset.X) <= size.Width / 2 && Math.Abs(offset.Y) <= size.Height / 2;
    }

    private WMDesignBounds LineOverlayBounds(WMDesignBounds bounds)
    {
        if (!DesktopDesignerViewport || MobileStyle || LiveControl(bounds.ControlId) is not WMLine)
            return bounds;

        // The WebView overlay has a 1 DIP CSS minimum before layer transforms.
        // Size gestures still start from the authoritative scene dimensions.
        var minimum = 1 / zoom;
        return bounds.Width < minimum || bounds.Height < minimum
            ? bounds with { Width = Math.Max(bounds.Width, minimum), Height = Math.Max(bounds.Height, minimum) }
            : bounds;
    }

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
        var bounds = LineOverlayBounds(selected.Bounds); var matrix = World(bounds) * view;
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
        var handleRotation = Matrix.CreateRotation(Math.Atan2(matrix.M12, matrix.M11));
        foreach (var (name, point) in Handles(bounds, includeRotation: false))
        {
            var center = point.Transform(matrix);
            var size = ResizeHandleSize(name);
            var radius = MobileStyle || name.Length == 1 ? 3 : 2;
            var border = MobileStyle ? 2 : 1.5;
            using (context.PushTransform(handleRotation * Matrix.CreateTranslation(center.X, center.Y)))
                context.DrawRectangle(Brushes.White, new Pen(selectionBrush, border),
                    new Rect(-(size.Width - border) / 2, -(size.Height - border) / 2, size.Width - border, size.Height - border), radius - border / 2, radius - border / 2, handleShadow);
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
