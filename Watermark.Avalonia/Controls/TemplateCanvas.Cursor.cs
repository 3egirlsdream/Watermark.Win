using Avalonia;
using Avalonia.Input;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private enum PointerCursor { Default, Move, Horizontal, Vertical, DiagonalUp, DiagonalDown, Grab, Grabbing }

    private readonly Dictionary<PointerCursor, Cursor> desktopCursors = [];
    private readonly DesktopHandCursors desktopHandCursors = new();
    private Point? cursorPosition;
    private bool UsesDesktopCursor => DesktopDesignerViewport && !MobileStyle;
    private string? hoveredDesktopGrip;
    private string? hoveredDesktopLayer;
    private bool HidesDesktopSelection => UsesDesktopCursor && spacePressed;

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        TrackDesktopCursor(e);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (e.Pointer.Type == PointerType.Touch) return;
        cursorPosition = null;
        RefreshDesktopCursor();
    }

    private void TrackDesktopCursor(PointerEventArgs e)
    {
        if (!UsesDesktopCursor || e.Pointer.Type == PointerType.Touch) return;
        var point = e.GetPosition(this);
        cursorPosition = new Rect(Bounds.Size).Contains(point) ? point : null;
        RefreshDesktopCursor();
    }

    private void RefreshDesktopCursor()
    {
        if (!UsesDesktopCursor) return;
        var kind = GetDesktopCursor(out var grip, out var layer);
        if (hoveredDesktopGrip != grip || hoveredDesktopLayer != layer)
        {
            hoveredDesktopGrip = grip;
            hoveredDesktopLayer = layer;
            InvalidateVisual();
        }
        if (kind == PointerCursor.Default)
        {
            if (Cursor is not null) ClearValue(CursorProperty);
            return;
        }
        if (kind is PointerCursor.Grab or PointerCursor.Grabbing)
        {
            var hand = desktopHandCursors.Get(this, grabbing: kind == PointerCursor.Grabbing);
            if (!ReferenceEquals(Cursor, hand)) SetCurrentValue(CursorProperty, hand);
            return;
        }
        if (!desktopCursors.TryGetValue(kind, out var cursor))
        {
            cursor = CreateDesktopCursor(kind);
            desktopCursors.Add(kind, cursor);
        }
        if (!ReferenceEquals(Cursor, cursor)) SetCurrentValue(CursorProperty, cursor);
    }

    private PointerCursor GetDesktopCursor(out string? hoveredGrip, out string? hoveredLayer)
    {
        hoveredGrip = null;
        hoveredLayer = null;
        if (disposed || !IsEffectivelyEnabled || Editor is null || frame is null || touches.Count > 0)
            return PointerCursor.Default;
        var pointerIsInside = cursorPosition is { } position && new Rect(Bounds.Size).Contains(position);
        var point = cursorPosition.GetValueOrDefault();
        WMDesignSceneLayer? hit = null;
        if (pointerIsInside && !panning)
        {
            view = ViewMatrix();
            if (!spacePressed && SelectionLayer() is { } selected
                && IsLayerVisible(selected) && !IsLocked(selected))
                hoveredGrip = HitHandle(selected.Bounds, point, touch: false);
            if (hoveredGrip is null)
            {
                hit = HitLayer(point, touch: false);
                hoveredLayer = hit?.NodeId;
            }
        }
        if (activePointer is { Type: not PointerType.Touch })
        {
            if (panning) return PointerCursor.Grabbing;
            if (gestureBounds is { } active)
            {
                if (handle == "rotate") return PointerCursor.Grabbing;
                if (handle is not null) return CursorForHandle(handle, VisualRotationAngle(active));
                return PointerCursor.Move;
            }
        }
        if (!pointerIsInside) return PointerCursor.Default;
        if (spacePressed) return PointerCursor.Grab;

        if (hoveredGrip is not null && SelectionLayer() is { } selectedForCursor)
            return CursorForHandle(hoveredGrip, VisualRotationAngle(selectedForCursor.Bounds));
        return hit is not null && !IsLocked(hit) ? PointerCursor.Move : PointerCursor.Default;
    }

    private double VisualRotationAngle(WMDesignBounds bounds)
    {
        if (frame is null) return 0;
        var matrix = World(bounds, useOverlayBounds: true) * ViewMatrix();
        return Math.Atan2(matrix.M12, matrix.M11) * 180 / Math.PI;
    }

    private static PointerCursor CursorForHandle(string grip, double rotationDegrees = 0)
    {
        if (grip == "rotate") return PointerCursor.Grab;
        var baseAngle = grip switch
        {
            "e" or "w" => 0d,
            "ne" or "sw" => -45d,
            "n" or "s" => 90d,
            "nw" or "se" => 45d,
            _ => double.NaN
        };
        if (double.IsNaN(baseAngle)) return PointerCursor.Default;
        var total = ((baseAngle + rotationDegrees) % 180 + 180) % 180;
        return total switch
        {
            < 22.5 or >= 157.5 => PointerCursor.Horizontal,
            < 67.5 => PointerCursor.DiagonalDown,
            < 112.5 => PointerCursor.Vertical,
            _ => PointerCursor.DiagonalUp
        };
    }

    private static Cursor CreateDesktopCursor(PointerCursor kind) =>
        new(kind switch
        {
            PointerCursor.Move => StandardCursorType.SizeAll,
            PointerCursor.Horizontal => StandardCursorType.SizeWestEast,
            PointerCursor.Vertical => StandardCursorType.SizeNorthSouth,
            PointerCursor.DiagonalUp => StandardCursorType.TopRightCorner,
            PointerCursor.DiagonalDown => StandardCursorType.TopLeftCorner,
            _ => StandardCursorType.Arrow
        });
}
