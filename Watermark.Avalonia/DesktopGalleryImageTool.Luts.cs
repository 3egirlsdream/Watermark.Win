using Avalonia.Controls;
using Avalonia.Media;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

internal sealed partial class DesktopGalleryImageTool
{
    private readonly TextBlock lutSpace = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    public event Action<IReadOnlyDictionary<string, string?>>? ColorAssignmentsChanged;

    private Task RestoreColorAssignmentsAsync(IReadOnlyDictionary<string, string>? recipes)
    {
        if (recipes is null || recipes.Count == 0) return Task.CompletedTask;
        var byId = recipes.Where(pair => inputIds.ContainsKey(pair.Key))
            .ToDictionary(pair => inputIds[pair.Key], pair => pair.Value);
        return controller.RestoreGalleryColorAssignmentsAsync(byId, lifetime.Token);
    }

    public async Task ApplyGalleryPresetAsync(string id)
    {
        await controller.PreviewColorPresetAsync(id, lifetime.Token);
        await ApplyColorAsync(WMApplyScope.Selected);
    }

    public async Task MoveHistoryAsync(bool forward)
    {
        var cursor = controller.State.HistoryCursor;
        await MoveHistoryCoreAsync(forward);
        if (IsColor && controller.State.HistoryCursor != cursor) PublishColorAssignments();
    }

    private void PublishColorAssignments()
    {
        if (ColorAssignmentsChanged is not { } publish) return;
        var committed = controller.GetGalleryColorAssignments();
        publish(inputIds.ToDictionary(pair => pair.Key, pair => committed.GetValueOrDefault(pair.Value), PhotoGalleryCatalog.Paths));
    }
}
