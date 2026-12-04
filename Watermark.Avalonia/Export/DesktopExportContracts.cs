using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Export;

/// <summary>Identifies which feature module opened the shared desktop export window.</summary>
public enum DesktopExportScenarioKind
{
    Watermark,
    StarTrail,
    ColorGrade,
    Collage
}

/// <summary>A single exportable media item or synthesized result shown in the export queue.</summary>
public sealed record DesktopExportItem(
    string Id,
    string DisplayName,
    string Subtitle,
    bool IsSelected,
    bool HasEffect = false,
    Func<IImage?>? LoadThumbnail = null);

/// <summary>Feature capabilities and default presentation hints for an export scenario.</summary>
public sealed record DesktopExportCapabilities(
    bool CanPng16,
    bool CanTiff16,
    bool SupportsBatchSelection,
    bool SupportsEffectFilter,
    string EffectFilterLabel = "仅已加水印",
    WMExportFormat RecommendedFormat = WMExportFormat.Jpeg8);

/// <summary>Immutable UI snapshot rendered by the standalone desktop export dialog.</summary>
public sealed record DesktopExportSnapshot(
    DesktopExportScenarioKind Kind,
    string ScenarioBadge,
    string WindowTitle,
    string Subtitle,
    string ActionVerb,
    string ItemNoun,
    WMExportDraft Draft,
    DesktopExportCapabilities Capabilities,
    IReadOnlyList<DesktopExportItem> Items,
    IReadOnlyList<WMExportItemResult> Results,
    bool IsBusy,
    double Progress,
    string ProgressMessage,
    bool HasUnappliedEdits,
    string? UnappliedEditsMessage = null,
    string? UnappliedEditsActionLabel = null,
    string? ScenarioHint = null)
{
    public int SelectedCount => Items.Count(item => item.IsSelected);

    public IReadOnlyList<string> RetryableFailedIds => Results
        .Where(result => result.Status == WMExportItemStatus.Failed)
        .Select(result => result.MediaId)
        .Intersect(Items.Select(item => item.Id), StringComparer.Ordinal)
        .ToArray();
}

/// <summary>
/// Scenario adapter bridging a feature module (Watermark, StarTrail, ColorGrade, etc.)
/// to the shared standalone modal export window without duplicating rendering pipelines.
/// </summary>
public interface IDesktopExportAdapter : IAsyncDisposable
{
    DesktopExportSnapshot Snapshot { get; }
    event Action? Changed;

    Task UpdateDraftAsync(WMExportDraft draft);
    Task<bool> SetDestinationAsync(WMExportDestinationKind destination);
    Task ToggleItemSelectionAsync(string itemId);
    Task SetAllItemsSelectionAsync(bool selected);
    Task SelectEffectItemsOnlyAsync();
    Task<bool> ApplyUnappliedEditsAsync();
    Task<IReadOnlyList<WMExportItemResult>> StartExportAsync(bool retryFailed, CancellationToken cancellationToken);
    Task CancelExportAsync();
    Task<bool> RevealFolderAsync(string path);
    string? ResolveContainingFolder(string? destinationHandle);
}
