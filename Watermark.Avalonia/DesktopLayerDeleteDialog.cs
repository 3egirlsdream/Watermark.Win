using Avalonia.Controls;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

internal sealed class DesktopLayerDeleteDialog : DesktopModalDialog<bool>
{
    protected override double HorizontalViewportInset => 16;

    private DesktopLayerDeleteDialog(Window owner, Control background, DesktopLayerDeleteForm form, bool fromInspector)
        : base(owner, background, new ScrollViewer { Content = form }, 360,
            "desktop-layer-delete", form.Heading, true, () => { }, () => Task.CompletedTask)
    {
        form.Completed += Complete;
        CycleButtonFocus(form.Commands);
    }

    public static async Task<bool> ConfirmAsync(Window owner, Grid overlayRoot, Control background,
        string name, int descendants, bool fromInspector)
    {
        var form = new DesktopLayerDeleteForm(name, descendants, fromInspector);
        await using var dialog = new DesktopLayerDeleteDialog(owner, background, form, fromInspector);
        overlayRoot.Children.Add(dialog);
        try { return await dialog.Result; }
        finally { overlayRoot.Children.Remove(dialog); }
    }
}
