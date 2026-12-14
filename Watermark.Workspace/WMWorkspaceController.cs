#nullable enable

using Watermark.Shared.Models;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Watermark.Razor.Workspace;

/// <summary>
/// The single workspace state owner. Durable commands are serialized while
/// previews remain latest-wins. Epoch, intent revision and Blob generation are
/// checked independently so work from a closed or superseded session cannot
/// save or publish UI state.
/// </summary>
public sealed partial class WMWorkspaceController
{
    private const string PreviewOwner = "workspace:preview";
    private const string OriginalOwner = "workspace:original";
    private const string ColorBaseOwner = "workspace:color-base";
    private const string MediaPreviewOwnerPrefix = "workspace:media-preview:";
    private readonly object gate = new();
    private readonly IWMWorkspaceSessionStore sessionStore;
    private readonly IWMWorkspaceRenderCoordinator renderCoordinator;
    private readonly IWMObjectUrlRegistry objectUrls;
    private readonly WMWorkspacePreviewService previewService;
    private readonly WMFullResolutionRenderService exportService;
    private readonly IWMExportSink exportSink;
    private readonly WMTemplateSnapshotService templateSnapshots;
    private readonly IWMArtifactCache artifactCache;
    private readonly IWMImagingCapabilityProvider? imagingCapabilities;
    private readonly IWMImageStackEngine? imageStackEngine;
    private readonly IWMExecutionProfileProvider? executionProfiles;
    private readonly WMImageImportService? imageImporter;
    private readonly IWMDerivedMediaProcessor? derivedMediaProcessor;
    private readonly IWMPosterApplicationProcessor? posterApplicationProcessor;
    private readonly IWMColorReferenceService? colorReferenceService;
    private readonly IWMColorPresetLibrary? colorPresetLibrary;
    private readonly IWMWorkspaceTraceStore? traceStore;
    private readonly IWMWorkspacePerformanceCounters? performanceCounters;
    private readonly IWMRenderPlanCompiler renderPlanCompiler;
    private readonly bool watermarkOnly;
    private readonly IWMColorPipelineCompiler? colorPipelineCompiler;
    private readonly IWMColorEngine? colorEngine;
    private readonly WMDurableCommandQueue durableCommands = new();
    private readonly WMTransientPreviewCoordinator transientPreviews = new();
    private readonly WMTransientPreviewCoordinator gpuPreviews = new();
    private readonly WMTransientPreviewCoordinator colorReferences = new();
    private long colorReferenceRevision;
    private readonly WMWorkspaceJobCoordinator jobs = new();
    private readonly WMWorkspaceRecoveryService recoveryService;
    private readonly SemaphoreSlim lifecycleLock = new(1, 1);
    private readonly HashSet<Task> ownedTasks = [];
    private readonly Dictionary<string, WMObjectUrlLease> mediaPreviewLeases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> mediaPreviewFingerprints = new(StringComparer.Ordinal);
    private WMWorkspaceSession? session;
    private WMWorkspaceState state = new();
    private WMColorRecipe? draftColorRecipe;
    private WMWorkspaceMode? cropReturnMode;
    private WMObjectUrlLease? previewLease;
    private string? previewLeaseFingerprint;
    private WMObjectUrlLease? retiredPreviewLease;
    private WMObjectUrlLease? originalLease;
    private string? originalLeaseFingerprint;
    private bool comparisonRequested;
    private OriginalPublication? originalPublication;
    private WMObjectUrlLease? colorReferenceLease;
    private WMObjectUrlLease? colorBaseLease;
    private IDisposable? previewArtifactLease;
    private WMWorkspacePreview? settledPreviewArtifact;
    private IDisposable? colorBaseArtifactLease;
    private CancellationTokenSource? epochCancellation;
    private CancellationTokenSource? activeExportCancellation;
    private IDisposable? sessionLease;
    private long epoch;
    private long intentRevision;
    private long nextPreviewVersion;
    private long nextBlobVersion;
    private long nextMediaImportId;
    private bool closed = true;
    private string? colorReferencePath;
    private string? colorReferenceName;
    private string? colorBaseFingerprint;
    private Task<ColorBasePreview>? colorBaseTask;
    private bool? gpuColorPreviewAvailable;
    private WMInteractivePreviewBackend gpuPreviewBackend = WMInteractivePreviewBackend.WebGl2;

    private readonly bool externalTemplatePreview;

    public WMWorkspaceController(
        IWMWorkspaceSessionStore sessionStore,
        IWMWorkspaceRenderCoordinator renderCoordinator,
        IWMObjectUrlRegistry objectUrls,
        WMWorkspacePreviewService previewService,
        WMFullResolutionRenderService exportService,
        IWMExportSink exportSink,
        WMTemplateSnapshotService? templateSnapshots = null,
        IWMArtifactCache? artifactCache = null,
        IWMImagingCapabilityProvider? imagingCapabilities = null,
        IWMImageStackEngine? imageStackEngine = null,
        IWMExecutionProfileProvider? executionProfiles = null,
        WMImageImportService? imageImporter = null,
        IWMDerivedMediaProcessor? derivedMediaProcessor = null,
        IWMColorReferenceService? colorReferenceService = null,
        IWMColorPresetLibrary? colorPresetLibrary = null,
        IWMWorkspaceTraceStore? traceStore = null,
        IWMWorkspacePerformanceCounters? performanceCounters = null,
        IWMRenderPlanCompiler? renderPlanCompiler = null,
        IWMColorPipelineCompiler? colorPipelineCompiler = null,
        IWMColorEngine? colorEngine = null,
        IWMPosterApplicationProcessor? posterApplicationProcessor = null,
        bool watermarkOnly = false,
        bool externalTemplatePreview = false)
    {
        this.sessionStore = sessionStore;
        this.renderCoordinator = renderCoordinator;
        this.objectUrls = objectUrls;
        this.previewService = previewService;
        this.exportService = exportService;
        this.exportSink = exportSink;
        this.templateSnapshots = templateSnapshots ?? new WMTemplateSnapshotService();
        this.artifactCache = artifactCache ?? new WMArtifactCache();
        this.imagingCapabilities = imagingCapabilities;
        this.imageStackEngine = imageStackEngine;
        this.executionProfiles = executionProfiles;
        this.imageImporter = imageImporter;
        this.derivedMediaProcessor = derivedMediaProcessor;
        this.posterApplicationProcessor = posterApplicationProcessor;
        this.colorReferenceService = colorReferenceService;
        this.colorPresetLibrary = colorPresetLibrary;
        this.traceStore = traceStore;
        this.performanceCounters = performanceCounters;
        this.watermarkOnly = watermarkOnly;
        this.externalTemplatePreview = externalTemplatePreview;
        this.renderPlanCompiler = renderPlanCompiler ?? new WMRenderPlanCompiler(watermarkOnly);
        this.colorPipelineCompiler = colorPipelineCompiler;
        this.colorEngine = colorEngine;
        recoveryService = new WMWorkspaceRecoveryService(sessionStore);
    }

    public event Action<WMWorkspaceState> Changed = delegate { };

    public WMWorkspaceState State
    {
        get { lock (gate) return state; }
    }

    public long SessionGeneration { get { lock (gate) return epoch; } }

    public WMColorEngineCapability ColorEngineCapability =>
        colorEngine?.Capability
        ?? new WMColorEngineCapability(
            true,
            WMColorPipelineVersion.Current,
            "Host-managed",
            "Host-managed");

    public bool IsSessionOpen(string sessionId)
    {
        lock (gate) return !closed && session is not null && session.Id == sessionId;
    }

    public bool IsSessionOpen(string sessionId, long generation)
    {
        lock (gate) return !closed && session?.Id == sessionId && epoch == generation;
    }

    public string? GetMediaPreviewUrl(string mediaId)
    {
        if (string.IsNullOrWhiteSpace(mediaId)) return null;
        lock (gate)
            return mediaPreviewLeases.TryGetValue(mediaId, out var lease) ? lease.Url : null;
    }

    public WMWorkspaceTemplateDraft? TemplateDraft
    {
        get { lock (gate) return session?.TemplateDraft; }
    }

