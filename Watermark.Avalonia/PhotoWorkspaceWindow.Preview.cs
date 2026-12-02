using Avalonia.Controls;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private async Task HoldComparisonAsync(bool active)
    {
        if (active)
        {
            if (closing || closed || editingApplied || appliedCanvas.IsInteracting || appliedSession.Editor?.IsTransactionActive == true) return;
            var state = host.Controller.State;
            if (state.CurrentMediaId is null || heldComparison is not null) return;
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
        await PresentPhotoMetadataAsync(media);
    }

    private async Task ShowFileMetadataAsync(string path)
    {
        var result = await new WMMetadataExtractorReader().ReadAsync(path);
        if (closing || closed) return;
        await PresentPhotoMetadataAsync(new WMWorkspaceMedia
        {
            Id = path, OriginalReference = path, DisplayName = Path.GetFileName(path),
            Artifact = new WMImageArtifact { Id = path, FilePath = path, Metadata = result.Metadata,
                Width = result.Metadata.Width ?? 0, Height = result.Metadata.Height ?? 0,
                Exif = result.ToCompatibilityExifDictionary() }
        });
    }

    private async Task PresentPhotoMetadataAsync(WMWorkspaceMedia media)
    {
        if (metadataWindow is not null) return;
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
