using Avalonia.Controls;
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
        form.Completed += Complete;
        CycleButtonFocus(form.Commands);
    }

    public void KeepFocus()
    {
        if (IsOpen && !IsKeyboardFocusWithin) Frame.Focus();
    }
}
