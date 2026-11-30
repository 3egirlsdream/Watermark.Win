#nullable enable

namespace Watermark.Razor.Workspace;

public sealed partial class WMWorkspaceController
{
    public string? GetMediaTemplateId(string mediaId)
    {
        lock (gate)
            return session is { } snapshot && snapshot.Media.Any(item => item.Id == mediaId)
                ? GetEffectiveTemplateId(snapshot, mediaId) : null;
    }

    /// <summary>Reads a settled asset preview without publishing a foreground preview or a surface URL.</summary>
    public Task<T?> ReadMediaPreviewAsync<T>(string mediaId, long generation,
        Func<WMWorkspacePreview, T?> read, CancellationToken token = default) where T : class
    {
        lock (gate)
        {
            if (!IsCurrentLocked(generation) || session is not { } snapshot || epochCancellation is null
                || !snapshot.Media.Any(item => item.Id == mediaId)) return Task.FromResult<T?>(null);
            var linked = CancellationTokenSource.CreateLinkedTokenSource(token, epochCancellation.Token);
            var task = ReadMediaPreviewCoreAsync(snapshot, mediaId, generation, read, linked);
            TrackOwned(task);
            return task;
        }
    }

    private async Task<T?> ReadMediaPreviewCoreAsync<T>(WMWorkspaceSession snapshot, string mediaId, long generation,
        Func<WMWorkspacePreview, T?> read, CancellationTokenSource cancellation) where T : class
    {
        using (cancellation)
        {
            var token = cancellation.Token;
            var (plan, _) = await CompileSettledPreviewPlanAsync(snapshot, mediaId, token).ConfigureAwait(false);
            var fingerprint = await previewService.CreateFingerprintAsync(plan, token).ConfigureAwait(false);
            using var file = artifactCache.AcquireLease(ResolveSessionDirectory(plan.BaseArtifact), fingerprint);
            // The same preview service and per-fingerprint lock let a later foreground selection
            // reuse the encoded result. Merely hovering does not supersede any foreground work.
            var artifact = await previewService.RenderAsync(plan, 0, token).ConfigureAwait(false);
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                if (!IsCurrentLocked(generation) || session?.Revision != snapshot.Revision) return null;
            }
            return read(artifact);
        }
    }
}
