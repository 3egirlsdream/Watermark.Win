using Avalonia.Controls;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed class DesktopNewTemplateDialog:DesktopModalDialog<string>
{
    public NewTemplateForm Form{get;}
    public DesktopNewTemplateDialog(Window owner,Control backgroundContent,WMNativeTemplateLibraryHost library,IWMPhotoPicker? picker=null):this(owner,backgroundContent,new NewTemplateForm(library,picker??NativePhotoPicker.ForWindow(owner))){}
    public DesktopNewTemplateDialog(Window owner,Control backgroundContent,NewTemplateForm form)
        :base(owner,backgroundContent,form,400,"desktop-new-template","新建模板",false,form.Dispose,()=>form.PendingDisposal,form.RequestCancel,form.TryHandleBack)
    {
        Form = form;
        CycleFocus(() => [DialogTitleBar!.CloseButton, .. form.GetKeyboardOrder()], revealPadding: 4);
        form.Created += Complete;
        form.Canceled += () => Complete(null);
    }
}
