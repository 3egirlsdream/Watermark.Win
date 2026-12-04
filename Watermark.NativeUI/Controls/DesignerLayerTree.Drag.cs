using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

public sealed partial class DesignerLayerTree
{
    private static readonly Color InsertionColor = Color.Parse("#2F73CF");
    private static readonly Color ContainerOutlineColor = Color.Parse("#6D9DE0");
    private readonly DispatcherTimer hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly DispatcherTimer scrollTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private IPointer? dragPointer;
    private TopLevel? dragKeyScope;
    private Border? draggedRow;
    private string? draggedId, hoverId;
    private Point dragStart, lastPoint;
    private bool dragging;
    private bool desktopDragCursorActive;
    private bool refreshDropAfterLayout;
    private DropCandidate? candidate;
    private sealed record DropCandidate(Control View, string? Parent, int Index, string? IntoContainer, bool After);

    public bool MoveLayer(string controlId, string? parentId, int rawIndex) =>
        MoveLayer(controlId, parentId, rawIndex, expandDestination: true, joinFlow: false);

    private bool MoveLayer(string controlId, string? parentId, int rawIndex, bool expandDestination, bool joinFlow = false)
    {
        if (!CanEdit || !ValidateDrop(controlId, parentId, rawIndex, out var index, out var changesOrder)
            || !changesOrder || GetFrame() is not { } frame) return false;
        try
        {
            if (ReorderPhotoAssignments && Find(controlId) is { } source && IsPhotoFrame(source))
            {
                var draft = editor!.Draft;
                var destination = draft.Children[index].ID;
                editor.Mutate("调整照片顺序", () => WMCollageTemplate.MovePhoto(draft, controlId, destination),
                    WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint);
                editor.Select(destination);
                Refresh(true);
                return true;
            }
            var moved = false;
            var convertToFlow = joinFlow && parentId is not null;
            editor!.Mutate(convertToFlow ? "移入流式布局" : "移动图层", () =>
            {
                if (convertToFlow)
                {
                    moved = WMControlTree.Move(editor.Draft, controlId, parentId, index);
                    if (moved && WMControlTree.Find(editor.Draft, controlId) is { } movedNode)
                    {
                        movedNode.Style.Position = WMPosition.Static;
                        movedNode.Style.Top = null;
                        movedNode.Style.Right = null;
                        movedNode.Style.Bottom = null;
                        movedNode.Style.Left = null;
                        movedNode.Style.Transform = new WMTransform();
                    }
                }
                else
                {
                    moved = WMControlTree.MovePreservingVisualBounds(editor.Draft, controlId, parentId, index,
                        frame.Layers.Select(layer => layer.Bounds).ToArray(), frame.CanvasWidth, frame.CanvasHeight);
                }
            }, WMTemplateChangeKind.Layout | WMTemplateChangeKind.Order, [controlId]);
            if (moved)
            {
                if (expandDestination && parentId is not null) collapsed.Remove(parentId);
                editor.Select(controlId);
                Refresh(true);
            }
            return moved;
        }
        catch (Exception ex) { Failed?.Invoke(ex.Message); return false; }
    }

    private bool ValidateDrop(string id, string? parent, int rawIndex, out int index, out bool changesOrder)
    {
        index = rawIndex;
        changesOrder = false;
        if (editor is null || Find(id) is not { IsLocked: false } node || !WMControlTree.CanMove(editor.Draft, id, parent, out _)) return false;
        var target = parent is null ? editor.Draft.Children : ((WMContainer)Find(parent)!).Controls;
        if (rawIndex < 0 || rawIndex > target.Count) return false;
        if (ReorderPhotoAssignments && IsPhotoFrame(node))
        {
            // Interpret the tree's insertion marker among photo rows, leaving all frame geometry in place.
            if (parent is not null || node is not WMContainer source || string.IsNullOrEmpty(source.Path)) return false;
            var frames = target.Where(IsPhotoFrame).ToList();
            var from = frames.IndexOf(node);
            var to = target.Take(rawIndex).Count(IsPhotoFrame);
            if (from < to) to--;
            if (from < 0 || to < 0 || to >= frames.Count
                || frames.GetRange(Math.Min(from, to), Math.Abs(to - from) + 1).Any(f => f.IsLocked)) return false;
            index = target.IndexOf(frames[to]);
            changesOrder = from != to;
            return true;
        }
        var sourceIndex = target.IndexOf(node);
        if (sourceIndex >= 0 && sourceIndex < rawIndex) index--;
        changesOrder = sourceIndex != index;
        return true;
    }

    private bool focusRowOnRelease;

