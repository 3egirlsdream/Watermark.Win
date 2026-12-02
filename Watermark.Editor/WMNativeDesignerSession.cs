using SkiaSharp;
using Watermark.Shared.Models;

namespace Watermark.Editor;

public sealed record WMNativeDesignFrame(long Version, WMDesignSceneFrame Frame, SKBitmap? Surface) : IDisposable
{
    private WMNativeScenePresentation? presentation;

    internal WMNativeDesignFrame(long version, WMDesignSceneFrame frame, SKBitmap? surface, WMNativeScenePresentation? presentation)
        : this(version, frame, surface) => this.presentation = presentation;

    public bool HasPresentation => Volatile.Read(ref presentation) is not null;

    public WMNativeScenePresentation? TakePresentation() => Interlocked.Exchange(ref presentation, null);

    public void Dispose()
    {
        TakePresentation()?.Dispose();
        Surface?.Dispose();
    }
}

/// <summary>Native adapter; all decoding, layout, painting and export stay in the shared scene.</summary>
public sealed class WMNativeDesignerSession(
    IWMDesignSceneRenderer renderer,
    bool retainNativePresentation = false,
    SKBitmap? preparedSource = null) : IAsyncDisposable
{
    private readonly object sync = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private SKBitmap? ownedPreparedSource = preparedSource?.Copy();
    private IWMDesignSceneSession? scene;
    private CancellationTokenSource? latest;
    private long version;
    private bool disposed;
    private WMTemplateChangeKind pending = WMTemplateChangeKind.All;
    private readonly HashSet<string> pendingNodes = new(StringComparer.Ordinal);
    private bool pendingAllNodes = true;

    public WMDesignSceneMetricsSnapshot? Metrics => scene?.Metrics;
    public long LatestVersion { get { lock (sync) return version; } }

    // Match the original canvas overlay at z-index 2. Descendants share their root's stacking order.
    public static bool IsAboveDesktopSelection(WMDesignSceneLayer layer) =>
        layer.IsVisible && layer.ParentId is null && layer.ZIndex > 2;

    public static bool IsBelowDesktopCanvasBase(WMDesignSceneLayer layer) =>
        layer.IsVisible && layer.ParentId is null && layer.ZIndex < 0;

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
                var wait = gate.WaitAsync(request.Token);
                await wait.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                if (wait.IsCanceled) return null;
                entered = true;
                if (request.IsCancellationRequested) return null;
                WMTemplateChangeKind kind;
                string[] nodes;
                lock (sync)
                {
                    kind = pending;
                    nodes = pendingAllNodes ? [] : pendingNodes.ToArray();
                }
                if (scene is null)
                {
                    var options = WMDesignSceneSessionOptions.Default with
                    {
                        RetainNativePresentation = retainNativePresentation,
                        DirectNativeSurfaces = retainNativePresentation
                    };
                    if (ownedPreparedSource is { } prepared && renderer is WMDesignSceneRenderer sceneRenderer)
                    {
                        scene = await sceneRenderer.TryOpenSessionFromBitmapAsync(snapshot, prepared, options, request.Token).ConfigureAwait(false);
                    }
                    else
                    {
                        scene = renderer is IWMDesignSceneRendererWithOptions configured
                            ? await configured.TryOpenSessionAsync(snapshot, null, options, request.Token).ConfigureAwait(false)
                            : await renderer.OpenSessionAsync(snapshot, cancellationToken: request.Token).ConfigureAwait(false);
                    }
                    if (scene is null) return null;
                }
                else if (await scene.TryUpdateAsync(snapshot, change with { Kind = kind, NodeIds = nodes },
                    WMDesignSceneQuality.Exact, request.Token).ConfigureAwait(false) is null)
                    return null;

                WMNativeScenePresentation? presentation = null;
                SKBitmap? surface = null;
                try
                {
                    if (request.IsCancellationRequested) return null;
                    var frame = scene.CurrentFrame;
                    if (retainNativePresentation && scene is IWMNativeScenePresentationSession source)
                    {
                        presentation = await source.CapturePresentationAsync(frame.Revision, request.Token).ConfigureAwait(false);
                    }

                    // When direct layered Skia presentation is captured, TemplateCanvas renders
                    // zero-copy directly from SKImages — no need to flatten and copy a full composite bitmap!
                    if (presentation is null)
                    {
                        if (scene is not IWMDesignSceneSurfaceSession native)
                            throw new NotSupportedException("场景渲染器未提供原生表面。");
                        surface = await native.TryCopySurfaceAsync(request.Token).ConfigureAwait(false);
                        if (surface is null) return null;
                        frame = scene.CurrentFrame;
                        if (retainNativePresentation && scene is IWMNativeScenePresentationSession retrySource)
                            presentation = await retrySource.CapturePresentationAsync(frame.Revision, request.Token).ConfigureAwait(false);
                    }

                    lock (sync)
                    {
                        if (disposed || requested != version || request.IsCancellationRequested) return null;
                        var result = new WMNativeDesignFrame(requested, frame, surface, presentation);
                        surface = null;
                        presentation = null;
                        pending = WMTemplateChangeKind.None;
                        pendingNodes.Clear();
                        pendingAllNodes = false;
                        return result;
                    }
                }
                finally { surface?.Dispose(); presentation?.Dispose(); }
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
        try
        {
            if (scene is not null) await scene.DisposeAsync().ConfigureAwait(false);
            ownedPreparedSource?.Dispose();
            ownedPreparedSource = null;
        }
        finally { gate.Release(); }
    }
}
