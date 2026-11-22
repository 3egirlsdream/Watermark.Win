#nullable enable
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

internal sealed record WMTemplateInstancePreviewProduct(WMWorkspacePreview Preview, IDisposable Lease);
public sealed record WMTemplateInstanceDesignerPreview(long Version, WMWorkspacePreview Artifact);

/// <summary>A temporary view of one photo's existing render graph. Rendering never changes workspace state or URL ownership.</summary>
public sealed class WMTemplateInstanceDesignerSession : IAsyncDisposable
{
    private readonly object gate = new();
    private readonly WMWorkspaceController controller;
    private readonly Func<bool> matches, matchesOwner;
    private readonly Func<WMWorkspaceTemplateEdit,long,CancellationToken,Task<WMTemplateInstancePreviewProduct>> render;
    private readonly Func<WMWorkspaceTemplateEdit,CancellationToken,Task> commit;
    private readonly CancellationTokenSource lifetime;
    private readonly HashSet<Task> pending = [];
    private CancellationTokenSource? latest;
    private IDisposable? artifactLease;
    private bool disposed, committing, completed;
    private long version;
    private Task? committingTask;
    public (int Width,int Height) SourceSize { get; }
    public long LatestVersion { get { lock (gate) return version; } }
    public bool IsCurrent => !disposed && !completed && matches();
    public WMTemplateInstanceDesignerPreview? Current { get; private set; }
    internal WMTemplateInstanceDesignerSession(WMWorkspaceController controller, Func<bool> matches, Func<bool> matchesOwner,
        Func<WMWorkspaceTemplateEdit,long,CancellationToken,Task<WMTemplateInstancePreviewProduct>> render,
        Func<WMWorkspaceTemplateEdit,CancellationToken,Task> commit, CancellationToken ownerToken, (int Width,int Height) sourceSize)
    {
        SourceSize = sourceSize;
        this.controller = controller; this.matches = matches; this.matchesOwner = matchesOwner; this.render = render; this.commit = commit;
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(ownerToken); controller.Changed += StateChanged;
    }
    private void StateChanged(WMWorkspaceState state) { lock (gate) { if (!disposed && !completed && (!matchesOwner() || !committing && !matches())) lifetime.Cancel(); } }
    public Task<WMTemplateInstanceDesignerPreview?> RenderAsync(WMCanvas canvas, WMTemplateChangeSet change, CancellationToken token = default)
    {
        var edit = WMWorkspaceTemplateEdit.FromCanvas(canvas, canvas.Path); CancellationTokenSource request; long requested;
        Task<WMTemplateInstanceDesignerPreview?> task;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this); if (completed || committing) throw new InvalidOperationException("模板编辑已结束。");
            latest?.Cancel(); latest = request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token); requested = ++version;
            task = Task.Run(RunAsync); pending.Add(task);
        }
        _ = ObserveAsync(task); return task;
        async Task<WMTemplateInstanceDesignerPreview?> RunAsync()
        {
            WMTemplateInstancePreviewProduct? product = null;
            try
            {
                if (change.Phase == WMTemplateChangePhase.Update) await Task.Delay(40,request.Token).ConfigureAwait(false);
                product = await render(edit, requested, request.Token).ConfigureAwait(false);
                lock (gate)
                {
                    if (disposed || request.IsCancellationRequested || requested != version || !matches()) return null;
                    var artifact = product.Preview; artifactLease?.Dispose(); artifactLease = product.Lease; product = null;
                    return Current = new(requested, artifact);
                }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested || !matches()) { return null; }
            finally { product?.Lease.Dispose(); lock (gate) { if (ReferenceEquals(latest,request)) latest = null; } request.Dispose(); }
        }
    }
    private async Task ObserveAsync(Task task) { try { await task.ConfigureAwait(false); } catch { } finally { lock (gate) pending.Remove(task); } }
    public Task CommitAsync(WMCanvas canvas, CancellationToken token = default)
    {
        var edit = WMWorkspaceTemplateEdit.FromCanvas(canvas,canvas.Path);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            if (committing || completed || !matches()) throw new OperationCanceledException("模板编辑会话已切换。",token);
            if (Current?.Version != version) throw new InvalidOperationException("最新实例预览尚未完成，暂不能应用。");
            committing = true; latest?.Cancel(); return committingTask = Task.Run(()=>CommitCoreAsync(edit,token));
        }
    }
    private async Task CommitCoreAsync(WMWorkspaceTemplateEdit edit, CancellationToken token)
    {
        try
        {
            Task[] tasks; lock (gate) tasks = pending.ToArray(); await Task.WhenAll(tasks).ConfigureAwait(false);
            token.ThrowIfCancellationRequested(); if (!matches()) throw new OperationCanceledException("模板编辑会话已切换。",token);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token,token); await commit(edit,linked.Token).ConfigureAwait(false);
            if (controller.State.ErrorMessage is { Length: > 0 } error) throw new InvalidOperationException(error);
            lock (gate) completed = true;
        }
        finally { lock (gate) committing = false; }
    }
    public async ValueTask DisposeAsync()
    {
        Task[] tasks; lock (gate) { if (disposed) return; disposed = true; lifetime.Cancel(); latest?.Cancel(); tasks = pending.Concat(committingTask is null ? [] : new[] { committingTask }).ToArray(); }
        controller.Changed -= StateChanged;
        try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch { /* Render/commit callers receive their own failure; disposal still releases every lease. */ }
        finally { lock (gate) { artifactLease?.Dispose(); artifactLease = null; Current = null; lifetime.Dispose(); } }
    }
}
