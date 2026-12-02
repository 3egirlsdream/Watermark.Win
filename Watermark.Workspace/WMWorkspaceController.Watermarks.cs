#nullable enable
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public sealed partial class WMWorkspaceController
{
    private WMWorkspaceSession SetTemplateSelection(
        WMWorkspaceSession value,
        string label,
        IReadOnlyList<string> mediaIds,
        WMWorkspaceTemplateSelection selection)
    {
        if (value.WatermarksByMediaId is not { } existing)
        {
            var overrides = new Dictionary<string, string?>(value.TemplateIdsByMediaId, StringComparer.Ordinal);
            foreach (var id in mediaIds) overrides[id] = selection.TemplateId;
            return AppendTransaction(value with { TemplateIdsByMediaId = overrides }, label,
                WMImageOperationKind.Template, mediaIds, selection,
                WMWorkspaceOperationJsonContext.Default.WMWorkspaceTemplateSelection);
        }

        var watermarks = new Dictionary<string, WMWorkspaceTemplateSelection>(existing, StringComparer.Ordinal);
        foreach (var id in mediaIds) watermarks[id] = selection;
        return value with { WatermarksByMediaId = watermarks };
    }

    private static WMWorkspaceSession UpdateMediaMembership(
        WMWorkspaceSession value,
        string label,
        IReadOnlyList<WMWorkspaceOperationAssignment> assignments,
        IReadOnlyList<string> addedMediaIds,
        IReadOnlyList<string> removedMediaIds)
    {
        if (value.WatermarksByMediaId is not { } existing)
        {
            var recorded = AppendStructuralTransaction(value, label, assignments, addedMediaIds, removedMediaIds);
            return MaterializeAtCursor(recorded, recorded.HistoryCursor);
        }

        var activeIds = value.ActiveMediaIds.ToHashSet(StringComparer.Ordinal);
        activeIds.UnionWith(addedMediaIds);
        activeIds.ExceptWith(removedMediaIds);
        var media = value.MediaCatalog.Where(item => activeIds.Contains(item.Id)).ToArray();
        return value with
        {
            Media = media,
            ActiveMediaIds = media.Select(item => item.Id).ToArray(),
            SelectedMediaIds = value.SelectedMediaIds.Where(activeIds.Contains).ToArray(),
            CurrentMediaId = value.CurrentMediaId is { } id && activeIds.Contains(id) ? id : media.FirstOrDefault()?.Id,
            WatermarksByMediaId = existing.Where(item => activeIds.Contains(item.Key))
                .ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal),
            Operations = value.Operations.Concat(assignments.SelectMany(item => item.Operations)).ToArray()
        };
    }
}
