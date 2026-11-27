using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

public sealed class DesktopAccountDialog : DesktopModalDialog<bool>
{
    public DesktopAccountForm Form { get; }

    public DesktopAccountDialog(Window owner, Control background, DesktopAccountForm form)
        : base(owner, background, new ScrollViewer
        {
            Content = form,
            Padding = default,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
        }, 390, "desktop-account-dialog", "账号", false, form.Dispose, () => form.Disposed, form.RequestClose)
    {
        Form = form;
        Frame.CornerRadius = new CornerRadius(11);
        Frame.BoxShadow = new(new BoxShadow { OffsetY = 20, Blur = 58, Color = Color.Parse("#3D18202C") });
        CycleFocus(() => Form.GetVisualDescendants().OfType<Control>()
            .Where(control => control is Button or TextBox && control.Focusable
                && control.IsEffectivelyEnabled && control.IsEffectivelyVisible && KeyboardNavigation.GetIsTabStop(control))
            .ToArray());
        form.Finished += Complete;
    }

    public void KeepFocus()
    {
        if (IsOpen && !IsKeyboardFocusWithin) Frame.Focus();
    }
}
