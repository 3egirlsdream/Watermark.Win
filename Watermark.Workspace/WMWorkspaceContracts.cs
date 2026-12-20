#nullable enable

using System.Text.Json;
using System.Text.Json.Serialization;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public enum WMWorkspaceMode
{
    Template,
    ColorGrade,
    MultiFrame,
    Collage,
    TemplateDesign,
    Crop
}

public enum WMWorkspaceActivity
{
    Idle,
    Loading,
    Previewing,
    PreviewReady,
    Exporting,
    Completed,
    Failed
}

public enum WMWorkspacePanelSize
{
    Collapsed,
    Half,
    Expanded
}

public enum WMMobileEditorSpace
{
    Small,
    Medium,
    Large
}

public enum WMMobileEditorHostKind
{
    Dock,
    StageOverlay
}

/// <summary>
/// Chooses the system surface used to browse device media. The full-screen
/// gallery option is intentionally advisory: each platform falls back to its
/// privacy-preserving picker when no gallery application is available.
/// </summary>
public enum WMPhotoPickerPresentation
{
    SystemPhotoPicker,
    FullScreenGallery
}

public enum WMMobileEditorTool
{
    TemplatePicker,
    TemplateCanvas,
    TemplateCanvasSize,
    TemplateCanvasInsets,
    TemplateCanvasFrame,
    TemplateCanvasImage,
    TemplateBorderTop,
    TemplateBorderRight,
    TemplateBorderBottom,
    TemplateBorderLeft,
    TemplateScope,
    ColorStyle,
    ColorExposure,
    ColorContrast,
    ColorHighlights,
    ColorShadows,
    ColorWhites,
    ColorBlacks,
    ColorTemperature,
    ColorTint,
    ColorVibrance,
    ColorSaturation,
    ColorHslHue,
    ColorHslSaturation,
    ColorHslLuminance,
    ColorPresets,
    ColorCurve,
    ColorReference,
    ColorScope,
    MultiFrameMaterial,
    MultiFrameMode,
    MultiFrameParameters,
    MultiFrameGenerate,
    CollageMaterial,
    CollageLayout,
    CollageGenerate
}

public sealed record WMMobileToolPresentation(
    WMWorkspaceMode Category,
    WMMobileEditorTool Tool,
    WMMobileEditorSpace Space,
    WMMobileEditorHostKind HostKind = WMMobileEditorHostKind.Dock);

/// <summary>
/// A compact, presentation-only item for the shared mobile configuration rail.
/// The application workspace and template designer deliberately use the same
/// visual rail while retaining their own strongly typed tool state.
/// </summary>
public sealed record WMMobileToolRailItem(
    string Id,
    string Label,
    string Icon,
    string? ControlsId = null);

/// <summary>
/// Opens the shared template designer from another mobile surface. A section
/// id keeps a workspace shortcut aligned with the designer's own tool rail.
/// </summary>
public sealed record WMTemplateDesignerLaunchRequest(
    string TemplateId,
    string? InitialMobileToolId = null);

public enum WMApplyScope
{
    Current,
    Selected
}

public enum WMExportDestinationKind
{
    PlatformDefault,
    SystemPicker
}

public enum WMExportItemStatus
{
    Succeeded,
    Failed,
    Canceled
}

public enum WMTemplateMarketplaceStatus
{
    Succeeded,
    Cancelled,
    LoginRequired,
    Denied,
    Failed,
    UpgradeRequired
}

public sealed record WMWorkspaceCreateRequest(
    WMWorkspaceMode Mode,
    IReadOnlyList<string> SourcePaths,
    string? TemplateId = null,
    string? ReturnPath = null);

public interface IWMPhotoImportSource : IAsyncDisposable
{
    string DisplayName { get; }
    string? LocalPath => null;
    string? MimeType { get; }
    ValueTask<Stream> OpenReadAsync(CancellationToken token);
}

public sealed class WMPhotoImportSource : IWMPhotoImportSource
{
    private readonly Func<CancellationToken, Task<Stream>> openReadAsync;
    private readonly Func<ValueTask>? disposeAsync;

    public WMPhotoImportSource(
        string displayName,
        Func<CancellationToken, Task<Stream>> openReadAsync,
        string? mimeType = null,
        Func<ValueTask>? disposeAsync = null,
        string? localPath = null)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("导入素材必须具有显示名称。", nameof(displayName));
        DisplayName = displayName;
        this.openReadAsync = openReadAsync ?? throw new ArgumentNullException(nameof(openReadAsync));
        MimeType = mimeType;
        LocalPath = localPath;
        this.disposeAsync = disposeAsync;
    }

    public string DisplayName { get; }
    public string? LocalPath { get; }
    public string? MimeType { get; }

    public ValueTask<Stream> OpenReadAsync(CancellationToken token) =>
        new(openReadAsync(token));

    public ValueTask DisposeAsync() => disposeAsync?.Invoke() ?? ValueTask.CompletedTask;
}

