using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Export;

/// <summary>
/// Base adapter that reuses the canonical <see cref="WMWorkspaceController"/> export pipeline
/// (fingerprinted <see cref="WMFullResolutionRenderService"/> + <see cref="WMLocalExportSink"/>)
/// so Watermark, StarTrail, and ColorGrade never duplicate decoding, replay, or encoding work.
/// </summary>
public abstract class WorkspaceDesktopExportAdapterBase : IDesktopExportAdapter
{
    private readonly WMNativeWorkspaceHost host;
    private readonly IWMExternalActionService external;
    private readonly Func<WMWorkspaceMedia, IImage?>? thumbnailProvider;
    private readonly Func<Task<bool>>? applyUnappliedEditsAsync;
    private readonly long expectedSessionGeneration;
    private readonly string? expectedSessionId;
    private CancellationTokenSource? activeExportCts;
    private TaskCompletionSource? activeExportCompletion;
    private bool choosingDirectory;
    private long directoryRequestVersion;
    private bool disposed;

    protected WorkspaceDesktopExportAdapterBase(
        WMNativeWorkspaceHost host,
        IWMExternalActionService external,
        Func<WMWorkspaceMedia, IImage?>? thumbnailProvider = null,
        Func<Task<bool>>? applyUnappliedEditsAsync = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.external = external ?? throw new ArgumentNullException(nameof(external));
        this.thumbnailProvider = thumbnailProvider;
        this.applyUnappliedEditsAsync = applyUnappliedEditsAsync;
        var initial = host.Controller.State;
        expectedSessionId = initial.SessionId;
        expectedSessionGeneration = initial.SessionGeneration;
        this.host.Controller.Changed += OnControllerStateChanged;
    }

    protected WMNativeWorkspaceHost Host => host;
    protected WMWorkspaceState CurrentState => host.Controller.State;
    protected bool CanApplyUnappliedEdits => applyUnappliedEditsAsync is not null;

    public DesktopExportSnapshot Snapshot => BuildSnapshot(CurrentState);
    public event Action? Changed;

    protected abstract DesktopExportSnapshot BuildSnapshot(WMWorkspaceState state);

    protected virtual Task PrepareExportAsync(CancellationToken token) => Task.CompletedTask;

    protected virtual IReadOnlyList<string> ResolveExportTargetIds(WMWorkspaceState state, bool retryFailed)
    {
        if (retryFailed)
            return state.GetRetryableExportMediaIds();
        return state.Media.Where(media => media.IsSelected).Select(media => media.Id).ToArray();
    }

    protected virtual bool IsEffectApplied(WMWorkspaceState state, WMWorkspaceMedia media) => false;

    protected virtual Task ExportItemsAsync(IReadOnlyList<string> targets, bool retryFailed, CancellationToken token) =>
        retryFailed ? host.Controller.RetryExportItemsAsync(targets, token) : host.Controller.StartExportAsync(targets, token);

    protected DesktopExportItem CreateMediaItem(WMWorkspaceState state, WMWorkspaceMedia media, string effectLabel, bool isSelected)
    {
        var hasEffect = IsEffectApplied(state, media);
        var dims = media.Artifact.Width > 0 && media.Artifact.Height > 0
            ? $"{media.Artifact.Width} × {media.Artifact.Height}"
            : "原图";
        var subtitle = hasEffect ? $"{dims} · {effectLabel}" : dims;
        return new DesktopExportItem(
            media.Id,
            media.DisplayName,
            subtitle,
            isSelected,
            hasEffect,
            thumbnailProvider is null ? null : () => thumbnailProvider(media));
    }

    protected bool CanPng16 => host.Capabilities.Probe(WMImagingFeature.Png16).IsAvailable;
    protected bool CanTiff16 => host.Capabilities.Probe(WMImagingFeature.Tiff16).IsAvailable;

    /// <summary>Converts workspace ActiveJob.Progress (0-100) into a normalized 0-1 fraction.</summary>
    protected static double ResolveExportProgress(WMWorkspaceState state) =>
        state.ActiveJob.Kind == WMWorkspaceJobKind.Export
            ? Math.Clamp(state.ActiveJob.Progress / 100d, 0d, 1d)
            : 0d;

