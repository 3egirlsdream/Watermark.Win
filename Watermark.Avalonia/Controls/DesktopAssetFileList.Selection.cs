using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

internal sealed partial class DesktopAssetFileList
{
    private readonly Canvas selectionLayer = new() { IsHitTestVisible = false, IsVisible = false, ZIndex = 10 };
    private readonly Border selectionBox = new()
    {
        Background = new SolidColorBrush(StudioTheme.AccentColor, .18),
        BorderBrush = StudioTheme.Accent, BorderThickness = new Thickness(1)
    };
    private IPointer? selectionPointer;
    private Point selectionOrigin;
    public event Action<string[]>? BoxSelected;

    private void ConfigureBoxSelection()
    {
        selectionLayer.Children.Add(selectionBox);
        Children.Add(selectionLayer);
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (BoxSelected is null || items.Count == 0 || e.Pointer.Type != PointerType.Mouse ||
                e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
                e.Source is Visual visual && visual.GetSelfAndVisualAncestors().OfType<CheckBox>().Any()) return;
            selectionOrigin = e.GetPosition(this) + new Vector(horizontalOffset, offset);
            selectionPointer = e.Pointer;
        }, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (selectionPointer != e.Pointer) return;
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { EndBoxSelection(); return; }
            var rect = SelectionRect(e);
            if (!selectionLayer.IsVisible)
            {
                if (Math.Max(rect.Width, rect.Height) < 5) return;
                e.Pointer.Capture(this);
                selectionLayer.IsVisible = true;
            }
            Canvas.SetLeft(selectionBox, rect.X - horizontalOffset);
            Canvas.SetTop(selectionBox, rect.Y - offset);
            selectionBox.Width = rect.Width;
            selectionBox.Height = rect.Height;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (selectionPointer != e.Pointer) return;
            if (selectionLayer.IsVisible)
            {
                var rect = SelectionRect(e);
                var (first, end) = groups.Range(rect.Y, rect.Bottom);
                var selected = new List<string>();
                for (var index = first; index < end; index++)
                    if (TileBounds(index).Translate(new Vector(horizontalOffset, offset)).Intersects(rect)) selected.Add(items[index].Id);
                EndBoxSelection();
                e.Handled = true;
                BoxSelected?.Invoke(selected.ToArray());
            }
            else EndBoxSelection();
        }, RoutingStrategies.Tunnel);
        PointerCaptureLost += (_, e) => { if (ReferenceEquals(e.Source, this)) EndBoxSelection(); };
    }

    private Rect SelectionRect(PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        var end = new Point(Math.Clamp(p.X, 0, viewport.Width) + horizontalOffset, Math.Clamp(p.Y, 0, viewport.Height) + offset);
        // A horizontal or vertical sweep still intersects a row of photos.
        return new Rect(Math.Min(end.X, selectionOrigin.X), Math.Min(end.Y, selectionOrigin.Y),
            Math.Max(1, Math.Abs(end.X - selectionOrigin.X)), Math.Max(1, Math.Abs(end.Y - selectionOrigin.Y)));
    }

    private void EndBoxSelection()
    {
        var pointer = selectionPointer;
        selectionPointer = null;
        selectionLayer.IsVisible = false;
        if (pointer?.Captured == this) pointer.Capture(null);
    }
}
