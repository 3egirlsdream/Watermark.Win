using Avalonia.Controls;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

public sealed class DesktopTemplateUploadDialog : DesktopModalDialog<bool>
{
    public DesktopTemplateUploadDialog(Window owner, Control background, DesktopTemplateUploadForm form)
        : base(owner, background, DesktopTemplateUploadForm.Scrollable(form), 420, "desktop-template-upload", "上传模板", false,
            form.Dispose, () => form.PendingDisposal, form.RequestClose)
    {
        CycleFocus(form.GetKeyboardOrder, revealPadding: 4);
        form.BusyChanged += busy => SetDialogCanClose(!busy);
        form.Finished += Complete;
    }

    public void KeepFocus()
    {
        if (IsOpen && !IsKeyboardFocusWithin) Frame.Focus();
    }
}
