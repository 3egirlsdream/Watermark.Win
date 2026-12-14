using Avalonia.Media;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Export;

public abstract class WorkspaceMobileExportAdapterBase : IMobileExportAdapter
{
    private readonly IMobileBatchExportSink? batchSink;
    private readonly MobileExportPreferencesStore preferences;
    private readonly SemaphoreSlim gate = new(1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Func<WMWorkspaceMedia, IImage?>? thumbnail;
    private CancellationTokenSource? activeExport;
    private long? generation;
    private string? directory;
    private bool ownsBatchDirectory;
    private bool disposed;
    private IReadOnlyList<WMExportItemResult> results = [];
    private readonly bool canPng16, canTiff16;

    protected WorkspaceMobileExportAdapterBase(WMNativeWorkspaceHost host, IWMExportSink exportSink,
        MobileExportPreferencesStore preferences, Func<WMWorkspaceMedia, IImage?>? thumbnail = null)
    {
        Host = host;
        this.preferences = preferences;
        this.thumbnail = thumbnail;
        batchSink = exportSink as IMobileBatchExportSink;
        canPng16 = host.Capabilities.Probe(WMImagingFeature.Png16).IsAvailable;
        canTiff16 = host.Capabilities.Probe(WMImagingFeature.Tiff16).IsAvailable;
        Host.Controller.Changed += OnControllerChanged;
    }

    protected WMNativeWorkspaceHost Host { get; }
    protected WMWorkspaceState State => Host.Controller.State;
    protected abstract MobileExportScenarioKind Kind { get; }
    protected abstract string Badge { get; }
    protected abstract string Title { get; }
    protected virtual string ActionVerb => Title;
    protected virtual string Subtitle => "";
    protected virtual string? ScenarioHint => null;
    protected virtual string? UnappliedMessage => State.HasTransientEdits ? "当前调整尚未应用，请应用后再导出。" : null;
    protected virtual string? EffectFilterLabel => null;
    protected virtual bool SupportsBatchSelection => true;
    protected virtual WMExportFormat RecommendedFormat => WMExportFormat.Jpeg8;
    protected bool CanPng16 => canPng16;
    protected bool ExportIsActive => activeExport is not null;
    private MobileExportCapabilities Capabilities => new(canPng16, canTiff16, SupportsBatchSelection,
        EffectFilterLabel is not null, EffectFilterLabel ?? "仅已加效果", RecommendedFormat);

    public MobileExportSnapshot Snapshot
    {
        get
        {
            var state = State;
            var busy = ExportIsActive || state.ExportTool.IsBusy;
            var job = state.ActiveJob;
            var isReporting = busy && job.Status == WMWorkspaceJobStatus.Running &&
                job.Kind is WMWorkspaceJobKind.Export or WMWorkspaceJobKind.MultiFrame;
            var pending = UnappliedMessage;
            return new(Kind, Badge, Title, Subtitle, ActionVerb, state.ExportTool.Draft, Capabilities, BuildItems(state), results,
                busy, isReporting ? Math.Clamp(job.Progress / 100d, 0, 1) : 0,
                isReporting ? job.Message : busy ? "正在准备导出…" : "",
                pending is not null, pending, directory, ScenarioHint);
        }
    }

    public event Action? Changed;
    protected void NotifyChanged() { if (!disposed) Changed?.Invoke(); }
    private void OnControllerChanged(WMWorkspaceState _) => NotifyChanged();

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (generation.HasValue) { EnsureSession(); ct.ThrowIfCancellationRequested(); return; }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token);
        await gate.WaitAsync(linked.Token);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (generation.HasValue) { EnsureSession(); return; }
            if (State.SessionId is null) await OpenWorkspaceAsync(linked.Token);
            var state = State;
            if (state.SessionId is null || state.Recovery is not null)
                throw new InvalidOperationException("无法打开导出工作台。");
            MobileExportPreferencesRecord saved;
            try { saved = await preferences.ReadAsync(linked.Token); }
            catch (System.Text.Json.JsonException) { saved = new("", 92, "default", 4096, "PlatformDefault"); }
            if (State.SessionGeneration != state.SessionGeneration) throw new InvalidOperationException("导出工作台已切换。");
            await Host.Controller.UpdateExportDraftAsync(MobileExportPreferencesStore.Apply(saved, Capabilities), linked.Token);
            generation = state.SessionGeneration;
            NotifyChanged();
        }
        finally { gate.Release(); }
    }

    protected virtual Task OpenWorkspaceAsync(CancellationToken ct) =>
        throw new InvalidOperationException("请先打开工坊工作台。");

    private void EnsureSession()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var state = State;
        if (state.SessionId is null || state.SessionGeneration != generation || state.Recovery is not null)
            throw new InvalidOperationException("导出工作台已切换，请重新打开导出。");
    }

    protected virtual IReadOnlyList<MobileExportItem> BuildItems(WMWorkspaceState state) =>
        state.Media.Select(media => CreateItem(media, media.IsSelected)).ToArray();

    protected virtual bool HasEffect(WMWorkspaceMedia media) => false;

    protected MobileExportItem CreateItem(WMWorkspaceMedia media, bool selected, string? subtitle = null)
    {
        var effect = HasEffect(media);
        var detail = subtitle ?? (media.Artifact.Width > 0 ? $"{media.Artifact.Width} × {media.Artifact.Height}" : "原图");
        return new(media.Id, media.DisplayName, detail, selected, effect, thumbnail is null ? null : () => thumbnail(media));
    }

    public async Task UpdateDraftAsync(WMExportDraft draft)
    {
        await InitializeAsync();
        await MutateAsync(() =>
        {
            var supported = draft.Format switch { WMExportFormat.Png16 => canPng16, WMExportFormat.Tiff16 => canTiff16,
                WMExportFormat.Jpeg8 => true, _ => false };
            if (!supported) throw new InvalidOperationException("当前设备不支持所选格式。");
            var current = State.ExportTool.Draft;
            return SaveDraftAsync(draft with { Destination = current.Destination, DestinationDirectory = current.DestinationDirectory }, lifetime.Token);
        });
    }

    public async Task<bool> SetDestinationAsync(WMExportDestinationKind destination, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token);
        if (ExportIsActive || !await gate.WaitAsync(0, linked.Token)) return false;
        try { EnsureSession(); return await SetDestinationCoreAsync(destination, linked.Token); }
        finally { gate.Release(); }
    }

    private async Task<bool> SetDestinationCoreAsync(WMExportDestinationKind destination, CancellationToken ct)
    {
        if (destination == WMExportDestinationKind.SystemPicker)
        {
            if (batchSink is null || !await batchSink.PickBatchDirectoryAsync(ct)) return false;
            ownsBatchDirectory = true;
            ct.ThrowIfCancellationRequested();
            EnsureSession();
            directory = batchSink.ActiveBatchDirectoryDisplayName;
        }
        else
        {
            batchSink?.ClearBatchDirectory();
            ownsBatchDirectory = false;
            directory = null;
        }
        await SaveDraftAsync(State.ExportTool.Draft with { Destination = destination, DestinationDirectory = null }, ct);
        return true;
    }

    private async Task SaveDraftAsync(WMExportDraft draft, CancellationToken ct)
    {
        await Host.Controller.UpdateExportDraftAsync(draft, ct);
        await preferences.SaveDraftAsync(State.ExportTool.Draft, ct);
    }

    private async Task MutateAsync(Func<Task> action)
    {
        if (ExportIsActive || State.ExportTool.IsBusy) return;
        await gate.WaitAsync(lifetime.Token);
        try { EnsureSession(); await action(); }
        finally { gate.Release(); }
    }

    public Task ToggleItemSelectionAsync(string itemId) => MutateAsync(() => ChangeItemSelectionAsync(itemId));
    public Task SetAllItemsSelectionAsync(bool selected) => MutateAsync(() => ChangeAllItemsAsync(selected));
    public Task SelectEffectItemsOnlyAsync() => MutateAsync(() => Capabilities.SupportsEffectFilter
        ? Host.Controller.SetMediaSelectionAsync(Snapshot.Items.Where(item => item.HasEffect).Select(item => item.Id).ToArray(),
            generation!.Value, lifetime.Token)
        : Task.CompletedTask);

    protected virtual Task ChangeItemSelectionAsync(string id) => SupportsBatchSelection
        ? Host.Controller.ToggleMediaSelectionAsync(id, lifetime.Token) : Task.CompletedTask;
    protected virtual Task ChangeAllItemsAsync(bool selected) => SupportsBatchSelection
        ? Host.Controller.SetAllMediaSelectionAsync(selected, generation!.Value, lifetime.Token) : Task.CompletedTask;

    public async Task<bool> ApplyUnappliedEditsAsync()
    {
        var applied = false;
        await MutateAsync(async () =>
        {
            if (UnappliedMessage is null) { applied = true; return; }
            applied = await ApplyEditsAsync();
            NotifyChanged();
        });
        return applied;
    }

    protected virtual Task<bool> ApplyEditsAsync() => Task.FromResult(false);

    public async Task<IReadOnlyList<WMExportItemResult>> StartExportAsync(bool retryFailed, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token);
        if (!await gate.WaitAsync(0, linked.Token)) throw new InvalidOperationException("导出设置正在更新，请稍候。");
        try
        {
            EnsureSession();
            if (State.ExportTool.IsBusy) throw new InvalidOperationException("正在导出图片，请稍候。");
            var snapshot = Snapshot;
            if (snapshot.HasUnappliedEdits) throw new InvalidOperationException(snapshot.UnappliedEditsMessage);
            if (retryFailed ? snapshot.RetryableFailedIds.Count == 0 : snapshot.SelectedCount == 0)
                throw new InvalidOperationException(retryFailed ? "没有可重试的失败项。" : "请至少选择一张图片。");
            activeExport = linked;
            NotifyChanged();
            var draft = snapshot.Draft;
            if ((draft.Destination == WMExportDestinationKind.SystemPicker || draft.Format == WMExportFormat.Tiff16)
                && !ownsBatchDirectory && !await SetDestinationCoreAsync(WMExportDestinationKind.SystemPicker, linked.Token))
                return results;
            await PrepareExportAsync(linked.Token);
            linked.Token.ThrowIfCancellationRequested();
            EnsureSession();
            snapshot = Snapshot;
            var targets = retryFailed ? snapshot.RetryableFailedIds : snapshot.Items.Where(item => item.IsSelected).Select(item => item.Id).ToArray();
            if (targets.Count == 0) throw new InvalidOperationException("没有可导出的成片。");
            results = await ExportItemsAsync(targets, retryFailed, linked.Token);
            return results;
        }
        finally
        {
            activeExport = null;
            gate.Release();
            NotifyChanged();
        }
    }

    protected virtual Task PrepareExportAsync(CancellationToken ct) => Task.CompletedTask;

    protected virtual Task RunWorkspaceExportAsync(IReadOnlyList<string> targets, bool retryFailed, CancellationToken ct) =>
        retryFailed ? Host.Controller.RetryExportItemsAsync(targets, ct) : Host.Controller.StartExportAsync(targets, ct);

    protected virtual async Task<IReadOnlyList<WMExportItemResult>> ExportItemsAsync(
        IReadOnlyList<string> targets, bool retryFailed, CancellationToken ct)
    {
        try { await RunWorkspaceExportAsync(targets, retryFailed, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (State.SessionGeneration == generation && State.ActiveJob.Status == WMWorkspaceJobStatus.Canceled
                && State.ActiveJob.Kind == WMWorkspaceJobKind.Export)
                results = State.ExportTool.Results;
            throw;
        }
        EnsureSession();
        if (State.ErrorMessage is { Length: > 0 } error && State.ActiveJob.Status != WMWorkspaceJobStatus.Completed)
            throw new InvalidOperationException(error);
        return State.ExportTool.Results;
    }

    public async Task CancelExportAsync()
    {
        if (activeExport is not { } operation) return;
        var cancelWorkspaceJob = State.ActiveJob is { Status: WMWorkspaceJobStatus.Running, Kind: WMWorkspaceJobKind.Export or WMWorkspaceJobKind.MultiFrame };
        operation.Cancel();
        if (cancelWorkspaceJob) await Host.Controller.CancelActiveJobAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        Host.Controller.Changed -= OnControllerChanged;
        lifetime.Cancel();
        await gate.WaitAsync();
        try
        {
            if (ownsBatchDirectory) batchSink?.ClearBatchDirectory();
            await ReleaseWorkspaceAsync();
        }
        finally { gate.Release(); lifetime.Dispose(); }
    }

    protected virtual ValueTask ReleaseWorkspaceAsync() => ValueTask.CompletedTask;
}

