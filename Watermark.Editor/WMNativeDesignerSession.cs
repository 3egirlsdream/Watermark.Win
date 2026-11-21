using SkiaSharp;
using Watermark.Shared.Models;

namespace Watermark.Editor;

public sealed record WMNativeDesignFrame(long Version, WMDesignSceneFrame Frame, SKBitmap Surface) : IDisposable
{
    public void Dispose() => Surface.Dispose();
}

/// <summary>Native adapter; all decoding, layout, painting and export stay in the shared scene.</summary>
public sealed class WMNativeDesignerSession(IWMDesignSceneRenderer renderer) : IAsyncDisposable
{
    private readonly object sync = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private IWMDesignSceneSession? scene;
    private CancellationTokenSource? latest;
    private long version;
    private bool disposed;
    private WMTemplateChangeKind pending = WMTemplateChangeKind.All;
    private readonly HashSet<string> pendingNodes = new(StringComparer.Ordinal);
    private bool pendingAllNodes = true;

    public WMDesignSceneMetricsSnapshot? Metrics => scene?.Metrics;
    public long LatestVersion { get { lock (sync) return version; } }

    public Task<WMNativeDesignFrame?> RenderAsync(WMCanvas canvas, WMTemplateChangeSet change,
        CancellationToken cancellationToken = default)
    {
        // Snapshot on the caller's UI thread before a newer gesture can mutate the draft.
        var snapshot = Global.ReadConfig(Global.CanvasSerialize(canvas));
        snapshot.Path = canvas.Path;
        snapshot.Exif = canvas.Exif.ToDictionary(pair => pair.Key,
            pair => new Dictionary<string, string>(pair.Value));
        CancellationTokenSource request;
        long requested;
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            latest?.Cancel();
            latest = request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            requested = ++version;
            pending |= change.Kind;
            if (change.NodeIds.Count == 0) pendingAllNodes = true;
            else pendingNodes.UnionWith(change.NodeIds);
        }
        return Task.Run(async () =>
        {
            var entered = false;
            try
            {
                await gate.WaitAsync(request.Token).ConfigureAwait(false);
                entered = true;
                WMTemplateChangeKind kind;
                string[] nodes;
                lock (sync)
                {
                    kind = pending;
                    nodes = pendingAllNodes ? [] : pendingNodes.ToArray();
                }
                if (scene is null)
                    scene = await renderer.OpenSessionAsync(snapshot, cancellationToken: request.Token).ConfigureAwait(false);
                else
                    await scene.UpdateAsync(snapshot, change with { Kind = kind, NodeIds = nodes },
                        WMDesignSceneQuality.Exact, request.Token).ConfigureAwait(false);
                if (scene is not IWMDesignSceneSurfaceSession native)
                    throw new NotSupportedException("场景渲染器未提供原生表面。");
                var surface = await native.CopySurfaceAsync(request.Token).ConfigureAwait(false);
                lock (sync)
                {
                    if (disposed || requested != version || request.IsCancellationRequested)
                    {
                        surface.Dispose();
                        return null;
                    }
                    pending = WMTemplateChangeKind.None;
                    pendingNodes.Clear();
                    pendingAllNodes = false;
                    return new WMNativeDesignFrame(requested, scene.CurrentFrame, surface);
                }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { return null; }
            finally
            {
                if (entered) gate.Release();
                lock (sync) { if (ReferenceEquals(latest, request)) latest = null; }
                request.Dispose();
            }
        });
    }

    // Flush only converges/encodes the current shared scene; callers first await their latest edit.
    public async Task<WMDesignRenderResult?> FlushAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return scene is null ? null : await scene.FlushAsync(cancellationToken).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            latest?.Cancel();
        }
        await gate.WaitAsync().ConfigureAwait(false);
        try { if (scene is not null) await scene.DisposeAsync().ConfigureAwait(false); }
        finally { gate.Release(); }
    }
}