    protected bool IsSessionCurrent(WMWorkspaceState state) =>
        !disposed && state.Recovery is null
        && state.SessionId == expectedSessionId
        && state.SessionGeneration == expectedSessionGeneration;

    protected void NotifyChanged()
    {
        if (!disposed) Changed?.Invoke();
    }

    public virtual Task UpdateDraftAsync(WMExportDraft draft)
    {
        if (disposed || !IsSessionCurrent(CurrentState)) return Task.CompletedTask;
        return host.Controller.UpdateExportDraftAsync(draft);
    }

    public virtual async Task<bool> SetDestinationAsync(WMExportDestinationKind destination)
    {
        if (disposed || !IsSessionCurrent(CurrentState)) return false;
        if (destination != WMExportDestinationKind.SystemPicker)
        {
            directoryRequestVersion++;
            await host.Controller.UpdateExportDraftAsync(CurrentState.ExportTool.Draft with
            {
                Destination = destination,
                DestinationDirectory = null
            });
            return true;
        }
        return await SelectExportDirectoryAsync();
    }

    public virtual Task ToggleItemSelectionAsync(string itemId)
    {
        if (disposed || !IsSessionCurrent(CurrentState) || CurrentState.ExportTool.IsBusy)
            return Task.CompletedTask;
        return host.Controller.ToggleMediaSelectionAsync(itemId);
    }

    public virtual Task SetAllItemsSelectionAsync(bool selected)
    {
        var state = CurrentState;
        if (disposed || !IsSessionCurrent(state) || state.ExportTool.IsBusy)
            return Task.CompletedTask;
        return host.Controller.SetAllMediaSelectionAsync(selected, state.SessionGeneration);
    }