public sealed class GalleryDirectMobileExportAdapter : WorkspaceMobileExportAdapterBase
{
    private sealed record TemporaryWorkspace(string Root, WMNativeWorkspaceHost Host)
    {
        public static TemporaryWorkspace Create(string cacheDir, IWMExportSink sink)
        {
            var root = Path.Combine(cacheDir, "ephemeral", "direct-export-" + Guid.NewGuid().ToString("N"));
            return new(root, new WMNativeWorkspaceHost(root, sink, watermarkOnly: true));
        }
    }

    private readonly TemporaryWorkspace workspace;
    private readonly MobilePhotoEntry[] entries;
    private readonly IMobileGalleryStorageService storage;

    public GalleryDirectMobileExportAdapter(IReadOnlyList<MobilePhotoEntry> entries, IMobileGalleryStorageService storage,
        IWMExportSink exportSink, string cacheDir, MobileExportPreferencesStore prefs)
        : this(entries, storage, exportSink, prefs, TemporaryWorkspace.Create(cacheDir, exportSink)) { }

    private GalleryDirectMobileExportAdapter(IReadOnlyList<MobilePhotoEntry> entries, IMobileGalleryStorageService storage,
        IWMExportSink exportSink, MobileExportPreferencesStore prefs, TemporaryWorkspace workspace)
        : base(workspace.Host, exportSink, prefs)
    {
        this.workspace = workspace;
        this.entries = entries.ToArray();
        this.storage = storage;
    }

