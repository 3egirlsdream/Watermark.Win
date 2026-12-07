using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private static readonly IBrush selectionBrush = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#2563EB"));
    private static readonly IBrush lockedBrush = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#F59E0B"));
    private static readonly Pen lockedSelectionPen = new(lockedBrush, 1.5, new DashStyle([4, 3], 0));
    private static readonly Pen collageFramePen = new(new SolidColorBrush(global::Avalonia.Media.Color.Parse("#6090E8")), 1.4, new DashStyle([5, 3], 0));
    private static readonly IBrush collageFrameFill = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#0B2463D4"));
    private static readonly IBrush collageFrameIconBrush = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#5B82C4"));
    private static readonly Pen emptyContainerPen = new(new SolidColorBrush(global::Avalonia.Media.Color.Parse("#7094A3B8")), 1, new DashStyle([4, 4], 0));
    private static readonly IBrush stageDotBrush = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#1FFFFFFF"));
    private static readonly IBrush checkerLightBrush = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#F8FAFC"));
    private static readonly IBrush checkerDarkBrush = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#E2E8F0"));
    private static readonly IBrush hudBackgroundBrush = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#EB0F172A"));
    private static readonly Pen hudBorderPen = new(new SolidColorBrush(global::Avalonia.Media.Color.Parse("#33FFFFFF")), 1);
    private static readonly Pen selectionEdgeHalo = new(new SolidColorBrush(global::Avalonia.Media.Color.Parse("#DBFFFFFF")), .5);
    private static readonly BoxShadows handleShadow = new(new BoxShadow { Color = global::Avalonia.Media.Color.Parse("#380A2D60"), OffsetY = 1, Blur = 3 });
    private static readonly BoxShadows rotationShadow = new(new BoxShadow { Color = global::Avalonia.Media.Color.Parse("#380A2D60"), OffsetY = 2, Blur = 5 });
    private static readonly IBrush handleHoverBrush = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#292563EB"));
    private static readonly Pen layerHoverOutline = new(new SolidColorBrush(global::Avalonia.Media.Color.Parse("#B82563EB")), 1);
    // CSS blur 5 has sigma 2.5. Avalonia's Skia shadow converts blur to sigma.
    private static readonly BoxShadows handleHoverShadow = new(new BoxShadow { Color = global::Avalonia.Media.Color.Parse("#380A2D60"), OffsetY = 2, Blur = 6.928 });
    // Soft elevated shadow around canvas paper on dark studio stage.
    private static readonly BoxShadows desktopPaperShadow = BoxShadows.Parse("0 16 48 #66000000, 0 0 0 1 #33FFFFFF");
    private const double DesktopRotationRadius = 5.5;

    private Size ResizeHandleSize(string name) => MobileStyle ? new Size(16, 16) : name switch
    {
        "w" or "e" => new Size(6, 12),
        "n" or "s" => new Size(12, 6),
        _ => new Size(9, 9)
    };

    private double ResizeHandleRadius(string name) => MobileStyle ? 8 : name.Length == 1 ? 3 : 2;

    private string? HitHandle(WMDesignBounds bounds, Point point, bool touch)
    {
        if (ShowsMoveGrip(bounds) && MoveGrip(DesktopOverlayBounds(bounds)).Contains(point)) return "move";
        if (CollagePhotoPreview && collageFrameNumbers.ContainsKey(bounds.ControlId)) return null;
        bounds = DesktopOverlayBounds(bounds);
        var matrix = SelectionMatrix(bounds);
        var useVisibleGrip = DesktopDesignerViewport && !MobileStyle && !touch;
        var inverseRotation = useVisibleGrip ? Matrix.CreateRotation(-Math.Atan2(matrix.M12, matrix.M11)) : Matrix.Identity;
        var radius = touch || MobileStyle ? 22 : 9;
        return Handles(bounds)
            .Select(candidate => (candidate.Name, Offset: (Vector)(point - candidate.Point.Transform(matrix))))
            .Where(candidate => IsInsideHandle(candidate.Name, candidate.Offset))
            .OrderBy(candidate => candidate.Offset.SquaredLength)
            .FirstOrDefault().Name;

        bool IsInsideHandle(string name, Vector offset)
        {
            if (!useVisibleGrip) return offset.SquaredLength < radius * radius;
            if (name == "rotate") return offset.SquaredLength <= DesktopRotationRadius * DesktopRotationRadius;
            var local = ((Point)offset).Transform(inverseRotation);
            var size = ResizeHandleSize(name);
            var corner = ResizeHandleRadius(name);
            var x = Math.Max(0, Math.Abs(local.X) - size.Width / 2 + corner);
            var y = Math.Max(0, Math.Abs(local.Y) - size.Height / 2 + corner);
            return x * x + y * y <= corner * corner;
        }
    }

    private WMDesignBounds DesktopOverlayBounds(WMDesignBounds bounds)
    {
        if (!DesktopDesignerViewport || MobileStyle)
            return bounds;

        // The WebView overlay has a 1 DIP CSS minimum before layer transforms.
        // Size gestures still start from the authoritative scene dimensions.
        var minimum = 1 / zoom;
        return bounds.Width < minimum || bounds.Height < minimum
            ? bounds with { Width = Math.Max(bounds.Width, minimum), Height = Math.Max(bounds.Height, minimum) }
            : bounds;
    }

    private Matrix SelectionMatrix(WMDesignBounds bounds)
    {
        var world = World(bounds, useOverlayBounds: true);
        // Match Moveable's integer ancestor offsets for axis-aligned lines and
        // selection boxes that use the overlay's minimum size.
        if (DesktopDesignerViewport && !MobileStyle
            && (LiveControl(bounds.ControlId) is WMLine || Math.Min(bounds.Width, bounds.Height) <= 1 / zoom)
            && Math.Abs(world.M12) < 1e-12 && Math.Abs(world.M21) < 1e-12)
            world = World(bounds, roundOrigins: true, useOverlayBounds: true);
        return world * view;
    }

    private Point RotationPoint(WMDesignBounds bounds)
    {
        var matrix = World(bounds, useOverlayBounds: true) * ViewMatrix();
        var top = new Point(bounds.Width / 2, 0).Transform(matrix);
        var direction = new Vector(-matrix.M21, -matrix.M22);
        if (DesktopDesignerViewport && !MobileStyle)
        {
            // Nonuniform ancestor transforms can skew the box. Keep the stem
            // perpendicular to the top edge in the viewport.
            var normal = new Vector(matrix.M12, -matrix.M11);
            direction = Vector.Dot(normal, direction) < 0 ? -normal : normal;
        }
        var handlePoint = top + direction / Math.Max(.000001, direction.Length) * 40;
        return handlePoint.Transform(matrix.Invert());
    }

    private void DrawDesktopHoveredLayers(DrawingContext context, string? selectedId)
    {
        // Never paint stale frozen hover outlines while actively dragging, rotating, or resizing.
        if (IsInteracting || hoveredDesktopLayer is not { } hoveredId || PresentationFrame is not { } scene) return;
        var layer = scene.Layers.FirstOrDefault(candidate => candidate.NodeId == hoveredId);
        while (layer is not null)
        {
            if (layer.NodeId != selectedId)
            {
                var rawBounds = resizePresentation is { LiveBounds.Count: > 0 } held
                    && held.LiveBounds.TryGetValue(layer.NodeId, out var live)
                    ? live
                    : layer.Bounds;
                var bounds = DesktopOverlayBounds(rawBounds);
                var rect = new Rect(0, 0, bounds.Width * zoom, bounds.Height * zoom);
                var matrix = Matrix.CreateScale(1 / zoom, 1 / zoom) * World(bounds, useOverlayBounds: true) * view;
                using (context.PushTransform(matrix))
                    context.DrawRectangle(null, layerHoverOutline, rect.Inflate(1.5));
            }
            // A hovered nested overlay also matches :hover on its ancestors in WebView2.
            layer = layer.ParentId is { } parentId
                ? scene.Layers.FirstOrDefault(candidate => candidate.NodeId == parentId)
                : null;
        }
    }

    private static void DrawDesktopGripHover(DrawingContext context, Rect grip, double radius)
    {
        const double spread = 4;
        // CSS keeps the shadow corner tighter when its spread exceeds the grip radius.
        var shadowRadius = radius + spread * (1 + Math.Pow(Math.Min(0, radius / spread - 1), 3));
        context.DrawRectangle(Brushes.Transparent, null, grip, radius, radius, handleHoverShadow);
        context.DrawRectangle(handleHoverBrush, null, grip.Inflate(spread), shadowRadius, shadowRadius);
    }

    // Adorners use viewport pixels. Scaling or rotating a parent must not scale
    // the visible grips, their outlines, or the forty-pixel rotation stem.
    private void DrawSelection(DrawingContext context, WMDesignSceneLayer selected)
    {
        var bounds = DesktopOverlayBounds(selected.Bounds); var matrix = SelectionMatrix(bounds);
        var corners = ProjectCorners(bounds, matrix);
        var locked = IsLocked(selected);
        var pen = locked ? lockedSelectionPen : new Pen(selectionBrush, 1);
        for (var index = 0; index < corners.Length; index++)
        {
            var start = corners[index];
            var end = corners[(index + 1) % corners.Length];
            if (!locked && UsesDesktopSelectionShadow) DrawDesktopSelectionEdge(context, start, end);
            else context.DrawLine(pen, start, end);
        }
        if (locked)
        {
            DrawLockedBadge(context, corners);
            return;
        }
        if (ShowsMoveGrip(bounds)) DrawMoveGrip(context, bounds);
        if (CollagePhotoPreview && collageFrameNumbers.ContainsKey(selected.NodeId)) return;
        Point? rotationCenter = null;
        var desktopGuides = HasDesktopAlignmentGuides;
        var showGripHover = lastDragMove is null;
        if (LiveControl(bounds.ControlId)?.Style.Position == WMPosition.Absolute)
        {
            rotationCenter = RotationPoint(bounds).Transform(matrix);
            // The rotation group is behind the guides; resize handles remain above them.
            if (desktopGuides) DrawRotationHandle(rotationCenter.Value);
        }
        if (desktopGuides) DrawDesktopAlignmentGuides(context, bounds);
        var handleRotation = Matrix.CreateRotation(Math.Atan2(matrix.M12, matrix.M11));
        foreach (var (name, point) in Handles(bounds, includeRotation: false))
        {
            var center = point.Transform(matrix);
            var size = ResizeHandleSize(name);
            var radius = ResizeHandleRadius(name);
            var border = MobileStyle ? 2 : 1.5;
            var grip = new Rect(-size.Width / 2, -size.Height / 2, size.Width, size.Height);
            var hovered = showGripHover && hoveredDesktopGrip == name;
            using (context.PushTransform(handleRotation * Matrix.CreateTranslation(center.X, center.Y)))
            {
                if (hovered) DrawDesktopGripHover(context, grip, radius);
                context.DrawRectangle(Brushes.White, new Pen(selectionBrush, border),
                    grip.Deflate(border / 2), radius - border / 2, radius - border / 2, hovered ? default : handleShadow);
            }
        }
        if (!desktopGuides && rotationCenter is { } rotation)
            DrawRotationHandle(rotation);

        void DrawRotationHandle(Point rotation)
        {
            context.DrawLine(pen, new Point(bounds.Width / 2, 0).Transform(matrix), rotation);
            var radius = MobileStyle ? 11 : DesktopRotationRadius;
            var grip = new Rect(rotation.X - radius, rotation.Y - radius, radius * 2, radius * 2);
            var hovered = showGripHover && hoveredDesktopGrip == "rotate";
            if (hovered) DrawDesktopGripHover(context, grip, radius);
            context.DrawRectangle(selectionBrush, new Pen(Brushes.White, 2), grip.Deflate(1), radius - 1, radius - 1, hovered ? default : rotationShadow);
            if (!hovered) context.DrawEllipse(null, pen, rotation, radius + .5, radius + .5);
        }

    }

    private static void DrawDesktopSelectionEdge(DrawingContext context, Point start, Point end)
    {
        var edge = (Vector)(end - start);
        // Moveable paints each side in order, including the half-DIP extension
        // at its ends and an outer white shadow that can overlap the prior side.
        var rect = new Rect(-.5, -.5, edge.Length + 1, 1);
        using (context.PushTransform(Matrix.CreateRotation(Math.Atan2(edge.Y, edge.X)) * Matrix.CreateTranslation(start.X, start.Y)))
        {
            context.DrawRectangle(null, selectionEdgeHalo, rect.Inflate(.25));
            context.DrawRectangle(selectionBrush, null, rect);
        }
    }

    private static Point[] ProjectCorners(WMDesignBounds bounds, Matrix matrix) =>
    [
        default(Point).Transform(matrix), new Point(bounds.Width, 0).Transform(matrix),
        new Point(bounds.Width, bounds.Height).Transform(matrix), new Point(0, bounds.Height).Transform(matrix)
    ];

    private static void DrawStudioStageGrid(DrawingContext context, Rect viewport)
    {
        const double step = 24;
        for (var y = step / 2; y < viewport.Height; y += step)
            for (var x = step / 2; x < viewport.Width; x += step)
                context.FillRectangle(stageDotBrush, new Rect(x - 0.75, y - 0.75, 1.5, 1.5));
    }

    private bool IsTransparentTemplateBackground()
    {
        var bg = Editor?.Draft.BackgroundColor;
        if (string.IsNullOrWhiteSpace(bg)) return true;
        return WMTemplateColor.TryParse(bg, out var parsed) && parsed.Alpha < 255;
    }

    private static void DrawTransparencyCheckerboard(DrawingContext context, Rect paperRect)
    {
        using var clip = context.PushClip(paperRect);
        context.FillRectangle(checkerLightBrush, paperRect);
        const double tile = 10;
        var cols = (int)Math.Ceiling(paperRect.Width / tile);
        var rows = (int)Math.Ceiling(paperRect.Height / tile);
        for (var r = 0; r < rows; r++)
            for (var c = (r & 1); c < cols; c += 2)
                context.FillRectangle(checkerDarkBrush, new Rect(paperRect.X + c * tile, paperRect.Y + r * tile, tile, tile));
    }

    private void DrawEmptyContainerWireframes(DrawingContext context, Rect surface, string? selectedId)
    {
        if (PresentationFrame is not { } scene || Editor is null) return;
        using var clip = context.PushClip(surface.TransformToAABB(view));
        foreach (var layer in scene.Layers)
        {
            var frameNumber = collageFrameNumbers.GetValueOrDefault(layer.NodeId, -1);
            if ((frameNumber < 0 && layer.NodeId == selectedId) || !IsLayerVisible(layer)) continue;
            if (LiveControl(layer.NodeId) is not WMContainer container) continue;
            if (container.Controls.Count > 0) continue;
            if (!string.IsNullOrWhiteSpace(container.Path)) continue;
            if (container.ContainerProperties is { EnableGaussianBlur: true, GaussianDeep: > 0 } or { EnableShadow: true }) continue;
            if (WMTemplateColor.TryParse(container.BackgroundColor, out var color) && color.Alpha >= 24) continue;
            var bounds = DesktopOverlayBounds(layer.Bounds);
            if (bounds.Width * zoom < 4 || bounds.Height * zoom < 4) continue;
            var corners = ProjectCorners(bounds, World(bounds, useOverlayBounds: true) * view);
            if (frameNumber >= 0)
            {
                var width = bounds.Width * zoom;
                var height = bounds.Height * zoom;
                var frameFillGeo = new StreamGeometry();
                using (var geo = frameFillGeo.Open())
                {
                    geo.BeginFigure(corners[0], true);
                    geo.LineTo(corners[1]);
                    geo.LineTo(corners[2]);
                    geo.LineTo(corners[3]);
                    geo.EndFigure(true);
                }
                context.DrawGeometry(collageFrameFill, null, frameFillGeo);

                var center = new Point(corners.Average(c => c.X), corners.Average(c => c.Y));
                if (width >= 56 && height >= 44)
                {
                    var indexText = new FormattedText((frameNumber + 1).ToString(CultureInfo.InvariantCulture),
                        CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface(StudioTheme.UiFont, FontStyle.Normal, FontWeight.SemiBold), 10, StudioTheme.Accent);
                    var topLeft = new Point(corners.Min(c => c.X) + 8, corners.Min(c => c.Y) + 8);
                    var numSize = Math.Max(20, indexText.Width + 10);
                    var numRect = new Rect(topLeft.X, topLeft.Y, numSize, 20);
                    context.DrawRectangle(StudioTheme.AccentSoft, null, numRect, 6, 6);
                    context.DrawText(indexText, new Point(numRect.X + (numRect.Width - indexText.Width) / 2, numRect.Y + (numRect.Height - indexText.Height) / 2));
                }

                var title = new FormattedText($"照片框 {frameNumber + 1}", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(StudioTheme.UiFont, FontStyle.Normal, FontWeight.SemiBold), 12, StudioTheme.InkPrimary);
                var subHint = new FormattedText(CollagePhotoPreview ? "点击选择照片" : "双击选图 · 拖动移位",
                    CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(StudioTheme.UiFont), 10, StudioTheme.InkSubtle);
                if (width >= Math.Max(title.Width, subHint.Width) + 28 && height >= 78)
                {
                    const double iconSize = 22;
                    var totalHeight = iconSize + 6 + title.Height + 2 + subHint.Height;
                    var topY = center.Y - totalHeight / 2;
                    using (context.PushTransform(Matrix.CreateScale(iconSize / 256d, iconSize / 256d)
                        * Matrix.CreateTranslation(center.X - iconSize / 2, topY)))
                        context.DrawGeometry(collageFrameIconBrush, null, emptyFrameIcon);
                    context.DrawText(title, new Point(center.X - title.Width / 2, topY + iconSize + 6));
                    context.DrawText(subHint, new Point(center.X - subHint.Width / 2, topY + iconSize + 6 + title.Height + 2));
                }
                else if (width >= title.Width + 14 && height >= title.Height + 10)
                {
                    var badge = new Rect(center.X - title.Width / 2 - 7, center.Y - title.Height / 2 - 4, title.Width + 14, title.Height + 8);
                    context.DrawRectangle(StudioTheme.CardSurface, new Pen(StudioTheme.Border, 1), badge, 6, 6);
                    context.DrawText(title, badge.TopLeft + new Vector(7, 4));
                }
            }
            for (var i = 0; i < 4; i++)
                context.DrawLine(frameNumber >= 0 ? collageFramePen : emptyContainerPen, corners[i], corners[(i + 1) % 4]);
        }
    }

    private static void DrawLockedBadge(DrawingContext context, Point[] corners)
    {
        var left = corners.Min(p => p.X);
        var top = corners.Min(p => p.Y);
        var text = new FormattedText("已锁定", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(StudioTheme.UiFont, FontStyle.Normal, FontWeight.SemiBold), 10, Brushes.White);
        var rect = new Rect(left, Math.Max(4, top - text.Height - 6), text.Width + 10, text.Height + 4);
        context.DrawRectangle(lockedBrush, null, rect, 4, 4);
        context.DrawText(text, new Point(rect.X + 5, rect.Y + 2));
    }

    private void DrawLiveGestureHud(DrawingContext context, WMDesignSceneLayer selected)
    {
        if (string.IsNullOrEmpty(liveGestureHud)) return;
        var bounds = DesktopOverlayBounds(selected.Bounds);
        var corners = ProjectCorners(bounds, SelectionMatrix(bounds));
        var centerX = (corners.Min(p => p.X) + corners.Max(p => p.X)) / 2;
        var bottomY = corners.Max(p => p.Y);
        var text = new FormattedText(liveGestureHud, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(StudioTheme.MonoFont, FontStyle.Normal, FontWeight.Medium), 11, Brushes.White);
        var width = text.Width + 16;
        var height = text.Height + 8;
        var x = Math.Clamp(centerX - width / 2, 8, Math.Max(8, Bounds.Width - width - 8));
        var y = bottomY + 14 + height <= Bounds.Height ? bottomY + 14 : Math.Max(8, corners.Min(p => p.Y) - height - 12);
        if (MobileStyle)
        {
            x = Math.Max(8, (Bounds.Width - width) / 2);
            y = 8;
        }
        var pill = new Rect(x, y, width, height);
        context.DrawRectangle(hudBackgroundBrush, hudBorderPen, pill, 6, 6);
        context.DrawText(text, new Point(pill.X + 8, pill.Y + 4));
    }
}
