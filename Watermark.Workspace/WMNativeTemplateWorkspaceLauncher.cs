using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

/// <summary>Creates the same durable photo/poster workflows through the existing controller; no image processing lives here.</summary>
public sealed class WMNativeTemplateWorkspaceLauncher(WMNativeWorkspaceHost host)
{
    public async Task<string> LaunchAsync(WMCanvas canvas,IReadOnlyList<IWMPhotoImportSource> sources,string returnPath,CancellationToken token=default,bool keepOpen=false)
    {
        ArgumentNullException.ThrowIfNull(canvas);var slots=WMPosterAssetSlots.OrderedPhotoSlots(canvas).Count;
        if(slots>1&&sources.Count>slots)throw new InvalidOperationException($"该海报最多选择 {slots} 张照片。");
        if(slots>0&&sources.Count==0)throw new InvalidOperationException("请先选择照片。");
        string? id=null;
        try
        {
            token.ThrowIfCancellationRequested();var edit=WMWorkspaceTemplateEdit.FromCanvas(canvas,canvas.Path);
            if(slots==1)
            {
                // The session store stages the selection once. Initial template conversion runs
                // before preview publication, so no untemplated intermediate render is produced.
                id=await host.Sessions.CreateAsync(WMWorkspaceMode.Template,sources,canvas.ID,token,returnPath).ConfigureAwait(false);
                if(!await host.OpenWithTemplateAsync(id,edit,token).ConfigureAwait(false))throw new IOException("无法打开海报工作台。");
            }
            else
            {
                id=await host.Sessions.CreateEmptyAsync(WMWorkspaceMode.Template,returnPath,token).ConfigureAwait(false);
                if(!await host.OpenAsync(id,token).ConfigureAwait(false))throw new IOException("无法打开海报工作台。");
                await host.Controller.ApplyPosterAsync(edit,sources,imagesFirst:false,cancellationToken:token).ConfigureAwait(false);
            }
            if(host.Controller.State.ErrorMessage is {Length:>0} error)throw new IOException(error);
            token.ThrowIfCancellationRequested();if(!keepOpen)await host.Controller.CloseAsync().ConfigureAwait(false);return id;
        }
        catch
        {
            if(id is not null)
            {
                if(host.Controller.State.SessionId==id)try{await host.Controller.CloseAsync().ConfigureAwait(false);}catch{}
                await host.Sessions.DeleteAsync(id).ConfigureAwait(false);
            }
            throw;
        }
    }
}