    public string TemporaryWorkspaceRoot => workspace.Root;
    protected override MobileExportScenarioKind Kind => MobileExportScenarioKind.GalleryDirect;
    protected override string Badge => "图库导出";
    protected override string Title => "直接导出照片";

    protected override async Task OpenWorkspaceAsync(CancellationToken ct)
    {
        var sources = new IWMPhotoImportSource[entries.Length];
        try
        {
            await Parallel.ForEachAsync(Enumerable.Range(0, entries.Length),
                new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = ct }, async (index, token) =>
                {
                    sources[index] = await MobileGalleryImportSources.AcquireAsync(storage, entries[index], token);
                });
            var launcher = new WMWorkspaceLauncher(Host.Sessions);
            var id = await launcher.CreateFromSourcesAsync(WMWorkspaceMode.Template, sources, null, ct);
            if (!await Host.OpenAsync(id, ct)) throw new IOException("无法打开临时导出会话。");
        }
        finally { await WMNativePhotoSelection.DisposeSourcesAsync(sources.OfType<IWMPhotoImportSource>()); }
    }

    protected override async ValueTask ReleaseWorkspaceAsync()
    {
        try { await Host.DisposeAsync(); }
        finally
        {
            WMNativeWorkspaceHost.ReleaseStandaloneDatabases(workspace.Root);
            if (Directory.Exists(workspace.Root)) Directory.Delete(workspace.Root, recursive: true);
        }
    }
}

