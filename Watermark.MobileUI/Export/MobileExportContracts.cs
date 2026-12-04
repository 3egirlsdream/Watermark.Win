using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Export;

public enum MobileExportScenarioKind { GalleryDirect, Watermark, Collage, ColorGrade, StarTrail }

public sealed record MobileExportItem(string Id, string DisplayName, string Subtitle, bool IsSelected,
    bool HasEffect = false, Func<IImage?>? LoadThumbnail = null);

public sealed record MobileExportCapabilities(bool CanPng16, bool CanTiff16, bool SupportsBatchSelection,
    bool SupportsEffectFilter, string EffectFilterLabel = "仅已加效果", WMExportFormat RecommendedFormat = WMExportFormat.Jpeg8);

public sealed record MobileExportSnapshot(MobileExportScenarioKind Kind, string ScenarioBadge, string Title,
    string Subtitle, string ActionVerb, WMExportDraft Draft, MobileExportCapabilities Capabilities,
    IReadOnlyList<MobileExportItem> Items, IReadOnlyList<WMExportItemResult> Results, bool IsBusy, double Progress,
    string ProgressMessage, bool HasUnappliedEdits = false, string? UnappliedEditsMessage = null,
    string? BatchDirectoryName = null, string? ScenarioHint = null)
{
    public int SelectedCount => Items.Count(item => item.IsSelected);
    public int SucceededCount => Results.Count(result => result.Status == WMExportItemStatus.Succeeded);
    public int FailedCount => Results.Count(result => result.Status == WMExportItemStatus.Failed);
    public IReadOnlyList<string> RetryableFailedIds => Results
        .Where(result => result.Status == WMExportItemStatus.Failed)
        .Join(Items, result => result.MediaId, item => item.Id, (result, _) => result.MediaId, StringComparer.Ordinal)
        .ToArray();
    public IReadOnlyList<string> SucceededHandles => Results
        .Where(result => result.Status == WMExportItemStatus.Succeeded)
        .Select(result => result.DestinationHandle ?? result.RenderedPath)
        .OfType<string>().Where(handle => !string.IsNullOrWhiteSpace(handle)).ToArray();
}

public interface IMobileExportAdapter : IAsyncDisposable
{
    MobileExportSnapshot Snapshot { get; }
    event Action? Changed;
    Task UpdateDraftAsync(WMExportDraft draft);
    Task<bool> SetDestinationAsync(WMExportDestinationKind destination, CancellationToken ct = default);
    Task ToggleItemSelectionAsync(string itemId);
    Task SetAllItemsSelectionAsync(bool selected);
    Task SelectEffectItemsOnlyAsync();
    Task<bool> ApplyUnappliedEditsAsync();
    Task<IReadOnlyList<WMExportItemResult>> StartExportAsync(bool retryFailed, CancellationToken ct = default);
    Task CancelExportAsync();
}
