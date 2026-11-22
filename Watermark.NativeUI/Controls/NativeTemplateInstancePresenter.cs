using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>Presents the existing workspace artifact and exact matching layout in the native editor.</summary>
public sealed class NativeTemplateInstancePresenter(WMTemplateInstanceDesignerSession session,NativePreviewBitmapCache cache) : IAsyncDisposable
{
    private NativePreviewBitmapCache.Lease? pixels;
    private TemplateCanvas? canvas;
    private bool disposed;
    public (int Width,int Height) SourceSize=>session.SourceSize;
    public long LatestVersion=>session.LatestVersion;
    public bool IsCurrent=>session.IsCurrent;
    public WMTemplateInstanceDesignerPreview? Current=>session.Current;
    public Task<WMTemplateInstanceDesignerPreview?> RenderAsync(WMCanvas draft,WMTemplateChangeSet change,CancellationToken token=default)=>session.RenderAsync(draft,change,token);
    public bool Present(TemplateCanvas target,WMTemplateInstanceDesignerPreview preview)
    {
        if(disposed||preview.Version!=LatestVersion||preview.Artifact.TemplateLayout is not { } layout)return false;
        var next=cache.Acquire(preview.Artifact)??throw new IOException("实例预览暂不可用。");
        try { target.PresentPreview(next.Bitmap,layout,preview.Version); }
        catch { next.Dispose();throw; }
        if(canvas is not null&&!ReferenceEquals(canvas,target))canvas.ClearPreview();
        canvas=target;pixels?.Dispose();pixels=next;return true;
    }
    public Task CommitAsync(WMCanvas draft,CancellationToken token=default)=>session.CommitAsync(draft,token);
    public async ValueTask DisposeAsync()
    {
        if(disposed)return;disposed=true;canvas?.ClearPreview();canvas=null;pixels?.Dispose();pixels=null;await session.DisposeAsync();
    }
}
