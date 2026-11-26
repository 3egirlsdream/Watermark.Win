#nullable enable
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public sealed partial class WMWorkspaceController
{
    /// <summary>The currently published artifact, whose lifetime remains owned by the controller.</summary>
    public WMWorkspacePreview? CurrentPreviewArtifact { get { lock (gate) return settledPreviewArtifact; } }

    /// <summary>Matches the artifact and its URL against one captured preview state.</summary>
    public WMWorkspacePreview? GetPublishedPreviewArtifact(string url, long version)
    {
        lock (gate)
            return previewLease?.Url == url && settledPreviewArtifact?.Version == version ? settledPreviewArtifact : null;
    }

    /// <summary>Isolated instance editing shares the workspace compiler and preview cache without publishing draft state.</summary>
    public WMTemplateInstanceDesignerSession BeginTemplateInstanceDesign()
    {
        WMWorkspaceSession snapshot;
        WMWorkspaceTemplateEdit sourceEdit;
        WMWorkspaceMode? transientMode;
        long generation;
        WMApplyScope scope;
        CancellationToken ownerToken;
        lock (gate)
        {
            if (closed || session is null || epochCancellation is null || state.Mode != WMWorkspaceMode.Template
                || state.CurrentMedia is null || state.CurrentMedia.Artifact.SourceOperation == WMImageOperationKind.Template
                || state.TemplateEdit is not { TemplateId.Length: > 0, CanvasJson.Length: > 0 } edit)
                throw new InvalidOperationException("请先为当前照片选择模板。");
            snapshot = session;
            sourceEdit = edit;
            transientMode = state.TransientEditMode;
            generation = epoch;
            scope = state.ApplyScope;
            ownerToken = epochCancellation.Token;
        }
        bool Matches()
        {
            lock (gate) return !closed && epoch == generation && session?.CurrentMediaId == snapshot.CurrentMediaId
                && session?.Revision == snapshot.Revision && state.Mode == WMWorkspaceMode.Template
                && state.ApplyScope == scope && state.TransientEditMode == transientMode && state.TemplateEdit == sourceEdit;
        }
        var artifact = ResolveArtifact(snapshot, snapshot.Media.First(item => item.Id == snapshot.CurrentMediaId));
        var geometry = WMCropPlanner.CreatePlan(GetEffectiveCropSettings(snapshot, snapshot.CurrentMediaId), artifact.Width, artifact.Height);
        return new WMTemplateInstanceDesignerSession(this, Matches,
            (edit, version, token) => RenderInstancePreviewAsync(edit, version, token),
            (edit, accepted, token) => CommitTemplateCoreAsync(edit, scope, token, generation, snapshot.CurrentMediaId, snapshot.Revision,
                ownsInstance: Matches, onInstanceAccepted: accepted),
            ownerToken, (geometry.OutputWidth, geometry.OutputHeight));

        Task<WMTemplateInstancePreviewProduct> RenderInstancePreviewAsync(WMWorkspaceTemplateEdit edit, long version, CancellationToken token)
        {
            var task = RunAsync(); TrackOwned(task); return task;
            async Task<WMTemplateInstancePreviewProduct> RunAsync()
            {
                token.ThrowIfCancellationRequested(); if (!Matches()) throw new OperationCanceledException("模板编辑会话已切换。", token);
                var mediaId = snapshot.CurrentMediaId!;
                var overrides = new Dictionary<string,string?>(snapshot.TemplateIdsByMediaId, StringComparer.Ordinal) { [mediaId] = edit.TemplateId };
                var previewSession = AppendTransaction(snapshot with { TemplateIdsByMediaId = overrides }, "预览模板", WMImageOperationKind.Template,
                    [mediaId], new WMWorkspaceTemplateSelection(edit.TemplateId, edit.CanvasJson));
                var (plan, _) = await CompileSettledPreviewPlanAsync(previewSession, mediaId, token).ConfigureAwait(false);
                var product = await previewService.RenderAsync(plan, version, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested(); if (!Matches()) throw new OperationCanceledException("模板编辑会话已切换。", token);
                var media = snapshot.Media.First(item => item.Id == mediaId);
                return new(product, artifactCache.AcquireLease(ResolveSessionDirectory(ResolveArtifact(snapshot, media)), product.Fingerprint));
            }
        }
    }

}