    public virtual async Task SelectEffectItemsOnlyAsync()
    {
        var state = CurrentState;
        if (disposed || !IsSessionCurrent(state) || state.ExportTool.IsBusy)
            return;
        var effectIds = state.Media
            .Where(media => IsEffectApplied(state, media))
            .Select(media => media.Id)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var media in state.Media)
        {
            var desired = effectIds.Contains(media.Id);
            if (media.IsSelected != desired)
                await host.Controller.ToggleMediaSelectionAsync(media.Id);
        }
    }

    public virtual async Task<bool> ApplyUnappliedEditsAsync()
    {
        if (disposed || applyUnappliedEditsAsync is null) return false;
        var applied = await applyUnappliedEditsAsync();
        NotifyChanged();
        return applied;
    }

    public async Task<IReadOnlyList<WMExportItemResult>> StartExportAsync(bool retryFailed, CancellationToken cancellationToken)
    {
        var expected = CurrentState;
        if (disposed || choosingDirectory || !IsSessionCurrent(expected))
            return [];
        if (expected.ExportTool.IsBusy || activeExportCts is { IsCancellationRequested: false })
            return [];

        var previous = activeExportCompletion;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        activeExportCompletion = completion;
        activeExportCts = linked;
        try
        {
            if (previous is not null) await previous.Task;
            if (!IsSessionCurrent(CurrentState) || linked.IsCancellationRequested)
                return [];

            var snapshot = Snapshot;
            if (snapshot.HasUnappliedEdits)
                throw new InvalidOperationException(snapshot.UnappliedEditsMessage ?? "请先应用当前调整后再导出。");

            var draft = CurrentState.ExportTool.Draft;
            if ((draft.Destination == WMExportDestinationKind.SystemPicker || draft.Format == WMExportFormat.Tiff16)
                && string.IsNullOrWhiteSpace(draft.DestinationDirectory))
            {
                if (!await SelectExportDirectoryAsync(linked.Token).WaitAsync(linked.Token)) return [];
            }

            if (!IsSessionCurrent(CurrentState) || linked.IsCancellationRequested)
                return [];

            if (retryFailed && Snapshot.RetryableFailedIds.Count == 0)
                throw new InvalidOperationException("没有可重试的失败项。");
            await PrepareExportAsync(linked.Token);
            if (!IsSessionCurrent(CurrentState) || linked.IsCancellationRequested)
                return [];

            var current = CurrentState;
            var targets = ResolveExportTargetIds(current, retryFailed);
            if (targets.Count == 0)
                throw new InvalidOperationException(retryFailed ? "没有可重试的失败项。" : "请先选择至少一张要导出的图片。");

            return await ExportTargetsAsync(targets, retryFailed, linked.Token);
        }
        finally
        {
            if (ReferenceEquals(activeExportCompletion, completion))
            {
                activeExportCts = null;
                activeExportCompletion = null;
            }
            completion.SetResult();
            NotifyChanged();
        }
    }

    protected virtual async Task<IReadOnlyList<WMExportItemResult>> ExportTargetsAsync(IReadOnlyList<string> targets,
        bool retryFailed, CancellationToken token)
    {
        await ExportItemsAsync(targets, retryFailed, token);
        if (!IsSessionCurrent(CurrentState) || token.IsCancellationRequested) return [];
        if (CurrentState.ErrorMessage is { Length: > 0 } error) throw new InvalidOperationException(error);
        return retryFailed ? CurrentState.ExportTool.Results.Where(item => targets.Contains(item.MediaId)).ToArray()
            : CurrentState.ExportTool.Results;
    }

    public Task CancelExportAsync()
    {
        if (activeExportCts is { } cts)
        {
            cts.Cancel();
            return Task.CompletedTask;
        }
        if (CurrentState.ActiveJob.Kind == WMWorkspaceJobKind.Export && CurrentState.ExportTool.IsBusy)
            return host.Controller.CancelActiveJobAsync();
        return Task.CompletedTask;
    }

    public Task<bool> RevealFolderAsync(string path) => external.RevealFolderAsync(path);

    public string? ResolveContainingFolder(string? destinationHandle) => external.ResolveContainingFolder(destinationHandle);

    private async Task<bool> SelectExportDirectoryAsync(CancellationToken cancellationToken = default)
    {
        if (choosingDirectory || disposed) return false;
        choosingDirectory = true;
        var request = ++directoryRequestVersion;
        try
        {
            string? directory;
            try { directory = await external.PickFolderAsync(); }
            catch (Exception) when (cancellationToken.IsCancellationRequested || request != directoryRequestVersion || !IsSessionCurrent(CurrentState))
            {
                return false;
            }
            if (cancellationToken.IsCancellationRequested || request != directoryRequestVersion || !IsSessionCurrent(CurrentState) || string.IsNullOrWhiteSpace(directory))
                return false;
            return host.Controller.TrySetExportDirectory(directory, expectedSessionGeneration);
        }
        finally
        {
            choosingDirectory = false;
        }
    }

    private void OnControllerStateChanged(WMWorkspaceState _) => NotifyChanged();

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        host.Controller.Changed -= OnControllerStateChanged;
        directoryRequestVersion++;
        var pending = activeExportCompletion?.Task;
        activeExportCts?.Cancel();
        if (pending is not null)
            await pending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}

internal sealed class CollageDesktopExportAdapter(WMNativeWorkspaceHost host, IWMExternalActionService external, WMCanvas canvas)
    : WorkspaceDesktopExportAdapterBase(host, external)
{
    private IReadOnlyList<WMExportItemResult> results = [];
    private bool busy;
    private bool selected = true;
    protected override DesktopExportSnapshot BuildSnapshot(WMWorkspaceState state) => new(
        DesktopExportScenarioKind.Collage, "拼图", "导出拼图", canvas.Name, "导出拼图", "张拼图", state.ExportTool.Draft,
        new(CanPng16, CanTiff16, false, false), [new(canvas.ID, canvas.Name, WMCollageTemplate.AspectLabel(canvas.CanvasSizing), selected)],
        results, busy, 0, busy ? "正在导出拼图…" : "", false);

    public override Task ToggleItemSelectionAsync(string itemId) => SetAllItemsSelectionAsync(!selected);
    public override Task SetAllItemsSelectionAsync(bool value)
    {
        selected = value;
        NotifyChanged();
        return Task.CompletedTask;
    }
    protected override IReadOnlyList<string> ResolveExportTargetIds(WMWorkspaceState state, bool retryFailed) =>
        selected ? [canvas.ID] : [];
    protected override async Task<IReadOnlyList<WMExportItemResult>> ExportTargetsAsync(IReadOnlyList<string> targets,
        bool retryFailed, CancellationToken token)
    {
        busy = true;
        NotifyChanged();
        try
        {
            var result = await Host.Controller.ExportCollageAsync(canvas, CurrentState.ExportTool.Draft, token);
            results = [result];
            return results;
        }
        finally { busy = false; NotifyChanged(); }
    }
}