    private void StartDrag(string id, Border grip, PointerPressedEventArgs e, bool focusRow = false)
    {
        if (!CanEdit || dragPointer is not null || Find(id) is not { IsLocked: false } || e.Pointer.Type != PointerType.Touch && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || GetFrame() is null) return;
        EndDrag(); focusRowOnRelease = focusRow; draggedId = id; dragPointer = e.Pointer; dragStart = lastPoint = e.GetPosition(this);
        if (UsesWindowsDesktopStyle && e.Pointer.Type != PointerType.Touch) SetWindowsLayerGripPressed(grip);
        e.Pointer.Capture(this);
        if (!MobileStyle && TopLevel.GetTopLevel(this) is { } host)
        {
            // Preserve keyboard focus while the pointer is captured, including a live rename draft.
            dragKeyScope = host;
            host.AddHandler(KeyDownEvent, CancelDragOnEscape, RoutingStrategies.Tunnel);
        }
        else Focus();
        e.PreventGestureRecognition(); e.Handled = true;
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!ReferenceEquals(dragPointer, e.Pointer) || draggedId is null) return;
        lastPoint = e.GetPosition(this);
        if (!dragging && ((Vector)(lastPoint - dragStart)).Length < (e.Pointer.Type == PointerType.Touch ? 8 : 4)) return;
        if (!dragging)
        {
            dragging = true;
            lastDesktopPressDragged = true;
            if (!MobileStyle && !UsesWindowsDesktopStyle && e.Pointer.Type != PointerType.Touch)
            {
                desktopDragCursorActive = true;
                SetCurrentValue(CursorProperty, new Cursor(StandardCursorType.SizeAll));
            }
            if (!MobileStyle && rows.TryGetValue(draggedId, out var row))
            {
                draggedRow = row.View;
                draggedRow.Opacity = 0.55;
            }
        }
        UpdateCandidate(lastPoint); scrollTimer.Start(); e.Handled = true;
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (ReferenceEquals(dragPointer, e.Pointer))
        {
            var id = draggedId;
            var wasDragging = dragging;
            // WebView uses the last indicated target if the release has no hit and no intervening move cleared it.
            var drop = wasDragging ? Locate(e.GetPosition(this)) ?? (UsesWindowsDesktopStyle ? candidate : null) : null;
            EndDrag();
            if (!wasDragging)
            {
                if (!MobileStyle && (!UsesWindowsDesktopStyle || focusRowOnRelease) && id is not null && rows.TryGetValue(id, out var clicked))
                    clicked.View.Focus(NavigationMethod.Pointer);
            }
            else if (id is not null && drop is not null && CanEdit
                && ValidateDrop(id, drop.Parent, drop.Index, out _, out var changesOrder))
            {
                if (changesOrder)
                {
                    // Commit a pending name before the move. On Windows only the hover timer expands the destination.
                    if (!MobileStyle && renameBox is not null && GetFrame() is not null)
                        CommitPendingRename();
                    var joinFlow = drop.Parent is not null && e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                    PreserveWindowsLayerFocus(() => MoveLayer(id, drop.Parent, drop.Index, expandDestination: !UsesWindowsDesktopStyle, joinFlow: joinFlow));
                }
                else if (UsesWindowsDesktopStyle)
                    PreserveWindowsLayerFocus(() => editor!.Select(id));
            }
            e.Handled = true;
        }
        base.OnPointerReleased(e);
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { if (ReferenceEquals(dragPointer, e.Pointer)) EndDrag(); base.OnPointerCaptureLost(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        CancelDragOnEscape(this, e);
        base.OnKeyDown(e);
    }

    private void CancelDragOnEscape(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || dragPointer is null) return;
        EndDrag();
        e.Handled = true;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    { mobileMenu.IsOpen = false; CloseDesktopMenus(); EndDrag(); base.OnDetachedFromVisualTree(e); }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsEffectivelyEnabledProperty && !IsEffectivelyEnabled) { mobileMenu.IsOpen = false; CloseDesktopMenus(); EndDrag(); }
    }

    private DropCandidate? Locate(Point point)
    {
        if (this.TranslatePoint(point, scroll) is not { } position || !new Rect(scroll.Bounds.Size).Contains(position)) return null;
        foreach (var slot in slots)
            if (slot.View.TranslatePoint(default, this) is { } origin && new Rect(origin, slot.View.Bounds.Size).Contains(point))
                return new(slot.View, slot.Parent, slot.Index, null, false);
        foreach (var (id, row) in rows)
        {
            if (row.View.TranslatePoint(default, this) is not { } origin || !new Rect(origin, row.View.Bounds.Size).Contains(point)) continue;
            var fraction = (point.Y - origin.Y) / Math.Max(1, row.View.Bounds.Height);
            if (Find(id) is WMContainer container && !IsPhotoFrame(container) && fraction is >= .3 and <= .7)
                return new(row.View, id, container.Controls.Count, id, false);
            return new(row.View, row.Parent, row.Index + (fraction > .5 ? 1 : 0), null, fraction > .5);
        }
        // Keep the existing touch shortcut below the last root item, and enable it in the floating palette
        // so children can be dragged out of containers into the open space below the list.
        var lastChild = body.Children.LastOrDefault() ?? (Control)body;
        if ((MobileStyle || AllowRootTailDrop) && lastChild.TranslatePoint(new Point(0, lastChild.Bounds.Height), this) is { } end && point.Y >= end.Y)
            return new(slots.LastOrDefault(slot => slot.Parent is null).View ?? body, null, editor!.Draft.Children.Count, null, true);
        return null;
    }

    private void UpdateCandidate(Point point)
    {
        if (componentDragType is { } type)
        {
            PresentCandidate(LocateComponentDrop(point, type));
            return;
        }
        var next = CanEdit ? Locate(point) : null;
        if (next is not null && (draggedId is null
            || !ValidateDrop(draggedId, next.Parent, next.Index, out _, out var changesOrder)
            || (!changesOrder && !UsesWindowsDesktopStyle))) next = null;
        PresentCandidate(next);
    }

    private void PresentCandidate(DropCandidate? next)
    {
        if (Equals(next, candidate)) return;
        ClearCandidate(); candidate = next;
        if (next?.View is Border border)
        {
            if (MobileStyle)
            {
                border.Background = Brush("#E4EEFC"); border.BorderBrush = new SolidColorBrush(InsertionColor);
                border.BorderThickness = next.IntoContainer is not null ? new Thickness(1) : next.After ? new Thickness(0, 0, 0, 2) : new Thickness(0, 2, 0, 0);
            }
            else if (border.Child is Border line) line.Background = new SolidColorBrush(InsertionColor);
            else if (next.IntoContainer is not null)
            {
                border.Background = Brush("#E4EEFC");
                border.BoxShadow = new BoxShadows(new BoxShadow { IsInset = true, Spread = 1, Color = ContainerOutlineColor });
            }
            else border.BoxShadow = new BoxShadows(new BoxShadow { IsInset = true, OffsetY = next.After ? -2 : 2, Color = InsertionColor });
        }
        if (next?.IntoContainer is { } containerId && collapsed.Contains(containerId)) { hoverId = containerId; hoverTimer.Start(); }
    }
    private void ClearCandidate()
    {
        hoverTimer.Stop(); hoverId = null;
        if (candidate?.View is Border border)
        {
            if (!MobileStyle && border.Child is Border line) line.Background = null;
            else
            {
                border.BoxShadow = default;
                if (MobileStyle || candidate.IntoContainer is not null)
                {
                    if (MobileStyle) border.BorderThickness = new Thickness(0);
                    var rowId = rows.FirstOrDefault(item => ReferenceEquals(item.Value.View, border)).Key;
                    border.Background = rowId is not null && editor?.SelectedControlId == rowId ? Brush("#DFEAFA")
                        : !MobileStyle && border.IsPointerOver ? Brush("#EEF1F5") : Brushes.Transparent;
                }
            }
        }
        candidate = null;
    }
    private void ExpandHovered()
    {
        var id = hoverId; hoverTimer.Stop(); hoverId = null;
        if (!HasActiveDrop || id is null || !collapsed.Remove(id)) return;
        ClearCandidate();
        refreshDropAfterLayout = true;
        PreserveWindowsLayerFocus(() => Refresh(true));
    }
    private void AutoScroll()
    {
        if (!HasActiveDrop || this.TranslatePoint(lastPoint, scroll) is not { } point) return;
        if (componentDragType is not null && !new Rect(scroll.Bounds.Size).Contains(point)) return;
        var delta = point.Y < 28 ? -10 : point.Y > scroll.Bounds.Height - 28 ? 10 : 0;
        if (delta == 0) return;
        var next = Math.Clamp(scroll.Offset.Y + delta, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height));
        if (next == scroll.Offset.Y) return;
        refreshDropAfterLayout = true;
        scroll.Offset = new Vector(scroll.Offset.X, next);
    }

    private void RefreshDropAfterLayout()
    {
        if (!refreshDropAfterLayout) return;
        refreshDropAfterLayout = false;
        if (HasActiveDrop) UpdateCandidate(lastPoint);
    }
    private void EndDrag()
    {
        var hadInteraction = dragPointer is not null || componentDragType is not null;
        var pointer = dragPointer; dragPointer = null; draggedId = null; dragging = false; componentDragType = null; refreshDropAfterLayout = false;
        if (draggedRow is not null) { draggedRow.Opacity = 1; draggedRow = null; }
        if (desktopDragCursorActive) { desktopDragCursorActive = false; ClearValue(CursorProperty); }
        scrollTimer.Stop(); ClearCandidate();
        dragKeyScope?.RemoveHandler(KeyDownEvent, CancelDragOnEscape);
        dragKeyScope = null;
        ResetWindowsLayerGrip();
        if (ReferenceEquals(pointer?.Captured, this)) pointer!.Capture(null);
        if (hadInteraction && !disposed) InteractionEnded?.Invoke();
    }
}
