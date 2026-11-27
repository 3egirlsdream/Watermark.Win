using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

public sealed class DesktopTemplateUploadDialog : DesktopModalDialog<bool>
{
    public DesktopTemplateUploadDialog(Window owner, Control background, DesktopTemplateUploadForm form)
        : base(owner, background, DesktopTemplateUploadForm.Scrollable(form), 420, "desktop-template-upload", "上传模板", false,
            form.Dispose, () => form.PendingDisposal, form.RequestClose)
    {
        Frame.CornerRadius = new CornerRadius(4);
        Frame.BoxShadow = new(new BoxShadow { OffsetY = 18, Blur = 45, Color = Color.Parse("#2E0F172A") });
        CycleFocus(form.GetKeyboardOrder, revealPadding: 4);
        form.Finished += Complete;
    }

    public void KeepFocus()
    {
        if (IsOpen && !IsKeyboardFocusWithin) Frame.Focus();
    }
}
