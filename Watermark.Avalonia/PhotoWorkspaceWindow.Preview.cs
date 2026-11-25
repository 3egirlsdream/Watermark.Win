using Avalonia.Controls;
using Avalonia.VisualTree;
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
        if (closed || closing) return;
        if (metadataWindow is { IsVisible: true } existing) { existing.Activate(); return; }
        if (host.Controller.State.CurrentMedia is not { } media) return;
        var origin = FocusManager?.GetFocusedElement() as Control;
        previewPane.EndComparison();
        var dialog = new PhotoMetadataWindow(media);
        metadataWindow = dialog;
        try { await dialog.ShowInWorkbenchAsync(this); }
        finally
        {
            if (ReferenceEquals(metadataWindow, dialog)) metadataWindow = null;
            if (!closed && !closing && origin is { IsEffectivelyEnabled: true, IsEffectivelyVisible: true }
                && origin.GetVisualRoot() == this)
                origin.Focus();
        }
    }
}