public sealed record WMWorkspaceMedia
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public required string OriginalReference { get; init; }
    public required WMImageArtifact Artifact { get; init; }
    public bool IsSelected { get; init; } = true;
}

public sealed record WMWorkspaceSession
{
    public const int CurrentSchemaVersion = 5;
    private IReadOnlyList<string>? selectedMediaIds;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public required string Id { get; init; }
    public long Revision { get; init; }
    public WMWorkspaceMode Mode { get; init; } = WMWorkspaceMode.Template;
    /// <summary>
    /// Safe in-app route to restore when the workspace is opened from the
    /// recent-session list instead of an in-memory navigation stack.
    /// </summary>
    public string? ReturnPath { get; init; }
    public string? TemplateId { get; init; }
    public WMColorRecipe? ColorRecipe { get; init; }
    public IReadOnlyDictionary<string, string?> TemplateIdsByMediaId { get; init; } =
        new Dictionary<string, string?>();
    // The desktop watermark workspace stores one current selection per material.
    // A non-null map also makes the current media list independent of legacy transactions.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, WMWorkspaceTemplateSelection>? WatermarksByMediaId { get; init; }
    public IReadOnlyDictionary<string, WMColorRecipe?> ColorRecipesByMediaId { get; init; } =
        new Dictionary<string, WMColorRecipe?>();
    public IReadOnlyDictionary<string, WMCropSettings> CropSettingsByMediaId { get; init; } =
        new Dictionary<string, WMCropSettings>();
    /// <summary>
    /// Compatibility projection written for v1/v2 recovery. New code treats
    /// MediaCatalog and ActiveMediaIds as authoritative.
    /// </summary>
    public IReadOnlyList<WMWorkspaceMedia> Media { get; init; } = [];
    public IReadOnlyList<WMWorkspaceMedia> MediaCatalog { get; init; } = [];
    public IReadOnlyList<string> ActiveMediaIds { get; init; } = [];
    public IReadOnlyList<WMImageArtifact> Artifacts { get; init; } = [];
    public IReadOnlyDictionary<string, string> CurrentArtifactIdsByMediaId { get; init; } =
        new Dictionary<string, string>();
    public IReadOnlyList<string> SelectedMediaIds
    {
        get => selectedMediaIds ?? [];
        init => selectedMediaIds = value;
    }

    internal bool HasExplicitMediaSelection => selectedMediaIds is not null;
    public string? CurrentMediaId { get; init; }
    public IReadOnlyList<WMImageOperation> Operations { get; init; } = [];
    public IReadOnlyList<WMWorkspaceTransaction> Transactions { get; init; } = [];
    public int HistoryCursor { get; init; }
    public WMWorkspaceTemplateDraft? TemplateDraft { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WMMultiFrameDraft? MultiFrameConfiguration { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WMCollageDraft? CollageConfiguration { get; init; }
    public IReadOnlyList<WMImagingFeature> RequiredFeatures { get; init; } = [];
    public WMWorkspaceJobCheckpoint? ActiveJobCheckpoint { get; init; }
    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; init; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; init; } = DateTime.UtcNow.AddHours(24);
}

public sealed record WMWorkspaceTemplateDraft(
    string TemplateId,
    string OriginalCanvasJson,
    WMTemplateEditorDraftState EditorState,
    DateTime UpdatedAtUtc);

public sealed record WMWorkspaceOperationAssignment(
    IReadOnlyList<string> MediaIds,
    IReadOnlyList<WMImageOperation> Operations);

public sealed record WMWorkspaceTransaction
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    public IReadOnlyList<WMWorkspaceOperationAssignment> Assignments { get; init; } = [];

    // Schema v1/v2 compatibility. Schema v3 writers leave this empty and use
    // Assignments so an operation's media scope is never inferred from files.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public IReadOnlyList<WMImageOperation> Operations { get; init; } = [];
    public IReadOnlyList<string> AddedMediaIds { get; init; } = [];
    public IReadOnlyList<string> RemovedMediaIds { get; init; } = [];
    public DateTime CreatedAtUtc { get; init; }

    [JsonIgnore]
    public IReadOnlyList<WMImageOperation> EffectiveOperations => Assignments.Count > 0
        ? Assignments.SelectMany(item => item.Operations).ToArray()
        : Operations;
}

public sealed record WMWorkspaceHistoryItem(
    string TransactionId,
    string Label,
    int Cursor,
    bool IsApplied,
    DateTime CreatedAtUtc);

