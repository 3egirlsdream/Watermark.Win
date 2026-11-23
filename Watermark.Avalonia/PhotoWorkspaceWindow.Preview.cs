using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private async Task HoldComparisonAsync(bool active)
    {
        if (active)
        {
            if (closing || closed || editingApplied || appliedCanvas.IsInteracting || appliedSession.Editor?.IsTransactionActive == true) return;
            var state = host.Controller.State;
            if (state.CurrentMediaId is null || state.TransientEditMode == WMWorkspaceMode.Crop || heldComparison is not null) return;
            heldComparison = (state.SessionId, state.SessionGeneration, state.CurrentMediaId, state.IsComparingOriginal);
            await RunAsync(() => host.Controller.SetCompareOriginalAsync(true));
        }
        else if (heldComparison is { } held)
        {
            heldComparison = null; var current = host.Controller.State;
            var restore = held.Session == current.SessionId && held.Generation == current.SessionGeneration && held.Media == current.CurrentMediaId && held.Restore;
            await RunAsync(() => host.Controller.SetCompareOriginalAsync(restore));
        }
    }

    private async Task ShowPhotoMetadataAsync()
    {
        if (metadataWindow is { IsVisible: true } existing) { existing.Activate(); return; }
        if (host.Controller.State.CurrentMedia is not { } media) return;
        previewPane.EndComparison();
        var dialog = new PhotoMetadataWindow(media) { Width = Math.Min(640, Math.Max(360, ClientSize.Width - 80)), Height = Math.Min(580, Math.Max(260, ClientSize.Height - 80)) };
        metadataWindow = dialog;
        try { await dialog.ShowDialog(this); }
        finally { if (ReferenceEquals(metadataWindow, dialog)) metadataWindow = null; }
    }
}
