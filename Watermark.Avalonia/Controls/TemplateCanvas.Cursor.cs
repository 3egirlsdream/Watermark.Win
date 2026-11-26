using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private enum PointerCursor { Default, Move, Horizontal, Vertical, DiagonalUp, DiagonalDown, Grab, Grabbing }

    private readonly Dictionary<PointerCursor, Cursor> desktopCursors = [];
    private Point? cursorPosition;
    private bool UsesDesktopCursor => DesktopDesignerViewport && !MobileStyle;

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
        var kind = GetDesktopCursor();
        if (kind == PointerCursor.Default)
        {
            if (Cursor is not null) ClearValue(CursorProperty);
            return;
        }
        if (!desktopCursors.TryGetValue(kind, out var cursor))
        {
            cursor = CreateDesktopCursor(kind);
            desktopCursors.Add(kind, cursor);
        }
        if (!ReferenceEquals(Cursor, cursor)) SetCurrentValue(CursorProperty, cursor);
    }

    private PointerCursor GetDesktopCursor()
    {
        if (disposed || !IsEffectivelyEnabled || Editor is null || frame is null || touches.Count > 0)
            return PointerCursor.Default;
        if (activePointer is { Type: not PointerType.Touch })
        {
            if (panning) return PointerCursor.Grabbing;
            if (gestureBounds is { } active)
            {
                if (handle == "rotate") return PointerCursor.Grabbing;
                if (handle is not null) return CursorForHandle(handle);
                return LiveControl(active.ControlId) is WMLine ? PointerCursor.Move : PointerCursor.Default;
            }
        }
        if (cursorPosition is not { } point) return PointerCursor.Default;
        if (spacePressed) return PointerCursor.Grab;

        view = ViewMatrix();
        var selected = frame.Layers.FirstOrDefault(layer => layer.NodeId == Editor.SelectedControlId);
        if (selected is not null && IsLayerVisible(selected) && !IsLocked(selected) && HitHandle(selected.Bounds, point, touch: false) is { } grip)
            return CursorForHandle(grip);
        var hit = HitLayer(point, touch: false);
        return hit is not null && LiveControl(hit.NodeId) is WMLine ? PointerCursor.Move : PointerCursor.Default;
    }

    private static PointerCursor CursorForHandle(string grip) => grip switch
    {
        "e" or "w" => PointerCursor.Horizontal,
        "n" or "s" => PointerCursor.Vertical,
        "ne" or "sw" => PointerCursor.DiagonalUp,
        "nw" or "se" => PointerCursor.DiagonalDown,
        "rotate" => PointerCursor.Grab,
        _ => PointerCursor.Default
    };

    private static Cursor CreateDesktopCursor(PointerCursor kind)
    {
        if (OperatingSystem.IsWindows() && kind is PointerCursor.Grab or PointerCursor.Grabbing)
        {
            var asset = kind == PointerCursor.Grab ? "hand_grab" : "hand_grabbing";
            using var stream = AssetLoader.Open(new Uri($"avares://Watermark.NativeUI/Assets/Cursors/{asset}.png"));
            using var image = new Bitmap(stream);
            return new Cursor(image, new PixelPoint(13, 13));
        }
        return new Cursor(kind switch
        {
            PointerCursor.Move => StandardCursorType.SizeAll,
            PointerCursor.Horizontal => StandardCursorType.SizeWestEast,
            PointerCursor.Vertical => StandardCursorType.SizeNorthSouth,
            PointerCursor.DiagonalUp => StandardCursorType.TopRightCorner,
            PointerCursor.DiagonalDown => StandardCursorType.TopLeftCorner,
            PointerCursor.Grab => StandardCursorType.Hand,
            PointerCursor.Grabbing => StandardCursorType.SizeAll,
            _ => StandardCursorType.Arrow
        });
    }
}