public sealed record WMWorkspaceTemplateSelection(
    string? TemplateId,
    string? CanvasJson,
    // null reads legacy selections; empty explicitly clears the fallback image.
    string? DefaultPrimaryResource = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LibraryFolder { get; init; }

    [JsonIgnore]
    public string? DisplayName
    {
        get
        {
            if (string.IsNullOrWhiteSpace(CanvasJson)) return null;
            try
            {
                using var document = JsonDocument.Parse(CanvasJson);
                return document.RootElement.ValueKind == JsonValueKind.Object
                       && document.RootElement.TryGetProperty("Name", out var name)
                       && name.ValueKind == JsonValueKind.String
                    ? name.GetString() : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}

public sealed record WMWorkspaceTemplateEdit(
    string? TemplateId,
    string? CanvasJson,
    string? DefaultPrimaryPath = null)
{
    public string? LibraryFolder { get; init; }

    // Runtime editor state only. Durable selections store a session-relative resource,
    // and the template JSON continues to omit WMCanvas.Path.
    public static WMWorkspaceTemplateEdit FromCanvas(WMCanvas canvas, string? defaultPrimaryPath = null) =>
        new(canvas.ID, Global.CanvasSerialize(canvas), defaultPrimaryPath ??
            (string.IsNullOrWhiteSpace(canvas.Path) ? null : canvas.Path));
}

public sealed record WMPosterAssetBinding(
    string SlotId,
    string ArtifactId,
    WMPosterAssetFit? FitOverride = null,
    WMCropSettings? CropOverride = null);

public sealed record WMPosterOutputPlan(
    string Id,
    string CanvasJson,
    IReadOnlyList<WMPosterAssetBinding> Bindings,
    string SuggestedFileName);

public sealed record WMPosterApplicationPlan(
    string TemplateId,
    IReadOnlyList<WMPosterOutputPlan> Outputs)
{
    // A generated poster is stored as pixels. The selected default path is only a render input.
    [JsonIgnore]
    public string? DefaultPrimaryPath { get; init; }
}

public enum WMDerivedMediaKind
{
    Collage
}

public enum WMCollageDirection
{
    Horizontal,
    Vertical
}

public sealed record WMCollageSettings(
    IReadOnlyList<string> SourceMediaIds,
    WMCollageDirection Direction,
    int GapPixels = 0,
    string BackgroundColor = "#FFFFFF");

public sealed record WMCollageDraft(
    IReadOnlyList<string> OrderedMediaIds,
    WMCollageDirection Direction)
{
    public static WMCollageDraft Empty { get; } = new([], WMCollageDirection.Horizontal);
}

public sealed record WMDerivedMediaRequest(
    WMDerivedMediaKind Kind,
    IReadOnlyList<string> SourceMediaIds,
    string Label,
    WMCollageSettings Collage,
    string? SuggestedFileName = null,
    bool SelectResult = true);

public sealed record WMDerivedMediaOutput(
    WMImageArtifact Artifact,
    WMImageOperation Operation,
    string SuggestedFileName);

public interface IWMDerivedMediaProcessor
{
    Task<WMDerivedMediaOutput> ExecuteAsync(
        WMDerivedMediaRequest request,
        IReadOnlyList<WMImageArtifact> inputs,
        string sessionDirectory,
        CancellationToken cancellationToken = default);
}

public interface IWMPosterApplicationProcessor
{
    Task<IReadOnlyList<WMDerivedMediaOutput>> ExecuteAsync(
        WMPosterApplicationPlan plan,
        IReadOnlyDictionary<string, WMImageArtifact> artifacts,
        string sessionDirectory,
        CancellationToken cancellationToken = default);
}

public sealed record WMWorkspaceMultiFrameSelection(
    string TargetMediaId,
    IReadOnlyList<string> LightMediaIds,
    IReadOnlyList<string> DarkMediaIds,
    WMMultiFrameStackSettings Settings)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseOriginalFrames { get; init; }
}

public sealed record WMFrameRoleChange(string MediaId, WMFrameRole? Role);

public sealed record WMMultiFrameAdvancedDraft(
    WMAlignmentMode Alignment,
    WMReductionMode Reduction,
    bool AutomaticReduction,
    double SigmaLow,
    double SigmaHigh,
    int SigmaIterations,
    string? ReferenceMediaId)
{
    public static WMMultiFrameAdvancedDraft CreateDefault(WMStackMode mode)
    {
        var settings = WMMultiFrameStackSettings.CreateDefault(mode);
        return new WMMultiFrameAdvancedDraft(
            settings.Alignment,
            settings.Reduction,
            settings.AutomaticReduction,
            settings.SigmaLow,
            settings.SigmaHigh,
            settings.SigmaIterations,
            null);
    }
}

public sealed record WMMultiFrameDraft(
    WMStackMode Mode,
    IReadOnlyDictionary<string, WMFrameRole?> Roles,
    bool NormalizeExposure,
    bool RepairHotPixels,
    bool AutoCrop)
{
    public WMMultiFrameAdvancedDraft? Advanced { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SkipDarkFrames { get; init; }
}

public sealed record WMExportRequest(
    IReadOnlyList<string> MediaIds,
    WMExportFormat Format,
    int? MaximumLongEdge,
    int Quality,
    WMExportDestinationKind Destination)
{
    public string? DestinationDirectory { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PreferHighPrecisionColor { get; init; }
}

public sealed record WMExportItemResult(
    string MediaId,
    WMExportItemStatus Status,
    string? RenderedPath,
    string SuggestedFileName,
    string? DestinationHandle,
    string? ErrorMessage);

public sealed record WMExportResult(IReadOnlyList<WMExportItemResult> Items)
{
    public bool IsSuccess => Items.Count > 0 && Items.All(item => item.Status == WMExportItemStatus.Succeeded);
}

public sealed record WMExportDraft(
    WMExportFormat Format,
    int? MaximumLongEdge,
    int CustomMaximumLongEdge,
    int Quality,
    WMExportDestinationKind Destination)
{
    public string? DestinationDirectory { get; init; }

    public static WMExportDraft Default { get; } = new(
        WMExportFormat.Jpeg8, null, 4096, 92, WMExportDestinationKind.PlatformDefault);
}

public enum WMWorkspaceJobKind
{
    MultiFrame,
    Export,
    DerivedMedia
}

public enum WMWorkspaceJobStatus
{
    Preparing,
    Running,
    Interrupted,
    Completed,
    Failed,
    Canceled
}

public sealed record WMWorkspaceJobCheckpoint(
    string Id,
    WMWorkspaceJobKind Kind,
    WMWorkspaceJobStatus Status,
    string RequestJson,
    IReadOnlyList<string> StableArtifactIds,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string? ErrorMessage = null);

public sealed record WMWorkspaceJobState(
    string? Id,
    WMWorkspaceJobKind? Kind,
    WMWorkspaceJobStatus? Status,
    WMOperationStage Stage,
    double Progress,
    string Message,
    bool CanCancel,
    bool CanRetry,
    string? ErrorMessage = null)
{
    public static WMWorkspaceJobState Idle { get; } = new(
        null, null, null, WMOperationStage.Queued, 0, string.Empty, false, false);
}

public sealed record WMMediaImportState(
    bool IsBusy,
    int CompletedCount,
    int TotalCount,
    double Progress,
    WMOperationStage Stage,
    string Message,
    long OperationId = 0)
{
    public static WMMediaImportState Idle { get; } = new(
        false, 0, 0, 0, WMOperationStage.Queued, string.Empty, 0);
}

public sealed record WMColorReferenceState(
    string? DisplayName,
    string? PreviewUrl);

public sealed record WMColorGradeToolState(
    WMColorRecipe Draft,
    IReadOnlyList<WMColorRecipe> Presets,
    string? SelectedPresetId,
    WMColorReferenceState Reference,
    bool IsBusy)
{
    /// <summary>The current reference import still owns analysis, commit or preview publication.</summary>
    public bool ReferenceImportPending { get; init; }
}

public sealed record WMMultiFrameToolState(
    WMMultiFrameDraft Draft,
    WMImagingCapabilityStatus? Capability,
    bool IsBusy);

public sealed record WMCollageToolState(
    WMCollageDraft Draft,
    bool IsBusy);

public sealed record WMCropToolState(
    WMCropSettings Draft,
    WMCropSettings Committed,
    bool IsDirty);

public sealed record WMExportToolState(
    WMExportDraft Draft,
    IReadOnlyList<WMExportItemResult> Results,
    bool IsBusy)
{
    public IReadOnlyList<string> FailedMediaIds => Results
        .Where(item => item.Status == WMExportItemStatus.Failed)
        .Select(item => item.MediaId)
        .ToArray();
}

public sealed record WMTemplateDesignToolState(
    string? SelectedControlId,
    bool IsDirty,
    bool IsGestureActive,
    int HistoryCursor,
    int HistoryCount);

public enum WMWorkspaceOpenStatus
{
    Opened,
    Missing,
    CorruptManifest,
    MissingMedia,
    MissingTemplateResource,
    UnsupportedVersion
}

public enum WMWorkspaceRecoveryAction
{
    RestoreBackup,
    RemoveAffectedMedia,
    RemoveTemplateOperation,
    DiscardSession
}

public sealed record WMWorkspaceRecoveryIssue(
    WMWorkspaceOpenStatus Status,
    string Message,
    IReadOnlyList<string> AffectedIds,
    IReadOnlyList<WMWorkspaceRecoveryAction> AvailableActions);

public sealed record WMWorkspaceOpenResult(
    WMWorkspaceOpenStatus Status,
    WMWorkspaceSession? Session,
    IReadOnlyList<WMWorkspaceRecoveryIssue> Issues)
{
    public bool IsOpened => Status == WMWorkspaceOpenStatus.Opened && Session is not null;

    public static WMWorkspaceOpenResult Opened(WMWorkspaceSession session) =>
        new(WMWorkspaceOpenStatus.Opened, session, []);
}

public sealed record WMWorkspaceRecoveryRequest(
    WMWorkspaceRecoveryAction Action,
    IReadOnlyList<string> AffectedIds);

public sealed record WMWorkspaceRecentEntry(
    string Id, string DisplayName, DateTime UpdatedAtUtc, int MediaCount,
    WMWorkspaceOpenStatus Status, bool RequiresRecovery)
{
    public WMWorkspaceMode Mode { get; init; } = WMWorkspaceMode.Template;
    public static WMWorkspaceRecentEntry FromResult(string id, WMWorkspaceOpenResult result, DateTime fallbackDate) =>
        new(id, result.Session?.Media.FirstOrDefault()?.DisplayName
            ?? result.Session?.TemplateId
            ?? (result.Session?.TemplateDraft is not null ? "模板工作台" : result.IsOpened ? "空白工作台" : "需要恢复的工作台"),
            result.Session?.UpdatedAtUtc ?? fallbackDate, result.Session?.Media.Count ?? 0,
            result.Status, !result.IsOpened || result.Issues.Count > 0) { Mode = result.Session?.Mode ?? WMWorkspaceMode.Template };
}

public sealed record WMTemplateMarketplaceResult(
    WMTemplateMarketplaceStatus Status,
    string? Message = null)
{
    public bool IsSuccess => Status == WMTemplateMarketplaceStatus.Succeeded;
}

public sealed record WMTemplateMarketplacePageResult(
    WMTemplateMarketplaceStatus Status,
    IReadOnlyList<WMZipedTemplate> Items,
    string? Message = null,
    int NextStart = 0,
    bool HasMore = false,
    int SourceRequestCount = 0)
{
    public bool IsSuccess => Status == WMTemplateMarketplaceStatus.Succeeded;
}

public enum WMTemplateMarketCategory
{
    Recommended,
    Popular,
    Latest,
    Collage
}

public sealed record WMTemplateMarketplaceQuery(
    WMTemplateMarketCategory Category,
    string Keyword,
    int Start,
    int PageSize = 20,
    bool ForceRefresh = false);

public sealed record WMLocalTemplateResult(
    WMTemplateMarketplaceStatus Status,
    string? TemplateId = null,
    string? UndoToken = null,
    string? Message = null)
{
    public bool IsSuccess => Status == WMTemplateMarketplaceStatus.Succeeded;
}

public sealed record WMTemplateUploadRequest(
    string TemplateId,
    string Name,
    int Coins,
    string? Description,
    string? Tags);

public sealed record WMTemplateUploadDefaults(
    string Name,
    string Description,
    int Coins,
    string Tags);

public sealed record WMColorReferenceImport(
    string DisplayName,
    string FilePath,
    WMColorReferenceProfile Profile);

public sealed record WMWorkspacePreview(
    long Version,
    string Fingerprint,
    string FilePath,
    string MimeType,
    int Width,
    int Height,
    bool CacheHit = false,
    WMTemplateLayoutSnapshot? TemplateLayout = null);

public sealed record WMTemplateLayoutSnapshot(
    int CanvasWidth,
    int CanvasHeight,
    WMDesignViewport ContentViewport,
    IReadOnlyList<WMDesignBounds> Bounds);

public sealed record WMWorkspaceRenderRequest(
    string SessionId,
    long Epoch,
    long Version,
    string Fingerprint,
    Func<CancellationToken, Task<WMWorkspacePreview>> RenderAsync);

public sealed record WMWorkspacePreviewTicket(
    string SessionId,
    long Epoch,
    long Version,
    string Fingerprint,
    Task<WMWorkspacePreview> Completion);

public sealed record WMArtifactCacheEntry(
    string Fingerprint,
    string FilePath,
    long Length,
    DateTime LastAccessUtc);

public sealed record WMObjectUrlLease(
    string OwnerKey,
    long OwnerVersion,
    string Url,
    long Generation);

public sealed record WMWorkspaceState
{
    public string? SessionId { get; init; }
    public long SessionGeneration { get; init; }
    public WMWorkspaceMode Mode { get; init; } = WMWorkspaceMode.Template;
    public string? ReturnPath { get; init; }
    public WMWorkspaceActivity Activity { get; init; } = WMWorkspaceActivity.Idle;
    public WMWorkspacePanelSize PanelSize { get; init; } = WMWorkspacePanelSize.Half;
    public IReadOnlyList<WMWorkspaceMedia> Media { get; init; } = [];
    public string? CurrentMediaId { get; init; }
    public string? TemplateId { get; init; }
    public WMWorkspaceTemplateEdit? TemplateEdit { get; init; }
    public WMColorRecipe? ColorRecipe { get; init; }
    public string? PreviewUrl { get; init; }
    public long PreviewVersion { get; init; }
    public WMWorkspacePreviewPresentation PreviewPresentation { get; init; } =
        WMWorkspacePreviewPresentation.Empty;
    public WMTemplateLayoutSnapshot? TemplateLayout { get; init; }
    public WMOperationStage Stage { get; init; } = WMOperationStage.Queued;
    public double Progress { get; init; }
    public string Message { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }
    public bool CanUndo { get; init; }
    public bool CanRedo { get; init; }
    public bool CanCancel { get; init; }
    public bool IsComparingOriginal { get; init; }
    public IReadOnlyList<WMWorkspaceHistoryItem> History { get; init; } = [];
    public int HistoryCursor { get; init; }
    public bool HasTransientEdits { get; init; }
    public WMWorkspaceMode? TransientEditMode { get; init; }
    public WMApplyScope ApplyScope { get; init; } = WMApplyScope.Selected;
    public WMColorGradeToolState ColorGradeTool { get; init; } = new(
        new WMColorRecipe { Name = "工作台调整" }, [], null,
        new WMColorReferenceState(null, null), false);
    public WMMultiFrameToolState MultiFrameTool { get; init; } = new(
        new WMMultiFrameDraft(
            WMStackMode.StarTrail,
            new Dictionary<string, WMFrameRole?>(),
            true,
            true,
            true),
        null,
        false);
    public WMCollageToolState CollageTool { get; init; } = new(
        WMCollageDraft.Empty,
        false);
    public WMCropToolState CropTool { get; init; } = new(
        WMCropSettings.Identity,
        WMCropSettings.Identity,
        false);
    public WMExportToolState ExportTool { get; init; } = new(
        WMExportDraft.Default, [], false);
    public WMTemplateDesignToolState? TemplateDesign { get; init; }
    public WMWorkspaceOpenResult? Recovery { get; init; }
    public WMWorkspaceJobState ActiveJob { get; init; } = WMWorkspaceJobState.Idle;
    public WMMediaImportState MediaImport { get; init; } = WMMediaImportState.Idle;

    public WMWorkspaceMedia? CurrentMedia =>
        Media.FirstOrDefault(item => string.Equals(item.Id, CurrentMediaId, StringComparison.Ordinal));

    public IReadOnlyList<string> GetRetryableExportMediaIds() => ExportTool.Results
        .Where(result => result.Status == WMExportItemStatus.Failed)
        .Join(Media, result => result.MediaId, media => media.Id, (result, _) => result.MediaId, StringComparer.Ordinal)
        .ToArray();
}

public interface IWMWorkspaceSessionStore
{
    IDisposable AcquireLease(string sessionId);
    string GetSessionDirectory(string sessionId);
    Task<string> CreateEmptyAsync(
        WMWorkspaceMode mode = WMWorkspaceMode.Template,
        string? returnPath = null,
        CancellationToken token = default) =>
        throw new NotSupportedException("当前会话存储不支持空白桌面会话。");
    Task<string> CreateAsync(WMWorkspaceCreateRequest request, CancellationToken token = default);
    Task<string> CreateAsync(
        WMWorkspaceMode mode,
        IReadOnlyList<IWMPhotoImportSource> sources,
        string? templateId = null,
        CancellationToken token = default,
        string? returnPath = null);
    Task<WMWorkspaceOpenResult> OpenAsync(string sessionId, CancellationToken token = default);
    Task<WMWorkspaceOpenResult> RecoverAsync(
        string sessionId,
        WMWorkspaceRecoveryAction action,
        IReadOnlyList<string> affectedIds,
        CancellationToken token = default);
    Task SaveAsync(WMWorkspaceSession session, CancellationToken token = default);
    Task DeleteAsync(string sessionId);
    Task<IReadOnlyList<WMWorkspaceSession>> ListRecentAsync(int take = 5, CancellationToken token = default);
    async Task<IReadOnlyList<WMWorkspaceRecentEntry>> ListRecentEntriesAsync(int take = 20, CancellationToken token = default) =>
        (await ListRecentAsync(take, token).ConfigureAwait(false)).Select(session =>
            WMWorkspaceRecentEntry.FromResult(session.Id, WMWorkspaceOpenResult.Opened(session), session.UpdatedAtUtc)).ToArray();
    Task CleanupExpiredAsync(CancellationToken token = default);
}

public interface IWMWorkspaceLauncher
{
    Task<string> CreateFromSourcesAsync(
        WMWorkspaceMode mode,
        IReadOnlyList<IWMPhotoImportSource> sources,
        string? templateId,
        CancellationToken token,
        string? returnPath = null);
}

public interface IWMPhotoPicker
{
    Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(
        CancellationToken cancellationToken = default,
        WMPhotoPickerPresentation presentation = WMPhotoPickerPresentation.SystemPhotoPicker);
}

public interface IWMColorReferenceService
{
    Task<WMColorReferenceImport> ImportAsync(
        string sessionId,
        IWMPhotoImportSource source,
        CancellationToken cancellationToken = default);
}

public interface IWMColorPresetLibrary
{
    IReadOnlyList<WMColorRecipe> Load();
    Task SaveAsync(
        WMColorRecipe recipe,
        string? referenceImagePath,
        CancellationToken cancellationToken = default);
    bool Delete(string presetId);
    string? GetReferenceThumbnailPath(WMColorRecipe recipe);
}

public interface IWMWorkspaceRenderCoordinator
{
    event Action<WMWorkspacePreview>? PreviewPublished;
    WMWorkspacePreviewTicket QueuePreview(WMWorkspaceRenderRequest request, CancellationToken token = default);
    Task<WMWorkspacePreview> FlushAsync(WMWorkspacePreviewTicket ticket, CancellationToken token = default);
    void CancelPreview();
}

public interface IWMArtifactCache
{
    Task<WMArtifactCacheEntry?> TryGetAsync(
        string sessionDirectory,
        string fingerprint,
        CancellationToken cancellationToken = default);

    Task<WMArtifactCacheEntry> CommitAsync(
        string sessionDirectory,
        string fingerprint,
        string filePath,
        long budgetBytes,
        CancellationToken cancellationToken = default);

    IDisposable AcquireLease(string sessionDirectory, string fingerprint);

    Task TrimAsync(
        string sessionDirectory,
        long budgetBytes,
        CancellationToken cancellationToken = default);
}

public interface IWMObjectUrlRegistry : IAsyncDisposable
{
    int ActiveLeaseCount { get; }
    ValueTask<WMObjectUrlLease?> PublishAsync(
        string ownerKey,
        long ownerVersion,
        Stream content,
        string mimeType,
        CancellationToken cancellationToken = default);
    /// <summary>Publishes a durable artifact that the caller retains for the lifetime of the address.</summary>
    async ValueTask<WMObjectUrlLease?> PublishFileAsync(
        string ownerKey, long ownerVersion, string path, string mimeType, CancellationToken cancellationToken = default)
    {
        await using var content = File.OpenRead(path);
        return await PublishAsync(ownerKey, ownerVersion, content, mimeType, cancellationToken).ConfigureAwait(false);
    }

    ValueTask ReleaseAsync(WMObjectUrlLease lease);
}

public interface IWMExecutionProfileProvider
{
    WMOperationExecutionOptions GetInteractiveProfile();
    WMImagingCapabilities GetImagingCapabilities();
}

public interface IWMSystemBackDispatcher
{
    IDisposable Register(Func<bool> handler);
    bool TryDispatch();
}

public interface IWMHapticFeedback
{
    void Perform();
}

public interface IWMSystemAppearance
{
    void SetWorkspaceActive(bool active);
    void SetGalleryAppearance(bool immersive, bool darkTheme) => SetWorkspaceActive(immersive);
}

public interface IWMTemplateMarketplaceService
{
    Task<WMTemplateMarketplacePageResult> SearchAsync(
        WMTemplateMarketplaceQuery query,
        CancellationToken cancellationToken = default);
    Task<WMTemplateMarketplacePageResult> GetFavoritesAsync(
        CancellationToken cancellationToken = default);
    Task<WMTemplateMarketplaceResult> SetFavoriteAsync(
        WMZipedTemplate template,
        bool favorite,
        CancellationToken cancellationToken = default);
    Task<WMTemplateMarketplaceResult> SetRecommendedAsync(
        WMZipedTemplate template,
        bool recommended,
        CancellationToken cancellationToken = default);
    Task<WMTemplateMarketplaceResult> DownloadAsync(
        WMZipedTemplate template,
        CancellationToken cancellationToken = default);
    Task<WMLocalTemplateResult> CreateLocalAsync(
        IWMPhotoImportSource source,
        string name,
        CancellationToken cancellationToken = default);
    Task<WMLocalTemplateResult> CreateLocalAsync(
        WMNewPosterTemplateOptions options,
        CancellationToken cancellationToken = default) =>
        options.DefaultPrimarySource is not null
        && options.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary
            ? CreateLocalAsync(options.DefaultPrimarySource, options.Name, cancellationToken)
            : Task.FromResult(new WMLocalTemplateResult(
                WMTemplateMarketplaceStatus.Failed,
                Message: "当前模板服务尚不支持无主图或固定画布海报。"));
    Task<WMTemplateMarketplaceResult> UploadLocalAsync(
        WMTemplateUploadRequest request,
        CancellationToken cancellationToken = default);
    Task<WMTemplateMarketplaceResult> UploadLocalAsync(
        WMTemplateUploadRequest request,
        CancellationToken cancellationToken,
        string? localConfigPath) => UploadLocalAsync(request, cancellationToken);
    Task<WMTemplateUploadDefaults?> GetUploadDefaultsAsync(
        string templateId,
        CancellationToken cancellationToken = default);
    Task<WMLocalTemplateResult> DeleteLocalAsync(
        WMTemplateList template,
        CancellationToken cancellationToken = default);
    Task<WMLocalTemplateResult> UndoDeleteLocalAsync(
        string undoToken,
        CancellationToken cancellationToken = default);
}

public sealed record WMNewPosterTemplateOptions(
    string Name,
    WMCanvasSizing CanvasSizing,
    bool HasPrimaryAsset,
    IWMPhotoImportSource? DefaultPrimarySource);

public interface IWMExportSink
{
    Task<string> SaveAsync(
        string renderedPath,
        string suggestedFileName,
        WMExportFormat format,
        WMExportDestinationKind destination,
        CancellationToken cancellationToken = default);

    Task<string> SaveAsync(
        string renderedPath,
        string suggestedFileName,
        WMExportFormat format,
        WMExportDestinationKind destination,
        string? destinationDirectory,
        CancellationToken cancellationToken = default) =>
        SaveAsync(renderedPath, suggestedFileName, format, destination, cancellationToken);
}

public enum WMImagingFeature
{
    Raw,
    StarTrail,
    MultiFrame,
    Png16,
    Tiff16
}

public sealed record WMImagingCapabilityStatus(
    WMImagingFeature Feature,
    bool BackendAvailable,
    bool FeatureEnabled,
    bool IsAvailable,
    long AvailableMemoryBytes,
    long AvailableDiskBytes,
    string? UnavailableReason);

public interface IWMImagingCapabilityProvider : IWMImagingCapabilities
{
    WMImagingCapabilityStatus Probe(
        WMImagingFeature feature,
        long requiredDiskBytes = 0);
}

public sealed record WMImagingDiagnosticSnapshot(
    string Platform,
    string Architecture,
    int NativeAbiVersion,
    bool NativeBackendLoaded,
    string BackendVersion,
    uint CapabilityBits,
    long AvailableMemoryBytes,
    long AvailableDiskBytes,
    IReadOnlyList<WMImagingCapabilityStatus> Features,
    DateTime CapturedAtUtc,
    string? ErrorMessage = null);

public interface IWMImagingDiagnosticsService
{
    Task<WMImagingDiagnosticSnapshot> CaptureAsync(CancellationToken cancellationToken = default);
}

public enum WMWorkspaceMetricStage
{
    Decode,
    Scale,
    Replay,
    Encode,
    BlobCreate,
    Crop,
    ProcessorCompile,
    DynamicUpdate,
    CpuApply,
    GpuUpload,
    GpuFrame,
    ContextCreated,
    ContextLost,
    SceneLayout,
    LayerRaster,
    SceneComposite,
    LayerUpload,
    LayerCacheHit,
    LayerCacheMiss,
    InteractionFrame,
    MediaHoverPreview
}

public sealed record WMWorkspaceMetricSnapshot(
    IReadOnlyDictionary<WMWorkspaceMetricStage, int> Calls,
    IReadOnlyDictionary<WMWorkspaceMetricStage, double> DurationMilliseconds);

public interface IWMWorkspacePerformanceCounters
{
    IDisposable Measure(WMWorkspaceMetricStage stage);
    void Increment(WMWorkspaceMetricStage stage);
    void Record(
        WMWorkspaceMetricStage stage,
        int calls,
        double durationMilliseconds);
    WMWorkspaceMetricSnapshot Snapshot();
    void Reset();
}

public sealed record WMWorkspaceTraceEvent(
    DateTime TimestampUtc,
    string SessionKey,
    string? Fingerprint,
    string? JobId,
    string EventName,
    IReadOnlyDictionary<WMWorkspaceMetricStage, int> Calls,
    IReadOnlyDictionary<WMWorkspaceMetricStage, double> DurationMilliseconds,
    long WorkingMemoryBytes,
    bool CacheHit,
    bool Canceled,
    string? ErrorCode = null);

public enum WMDiagnosticLogLevel
{
    Debug,
    Information,
    Warning,
    Error,
    Critical
}

public sealed record WMDiagnosticLogEvent(
    DateTime TimestampUtc,
    WMDiagnosticLogLevel Level,
    string Category,
    string EventName,
    string? Message = null,
    string? ExceptionType = null,
    string? ErrorCode = null,
    string? SessionKey = null,
    IReadOnlyDictionary<string, string>? Properties = null,
    string? StackTrace = null);

public sealed record WMDiagnosticExportResult(
    bool Succeeded,
    string? Location,
    string? ErrorMessage = null);

public interface IWMWorkspaceTraceStore
{
    Task RecordAsync(WMWorkspaceTraceEvent traceEvent, CancellationToken cancellationToken = default);
    Task RecordLogAsync(WMDiagnosticLogEvent logEvent, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WMWorkspaceTraceEvent>> ReadLatestAsync(
        int take = 100,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WMDiagnosticLogEvent>> ReadLatestLogsAsync(
        int take = 200,
        CancellationToken cancellationToken = default);
    Task<string> CreateReportAsync(
        WMImagingDiagnosticSnapshot? imaging = null,
        CancellationToken cancellationToken = default);
    Task ClearAsync(CancellationToken cancellationToken = default);
}

public interface IWMDiagnosticReportExporter
{
    Task<WMDiagnosticExportResult> ExportAsync(
        string reportPath,
        string suggestedFileName,
        CancellationToken cancellationToken = default);
}