public sealed class WatermarkMobileExportAdapter(WMNativeWorkspaceHost host, IWMExportSink exportSink,
    MobileExportPreferencesStore preferences, Func<bool>? hasPendingTemplateEdits = null,
    Func<Task<bool>>? applyPendingTemplateEdits = null, Func<WMWorkspaceMedia, IImage?>? thumbnail = null)
    : WorkspaceMobileExportAdapterBase(host, exportSink, preferences, thumbnail)
{
    protected override MobileExportScenarioKind Kind => MobileExportScenarioKind.Watermark;
    protected override string Badge => "水印导出";
    protected override string Title => "导出水印照片";
    protected override string EffectFilterLabel => "仅已加水印";
    protected override string? UnappliedMessage => hasPendingTemplateEdits?.Invoke() == true
        ? "当前模板调整尚未应用，请应用后再导出。" : base.UnappliedMessage;
    protected override bool HasEffect(WMWorkspaceMedia media) => Host.Controller.GetMediaTemplateId(media.Id) is not null;
    protected override Task<bool> ApplyEditsAsync() => applyPendingTemplateEdits?.Invoke() ?? ApplyControllerEditsAsync();

    private async Task<bool> ApplyControllerEditsAsync()
    {
        if (State.TemplateEdit is not { } edit) return false;
        await Host.Controller.CommitTemplateAsync(edit, State.ApplyScope);
        return UnappliedMessage is null;
    }
}

