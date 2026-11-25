using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

internal sealed class DesktopDesignerExitDialog : DesktopModalDialog<bool>
{
    public DesktopDesignerExitDialog(Window owner, Control background, Func<Task<bool>> trySave)
        : this(owner, background, new DesktopDesignerExitForm(trySave))
    {
    }

    private DesktopDesignerExitDialog(Window owner, Control background, DesktopDesignerExitForm form)
        : base(owner, background, form, 420, "desktop-designer-exit", DesktopDesignerExitForm.Heading, true, () => { }, () => Task.CompletedTask)
    {
        Frame.Background = Brushes.White;
        Frame.BorderBrush = new SolidColorBrush(Color.Parse("#D7DDE6"));
        Frame.BorderThickness = new Thickness(1);
        Frame.CornerRadius = new CornerRadius(8);
        Frame.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 18, Blur = 48, Color = Color.Parse("#3D18202C") });
        form.Completed += Complete;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Tab || (e.KeyModifiers & ~KeyModifiers.Shift) != 0) return;
            form.MoveFocus(e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }
}