/// <summary>Adapter for exporting watermarked / template-rendered photos.</summary>
public sealed class WatermarkDesktopExportAdapter(
    WMNativeWorkspaceHost host,
    IWMExternalActionService external,
    Func<WMWorkspaceMedia, IImage?>? thumbnailProvider = null,
    Func<bool>? hasPendingTemplateEdits = null,
    Func<Task<bool>>? commitPendingTemplateEditsAsync = null)
    : WorkspaceDesktopExportAdapterBase(host, external, thumbnailProvider, commitPendingTemplateEditsAsync)
{
    protected override bool IsEffectApplied(WMWorkspaceState state, WMWorkspaceMedia media) =>
        Host.Controller.GetMediaTemplateId(media.Id) is not null;

    protected override DesktopExportSnapshot BuildSnapshot(WMWorkspaceState state)
    {
        var items = state.Media
            .Select(media => CreateMediaItem(state, media, "已加水印", media.IsSelected))
            .ToArray();
        var hasUnapplied = state.HasTransientEdits || (hasPendingTemplateEdits?.Invoke() == true);
        var watermarkedCount = items.Count(item => item.HasEffect);
        var hint = watermarkedCount > 0 && watermarkedCount < items.Length
            ? $"列表中有 {watermarkedCount} 张已套用模板水印，其余图片将按原图导出。"
            : null;
        return new DesktopExportSnapshot(
            Kind: DesktopExportScenarioKind.Watermark,
            ScenarioBadge: "水印成片",
            WindowTitle: "导出水印图片",
            Subtitle: "按当前模板布局与 EXIF 信息批量渲染高清成片",
            ActionVerb: "导出水印图片",
            ItemNoun: "张水印图片",
            Draft: state.ExportTool.Draft,
            Capabilities: new DesktopExportCapabilities(
                CanPng16: CanPng16,
                CanTiff16: CanTiff16,
                SupportsBatchSelection: true,
                SupportsEffectFilter: watermarkedCount > 0 && watermarkedCount < items.Length,
                EffectFilterLabel: "仅已加水印",
                RecommendedFormat: WMExportFormat.Jpeg8),
            Items: items,
            Results: state.ExportTool.Results,
            IsBusy: state.ExportTool.IsBusy,
            Progress: ResolveExportProgress(state),
            ProgressMessage: state.ActiveJob.Kind == WMWorkspaceJobKind.Export ? state.ActiveJob.Message : string.Empty,
            HasUnappliedEdits: hasUnapplied,
            UnappliedEditsMessage: hasUnapplied ? "当前画布有尚未应用的模板调整，应用后再导出可确保输出与预览一致。" : null,
            UnappliedEditsActionLabel: hasUnapplied && CanApplyUnappliedEdits ? "应用当前模板" : null,
            ScenarioHint: hint);
    }
}

