using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed class NewTemplateWindow:Window,IAsyncDisposable
{
    public NewTemplateForm Form{get;}
    public NewTemplateWindow(WMNativeTemplateLibraryHost library,IWMPhotoPicker? picker=null)
    {
        Title="新建模板";Width=400;SizeToContent=SizeToContent.Height;CanResize=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;SystemDecorations=SystemDecorations.None;ShowInTaskbar=false;
        Form=new NewTemplateForm(library,picker??new WindowPhotoPicker(this));Content=Form;
        Form.Created+=id=>Close(id);Form.Canceled+=()=>Close();Closing+=(_,_)=>Form.Dispose();
        KeyDown+=(_,e)=>{if(e.Key==Key.Escape){if(!Form.TryHandleBack())Form.RequestCancel();e.Handled=true;}};
    }
    public async ValueTask DisposeAsync(){Form.Dispose();await Form.PendingDisposal;}
    private sealed class WindowPhotoPicker(NewTemplateWindow owner):IWMPhotoPicker
    {
        public async Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken cancellationToken=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker)
        {cancellationToken.ThrowIfCancellationRequested();return await NativePhotoPicker.PickAsync(owner.StorageProvider,"选择默认主图");}
    }
}