public sealed class ColorGradeMobileExportAdapter(WMNativeWorkspaceHost host, IWMExportSink exportSink,
    MobileExportPreferencesStore preferences, Func<Task<bool>>? applyPendingGrade = null,
    Func<WMWorkspaceMedia, IImage?>? thumbnail = null)
    : WorkspaceMobileExportAdapterBase(host, exportSink, preferences, thumbnail)
{
    protected override MobileExportScenarioKind Kind => MobileExportScenarioKind.ColorGrade;
    protected override string Badge => "调色导出";
    protected override string Title => "导出调色照片";
    protected override string EffectFilterLabel => "仅已调色";
    protected override bool HasEffect(WMWorkspaceMedia media) => Host.Controller.HasAppliedColorGrade(media.Id);
    protected override Task<bool> ApplyEditsAsync() => applyPendingGrade?.Invoke() ?? ApplyControllerEditsAsync();

    private async Task<bool> ApplyControllerEditsAsync()
    {
        await Host.Controller.CommitColorDraftAsync(State.ApplyScope);
        return UnappliedMessage is null;
    }

    protected override Task RunWorkspaceExportAsync(IReadOnlyList<string> targets, bool retryFailed, CancellationToken ct) =>
        retryFailed ? Host.Controller.RetryExportItemsAsync(targets, ct, preferHighPrecisionColor: true)
            : Host.Controller.StartExportAsync(targets, ct, preferHighPrecisionColor: true);
}

public sealed class CollageMobileExportAdapter : WorkspaceMobileExportAdapterBase
{
    private readonly Func<WMCanvas>? canvas;
    private readonly string? mediaId;
    private readonly Func<Task<bool>>? applyPendingEdits;

    public CollageMobileExportAdapter(WMNativeWorkspaceHost host, IWMExportSink exportSink,
        MobileExportPreferencesStore preferences, Func<WMCanvas> canvas)
        : base(host, exportSink, preferences) => this.canvas = canvas;

    public CollageMobileExportAdapter(WMNativeWorkspaceHost host, IWMExportSink exportSink,
        MobileExportPreferencesStore preferences, string derivedMediaId, Func<Task<bool>>? applyPendingEdits = null)
        : base(host, exportSink, preferences)
    {
        mediaId = derivedMediaId;
        this.applyPendingEdits = applyPendingEdits;
    }

