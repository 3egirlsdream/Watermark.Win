using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

internal sealed class DesktopLayerDeleteDialog : DesktopModalDialog<bool>
{
    protected override double HorizontalViewportInset => 16;

    private DesktopLayerDeleteDialog(Window owner, Control background, DesktopLayerDeleteForm form, bool fromInspector)
        : base(owner, background, new ScrollViewer { Content = form }, 280,
            "desktop-layer-delete", form.Heading, true, () => { }, () => Task.CompletedTask)
    {
        Frame.Background = Brushes.White;
        Frame.BorderBrush = new SolidColorBrush(Color.Parse(fromInspector ? "#D2D8E0" : "#D3D9E1"));
        Frame.BorderThickness = new Thickness(1);
        Frame.Padding = new Thickness(17);
        Frame.CornerRadius = new CornerRadius(8);
        Frame.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 14, Blur = 34, Color = Color.Parse("#381E2734") });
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
