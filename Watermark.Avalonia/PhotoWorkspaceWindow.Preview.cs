using Avalonia.Controls;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private MenuItem CreatePhotoComparisonCommand(bool contextSelected = true)
    {
        var pair = contextSelected ? mediaPane.SelectedVisibleRows.Take(2).ToArray() : [];
        var state = host.Controller.State;
        var tab = activeTab;
        var inGallery = galleryMode;
        var command = MoreCommand("对比照片", "columns", async () =>
        {
            if (ExternalOffline || pair.Length != 2 || !IsWorkspaceContextCurrent(state) ||
                activeTab != tab || galleryMode != inGallery) return;
            var window = new PhotoComparisonWindow(pair[0].DisplayName, pair[1].DisplayName);
            await window.ShowForAsync(this, (index, token) => LoadPhotoAsync(pair[index], token));
        });
        command.IsEnabled = !ExternalOffline && pair.Length == 2;
        return command;

        async Task<NativePreviewBitmapCache.Lease?> LoadPhotoAsync(DesktopAssetRow row, CancellationToken token)
        {
            var media = row.WorkspaceMedia ?? state.Media.FirstOrDefault(m =>
                MatchesGalleryVersion(m) && Galleries.PhotoGalleryCatalog.Paths.Equals(OriginalPath(m), row.Id));
            if (media is not null && !inGallery)
                return await Task.Run(() => host.Controller.ReadMediaPreviewAsync(media.Id, state.SessionGeneration, previewPixels.Acquire, token), token);
            if (media is not null && host.Controller.GetMediaPreviewUrl(media.Id) is { } originalUrl)
                return await Task.Run(() => previewPixels.Acquire(originalUrl, () => host.Surfaces.OpenRead(originalUrl)), token);
            if (inGallery && WMImageImportService.IsRaw(row.Id)
                && await LoadGalleryPhotoAsync(row, 1600, token, embeddedOnly: true) is { } cameraPreview)
                return cameraPreview;
            return await Task.Run(() => host.GalleryPhotos.ReadAsync(row.Id, state.SessionGeneration, null, previewPixels.Acquire, token), token);
        }
    }

    private async Task HoldComparisonAsync(bool active)
    {
        if (imageTool is { } tool) { await RunAsync(() => tool.CompareAsync(active)); return; }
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
}
