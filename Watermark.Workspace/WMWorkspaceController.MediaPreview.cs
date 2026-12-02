#nullable enable

namespace Watermark.Razor.Workspace;

public sealed partial class WMWorkspaceController
{
    public string? GetMediaTemplateId(string mediaId)
        => GetMediaWatermark(mediaId)?.TemplateId;

    public WMWorkspaceTemplateSelection? GetMediaWatermark(string mediaId)
    {
        lock (gate)
        {
            if (session is not { } snapshot) return null;
            if (snapshot.WatermarksByMediaId?.TryGetValue(mediaId, out var watermark) == true)
                return string.IsNullOrWhiteSpace(watermark?.TemplateId) ? null : watermark;
            var templateId = GetEffectiveTemplateId(snapshot, mediaId);
            if (string.IsNullOrWhiteSpace(templateId)
                || snapshot.Media.FirstOrDefault(item => item.Id == mediaId) is not { } media) return null;
            return GetEffectiveTemplateSelection(snapshot, media)
                ?? new WMWorkspaceTemplateSelection(templateId, media.Artifact.CanvasSnapshotJson);
        }
    }

    /// <summary>Reads a settled asset preview without publishing a foreground preview or a surface URL.</summary>
    public Task<T?> ReadMediaPreviewAsync<T>(string mediaId, long generation,
        Func<WMWorkspacePreview, T?> read, CancellationToken token = default) where T : class =>
        ReadMediaPreviewAsync(mediaId, generation, templateOverride: null, read, token);

    /// <summary>Reads a settled asset preview, optionally previewing a candidate watermark template without mutating session state.</summary>
    public Task<T?> ReadMediaPreviewAsync<T>(string mediaId, long generation, WMWorkspaceTemplateEdit? templateOverride,
        Func<WMWorkspacePreview, T?> read, CancellationToken token = default) where T : class
    {
        return ReadCandidateAsync(mediaId, null, generation, templateOverride, read, token);
    }

    internal Task<T?> ReadGalleryCandidateAsync<T>(WMWorkspaceMedia media, long generation, WMWorkspaceTemplateEdit? edit,
        Func<WMWorkspacePreview, T?> read, CancellationToken token) where T : class =>
        ReadCandidateAsync(media.Id, media, generation, edit, read, token);

    private Task<T?> ReadCandidateAsync<T>(string mediaId, WMWorkspaceMedia? detached, long generation,
        WMWorkspaceTemplateEdit? templateOverride, Func<WMWorkspacePreview, T?> read, CancellationToken token) where T : class
    {
        lock (gate)
        {
            if (!IsCurrentLocked(generation) || session is not { } snapshot || epochCancellation is null
                || detached is null && !snapshot.Media.Any(item => item.Id == mediaId)) return Task.FromResult<T?>(null);
            if (detached is not null)
                snapshot = new WMWorkspaceSession { Id = snapshot.Id, CurrentMediaId = mediaId, Media = [detached],
                    MediaCatalog = [detached], ActiveMediaIds = [mediaId], Artifacts = [detached.Artifact],
                    WatermarksByMediaId = new Dictionary<string, WMWorkspaceTemplateSelection>() };
            var linked = CancellationTokenSource.CreateLinkedTokenSource(token, epochCancellation.Token);
            var task = ReadMediaPreviewCoreAsync(snapshot, mediaId, generation, templateOverride, read, linked, detached is not null);
            TrackOwned(task);
            return task;
        }
    }

    private async Task<T?> ReadMediaPreviewCoreAsync<T>(WMWorkspaceSession snapshot, string mediaId, long generation,
        WMWorkspaceTemplateEdit? templateOverride, Func<WMWorkspacePreview, T?> read, CancellationTokenSource cancellation, bool detached) where T : class
    {
        using (cancellation)
        {
            var token = cancellation.Token;
            var renderSnapshot = snapshot;
            if (templateOverride is not null)
            {
                var resolved = await ResolveTemplatePreviewEditAsync(templateOverride, token).ConfigureAwait(false);
                renderSnapshot = SetTemplateSelection(
                    snapshot,
                    "预览模板",
                    [mediaId],
                    new WMWorkspaceTemplateSelection(resolved.TemplateId, resolved.CanvasJson)
                    {
                        LibraryFolder = resolved.LibraryFolder
                    });
            }
            var (plan, _) = await CompileSettledPreviewPlanAsync(renderSnapshot, mediaId, token).ConfigureAwait(false);
            var fingerprint = await previewService.CreateFingerprintAsync(plan, token).ConfigureAwait(false);
            using var file = artifactCache.AcquireLease(ResolveSessionDirectory(plan.BaseArtifact), fingerprint);
            // The same preview service and per-fingerprint lock let a later foreground selection
            // reuse the encoded result. Merely hovering does not supersede any foreground work.
            var artifact = await previewService.RenderAsync(plan, 0, token).ConfigureAwait(false);
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                if (!IsCurrentLocked(generation) || session is not { } current
                    || !detached && !IsSameMediaPreview(snapshot, current, mediaId)) return null;
            }
            return read(artifact);
        }
    }

    private bool IsSameMediaPreview(WMWorkspaceSession previous, WMWorkspaceSession current, string mediaId)
    {
        if (previous.Revision == current.Revision) return true;
        if (!watermarkOnly) return false;
        var media = current.Media.FirstOrDefault(item => item.Id == mediaId);
        var original = previous.Media.FirstOrDefault(item => item.Id == mediaId);
        return media is not null && original is not null
            && ReferenceEquals(original.Artifact, media.Artifact)
            && GetEffectiveTemplateId(previous, mediaId) == GetEffectiveTemplateId(current, mediaId)
            && GetEffectiveTemplateSelection(previous, original) == GetEffectiveTemplateSelection(current, media);
    }
}
