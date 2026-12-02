using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>Presents the existing workspace artifact and exact matching layout in the native editor.</summary>
public sealed class NativeTemplateInstancePresenter(WMTemplateInstanceDesignerSession session,NativePreviewBitmapCache cache) : IAsyncDisposable
{
    private NativePreviewBitmapCache.Lease? pixels;
    private TemplateCanvas? canvas;
    private long presentedVersion = -1;
    private bool disposed;
    public (int Width,int Height) SourceSize=>session.SourceSize;
    public long LatestVersion=>session.LatestVersion;
    public bool IsCurrent=>session.IsCurrent;
    public WMTemplateInstanceDesignerPreview? Current=>session.Current;
    public Task<WMTemplateInstanceDesignerPreview?> RenderAsync(WMCanvas draft,WMTemplateChangeSet change,CancellationToken token=default)=>session.RenderAsync(draft,change,token);
    public Task<WMPreTemplateProxy> AcquireDesignSourceAsync(CancellationToken token = default) => session.AcquireDesignSourceAsync(token);
    public Task CommitDirectAsync(WMCanvas draft, CancellationToken token = default) => session.CommitDirectAsync(draft, token);
    public bool Present(TemplateCanvas target,WMTemplateInstanceDesignerPreview preview)
    {
        if(disposed||preview.Version!=LatestVersion||preview.Artifact.TemplateLayout is not { } layout)return false;
        var next=cache.Acquire(preview.Artifact)??throw new IOException("实例预览暂不可用。");
        var presentation = session.TryAcquireScenePresentation(preview.Artifact.Fingerprint);
        try { target.PresentPreview(next.Bitmap,layout,preview.Version,presentation); presentation = null; }
        catch { presentation?.Dispose(); next.Dispose();throw; }
        if(canvas is not null&&!ReferenceEquals(canvas,target))canvas.ClearPreview();
        canvas=target;pixels?.Dispose();pixels=next;presentedVersion=preview.Version;return true;
    }
    public async Task CommitAsync(WMCanvas draft, CancellationToken token = default)
    {
        if (!disposed && session.IsCurrent && canvas is { } target)
        {
            // Renaming or locking a layer updates the document without queuing a canvas preview.
            var ready = session.HasCurrentPreview(draft)
                ? session.Current
                : await session.RenderAsync(draft, WMTemplateChangeSet.Initial(), token);
            token.ThrowIfCancellationRequested();
            if (session.IsCurrent && (ready is null || presentedVersion != ready.Version && !Present(target, ready)))
                throw new InvalidOperationException("最新实例预览尚未完成，暂不能应用。");
        }
        await session.CommitAsync(draft, token);
    }
    public async ValueTask DisposeAsync()
    {
        if(disposed)return;disposed=true;canvas?.ClearPreview();canvas=null;pixels?.Dispose();pixels=null;await session.DisposeAsync();
    }
}