    public Task SaveTemplateDraftAsync(
        WMWorkspaceTemplateDraft draft,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return RunDurableCommandAsync(async context =>
        {
            if (context.Session.Mode != WMWorkspaceMode.TemplateDesign)
                throw new InvalidOperationException("当前会话不是模板设计模式。");
            await ReplaceTemplateDraftAsync(context, draft).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task ClearTemplateDraftAsync(CancellationToken cancellationToken = default) =>
        RunDurableCommandAsync(async context =>
        {
            if (context.Session.TemplateDraft is null) return;
            await ReplaceTemplateDraftAsync(context, null).ConfigureAwait(false);
        }, cancellationToken);

    /// <summary>A retired designer must never overwrite or clear the next designer's draft.</summary>
    public async Task<bool> TrySetTemplateDraftAsync(string sessionId, long generation,
        WMWorkspaceTemplateDraft? draft, CancellationToken cancellationToken = default)
    {
        var applied = false;
        if (!IsSessionOpen(sessionId, generation)) return false;
        try { await RunDurableCommandAsync(async context =>
        {
            if (context.Epoch != generation || context.Session.Id != sessionId || context.Session.Mode != WMWorkspaceMode.TemplateDesign) return;
            if (draft is not null && draft.TemplateId != context.Session.TemplateId)
                throw new InvalidDataException("模板草稿与当前会话不一致。");
            if (draft is not null || context.Session.TemplateDraft is not null) await ReplaceTemplateDraftAsync(context, draft).ConfigureAwait(false);
            applied = true;
        }, cancellationToken).ConfigureAwait(false); }
        catch (InvalidOperationException) when (!IsSessionOpen(sessionId, generation)) { return false; }
        return applied;
    }

    private async Task ReplaceTemplateDraftAsync(CommandContext context, WMWorkspaceTemplateDraft? draft)
    {
        var updated = NextRevision(context.Session with { TemplateDraft = draft is null ? null : draft with { UpdatedAtUtc = DateTime.UtcNow } });
        CommitPassiveSession(context.Epoch, updated, value => value);
        await PersistAsync(updated, context.Epoch, context.Token).ConfigureAwait(false);
    }

    public Task<bool> OpenAsync(string sessionId, CancellationToken cancellationToken = default) =>
        OpenCoreAsync(sessionId, null, cancellationToken);

    public Task<bool> OpenIfCurrentAsync(string sessionId, long generation, CancellationToken cancellationToken = default) =>
        OpenCoreAsync(sessionId, null, cancellationToken, generation);

    /// <summary>Uses the supplied library document in the existing initial-template transaction, before the first preview.</summary>
    public Task<bool> OpenWithTemplateAsync(string sessionId, WMWorkspaceTemplateEdit template, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(template);
        return OpenCoreAsync(sessionId, template, cancellationToken);
    }

    private async Task<bool> OpenCoreAsync(string sessionId, WMWorkspaceTemplateEdit? initialTemplate, CancellationToken cancellationToken, long? expectedGeneration = null)
    {
        await RecordLogSafeAsync(
            WMDiagnosticLogLevel.Information,
            "workspace-open-started",
            "开始打开工作台会话。",
            sessionId).ConfigureAwait(false);
        long openingEpoch;
        CancellationToken epochToken;
        await lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (expectedGeneration.HasValue) { lock (gate) { if (epoch != expectedGeneration.Value) return false; } }
            await CloseEpochAsync().ConfigureAwait(false);
            lock (gate)
            {
                closed = false;
                openingEpoch = ++epoch;
                intentRevision = 0;
                epochCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                epochToken = epochCancellation.Token;
                state = new WMWorkspaceState
                {
                    SessionId = sessionId,
                    SessionGeneration = openingEpoch,
                    Activity = WMWorkspaceActivity.Loading,
                    Message = "正在恢复编辑会话…",
                    CanCancel = true
                };
            }
            sessionLease = sessionStore.AcquireLease(sessionId);
            Changed.Invoke(State);
        }
        finally
        {
            lifecycleLock.Release();
        }

        WMWorkspaceOpenResult openResult;
        try
        {
            openResult = await recoveryService.OpenAsync(sessionId, epochToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!IsCurrent(openingEpoch))
        {
            await RecordLogSafeAsync(
                WMDiagnosticLogLevel.Information,
                "workspace-open-superseded",
                "会话打开请求已被新会话替代。",
                sessionId).ConfigureAwait(false);
            return false;
        }
        catch (Exception ex)
        {
            TryUpdate(openingEpoch, null, current => current with
            {
                Activity = WMWorkspaceActivity.Failed,
                ErrorMessage = ex.Message,
                Message = "无法打开会话",
                CanCancel = false
            });
            await RecordLogSafeAsync(
                WMDiagnosticLogLevel.Error,
                "workspace-open-failed",
                ex.Message,
                sessionId,
                ex).ConfigureAwait(false);
            return false;
        }
        if (!IsCurrent(openingEpoch)) return false;
        if (!openResult.IsOpened)
        {
            TryUpdate(openingEpoch, null, current => current with
            {
                Activity = WMWorkspaceActivity.Failed,
                ErrorMessage = WMWorkspaceProjection.RecoveryMessage(openResult),
                Message = "无法恢复会话",
                CanCancel = false,
                Recovery = openResult
            });
            await RecordLogSafeAsync(
                WMDiagnosticLogLevel.Warning,
                "workspace-open-recovery-required",
                WMWorkspaceProjection.RecoveryMessage(openResult),
                sessionId,
                properties: new Dictionary<string, string>
                {
                    ["status"] = openResult.Status.ToString(),
                    ["issueCount"] = openResult.Issues.Count.ToString()
                }).ConfigureAwait(false);
            return false;
        }
        var opened = openResult.Session!;
        if (watermarkOnly)
        {
            opened = opened with
            {
                Mode = opened.Mode == WMWorkspaceMode.TemplateDesign ? opened.Mode : WMWorkspaceMode.Template,
                WatermarksByMediaId = opened.WatermarksByMediaId ?? new Dictionary<string, WMWorkspaceTemplateSelection>(StringComparer.Ordinal)
            };
        }

        // Sessions created from a template card carry only TemplateId until the
        // controller opens them. Convert that intent into the same immutable
        // operation/transaction used by in-workspace template selection before
        // the first preview is allowed to render.
        if (opened.Mode != WMWorkspaceMode.TemplateDesign
            && !string.IsNullOrWhiteSpace(opened.TemplateId)
            && (opened.WatermarksByMediaId?.Count ?? 0) == 0
            && !opened.Operations.Any(item => item.Kind == WMImageOperationKind.Template))
        {
            try
            {
                var initialTemplateId = opened.TemplateId;
                if (initialTemplate is not null && initialTemplate.TemplateId != initialTemplateId)
                    throw new InvalidOperationException("初始模板与工作台会话不一致。");
                var canvas = initialTemplate?.CanvasJson is { Length: > 0 } json
                    ? Global.ReadConfig(json)
                    : await Global.GetCanvas(initialTemplateId).WaitAsync(epochToken).ConfigureAwait(false);
                if (canvas is null) throw new InvalidOperationException("会话使用的模板已不存在。");
                var selection = await templateSnapshots.CreateSelectionAsync(
                    opened, initialTemplateId, canvas, epochToken, initialTemplate?.DefaultPrimaryPath).ConfigureAwait(false);
                var mediaIds = opened.Media.Select(item => item.Id).ToArray();
                opened = SetTemplateSelection(opened with { TemplateId = null }, "应用模板", mediaIds, selection);
                opened = NextRevision(opened);
                await sessionStore.SaveAsync(opened, epochToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!IsCurrent(openingEpoch))
            {
                return false;
            }
            catch (Exception ex)
            {
                TryUpdate(openingEpoch, null, current => current with
                {
                    Activity = WMWorkspaceActivity.Failed,
                    ErrorMessage = ex.Message,
                    Message = "无法恢复模板",
                    CanCancel = false
                });
                await RecordLogSafeAsync(
                    WMDiagnosticLogLevel.Error,
                    "initial-template-restore-failed",
                    ex.Message,
                    sessionId,
                    ex).ConfigureAwait(false);
                return false;
            }
        }

        if (!watermarkOnly) opened = MaterializeAtCursor(opened, opened.HistoryCursor);

        long openingIntent;
        lock (gate)
        {
            if (!IsCurrentLocked(openingEpoch)) return false;
            session = opened;
            draftColorRecipe = null;
            cropReturnMode = opened.Mode == WMWorkspaceMode.Crop
                ? WMWorkspaceMode.Template
                : null;
            previewLease = null; previewLeaseFingerprint = null;
            retiredPreviewLease = null;
            originalLease = null;
            colorBaseLease = null;
            colorBaseArtifactLease = null;
            colorBaseFingerprint = null;
            colorBaseTask = null;
            gpuColorPreviewAvailable = null;
            openingIntent = ++intentRevision;
            var currentMediaId = opened.CurrentMediaId ?? opened.Media.FirstOrDefault()?.Id;
            var currentRecipe = (watermarkOnly ? null : CloneRecipe(GetEffectiveColorRecipe(opened, currentMediaId)))
                                ?? new WMColorRecipe { Name = "工作台调整" };
            var colorPresets = colorPresetLibrary?.Load() ?? [];
            var currentCrop = watermarkOnly ? WMCropSettings.Identity : GetEffectiveCropSettings(opened, currentMediaId);
            var multiFrameDraft = NormalizeMultiFrameDraft(opened.MultiFrameConfiguration, opened.Media);
            var collageDraft = NormalizeCollageDraft(opened.CollageConfiguration, opened.Media);
            state = new WMWorkspaceState
            {
                SessionId = opened.Id,
                SessionGeneration = openingEpoch,
                Mode = opened.Mode,
                ReturnPath = opened.ReturnPath,
                Media = ProjectMedia(opened),
                CurrentMediaId = currentMediaId,
                TemplateId = GetEffectiveTemplateId(opened, currentMediaId),
                TemplateEdit = GetEffectiveTemplateEdit(opened, currentMediaId),
                ColorRecipe = CloneRecipe(currentRecipe),
                ColorGradeTool = new WMColorGradeToolState(
                    CloneRecipe(currentRecipe)!,
                    colorPresets,
                    FindColorPreset(colorPresets, currentRecipe.Id),
                    new WMColorReferenceState(null, null),
                    false),
                MultiFrameTool = new WMMultiFrameToolState(
                    multiFrameDraft,
                    watermarkOnly ? null : GetMultiFrameCapability(multiFrameDraft),
                    false),
                CollageTool = new WMCollageToolState(
                    collageDraft,
                    false),
                CropTool = new WMCropToolState(currentCrop, currentCrop, false),
                Activity = WMWorkspaceActivity.Idle,
                PanelSize = WMWorkspacePanelSize.Half,
                CanUndo = !watermarkOnly && opened.HistoryCursor > 0,
                CanRedo = !watermarkOnly && opened.HistoryCursor < opened.Transactions.Count,
                History = watermarkOnly ? [] : WMWorkspaceProjection.History(opened),
                HistoryCursor = watermarkOnly ? 0 : opened.HistoryCursor,
                Recovery = openResult.Issues.Count > 0 ? openResult : null,
                ActiveJob = watermarkOnly && opened.ActiveJobCheckpoint?.Kind == WMWorkspaceJobKind.MultiFrame
                    ? WMWorkspaceJobState.Idle : WMWorkspaceProjection.Job(opened.ActiveJobCheckpoint),
                TemplateDesign = opened.Mode == WMWorkspaceMode.TemplateDesign
                    ? new WMTemplateDesignToolState(null, false, false, 0, 1)
                    : null,
                HasTransientEdits = opened.Mode == WMWorkspaceMode.Crop,
                TransientEditMode = opened.Mode == WMWorkspaceMode.Crop ? WMWorkspaceMode.Crop : null
            };
        }
        await RefreshMediaPreviewUrlsAsync(
            ProjectMedia(opened),
            openingEpoch,
            notify: false,
            epochToken).ConfigureAwait(false);
        Changed.Invoke(State);
        if (opened.Mode != WMWorkspaceMode.TemplateDesign && opened.Media.Count > 0)
            await QueuePreviewTrackedAsync(opened, openingEpoch, openingIntent, epochToken).ConfigureAwait(false);
        var isCurrent = IsCurrent(openingEpoch);
        if (isCurrent)
        {
            await RecordLogSafeAsync(
                WMDiagnosticLogLevel.Information,
                "workspace-open-completed",
                "工作台会话已打开。",
                opened.Id,
                properties: new Dictionary<string, string>
                {
                    ["mode"] = opened.Mode.ToString(),
                    ["mediaCount"] = opened.Media.Count.ToString(),
                    ["revision"] = opened.Revision.ToString(),
                    ["historyCursor"] = opened.HistoryCursor.ToString()
                }).ConfigureAwait(false);
        }
        return isCurrent;
    }

    public async Task<bool> RecoverAsync(
        WMWorkspaceRecoveryAction action,
        IReadOnlyList<string> affectedIds,
        CancellationToken cancellationToken = default)
    {
        string? sessionId;
        lock (gate) sessionId = state.SessionId;
        if (string.IsNullOrWhiteSpace(sessionId)) return false;
        await recoveryService.RecoverAsync(sessionId, action, affectedIds, cancellationToken)
            .ConfigureAwait(false);
        if (action == WMWorkspaceRecoveryAction.DiscardSession)
        {
            await CloseAsync().ConfigureAwait(false);
            return false;
        }
        return await OpenAsync(sessionId, cancellationToken).ConfigureAwait(false);
    }

    public Task SelectMediaAsync(string mediaId, CancellationToken cancellationToken = default) =>
        RunDurableCommandAsync(async context =>
        {
            WMColorRecipe? pendingColor;
            WMApplyScope pendingScope;
            bool useGpuColorPreview;
            lock (gate)
            {
                if (state.TransientEditMode == WMWorkspaceMode.Crop) return;
                pendingColor = state.HasTransientEdits
                               && state.TransientEditMode == WMWorkspaceMode.ColorGrade
                               && draftColorRecipe is not null
                    ? CloneRecipe(draftColorRecipe)
                    : null;
                pendingScope = state.ApplyScope;
                useGpuColorPreview = pendingColor is not null
                                     && colorPipelineCompiler is not null
                                     && gpuColorPreviewAvailable == true;
            }
            if (!context.Session.Media.Any(item => item.Id == mediaId)
                || context.Session.CurrentMediaId == mediaId) return;
            var updated = NextRevision(context.Session with { CurrentMediaId = mediaId });
            var previewSession = pendingColor is null
                ? updated
                : CreateColorPreviewSession(updated, pendingColor, pendingScope);
            var intent = CommitSession(context.Epoch, updated, clearColorDraft: false, value => ProjectCurrentPhoto(value, updated, pendingColor) with
            {
                HasTransientEdits = value.HasTransientEdits && value.TransientEditMode != WMWorkspaceMode.Template,
                TransientEditMode = value.TransientEditMode == WMWorkspaceMode.Template ? null : value.TransientEditMode,
                Activity = WMWorkspaceActivity.Previewing,
                Message = pendingColor is null ? string.Empty : "正在切换图片…",
                CanCancel = pendingColor is not null
            }, publicationToken: context.Token);
            await PersistAsync(updated, context.Epoch, context.Token).ConfigureAwait(false);
            if (pendingColor is null)
            {
                await QueuePreviewTrackedAsync(updated, context.Epoch, intent, context.Token).ConfigureAwait(false);
                return;
            }

            // A color draft is an explicit, unapplied batch preview. Switching
            // media keeps the controls and draft intact, changes only the base
            // image and lets repeated thumbnail clicks supersede older work.
            if (useGpuColorPreview)
            {
                var previewTask = PreviewColorDraftGpuAsync(
                    pendingColor, context.Epoch, intent, context.Token);
                TrackOwned(previewTask);
            }
            else
            {
                _ = QueuePreviewTrackedAsync(
                    previewSession, context.Epoch, intent, context.Token);
            }
        }, cancellationToken);

    public Task ToggleMediaSelectionAsync(string mediaId, CancellationToken cancellationToken = default) =>
        RunDurableCommandAsync(async context =>
        {
            lock (gate)
                if (state.TransientEditMode == WMWorkspaceMode.Crop) return;
            if (!context.Session.Media.Any(item => item.Id == mediaId)) return;
            var selection = context.Session.SelectedMediaIds.ToHashSet(StringComparer.Ordinal);
            if (!selection.Remove(mediaId)) selection.Add(mediaId);
            var media = context.Session.Media
                .Select(item => item with { IsSelected = selection.Contains(item.Id) })
                .ToArray();
            var selected = media.Where(item => item.IsSelected).Select(item => item.Id).ToArray();
            var updated = NextRevision(context.Session with
            {
                Media = media,
                SelectedMediaIds = selected
            });
            CommitPassiveSession(context.Epoch, updated, value => value with
            {
                Media = ProjectMedia(updated)
            });
            await PersistAsync(updated, context.Epoch, context.Token).ConfigureAwait(false);
        }, cancellationToken);

    public Task SetAllMediaSelectionAsync(bool selected, long requiredGeneration, CancellationToken cancellationToken = default) =>
        SetMediaSelectionCoreAsync(null, selected, requiredGeneration, cancellationToken);

    public Task SetMediaSelectionAsync(IReadOnlyCollection<string> ids, long requiredGeneration, CancellationToken cancellationToken = default) =>
        SetMediaSelectionCoreAsync(ids.ToHashSet(StringComparer.Ordinal), false, requiredGeneration, cancellationToken);

    private Task SetMediaSelectionCoreAsync(HashSet<string>? ids, bool selectAll, long requiredGeneration, CancellationToken cancellationToken)
    {
        lock (gate)
            if (!IsCurrentLocked(requiredGeneration) || session is null) return Task.CompletedTask;

        return RunDurableCommandAsync(async context =>
        {
            lock (gate)
                if (!IsCurrentLocked(context.Epoch) || state.TransientEditMode == WMWorkspaceMode.Crop) return;

            string[] selectedIds = context.Session.Media.Where(item => selectAll || ids?.Contains(item.Id) == true).Select(item => item.Id).ToArray();
            if (context.Session.SelectedMediaIds.SequenceEqual(selectedIds, StringComparer.Ordinal)) return;

            var updated = NextRevision(context.Session with
            {
                SelectedMediaIds = selectedIds,
                Media = context.Session.Media.Select(item => item with { IsSelected = selectAll || ids?.Contains(item.Id) == true }).ToArray()
            });
            context.Token.ThrowIfCancellationRequested();
            await sessionStore.SaveAsync(updated, context.Token).ConfigureAwait(false);
            CommitPassiveSession(context.Epoch, updated, value => value with { Media = ProjectMedia(updated) });
        }, cancellationToken, requiredGeneration: requiredGeneration);
    }

    public Task ImportMediaAsync(
        IReadOnlyList<IWMPhotoImportSource> sources,
        CancellationToken cancellationToken = default, long? requiredGeneration = null) =>
        ImportMediaWithResultAsync(sources, cancellationToken, requiredGeneration);

    public async Task<IReadOnlyList<WMWorkspaceMedia>> ImportMediaWithResultAsync(
        IReadOnlyList<IWMPhotoImportSource> sources,
        CancellationToken cancellationToken = default, long? requiredGeneration = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        if (sources.Count == 0) return [];
        IReadOnlyList<WMWorkspaceMedia> committed = [];
        await RunDurableCommandAsync(async context =>
        {
            IReadOnlyList<WMWorkspaceMedia> imported = [];
            var published = false;
            var importCompleted = false;
            var operationId = Interlocked.Increment(ref nextMediaImportId);
            PublishMediaImportState(
                context.Epoch,
                new WMMediaImportState(
                    true,
                    0,
                    sources.Count,
                    0,
                    WMOperationStage.Staging,
                    $"正在导入 {sources.Count} 张图片…",
                    operationId));
            try
            {
                try
                {
                    if (imageImporter is null || executionProfiles is null)
                        throw new InvalidOperationException("当前宿主未注册工作台导入服务。");
                    imported = await imageImporter.ImportAsync(
                        sources,
                        sessionStore.GetSessionDirectory(context.Session.Id),
                        executionProfiles.GetInteractiveProfile(),
                        detailedProgress: report => ReportMediaImportProgress(context.Epoch, operationId, context.Token, report),
                        cancellationToken: context.Token).ConfigureAwait(false);
                }
                finally
                {
                    await WMNativePhotoSelection.DisposeSourcesAsync(sources.Distinct<IWMPhotoImportSource>(ReferenceEqualityComparer.Instance)).ConfigureAwait(false);
                }
                if (imported.Count == 0) return;

                PublishMediaImportState(
                    context.Epoch,
                    new WMMediaImportState(
                        true,
                        imported.Count,
                        sources.Count,
                        96,
                        WMOperationStage.Writing,
                        $"正在载入 {imported.Count} 张素材…",
                        operationId),
                    requireOperationId: operationId);

                var catalog = Catalog(context.Session).Concat(imported)
                    .GroupBy(item => item.Id, StringComparer.Ordinal)
                    .Select(group => group.First())
                    .ToArray();
                var artifacts = context.Session.Artifacts
                    .Concat(imported.Select(item => item.Artifact))
                    .GroupBy(item => item.Id, StringComparer.Ordinal)
                    .Select(group => group.Last())
                    .ToArray();
                var currentArtifacts = new Dictionary<string, string>(
                    context.Session.CurrentArtifactIdsByMediaId, StringComparer.Ordinal);
                foreach (var media in imported) currentArtifacts[media.Id] = media.Artifact.Id;
                var selectedIds = context.Session.SelectedMediaIds
                    .Concat(imported.Select(item => item.Id))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                var updated = UpdateMediaMembership(
                    context.Session with
                    {
                        MediaCatalog = catalog,
                        Artifacts = artifacts,
                        CurrentArtifactIdsByMediaId = currentArtifacts,
                        SelectedMediaIds = selectedIds,
                        CurrentMediaId = context.Session.CurrentMediaId ?? imported[0].Id
                    },
                    $"导入 {imported.Count} 张素材",
                    [],
                    imported.Select(item => item.Id).ToArray(),
                    []);
                updated = NextRevision(updated);
                var intent = CommitSession(context.Epoch, updated, clearColorDraft: true, value => ProjectCommittedPhotos(value, updated) with
                {
                    Message = $"已导入 {imported.Count} 张素材"
                }, publicationToken: context.Token, beforePublish: () => published = true);
                await PersistAndPreviewAsync(updated, context.Epoch, intent, context.Token).ConfigureAwait(false);
                importCompleted = true;
                committed = imported;
                PublishMediaImportState(
                    context.Epoch,
                    new WMMediaImportState(
                        false,
                        imported.Count,
                        sources.Count,
                        100,
                        WMOperationStage.Completed,
                        $"已导入 {imported.Count} 张素材",
                        operationId),
                    requireOperationId: operationId);
            }
            finally
            {
                if (!published) WMImageImportService.DeleteUnpublishedStorageImports(imported);
                if (!importCompleted)
                    PublishMediaImportState(context.Epoch, WMMediaImportState.Idle, requireOperationId: operationId);
            }
        }, cancellationToken, requiredGeneration: requiredGeneration).ConfigureAwait(false);
        return committed;
    }

    private void PublishMediaImportState(long requiredEpoch, WMMediaImportState nextImport, long? requireOperationId = null)
    {
        WMWorkspaceState? snapshot = null;
        lock (gate)
        {
            if (!IsCurrentLocked(requiredEpoch)) return;
            if (requireOperationId is { } expected && state.MediaImport.OperationId != expected) return;
            if (Equals(state.MediaImport, nextImport)) return;
            state = snapshot = state with { MediaImport = nextImport };
        }
        if (snapshot is not null) Changed.Invoke(snapshot);
    }

    private void ReportMediaImportProgress(
        long requiredEpoch,
        long operationId,
        CancellationToken token,
        WMImageImportProgress report)
    {
        WMWorkspaceState? snapshot = null;
        var scaledProgress = Math.Clamp(report.Percentage * 0.94, 0, 94);
        lock (gate)
        {
            if (token.IsCancellationRequested || !IsCurrentLocked(requiredEpoch)) return;
            var current = state.MediaImport;
            if (!current.IsBusy || current.OperationId != operationId) return;
            var nextProgress = Math.Max(current.Progress, scaledProgress);
            var nextCompleted = Math.Max(current.CompletedCount, report.CompletedCount);
            var message = string.IsNullOrWhiteSpace(report.Message) ? current.Message : report.Message;
            if (nextProgress - current.Progress < 0.4
                && nextCompleted == current.CompletedCount
                && report.Stage == current.Stage
                && string.Equals(message, current.Message, StringComparison.Ordinal))
                return;
            state = snapshot = state with
            {
                MediaImport = current with
                {
                    CompletedCount = nextCompleted,
                    TotalCount = Math.Max(current.TotalCount, report.TotalCount),
                    Progress = nextProgress,
                    Stage = report.Stage,
                    Message = message
                }
            };
        }
        if (snapshot is not null) Changed.Invoke(snapshot);
    }

    public Task RemoveMediaAsync(
        IReadOnlyList<string> mediaIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mediaIds);
        return RunDurableCommandAsync(async context =>
        {
            var active = context.Session.ActiveMediaIds.ToHashSet(StringComparer.Ordinal);
            var removed = mediaIds.Where(active.Contains).Distinct(StringComparer.Ordinal).ToArray();
            if (removed.Length == 0) return;
            var updated = UpdateMediaMembership(
                context.Session,
                removed.Length == 1 ? "移除素材" : $"移除 {removed.Length} 张素材",
                [],
                [],
                removed);
            updated = NextRevision(updated);
            var intent = CommitSession(context.Epoch, updated, clearColorDraft: true, value => ProjectCommittedPhotos(value, updated),
                publicationToken: context.Token);
            await PersistAndPreviewAsync(updated, context.Epoch, intent, context.Token).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task<string> CreateDerivedMediaAsync(
        WMDerivedMediaRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CreateDerivedMediaCoreAsync(request, cancellationToken);
    }

    private async Task<string> CreateDerivedMediaCoreAsync(
        WMDerivedMediaRequest request,
        CancellationToken cancellationToken)
    {
        var derivedMediaId = Guid.NewGuid().ToString("N");
        await RunDurableCommandAsync(async context =>
        {
            using var operation = jobs.Begin(context.Token);
            WMWorkspaceSession? working = null;
            var published = false;
            try
            {
                if (derivedMediaProcessor is null)
                    throw new PlatformNotSupportedException("当前宿主未注册派生素材处理器。");
                var sourceIds = request.SourceMediaIds.Distinct(StringComparer.Ordinal).ToArray();
                if (sourceIds.Length < 2)
                    throw new InvalidOperationException("派生素材至少需要两张源图片。");
                var sourceById = Catalog(context.Session).ToDictionary(item => item.Id, StringComparer.Ordinal);
                if (sourceIds.Any(id => !sourceById.ContainsKey(id)))
                    throw new InvalidOperationException("派生素材的源图片已不存在。");
                var sources = sourceIds.Select(id => sourceById[id]).ToArray();
                var inputs = sources.Select(item => ResolveArtifact(context.Session, item)).ToArray();
                var now = DateTime.UtcNow;
                var checkpoint = new WMWorkspaceJobCheckpoint(
                    Guid.NewGuid().ToString("N"),
                    WMWorkspaceJobKind.DerivedMedia,
                    WMWorkspaceJobStatus.Running,
                    System.Text.Json.JsonSerializer.Serialize(request, WMWorkspaceOperationJsonContext.Default.WMDerivedMediaRequest),
                    [],
                    now,
                    now);
                operation.Token.ThrowIfCancellationRequested();
                working = NextRevision(context.Session with { ActiveJobCheckpoint = checkpoint });
                CommitPassiveSession(context.Epoch, working, value => value with
                {
                    ActiveJob = WMWorkspaceProjection.Job(checkpoint),
                    CollageTool = value.CollageTool with { IsBusy = true },
                    Message = "正在生成拼图…",
                    ErrorMessage = null,
                    CanCancel = true
                });
                await PersistAsync(working, context.Epoch, context.Token).ConfigureAwait(false);
                operation.Token.ThrowIfCancellationRequested();
                var generated = await derivedMediaProcessor.ExecuteAsync(
                    request,
                    inputs,
                    sessionStore.GetSessionDirectory(context.Session.Id),
                    operation.Token).ConfigureAwait(false);
                operation.Token.ThrowIfCancellationRequested();

                var artifact = generated.Artifact;
                if (!File.Exists(artifact.FilePath))
                    throw new FileNotFoundException("派生素材产物不存在。", artifact.FilePath);
                var source = sources[0];
                var media = new WMWorkspaceMedia
                {
                    Id = derivedMediaId,
                    DisplayName = string.IsNullOrWhiteSpace(request.SuggestedFileName)
                        ? generated.SuggestedFileName
                        : request.SuggestedFileName,
                    OriginalReference = source.OriginalReference,
                    Artifact = artifact,
                    IsSelected = request.SelectResult
                };
                var currentArtifacts = new Dictionary<string, string>(
                    working.CurrentArtifactIdsByMediaId, StringComparer.Ordinal)
                {
                    [derivedMediaId] = artifact.Id
                };
                var selected = request.SelectResult
                    ? working.SelectedMediaIds.Append(derivedMediaId).Distinct(StringComparer.Ordinal).ToArray()
                    : working.SelectedMediaIds;
                var assignments = new[]
                {
                    new WMWorkspaceOperationAssignment([derivedMediaId], [generated.Operation])
                };
                var completedCheckpoint = checkpoint with
                {
                    Status = WMWorkspaceJobStatus.Completed,
                    StableArtifactIds = [artifact.Id],
                    UpdatedAtUtc = DateTime.UtcNow
                };
                var updated = UpdateMediaMembership(
                    working with
                    {
                        MediaCatalog = Catalog(working).Append(media).ToArray(),
                        Artifacts = working.Artifacts.Append(artifact)
                            .GroupBy(item => item.Id, StringComparer.Ordinal)
                            .Select(group => group.Last())
                            .ToArray(),
                        CurrentArtifactIdsByMediaId = currentArtifacts,
                        SelectedMediaIds = selected,
                        CurrentMediaId = request.SelectResult ? derivedMediaId : working.CurrentMediaId,
                        ActiveJobCheckpoint = completedCheckpoint
                    },
                    request.Label,
                    assignments,
                    [derivedMediaId],
                    []);
                updated = NextRevision(updated);
                var intent = CommitSession(context.Epoch, updated, clearColorDraft: true, value => value with
                {
                    Media = ProjectMedia(updated),
                    CurrentMediaId = updated.CurrentMediaId,
                    TemplateId = GetEffectiveTemplateId(updated, updated.CurrentMediaId),
                    TemplateEdit = GetEffectiveTemplateEdit(updated, updated.CurrentMediaId),
                    ColorRecipe = CloneRecipe(GetEffectiveColorRecipe(updated, updated.CurrentMediaId)),
                    ColorGradeTool = request.SelectResult
                        ? value.ColorGradeTool with { Draft = new WMColorRecipe { Name = "工作台调整" } }
                        : value.ColorGradeTool,
                    CropTool = CreateCropToolState(updated, updated.CurrentMediaId),
                    TemplateLayout = request.SelectResult ? null : value.TemplateLayout,
                    IsComparingOriginal = request.SelectResult ? false : value.IsComparingOriginal,
                    HasTransientEdits = value.TransientEditMode == WMWorkspaceMode.Collage,
                    TransientEditMode = value.TransientEditMode == WMWorkspaceMode.Collage
                        ? WMWorkspaceMode.Collage
                        : null,
                    ActiveJob = WMWorkspaceProjection.Job(completedCheckpoint),
                    CollageTool = value.CollageTool with { IsBusy = false },
                    CanCancel = false,
                    Message = "拼图已生成"
                }, operation.Token);
                published = true;
                // A cancellation received after publication cannot undo the committed transaction.
                await PersistAndPreviewAsync(updated, context.Epoch, intent, CancellationToken.None).ConfigureAwait(false);
                await RecordTraceAsync(
                    updated.Id,
                    artifact.ContentHash,
                    checkpoint.Id,
                    "derived-media-completed",
                    cacheHit: false,
                    canceled: false,
                    errorCode: null).ConfigureAwait(false);
            }
            catch (Exception error) when (working is not null && !published && IsCurrent(context.Epoch))
            {
                var canceled = operation.IsCancellationRequested || error is OperationCanceledException;
                var ended = working.ActiveJobCheckpoint! with
                {
                    Status = canceled ? WMWorkspaceJobStatus.Canceled : WMWorkspaceJobStatus.Failed,
                    UpdatedAtUtc = DateTime.UtcNow,
                    ErrorMessage = canceled ? null : error.Message
                };
                var updated = NextRevision(working with { ActiveJobCheckpoint = ended });
                CommitPassiveSession(context.Epoch, updated, value => value with
                {
                    ActiveJob = WMWorkspaceProjection.Job(ended),
                    CollageTool = value.CollageTool with { IsBusy = false },
                    Message = canceled ? "拼图生成已取消" : "拼图生成失败",
                    ErrorMessage = ended.ErrorMessage,
                    CanCancel = false
                });
                await PersistAsync(updated, context.Epoch, CancellationToken.None).ConfigureAwait(false);
                operation.Token.ThrowIfCancellationRequested();
                throw;
            }
            finally { jobs.Complete(operation); }
        }, cancellationToken).ConfigureAwait(false);
        return derivedMediaId;
    }

    public Task BeginCropEditAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        WMWorkspaceState next;
        lock (gate)
        {
            if (closed || session is null)
                throw new InvalidOperationException("工作台会话尚未打开。");
            var media = session.Media.FirstOrDefault(item => item.Id == session.CurrentMediaId)
                        ?? session.Media.FirstOrDefault()
                        ?? throw new InvalidOperationException("当前没有可裁切的图片。");
            if (state.TransientEditMode == WMWorkspaceMode.Crop) return Task.CompletedTask;
            cropReturnMode = state.Mode == WMWorkspaceMode.Crop
                ? WMWorkspaceMode.Template
                : state.Mode;
            var committed = WMCropPlanner.Normalize(
                GetEffectiveCropSettings(session, media.Id),
                media.Artifact.Width,
                media.Artifact.Height);
            intentRevision++;
            state = next = state with
            {
                Mode = WMWorkspaceMode.Crop,
                CropTool = new WMCropToolState(committed, committed, false),
                HasTransientEdits = true,
                TransientEditMode = WMWorkspaceMode.Crop,
                IsComparingOriginal = false,
                ErrorMessage = null
            };
        }
        Changed.Invoke(next);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Updates only the in-memory gesture draft. No render version is queued here.
    /// </summary>
    public Task UpdateCropDraftAsync(
        WMCropSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        cancellationToken.ThrowIfCancellationRequested();
        WMWorkspaceState? next = null;
        lock (gate)
        {
            if (closed || session is null || state.TransientEditMode != WMWorkspaceMode.Crop)
                return Task.CompletedTask;
            var media = session.Media.FirstOrDefault(item => item.Id == session.CurrentMediaId);
            if (media is null) return Task.CompletedTask;
            var normalized = WMCropPlanner.Normalize(
                settings,
                media.Artifact.Width,
                media.Artifact.Height);
            state = next = state with
            {
                CropTool = state.CropTool with
                {
                    Draft = normalized,
                    IsDirty = normalized != state.CropTool.Committed
                }
            };
        }
        if (next is not null) Changed.Invoke(next);
        return Task.CompletedTask;
    }

    public Task CommitCropDraftAsync(CancellationToken cancellationToken = default) =>
        RunDurableCommandAsync(async context =>
        {
            var media = context.Session.Media.FirstOrDefault(item => item.Id == context.Session.CurrentMediaId);
            if (media is null) return;
            WMCropSettings draft;
            WMWorkspaceMode returnMode;
            lock (gate)
            {
                if (state.TransientEditMode != WMWorkspaceMode.Crop) return;
                draft = WMCropPlanner.Normalize(
                    state.CropTool.Draft,
                    media.Artifact.Width,
                    media.Artifact.Height);
                returnMode = cropReturnMode is null or WMWorkspaceMode.Crop
                    ? WMWorkspaceMode.Template
                    : cropReturnMode.Value;
            }
            var committed = WMCropPlanner.Normalize(
                GetEffectiveCropSettings(context.Session, media.Id),
                media.Artifact.Width,
                media.Artifact.Height);
            // Aspect preset metadata alone must not create work when both states
            // describe the same unmodified source image.
            if (draft == committed
                || (WMCropPlanner.IsIdentity(draft) && WMCropPlanner.IsIdentity(committed)))
            {
                cropReturnMode = null;
                TryUpdate(context.Epoch, null, value => value with
                {
                    Mode = returnMode,
                    CropTool = new WMCropToolState(committed, committed, false),
                    HasTransientEdits = false,
                    TransientEditMode = null
                });
                return;
            }

            var cropOverrides = new Dictionary<string, WMCropSettings>(
                context.Session.CropSettingsByMediaId,
                StringComparer.Ordinal)
            {
                [media.Id] = draft
            };
            var updated = AppendTransaction(
                context.Session with { CropSettingsByMediaId = cropOverrides },
                "裁切图片",
                WMImageOperationKind.Crop,
                [media.Id],
                draft,
                WMImageJsonContext.Default.WMCropSettings);
            updated = NextRevision(updated with
            {
                Mode = context.Session.Mode == WMWorkspaceMode.Crop
                    ? returnMode
                    : context.Session.Mode
            });
            cropReturnMode = null;
            var intent = CommitSession(context.Epoch, updated, clearColorDraft: false, value => value with
            {
                Mode = returnMode,
                CropTool = new WMCropToolState(draft, draft, false),
                HasTransientEdits = false,
                TransientEditMode = null,
                IsComparingOriginal = false,
                Message = "裁切已应用",
                Activity = updated.Mode == WMWorkspaceMode.TemplateDesign ? value.Activity : WMWorkspaceActivity.Previewing
            });
            await PersistAndPreviewAsync(updated, context.Epoch, intent, context.Token).ConfigureAwait(false);
        }, cancellationToken);

    public Task SetModeAsync(WMWorkspaceMode mode, CancellationToken cancellationToken = default) =>
        SetModeAsync(mode, emptyMultiFrameDefault: null, cancellationToken);

    public Task SetDesktopModeAsync(WMWorkspaceMode mode, CancellationToken cancellationToken = default) =>
        SetModeAsync(mode, WMStackMode.StaticSky, cancellationToken);

    private Task SetModeAsync(WMWorkspaceMode mode, WMStackMode? emptyMultiFrameDefault, CancellationToken cancellationToken)
    {
        if (watermarkOnly) return Task.CompletedTask;
        if (mode == WMWorkspaceMode.ColorGrade && TryGetColorEngineUnavailable(out var reason))
        {
            UpdateCurrent(value => value with
            {
                ErrorMessage = reason,
                Message = string.Empty
            });
            return RecordLogSafeAsync(
                WMDiagnosticLogLevel.Error,
                "workspace-color-engine-unavailable",
                reason,
                State.SessionId);
        }

        return mode == WMWorkspaceMode.Crop
            ? BeginCropEditAsync(cancellationToken)
            : RunDurableCommandAsync(async context =>
        {
            WMColorRecipe? pendingColor;
            WMApplyScope pendingScope;
            bool initializeMultiFrame;
            lock (gate)
            {
                if (state.TransientEditMode == WMWorkspaceMode.Crop) return;
                initializeMultiFrame = emptyMultiFrameDefault.HasValue && mode == WMWorkspaceMode.MultiFrame
                    && context.Session.Media.Count == 0 && context.Session.MultiFrameConfiguration is null
                    && state.TransientEditMode != WMWorkspaceMode.MultiFrame;
                if (context.Session.Mode == mode && !initializeMultiFrame) return;
                pendingColor = state.HasTransientEdits && draftColorRecipe is not null
                    ? NormalizeRecipe(draftColorRecipe)
                    : null;
                pendingScope = state.ApplyScope;
            }
            var initialMultiFrame = initializeMultiFrame
                ? NormalizeMultiFrameDraft(null, context.Session.Media, emptyMultiFrameDefault.GetValueOrDefault())
                : null;
            var initialCapability = initialMultiFrame is null ? null : GetMultiFrameCapability(initialMultiFrame);
            var updated = context.Session;
            if (pendingColor is not null)
            {
                var targetIds = ResolveTargetMediaIds(updated, pendingScope);
                if (targetIds.Count == 0)
                {
                    updated = updated with { ColorRecipe = CloneRecipe(pendingColor) };
                }
                else
                {
                    var overrides = updated.ColorRecipesByMediaId.ToDictionary(
                        pair => pair.Key,
                        pair => CloneRecipe(pair.Value),
                        StringComparer.Ordinal);
                    foreach (var mediaId in targetIds) overrides[mediaId] = CloneRecipe(pendingColor);
                    updated = AppendTransaction(
                        updated with { ColorRecipesByMediaId = overrides },
                        "调整颜色",
                        WMImageOperationKind.ColorGrade,
                        targetIds,
                        pendingColor,
                        WMImageJsonContext.Default.WMColorRecipe);
                }
            }
            updated = NextRevision(updated with
            {
                Mode = mode,
                MultiFrameConfiguration = initialMultiFrame ?? updated.MultiFrameConfiguration
            });
            var intent = CommitSession(context.Epoch, updated, clearColorDraft: pendingColor is not null, value => value with
            {
                Mode = mode,
                ColorRecipe = pendingColor is null
                    ? value.ColorRecipe
                    : CloneRecipe(GetEffectiveColorRecipe(updated, updated.CurrentMediaId)),
                ColorGradeTool = pendingColor is null
                    ? value.ColorGradeTool
                    : UseColorDraft(value.ColorGradeTool, GetEffectiveColorRecipe(updated, updated.CurrentMediaId)) with
                    {
                        IsBusy = false
                    },
                MultiFrameTool = initialMultiFrame is null ? value.MultiFrameTool
                    : value.MultiFrameTool with { Draft = initialMultiFrame, Capability = initialCapability },
                HasTransientEdits = pendingColor is null && value.HasTransientEdits,
                TransientEditMode = pendingColor is null ? value.TransientEditMode : null,
                ErrorMessage = null,
                IsComparingOriginal = false
            });
            await PersistAsync(updated, context.Epoch, context.Token).ConfigureAwait(false);
            if (pendingColor is not null)
                await QueuePreviewTrackedAsync(updated, context.Epoch, intent, context.Token).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task ApplyTemplateAsync(string? templateId, CancellationToken cancellationToken = default) =>
        ApplyTemplateAsync(templateId, WMApplyScope.Selected, cancellationToken);

    public Task ApplyTemplateAsync(
        string? templateId,
        WMApplyScope scope,
        CancellationToken cancellationToken = default) =>
        CommitTemplateAsync(
            new WMWorkspaceTemplateEdit(templateId, null),
            scope,
            cancellationToken);

    public async Task PreviewTemplateAsync(
        WMWorkspaceTemplateEdit edit,
        WMApplyScope scope,
        CancellationToken cancellationToken = default,
        long? requiredGeneration = null, string? requiredMediaId = null)
    {
        ArgumentNullException.ThrowIfNull(edit);
        cancellationToken.ThrowIfCancellationRequested();
        edit = await ResolveTemplatePreviewEditAsync(edit, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        WMWorkspaceSession previewSession;
        long currentEpoch;
        long intent;
        lock (gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (requiredGeneration.HasValue && requiredGeneration != epoch || requiredMediaId is not null && requiredMediaId != session?.CurrentMediaId) throw new OperationCanceledException("模板编辑会话已切换。", cancellationToken);
            if (closed || session is null || epochCancellation is null)
                throw new InvalidOperationException("工作台会话尚未打开。");
            currentEpoch = epoch;
            var targetIds = ResolveTargetMediaIds(session, scope);
            if (targetIds.Count == 0) return;
            previewSession = SetTemplateSelection(
                session,
                "预览模板",
                targetIds,
                new WMWorkspaceTemplateSelection(edit.TemplateId, edit.CanvasJson));
            intent = ++intentRevision;
            state = state with
            {
                TemplateId = edit.TemplateId,
                TemplateEdit = edit,
                // The current layout and preview URL were produced for the
                // previously selected template.  The desktop editor must not
                // combine that geometry with the new canvas while the latest
                // render is still in flight, otherwise the first frame is
                // displayed with the previous template's aspect ratio.
                TemplateLayout = null,
                HasTransientEdits = true,
                TransientEditMode = WMWorkspaceMode.Template,
                IsComparingOriginal = false
            };
        }
        Changed.Invoke(State);
        await QueuePreviewTrackedAsync(
            previewSession, currentEpoch, intent, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<WMWorkspaceTemplateEdit> ResolveTemplatePreviewEditAsync(
        WMWorkspaceTemplateEdit edit,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(edit.TemplateId)
            || !string.IsNullOrWhiteSpace(edit.CanvasJson)) return edit;
        var canvas = await Global.GetCanvas(edit.TemplateId)
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("所选模板已不存在。");
        WMLayoutMigration.UpgradeInMemory(canvas);
        var defaultPath = Path.Combine(Global.AppPath.TemplatesFolder, edit.TemplateId, "default.jpg");
        return edit with
        {
            CanvasJson = Global.CanvasSerialize(canvas),
            DefaultPrimaryPath = edit.DefaultPrimaryPath ?? (File.Exists(defaultPath) ? defaultPath : "")
        };
    }

    public Task CommitTemplateAsync(
        WMWorkspaceTemplateEdit edit,
        WMApplyScope scope,
        CancellationToken cancellationToken = default,
        long? requiredGeneration = null, string? requiredMediaId = null, long? requiredRevision = null) =>
        CommitTemplateCoreAsync(edit, scope, cancellationToken, requiredGeneration, requiredMediaId, requiredRevision, null, null);

    public Task CommitTemplateForMediaAsync(
        WMWorkspaceTemplateEdit edit, string mediaId, long requiredGeneration, CancellationToken cancellationToken = default) =>
        CommitTemplateForMediaAsync(edit, [mediaId], requiredGeneration, cancellationToken);

    public Task CommitTemplateForMediaAsync(
        WMWorkspaceTemplateEdit edit, IReadOnlyList<string> mediaIds, long requiredGeneration, CancellationToken cancellationToken = default) =>
        CommitTemplateCoreAsync(edit, WMApplyScope.Current, cancellationToken, requiredGeneration, null, null, null, null,
            mediaIds.Distinct(StringComparer.Ordinal).ToArray());

    internal Task CommitAppliedTemplateAsync(WMWorkspaceTemplateEdit edit, WMApplyScope scope, WMWorkspaceTemplateEdit preview,
        long generation, string? mediaId, CancellationToken token) =>
        CommitTemplateCoreAsync(edit, scope, token, generation, mediaId, requiredRevision: null,
            ownsInstance: () =>
            {
                lock (gate) return OwnsAppliedPreview(preview);
            }, onInstanceAccepted: null);

    // The controller gate must be held when verifying ownership of the published preview.
    private bool OwnsAppliedPreview(WMWorkspaceTemplateEdit preview) =>
        state.Mode == WMWorkspaceMode.Template && ReferenceEquals(state.TemplateEdit, preview);

    private Task CommitTemplateCoreAsync(
        WMWorkspaceTemplateEdit edit, WMApplyScope scope, CancellationToken cancellationToken,
        long? requiredGeneration, string? requiredMediaId, long? requiredRevision,
        Func<bool>? ownsInstance, Action? onInstanceAccepted, IReadOnlyList<string>? explicitTargets = null) =>
        RunDurableCommandAsync(async context =>
        {
            if (requiredGeneration.HasValue && requiredGeneration != context.Epoch
                || requiredMediaId is not null && requiredMediaId != context.Session.CurrentMediaId
                || requiredRevision.HasValue && requiredRevision != context.Session.Revision
                || ownsInstance?.Invoke() == false)
                throw new OperationCanceledException("模板编辑会话已切换。", context.Token);
            ArgumentNullException.ThrowIfNull(edit);
            var templateId = edit.TemplateId;
            var targetIds = explicitTargets ?? ResolveTargetMediaIds(context.Session, scope);
            if (targetIds.Count == 0 || explicitTargets is not null
                && explicitTargets.Except(context.Session.Media.Select(media => media.Id)).Any()) return;
            var targetsCurrent = context.Session.CurrentMediaId is { } current && targetIds.Contains(current);
            if (explicitTargets is not null && targetsCurrent && State.HasTransientEdits)
                throw new OperationCanceledException("请先应用或取消当前水印调整。", context.Token);
            if (string.IsNullOrWhiteSpace(edit.CanvasJson)
                && targetIds.All(mediaId => GetEffectiveTemplateId(context.Session, mediaId) == templateId)) return;
            var selection = new WMWorkspaceTemplateSelection(templateId, null);
            string? snapshotDirectory = null;
            var published = false;
            try
            {
                if (!string.IsNullOrWhiteSpace(templateId))
                {
                    var canvas = string.IsNullOrWhiteSpace(edit.CanvasJson)
                        ? await Global.GetCanvas(templateId).WaitAsync(context.Token).ConfigureAwait(false)
                        : Global.ReadConfig(edit.CanvasJson);
                    if (canvas is null) throw new InvalidOperationException("所选模板已不存在。");
                    (selection, snapshotDirectory) = await templateSnapshots.PrepareSelectionAsync(
                        context.Session, templateId, canvas, context.Token, edit.DefaultPrimaryPath).ConfigureAwait(false);
                    selection = selection with { LibraryFolder = edit.LibraryFolder };
                }
                var updated = SetTemplateSelection(
                    context.Session,
                    templateId is null ? "移除模板" : "应用模板",
                    targetIds,
                    selection);
                updated = NextRevision(updated);
                if (explicitTargets is not null && !targetsCurrent)
                {
                    // A background assignment has no foreground preview to publish before saving.
                    context.Token.ThrowIfCancellationRequested();
                    await sessionStore.SaveAsync(updated, context.Token).ConfigureAwait(false);
                    published = true;
                    CommitPassiveSession(context.Epoch, updated, value => value);
                    return;
                }
                var currentTemplate = GetEffectiveTemplateId(updated, updated.CurrentMediaId);
                var intent = CommitSession(context.Epoch, updated, clearColorDraft: false, value => value with
                {
                    TemplateId = currentTemplate,
                    TemplateEdit = GetEffectiveTemplateEdit(updated, updated.CurrentMediaId),
                    HasTransientEdits = false,
                    TransientEditMode = null,
                    IsComparingOriginal = false
                }, publicationToken: context.Token, beforePublish: () =>
                {
                    if (ownsInstance?.Invoke() == false)
                        throw new OperationCanceledException("模板编辑会话已切换。", context.Token);
                    if (explicitTargets is not null && state.HasTransientEdits)
                        throw new OperationCanceledException("请先应用或取消当前水印调整。", context.Token);
                    published = true;
                    onInstanceAccepted?.Invoke();
                });
                await PersistAndPreviewAsync(updated, context.Epoch, intent, context.Token).ConfigureAwait(false);
            }
            finally
            {
                if (!published) WMTemplateSnapshotService.DiscardPreparedSelection(snapshotDirectory);
            }
        }, cancellationToken, nameof(CommitTemplateAsync));

    public Task DiscardTransientEditsAsync(CancellationToken cancellationToken = default, long? requiredGeneration = null, string? requiredMediaId = null) =>
        DiscardTransientEditsAsync(cancellationToken, requiredGeneration, requiredMediaId, preview: null);

    internal Task DiscardTransientEditsAsync(CancellationToken cancellationToken, long? requiredGeneration, string? requiredMediaId,
        WMWorkspaceTemplateEdit? preview)
    {
        cancellationToken.ThrowIfCancellationRequested();
        WMWorkspaceSession current;
        WMWorkspaceMode? transientMode;
        long currentEpoch;
        long intent;
        lock (gate)
        {
            if (requiredGeneration.HasValue && requiredGeneration != epoch
                || requiredMediaId is not null && requiredMediaId != session?.CurrentMediaId
                || preview is not null && !OwnsAppliedPreview(preview))
                throw new OperationCanceledException("模板编辑会话已切换。", cancellationToken);
            if (closed || session is null || epochCancellation is null) return Task.CompletedTask;
            transientPreviews.Cancel(); gpuPreviews.Cancel();
            colorReferenceRevision++; colorReferences.Cancel();
            current = session;
            transientMode = state.TransientEditMode;
            currentEpoch = epoch;
            var discardedCropReturnMode = cropReturnMode is null or WMWorkspaceMode.Crop
                ? WMWorkspaceMode.Template
                : cropReturnMode.Value;
            draftColorRecipe = null;
            cropReturnMode = null;
            intent = ++intentRevision;
            state = state with
            {
                TemplateId = GetEffectiveTemplateId(current, current.CurrentMediaId),
                TemplateEdit = GetEffectiveTemplateEdit(current, current.CurrentMediaId),
                ColorRecipe = CloneRecipe(GetWorkspaceColorRecipe(current, current.CurrentMediaId)),
                ColorGradeTool = UseColorDraft(state.ColorGradeTool, GetWorkspaceColorRecipe(current, current.CurrentMediaId)) with
                {
                    IsBusy = false, ReferenceImportPending = false
                },
                MultiFrameTool = RestoreMultiFrameTool(state.MultiFrameTool, current),
                CollageTool = state.CollageTool with
                {
                    Draft = NormalizeCollageDraft(current.CollageConfiguration, current.Media)
                },
                CropTool = CreateCropToolState(current, current.CurrentMediaId),
                Mode = transientMode == WMWorkspaceMode.Crop
                    ? discardedCropReturnMode
                    : state.Mode,
                HasTransientEdits = false,
                TransientEditMode = null,
                IsComparingOriginal = false
            };
        }
        Changed.Invoke(State);
        return current.Media.Count == 0
               || transientMode is WMWorkspaceMode.MultiFrame or WMWorkspaceMode.Collage or WMWorkspaceMode.Crop
            ? Task.CompletedTask
            : QueuePreviewTrackedAsync(current, currentEpoch, intent, cancellationToken);
    }

    public Task UpdateColorGradeAsync(
        WMColorRecipe recipe,
        bool createHistoryEntry,
        CancellationToken cancellationToken = default)
        => UpdateColorGradeAsync(recipe, createHistoryEntry, WMApplyScope.Selected, cancellationToken);

    public Task UpdateColorGradeAsync(
        WMColorRecipe recipe,
        bool createHistoryEntry,
        WMApplyScope scope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        EnsureColorEngineAvailable();
        var normalized = NormalizeRecipe(recipe);
        return createHistoryEntry
            ? CommitColorGradeAsync(normalized, scope, cancellationToken)
            : PreviewColorGradeAsync(cancellationToken, normalized, scope);
    }

    public void SetApplyScope(WMApplyScope scope) =>
        UpdateCurrent(value => value with { ApplyScope = scope });

    public Task UpdateColorDraftAsync(
        WMColorRecipe recipe,
        CancellationToken cancellationToken = default) => UpdateColorDraftCore(recipe, cancellationToken);

    private Task UpdateColorDraftCore(WMColorRecipe recipe, CancellationToken cancellationToken,
        long? requiredEpoch = null, long? requiredReference = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(recipe);
        EnsureColorEngineAvailable();
        var normalized = NormalizeRecipe(recipe);
        CancellationTokenSource? debounce = null;
        CancellationToken debounceToken = default;
        long currentEpoch;
        long currentIntent = 0;
        var useGpu = false;
        lock (gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (requiredEpoch.HasValue && (!IsCurrentLocked(requiredEpoch.Value, null) || requiredReference != colorReferenceRevision))
                throw new OperationCanceledException("参考图会话已失效。", cancellationToken);
            if (closed || session is null || epochCancellation is null)
                throw new InvalidOperationException("工作台会话尚未打开。");
            if (!requiredReference.HasValue) { colorReferenceRevision++; colorReferences.Cancel(); }
            currentEpoch = epoch;
            useGpu = colorPipelineCompiler is not null && gpuColorPreviewAvailable == true;
            if (useGpu)
                currentIntent = ++intentRevision;
            else
            {
                debounce = transientPreviews.ReplaceDebounce(
                    cancellationToken,
                    epochCancellation.Token);
                debounceToken = debounce.Token;
            }
            draftColorRecipe = CloneRecipe(normalized);
            state = state with
            {
                ColorRecipe = CloneRecipe(normalized),
                ColorGradeTool = UseColorDraft(state.ColorGradeTool, normalized) with
                {
                    ReferenceImportPending = requiredReference.HasValue && state.ColorGradeTool.ReferenceImportPending,
                    IsBusy = false
                },
                HasTransientEdits = true,
                TransientEditMode = WMWorkspaceMode.ColorGrade
            };
        }
        Changed.Invoke(State);
        var task = useGpu
            ? PreviewColorDraftGpuAsync(normalized, currentEpoch, currentIntent, cancellationToken)
            : PreviewColorDraftAfterDelayAsync(debounce!, debounceToken);
        TrackOwned(task);
        return Task.CompletedTask;
    }

    public Task SetColorPreviewCapabilityAsync(
        WMColorPreviewCapability capability,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(capability);
        bool fallbackToCpu;
        WMColorRecipe? resumedRecipe = null;
        lock (gate)
        {
            var wasAvailable = gpuColorPreviewAvailable == true;
            gpuColorPreviewAvailable = capability.Supported && capability.Validated;
            gpuPreviewBackend = capability.Backend;
            if (!wasAvailable && gpuColorPreviewAvailable.Value && colorPipelineCompiler is not null
                && state.HasTransientEdits && state.Mode == WMWorkspaceMode.ColorGrade)
                resumedRecipe = CloneRecipe(draftColorRecipe ?? state.ColorGradeTool.Draft);
            fallbackToCpu = !gpuColorPreviewAvailable.Value
                && state.HasTransientEdits
                && state.Mode == WMWorkspaceMode.ColorGrade;
            state = state with
            {
                PreviewPresentation = state.PreviewPresentation with
                {
                    Backend = gpuColorPreviewAvailable.Value
                        ? gpuPreviewBackend
                        : WMInteractivePreviewBackend.CpuSkia,
                    ColorProgram = resumedRecipe is not null || !gpuColorPreviewAvailable.Value ? null : state.PreviewPresentation.ColorProgram,
                    FallbackReason = capability.Reason
                }
            };
        }
        Changed.Invoke(State);
        var diagnostic = RecordLogSafeAsync(
            capability.Supported && capability.Validated
                ? WMDiagnosticLogLevel.Information
                : WMDiagnosticLogLevel.Warning,
            "workspace-color-preview-backend",
            capability.Supported && capability.Validated
                ? $"实时调色已启用{capability.Backend}。"
                : "实时调色已降级到CPU。",
            State.SessionId,
            properties: new Dictionary<string, string>
            {
                ["backend"] = capability.Supported && capability.Validated ? capability.Backend.ToString() : "CpuSkia",
                ["renderer"] = capability.Renderer ?? "unknown",
                ["pipelineVersion"] = capability.PipelineVersion.ToString(),
                ["validated"] = capability.Validated.ToString(),
                ["averageDeltaE"] = capability.AverageDeltaE?.ToString("0.###") ?? string.Empty,
                ["maximumDeltaE"] = capability.MaximumDeltaE?.ToString("0.###") ?? string.Empty,
                ["fallbackReason"] = capability.Reason ?? string.Empty
            });
        if (resumedRecipe is not null)
            return Task.WhenAll(diagnostic, UpdateColorDraftAsync(resumedRecipe, cancellationToken));
        return fallbackToCpu ? Task.WhenAll(diagnostic, PreviewColorGradeAsync(cancellationToken)) : diagnostic;
    }

    public Task RecordColorPreviewPerformanceAsync(WMColorPreviewPerformanceSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        var metric = sample.Stage switch
        {
            "texture-upload" => WMWorkspaceMetricStage.GpuUpload,
            "frame" => WMWorkspaceMetricStage.GpuFrame,
            "context-created" => WMWorkspaceMetricStage.ContextCreated,
            "context-lost" => WMWorkspaceMetricStage.ContextLost,
            _ => (WMWorkspaceMetricStage?)null
        };
        if (metric is { } stage) performanceCounters?.Increment(stage);
        string? sessionId;
        lock (gate) sessionId = state.SessionId;
        return RecordLogSafeAsync(
            WMDiagnosticLogLevel.Debug,
            "workspace-color-preview-performance",
            $"{sample.Backend}调色{sample.Stage}耗时 {sample.DurationMilliseconds:0.###} ms。",
            sessionId,
            properties: new Dictionary<string, string>
            {
                ["backend"] = sample.Backend.ToString(),
                ["stage"] = sample.Stage,
                ["durationMs"] = sample.DurationMilliseconds.ToString("0.###"),
                ["detail"] = sample.Detail ?? string.Empty
            });
    }

    private async Task PreviewColorDraftAfterDelayAsync(
        CancellationTokenSource debounce,
        CancellationToken token)
    {
        try
        {
            await Task.Delay(100, token).ConfigureAwait(false);
            await PreviewColorGradeAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            transientPreviews.Complete(debounce);
            debounce.Dispose();
        }
    }

    private async Task PreviewColorDraftGpuAsync(
        WMColorRecipe recipe,
        long currentEpoch,
        long currentIntent,
        CancellationToken cancellationToken)
    {
        if (colorPipelineCompiler is null) return;
        WMWorkspaceSession snapshot;
        WMWorkspaceMedia media;
        CancellationToken epochToken;
        CancellationTokenSource requestCancellation;
        CancellationToken requestToken;
        WMInteractivePreviewBackend backend;
        lock (gate)
        {
            if (!IsCurrentLocked(currentEpoch, currentIntent) || session is null || epochCancellation is null) return;
            snapshot = session;
            epochToken = epochCancellation.Token;
            media = snapshot.Media.FirstOrDefault(item => item.Id == snapshot.CurrentMediaId)
                    ?? snapshot.Media.FirstOrDefault()
                    ?? throw new InvalidOperationException("工作台没有可调色素材。");
            media = media with { Artifact = ResolveArtifact(snapshot, media) };
            backend = gpuPreviewBackend;
            requestCancellation = gpuPreviews.ReplaceDebounce(cancellationToken, epochToken);
            requestToken = requestCancellation.Token;
        }
        try
        {
            var basePlan = await renderPlanCompiler.CompileAsync(
                snapshot,
                media.Id,
                WMRenderTarget.InteractiveBase(),
                requestToken).ConfigureAwait(false);
            if (!IsCurrent(currentEpoch, currentIntent)) return;
            var basePreviewTask = GetOrCreateColorBaseAsync(
                snapshot, media, basePlan, currentEpoch, currentIntent, epochToken);
            var colorInput = basePlan.ColorInputArtifact;
            var useLinearBase = basePlan.Steps.Count == 0
                && colorInput.RawColorMetadata is not null
                && !string.IsNullOrWhiteSpace(colorInput.LinearPreviewPath)
                && File.Exists(colorInput.LinearPreviewPath);
            if (!useLinearBase && colorInput.LinearPreviewPath is not null)
                colorInput = colorInput with { LinearPreviewPath = null, RawColorMetadata = null };
            if (recipe.ReferenceMapping.Enabled && recipe.ReferenceProfile is not null && basePlan.Steps.Count > 0)
            {
                var prepared = await basePreviewTask.ConfigureAwait(false);
                requestToken.ThrowIfCancellationRequested();
                var product = prepared.Artifact ?? await previewService.RenderAsync(basePlan, 0, requestToken).ConfigureAwait(false);
                colorInput = colorInput with { FilePath = product.FilePath, PreviewPath = product.FilePath, Width = product.Width, Height = product.Height };
            }
            var programTask = colorPipelineCompiler.CompileAsync(colorInput, recipe, requestToken);
            await Task.WhenAll(basePreviewTask, programTask).ConfigureAwait(false);
            var basePreview = await basePreviewTask.ConfigureAwait(false);
            var program = await programTask.ConfigureAwait(false);
            requestToken.ThrowIfCancellationRequested();
            if (!IsCurrent(currentEpoch, currentIntent)) return;
            var version = Interlocked.Increment(ref nextBlobVersion);
            TryUpdate(currentEpoch, currentIntent, value => value with
            {
                Activity = value.Activity == WMWorkspaceActivity.Previewing
                    ? WMWorkspaceActivity.PreviewReady
                    : value.Activity,
                Stage = WMOperationStage.Completed,
                Message = string.Empty,
                Progress = 100,
                CanCancel = false,
                PreviewPresentation = new WMWorkspacePreviewPresentation(
                    version,
                    basePreview.Fingerprint,
                    basePreview.Url,
                    value.PreviewUrl,
                    program,
                    backend,
                    IsSettled: false,
                    FallbackReason: null,
                    LinearBasePath: useLinearBase ? colorInput.LinearPreviewPath : null)
            });
            await RecordLogSafeAsync(
                WMDiagnosticLogLevel.Information,
                "workspace-gpu-preview-updated",
                "GPU调色参数已更新。",
                snapshot.Id,
                properties: new Dictionary<string, string>
                {
                    ["backend"] = backend.ToString(),
                    ["programFingerprint"] = program.ProgramFingerprint,
                    ["baseFingerprint"] = basePreview.Fingerprint
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            lock (gate)
            {
                if (!IsCurrentLocked(currentEpoch, currentIntent) || requestToken.IsCancellationRequested) return;
                gpuColorPreviewAvailable = false;
            }
            TryUpdate(currentEpoch, currentIntent, value => value with
            {
                PreviewPresentation = value.PreviewPresentation with
                {
                    Backend = WMInteractivePreviewBackend.CpuSkia,
                    FallbackReason = ex.Message
                }
            });
            await PreviewColorGradeAsync(requestToken).ConfigureAwait(false);
        }
        finally { gpuPreviews.Complete(requestCancellation); requestCancellation.Dispose(); }
    }

    private async Task<ColorBasePreview> GetOrCreateColorBaseAsync(
        WMWorkspaceSession snapshot,
        WMWorkspaceMedia media,
        WMCompiledRenderPlan plan,
        long currentEpoch,
        long currentIntent,
        CancellationToken cancellationToken)
    {
        var fingerprint = await previewService.CreateFingerprintAsync(plan, cancellationToken)
            .ConfigureAwait(false);
        Task<ColorBasePreview> resultTask;
        lock (gate)
        {
            if (!IsCurrentLocked(currentEpoch, currentIntent))
                throw new OperationCanceledException(cancellationToken);
            if (string.Equals(colorBaseFingerprint, fingerprint, StringComparison.Ordinal))
            {
                if (colorBaseTask is not null) resultTask = colorBaseTask;
                else if (state.PreviewPresentation.BaseUrl is { Length: > 0 } existing)
                    resultTask = Task.FromResult(new ColorBasePreview(fingerprint, existing, settledPreviewArtifact?.Fingerprint == fingerprint ? settledPreviewArtifact : null));
                else resultTask = CreateColorBaseTask();
            }
            else
            {
                colorBaseFingerprint = fingerprint;
                resultTask = CreateColorBaseTask();
            }

            colorBaseTask = resultTask;
        }
        return await resultTask.ConfigureAwait(false);

        Task<ColorBasePreview> CreateColorBaseTask()
        {
            var committedColor = GetEffectiveColorRecipe(snapshot, media.Id);
            // The settled preview can be reused as the WebGL base only when it
            // was produced from this exact media/render graph.  Reusing the
            // previous media's URL after a thumbnail switch makes the controls
            // look retained while the picture itself never changes.
            if (committedColor is null
                && string.Equals(
                    state.PreviewPresentation.BaseFingerprint,
                    fingerprint,
                    StringComparison.Ordinal)
                && (state.PreviewPresentation.StableUrl ?? state.PreviewUrl) is { Length: > 0 } stable)
                return Task.FromResult(new ColorBasePreview(fingerprint, stable, settledPreviewArtifact?.Fingerprint == fingerprint ? settledPreviewArtifact : null));
            return PrepareColorBaseAsync(
                snapshot, media, plan, fingerprint, currentEpoch, cancellationToken);
        }
    }

    private async Task<ColorBasePreview> PrepareColorBaseAsync(
        WMWorkspaceSession snapshot,
        WMWorkspaceMedia media,
        WMCompiledRenderPlan plan,
        string fingerprint,
        long currentEpoch,
        CancellationToken cancellationToken)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var version = Interlocked.Increment(ref nextBlobVersion);
        IDisposable? candidateArtifactLease = null;
        try
        {
            var preview = await previewService.RenderAsync(
                plan, version, cancellationToken).ConfigureAwait(false);
            candidateArtifactLease = artifactCache.AcquireLease(
                ResolveSessionDirectory(plan.BaseArtifact), fingerprint);
            await using var content = new FileStream(
                preview.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var lease = await objectUrls.PublishAsync(
                ColorBaseOwner, version, content, preview.MimeType, cancellationToken).ConfigureAwait(false);
            if (lease is null) throw new OperationCanceledException(cancellationToken);

            IDisposable? previousArtifactLease;
            lock (gate)
            {
                if (!IsCurrentLocked(currentEpoch)
                    || !string.Equals(colorBaseFingerprint, fingerprint, StringComparison.Ordinal))
                {
                    previousArtifactLease = null;
                }
                else
                {
                    colorBaseLease = lease;
                    previousArtifactLease = colorBaseArtifactLease;
                    colorBaseArtifactLease = candidateArtifactLease;
                    candidateArtifactLease = null;
                }
            }
            if (!IsCurrent(currentEpoch)
                || !string.Equals(colorBaseFingerprint, fingerprint, StringComparison.Ordinal))
            {
                await objectUrls.ReleaseAsync(lease).ConfigureAwait(false);
                throw new OperationCanceledException(cancellationToken);
            }
            previousArtifactLease?.Dispose();
            stopwatch.Stop();
            await RecordLogSafeAsync(
                WMDiagnosticLogLevel.Information,
                "workspace-color-base-ready",
                "实时调色基础图已准备。",
                snapshot.Id,
                properties: new Dictionary<string, string>
                {
                    ["baseFingerprint"] = fingerprint,
                    ["elapsedMs"] = stopwatch.ElapsedMilliseconds.ToString(),
                    ["cacheHit"] = preview.CacheHit.ToString(),
                    ["width"] = preview.Width.ToString(),
                    ["height"] = preview.Height.ToString()
                }).ConfigureAwait(false);
            return new ColorBasePreview(fingerprint, lease.Url, preview);
        }
        catch
        {
            lock (gate)
            {
                if (string.Equals(colorBaseFingerprint, fingerprint, StringComparison.Ordinal))
                    colorBaseTask = null;
            }
            throw;
        }
        finally
        {
            candidateArtifactLease?.Dispose();
        }
    }

    public Task CommitColorDraftAsync(
        WMApplyScope scope,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureColorEngineAvailable();
        WMColorRecipe recipe;
        lock (gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            transientPreviews.Cancel();
            gpuPreviews.Cancel();
            recipe = CloneRecipe(draftColorRecipe ?? state.ColorGradeTool.Draft)!;
        }
        return CommitColorGradeAsync(NormalizeRecipe(recipe), scope, cancellationToken);
    }

    public Task ImportColorReferenceAsync(
        IWMPhotoImportSource source,
        CancellationToken cancellationToken = default) =>
        StartColorReferenceImport(source, commit: true, cancellationToken);

    public Task ImportColorReferenceDraftAsync(
        IWMPhotoImportSource source,
        CancellationToken cancellationToken = default) =>
        StartColorReferenceImport(source, commit: false, cancellationToken);

    private Task StartColorReferenceImport(
        IWMPhotoImportSource source,
        bool commit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        EnsureColorEngineAvailable();
        if (colorReferenceService is null)
            throw new PlatformNotSupportedException("当前宿主未注册参考图导入服务。");
        lock (gate)
        {
            if (closed || session is null || epochCancellation is null) throw new InvalidOperationException("工作台会话尚未打开。");
            var cancellation = colorReferences.ReplaceDebounce(cancellationToken, epochCancellation.Token);
            var revision = ++colorReferenceRevision;
            state = state with
            {
                ColorGradeTool = state.ColorGradeTool with { IsBusy = true, ReferenceImportPending = true }
            };
            // Register under the epoch lock, before Close can start draining owned work.
            var task = ImportColorReferenceCoreAsync(source, commit, session.Id, epoch, revision, cancellation, cancellation.Token);
            TrackOwned(task);
            Changed.Invoke(State);
            return task;
        }
    }

    private async Task ImportColorReferenceCoreAsync(IWMPhotoImportSource source, bool commit, string sessionId,
        long currentEpoch, long revision, CancellationTokenSource cancellation, CancellationToken token)
    {
        try
        {
            var imported = await colorReferenceService!.ImportAsync(sessionId, source, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var recipe = new WMColorRecipe
            {
                Name = Path.GetFileNameWithoutExtension(imported.DisplayName),
                ReferenceProfile = imported.Profile,
                ReferenceMapping = new WMColorReferenceMappingSettings
                {
                    IsConfigured = true,
                    Enabled = true,
                    Strength = 55,
                    MatchMode = WMColorMappingMode.Natural
                },
                Grade = new WMColorGradeSettings()
            };
            await PublishColorReferenceAsync(imported, recipe, currentEpoch, revision, token).ConfigureAwait(false);
            if (commit)
                await CommitColorDraftAsync(State.ApplyScope, token).ConfigureAwait(false);
        }
        finally
        {
            colorReferences.Complete(cancellation);
            cancellation.Dispose();
            TryUpdate(currentEpoch, null, value => revision == colorReferenceRevision ? value with
            {
                ColorGradeTool = value.ColorGradeTool with { IsBusy = false, ReferenceImportPending = false }
            } : value);
        }
    }

    public Task ClearColorReferenceAsync(CancellationToken cancellationToken = default) =>
        StartClearColorReference(commit: true, cancellationToken);

    public Task ClearColorReferenceDraftAsync(CancellationToken cancellationToken = default) =>
        StartClearColorReference(commit: false, cancellationToken);

    private Task StartClearColorReference(bool commit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (closed || session is null || epochCancellation is null) throw new InvalidOperationException("工作台会话尚未打开。");
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, epochCancellation.Token);
            var task = ClearColorReferenceCoreAsync(commit, cancellation, cancellation.Token);
            TrackOwned(task); return task;
        }
    }

    private async Task ClearColorReferenceCoreAsync(
        bool commit,
        CancellationTokenSource cancellation,
        CancellationToken cancellationToken)
    {
        using var ownedCancellation = cancellation;
        cancellationToken.ThrowIfCancellationRequested();
        WMObjectUrlLease? lease;
        WMColorRecipe recipe;
        Task update;
        lock (gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (closed || session is null || epochCancellation is null) throw new InvalidOperationException("工作台会话尚未打开。");
            colorReferenceRevision++; colorReferences.Cancel();
            lease = colorReferenceLease;
            colorReferenceLease = null;
            colorReferencePath = null;
            colorReferenceName = null;
            recipe = CloneRecipe(draftColorRecipe ?? state.ColorGradeTool.Draft)!;
            recipe.ReferenceProfile = null;
            recipe.ReferenceMapping.Enabled = false;
            recipe.GeneratedBaseGrade = null;
            state = state with
            {
                ColorGradeTool = state.ColorGradeTool with
                {
                    Draft = recipe,
                    Reference = new WMColorReferenceState(null, null), IsBusy = false, ReferenceImportPending = false
                }
            };
            update = UpdateColorDraftAsync(recipe, CancellationToken.None);
        }
        // Update the draft before yielding to URL disposal, so a later import cannot be overwritten.
        if (lease is not null) await objectUrls.ReleaseAsync(lease).ConfigureAwait(false);
        await update.ConfigureAwait(false);
        if (commit)
            await CommitColorDraftAsync(State.ApplyScope, cancellationToken).ConfigureAwait(false);
    }

    public Task SaveColorPresetAsync(string name, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureColorEngineAvailable();
        if (colorPresetLibrary is null) throw new PlatformNotSupportedException("当前宿主未注册调色预设服务。");
        lock (gate)
        {
            if (closed || session is null || epochCancellation is null) throw new InvalidOperationException("工作台会话尚未打开。");
            var tool = state.ColorGradeTool;
            var recipe = CloneRecipe(draftColorRecipe ?? tool.Draft)!;
            if (!string.IsNullOrWhiteSpace(name)) recipe.Name = name.Trim();
            var selected = tool.Presets.FirstOrDefault(item => item.Id == tool.SelectedPresetId);
            var referencePath = colorReferencePath;
            if (selected is null || selected.Id != recipe.Id || selected.Name != recipe.Name)
            {
                referencePath ??= colorPresetLibrary.GetReferenceThumbnailPath(recipe);
                recipe.Id = Guid.NewGuid().ToString("N");
            }
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, epochCancellation.Token);
            var task = SaveColorPresetCoreAsync(recipe, tool.Draft, referencePath, epoch, cancellation, cancellation.Token);
            TrackOwned(task); return task;
        }
    }

    private async Task SaveColorPresetCoreAsync(WMColorRecipe recipe, WMColorRecipe sourceDraft, string? referencePath, long currentEpoch,
        CancellationTokenSource cancellation, CancellationToken token)
    {
        try
        {
            await colorPresetLibrary!.SaveAsync(recipe, referencePath, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var presets = colorPresetLibrary.Load();
            TryUpdate(currentEpoch, null, value =>
            {
                var tool = value.ColorGradeTool with { Presets = presets };
                if (!ReferenceEquals(tool.Draft, sourceDraft))
                    return value with { ColorGradeTool = tool with { SelectedPresetId = FindColorPreset(presets, tool.Draft.Id) } };
                if (draftColorRecipe is not null) draftColorRecipe = CloneRecipe(recipe);
                return value with { ColorGradeTool = UseColorDraft(tool, recipe), ColorRecipe = CloneRecipe(recipe) };
            });
        }
        finally { cancellation.Dispose(); }
    }

    public Task DeleteColorPresetAsync(
        string presetId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (colorPresetLibrary is null)
            throw new PlatformNotSupportedException("当前宿主未注册调色预设服务。");
        colorPresetLibrary.Delete(presetId);
        RefreshColorPresets();
        return Task.CompletedTask;
    }

    public Task PreviewColorPresetAsync(
        string presetId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureColorEngineAvailable();
        lock (gate)
        {
            var preset = state.ColorGradeTool.Presets.FirstOrDefault(item => item.Id == presetId)
                         ?? throw new KeyNotFoundException("调色预设不存在。");
            return UpdateColorDraftCore(preset, cancellationToken);
        }
    }

    public async Task ApplyColorPresetAsync(string presetId, CancellationToken cancellationToken = default)
    {
        await PreviewColorPresetAsync(presetId, cancellationToken).ConfigureAwait(false);
        await CommitColorDraftAsync(State.ApplyScope, cancellationToken).ConfigureAwait(false);
    }

    public void ClearStatusMessage() =>
        UpdateCurrent(value => value with { ErrorMessage = null, Message = string.Empty });

    public void ClearExportResults() =>
        UpdateCurrent(value => value with
        {
            ExportTool = value.ExportTool with { Results = [] },
            ActiveJob = value.ActiveJob.Kind == WMWorkspaceJobKind.Export
                ? WMWorkspaceJobState.Idle
                : value.ActiveJob
        });

    public void SetPanelSize(WMWorkspacePanelSize size) =>
        UpdateCurrent(value => value with { PanelSize = size });

    public void UpdateTemplateDesignState(
        string? selectedControlId,
        bool isDirty,
        bool isGestureActive,
        int historyCursor,
        int historyCount) =>
        UpdateCurrent(value => value with
        {
            TemplateDesign = new WMTemplateDesignToolState(
                selectedControlId,
                isDirty,
                isGestureActive,
                historyCursor,
                historyCount)
        });

    public bool TryUpdateTemplateDesignState(long generation, WMTemplateDesignToolState design) =>
        TryUpdate(generation, null, value => value.Mode == WMWorkspaceMode.TemplateDesign ? value with { TemplateDesign = design } : value);

    public Task UpdateMultiFrameDraftAsync(
        WMMultiFrameDraft draft,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        transientPreviews.Cancel();
        gpuPreviews.Cancel();
        var capability = GetMultiFrameCapability(draft);
        UpdateCurrent(value => value with
        {
            MultiFrameTool = value.MultiFrameTool with
            {
                Draft = draft with
                {
                    Roles = new Dictionary<string, WMFrameRole?>(draft.Roles, StringComparer.Ordinal)
                },
                Capability = capability
            },
            HasTransientEdits = true,
            TransientEditMode = WMWorkspaceMode.MultiFrame
        });
        return Task.CompletedTask;
    }

    public Task CommitMultiFrameDraftAsync(CancellationToken cancellationToken = default) =>
        RunDurableCommandAsync(async context =>
        {
            WMMultiFrameDraft draft;
            lock (gate) draft = CopyMultiFrameDraft(state.MultiFrameTool.Draft);
            draft = NormalizeMultiFrameDraft(draft, context.Session.Media);
            var updated = NextRevision(context.Session with { MultiFrameConfiguration = draft });
            CommitSession(context.Epoch, updated, clearColorDraft: false, value => value with
            {
                MultiFrameTool = value.MultiFrameTool with { Draft = draft },
                HasTransientEdits = false,
                TransientEditMode = null
            });
            await PersistAsync(updated, context.Epoch, context.Token).ConfigureAwait(false);
        }, cancellationToken);

    public Task UpdateCollageDraftAsync(
        WMCollageDraft draft,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        cancellationToken.ThrowIfCancellationRequested();
        var available = State.Media.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var ordered = draft.OrderedMediaIds
            .Where(available.Contains)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        UpdateCurrent(value => value with
        {
            CollageTool = value.CollageTool with
            {
                Draft = draft with { OrderedMediaIds = ordered }
            },
            HasTransientEdits = true,
            TransientEditMode = WMWorkspaceMode.Collage
        });
        return Task.CompletedTask;
    }

    public Task CommitCollageDraftAsync(CancellationToken cancellationToken = default) =>
        RunDurableCommandAsync(async context =>
        {
            WMCollageDraft draft;
            lock (gate) draft = CopyCollageDraft(state.CollageTool.Draft);
            draft = NormalizeCollageDraft(draft, context.Session.Media);
            var updated = NextRevision(context.Session with { CollageConfiguration = draft });
            CommitSession(context.Epoch, updated, clearColorDraft: false, value => value with
            {
                CollageTool = value.CollageTool with { Draft = draft },
                HasTransientEdits = false,
                TransientEditMode = null
            });
            await PersistAsync(updated, context.Epoch, context.Token).ConfigureAwait(false);
        }, cancellationToken);

    public Task<string> ExecuteCollageAsync(CancellationToken cancellationToken = default)
    {
        var draft = State.CollageTool.Draft;
        if (draft.OrderedMediaIds.Count < 2)
            throw new InvalidOperationException("拼图至少需要两张素材。");
        return CreateDerivedMediaAsync(
            new WMDerivedMediaRequest(
                WMDerivedMediaKind.Collage,
                draft.OrderedMediaIds,
                "创建拼图",
                new WMCollageSettings(
                    draft.OrderedMediaIds,
                    draft.Direction,
                    0,
                    "#FFFFFF"),
                $"拼图-{DateTime.Now:yyyyMMdd-HHmmss}.png",
                true),
            cancellationToken);
    }

    public async Task<IReadOnlyList<string>> ApplyPosterAsync(
        WMWorkspaceTemplateEdit edit,
        IReadOnlyList<IWMPhotoImportSource> sources,
        bool imagesFirst,
        CancellationToken cancellationToken = default, IReadOnlyList<string>? collageSlotIds = null)
    {
        ArgumentNullException.ThrowIfNull(edit);
        ArgumentNullException.ThrowIfNull(sources);
        await using var selection = new WMNativePhotoSelection(sources);
        if (string.IsNullOrWhiteSpace(edit.TemplateId) || string.IsNullOrWhiteSpace(edit.CanvasJson))
            throw new InvalidOperationException("海报模板内容不完整。");
        if (imageImporter is null || executionProfiles is null)
            throw new InvalidOperationException("当前宿主未注册工作台导入服务。");
        if (posterApplicationProcessor is null)
            throw new PlatformNotSupportedException("当前宿主未注册海报应用处理器。");

        IReadOnlyList<string> resultMediaIds = [];
        await RunDurableCommandAsync(async context =>
        {
            using var operation = jobs.Begin(context.Token);
            IReadOnlyList<WMWorkspaceMedia> imported = [];
            WMWorkspaceSession? working = null;
            var published = false;
            try
            {
                try
                {
                    imported = await imageImporter.ImportPosterSourcesAsync(
                        selection.Sources,
                        sessionStore.GetSessionDirectory(context.Session.Id),
                        executionProfiles.GetInteractiveProfile(),
                        operation.Token).ConfigureAwait(false);
                }
                finally { await selection.DisposeAsync().ConfigureAwait(false); }
                operation.Token.ThrowIfCancellationRequested();

                var importedIds = imported.Select(item => item.Id).ToArray();
                var template = Global.ReadConfig(edit.CanvasJson);
                var selectedArtifactIds = imported.Select(item => item.Artifact.Id).ToArray();
                var plan = (collageSlotIds is not null
                    ? WMPosterApplicationPlanner.FromCollage(template, collageSlotIds, selectedArtifactIds)
                    : imagesFirst
                    ? WMPosterApplicationPlanner.FromImagesFirst(template, selectedArtifactIds)
                    : WMPosterApplicationPlanner.FromTemplateFirst(template, selectedArtifactIds))
                    with { DefaultPrimaryPath = edit.DefaultPrimaryPath };
                var currentArtifacts = new Dictionary<string, string>(
                    context.Session.CurrentArtifactIdsByMediaId, StringComparer.Ordinal);
                foreach (var source in imported) currentArtifacts[source.Id] = source.Artifact.Id;
                var now = DateTime.UtcNow;
                var checkpoint = new WMWorkspaceJobCheckpoint(
                    Guid.NewGuid().ToString("N"),
                    WMWorkspaceJobKind.DerivedMedia,
                    WMWorkspaceJobStatus.Running,
                    System.Text.Json.JsonSerializer.Serialize(plan, WMWorkspaceOperationJsonContext.Default.WMPosterApplicationPlan),
                    [],
                    now,
                    now);
                working = NextRevision(context.Session with { ActiveJobCheckpoint = checkpoint });
                CommitPassiveSession(context.Epoch, working, value => value with
                {
                    ActiveJob = WMWorkspaceProjection.Job(checkpoint),
                    CollageTool = value.CollageTool with { IsBusy = true },
                    Message = "正在生成海报…",
                    ErrorMessage = null,
                    CanCancel = true
                });
                await PersistAsync(working, context.Epoch, context.Token).ConfigureAwait(false);
                operation.Token.ThrowIfCancellationRequested();
                var generated = await posterApplicationProcessor.ExecuteAsync(
                    plan,
                    imported.ToDictionary(item => item.Artifact.Id, item => item.Artifact, StringComparer.Ordinal),
                    sessionStore.GetSessionDirectory(context.Session.Id),
                    operation.Token).ConfigureAwait(false);
                operation.Token.ThrowIfCancellationRequested();
                if (generated.Count == 0)
                    throw new InvalidOperationException("海报应用计划没有生成任何成片。");
                foreach (var item in generated)
                    if (!File.Exists(item.Artifact.FilePath))
                        throw new FileNotFoundException("海报产物不存在。", item.Artifact.FilePath);

                resultMediaIds = generated.Select(_ => Guid.NewGuid().ToString("N")).ToArray();
                var resultMedia = generated.Select((item, index) => new WMWorkspaceMedia
                {
                    Id = resultMediaIds[index],
                    DisplayName = item.SuggestedFileName,
                    OriginalReference = imported.FirstOrDefault()?.OriginalReference
                                        ?? $"poster:{edit.TemplateId}",
                    Artifact = item.Artifact,
                    IsSelected = true
                }).ToArray();
                for (var index = 0; index < resultMedia.Length; index++)
                    currentArtifacts[resultMedia[index].Id] = generated[index].Artifact.Id;
                var completedCheckpoint = checkpoint with
                {
                    Status = WMWorkspaceJobStatus.Completed,
                    StableArtifactIds = generated.Select(item => item.Artifact.Id).ToArray(),
                    UpdatedAtUtc = DateTime.UtcNow
                };
                var assignments = generated
                    .Select((item, index) =>
                        new WMWorkspaceOperationAssignment([resultMediaIds[index]], [item.Operation]))
                    .ToArray();
                var updated = UpdateMediaMembership(
                    working with
                    {
                        MediaCatalog = Catalog(working).Concat(imported).Concat(resultMedia).ToArray(),
                        Artifacts = working.Artifacts.Concat(imported.Select(item => item.Artifact))
                            .Concat(generated.Select(item => item.Artifact))
                            .GroupBy(item => item.Id, StringComparer.Ordinal)
                            .Select(group => group.Last())
                            .ToArray(),
                        CurrentArtifactIdsByMediaId = currentArtifacts,
                        SelectedMediaIds = working.SelectedMediaIds
                            .Concat(resultMediaIds)
                            .Distinct(StringComparer.Ordinal)
                            .ToArray(),
                        CurrentMediaId = resultMediaIds[0],
                        ActiveJobCheckpoint = completedCheckpoint
                    },
                    "应用海报",
                    assignments,
                    importedIds.Concat(resultMediaIds).ToArray(),
                    importedIds);
                updated = NextRevision(updated);
                var intent = CommitSession(context.Epoch, updated, clearColorDraft: true, value => value with
                {
                    Media = ProjectMedia(updated),
                    CurrentMediaId = resultMediaIds[0],
                    HasTransientEdits = false,
                    TransientEditMode = null,
                    ActiveJob = WMWorkspaceProjection.Job(completedCheckpoint),
                    CollageTool = value.CollageTool with { IsBusy = false },
                    CanCancel = false,
                    Message = generated.Count == 1 ? "海报已生成" : $"已生成 {generated.Count} 张海报"
                }, operation.Token);
                published = true;
                await PersistAndPreviewAsync(updated, context.Epoch, intent, CancellationToken.None).ConfigureAwait(false);
                await RecordTraceAsync(
                    updated.Id,
                    generated[0].Artifact.ContentHash,
                    checkpoint.Id,
                    "poster-application-completed",
                    cacheHit: false,
                    canceled: false,
                    errorCode: null).ConfigureAwait(false);
            }
            catch (Exception error) when (working is not null && !published && IsCurrent(context.Epoch))
            {
                var canceled = operation.IsCancellationRequested || error is OperationCanceledException;
                var ended = working.ActiveJobCheckpoint! with
                {
                    Status = canceled ? WMWorkspaceJobStatus.Canceled : WMWorkspaceJobStatus.Failed,
                    UpdatedAtUtc = DateTime.UtcNow,
                    ErrorMessage = canceled ? null : error.Message
                };
                var updated = NextRevision(working with { ActiveJobCheckpoint = ended });
                CommitPassiveSession(context.Epoch, updated, value => value with
                {
                    ActiveJob = WMWorkspaceProjection.Job(ended),
                    CollageTool = value.CollageTool with { IsBusy = false },
                    Message = canceled ? "海报生成已取消" : "海报生成失败",
                    ErrorMessage = ended.ErrorMessage,
                    CanCancel = false
                });
                await PersistAsync(updated, context.Epoch, CancellationToken.None).ConfigureAwait(false);
                operation.Token.ThrowIfCancellationRequested();
                throw;
            }
            finally
            {
                if (!published) WMImageImportService.DeleteStagedPosterSources(imported);
                jobs.Complete(operation);
            }
        }, cancellationToken).ConfigureAwait(false);
        return resultMediaIds;
    }

    public Task ExecuteMultiFrameAsync(CancellationToken cancellationToken = default) => ExecuteMultiFrameAsync(false, cancellationToken);

    public Task ExecuteMultiFrameAsync(bool useOriginalFrames, CancellationToken cancellationToken = default)
    {
        var current = State;
        var draft = current.MultiFrameTool.Draft;
        var (lights, darks) = GetStackFrameIds(draft, current.Media, useOriginalFrames);
        return ExecuteMultiFrameAsync(
            BuildMultiFrameSettings(draft),
            lights,
            darks,
            draft.Advanced?.ReferenceMediaId,
            cancellationToken, useOriginalFrames);
    }

    public Task PreviewMultiFrameAsync(CancellationToken cancellationToken = default) => PreviewMultiFrameAsync(false, cancellationToken);

    public Task PreviewMultiFrameAsync(bool useOriginalFrames, CancellationToken cancellationToken = default)
    {
        var task = PreviewMultiFrameCoreAsync(cancellationToken, useOriginalFrames);
        TrackOwned(task);
        return task;
    }

    private async Task PreviewMultiFrameCoreAsync(CancellationToken cancellationToken, bool useOriginalFrames)
    {
        if (imageStackEngine is null)
            throw new PlatformNotSupportedException("当前宿主未注册多帧影像后端。");

        WMWorkspaceSession snapshot;
        WMMultiFrameDraft draft;
        long currentEpoch;
        long currentIntent;
        CancellationToken epochToken;
        lock (gate)
        {
            if (closed || session is null || epochCancellation is null)
                throw new InvalidOperationException("工作台会话尚未打开。");
            snapshot = session;
            draft = CopyMultiFrameDraft(state.MultiFrameTool.Draft);
            currentEpoch = epoch;
            currentIntent = ++intentRevision;
            epochToken = epochCancellation.Token;
        }

        var cancellation = transientPreviews.ReplaceDebounce(out var token, cancellationToken, epochToken);
        try
        {
            token.ThrowIfCancellationRequested();
            var (lights, darks) = GetStackFrameIds(draft, snapshot.Media, useOriginalFrames);
            var minimum = draft.Mode == WMStackMode.StarTrail ? 2 : 3;
            if (lights.Length < minimum)
                throw new InvalidOperationException($"{(draft.Mode == WMStackMode.StarTrail ? "星轨" : "静态星空/降噪")}至少需要 {minimum} 张 Light 照片。");

            var (inputs, settings) = ResolveStackInputs(snapshot, lights, darks, draft.Advanced?.ReferenceMediaId,
                BuildMultiFrameSettings(draft), useOriginalFrames);
            EnsureMultiFrameCapability(settings.Mode, inputs);
            var workingDirectory = Path.Combine(ResolveSessionDirectory(inputs[0]), "preview", "multi-frame");
            var progress = new Progress<WMOperationProgress>(report =>
            {
                WMWorkspaceState? nextProgress = null;
                lock (gate)
                {
                    if (!token.IsCancellationRequested && IsCurrentLocked(currentEpoch, currentIntent) && state.MultiFrameTool.IsBusy)
                        state = nextProgress = state with
                        {
                            Stage = report.Stage,
                            Progress = report.Percentage,
                            Message = report.Message ?? "正在生成多帧预览…"
                        };
                }
                if (nextProgress is not null) Changed.Invoke(nextProgress);
            });
            if (!TryUpdate(currentEpoch, currentIntent, value => value with
            {
                Activity = WMWorkspaceActivity.Previewing,
                MultiFrameTool = value.MultiFrameTool with { IsBusy = true },
                Stage = WMOperationStage.Queued,
                Progress = 0,
                CanCancel = true,
                Message = "正在生成多帧预览…",
                ErrorMessage = null
            })) return;

            var result = await Task.Run(() => imageStackEngine.ExecuteAsync(
                new WMOperationRequest(
                    inputs,
                    settings,
                    true,
                    workingDirectory,
                    progress,
                    executionProfiles?.GetInteractiveProfile() ?? WMOperationExecutionOptions.Balanced()),
                settings,
                token), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var output = result.Outputs.Single();
            if (!IsCurrent(currentEpoch, currentIntent)) return;
            var identity = output.ContentHash ?? output.Id;
            var fingerprint = $"multi-frame:{identity}";
            WMObjectUrlLease? lease;
            lock (gate) lease = IsCurrentLocked(currentEpoch, currentIntent) && previewLeaseFingerprint == fingerprint
                ? previewLease : null;
            var reusedLease = lease is not null;
            if (lease is null)
            {
                await using var stream = new FileStream(output.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                    64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                var version = Interlocked.Increment(ref nextBlobVersion);
                lease = await objectUrls.PublishAsync(
                    PreviewOwnerFor(version), version, stream, MimeFromPath(output.FilePath), token).ConfigureAwait(false);
            }
            if (lease is null || token.IsCancellationRequested || !IsCurrent(currentEpoch, currentIntent))
            {
                if (lease is not null && !reusedLease) await objectUrls.ReleaseAsync(lease).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return;
            }

            WMWorkspaceState? next = null;
            WMObjectUrlLease? expiredPreview = null;
            WMObjectUrlLease? compareLease = null;
            IDisposable? replacedArtifactLease = null;
            lock (gate)
            {
                if (!token.IsCancellationRequested && IsCurrentLocked(currentEpoch, currentIntent))
                {
                    if (!reusedLease)
                    {
                        expiredPreview = retiredPreviewLease;
                        retiredPreviewLease = previewLease;
                        previewLease = lease;
                        previewLeaseFingerprint = fingerprint;
                    }
                    // A stack proxy owns this frame. Do not resolve its URL through the previous render artifact.
                    var presentationVersion = reusedLease ? state.PreviewVersion : Interlocked.Increment(ref nextPreviewVersion);
                    settledPreviewArtifact = null;
                    replacedArtifactLease = previewArtifactLease;
                    previewArtifactLease = null;
                    comparisonRequested = false;
                    compareLease = RetireObsoleteOriginalLocked();
                    var projected = state with
                    {
                        Activity = WMWorkspaceActivity.PreviewReady,
                        PreviewUrl = lease.Url,
                        PreviewVersion = presentationVersion,
                        IsComparingOriginal = false,
                        PreviewPresentation = new WMWorkspacePreviewPresentation(
                            presentationVersion,
                            identity,
                            lease.Url,
                            lease.Url,
                            null,
                            WMInteractivePreviewBackend.CpuSkia,
                            IsSettled: true,
                            FallbackReason: null),
                        MultiFrameTool = state.MultiFrameTool with { IsBusy = false },
                        CanCancel = false,
                        Progress = 100,
                        Message = "多帧预览已更新"
                    };
                    state = next = NormalizeRuntimeTools(projected, projected.Media) with
                    {
                        CanUndo = !watermarkOnly && session is { HistoryCursor: > 0 },
                        CanRedo = !watermarkOnly && session is not null && session.HistoryCursor < session.Transactions.Count,
                        History = watermarkOnly || session is null ? [] : WMWorkspaceProjection.History(session),
                        HistoryCursor = watermarkOnly ? 0 : session?.HistoryCursor ?? 0
                    };
                }
            }
            if (next is null)
            {
                if (!reusedLease) await objectUrls.ReleaseAsync(lease).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return;
            }
            replacedArtifactLease?.Dispose();
            Changed.Invoke(next);
            if (expiredPreview is not null)
                await objectUrls.ReleaseAsync(expiredPreview).ConfigureAwait(false);
            if (compareLease is not null)
                await objectUrls.ReleaseAsync(compareLease).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            TryUpdate(currentEpoch, currentIntent, value => value.MultiFrameTool.IsBusy ? value with
            {
                Activity = WMWorkspaceActivity.Idle,
                MultiFrameTool = value.MultiFrameTool with { IsBusy = false },
                CanCancel = false,
                Message = "多帧预览已取消"
            } : value);
        }
        catch (Exception ex)
        {
            TryUpdate(currentEpoch, currentIntent, value => value with
            {
                Activity = WMWorkspaceActivity.Failed,
                MultiFrameTool = value.MultiFrameTool with { IsBusy = false },
                CanCancel = false,
                ErrorMessage = ex.Message,
                Message = "多帧预览失败"
            });
            throw;
        }
        finally
        {
            transientPreviews.Complete(cancellation);
            cancellation.Dispose();
        }
    }

    public Task ExecuteMultiFrameAsync(
        WMMultiFrameStackSettings settings,
        IReadOnlyList<string> lightMediaIds,
        IReadOnlyList<string> darkMediaIds,
        CancellationToken cancellationToken = default) =>
        ExecuteMultiFrameAsync(settings, lightMediaIds, darkMediaIds, null, cancellationToken);

    private Task ExecuteMultiFrameAsync(
        WMMultiFrameStackSettings settings,
        IReadOnlyList<string> lightMediaIds,
        IReadOnlyList<string> darkMediaIds,
        string? referenceMediaId,
        CancellationToken cancellationToken, bool useOriginalFrames = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(lightMediaIds);
        ArgumentNullException.ThrowIfNull(darkMediaIds);
        return RunDurableCommandAsync(async context =>
        {
            if (imageStackEngine is null)
                throw new PlatformNotSupportedException("当前宿主未注册多帧影像后端。");
            var availableMediaIds = context.Session.Media
                .Select(item => item.Id)
                .ToHashSet(StringComparer.Ordinal);
            var lights = lightMediaIds.Where(availableMediaIds.Contains)
                .Distinct(StringComparer.Ordinal).ToArray();
            var darks = darkMediaIds.Where(availableMediaIds.Contains)
                .Except(lights, StringComparer.Ordinal)
                .Distinct(StringComparer.Ordinal).ToArray();
            var minimumLights = settings.Mode == WMStackMode.StarTrail ? 2 : 3;
            if (lights.Length < minimumLights)
                throw new InvalidOperationException(
                    $"{(settings.Mode == WMStackMode.StarTrail ? "星轨" : "静态星空/降噪")}至少需要 {minimumLights} 张 Light 照片。");

            var (inputs, normalizedSettings) = ResolveStackInputs(context.Session, lights, darks, referenceMediaId, settings, useOriginalFrames);
            EnsureMultiFrameCapability(normalizedSettings.Mode, inputs);
            var targetMediaId = lights[0];
            var selection = new WMWorkspaceMultiFrameSelection(targetMediaId, lights, darks, normalizedSettings) { UseOriginalFrames = useOriginalFrames };
            var selectionJson = JsonSerializer.Serialize(selection, WMWorkspaceOperationJsonContext.Default.WMWorkspaceMultiFrameSelection);
            var cached = useOriginalFrames ? FindStackMaster(context.Session, selection, inputs) : null;
            var currentArtifacts = new Dictionary<string, string>(context.Session.CurrentArtifactIdsByMediaId, StringComparer.Ordinal);
            var restored = useOriginalFrames && RestoreOtherStackFrames(context.Session.Media, context.Session.Artifacts, currentArtifacts, targetMediaId);
            if (cached is not null && !restored && context.Session.CurrentMediaId == targetMediaId &&
                context.Session.CurrentArtifactIdsByMediaId.GetValueOrDefault(targetMediaId) == cached.Outputs[0].Id)
            {
                long previewIntent;
                lock (gate) previewIntent = ++intentRevision;
                await QueuePreviewTrackedAsync(context.Session, context.Epoch, previewIntent, context.Token).ConfigureAwait(false);
                return;
            }
            var workingDirectory = Path.Combine(
                ResolveSessionDirectory(inputs[0]), "artifacts", "multi-frame");
            Directory.CreateDirectory(workingDirectory);

            using var operation = jobs.Begin(context.Token);
            WMWorkspaceSession? pendingCheckpoint = null;
            WMOperationResult? result = null;
            var resultPublished = false;
            try
            {
                long jobIntent;
                lock (gate) { operation.Token.ThrowIfCancellationRequested(); jobIntent = intentRevision; }
                var checkpoint = new WMWorkspaceJobCheckpoint(
                    Guid.NewGuid().ToString("N"),
                    WMWorkspaceJobKind.MultiFrame,
                    WMWorkspaceJobStatus.Running,
                    selectionJson,
                    [],
                    DateTime.UtcNow,
                    DateTime.UtcNow);
                var checkpointSession = NextRevision(context.Session with
                {
                    ActiveJobCheckpoint = checkpoint,
                    RequiredFeatures = context.Session.RequiredFeatures
                        .Append(normalizedSettings.Mode == WMStackMode.StarTrail
                            ? WMImagingFeature.StarTrail
                            : WMImagingFeature.MultiFrame)
                        .Distinct()
                        .ToArray()
                });
                CommitPassiveSession(context.Epoch, checkpointSession, value => value with
                {
                    ActiveJob = WMWorkspaceProjection.Job(checkpoint),
                    MultiFrameTool = value.MultiFrameTool with { IsBusy = true }
                });
                pendingCheckpoint = checkpointSession;
                await PersistAsync(checkpointSession, context.Epoch, context.Token).ConfigureAwait(false);
                operation.Token.ThrowIfCancellationRequested();
                TryUpdate(context.Epoch, null, value => value with
                {
                    Activity = WMWorkspaceActivity.Previewing,
                    Stage = WMOperationStage.Queued,
                    Progress = 0,
                    Message = "正在准备多帧合成…",
                    CanCancel = true,
                    ErrorMessage = null,
                    ActiveJob = value.ActiveJob with
                    {
                        Stage = WMOperationStage.Queued,
                        Progress = 0,
                        Message = "正在准备多帧合成…",
                        CanCancel = true
                    }
                });
                var operationToken = operation.Token;
                var progress = new Progress<WMOperationProgress>(report => ReportMultiFrameProgress(context.Epoch, checkpoint.Id, operationToken, report));
                result = cached ?? await imageStackEngine.ExecuteAsync(
                    new WMOperationRequest(
                        inputs,
                        normalizedSettings,
                        false,
                        workingDirectory,
                        progress,
                        executionProfiles?.GetInteractiveProfile()),
                    normalizedSettings,
                    operationToken).ConfigureAwait(false);
                operationToken.ThrowIfCancellationRequested();
                var output = result.Outputs.SingleOrDefault()
                             ?? throw new InvalidOperationException("多帧后端没有返回稳定产物。");
                if (!IsCurrent(context.Epoch))
                    throw new OperationCanceledException(operation.Token);

                var artifacts = checkpointSession.Artifacts
                    .Concat(checkpointSession.Media.Select(item => item.Artifact))
                    .Append(output)
                    .GroupBy(item => item.Id, StringComparer.Ordinal)
                    .Select(group => group.Last())
                    .ToArray();
                currentArtifacts[targetMediaId] = output.Id;
                var recordedOperation = result.Operation with
                {
                    ParametersJson = selectionJson
                };
                var cursor = Math.Clamp(
                    checkpointSession.HistoryCursor, 0, checkpointSession.Transactions.Count);
                var transactions = checkpointSession.Transactions.Take(cursor)
                    .Append(new WMWorkspaceTransaction
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Label = normalizedSettings.Mode == WMStackMode.StarTrail ? "星轨合成" : "多帧合成",
                        Assignments = [new WMWorkspaceOperationAssignment([targetMediaId], [recordedOperation])],
                        AddedMediaIds = [],
                        RemovedMediaIds = [],
                        CreatedAtUtc = DateTime.UtcNow
                    })
                    .ToArray();
                var completedCheckpoint = checkpoint with
                {
                    Status = WMWorkspaceJobStatus.Completed,
                    StableArtifactIds = [output.Id],
                    UpdatedAtUtc = DateTime.UtcNow
                };
                var updated = NextRevision(checkpointSession with
                {
                    Mode = WMWorkspaceMode.MultiFrame,
                    Artifacts = artifacts,
                    CurrentArtifactIdsByMediaId = currentArtifacts,
                    Transactions = transactions,
                    HistoryCursor = transactions.Length,
                    Operations = GetBaselineOperations(checkpointSession)
                        .Concat(transactions.SelectMany(item => item.EffectiveOperations))
                        .ToArray(),
                    CurrentMediaId = targetMediaId,
                    ActiveJobCheckpoint = completedCheckpoint
                });
                var intent = CommitSession(
                    context.Epoch, updated, clearColorDraft: false, value => value with
                    {
                        Mode = WMWorkspaceMode.MultiFrame,
                        Media = ProjectMedia(updated),
                        CurrentMediaId = targetMediaId,
                        Activity = WMWorkspaceActivity.Idle,
                        Message = "多帧合成完成",
                        Progress = 100,
                        CanCancel = false,
                        ActiveJob = WMWorkspaceProjection.Job(completedCheckpoint),
                        MultiFrameTool = value.MultiFrameTool with { IsBusy = false }
                    }, operationToken, jobIntent);
                resultPublished = true;
                await PersistAndPreviewAsync(
                    updated, context.Epoch, intent, CancellationToken.None).ConfigureAwait(false);
                await RecordTraceAsync(
                    updated.Id,
                    output.ContentHash,
                    checkpoint.Id,
                    "multi-frame-completed",
                    cacheHit: cached is not null,
                    canceled: false,
                    errorCode: null).ConfigureAwait(false);
            }
            catch (Exception error) when (pendingCheckpoint is not null && !resultPublished && IsCurrent(context.Epoch))
            {
                var canceled = error is OperationCanceledException;
                var ended = pendingCheckpoint.ActiveJobCheckpoint! with
                {
                    Status = canceled ? WMWorkspaceJobStatus.Canceled : WMWorkspaceJobStatus.Failed,
                    UpdatedAtUtc = DateTime.UtcNow,
                    ErrorMessage = canceled ? "用户取消多帧合成。" : error.Message
                };
                var updated = NextRevision(pendingCheckpoint with { ActiveJobCheckpoint = ended });
                CommitPassiveSession(context.Epoch, updated, value => value with
                {
                    Activity = canceled ? WMWorkspaceActivity.Idle : WMWorkspaceActivity.Failed,
                    Message = canceled ? "多帧合成已取消" : "多帧合成失败",
                    ErrorMessage = canceled ? null : error.Message,
                    CanCancel = false,
                    ActiveJob = WMWorkspaceProjection.Job(ended),
                    MultiFrameTool = value.MultiFrameTool with { IsBusy = false }
                });
                await PersistAsync(updated, context.Epoch, CancellationToken.None).ConfigureAwait(false);
                throw;
            }
            finally
            {
                // The backend can finish writing just before cancellation wins the publication lock.
                if (!resultPublished && cached is null && result is not null)
                    DeleteUnpublishedStack(result, workingDirectory, context.Session);
                jobs.Complete(operation);
                TryUpdate(context.Epoch, null, value => value with
                {
                    MultiFrameTool = value.MultiFrameTool with { IsBusy = false }
                });
            }
        }, cancellationToken);
    }

    private static void DeleteUnpublishedStack(WMOperationResult result, string directory, WMWorkspaceSession session)
    {
        static IEnumerable<string?> Files(WMImageArtifact artifact) =>
            [artifact.FilePath, artifact.PreviewPath, artifact.HighPrecision?.FilePath, artifact.ProcessingManifestPath];

        var published = session.Artifacts.Concat(session.Media.Select(m => m.Artifact)).SelectMany(Files);
        foreach (var path in result.Outputs.SelectMany(Files).Except(published, StringComparer.Ordinal))
        {
            if (path is null || Path.GetDirectoryName(path) != directory) continue;
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void ReportMultiFrameProgress(long requiredEpoch, string jobId, CancellationToken token, WMOperationProgress report)
    {
        WMWorkspaceState? next = null;
        lock (gate)
        {
            if (!token.IsCancellationRequested && IsCurrentLocked(requiredEpoch) && state.ActiveJob.Id == jobId
                && state.ActiveJob.Status == WMWorkspaceJobStatus.Running)
                state = next = state with
                {
                    Activity = WMWorkspaceActivity.Previewing, Stage = report.Stage, Progress = report.Percentage,
                    Message = report.Message, CanCancel = report.CanCancel,
                    ActiveJob = state.ActiveJob with { Stage = report.Stage, Progress = report.Percentage, Message = report.Message, CanCancel = report.CanCancel }
                };
        }
        if (next is not null) Changed.Invoke(next);
    }

    public Task UndoAsync(CancellationToken cancellationToken = default)
    {
        int target;
        lock (gate)
        {
            if (state.TransientEditMode == WMWorkspaceMode.Crop) return Task.CompletedTask;
            target = Math.Max(0, (session?.HistoryCursor ?? 0) - 1);
        }
        return SetHistoryCursorAsync(target, cancellationToken);
    }

    public Task RedoAsync(CancellationToken cancellationToken = default)
    {
        int target;
        lock (gate)
        {
            if (state.TransientEditMode == WMWorkspaceMode.Crop) return Task.CompletedTask;
            target = Math.Min(
                session?.Transactions.Count ?? 0,
                (session?.HistoryCursor ?? 0) + 1);
        }
        return SetHistoryCursorAsync(target, cancellationToken);
    }

    public Task SetHistoryCursorAsync(
        int cursor,
        CancellationToken cancellationToken = default) =>
        SetHistoryCursorCoreAsync(cursor, null, null, cancellationToken);

    public Task RestoreHistoryEntryAsync(WMWorkspaceState expected, WMWorkspaceHistoryItem entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(entry);
        return SetHistoryCursorCoreAsync(entry.Cursor, expected, entry.TransactionId, cancellationToken);
    }

    private Task SetHistoryCursorCoreAsync(int cursor, WMWorkspaceState? expected, string? transactionId, CancellationToken cancellationToken) =>
        watermarkOnly ? Task.CompletedTask : RunDurableCommandAsync(async context =>
        {
            var target = Math.Clamp(cursor, 0, context.Session.Transactions.Count);
            bool OwnsSelection() => expected is null || epoch == expected.SessionGeneration
                && session?.CurrentMediaId == expected.CurrentMediaId && state.Mode == expected.Mode
                && state.TransientEditMode == expected.TransientEditMode
                && (state.TransientEditMode != WMWorkspaceMode.Template || ReferenceEquals(state.TemplateEdit, expected.TemplateEdit))
                && state.History.Any(entry => entry.Cursor == cursor && entry.TransactionId == transactionId);
            lock (gate)
            {
                if (!OwnsSelection() || target == context.Session.HistoryCursor && !state.HasTransientEdits) return;
            }
            var updated = MaterializeAtCursor(context.Session, target);
            var previousCursor = context.Session.HistoryCursor;
            if (target > previousCursor)
            {
                var restoredIds = context.Session.Transactions.Skip(previousCursor).Take(target - previousCursor)
                    .SelectMany(transaction => transaction.AddedMediaIds)
                    .ToHashSet(StringComparer.Ordinal);
                var collages = updated.Media.Where(media => restoredIds.Contains(media.Id) && media.IsSelected
                    && media.Artifact.SourceOperation == WMImageOperationKind.Collage).Select(media => media.Id).ToArray();
                if (collages.Length > 0)
                    updated = updated with
                    {
                        CurrentMediaId = collages[^1],
                        SelectedMediaIds = updated.SelectedMediaIds.Concat(collages).Distinct(StringComparer.Ordinal).ToArray()
                    };
            }
            updated = NextRevision(updated);
            var intent = CommitSession(context.Epoch, updated, clearColorDraft: true, value => ProjectCommittedPhotos(value, updated),
                publicationToken: context.Token, beforePublish: () =>
            {
                    if (!OwnsSelection()) throw new OperationCanceledException("历史记录已变更。", context.Token);
                });
            await PersistAndPreviewAsync(updated, context.Epoch, intent, context.Token).ConfigureAwait(false);
        }, cancellationToken, nameof(SetHistoryCursorAsync));

    public Task SetCompareOriginalAsync(bool comparing, CancellationToken cancellationToken = default)
    {
        var task = SetCompareOriginalCoreAsync(comparing, cancellationToken);
        TrackOwned(task);
        return task;
    }

    private async Task SetCompareOriginalCoreAsync(bool comparing, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CancellationToken epochToken = default;
        long requestEpoch = 0, requestIntent = 0;
        WMWorkspaceState? immediate = null;
        OriginalPublication? publication = null;
        bool produce = false;
        lock (gate)
        {
            if (closed || epochCancellation is null) return;
            comparisonRequested = comparing;
            requestEpoch = epoch; requestIntent = intentRevision;
            epochToken = epochCancellation.Token;
            if (!comparing)
            {
                // Retain the source lease for the next press. It remains owned until
                // the preview/source changes or the workspace closes.
                if (state.IsComparingOriginal)
                    state = immediate = state with { PreviewUrl = previewLease?.Url, IsComparingOriginal = false };
            }
            else if (session?.Media.FirstOrDefault(item => item.Id == state.CurrentMediaId) is { } media)
            {
                var path = media.Artifact.PreviewPath ?? media.Artifact.FilePath;
                var fingerprint = MediaPreviewFingerprint(media, path);
                if (originalLease is not null && string.Equals(originalLeaseFingerprint, fingerprint, StringComparison.Ordinal))
                {
                    if (!state.IsComparingOriginal || state.PreviewUrl != originalLease.Url)
                        state = immediate = state with { PreviewUrl = originalLease.Url, IsComparingOriginal = true };
                }
                else
                {
                    if (originalPublication is null || originalPublication.Epoch != epoch
                        || originalPublication.MediaId != media.Id || originalPublication.Fingerprint != fingerprint)
                    {
                        originalPublication = new(epoch, media.Id, fingerprint, path);
                        produce = true;
                    }
                    publication = originalPublication;
                    // A retained lease belongs to its source. Stop displaying it before
                    // preparing a different source, then release it only after replacement.
                    if (state.IsComparingOriginal)
                        state = immediate = state with { PreviewUrl = previewLease?.Url, IsComparingOriginal = false };
                }
            }
        }
        // Callers share one publication. Canceling a press cancels only that waiter;
        // the workspace still owns, drains and releases its source URL.
        if (produce && publication is not null) TrackOwned(PublishOriginalAsync(publication, epochToken));
        if (immediate is not null) Changed.Invoke(immediate);
        if (publication is null) return;
        var published = await publication.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        WMWorkspaceState? next = null;
        lock (gate)
        {
            if (published is not null && IsCurrentLocked(requestEpoch, requestIntent) && comparisonRequested
                && state.CurrentMediaId == publication.MediaId && originalLease == published
                && (!state.IsComparingOriginal || state.PreviewUrl != published.Url))
            {
                state = next = state with { PreviewUrl = published.Url, IsComparingOriginal = true };
            }
        }
        if (next is not null) Changed.Invoke(next);
    }

    private async Task PublishOriginalAsync(OriginalPublication publication, CancellationToken token)
    {
        WMObjectUrlLease? candidate = null;
        try
        {
            if (!File.Exists(publication.Path)) { publication.Completion.TrySetResult(null); return; }
            await using var content = new FileStream(publication.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var ownerVersion = Interlocked.Increment(ref nextBlobVersion);
            candidate = await objectUrls.PublishAsync($"{OriginalOwner}:{ownerVersion}", ownerVersion, content,
                MimeFromPath(publication.Path), token).ConfigureAwait(false);
            var keep = false;
            WMObjectUrlLease? replaced = null;
            lock (gate)
            {
                if (candidate is not null && ReferenceEquals(originalPublication, publication) && IsCurrentLocked(publication.Epoch)
                    && state.CurrentMediaId == publication.MediaId && OriginalSourceMatchesLocked(publication.Fingerprint))
                {
                    replaced = originalLease; originalLease = candidate; originalLeaseFingerprint = publication.Fingerprint; keep = true;
                }
            }
            if (replaced is not null) await objectUrls.ReleaseAsync(replaced).ConfigureAwait(false);
            if (!keep && candidate is not null) { await objectUrls.ReleaseAsync(candidate).ConfigureAwait(false); candidate = null; }
            publication.Completion.TrySetResult(candidate);
        }
        catch (OperationCanceledException) { publication.Completion.TrySetResult(null); }
        catch (Exception ex) { publication.Completion.TrySetException(ex); }
        finally
        {
            lock (gate) if (ReferenceEquals(originalPublication, publication)) originalPublication = null;
        }
    }

    private bool OriginalSourceMatchesLocked(string? fingerprint)
    {
        var media = session?.Media.FirstOrDefault(item => item.Id == state.CurrentMediaId);
        return media is not null && string.Equals(fingerprint, MediaPreviewFingerprint(media, media.Artifact.PreviewPath ?? media.Artifact.FilePath), StringComparison.Ordinal);
    }

    private WMObjectUrlLease? RetireObsoleteOriginalLocked()
    {
        comparisonRequested = false;
        if (originalLease is null || OriginalSourceMatchesLocked(originalLeaseFingerprint)) return null;
        var obsolete = originalLease; originalLease = null; originalLeaseFingerprint = null; return obsolete;
    }

    private sealed record OriginalPublication(long Epoch, string MediaId, string Fingerprint, string Path)
    {
        public TaskCompletionSource<WMObjectUrlLease?> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private async Task PublishColorReferenceAsync(
        WMColorReferenceImport imported,
        WMColorRecipe recipe,
        long requiredEpoch,
        long revision,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            imported.FilePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var version = Interlocked.Increment(ref nextBlobVersion);
        var lease = await objectUrls.PublishAsync(
            $"workspace:color-reference:{version}",
            version,
            stream,
            MimeFromPath(imported.FilePath),
            cancellationToken).ConfigureAwait(false);
        if (lease is null) throw new OperationCanceledException("参考图发布已失效。", cancellationToken);
        WMObjectUrlLease? previous = null;
        var accepted = false;
        lock (gate)
        {
            if (!cancellationToken.IsCancellationRequested && IsCurrentLocked(requiredEpoch, null) && revision == colorReferenceRevision)
            {
                previous = colorReferenceLease;
                colorReferenceLease = lease;
                colorReferencePath = imported.FilePath;
                colorReferenceName = imported.DisplayName;
                state = state with { ColorGradeTool = state.ColorGradeTool with { Reference = new(imported.DisplayName, lease.Url) } };
                // This lock is the publication point; cancellation after acceptance must not leave half a reference.
                _ = UpdateColorDraftCore(recipe, CancellationToken.None, requiredEpoch, revision);
                accepted = true;
            }
        }
        if (!accepted)
        {
            await objectUrls.ReleaseAsync(lease).ConfigureAwait(false);
            throw new OperationCanceledException("参考图会话已失效。", cancellationToken);
        }
        // Keep the displayed old lease alive until its replacement and draft are published together.
        if (previous is not null) await objectUrls.ReleaseAsync(previous).ConfigureAwait(false);
    }

    private static string? FindColorPreset(IReadOnlyList<WMColorRecipe> presets, string? recipeId) =>
        recipeId is not null && presets.Any(preset => preset.Id == recipeId) ? recipeId : null;

    private static WMColorGradeToolState UseColorDraft(WMColorGradeToolState tool, WMColorRecipe? recipe) =>
        tool with
        {
            Draft = CloneRecipe(recipe) ?? new WMColorRecipe { Name = "工作台调整" },
            SelectedPresetId = FindColorPreset(tool.Presets, recipe?.Id)
        };

    private void RefreshColorPresets()
    {
        var presets = colorPresetLibrary?.Load() ?? [];
        UpdateCurrent(value => value with
        {
            ColorGradeTool = value.ColorGradeTool with
            {
                Presets = presets,
                SelectedPresetId = FindColorPreset(presets, value.ColorGradeTool.Draft.Id)
            }
        });
    }

    public bool TrySetExportDirectory(string directory, long expectedSessionGeneration) =>
        TryUpdate(expectedSessionGeneration, null, value => value with
        {
            ExportTool = value.ExportTool with
            {
                Draft = value.ExportTool.Draft with
                {
                    Destination = WMExportDestinationKind.SystemPicker,
                    DestinationDirectory = directory.Trim()
                }
            }
        });

    public Task UpdateExportDraftAsync(
        WMExportDraft draft,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var normalized = draft with
        {
            Quality = Math.Clamp(draft.Quality, 60, 100),
            CustomMaximumLongEdge = Math.Clamp(draft.CustomMaximumLongEdge, 320, 16384),
            MaximumLongEdge = draft.MaximumLongEdge is null or -1 or 1920 or 3840
                ? draft.MaximumLongEdge
                : Math.Clamp(draft.MaximumLongEdge.Value, 320, 16384),
            DestinationDirectory = draft.Destination == WMExportDestinationKind.PlatformDefault
                ? null
                : string.IsNullOrWhiteSpace(draft.DestinationDirectory)
                    ? null
                    : draft.DestinationDirectory.Trim()
        };
        UpdateCurrent(value => value with
        {
            ExportTool = value.ExportTool with { Draft = normalized }
        });
        return Task.CompletedTask;
    }

    public Task StartExportAsync(
        IReadOnlyList<string>? mediaIds = null,
        CancellationToken cancellationToken = default, bool preferHighPrecisionColor = false)
    {
        var stateSnapshot = State;
        var targets = mediaIds is { Count: > 0 }
            ? mediaIds
            : stateSnapshot.Media.Where(item => item.IsSelected).Select(item => item.Id).ToArray();
        return StartExportJobAsync(stateSnapshot, targets, cancellationToken, preferHighPrecisionColor: preferHighPrecisionColor);
    }

    public Task RetryFailedExportAsync(CancellationToken cancellationToken = default)
    {
        var stateSnapshot = State;
        var targets = stateSnapshot.GetRetryableExportMediaIds();
        return RetryExportItemsAsync(targets, cancellationToken);
    }

    public Task RetryExportItemsAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken, bool preferHighPrecisionColor = false)
    {
        var snapshot = State;
        var targets = snapshot.GetRetryableExportMediaIds().Intersect(ids, StringComparer.Ordinal).ToArray();
        return targets.Length == 0 ? Task.CompletedTask : StartExportJobAsync(snapshot, targets, cancellationToken, snapshot.ExportTool.Results, preferHighPrecisionColor: preferHighPrecisionColor);
    }

    public Task ExportGalleryStarTrailMasterAsync(string targetId, bool retryFailed, CancellationToken token, bool allowOtherStackModes = false)
    {
        var snapshot = State;
        if (retryFailed && !snapshot.GetRetryableExportMediaIds().Contains(targetId)) return Task.CompletedTask;
        return StartExportJobAsync(snapshot, [targetId], token, retryFailed ? snapshot.ExportTool.Results : null, requireStackMaster: true, allowOtherStackModes: allowOtherStackModes);
    }

    private Task StartExportJobAsync(
        WMWorkspaceState stateSnapshot,
        IReadOnlyList<string> targets,
        CancellationToken cancellationToken,
        IReadOnlyList<WMExportItemResult>? previousResults = null,
        bool requireStackMaster = false, bool allowOtherStackModes = false, bool preferHighPrecisionColor = false)
    {
        if (stateSnapshot.ExportTool.IsBusy)
            return Task.FromException(new InvalidOperationException("正在导出图片，请稍候。"));
        var draft = stateSnapshot.ExportTool.Draft;
        if (ExportRequiresColorEngine(targets) && TryGetColorEngineUnavailable(out var reason))
        {
            UpdateCurrent(value => value with
            {
                ErrorMessage = reason,
                Message = string.Empty,
                ExportTool = value.ExportTool with { IsBusy = false }
            });
            return RecordLogSafeAsync(
                WMDiagnosticLogLevel.Error,
                "workspace-color-export-blocked",
                reason,
                stateSnapshot.SessionId);
        }
        var maximumLongEdge = draft.MaximumLongEdge == -1
            ? draft.CustomMaximumLongEdge
            : draft.MaximumLongEdge;
        var request = new WMExportRequest(
            targets,
            draft.Format,
            maximumLongEdge,
            draft.Quality,
            draft.Format == WMExportFormat.Tiff16
                ? WMExportDestinationKind.SystemPicker
                : draft.Destination)
        {
            DestinationDirectory = draft.DestinationDirectory,
            PreferHighPrecisionColor = preferHighPrecisionColor
        };
        var task = RunExportJobAsync(request, stateSnapshot.SessionGeneration, previousResults, requireStackMaster, allowOtherStackModes, cancellationToken);
        TrackOwned(task);
        return task;
    }

    private async Task RunExportJobAsync(
        WMExportRequest request,
        long expectedGeneration,
        IReadOnlyList<WMExportItemResult>? previousResults,
        bool requireStackMaster,
        bool allowOtherStackModes,
        CancellationToken cancellationToken)
    {
        using var jobCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var checkpoint = new WMWorkspaceJobCheckpoint(
            Guid.NewGuid().ToString("N"),
            WMWorkspaceJobKind.Export,
            WMWorkspaceJobStatus.Running,
            System.Text.Json.JsonSerializer.Serialize(request, WMWorkspaceOperationJsonContext.Default.WMExportRequest),
            [],
            DateTime.UtcNow,
            DateTime.UtcNow);
        var results = new List<WMExportItemResult>();
        WMWorkspaceSession? exportSession = null;
        try
        {
            await RunDurableCommandAsync(async context =>
            {
                if (context.Epoch != expectedGeneration) throw new OperationCanceledException(context.Token);
                context.Token.ThrowIfCancellationRequested();
                var requestedIds = request.MediaIds.ToHashSet(StringComparer.Ordinal);
                if (!context.Session.Media.Any(media => requestedIds.Contains(media.Id)))
                    throw new InvalidOperationException("请至少选择一张要导出的图片。");
                var requiredFeatures = context.Session.RequiredFeatures.ToList();
                if (request.Format == WMExportFormat.Png16) requiredFeatures.Add(WMImagingFeature.Png16);
                if (request.Format == WMExportFormat.Tiff16) requiredFeatures.Add(WMImagingFeature.Tiff16);
                var updated = NextRevision(context.Session with
                {
                    ActiveJobCheckpoint = checkpoint,
                    RequiredFeatures = requiredFeatures.Distinct().ToArray()
                });
                CommitPassiveSession(context.Epoch, updated, value => value with
                {
                    ActiveJob = WMWorkspaceProjection.Job(checkpoint),
                    ExportTool = value.ExportTool with { IsBusy = true, Results = previousResults ?? [] }
                }, beforePublish: () =>
                {
                    context.Token.ThrowIfCancellationRequested();
                    if (state.ExportTool.IsBusy)
                        throw new InvalidOperationException("正在导出图片，请稍候。");
                    if (requireStackMaster && GetGalleryStarTrailMasterId(allowOtherStackModes) != request.MediaIds.Single())
                        throw new InvalidOperationException("当前星轨合成结果已失效，请重新导出。");
                    if (state.HasTransientEdits && !(requireStackMaster && state.TransientEditMode == WMWorkspaceMode.MultiFrame))
                        throw new InvalidOperationException("请先应用或取消当前调整再导出");
                    activeExportCancellation = jobCancellation;
                    exportSession = context.Session;
                });
                await PersistAsync(updated, context.Epoch, context.Token).ConfigureAwait(false);
            }, jobCancellation.Token).ConfigureAwait(false);

            await ExportCoreAsync(request, results, jobCancellation.Token, expectedGeneration, previousResults, exportSession).ConfigureAwait(false);
            await CompleteExportCheckpointAsync(
                checkpoint,
                WMWorkspaceJobStatus.Completed,
                results,
                errorMessage: null,
                previousResults).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (exportSession is not null && IsCurrent(expectedGeneration))
                await CompleteExportCheckpointAsync(
                    checkpoint,
                    WMWorkspaceJobStatus.Canceled,
                    results,
                    "用户取消导出。",
                    previousResults).ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            if (exportSession is not null && IsCurrent(expectedGeneration))
                await CompleteExportCheckpointAsync(
                    checkpoint,
                    WMWorkspaceJobStatus.Failed,
                    results,
                    ex.Message,
                    previousResults).ConfigureAwait(false);
            throw;
        }
        finally
        {
            lock (gate)
            {
                if (ReferenceEquals(activeExportCancellation, jobCancellation)) activeExportCancellation = null;
            }
        }
    }

    private Task CompleteExportCheckpointAsync(
        WMWorkspaceJobCheckpoint checkpoint,
        WMWorkspaceJobStatus status,
        IReadOnlyList<WMExportItemResult> results,
        string? errorMessage,
        IReadOnlyList<WMExportItemResult>? previousResults) =>
        RunDurableCommandAsync(async context =>
        {
            if (context.Session.ActiveJobCheckpoint?.Id != checkpoint.Id) return;
            var completed = checkpoint with
            {
                Status = status,
                StableArtifactIds = results.Where(item => item.Status == WMExportItemStatus.Succeeded)
                    .Select(item => item.MediaId).ToArray(),
                UpdatedAtUtc = DateTime.UtcNow,
                ErrorMessage = errorMessage
            };
            var updated = NextRevision(context.Session with { ActiveJobCheckpoint = completed });
            var visibleResults = MergeExportResults(previousResults, results);
            CommitPassiveSession(context.Epoch, updated, value => value with
            {
                Activity = status switch
                {
                    WMWorkspaceJobStatus.Canceled => WMWorkspaceActivity.Idle,
                    WMWorkspaceJobStatus.Failed => WMWorkspaceActivity.Failed,
                    _ => WMWorkspaceActivity.Completed
                },
                Message = status switch
                {
                    WMWorkspaceJobStatus.Canceled => "已取消导出",
                    WMWorkspaceJobStatus.Failed => "处理失败",
                    _ => value.Message
                },
                ErrorMessage = status == WMWorkspaceJobStatus.Failed ? errorMessage : null,
                CanCancel = false,
                ActiveJob = WMWorkspaceProjection.Job(completed),
                ExportTool = value.ExportTool with { IsBusy = false, Results = visibleResults },
                MultiFrameTool = value.MultiFrameTool with { IsBusy = false },
                CollageTool = value.CollageTool with { IsBusy = false }
            });
            await PersistAsync(updated, context.Epoch, context.Token).ConfigureAwait(false);
            await RecordTraceAsync(
                updated.Id,
                null,
                checkpoint.Id,
                $"job-{status.ToString().ToLowerInvariant()}",
                cacheHit: false,
                canceled: status == WMWorkspaceJobStatus.Canceled,
                errorCode: string.IsNullOrWhiteSpace(errorMessage) ? null : status.ToString())
                .ConfigureAwait(false);
        }, CancellationToken.None);

    private static IReadOnlyList<WMExportItemResult> MergeExportResults(
        IReadOnlyList<WMExportItemResult>? previousResults,
        IReadOnlyList<WMExportItemResult> results)
    {
        if (previousResults is null) return results.ToArray();
        var attempted = results.ToDictionary(item => item.MediaId, StringComparer.Ordinal);
        return previousResults.Select(item => attempted.GetValueOrDefault(item.MediaId, item)).ToArray();
    }

    public Task<WMExportResult> ExportJpegAsync(
        int quality = 92,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> mediaIds;
        lock (gate)
        {
            mediaIds = session is null
                ? []
                : ResolveTargetMediaIds(session, WMApplyScope.Selected);
        }
        return ExportAsync(new WMExportRequest(
            mediaIds,
            WMExportFormat.Jpeg8,
            null,
            quality,
            WMExportDestinationKind.PlatformDefault), cancellationToken);
    }

    public Task<WMExportResult> ExportAsync(
        WMExportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var task = ExportCoreAsync(request, [], cancellationToken);
        TrackOwned(task);
        return task;
    }

    public void CancelCurrentOperation()
    {
        long currentEpoch;
        lock (gate)
        {
            currentEpoch = epoch;
            // A canceled proxy preview must not publish late progress or replace the current image.
            intentRevision++;
        }
        transientPreviews.Cancel();
        gpuPreviews.Cancel();
        jobs.Cancel();
        renderCoordinator.CancelPreview();
        TryUpdate(currentEpoch, null, value => value with
        {
            Activity = WMWorkspaceActivity.Idle,
            Message = "已取消",
            CanCancel = false
        });
    }

    public Task CancelActiveJobAsync()
    {
        string? jobId;
        bool stackPreview;
        lock (gate)
        {
            if (state.ActiveJob.Kind == WMWorkspaceJobKind.Export && state.ExportTool.IsBusy
                && activeExportCancellation is { } exportCancellation)
                return state.ActiveJob.CanCancel ? exportCancellation.CancelAsync() : Task.CompletedTask;
            if (state.ColorGradeTool.ReferenceImportPending)
            {
                colorReferences.Cancel();
                return Task.CompletedTask;
            }
            if (!state.ActiveJob.CanCancel && !state.CanCancel) return Task.CompletedTask;
            jobId = state.ActiveJob.Id;
            stackPreview = state.MultiFrameTool.IsBusy && state.ActiveJob.Status != WMWorkspaceJobStatus.Running;
        }
        CancelCurrentOperation();
        if (stackPreview)
        {
            UpdateCurrent(value => value with { MultiFrameTool = value.MultiFrameTool with { IsBusy = false } });
            return Task.CompletedTask;
        }
        UpdateCurrent(value => value.ActiveJob.Id != jobId || value.ActiveJob.Status == WMWorkspaceJobStatus.Completed ? value : value with
        {
            ActiveJob = value.ActiveJob with
            {
                Status = WMWorkspaceJobStatus.Canceled,
                CanCancel = false,
                CanRetry = true,
                Message = "任务已取消"
            },
            MultiFrameTool = value.MultiFrameTool with { IsBusy = false },
            ExportTool = value.ExportTool with { IsBusy = false },
            CollageTool = value.CollageTool with { IsBusy = false }
        });
        return Task.CompletedTask;
    }

    public async Task CloseAsync()
    {
        await lifecycleLock.WaitAsync().ConfigureAwait(false);
        try { await CloseEpochAsync().ConfigureAwait(false); }
        finally { lifecycleLock.Release(); }
    }

    public async Task CloseIfCurrentAsync(string sessionId, long generation)
    {
        await lifecycleLock.WaitAsync().ConfigureAwait(false);
        try { if (IsSessionOpen(sessionId, generation)) await CloseEpochAsync().ConfigureAwait(false); }
        finally { lifecycleLock.Release(); }
    }

    public async Task DiscardAsync()
    {
        var id = State.SessionId;
        await CloseAsync().ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(id)) await sessionStore.DeleteAsync(id).ConfigureAwait(false);
    }

    private Task CommitColorGradeAsync(
        WMColorRecipe recipe,
        WMApplyScope scope,
        CancellationToken cancellationToken) =>
        RunDurableCommandAsync(async context =>
        {
            var targetIds = ResolveTargetMediaIds(context.Session, scope);
            if (targetIds.Count == 0)
            {
                var legacyUpdated = NextRevision(context.Session with { ColorRecipe = CloneRecipe(recipe) });
                var legacyIntent = CommitSession(context.Epoch, legacyUpdated, clearColorDraft: true, value => value with
                {
                    ColorRecipe = CloneRecipe(recipe),
                    ColorGradeTool = UseColorDraft(value.ColorGradeTool, recipe) with
                    {
                        IsBusy = false
                    },
                    HasTransientEdits = false,
                    TransientEditMode = null,
                    IsComparingOriginal = false
                });
                await PersistAndPreviewAsync(
                    legacyUpdated, context.Epoch, legacyIntent, context.Token).ConfigureAwait(false);
                return;
            }
            var overrides = context.Session.ColorRecipesByMediaId.ToDictionary(
                pair => pair.Key,
                pair => CloneRecipe(pair.Value),
                StringComparer.Ordinal);
            foreach (var mediaId in targetIds) overrides[mediaId] = CloneRecipe(recipe);
            var updated = context.Session with
            {
                ColorRecipe = context.Session.ColorRecipe,
                ColorRecipesByMediaId = overrides
            };
            updated = AppendTransaction(
                updated,
                "调整颜色",
                WMImageOperationKind.ColorGrade,
                targetIds,
                recipe,
                WMImageJsonContext.Default.WMColorRecipe);
            updated = NextRevision(updated);
            var currentRecipe = GetEffectiveColorRecipe(updated, updated.CurrentMediaId);
            var intent = CommitSession(context.Epoch, updated, clearColorDraft: true, value => value with
            {
                ColorRecipe = CloneRecipe(currentRecipe),
                ColorGradeTool = UseColorDraft(value.ColorGradeTool, currentRecipe) with
                {
                    IsBusy = false
                },
                HasTransientEdits = false,
                TransientEditMode = null,
                IsComparingOriginal = false
            });
            await PersistAndPreviewAsync(updated, context.Epoch, intent, context.Token).ConfigureAwait(false);
        }, cancellationToken);

    private Task PreviewColorGradeAsync(
        CancellationToken cancellationToken,
        WMColorRecipe? recipe = null,
        WMApplyScope? scope = null)
    {
        WMWorkspaceSession previewSession;
        long currentEpoch;
        long intent;
        lock (gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (closed || session is null || epochCancellation is null)
                throw new InvalidOperationException("工作台会话尚未打开。");
            currentEpoch = epoch;
            // A debounced slider preview consumes the published draft. Saving a preset
            // can change its identity while the pixels are waiting to render.
            if (recipe is not null)
            {
                draftColorRecipe = CloneRecipe(recipe);
                state = state with { ColorRecipe = CloneRecipe(recipe), ColorGradeTool = UseColorDraft(state.ColorGradeTool, recipe) };
            }
            if (draftColorRecipe is null) return Task.CompletedTask;
            previewSession = CreateColorPreviewSession(session, draftColorRecipe, scope ?? state.ApplyScope);
            intent = ++intentRevision;
            state = state with
            {
                ColorGradeTool = state.ColorGradeTool with { IsBusy = false },
                HasTransientEdits = true,
                TransientEditMode = WMWorkspaceMode.ColorGrade,
                IsComparingOriginal = false,
                CanUndo = !watermarkOnly && session.HistoryCursor > 0,
                CanRedo = !watermarkOnly && session.HistoryCursor < session.Transactions.Count
            };
        }
        Changed.Invoke(State);
        return QueuePreviewTrackedAsync(previewSession, currentEpoch, intent, cancellationToken);
    }

    public async Task<WMExportItemResult> ExportCollageAsync(WMCanvas snapshot, WMExportDraft draft, CancellationToken token)
    {
        string sessionId;
        CancellationToken epochToken;
        lock (gate)
        {
            if (closed || session is null || epochCancellation is null) throw new InvalidOperationException("工作台会话尚未打开。");
            EnsureExportCapability(draft.Format);
            sessionId = session.Id;
            epochToken = epochCancellation.Token;
        }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, epochToken);
        var extension = draft.Format switch { WMExportFormat.Png16 => ".png", WMExportFormat.Tiff16 => ".tiff", _ => ".jpg" };
        var name = string.Concat(snapshot.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)) + extension;
        try
        {
            var path = await exportService.ExportCollageAsync(snapshot, sessionStore.GetSessionDirectory(sessionId), draft, linked.Token).ConfigureAwait(false);
            var destination = await exportSink.SaveAsync(path, name, draft.Format, draft.Destination, draft.DestinationDirectory, linked.Token).ConfigureAwait(false);
            return new(snapshot.ID, WMExportItemStatus.Succeeded, path, name, destination, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(snapshot.ID, WMExportItemStatus.Failed, null, name, null, ex.Message);
        }
    }

    private async Task<WMExportResult> ExportCoreAsync(
        WMExportRequest request,
        List<WMExportItemResult> results,
        CancellationToken cancellationToken,
        long? expectedGeneration = null,
        IReadOnlyList<WMExportItemResult>? previousResults = null,
        WMWorkspaceSession? exportSession = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        WMWorkspaceSession current;
        IReadOnlyList<WMWorkspaceMedia> mediaItems;
        long currentEpoch;
        CancellationToken epochToken;
        lock (gate)
        {
            if (expectedGeneration.HasValue && epoch != expectedGeneration.Value)
                throw new OperationCanceledException(cancellationToken);
            if (closed || session is null || epochCancellation is null)
                throw new InvalidOperationException("工作台会话尚未打开。");
            current = exportSession ?? session;
            currentEpoch = epoch;
            epochToken = epochCancellation.Token;
            EnsureExportCapability(request.Format);
            var requestedIds = request.MediaIds.ToHashSet(StringComparer.Ordinal);
            mediaItems = current.Media.Where(item => requestedIds.Contains(item.Id)).ToArray();
            if (mediaItems.Count == 0)
                throw new InvalidOperationException("请至少选择一张要导出的图片。");
            if (!watermarkOnly && mediaItems.Any(item => GetEffectiveColorRecipe(current, item.Id) is not null))
                EnsureColorEngineAvailable();
        }
        TryUpdate(currentEpoch, null, value => value with
        {
            Activity = WMWorkspaceActivity.Exporting,
            Stage = WMOperationStage.Queued,
            Progress = 0,
            Message = $"正在准备导出 {mediaItems.Count} 张图片…",
            CanCancel = true,
            ErrorMessage = null,
            ExportTool = value.ExportTool with { IsBusy = true, Results = previousResults ?? [] },
            ActiveJob = value.ActiveJob with
            {
                Stage = WMOperationStage.Queued,
                Progress = 0,
                Message = $"正在准备导出 {mediaItems.Count} 张图片…",
                CanCancel = true
            }
        });

        using var operation = jobs.Begin(cancellationToken, epochToken);
        var hasCheckpoint = exportSession is not null;
        try
        {
            for (var index = 0; index < mediaItems.Count; index++)
            {
                operation.Token.ThrowIfCancellationRequested();
                var media = mediaItems[index];
                var renderMedia = media with { Artifact = GetWorkspaceArtifact(current, media) };
                var beforeProgress = 100d * index / mediaItems.Count;
                var exportingMessage = $"已导出 {index}/{mediaItems.Count} · 正在导出 {media.DisplayName}";
                TryUpdate(currentEpoch, null, value => value with
                {
                    Stage = WMOperationStage.Processing,
                    Progress = beforeProgress,
                    Message = exportingMessage,
                    ActiveJob = value.ActiveJob with
                    {
                        Stage = WMOperationStage.Processing,
                        Progress = beforeProgress,
                        Message = exportingMessage,
                        CanCancel = true
                    }
                });
                var fileName = Path.ChangeExtension(media.DisplayName, request.Format switch
                {
                    WMExportFormat.Png16 => ".png",
                    WMExportFormat.Tiff16 => ".tiff",
                    _ => ".jpg"
                });
                try
                {
                    var path = await exportService.ExportAsync(
                        current,
                        renderMedia,
                        request.Format,
                        request.Quality,
                        request.MaximumLongEdge,
                        operation.Token,
                        request.PreferHighPrecisionColor).ConfigureAwait(false);
                    var destinationHandle = await exportSink.SaveAsync(
                        path,
                        fileName,
                        request.Format,
                        request.Destination,
                        request.DestinationDirectory,
                        operation.Token).ConfigureAwait(false);
                    results.Add(new WMExportItemResult(
                        media.Id,
                        WMExportItemStatus.Succeeded,
                        path,
                        fileName,
                        destinationHandle,
                        null));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    results.Add(new WMExportItemResult(
                        media.Id,
                        WMExportItemStatus.Failed,
                        null,
                        fileName,
                        null,
                        ex.Message));
                    await RecordLogSafeAsync(WMDiagnosticLogLevel.Error, "workspace-export-item-failed",
                        ex.Message, current.Id, ex).ConfigureAwait(false);
                }

                var completedFiles = index + 1;
                if (completedFiles < mediaItems.Count)
                {
                    var partialResults = MergeExportResults(previousResults, results);
                    var completedProgress = 100d * completedFiles / mediaItems.Count;
                    var completedMessage = $"已导出 {completedFiles}/{mediaItems.Count}";
                    TryUpdate(currentEpoch, null, value => value with
                    {
                        Stage = WMOperationStage.Processing,
                        Progress = completedProgress,
                        Message = completedMessage,
                        ExportTool = value.ExportTool with { Results = partialResults },
                        ActiveJob = value.ActiveJob with
                        {
                            Stage = WMOperationStage.Processing,
                            Progress = completedProgress,
                            Message = completedMessage,
                            CanCancel = true
                        }
                    });
                }
            }
            if (!IsCurrent(currentEpoch)) throw new OperationCanceledException(operation.Token);
            var succeeded = results.Count(item => item.Status == WMExportItemStatus.Succeeded);
            var visibleResults = MergeExportResults(previousResults, results);
            TryUpdate(currentEpoch, null, value => value with
            {
                Activity = hasCheckpoint ? value.Activity : WMWorkspaceActivity.Completed,
                Stage = WMOperationStage.Completed,
                Progress = 100,
                Message = succeeded == mediaItems.Count
                    ? $"已导出 {succeeded} 张图片"
                    : $"已导出 {succeeded} 张，失败 {mediaItems.Count - succeeded} 张",
                CanCancel = false,
                ExportTool = value.ExportTool with { IsBusy = hasCheckpoint, Results = visibleResults },
                ActiveJob = value.ActiveJob with
                {
                    Stage = WMOperationStage.Completed,
                    Progress = 100,
                    Message = "导出完成",
                    CanCancel = false,
                    CanRetry = visibleResults.Any(item => item.Status == WMExportItemStatus.Failed)
                }
            });
            await RecordTraceAsync(current.Id, null, null, "export-completed", false, false,
                succeeded == mediaItems.Count ? null : "PartialFailure").ConfigureAwait(false);
            return new WMExportResult(results);
        }
        catch (OperationCanceledException)
        {
            TryUpdate(currentEpoch, null, value => value with
            {
                Activity = hasCheckpoint ? value.Activity : WMWorkspaceActivity.Idle,
                Message = "已取消导出",
                CanCancel = false,
                ExportTool = value.ExportTool with
                {
                    IsBusy = hasCheckpoint,
                    Results = hasCheckpoint ? MergeExportResults(previousResults, results) : value.ExportTool.Results
                },
                ActiveJob = value.ActiveJob with
                {
                    Status = hasCheckpoint ? value.ActiveJob.Status : WMWorkspaceJobStatus.Canceled,
                    CanCancel = false,
                    CanRetry = !hasCheckpoint,
                    Message = "已取消导出"
                }
            });
            await RecordTraceAsync(current.Id, null, null, "export-canceled", false, true, null).ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            if (!hasCheckpoint) Fail(currentEpoch, null, ex);
            throw;
        }
        finally
        {
            jobs.Complete(operation);
            if (!hasCheckpoint)
                TryUpdate(currentEpoch, null, value => value with
                {
                    ExportTool = value.ExportTool with { IsBusy = false }
                });
        }
    }

    private async Task RunDurableCommandAsync(
        Func<CommandContext, Task> command,
        CancellationToken cancellationToken,
        [CallerMemberName] string commandName = "unknown-command",
        long? requiredGeneration = null)
    {
        string? diagnosticSessionId = State.SessionId;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await durableCommands.RunAsync(async () =>
            {
                WMWorkspaceSession current;
                long currentEpoch;
                CancellationToken epochToken;
                lock (gate)
                {
                    if (requiredGeneration is { } generation && !IsCurrentLocked(generation)) return;
                    if (closed || session is null || epochCancellation is null)
                        throw new InvalidOperationException("工作台会话尚未打开。");
                    current = session;
                    diagnosticSessionId = current.Id;
                    currentEpoch = epoch;
                    epochToken = epochCancellation.Token;
                }
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, epochToken);
                await command(new CommandContext(currentEpoch, current, linked.Token)).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
            stopwatch.Stop();
            await RecordLogSafeAsync(
                WMDiagnosticLogLevel.Information,
                "workspace-command-completed",
                "工作台命令已完成。",
                diagnosticSessionId,
                properties: new Dictionary<string, string>
                {
                    ["command"] = commandName,
                    ["elapsedMs"] = stopwatch.ElapsedMilliseconds.ToString(),
                    ["revision"] = CurrentRevision().ToString()
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            stopwatch.Stop();
            await RecordLogSafeAsync(
                WMDiagnosticLogLevel.Information,
                "workspace-command-canceled",
                "工作台命令已取消。",
                diagnosticSessionId,
                properties: new Dictionary<string, string>
                {
                    ["command"] = commandName,
                    ["elapsedMs"] = stopwatch.ElapsedMilliseconds.ToString()
                }).ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            await RecordLogSafeAsync(
                WMDiagnosticLogLevel.Error,
                "workspace-command-failed",
                ex.Message,
                diagnosticSessionId,
                ex,
                new Dictionary<string, string>
                {
                    ["command"] = commandName,
                    ["elapsedMs"] = stopwatch.ElapsedMilliseconds.ToString(),
                    ["revision"] = CurrentRevision().ToString()
                }).ConfigureAwait(false);
            throw;
        }
    }

    private async Task PersistAndPreviewAsync(
        WMWorkspaceSession current,
        long currentEpoch,
        long intent,
        CancellationToken cancellationToken)
    {
        try { await PersistAsync(current, currentEpoch, cancellationToken).ConfigureAwait(false); }
        finally
        {
            if (current.Media.Count == 0 && current.Mode != WMWorkspaceMode.TemplateDesign)
                await ReleaseEmptyPhotoPreviewsAsync(currentEpoch, intent).ConfigureAwait(false);
        }
        await RefreshMediaPreviewUrlsAsync(
            ProjectMedia(current),
            currentEpoch,
            notify: true,
            cancellationToken).ConfigureAwait(false);
        if (current.Mode != WMWorkspaceMode.TemplateDesign && current.Media.Count > 0)
            await QueuePreviewTrackedAsync(current, currentEpoch, intent, cancellationToken).ConfigureAwait(false);
    }

    private async Task ReleaseEmptyPhotoPreviewsAsync(long currentEpoch, long intent)
    {
        PhotoPreviewLeases previews;
        lock (gate)
        {
            if (!IsCurrentLocked(currentEpoch, intent) || session?.Media.Count != 0) return;
            previews = DetachPhotoPreviewsLocked();
        }
        transientPreviews.Cancel();
        renderCoordinator.CancelPreview();
        await ReleasePhotoPreviewsAsync(previews).ConfigureAwait(false);
    }

    private async Task RefreshMediaPreviewUrlsAsync(
        IReadOnlyList<WMWorkspaceMedia> media,
        long requiredEpoch,
        bool notify,
        CancellationToken cancellationToken)
    {
        var activeIds = media.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        KeyValuePair<string, WMObjectUrlLease>[] obsolete;
        lock (gate)
        {
            if (!IsCurrentLocked(requiredEpoch)) return;
            obsolete = mediaPreviewLeases
                .Where(pair => !activeIds.Contains(pair.Key))
                .ToArray();
            foreach (var pair in obsolete)
            {
                mediaPreviewLeases.Remove(pair.Key);
                mediaPreviewFingerprints.Remove(pair.Key);
            }
        }

        foreach (var pair in obsolete)
            await objectUrls.ReleaseAsync(pair.Value).ConfigureAwait(false);

        var changed = obsolete.Length > 0;
        foreach (var item in media)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = item.Artifact.PreviewPath ?? item.Artifact.FilePath;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
            var fingerprint = MediaPreviewFingerprint(item, path);
            lock (gate)
            {
                if (!IsCurrentLocked(requiredEpoch)) return;
                if (mediaPreviewLeases.ContainsKey(item.Id)
                    && mediaPreviewFingerprints.TryGetValue(item.Id, out var current)
                    && string.Equals(current, fingerprint, StringComparison.Ordinal))
                    continue;
            }

            WMObjectUrlLease? published;
            try
            {
                published = await objectUrls.PublishFileAsync(
                    MediaPreviewOwnerPrefix + item.Id,
                    Interlocked.Increment(ref nextBlobVersion),
                    path,
                    MimeFromPath(path),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                continue;
            }
            if (published is null) continue;

            var keep = false;
            lock (gate)
            {
                var current = state.Media.FirstOrDefault(candidate =>
                    string.Equals(candidate.Id, item.Id, StringComparison.Ordinal));
                if (IsCurrentLocked(requiredEpoch)
                    && current is not null
                    && string.Equals(
                        MediaPreviewFingerprint(current, current.Artifact.PreviewPath ?? current.Artifact.FilePath),
                        fingerprint,
                        StringComparison.Ordinal))
                {
                    mediaPreviewLeases[item.Id] = published;
                    mediaPreviewFingerprints[item.Id] = fingerprint;
                    keep = true;
                    changed = true;
                }
            }
            if (!keep) await objectUrls.ReleaseAsync(published).ConfigureAwait(false);
        }

        if (notify && changed && IsCurrent(requiredEpoch)) Changed.Invoke(State);
    }

    private static string MediaPreviewFingerprint(WMWorkspaceMedia media, string path) =>
        $"{media.Artifact.Id}|{media.Artifact.ContentHash}|{path}";

    private async Task PersistAsync(
        WMWorkspaceSession current,
        long currentEpoch,
        CancellationToken cancellationToken)
    {
        if (!IsCurrent(currentEpoch)) throw new OperationCanceledException(cancellationToken);
        await sessionStore.SaveAsync(current, cancellationToken).ConfigureAwait(false);
        if (!IsCurrent(currentEpoch)) throw new OperationCanceledException(cancellationToken);
    }

    private Task QueuePreviewTrackedAsync(
        WMWorkspaceSession previewSession,
        long currentEpoch,
        long intent,
        CancellationToken cancellationToken)
    {
        // The studio owns presentation through its layered design host.
        if (externalTemplatePreview && previewSession.Mode == WMWorkspaceMode.Template) return Task.CompletedTask;
        var task = QueuePreviewCoreAsync(previewSession, currentEpoch, intent, cancellationToken);
        TrackOwned(task);
        return task;
    }

    private async Task<(WMCompiledRenderPlan Plan, string? ColorUnavailableReason)> CompileSettledPreviewPlanAsync(
        WMWorkspaceSession snapshot, string mediaId, CancellationToken token)
    {
        var plan = await renderPlanCompiler.CompileAsync(snapshot, mediaId, WMRenderTarget.SettledPreview(), token).ConfigureAwait(false);
        var reason = plan.Steps.Any(step => step.Operation.Kind == WMImageOperationKind.ColorGrade)
            && TryGetColorEngineUnavailable(out var unavailable) ? unavailable : null;
        if (reason is not null) plan = await renderPlanCompiler.CompileAsync(snapshot, mediaId, WMRenderTarget.InteractiveBase(), token).ConfigureAwait(false);
        return (plan, reason);
    }

    private async Task QueuePreviewCoreAsync(
        WMWorkspaceSession previewSession,
        long currentEpoch,
        long intent,
        CancellationToken cancellationToken)
    {
        CancellationToken epochToken;
        lock (gate)
        {
            if (!IsCurrentLocked(currentEpoch, intent) || epochCancellation is null) return;
            epochToken = epochCancellation.Token;
        }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, epochToken);
        var token = linked.Token;
        var media = previewSession.Media.FirstOrDefault(item => item.Id == previewSession.CurrentMediaId)
                    ?? previewSession.Media.FirstOrDefault();
        if (media is null || !IsCurrent(currentEpoch, intent)) return;
        media = media with { Artifact = GetWorkspaceArtifact(previewSession, media) };
        var version = Interlocked.Increment(ref nextPreviewVersion);
        var previewStopwatch = System.Diagnostics.Stopwatch.StartNew();
        if (!TryUpdate(currentEpoch, intent, value => value with
            {
                Activity = WMWorkspaceActivity.Previewing,
                PreviewVersion = version,
                Stage = WMOperationStage.Processing,
                Message = string.Empty,
                Progress = 0,
                CanCancel = true,
                ErrorMessage = null
            })) return;

        IDisposable? candidateArtifactLease = null;
        string? fingerprint = null;
        try
        {
            var (compiledPlan, colorUnavailableReason) = await CompileSettledPreviewPlanAsync(previewSession, media.Id, token).ConfigureAwait(false);
            if (colorUnavailableReason is not null)
                TryUpdate(currentEpoch, intent, value => value with
                {
                    ErrorMessage = colorUnavailableReason,
                    PreviewPresentation = value.PreviewPresentation with
                    {
                        Backend = WMInteractivePreviewBackend.CpuSkia,
                        FallbackReason = colorUnavailableReason
                    }
                });
            var hasTemplate = compiledPlan.Steps.Any(step =>
                step.Operation.Kind == WMImageOperationKind.Template);
            var hasColorRecipe = compiledPlan.Steps.Any(step =>
                step.Operation.Kind == WMImageOperationKind.ColorGrade);
            await RecordLogSafeAsync(
                WMDiagnosticLogLevel.Information,
                "workspace-preview-started",
                "工作台预览开始。",
                previewSession.Id,
                properties: new Dictionary<string, string>
                {
                    ["previewVersion"] = version.ToString(),
                    ["intentRevision"] = intent.ToString(),
                    ["sessionRevision"] = previewSession.Revision.ToString(),
                    ["mode"] = previewSession.Mode.ToString(),
                    ["hasTemplate"] = hasTemplate.ToString(),
                    ["hasColorRecipe"] = hasColorRecipe.ToString(),
                    ["graphFingerprint"] = compiledPlan.GraphFingerprint
                }).ConfigureAwait(false);
            fingerprint = await previewService.CreateFingerprintAsync(
                compiledPlan,
                token).ConfigureAwait(false);
            if (!IsCurrent(currentEpoch, intent, version)) return;

            var ticket = renderCoordinator.QueuePreview(
                new WMWorkspaceRenderRequest(
                    previewSession.Id,
                    currentEpoch,
                    version,
                    fingerprint,
                    token => previewService.RenderAsync(
                        compiledPlan,
                        version,
                        token)),
                token);
            var preview = await renderCoordinator.FlushAsync(ticket, token).ConfigureAwait(false);
            if (!IsCurrent(currentEpoch, intent, version)) return;
            candidateArtifactLease = artifactCache.AcquireLease(
                ResolveSessionDirectory(media.Artifact),
                fingerprint);

            WMObjectUrlLease? lease;
            lock (gate) lease = IsCurrentLocked(currentEpoch, intent, version) && previewLeaseFingerprint == fingerprint
                ? previewLease : null;
            var reusedLease = lease is not null;
            if (lease is null)
            {
                await using var content = new FileStream(
                    preview.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                    64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                var blobVersion = Interlocked.Increment(ref nextBlobVersion);
                lease = await objectUrls.PublishAsync(
                    PreviewOwnerFor(blobVersion), blobVersion, content, preview.MimeType, token).ConfigureAwait(false);
            }
            if (lease is null) return;
            if (!IsCurrent(currentEpoch, intent, version))
            {
                if (!reusedLease) await objectUrls.ReleaseAsync(lease).ConfigureAwait(false);
                return;
            }

            WMObjectUrlLease? compareLease;
            WMObjectUrlLease? expiredPreviewLease;
            IDisposable? replacedArtifactLease;
            WMWorkspaceState? next = null;
            lock (gate)
            {
                if (!IsCurrentLocked(currentEpoch, intent, version))
                {
                    compareLease = null;
                    expiredPreviewLease = null;
                    replacedArtifactLease = null;
                }
                else
                {
                    expiredPreviewLease = reusedLease ? null : retiredPreviewLease;
                    if (!reusedLease) { retiredPreviewLease = previewLease; previewLease = lease; }
                    previewLeaseFingerprint = fingerprint;
                    settledPreviewArtifact = preview with { Fingerprint = fingerprint, Version = version };
                    compareLease = RetireObsoleteOriginalLocked();
                    replacedArtifactLease = previewArtifactLease;
                    previewArtifactLease = candidateArtifactLease;
                    candidateArtifactLease = null;

                    var value = state;
                    var projected = value with
                    {
                        Activity = WMWorkspaceActivity.PreviewReady,
                        PreviewUrl = lease.Url,
                        TemplateLayout = preview.TemplateLayout,
                        PreviewPresentation = value.HasTransientEdits
                                              && value.Mode == WMWorkspaceMode.ColorGrade
                                              && value.PreviewPresentation.ColorProgram is not null
                            ? value.PreviewPresentation with
                            {
                                StableUrl = lease.Url,
                                IsSettled = false
                            }
                            : new WMWorkspacePreviewPresentation(
                                version,
                                fingerprint,
                                lease.Url,
                                lease.Url,
                                null,
                                WMInteractivePreviewBackend.CpuSkia,
                                IsSettled: true,
                                FallbackReason: value.PreviewPresentation.FallbackReason),
                        Stage = WMOperationStage.Completed,
                        Message = string.Empty,
                        Progress = 100,
                        CanCancel = false,
                        IsComparingOriginal = false
                    };
                    state = next = NormalizeRuntimeTools(projected, projected.Media) with
                    {
                        CanUndo = !watermarkOnly && session is { HistoryCursor: > 0 },
                        CanRedo = !watermarkOnly && session is not null && session.HistoryCursor < session.Transactions.Count,
                        History = watermarkOnly || session is null ? [] : WMWorkspaceProjection.History(session),
                        HistoryCursor = watermarkOnly ? 0 : session?.HistoryCursor ?? 0
                    };
                }
            }
            if (next is null)
            {
                if (!reusedLease) await objectUrls.ReleaseAsync(lease).ConfigureAwait(false);
                return;
            }
            replacedArtifactLease?.Dispose();
            Changed.Invoke(next);
            if (expiredPreviewLease is not null)
                await objectUrls.ReleaseAsync(expiredPreviewLease).ConfigureAwait(false);
            if (compareLease is not null) await objectUrls.ReleaseAsync(compareLease).ConfigureAwait(false);
            await RecordTraceAsync(
                previewSession.Id,
                fingerprint,
                null,
                "preview-published",
                cacheHit: preview.CacheHit,
                canceled: false,
                errorCode: null).ConfigureAwait(false);
            previewStopwatch.Stop();
            await RecordLogSafeAsync(
                WMDiagnosticLogLevel.Information,
                "workspace-preview-published",
                "工作台预览已发布。",
                previewSession.Id,
                properties: new Dictionary<string, string>
                {
                    ["previewVersion"] = version.ToString(),
                    ["intentRevision"] = intent.ToString(),
                    ["sessionRevision"] = previewSession.Revision.ToString(),
                    ["elapsedMs"] = previewStopwatch.ElapsedMilliseconds.ToString(),
                    ["cacheHit"] = preview.CacheHit.ToString()
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!IsCurrent(currentEpoch, intent, version))
        {
            await RecordTraceAsync(
                previewSession.Id, fingerprint, null, "preview-superseded", false, true, null)
                .ConfigureAwait(false);
            previewStopwatch.Stop();
            await RecordLogSafeAsync(
                WMDiagnosticLogLevel.Information,
                "workspace-preview-superseded",
                "工作台预览已被较新版本替代。",
                previewSession.Id,
                properties: new Dictionary<string, string>
                {
                    ["previewVersion"] = version.ToString(),
                    ["intentRevision"] = intent.ToString(),
                    ["elapsedMs"] = previewStopwatch.ElapsedMilliseconds.ToString()
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryUpdate(currentEpoch, intent, value => value with
            {
                Activity = WMWorkspaceActivity.Idle,
                Message = string.Empty,
                CanCancel = false
            });
            await RecordTraceAsync(
                previewSession.Id, fingerprint, null, "preview-canceled", false, true, null)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            previewStopwatch.Stop();
            Fail(currentEpoch, intent, ex);
            await RecordTraceAsync(
                previewSession.Id,
                fingerprint,
                null,
                "preview-failed",
                false,
                false,
                ex.GetType().Name).ConfigureAwait(false);
            await RecordLogSafeAsync(
                WMDiagnosticLogLevel.Error,
                "workspace-preview-failed",
                ex.Message,
                previewSession.Id,
                ex,
                new Dictionary<string, string>
                {
                    ["previewVersion"] = version.ToString(),
                    ["intentRevision"] = intent.ToString(),
                    ["sessionRevision"] = previewSession.Revision.ToString(),
                    ["elapsedMs"] = previewStopwatch.ElapsedMilliseconds.ToString()
                }).ConfigureAwait(false);
        }
        finally
        {
            candidateArtifactLease?.Dispose();
        }
    }

    private void EnsureExportCapability(WMExportFormat format)
    {
        if (format == WMExportFormat.Jpeg8) return;
        var feature = format switch
        {
            WMExportFormat.Png16 => WMImagingFeature.Png16,
            WMExportFormat.Tiff16 => WMImagingFeature.Tiff16,
            _ => throw new InvalidOperationException($"不支持导出格式 {format}。")
        };
        var capability = imagingCapabilities?.Probe(feature);
        if (capability?.IsAvailable == true) return;
        throw new PlatformNotSupportedException(
            capability?.UnavailableReason ?? "当前宿主尚未开放所选高精度导出格式。");
    }

    private bool ExportRequiresColorEngine(IReadOnlyList<string> mediaIds)
    {
        lock (gate)
        {
            if (watermarkOnly || session is null) return false;
            return mediaIds.Any(mediaId => GetEffectiveColorRecipe(session, mediaId) is not null);
        }
    }

    private bool TryGetColorEngineUnavailable(out string message)
    {
        var capability = colorEngine?.Capability;
        if (capability is null || capability.IsAvailable)
        {
            message = string.Empty;
            return false;
        }

        message = $"专业调色引擎不可用（OpenColorIO 2.5.2）：{capability.Error ?? "缺少原生调色能力"}"
                  + $"（后端 {capability.BackendVersion}，ABI {capability.AbiVersion}）。";
        return true;
    }

    private void EnsureColorEngineAvailable()
    {
        if (TryGetColorEngineUnavailable(out var message))
            throw new PlatformNotSupportedException(message);
    }

    private void EnsureMultiFrameCapability(
        WMStackMode mode,
        IReadOnlyList<WMImageArtifact> inputs)
    {
        if (imagingCapabilities is null) return;
        var feature = mode == WMStackMode.StarTrail
            ? WMImagingFeature.StarTrail
            : WMImagingFeature.MultiFrame;
        var requiredDisk = WMImagingDiskEstimator.EstimateRequiredBytes(inputs);
        var capability = imagingCapabilities.Probe(feature, requiredDisk);
        if (capability.IsAvailable) return;
        throw new PlatformNotSupportedException(
            capability.UnavailableReason ?? "当前设备尚未开放所选多帧能力。");
    }

    private long CommitSession(
        long currentEpoch,
        WMWorkspaceSession updated,
        bool clearColorDraft,
        Func<WMWorkspaceState, WMWorkspaceState> update,
        CancellationToken publicationToken = default,
        long? requiredIntent = null,
        Action? beforePublish = null)
    {
        WMWorkspaceState next;
        long intent;
        lock (gate)
        {
            publicationToken.ThrowIfCancellationRequested();
            if (!IsCurrentLocked(currentEpoch, requiredIntent)) throw new OperationCanceledException();
            beforePublish?.Invoke();
            session = updated;
            if (clearColorDraft) draftColorRecipe = null;
            intent = ++intentRevision;
            var projected = update(state);
            if (state.Media.Count > 0 && updated.Media.Count == 0 && updated.Mode != WMWorkspaceMode.TemplateDesign)
            {
                projected = projected with
                {
                    Activity = WMWorkspaceActivity.Idle,
                    PreviewUrl = null,
                    PreviewPresentation = WMWorkspacePreviewPresentation.Empty,
                    TemplateLayout = null,
                    Stage = WMOperationStage.Queued,
                    Progress = 0,
                    Message = string.Empty,
                    ErrorMessage = null,
                    CanCancel = false,
                    IsComparingOriginal = false
                };
            }
            state = next = NormalizeRuntimeTools(projected, updated.Media) with
            {
                CanUndo = !watermarkOnly && updated.HistoryCursor > 0,
                CanRedo = !watermarkOnly && updated.HistoryCursor < updated.Transactions.Count,
                History = watermarkOnly ? [] : WMWorkspaceProjection.History(updated),
                HistoryCursor = watermarkOnly ? 0 : updated.HistoryCursor
            };
        }
        gpuPreviews.Cancel();
        Changed.Invoke(next);
        return intent;
    }

    private void CommitPassiveSession(
        long currentEpoch,
        WMWorkspaceSession updated,
        Func<WMWorkspaceState, WMWorkspaceState> update,
        Action? beforePublish = null)
    {
        WMWorkspaceState next;
        lock (gate)
        {
            if (!IsCurrentLocked(currentEpoch)) throw new OperationCanceledException();
            beforePublish?.Invoke();
            session = updated;
            state = next = NormalizeRuntimeTools(update(state), updated.Media) with
            {
                CanUndo = !watermarkOnly && updated.HistoryCursor > 0,
                CanRedo = !watermarkOnly && updated.HistoryCursor < updated.Transactions.Count,
                History = watermarkOnly ? [] : WMWorkspaceProjection.History(updated),
                HistoryCursor = watermarkOnly ? 0 : updated.HistoryCursor
            };
        }
        Changed.Invoke(next);
    }

    private async Task CloseEpochAsync()
    {
        CancellationTokenSource? cancellation;
        PhotoPreviewLeases previews;
        WMObjectUrlLease? colorReference;
        WMObjectUrlLease[] mediaPreviews;
        IDisposable? lease;
        string? closingSessionId;
        lock (gate)
        {
            if (closed
                && epochCancellation is null
                && sessionLease is null
                && previewArtifactLease is null
                && retiredPreviewLease is null
                && mediaPreviewLeases.Count == 0) return;
            closed = true;
            epoch++;
            cancellation = epochCancellation;
            epochCancellation = null;
            previews = DetachPhotoPreviewsLocked();
            colorReference = colorReferenceLease;
            mediaPreviews = mediaPreviewLeases.Values.ToArray();
            colorReferenceLease = null;
            mediaPreviewLeases.Clear();
            mediaPreviewFingerprints.Clear();
            gpuColorPreviewAvailable = null;
            lease = sessionLease;
            sessionLease = null;
            closingSessionId = session?.Id ?? state.SessionId;
            draftColorRecipe = null;
            cropReturnMode = null;
            colorReferencePath = null;
            colorReferenceName = null;
        }
        jobs.Cancel();
        cancellation?.Cancel();
        colorReferences.Cancel();
        transientPreviews.Cancel();
        gpuPreviews.Cancel();
        renderCoordinator.CancelPreview();

        await durableCommands.DrainAsync().ConfigureAwait(false);
        await AwaitOwnedTasksAsync().ConfigureAwait(false);
        previewService.ClearRetainedPreviews();

        await ReleasePhotoPreviewsAsync(previews).ConfigureAwait(false);
        if (colorReference is not null) await objectUrls.ReleaseAsync(colorReference).ConfigureAwait(false);
        foreach (var mediaPreview in mediaPreviews)
            await objectUrls.ReleaseAsync(mediaPreview).ConfigureAwait(false);
        cancellation?.Dispose();
        lease?.Dispose();
        if (!string.IsNullOrWhiteSpace(closingSessionId))
        {
            await RecordLogSafeAsync(
                WMDiagnosticLogLevel.Information,
                "workspace-closed",
                "工作台会话已关闭，后台任务与对象地址已释放。",
                closingSessionId, waitForCompletion: true).ConfigureAwait(false);
        }
    }

    private PhotoPreviewLeases DetachPhotoPreviewsLocked()
    {
        var previews = new PhotoPreviewLeases(previewLease, retiredPreviewLease, originalLease, colorBaseLease,
            previewArtifactLease, colorBaseArtifactLease);
        previewLease = retiredPreviewLease = originalLease = colorBaseLease = null;
        previewLeaseFingerprint = originalLeaseFingerprint = colorBaseFingerprint = null;
        comparisonRequested = false;
        originalPublication = null;
        previewArtifactLease = colorBaseArtifactLease = null;
        settledPreviewArtifact = null;
        colorBaseTask = null;
        return previews;
    }

    private async Task ReleasePhotoPreviewsAsync(PhotoPreviewLeases previews)
    {
        try
        {
            foreach (var lease in new[] { previews.Current, previews.Retired, previews.Original, previews.ColorBase })
                if (lease is not null) await objectUrls.ReleaseAsync(lease).ConfigureAwait(false);
        }
        finally
        {
            previews.Artifact?.Dispose();
            previews.ColorBaseArtifact?.Dispose();
        }
    }

    private readonly record struct PhotoPreviewLeases(WMObjectUrlLease? Current, WMObjectUrlLease? Retired,
        WMObjectUrlLease? Original, WMObjectUrlLease? ColorBase, IDisposable? Artifact, IDisposable? ColorBaseArtifact);

    private async Task AwaitOwnedTasksAsync()
    {
        while (true)
        {
            Task[] snapshot;
            lock (gate) snapshot = ownedTasks.ToArray();
            if (snapshot.Length == 0) return;
            try { await Task.WhenAll(snapshot).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch { }
        }
    }

    private void TrackOwned(Task task)
    {
        lock (gate) ownedTasks.Add(task);
        _ = task.ContinueWith(
            completed =>
            {
                lock (gate) ownedTasks.Remove(completed);
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private bool TryUpdate(
        long requiredEpoch,
        long? requiredIntent,
        Func<WMWorkspaceState, WMWorkspaceState> update)
    {
        WMWorkspaceState next;
        lock (gate)
        {
            if (!IsCurrentLocked(requiredEpoch, requiredIntent)) return false;
            var projected = update(state);
            state = next = NormalizeRuntimeTools(projected, projected.Media) with
            {
                CanUndo = !watermarkOnly && session is { HistoryCursor: > 0 },
                CanRedo = !watermarkOnly && session is not null && session.HistoryCursor < session.Transactions.Count,
                History = watermarkOnly || session is null ? [] : WMWorkspaceProjection.History(session),
                HistoryCursor = watermarkOnly ? 0 : session?.HistoryCursor ?? 0
            };
        }
        Changed.Invoke(next);
        return true;
    }

    private static WMWorkspaceState NormalizeRuntimeTools(
        WMWorkspaceState value,
        IReadOnlyList<WMWorkspaceMedia> media)
    {
        var available = media.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var roles = value.MultiFrameTool.Draft.Roles
            .Where(pair => available.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        foreach (var item in media) roles.TryAdd(item.Id, WMFrameRole.Light);
        var collageOrder = value.CollageTool.Draft.OrderedMediaIds
            .Where(available.Contains)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var advanced = value.MultiFrameTool.Draft.Advanced;
        if (advanced?.ReferenceMediaId is { } referenceId && !available.Contains(referenceId))
            advanced = advanced with { ReferenceMediaId = null };
        return value with
        {
            MultiFrameTool = value.MultiFrameTool with
            {
                Draft = value.MultiFrameTool.Draft with { Roles = roles, Advanced = advanced }
            },
            CollageTool = value.CollageTool with
            {
                Draft = value.CollageTool.Draft with { OrderedMediaIds = collageOrder }
            }
        };
    }

    private static WMMultiFrameDraft NormalizeMultiFrameDraft(
        WMMultiFrameDraft? draft,
        IReadOnlyList<WMWorkspaceMedia> media,
        WMStackMode defaultMode = WMStackMode.StarTrail)
    {
        var mode = draft?.Mode ?? defaultMode;
        var defaults = WMMultiFrameStackSettings.CreateDefault(mode);
        var available = media.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var roles = (draft?.Roles ?? new Dictionary<string, WMFrameRole?>())
            .Where(pair => available.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        foreach (var item in media) roles.TryAdd(item.Id, WMFrameRole.Light);
        var advanced = draft?.Advanced ?? WMMultiFrameAdvancedDraft.CreateDefault(mode);
        if (advanced.ReferenceMediaId is { } referenceId && !available.Contains(referenceId))
            advanced = advanced with { ReferenceMediaId = null };
        return new WMMultiFrameDraft(
            mode,
            roles,
            draft?.NormalizeExposure ?? defaults.NormalizeExposure,
            draft?.RepairHotPixels ?? defaults.RepairHotPixels,
            draft?.AutoCrop ?? defaults.AutoCrop)
        {
            Advanced = advanced,
            SkipDarkFrames = draft?.SkipDarkFrames == true
        };
    }

    private WMImagingCapabilityStatus? GetMultiFrameCapability(WMMultiFrameDraft draft) =>
        imagingCapabilities?.Probe(draft.Mode == WMStackMode.StarTrail ? WMImagingFeature.StarTrail : WMImagingFeature.MultiFrame);

    private WMMultiFrameToolState RestoreMultiFrameTool(WMMultiFrameToolState tool, WMWorkspaceSession current)
    {
        var draft = NormalizeMultiFrameDraft(current.MultiFrameConfiguration, current.Media);
        return tool with
        {
            Draft = draft,
            Capability = draft.Mode == tool.Draft.Mode ? tool.Capability : GetMultiFrameCapability(draft)
        };
    }

    private static WMCollageDraft NormalizeCollageDraft(
        WMCollageDraft? draft,
        IReadOnlyList<WMWorkspaceMedia> media)
    {
        var available = media.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var ordered = (draft?.OrderedMediaIds ?? media.Select(item => item.Id).ToArray())
            .Where(available.Contains)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return new WMCollageDraft(ordered, draft?.Direction ?? WMCollageDirection.Horizontal);
    }

    private static WMMultiFrameDraft CopyMultiFrameDraft(WMMultiFrameDraft draft) =>
        draft with
        {
            Roles = new Dictionary<string, WMFrameRole?>(draft.Roles, StringComparer.Ordinal)
        };

    private static (string[] Lights, string[] Darks) GetStackFrameIds(WMMultiFrameDraft draft,
        IReadOnlyList<WMWorkspaceMedia> media, bool useOriginalFrames)
    {
        // Gallery roles are a map. Keep the original import order for the target and the cache key.
        var mediaIds = media.Select(m => m.Id);
        var ordered = useOriginalFrames ? mediaIds : draft.Roles.Keys.Intersect(mediaIds, StringComparer.Ordinal);
        return (ordered.Where(id => draft.Roles.GetValueOrDefault(id) == WMFrameRole.Light).ToArray(),
            draft.SkipDarkFrames ? [] : ordered.Where(id => draft.Roles.GetValueOrDefault(id) == WMFrameRole.Dark).ToArray());
    }

    private static (WMImageArtifact[] Inputs, WMMultiFrameStackSettings Settings) ResolveStackInputs(
        WMWorkspaceSession session, string[] lights, string[] darks, string? referenceId,
        WMMultiFrameStackSettings settings, bool originalFrames)
    {
        var media = session.Media.ToDictionary(item => item.Id);
        WMImageArtifact Frame(string id) => originalFrames ? media[id].Artifact : ResolveArtifact(session, media[id]);
        return (lights.Concat(darks).Select(Frame).ToArray(), settings with
        {
            DarkArtifactIds = darks.Select(id => Frame(id).Id).ToArray(),
            ReferenceArtifactId = referenceId is not null && media.ContainsKey(referenceId) ? Frame(referenceId).Id : settings.ReferenceArtifactId
        });
    }

    private static bool RestoreOtherStackFrames(IReadOnlyList<WMWorkspaceMedia> media, IReadOnlyList<WMImageArtifact> artifacts,
        Dictionary<string, string> currentArtifacts, string targetMediaId)
    {
        var stackIds = artifacts.Where(item => item.SourceOperation == WMImageOperationKind.MultiFrameStack)
            .Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var restored = false;
        foreach (var frame in media)
        {
            if (frame.Id == targetMediaId || !currentArtifacts.TryGetValue(frame.Id, out var id) ||
                id == frame.Artifact.Id || !stackIds.Contains(id)) continue;
            currentArtifacts[frame.Id] = frame.Artifact.Id;
            restored = true;
        }
        return restored;
    }

    private static WMOperationResult? FindStackMaster(WMWorkspaceSession session, WMWorkspaceMultiFrameSelection selection, WMImageArtifact[] inputs)
    {
        var json = WMWorkspaceOperationJsonContext.Default.WMWorkspaceMultiFrameSelection;
        var key = JsonSerializer.Serialize(selection, json);
        var legacyKey = JsonSerializer.Serialize(selection with { UseOriginalFrames = false }, json);
        var inputIds = inputs.Select(frame => frame.Id).ToArray();
        var operation = session.Operations.LastOrDefault(op => op.Kind == WMImageOperationKind.MultiFrameStack &&
            (op.ParametersJson == key || op.ParametersJson == legacyKey) && op.InputArtifactIds.SequenceEqual(inputIds));
        if (operation?.OutputArtifactIds.FirstOrDefault() is not { } id) return null;
        var artifact = session.Artifacts.FirstOrDefault(item => item.Id == id);
        return artifact?.HighPrecision is { } master && File.Exists(master.FilePath) && File.Exists(artifact.FilePath)
            ? new([artifact], operation) : null;
    }

    public string? GetGalleryStarTrailMasterId(bool allowOtherStackModes = false)
    {
        var (media, active) = GetGalleryStarTrailExportMedia(allowOtherStackModes);
        return active ? media?.Id : null;
    }

    // The export queue can show a cached master before it is restored to the first light frame.
    public (WMWorkspaceMedia? Media, bool IsMasterActive) GetGalleryStarTrailExportMedia(bool allowOtherStackModes = false)
    {
        lock (gate)
        {
            if (session is null) return default;
            var draft = state.MultiFrameTool.Draft;
            var (lights, darks) = GetStackFrameIds(draft, session.Media, useOriginalFrames: true);
            var minimumLights = draft.Mode == WMStackMode.StarTrail ? 2 : 3;
            if (lights.Length < minimumLights || !allowOtherStackModes && draft.Mode != WMStackMode.StarTrail) return default;
            var (inputs, settings) = ResolveStackInputs(session, lights, darks, draft.Advanced?.ReferenceMediaId, BuildMultiFrameSettings(draft), true);
            var selection = new WMWorkspaceMultiFrameSelection(lights[0], lights, darks, settings) { UseOriginalFrames = true };
            var frame = session.Media.First(media => media.Id == lights[0]);
            if (FindStackMaster(session, selection, inputs) is not { } master) return (frame, false);
            var artifact = master.Outputs[0];
            return (frame with { Artifact = artifact }, session.CurrentArtifactIdsByMediaId.GetValueOrDefault(frame.Id) == artifact.Id);
        }
    }

    public bool HasAppliedColorGrade(string mediaId)
    {
        lock (gate) return !watermarkOnly && session is not null && GetEffectiveColorRecipe(session, mediaId) is not null;
    }

    private static WMMultiFrameStackSettings BuildMultiFrameSettings(WMMultiFrameDraft draft)
    {
        var advanced = draft.Advanced ?? WMMultiFrameAdvancedDraft.CreateDefault(draft.Mode);
        return new WMMultiFrameStackSettings
        {
            Mode = draft.Mode,
            Alignment = advanced.Alignment,
            Reduction = advanced.Reduction,
            AutomaticReduction = advanced.AutomaticReduction,
            NormalizeExposure = draft.NormalizeExposure,
            RepairHotPixels = draft.RepairHotPixels,
            AutoCrop = draft.AutoCrop,
            SigmaLow = advanced.SigmaLow,
            SigmaHigh = advanced.SigmaHigh,
            SigmaIterations = advanced.SigmaIterations
        }.Normalize(draft.Roles.Count(pair => pair.Value == WMFrameRole.Light));
    }

    private static WMCollageDraft CopyCollageDraft(WMCollageDraft draft) =>
        draft with { OrderedMediaIds = draft.OrderedMediaIds.ToArray() };

    private void UpdateCurrent(Func<WMWorkspaceState, WMWorkspaceState> update)
    {
        long currentEpoch;
        lock (gate) currentEpoch = epoch;
        TryUpdate(currentEpoch, null, update);
    }

    private IReadOnlyList<WMWorkspaceMedia> ProjectMedia(WMWorkspaceSession current) =>
        WMWorkspaceProjection.Media(current, useOriginalArtifacts: watermarkOnly);

    private WMWorkspaceState ProjectCurrentPhoto(WMWorkspaceState value, WMWorkspaceSession current, WMColorRecipe? pendingColor = null)
    {
        var mediaId = current.CurrentMediaId;
        var recipe = pendingColor ?? GetWorkspaceColorRecipe(current, mediaId);
        return value with
        {
            CurrentMediaId = mediaId,
            TemplateId = GetEffectiveTemplateId(current, mediaId),
            TemplateEdit = GetEffectiveTemplateEdit(current, mediaId),
            ColorRecipe = CloneRecipe(recipe),
            ColorGradeTool = UseColorDraft(value.ColorGradeTool, recipe),
            CropTool = CreateCropToolState(current, mediaId),
            TemplateLayout = null,
            IsComparingOriginal = false
        };
    }

    private WMWorkspaceState ProjectCommittedPhotos(WMWorkspaceState value, WMWorkspaceSession current) =>
        ProjectCurrentPhoto(value, current) with
        {
            Media = ProjectMedia(current),
            HasTransientEdits = false,
            TransientEditMode = null,
            Activity = current.Mode != WMWorkspaceMode.TemplateDesign && current.Media.Count > 0
                ? WMWorkspaceActivity.Previewing : value.Activity
        };

    private void ApplySessionToStateLocked()
    {
        var currentMediaId = session!.CurrentMediaId;
        state = state with
        {
            Mode = session.Mode,
            ReturnPath = session.ReturnPath,
            Media = ProjectMedia(session),
            TemplateId = GetEffectiveTemplateId(session, currentMediaId),
            TemplateEdit = GetEffectiveTemplateEdit(session, currentMediaId),
            ColorRecipe = CloneRecipe(GetWorkspaceColorRecipe(session, currentMediaId)),
            ColorGradeTool = UseColorDraft(state.ColorGradeTool, GetWorkspaceColorRecipe(session, currentMediaId)),
            MultiFrameTool = RestoreMultiFrameTool(state.MultiFrameTool, session),
            CollageTool = state.CollageTool with
            {
                Draft = NormalizeCollageDraft(session.CollageConfiguration, session.Media)
            },
            CropTool = CreateCropToolState(session, currentMediaId),
            CurrentMediaId = currentMediaId,
            CanUndo = !watermarkOnly && session.HistoryCursor > 0,
            CanRedo = !watermarkOnly && session.HistoryCursor < session.Transactions.Count,
            History = watermarkOnly ? [] : WMWorkspaceProjection.History(session),
            HistoryCursor = watermarkOnly ? 0 : session.HistoryCursor,
            HasTransientEdits = false,
            TransientEditMode = null,
            IsComparingOriginal = false
        };
    }

    private void Fail(long requiredEpoch, long? requiredIntent, Exception exception) =>
        TryUpdate(requiredEpoch, requiredIntent, value => value with
        {
            Activity = WMWorkspaceActivity.Failed,
            Message = "处理失败",
            ErrorMessage = exception.Message,
            CanCancel = false
        });

    private bool IsCurrent(long requiredEpoch)
    {
        lock (gate) return IsCurrentLocked(requiredEpoch);
    }

    private bool IsCurrent(long requiredEpoch, long requiredIntent)
    {
        lock (gate) return IsCurrentLocked(requiredEpoch, requiredIntent);
    }

    private bool IsCurrent(long requiredEpoch, long requiredIntent, long requiredVersion)
    {
        lock (gate) return IsCurrentLocked(requiredEpoch, requiredIntent, requiredVersion);
    }

    private bool IsCurrentLocked(
        long requiredEpoch,
        long? requiredIntent = null,
        long? requiredVersion = null) =>
        !closed
        && epoch == requiredEpoch
        && (!requiredIntent.HasValue || intentRevision == requiredIntent.Value)
        && (!requiredVersion.HasValue || state.PreviewVersion == requiredVersion.Value);

    private static WMWorkspaceSession NextRevision(WMWorkspaceSession value) =>
        value with { Revision = checked(value.Revision + 1) };

    private static WMColorRecipe NormalizeRecipe(WMColorRecipe recipe)
    {
        // Grade is authoritative in the workspace. Deserialized v5 recipes can
        // contain a stale compatibility copy in UserAdjustments.
        var normalized = CloneRecipe(recipe)!;
        normalized.UserAdjustments = normalized.Grade;
        normalized.Normalize();
        return normalized;
    }

    private static WMColorRecipe? CloneRecipe(WMColorRecipe? recipe) => recipe is null
        ? null
        : WMColorRecipeSnapshot.Copy(recipe)!;

    internal static string? GetEffectiveTemplateId(WMWorkspaceSession value, string? mediaId)
    {
        if (string.IsNullOrWhiteSpace(mediaId)) return value.TemplateId;
        if (value.WatermarksByMediaId?.TryGetValue(mediaId, out var watermark) == true)
            return watermark?.TemplateId;
        return value.TemplateIdsByMediaId.TryGetValue(mediaId, out var templateId) ? templateId : value.TemplateId;
    }

    private static WMWorkspaceTemplateEdit? GetEffectiveTemplateEdit(
        WMWorkspaceSession value,
        string? mediaId)
    {
        var templateId = GetEffectiveTemplateId(value, mediaId);
        if (string.IsNullOrWhiteSpace(templateId) || string.IsNullOrWhiteSpace(mediaId))
            return templateId is null ? null : new WMWorkspaceTemplateEdit(templateId, null);
        var media = value.Media.FirstOrDefault(item => item.Id == mediaId)
                    ?? Catalog(value).FirstOrDefault(item => item.Id == mediaId);
        var selection = media is null ? null : GetEffectiveTemplateSelection(value, media);
        return new WMWorkspaceTemplateEdit(
            templateId, selection?.CanvasJson,
            WMTemplateSnapshotService.ResolveDefaultPrimaryPath(value, selection?.DefaultPrimaryResource))
        {
            LibraryFolder = selection?.LibraryFolder
        };
    }

    private static WMColorRecipe? GetEffectiveColorRecipe(WMWorkspaceSession value, string? mediaId)
    {
        if (!string.IsNullOrWhiteSpace(mediaId)
            && value.ColorRecipesByMediaId.TryGetValue(mediaId, out var recipe))
            return recipe;
        return value.ColorRecipe;
    }

    private WMColorRecipe? GetWorkspaceColorRecipe(WMWorkspaceSession value, string? mediaId) =>
        watermarkOnly ? null : GetEffectiveColorRecipe(value, mediaId);

    private static WMCropSettings GetEffectiveCropSettings(
        WMWorkspaceSession value,
        string? mediaId) =>
        !string.IsNullOrWhiteSpace(mediaId)
        && value.CropSettingsByMediaId.TryGetValue(mediaId, out var settings)
            ? settings
            : WMCropSettings.Identity;

    private WMCropToolState CreateCropToolState(
        WMWorkspaceSession value,
        string? mediaId)
    {
        var settings = watermarkOnly ? WMCropSettings.Identity : GetEffectiveCropSettings(value, mediaId);
        return new WMCropToolState(settings, settings, false);
    }

    private static IReadOnlyList<string> ResolveTargetMediaIds(
        WMWorkspaceSession value,
        WMApplyScope scope)
    {
        if (scope == WMApplyScope.Current)
            return string.IsNullOrWhiteSpace(value.CurrentMediaId) ? [] : [value.CurrentMediaId];
        var available = value.Media.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var selected = value.SelectedMediaIds.Where(available.Contains).Distinct(StringComparer.Ordinal).ToArray();
        if (selected.Length > 0) return selected;
        if (!value.HasExplicitMediaSelection)
        {
            selected = value.Media.Where(item => item.IsSelected).Select(item => item.Id).ToArray();
            if (selected.Length > 0) return selected;
        }
        return string.IsNullOrWhiteSpace(value.CurrentMediaId) ? [] : [value.CurrentMediaId];
    }

    private static WMWorkspaceSession CreateColorPreviewSession(
        WMWorkspaceSession value,
        WMColorRecipe recipe,
        WMApplyScope scope)
    {
        var targetIds = ResolveTargetMediaIds(value, scope);
        if (targetIds.Count == 0) return value with { ColorRecipe = CloneRecipe(recipe) };
        var overrides = value.ColorRecipesByMediaId.ToDictionary(
            pair => pair.Key,
            pair => CloneRecipe(pair.Value),
            StringComparer.Ordinal);
        foreach (var mediaId in targetIds) overrides[mediaId] = CloneRecipe(recipe);
        return value with { ColorRecipesByMediaId = overrides };
    }

    private static WMWorkspaceSession AppendTransaction<TSettings>(
        WMWorkspaceSession value,
        string label,
        WMImageOperationKind kind,
        IReadOnlyList<string> mediaIds,
        TSettings settings,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<TSettings> typeInfo)
    {
        var targetIds = mediaIds.ToHashSet(StringComparer.Ordinal);
        var inputArtifactIds = value.Media
            .Where(item => targetIds.Contains(item.Id))
            .Select(item => ResolveArtifact(value, item).Id)
            .ToArray();
        var operation = WMImageOperation.Create(
            kind,
            inputArtifactIds,
            inputArtifactIds.Select(_ => Guid.NewGuid().ToString("N")),
            settings,
            typeInfo);
        var cursor = Math.Clamp(value.HistoryCursor, 0, value.Transactions.Count);
        var transactions = value.Transactions.Take(cursor).Append(new WMWorkspaceTransaction
        {
            Id = Guid.NewGuid().ToString("N"),
            Label = label,
            Assignments = [new WMWorkspaceOperationAssignment(mediaIds, [operation])],
            AddedMediaIds = [],
            RemovedMediaIds = [],
            CreatedAtUtc = DateTime.UtcNow
        }).ToArray();
        var baselineOperations = GetBaselineOperations(value);
        return value with
        {
            Transactions = transactions,
            HistoryCursor = transactions.Length,
            Operations = baselineOperations.Concat(transactions.SelectMany(item => item.EffectiveOperations)).ToArray()
        };
    }

    private static WMWorkspaceSession AppendStructuralTransaction(
        WMWorkspaceSession value,
        string label,
        IReadOnlyList<WMWorkspaceOperationAssignment> assignments,
        IReadOnlyList<string> addedMediaIds,
        IReadOnlyList<string> removedMediaIds)
    {
        var cursor = Math.Clamp(value.HistoryCursor, 0, value.Transactions.Count);
        var transactions = value.Transactions.Take(cursor).Append(new WMWorkspaceTransaction
        {
            Id = Guid.NewGuid().ToString("N"),
            Label = label,
            Assignments = assignments,
            AddedMediaIds = addedMediaIds,
            RemovedMediaIds = removedMediaIds,
            CreatedAtUtc = DateTime.UtcNow
        }).ToArray();
        return value with
        {
            Transactions = transactions,
            HistoryCursor = transactions.Length,
            Operations = GetBaselineOperations(value)
                .Concat(transactions.SelectMany(item => item.EffectiveOperations))
                .ToArray()
        };
    }

    internal static WMWorkspaceSession MaterializeAtCursor(WMWorkspaceSession value, int requestedCursor)
    {
        var cursor = Math.Clamp(requestedCursor, 0, value.Transactions.Count);
        var catalog = Catalog(value);
        var mediaByArtifact = catalog.ToDictionary(
            item => item.Artifact.Id,
            item => item.Id,
            StringComparer.Ordinal);
        var currentArtifacts = catalog.ToDictionary(
            item => item.Id,
            item => item.Artifact.Id,
            StringComparer.Ordinal);
        var addedByHistory = value.Transactions
            .SelectMany(item => item.AddedMediaIds)
            .ToHashSet(StringComparer.Ordinal);
        var activeMediaIds = value.ActiveMediaIds.ToHashSet(StringComparer.Ordinal);
        if (value.WatermarksByMediaId is null)
        {
            activeMediaIds = catalog.Select(item => item.Id)
                .Where(id => !addedByHistory.Contains(id))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var transaction in value.Transactions.Take(cursor))
            {
                activeMediaIds.UnionWith(transaction.AddedMediaIds);
                activeMediaIds.ExceptWith(transaction.RemovedMediaIds);
            }
        }
        var templateOverrides = new Dictionary<string, string?>(StringComparer.Ordinal);
        var colorOverrides = new Dictionary<string, WMColorRecipe?>(StringComparer.Ordinal);
        var cropOverrides = new Dictionary<string, WMCropSettings>(StringComparer.Ordinal);
        var operationTargets = value.Transactions.Take(cursor)
            .SelectMany(transaction => transaction.Assignments)
            .SelectMany(assignment => assignment.Operations.Select(operation =>
                new KeyValuePair<string, IReadOnlyList<string>>(operation.Id, assignment.MediaIds)))
            .GroupBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group.SelectMany(pair => pair.Value)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray(),
                StringComparer.Ordinal);
        var operations = GetBaselineOperations(value)
            .Concat(value.Transactions.Take(cursor).SelectMany(item => item.EffectiveOperations))
            .ToArray();
        foreach (var operation in operations)
        {
            var targetMediaIds = operationTargets.TryGetValue(operation.Id, out var assigned)
                ? assigned
                : operation.InputArtifactIds
                    .Where(mediaByArtifact.ContainsKey)
                    .Select(artifactId => mediaByArtifact[artifactId])
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
            if (operation.Kind == WMImageOperationKind.Template)
            {
                WMWorkspaceTemplateSelection? selection;
                try
                {
                    selection = System.Text.Json.JsonSerializer
                        .Deserialize(operation.ParametersJson, WMWorkspaceOperationJsonContext.Default.WMWorkspaceTemplateSelection);
                }
                catch (System.Text.Json.JsonException)
                {
                    continue;
                }
                foreach (var mediaId in targetMediaIds)
                    templateOverrides[mediaId] = selection?.TemplateId;
            }
            else if (operation.Kind == WMImageOperationKind.ColorGrade)
            {
                WMColorRecipe? recipe;
                try
                {
                    recipe = System.Text.Json.JsonSerializer.Deserialize(operation.ParametersJson, WMImageJsonContext.Default.WMColorRecipe);
                }
                catch (System.Text.Json.JsonException)
                {
                    continue;
                }
                foreach (var mediaId in targetMediaIds)
                    colorOverrides[mediaId] = CloneRecipe(recipe);
            }
            else if (operation.Kind == WMImageOperationKind.Crop)
            {
                WMCropSettings? crop;
                try
                {
                    crop = System.Text.Json.JsonSerializer.Deserialize(operation.ParametersJson, WMImageJsonContext.Default.WMCropSettings);
                }
                catch (System.Text.Json.JsonException)
                {
                    continue;
                }
                if (crop is null) continue;
                foreach (var mediaId in targetMediaIds)
                    cropOverrides[mediaId] = crop;
            }
            else if (operation.Kind == WMImageOperationKind.MultiFrameStack)
            {
                WMWorkspaceMultiFrameSelection? selection;
                try
                {
                    selection = System.Text.Json.JsonSerializer
                        .Deserialize(operation.ParametersJson, WMWorkspaceOperationJsonContext.Default.WMWorkspaceMultiFrameSelection);
                }
                catch (System.Text.Json.JsonException)
                {
                    continue;
                }
                var outputId = operation.OutputArtifactIds.FirstOrDefault();
                if (selection is null
                    || string.IsNullOrWhiteSpace(outputId)
                    || !value.Artifacts.Any(item => item.Id == outputId)) continue;
                if (selection.UseOriginalFrames)
                    RestoreOtherStackFrames(catalog, value.Artifacts, currentArtifacts, selection.TargetMediaId);
                currentArtifacts[selection.TargetMediaId] = outputId;
                mediaByArtifact[outputId] = selection.TargetMediaId;
            }
        }
        var activeSet = activeMediaIds.ToHashSet(StringComparer.Ordinal);
        var activeMedia = catalog.Where(item => activeSet.Contains(item.Id)).ToArray();
        var selectedMediaIds = value.HasExplicitMediaSelection
            ? value.SelectedMediaIds
            : value.Media.Where(item => item.IsSelected).Select(item => item.Id);
        var selected = selectedMediaIds.Where(activeSet.Contains).Distinct(StringComparer.Ordinal).ToArray();
        var currentMediaId = activeSet.Contains(value.CurrentMediaId ?? string.Empty)
            ? value.CurrentMediaId
            : activeMedia.FirstOrDefault()?.Id;
        return value with
        {
            HistoryCursor = cursor,
            Operations = operations,
            MediaCatalog = catalog,
            ActiveMediaIds = catalog.Where(item => activeSet.Contains(item.Id)).Select(item => item.Id).ToArray(),
            Media = activeMedia,
            SelectedMediaIds = selected,
            CurrentMediaId = currentMediaId,
            TemplateIdsByMediaId = templateOverrides,
            ColorRecipesByMediaId = colorOverrides,
            CropSettingsByMediaId = cropOverrides,
            CurrentArtifactIdsByMediaId = currentArtifacts
        };
    }

    private static IReadOnlyList<WMImageOperation> GetBaselineOperations(WMWorkspaceSession value)
    {
        if (value.Transactions.Count == 0) return value.Operations;
        var transactionOperationIds = value.Transactions
            .SelectMany(item => item.EffectiveOperations)
            .Select(item => item.Id)
            .ToHashSet(StringComparer.Ordinal);
        return value.Operations.Where(item => !transactionOperationIds.Contains(item.Id)).ToArray();
    }

    internal static WMWorkspaceTemplateSelection? GetEffectiveTemplateSelection(
        WMWorkspaceSession value,
        WMWorkspaceMedia media)
    {
        if (value.WatermarksByMediaId?.TryGetValue(media.Id, out var selection) == true)
            return selection;
        var operation = GetEffectiveLegacyTemplateOperation(value, media);
        if (operation is null) return null;
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize(
                operation.ParametersJson, WMWorkspaceOperationJsonContext.Default.WMWorkspaceTemplateSelection);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    internal static WMImageOperation? GetEffectiveLegacyTemplateOperation(WMWorkspaceSession value, WMWorkspaceMedia media)
    {
        if (!value.Operations.Any(operation => operation.Kind == WMImageOperationKind.Template)) return null;
        var targets = value.Transactions.Take(value.HistoryCursor)
            .SelectMany(transaction => transaction.Assignments)
            .SelectMany(assignment => assignment.Operations
                .Where(operation => operation.Kind == WMImageOperationKind.Template)
                .SelectMany(operation => assignment.MediaIds.Select(id => (operation.Id, MediaId: id))))
            .ToLookup(target => target.Id, target => target.MediaId, StringComparer.Ordinal);
        HashSet<string>? relatedArtifactIds = null;
        return value.Operations.LastOrDefault(operation => operation.Kind == WMImageOperationKind.Template
            && (targets.Contains(operation.Id)
                ? targets[operation.Id].Contains(media.Id, StringComparer.Ordinal)
                : operation.InputArtifactIds.Any((relatedArtifactIds ??= GetRelatedArtifactIds(value, media)).Contains)));
    }

    private static HashSet<string> GetRelatedArtifactIds(
        WMWorkspaceSession value,
        WMWorkspaceMedia media)
    {
        var currentArtifactId = ResolveArtifact(value, media).Id;
        var related = new HashSet<string>(StringComparer.Ordinal) { media.Artifact.Id };
        if (currentArtifactId == media.Artifact.Id) return related;
        var artifactsById = value.Artifacts
            .Concat(Catalog(value).Select(item => item.Artifact))
            .GroupBy(item => item.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.Ordinal);
        var pending = new Stack<string>();
        pending.Push(currentArtifactId);
        while (pending.Count > 0)
        {
            var artifactId = pending.Pop();
            if (!related.Add(artifactId) || !artifactsById.TryGetValue(artifactId, out var artifact)) continue;
            foreach (var parentId in artifact.ParentArtifactIds) pending.Push(parentId);
        }
        return related;
    }

    private static string ResolveSessionDirectory(WMImageArtifact artifact)
    {
        var path = artifact.PreviewPath ?? artifact.FilePath;
        var containingDirectory = Directory.GetParent(path)
                                  ?? throw new InvalidOperationException("素材路径没有有效目录。");
        return containingDirectory.Parent?.FullName ?? containingDirectory.FullName;
    }

    private static string PreviewOwnerFor(long blobVersion) => $"{PreviewOwner}:{blobVersion}";

    private static string MimeFromPath(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg"
    };

    private WMImageArtifact GetWorkspaceArtifact(WMWorkspaceSession value, WMWorkspaceMedia media) =>
        watermarkOnly ? media.Artifact : ResolveArtifact(value, media);

    private static WMImageArtifact ResolveArtifact(
        WMWorkspaceSession value,
        WMWorkspaceMedia media)
    {
        if (value.CurrentArtifactIdsByMediaId.TryGetValue(media.Id, out var artifactId))
        {
            var artifact = value.Artifacts.FirstOrDefault(item =>
                string.Equals(item.Id, artifactId, StringComparison.Ordinal));
            if (artifact is not null) return artifact;
        }
        return media.Artifact;
    }

    private async Task RecordTraceAsync(
        string sessionId,
        string? fingerprint,
        string? jobId,
        string eventName,
        bool cacheHit,
        bool canceled,
        string? errorCode)
    {
        if (traceStore is null) return;
        var metrics = performanceCounters?.Snapshot()
                      ?? new WMWorkspaceMetricSnapshot(
                          new Dictionary<WMWorkspaceMetricStage, int>(),
                          new Dictionary<WMWorkspaceMetricStage, double>());
        try { await traceStore.RecordAsync(new WMWorkspaceTraceEvent(
            DateTime.UtcNow,
            WMWorkspaceTraceStore.SessionKey(sessionId),
            fingerprint,
            jobId,
            eventName,
            metrics.Calls,
            metrics.DurationMilliseconds,
            Environment.WorkingSet,
            cacheHit,
            canceled,
            errorCode)).ConfigureAwait(false); }
        catch (Exception ex)
        {
            await RecordLogSafeAsync(WMDiagnosticLogLevel.Warning, "workspace-trace-write-failed",
                ex.Message, sessionId, ex).ConfigureAwait(false);
        }
    }

    private async Task RecordLogSafeAsync(
        WMDiagnosticLogLevel level,
        string eventName,
        string? message,
        string? sessionId,
        Exception? exception = null,
        IReadOnlyDictionary<string, string>? properties = null,
        bool waitForCompletion = false)
    {
        if (traceStore is null) return;
        try
        {
            var write = traceStore.RecordLogAsync(new WMDiagnosticLogEvent(
                DateTime.UtcNow,
                level,
                "Workspace.Controller",
                eventName,
                message,
                exception?.GetType().FullName,
                exception is null ? null : $"0x{exception.HResult:X8}",
                string.IsNullOrWhiteSpace(sessionId)
                    ? null
                    : WMWorkspaceTraceStore.SessionKey(sessionId),
                properties,
                exception?.StackTrace));
            TrackOwned(write);
            if (waitForCompletion || level >= WMDiagnosticLogLevel.Error)
                await write.ConfigureAwait(false);
            else
                WMDiagnosticLoggerProvider.Observe(write);
        }
        catch
        {
            // Diagnostics must never change editing, recovery, or export behavior.
        }
    }

    private long CurrentRevision()
    {
        lock (gate) return session?.Revision ?? 0;
    }

    private static IReadOnlyList<WMWorkspaceMedia> Catalog(WMWorkspaceSession value) =>
        value.MediaCatalog.Count > 0 ? value.MediaCatalog : value.Media;

    private sealed record CommandContext(
        long Epoch,
        WMWorkspaceSession Session,
        CancellationToken Token);

    private sealed record ColorBasePreview(string Fingerprint, string Url, WMWorkspacePreview? Artifact = null);
}
