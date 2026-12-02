using Avalonia;
using Avalonia.Input;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

public sealed partial class DesignerLayerTree
{
    private Func<Type, string?, int, Task>? componentDropRequested;
    private Type? componentDragType;
    private bool HasActiveDrop => dragging || componentDragType is not null;

    public Func<Type, string?, int, Task>? ComponentDropRequested
    {
        get => componentDropRequested;
        set
        {
            EndComponentDrop();
            componentDropRequested = value;
            DragDrop.SetAllowDrop(this, !MobileStyle && value is not null);
        }
    }

    private void RegisterComponentDropHandlers()
    {
        DragDrop.AddDragEnterHandler(this, UpdateComponentDrop);
        DragDrop.AddDragOverHandler(this, UpdateComponentDrop);
        DragDrop.AddDragLeaveHandler(this, (_, _) => EndComponentDrop());
        DragDrop.AddDropHandler(this, DropComponent);
    }

    private void UpdateComponentDrop(object? sender, DragEventArgs e)
    {
        if (componentDropRequested is null || !TemplateComponentDrag.TryRead(e.DataTransfer, out var type))
        {
            EndComponentDrop();
            return;
        }

        if ((e.DragEffects & DragDropEffects.Copy) == 0 || !CanEdit || dragPointer is not null)
        {
            EndComponentDrop();
            e.DragEffects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        componentDragType = type;
        lastPoint = e.GetPosition(this);
        UpdateCandidate(lastPoint);
        scrollTimer.Start();
        e.DragEffects = candidate is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private async void DropComponent(object? sender, DragEventArgs e)
    {
        EndComponentDrop();
        if (componentDropRequested is not { } add || !TemplateComponentDrag.TryRead(e.DataTransfer, out var type)) return;

        var drop = (e.DragEffects & DragDropEffects.Copy) != 0 ? LocateComponentDrop(e.GetPosition(this), type) : null;
        e.DragEffects = drop is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
        if (drop is null || editor is not { } owner) return;

        try
        {
            CommitPendingRename();
            if (drop.Parent is { } parent && collapsed.Remove(parent)) Refresh(true);
            await add(type, drop.Parent, drop.Index);
            if (!disposed && ReferenceEquals(editor, owner)) Refresh();
        }
        catch (Exception ex)
        {
            if (!disposed) Failed?.Invoke(ex.Message);
        }
    }

    private DropCandidate? LocateComponentDrop(Point point, Type type)
    {
        if (!CanEdit || editor is null || dragPointer is not null || !IsEffectivelyVisible) return null;
        var drop = Locate(point);
        if (drop is null)
        {
            if (this.TranslatePoint(point, scroll) is not { } position || !new Rect(scroll.Bounds.Size).Contains(position))
                return null;
            var marker = slots.LastOrDefault(slot => slot.Parent is null).View ?? body.Children.FirstOrDefault() ?? body;
            drop = new(marker, null, editor.Draft.Children.Count, null, false);
        }
        return WMControlTree.CanAdd(editor.Draft, type, drop.Parent, drop.Index) ? drop : null;
    }

    private void EndComponentDrop()
    {
        if (componentDragType is null) return;
        componentDragType = null;
        refreshDropAfterLayout = false;
        scrollTimer.Stop();
        ClearCandidate();
    }
}
