#nullable enable

using Avalonia.Threading;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>
/// Connects <see cref="WMTemplateEditorState"/> + <see cref="WMComponentDesignEngine"/> +
/// <see cref="TemplateCanvas"/> across all desktop editing surfaces:
/// 1. Standalone template designer (<see cref="DesktopTemplateDesigner"/>),
/// 2. Workspace inline applied-template canvas (<see cref="PhotoWorkspaceWindow"/>),
/// 3. Workspace full instance designer (<see cref="NativeTemplateInstancePresenter"/>).
///
/// Layout edits and single-component updates execute synchronously in &lt;0.1–2ms with zero
/// full-canvas re-renders; only canvas-base rebuilds run asynchronously (latest-wins).
/// </summary>
public sealed class ComponentDesignHost : IDisposable
{
    private readonly WMComponentDesignEngine engine;
    private readonly object asyncGate = new();
    private WMTemplateEditorState? editor;
    private TemplateCanvas? canvas;
    private WMPreTemplateProxy? proxy;
    private IReadOnlyDictionary<string, Dictionary<string, string>>? proxyExif;
    private CancellationTokenSource? baseBuildCts;
    private Task? inFlightBaseTask;
    private long? scheduledBaseRevision, adoptedBaseRevision;
    private long requestSequence;
    private bool disposed;

    public ComponentDesignHost(bool isPreview = true)
    {
        engine = new WMComponentDesignEngine(isPreview);
    }

    public WMComponentDesignEngine Engine => engine;
    public bool IsAttached => !disposed && editor is not null && canvas is not null;
    public bool HasPresentedScene => !disposed && engine.CurrentFrame is not null;
    public event Action<WMDesignSceneFrame>? Presented;
    public event Action<string>? Failed;

    public void Attach(
        WMTemplateEditorState nextEditor,
        TemplateCanvas targetCanvas,
        WMPreTemplateProxy? preTemplateProxy = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(nextEditor);
        ArgumentNullException.ThrowIfNull(targetCanvas);

        if (ReferenceEquals(editor, nextEditor) && ReferenceEquals(canvas, targetCanvas))
        {
            UpdateProxy(preTemplateProxy);
            return;
        }

        DetachCore(clearCanvas: false);
        editor = nextEditor;
        canvas = targetCanvas;
        ReplaceProxy(preTemplateProxy);
        editor.DetailedChanged += OnEditorChanged;
        SyncNowOrSchedule(editor.Draft, editor.CurrentRevision);
    }

    public void UpdateProxy(WMPreTemplateProxy? preTemplateProxy)
    {
        if (disposed) return;
        var currentFingerprint = proxy?.Fingerprint;
        var nextFingerprint = preTemplateProxy?.Fingerprint;
        if (string.Equals(currentFingerprint, nextFingerprint, StringComparison.Ordinal))
        {
            if (editor is not null && canvas is not null && !HasPresentedScene)
                SyncNowOrSchedule(editor.Draft, editor.CurrentRevision);
            return;
        }

        ReplaceProxy(preTemplateProxy);
        if (editor is not null && canvas is not null)
            SyncNowOrSchedule(editor.Draft, editor.CurrentRevision);
    }

    public void RefreshNow()
    {
        if (disposed || editor is null || canvas is null) return;
        SyncNowOrSchedule(editor.Draft, editor.CurrentRevision);
    }

    public void Detach(bool clearCanvas = false)
    {
        if (disposed) return;
        DetachCore(clearCanvas);
    }

