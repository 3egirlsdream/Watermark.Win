using Avalonia;
using Avalonia.Input;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    /// <summary>Receives a root-layer drop in percentages of the canvas content viewport.</summary>
    public Func<Type, Point, Task>? ComponentDropRequested
    {
        get;
        set
        {
            field = value;
            if (value is null) ClearValue(DragDrop.AllowDropProperty);
            else DragDrop.SetAllowDrop(this, true);
        }
    }

    private void OnComponentDragOver(object? sender, DragEventArgs e)
    {
        if (!TemplateComponentDrag.TryRead(e.DataTransfer, out var type)) return;
        e.Handled = true;
        e.DragEffects = CanDropComponent(e, type, out _) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private async void OnComponentDrop(object? sender, DragEventArgs e)
    {
        if (!TemplateComponentDrag.TryRead(e.DataTransfer, out var type)) return;
        e.Handled = true;
        if (ComponentDropRequested is not { } drop || !CanDropComponent(e, type, out var position))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        // The native data transfer is available only during the routed event.
        e.DragEffects = DragDropEffects.Copy;
        Focus();
        await drop(type, position);
    }

    private bool CanDropComponent(DragEventArgs e, Type type, out Point contentPercent)
    {
        contentPercent = default;
        if (disposed || !UsesDesktopCursor || ComponentDropRequested is null || IsInteracting
            || !IsEffectivelyEnabled || !IsEffectivelyVisible || !IsHitTestVisible
            || Editor is not { IsTransactionActive: false } owner || !WMControlTree.CanAdd(owner.Draft, type, null)
            || frame is not { CanvasWidth: > 0, CanvasHeight: > 0 } current
            || (e.DragEffects & DragDropEffects.Copy) == 0)
            return false;

        var position = e.GetPosition(this);
        if (!new Rect(Bounds.Size).Contains(position) || !ViewMatrix().TryInvert(out var inverse)) return false;
        var paperPoint = position.Transform(inverse);
        if (!new Rect(0, 0, current.CanvasWidth, current.CanvasHeight).Contains(paperPoint)) return false;

        var content = current.ContentViewport;
        contentPercent = content is { Width: > 0, Height: > 0 }
            ? new Point(Math.Clamp((paperPoint.X - content.X) / content.Width * 100, 0, 100),
                Math.Clamp((paperPoint.Y - content.Y) / content.Height * 100, 0, 100))
            : new Point(paperPoint.X / current.CanvasWidth * 100, paperPoint.Y / current.CanvasHeight * 100);
        return true;
    }
}