/// <summary>
/// Adapter for exporting StarTrail / MultiFrame synthesized results.
/// Reuses the synthesized full-resolution 16-bit master artifact directly without re-running frame stacking.
/// </summary>
public sealed class StarTrailDesktopExportAdapter(
    WMNativeWorkspaceHost host,
    IWMExternalActionService external,
    Func<CancellationToken, Task<bool>> ensureMasterAsync,
    string stackTitle = "星轨",
    Func<WMWorkspaceMedia, IImage?>? thumbnailProvider = null)
    : WorkspaceDesktopExportAdapterBase(host, external, thumbnailProvider)
{
    private const string InvalidDraftMessage = "请返回工具选择至少两张亮场帧，并确认合成能力可用。";
    private bool preparingMaster;

    protected override async Task PrepareExportAsync(CancellationToken token)
    {
        var (media, active) = Host.Controller.GetGalleryStarTrailExportMedia();
        if (CurrentState.MultiFrameTool.Capability?.IsAvailable != true || media is null)
            throw new InvalidOperationException(InvalidDraftMessage);
        if (active) return;

        preparingMaster = true;
        try
        {
            NotifyChanged();
            var ready = await ensureMasterAsync(token);
            token.ThrowIfCancellationRequested();
            if (!ready) throw new InvalidOperationException(CurrentState.ErrorMessage ?? "全分辨率星轨合成未完成。");
        }
        finally
        {
            preparingMaster = false;
            NotifyChanged();
        }
    }

    protected override bool IsEffectApplied(WMWorkspaceState state, WMWorkspaceMedia media) => true;
    protected override Task ExportItemsAsync(IReadOnlyList<string> targets, bool retryFailed, CancellationToken token) =>
        Host.Controller.ExportGalleryStarTrailMasterAsync(targets.Single(), retryFailed, token);

    protected override IReadOnlyList<string> ResolveExportTargetIds(WMWorkspaceState state, bool retryFailed)
    {
        var id = Host.Controller.GetGalleryStarTrailMasterId();
        return id is not null && (!retryFailed || state.GetRetryableExportMediaIds().Contains(id)) ? [id] : [];
    }

    public override Task ToggleItemSelectionAsync(string itemId) => Task.CompletedTask;
    public override Task SetAllItemsSelectionAsync(bool selected) => Task.CompletedTask;

    protected override DesktopExportSnapshot BuildSnapshot(WMWorkspaceState state)
    {
        var (media, active) = state.MultiFrameTool.Capability?.IsAvailable == true
            ? Host.Controller.GetGalleryStarTrailExportMedia() : default;
        var cached = media?.Artifact.SourceOperation == WMImageOperationKind.MultiFrameStack;
        IReadOnlyList<DesktopExportItem> items = media is null
            ? []
            : [CreateMediaItem(state, media, cached ? "16-bit 全分辨率合成" : $"{stackTitle}合成", isSelected: true)];
        var stacking = preparingMaster && state.ActiveJob is { Kind: WMWorkspaceJobKind.MultiFrame, Status: WMWorkspaceJobStatus.Running };
        var progress = state.ExportTool.IsBusy ? ResolveExportProgress(state) : 0;
        var message = state.ExportTool.IsBusy ? state.ActiveJob.Message : string.Empty;
        if (preparingMaster)
        {
            progress = stacking ? state.ActiveJob.Progress / 100d : 0;
            message = stacking && !string.IsNullOrWhiteSpace(state.ActiveJob.Message)
                ? state.ActiveJob.Message : "正在合成全分辨率星轨…";
        }
        return new DesktopExportSnapshot(
            Kind: DesktopExportScenarioKind.StarTrail,
            ScenarioBadge: $"{stackTitle}合成",
            WindowTitle: $"导出{stackTitle}图片",
            Subtitle: $"基于{stackTitle}合成结果导出成片，保留暗部与星点细节",
            ActionVerb: $"导出{stackTitle}图片",
            ItemNoun: $"张{stackTitle}成片",
            Draft: state.ExportTool.Draft,
            Capabilities: new DesktopExportCapabilities(
                CanPng16: CanPng16,
                CanTiff16: CanTiff16,
                SupportsBatchSelection: false,
                SupportsEffectFilter: false,
                RecommendedFormat: CanPng16 ? WMExportFormat.Png16 : WMExportFormat.Jpeg8),
            Items: items,
            Results: active ? state.ExportTool.Results : [],
            IsBusy: preparingMaster || state.ExportTool.IsBusy,
            Progress: progress,
            ProgressMessage: message,
            HasUnappliedEdits: false,
            ScenarioHint: media is null ? InvalidDraftMessage : cached
                ? "全分辨率星轨已就绪，导出时会复用这份 16-bit 结果。"
                : "导出时会自动完成全分辨率星轨合成。建议选择 PNG 16 或 TIFF 16 保留更多细节。");
    }
}