    public async Task WaitForIdleAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            Task? pending;
            lock (asyncGate) pending = inFlightBaseTask;
            if (pending is null || pending.IsCompleted) return;
            try { await pending.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // An edit can replace a base build before its worker starts.
                // Follow the replacement instead of canceling the caller's wait.
            }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        DetachCore(clearCanvas: false);
        engine.Dispose();
    }

    private void OnEditorChanged(WMTemplateChangeSet change)
    {
        if (disposed || editor is null || canvas is null) return;
        if (change.IsSelectionOnly)
        {
            var previous = change.Revision - 1;
            if (!canvas.TryAdoptPresentedRevision(previous, change.Revision) &&
                (adoptedBaseRevision ?? scheduledBaseRevision) == previous)
                adoptedBaseRevision = change.Revision;
            return;
        }
        if (change.Phase == WMTemplateChangePhase.Begin) return;

        if (change.Phase == WMTemplateChangePhase.Cancel && scheduledBaseRevision is null &&
            canvas.TryAdoptPresentedRevision(change.Revision, change.Revision)) return;

        // During interactive move/rotate/resize on a live layered scene, TemplateCanvas renders
        // live transforms and Flex reflow directly on Skia at 120fps with 0 rasterizations.
        if (change.Phase == WMTemplateChangePhase.Update && canvas.DefersLayerTransformRender)
            return;
        if (change.Phase == WMTemplateChangePhase.Commit && editor.MatchingPreviewRevision is { } previewRevision)
        {
            if (canvas.TryAdoptPresentedRevision(previewRevision, change.Revision)) return;
            if (scheduledBaseRevision == previewRevision)
            {
                adoptedBaseRevision = change.Revision;
                return;
            }
        }

        SyncNowOrSchedule(editor.Draft, editor.CurrentRevision);
    }

    private void SyncNowOrSchedule(WMCanvas draft, long editorRevision)
    {
        if (disposed || canvas is null) return;

        var activeProxy = proxy;
        var proxyKey = activeProxy?.Fingerprint;

        // Fast synchronous path: base layer is already built and unchanged!
        // Layout changes take <0.1ms (0 rasterizations); single-component edits take ~1ms (1 rasterization).
        if (!engine.NeedsBaseRebuild(draft, proxyKey))
        {
            CancelBaseBuild();
            try
            {
                var sync = engine.Sync(
                    draft,
                    preparedSource: activeProxy?.Bitmap,
                    preparedSourceKey: proxyKey,
                    preparedExif: proxyExif);
                PublishPresentation(sync.Frame, editorRevision);
            }
            catch (Exception ex)
            {
                Failed?.Invoke(ex.Message);
            }
            return;
        }

        // Base surface needs initial build or canvas-level rebuild (blur/border/frame/primary photo).
        // Clone draft so background thread never races with UI mutations; latest-wins cancellation.
        var snapshot = CloneDraftForWorker(draft);
        var retainedProxy = activeProxy?.Retain();
        var capturedExif = proxyExif;
        var expectedEditor = editor;
        var expectedCanvas = canvas;
        var sequence = ++requestSequence;
        scheduledBaseRevision = editorRevision;
        adoptedBaseRevision = null;

        CancellationTokenSource cts;
        Task task;
        lock (asyncGate)
        {
            baseBuildCts?.Cancel();
            baseBuildCts?.Dispose();
            baseBuildCts = cts = new CancellationTokenSource();
            var token = cts.Token;
            task = Task.Run(() =>
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    var result = engine.Sync(
                        snapshot,
                        preparedSource: retainedProxy?.Bitmap,
                        preparedSourceKey: retainedProxy?.Fingerprint,
                        preparedExif: capturedExif,
                        cancellationToken: token);

                    if (token.IsCancellationRequested || disposed) return;

                    Dispatcher.UIThread.Post(() =>
                    {
                        if (disposed || token.IsCancellationRequested || sequence != requestSequence
                            || !ReferenceEquals(editor, expectedEditor)
                            || !ReferenceEquals(canvas, expectedCanvas))
                            return;

                        var presentationRevision = adoptedBaseRevision ?? editorRevision;
                        scheduledBaseRevision = adoptedBaseRevision = null;

                        // If the user made fast layout/node edits while the base layer was building,
                        // immediately converge the latest live draft synchronously (<0.5ms) so we never
                        // present stale component geometry.
                        if (expectedEditor is not null && expectedEditor.CurrentRevision != presentationRevision
                            && !engine.NeedsBaseRebuild(expectedEditor.Draft, proxy?.Fingerprint))
                        {
                            var latest = engine.Sync(
                                expectedEditor.Draft,
                                preparedSource: proxy?.Bitmap,
                                preparedSourceKey: proxy?.Fingerprint,
                                preparedExif: proxyExif);
                            PublishPresentation(latest.Frame, expectedEditor.CurrentRevision);
                        }
                        else
                        {
                            PublishPresentation(result.Frame, presentationRevision);
                        }
                    }, DispatcherPriority.Render);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                }
                catch (Exception ex)
                {
                    if (!disposed && !token.IsCancellationRequested)
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (disposed || token.IsCancellationRequested || sequence != requestSequence) return;
                            scheduledBaseRevision = adoptedBaseRevision = null;
                            Failed?.Invoke(ex.Message);
                        });
                }
                finally
                {
                    retainedProxy?.Dispose();
                }
            }, token);
            inFlightBaseTask = task;
        }
    }

    private void PublishPresentation(WMDesignSceneFrame frame, long editorRevision)
    {
        if (disposed || canvas is null) return;
        var presentation = engine.CreatePresentation();
        if (presentation is null) return;
        canvas.PresentScene(presentation, editorRevision);
        Presented?.Invoke(frame);
    }

    private void ReplaceProxy(WMPreTemplateProxy? next)
    {
        proxy?.Dispose();
        proxy = next?.Retain();
        if (proxy is not null)
        {
            var exif = new Dictionary<string, string>(proxy.Exif, StringComparer.Ordinal);
            proxyExif = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
            {
                ["__primary__"] = exif
            };
        }
        else
        {
            proxyExif = null;
        }
    }

    private void CancelBaseBuild()
    {
        requestSequence++;
        scheduledBaseRevision = adoptedBaseRevision = null;
        lock (asyncGate)
        {
            baseBuildCts?.Cancel();
            baseBuildCts?.Dispose();
            baseBuildCts = null;
        }
    }

    private void DetachCore(bool clearCanvas)
    {
        CancelBaseBuild();
        if (editor is not null)
        {
            editor.DetailedChanged -= OnEditorChanged;
            editor = null;
        }
        if (clearCanvas)
            canvas?.ClearPreview();
        canvas = null;
        proxy?.Dispose();
        proxy = null;
        proxyExif = null;
    }

    private static WMCanvas CloneDraftForWorker(WMCanvas draft)
    {
        var clone = Global.ReadConfig(Global.CanvasSerialize(draft));
        clone.Path = draft.Path;
        clone.Exif = [];
        if (draft.Exif is not null)
        {
            foreach (var (key, map) in draft.Exif)
                clone.Exif[key] = map is null
                    ? new Dictionary<string, string>(StringComparer.Ordinal)
                    : new Dictionary<string, string>(map, StringComparer.Ordinal);
        }
        return clone;
    }
}