    protected override MobileExportScenarioKind Kind => MobileExportScenarioKind.Collage;
    protected override string Badge => "拼图导出";
    protected override string Title => "导出拼图";
    protected override bool SupportsBatchSelection => false;
    protected override string? UnappliedMessage => canvas is null ? base.UnappliedMessage : null;
    protected override Task<bool> ApplyEditsAsync() => applyPendingEdits?.Invoke() ?? base.ApplyEditsAsync();

    protected override IReadOnlyList<MobileExportItem> BuildItems(WMWorkspaceState state)
    {
        if (canvas?.Invoke() is { } poster)
            return [new(poster.ID, poster.Name, WMCollageTemplate.AspectLabel(poster.CanvasSizing), true, true)];
        var media = state.Media.FirstOrDefault(item => item.Id == mediaId);
        return media is null ? [] : [CreateItem(media, true, "线性长图")];
    }

    protected override async Task<IReadOnlyList<WMExportItemResult>> ExportItemsAsync(
        IReadOnlyList<string> targets, bool retryFailed, CancellationToken ct)
    {
        if (canvas?.Invoke() is { } poster)
            return [await Host.Controller.ExportCollageAsync(poster, State.ExportTool.Draft, ct)];
        return await base.ExportItemsAsync(targets, retryFailed, ct);
    }
}

public sealed class StarTrailMobileExportAdapter(WMNativeWorkspaceHost host, IWMExportSink exportSink,
    MobileExportPreferencesStore preferences, Func<CancellationToken, Task>? commitMaster = null)
    : WorkspaceMobileExportAdapterBase(host, exportSink, preferences)
{
    protected override MobileExportScenarioKind Kind => MobileExportScenarioKind.StarTrail;
    protected override string Badge => "星轨导出";
    protected override string Title => "导出合成照片";
    protected override bool SupportsBatchSelection => false;
    protected override string? UnappliedMessage => State.TransientEditMode == WMWorkspaceMode.MultiFrame ? null : base.UnappliedMessage;
    protected override WMExportFormat RecommendedFormat => CanPng16 ? WMExportFormat.Png16 : WMExportFormat.Jpeg8;
    protected override string? ScenarioHint => State.MultiFrameTool.Capability?.IsAvailable == true
        ? "导出会复用与当前合成设置匹配的全分辨率母版。" : "请先选择亮场帧并确认当前设备支持多帧合成。";

    protected override IReadOnlyList<MobileExportItem> BuildItems(WMWorkspaceState state)
    {
        if (state.MultiFrameTool.Capability?.IsAvailable != true) return [];
        var (media, active) = Host.Controller.GetGalleryStarTrailExportMedia(allowOtherStackModes: true);
        return media is null ? [] : [CreateItem(media, true, active ? "16-bit 全分辨率母版" : "将在导出前生成全分辨率母版")];
    }

    protected override async Task PrepareExportAsync(CancellationToken ct)
    {
        if (Host.Controller.GetGalleryStarTrailMasterId(allowOtherStackModes: true) is not null) return;
        if (commitMaster is not null) await commitMaster(ct);
        else await Host.Controller.ExecuteMultiFrameAsync(useOriginalFrames: true, cancellationToken: ct);
        if (Host.Controller.GetGalleryStarTrailMasterId(allowOtherStackModes: true) is null)
            throw new InvalidOperationException(State.ErrorMessage ?? "全分辨率合成未完成。");
    }

    protected override Task RunWorkspaceExportAsync(IReadOnlyList<string> targets, bool retryFailed, CancellationToken ct) =>
        Host.Controller.ExportGalleryStarTrailMasterAsync(targets.Single(), retryFailed, ct, allowOtherStackModes: true);
}