/// <summary>Adapter for exporting color-graded photos using the shared full-resolution color pipeline.</summary>
public sealed class ColorGradeDesktopExportAdapter(
    WMNativeWorkspaceHost host,
    IWMExternalActionService external,
    Func<WMWorkspaceMedia, IImage?>? thumbnailProvider = null,
    Func<Task<bool>>? commitPendingGradeAsync = null)
    : WorkspaceDesktopExportAdapterBase(host, external, thumbnailProvider, commitPendingGradeAsync)
{
    // Export checkboxes belong to this dialog. They must not change the editing scope.
    private readonly HashSet<string> excluded = new(StringComparer.Ordinal);

    protected override bool IsEffectApplied(WMWorkspaceState state, WMWorkspaceMedia media) =>
        Host.Controller.HasAppliedColorGrade(media.Id);

    public override Task ToggleItemSelectionAsync(string itemId)
    {
        if (IsSessionCurrent(CurrentState) && !CurrentState.ExportTool.IsBusy && Host.Controller.HasAppliedColorGrade(itemId))
        {
            if (!excluded.Add(itemId)) excluded.Remove(itemId);
            NotifyChanged();
        }
        return Task.CompletedTask;
    }

    public override Task SetAllItemsSelectionAsync(bool selected)
    {
        if (IsSessionCurrent(CurrentState) && !CurrentState.ExportTool.IsBusy)
        {
            excluded.Clear();
            if (!selected) excluded.UnionWith(CurrentState.Media.Where(m => Host.Controller.HasAppliedColorGrade(m.Id)).Select(m => m.Id));
            NotifyChanged();
        }
        return Task.CompletedTask;
    }

    protected override IReadOnlyList<string> ResolveExportTargetIds(WMWorkspaceState state, bool retryFailed)
    {
        var applied = state.Media.Where(media => IsEffectApplied(state, media)).Select(media => media.Id);
        return retryFailed ? applied.Intersect(state.GetRetryableExportMediaIds()).ToArray() : applied.Except(excluded).ToArray();
    }

    protected override DesktopExportSnapshot BuildSnapshot(WMWorkspaceState state)
    {
        var items = state.Media.Where(media => IsEffectApplied(state, media))
            .Select(media => CreateMediaItem(state, media, "已调色", !excluded.Contains(media.Id))).ToArray();
        var hasUnapplied = state.CurrentMediaId is not null && (items.Length == 0 ||
            state.HasTransientEdits && state.TransientEditMode == WMWorkspaceMode.ColorGrade);
        var recipeName = string.IsNullOrWhiteSpace(state.ColorGradeTool.Draft.DisplayName)
            ? null
            : state.ColorGradeTool.Draft.DisplayName;
        var hint = recipeName is null
            ? "按已应用的调色配方与色彩配置输出成片。"
            : $"当前调色配方：{recipeName}，导出将复用全分辨率调色管线。";
        return new DesktopExportSnapshot(
            Kind: DesktopExportScenarioKind.ColorGrade,
            ScenarioBadge: "调色成片",
            WindowTitle: "导出调色图片",
            Subtitle: "按当前调色曲线、HSL 与参考风格渲染输出高清成片",
            ActionVerb: "导出调色图片",
            ItemNoun: "张调色图片",
            Draft: state.ExportTool.Draft,
            Capabilities: new DesktopExportCapabilities(
                CanPng16: CanPng16,
                CanTiff16: CanTiff16,
                SupportsBatchSelection: true,
                SupportsEffectFilter: false,
                RecommendedFormat: WMExportFormat.Jpeg8),
            Items: items,
            Results: state.ExportTool.Results,
            IsBusy: state.ExportTool.IsBusy,
            Progress: ResolveExportProgress(state),
            ProgressMessage: state.ActiveJob.Kind == WMWorkspaceJobKind.Export ? state.ActiveJob.Message : string.Empty,
            HasUnappliedEdits: hasUnapplied,
            UnappliedEditsMessage: hasUnapplied ? "当前调色参数尚未应用，请先应用后再导出成片。" : null,
            UnappliedEditsActionLabel: hasUnapplied && CanApplyUnappliedEdits ? "应用当前调色" : null,
            ScenarioHint: hint);
    }
}
