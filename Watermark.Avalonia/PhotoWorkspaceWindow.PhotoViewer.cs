using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly DesktopPhotoViewerOverlay photoViewerOverlay = new(showEmbeddedBackButton: false);
    private readonly DesktopQuickLookOverlay quickLookOverlay = new();

    private bool IsPhotoOverlayOpen => photoViewerOverlay.IsVisible || quickLookOverlay.IsVisible;

    private void ConfigurePhotoViewerAndGallery()
    {
        FKViewMotion.GlobalReduceMotion = () => OperatingSystem.IsMacOS() && Platforms.MacOS.MacWindowChrome.PrefersReducedMotion;

        mediaPane.ViewModeChanged += mode => UpdateBrowser(state => state with { ViewMode = mode });

        var gallery = mediaPane.GalleryView;
        gallery.ConfigureImagePipeline(
            TryAcquireInstantPreview,
            LoadStagePreviewAsync,
            LoadFullResolutionPreviewAsync,
            PrefetchStagePreviewAsync);
        gallery.GetCapabilities = BuildPreviewCapabilities;
        gallery.StripHeightCommitted += height => UpdateBrowser(state => state with { GalleryStripHeight = height });
        gallery.CopyImageRequested += id => _ = RunAsync(() => CopyPreviewStageImageAsync(gallery.Stage));
        gallery.FavoriteRequested += id => _ = RunAsync(() => TogglePhotoFavoriteAsync(id));
        gallery.TagRequested += id => FocusTagEditorForPhoto(id);
        gallery.EditWatermarkRequested += id => _ = RunAsync(() => EditPhotoFromPreviewAsync(id));
        gallery.ColorGradeRequested += id => _ = RunAsync(() => OpenColorGradeFromPreviewAsync(id));
        gallery.DeleteRequested += id => _ = RunAsync(() => DeletePhotoFromPreviewAsync(id));
        gallery.RevealRequested += id => RevealPhotoFromPreview(id);
        gallery.OpenDefaultRequested += id => OpenDefaultPhotoFromPreview(id);
        gallery.CopyPathRequested += id => _ = RunAsync(() => CopyPhotoPathFromPreviewAsync(id));

        photoViewerOverlay.ConfigureImagePipeline(
            TryAcquireInstantPreview,
            LoadStagePreviewAsync,
            LoadFullResolutionPreviewAsync,
            PrefetchStagePreviewAsync);
        photoViewerOverlay.ReduceMotion = mediaPane.ReducePhotoMotion;
        photoViewerOverlay.GetCapabilities = BuildPreviewCapabilities;
        photoViewerOverlay.CurrentPhotoChanged += OnOverlayPhotoChanged;
        photoViewerOverlay.CopyImageRequested += id => _ = RunAsync(() => CopyPreviewStageImageAsync(photoViewerOverlay.Stage));
        photoViewerOverlay.FavoriteRequested += id => _ = RunAsync(() => TogglePhotoFavoriteAsync(id));
        photoViewerOverlay.TagRequested += id =>
        {
            FocusTagEditorForPhoto(id);
            LayoutPhotoDetails();
        };
        photoViewerOverlay.EditWatermarkRequested += id => _ = RunAsync(() => EditPhotoFromPreviewAsync(id));
        photoViewerOverlay.ColorGradeRequested += id => _ = RunAsync(() => OpenColorGradeFromPreviewAsync(id));
        photoViewerOverlay.InfoRequested += () => SetDetailsOpen(!browser.InfoOpen);
        photoViewerOverlay.DeleteRequested += id => _ = RunAsync(() => DeletePhotoFromPreviewAsync(id));
        photoViewerOverlay.RevealRequested += RevealPhotoFromPreview;
        photoViewerOverlay.OpenDefaultRequested += OpenDefaultPhotoFromPreview;
        photoViewerOverlay.CopyPathRequested += id => _ = RunAsync(() => CopyPhotoPathFromPreviewAsync(id));
        photoViewerOverlay.Closed += () =>
        {
            UpdateTitleBarNavigation();
            LayoutPhotoDetails();
            SyncPhotoDetails();
        };

        quickLookOverlay.ConfigureImagePipeline(
            TryAcquireInstantPreview,
            LoadStagePreviewAsync,
            LoadFullResolutionPreviewAsync,
            PrefetchStagePreviewAsync);
        quickLookOverlay.ReduceMotion = mediaPane.ReducePhotoMotion;
        quickLookOverlay.GetCapabilities = BuildPreviewCapabilities;
        quickLookOverlay.CurrentPhotoChanged += OnOverlayPhotoChanged;
        quickLookOverlay.OpenInViewerRequested += id =>
        {
            quickLookOverlay.Close();
            OpenPhotoViewer(id);
        };
        quickLookOverlay.CopyImageRequested += id => _ = RunAsync(() => CopyPreviewStageImageAsync(quickLookOverlay.Stage));
        quickLookOverlay.FavoriteRequested += id => _ = RunAsync(() => TogglePhotoFavoriteAsync(id));
        quickLookOverlay.TagRequested += id =>
        {
            quickLookOverlay.Close();
            FocusTagEditorForPhoto(id);
        };
        quickLookOverlay.EditWatermarkRequested += id => _ = RunAsync(() => EditPhotoFromPreviewAsync(id));
        quickLookOverlay.ColorGradeRequested += id => _ = RunAsync(() => OpenColorGradeFromPreviewAsync(id));
        quickLookOverlay.DeleteRequested += id => _ = RunAsync(() => DeletePhotoFromPreviewAsync(id));
        quickLookOverlay.RevealRequested += RevealPhotoFromPreview;
        quickLookOverlay.OpenDefaultRequested += OpenDefaultPhotoFromPreview;
        quickLookOverlay.CopyPathRequested += id => _ = RunAsync(() => CopyPhotoPathFromPreviewAsync(id));
        quickLookOverlay.Closed += () => SyncPhotoDetails();

        AddHandler(KeyDownEvent, HandlePreviewTunnelKeyDown, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private string ResolveVisibleRowId(IReadOnlyList<DesktopAssetRow> rows, string idOrPath)
    {
        for (var i = 0; i < rows.Count; i++)
            if (string.Equals(rows[i].Id, idOrPath, StringComparison.Ordinal))
                return rows[i].Id;
        for (var i = 0; i < rows.Count; i++)
            if (rows[i].WorkspaceMedia is { } media && PhotoGalleryCatalog.Paths.Equals(OriginalPath(media), idOrPath))
                return rows[i].Id;
        return idOrPath;
    }

    private IReadOnlyList<DesktopAssetRow> PreviewableVisibleRows() =>
        mediaPane.VisibleRows.Where(r => !r.IsSubAlbum).ToArray();

    internal void OpenPhotoViewer(string id)
    {
        if (closing || closed || libraryPage.IsVisible || imageTool is not null) return;
        if (galleryMode && FindVisibleRow(id) is { IsSubAlbum: true, MergeGroup: { } subGroup })
        {
            EnterSubAlbum(subGroup);
            return;
        }
        var rows = PreviewableVisibleRows();
        if (rows.Count == 0) return;
        var targetId = ResolveVisibleRowId(rows, id);
        DismissTour();
        HideAssetHover();
        previewPane.EndComparison();
        CloseTitleBarMenus();
        accountButton.Close();
        mediaPane.CloseMenus();
        quickLookOverlay.Close();
        photoViewerOverlay.Open(rows, targetId);
        UpdateTitleBarNavigation();
        LayoutPhotoDetails();
        SyncPhotoDetails();
    }

    internal void OpenQuickLookForPhoto(string id)
    {
        if (closing || closed || libraryPage.IsVisible || imageTool is not null) return;
        if (galleryMode && FindVisibleRow(id) is { IsSubAlbum: true, MergeGroup: { } subGroup })
        {
            EnterSubAlbum(subGroup);
            return;
        }
        var rows = PreviewableVisibleRows();
        if (rows.Count == 0) return;
        var targetId = ResolveVisibleRowId(rows, id);
        DismissTour();
        HideAssetHover();
        mediaPane.CloseMenus();
        quickLookOverlay.Open(rows, targetId);
    }

    private void ClosePhotoOverlays()
    {
        quickLookOverlay.Close();
        photoViewerOverlay.Close();
    }

    private void SyncOpenPhotoOverlays()
    {
        if (quickLookOverlay.IsVisible || photoViewerOverlay.IsVisible)
        {
            var rows = PreviewableVisibleRows();
            if (quickLookOverlay.IsVisible) quickLookOverlay.SyncRows(rows);
            if (photoViewerOverlay.IsVisible) photoViewerOverlay.SyncRows(rows);
        }
        if (mediaPane.IsGalleryView) mediaPane.GalleryView.RefreshActionBar();
    }

    private void OnOverlayPhotoChanged(string id)
    {
        inspectedFile = null;
        if (ShowingGalleryFiles)
        {
            if (!PhotoGalleryCatalog.Paths.Equals(currentPath, id))
            {
                currentPath = id;
                if (galleryMode) PresentGalleryFiles();
            }
        }
        else if (host.Controller.State.CurrentMediaId != id)
        {
            _ = RunAsync(() => SelectWorkspacePhotoAsync(id));
        }
        SyncPhotoDetails();
    }

    private string? ActivePreviewTargetId()
    {
        var visible = mediaPane.VisibleRows;
        if (visible.Count == 0) return null;
        if (ShowingGalleryFiles)
        {
            if (mediaPane.IsGalleryView && mediaPane.GalleryView.CurrentPhotoId is { } galleryCurrent
                && visible.Any(r => PhotoGalleryCatalog.Paths.Equals(r.Id, galleryCurrent)))
                return galleryCurrent;
            if (currentPath is not null && visible.Any(r => PhotoGalleryCatalog.Paths.Equals(r.Id, currentPath)))
                return currentPath;
            if (mediaPane.SelectedVisibleRows.FirstOrDefault() is { } selected)
                return selected.Id;
            return visible[0].Id;
        }
        if (host.Controller.State.CurrentMediaId is { } mediaId && visible.Any(r => r.Id == mediaId))
            return mediaId;
        return visible[0].Id;
    }

    private bool IsBlockedForPreviewShortcuts() =>
        externalDialog is not null || galleryNameOpen || galleryManager is not null || choosingImportGallery
        || closed || closing || libraryPage.IsVisible || editingApplied || appliedSession.IsBusy || appliedLayers.IsBusy
        || imageTool is not null || appliedAssetEditor is not null
        || exportDialog is { IsVisible: true }
        || directTemplateExitDialog is { IsOpen: true } || posterAssignmentDialog is { IsOpen: true }
        || accountDialog is { IsOpen: true } || membershipDialog is { IsOpen: true } || templateUploadDialog is { IsOpen: true }
        || confirmationDialog is { IsOpen: true } || commonImageDialog is { IsOpen: true };

    private static bool IsInsideEditableOrInteractiveInput(object? source) =>
        source is Control control && (control is TextBox or NumericUpDown or ComboBox or Slider or RangeBase
            || control.GetVisualAncestors().Any(v => v is TextBox or NumericUpDown or ComboBox or Slider or RangeBase));

    private void HandlePreviewTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || IsBlockedForPreviewShortcuts()) return;

        if (quickLookOverlay.IsVisible)
        {
            if (quickLookOverlay.TryHandleKeyDown(e)) return;
            if (ShowingGalleryFiles && CanUseAssetCommands(host.Controller.State) && e.KeyModifiers == KeyModifiers.None
                && e.Key is Key.P or Key.X or Key.U or Key.F or (>= Key.D0 and <= Key.D9) or (>= Key.NumPad0 and <= Key.NumPad9))
            {
                e.Handled = true;
                _ = RunAsync(async () =>
                {
                    await ApplyCullKeyAsync(e.Key);
                    quickLookOverlay.RefreshState();
                });
            }
            return;
        }

        if (photoViewerOverlay.IsVisible)
        {
            if (IsInsideEditableOrInteractiveInput(e.Source)) return;
            if (photoViewerOverlay.TryHandleKeyDown(e)) return;
            if (ShowingGalleryFiles && CanUseAssetCommands(host.Controller.State) && e.KeyModifiers == KeyModifiers.None
                && e.Key is Key.P or Key.X or Key.U or Key.F or (>= Key.D0 and <= Key.D9) or (>= Key.NumPad0 and <= Key.NumPad9))
            {
                e.Handled = true;
                _ = RunAsync(async () =>
                {
                    await ApplyCullKeyAsync(e.Key);
                    photoViewerOverlay.RefreshState();
                });
            }
            return;
        }

        if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None)
        {
            if (IsInsideEditableOrInteractiveInput(e.Source)) return;
            if (e.Source is Visual visual && visual.GetVisualAncestors().Any(v => v is global::Avalonia.Controls.ContextMenu or Popup)) return;
            if (ShowingGalleryOverview) return;
            if (!galleryMode && !(e.Source is Visual src && src.GetVisualAncestors().Contains(mediaPane))) return;
            if (ActivePreviewTargetId() is { } targetId)
            {
                e.Handled = true;
                OpenQuickLookForPhoto(targetId);
            }
            return;
        }

        if (galleryMode && !ShowingGalleryOverview && mediaPane.IsGalleryView && !IsInsideEditableOrInteractiveInput(e.Source))
        {
            if (mediaPane.GalleryView.TryHandleKeyDown(e))
                return;
        }
    }

    // --- Shared rendering & cache pipeline adapters (zero parallel decoders) ---

    private NativePreviewBitmapCache.Lease? TryAcquireInstantPreview(DesktopAssetRow row)
    {
        if (closing || closed || row.Offline) return null;
        if (row.WorkspaceMedia is { } media)
        {
            if (host.Controller.GetMediaPreviewUrl(media.Id) is { } url)
            {
                return previewPixels.TryAcquireCachedPhoto(url, PhotoPreviewStage.StagePreviewEdge)
                    ?? thumbnails.TryAcquireCachedPhoto(url, mediaPane.ThumbnailPixels)
                    ?? thumbnails.TryAcquireCachedPhoto(url, 160);
            }
            return null;
        }
        if (row.ThumbnailKey is not { } key) return null;
        return galleryThumbnails.TryAcquireCachedPhoto(key, PhotoPreviewStage.StagePreviewEdge)
            ?? galleryThumbnails.TryAcquireCachedPhoto(key, mediaPane.ThumbnailPixels)
            ?? galleryThumbnails.TryAcquireCachedPhoto(key, 160);
    }

    private async Task<NativePreviewBitmapCache.Lease?> LoadStagePreviewAsync(DesktopAssetRow row, int edge, CancellationToken token)
    {
        if (closing || closed || row.Offline || ExternalOffline) return null;
        var state = host.Controller.State;
        var media = row.WorkspaceMedia ?? state.Media.FirstOrDefault(m =>
            MatchesGalleryVersion(m) && PhotoGalleryCatalog.Paths.Equals(OriginalPath(m), row.Id));

        if (media is not null && !galleryMode)
            return await Task.Run(() => host.Controller.ReadMediaPreviewAsync(media.Id, state.SessionGeneration, previewPixels.Acquire, token), token);

        if (media is not null && host.Controller.GetMediaPreviewUrl(media.Id) is { } originalUrl)
            return await Task.Run(() => previewPixels.Acquire(originalUrl, () => host.Surfaces.OpenRead(originalUrl)), token);

        return await LoadGalleryPhotoAsync(row, edge, token);
    }

    private async Task<NativePreviewBitmapCache.Lease?> LoadFullResolutionPreviewAsync(DesktopAssetRow row, CancellationToken token)
    {
        if (closing || closed || row.Offline || ExternalOffline) return null;
        var state = host.Controller.State;
        var media = row.WorkspaceMedia ?? state.Media.FirstOrDefault(m =>
            MatchesGalleryVersion(m) && PhotoGalleryCatalog.Paths.Equals(OriginalPath(m), row.Id));

        if (media is not null && !galleryMode)
            return await Task.Run(() => host.Controller.ReadMediaPreviewAsync(media.Id, state.SessionGeneration, previewPixels.Acquire, token), token);

        if (media is not null && host.Controller.GetMediaPreviewUrl(media.Id) is { } originalUrl)
            return await Task.Run(() => previewPixels.Acquire(originalUrl, () => host.Surfaces.OpenRead(originalUrl)), token);

        return await Task.Run(() => host.GalleryPhotos.ReadAsync(ResolvePrimaryPhotoPath(row.Id), state.SessionGeneration, null, previewPixels.Acquire, token), token);
    }

    private async Task PrefetchStagePreviewAsync(DesktopAssetRow row, CancellationToken token)
    {
        if (closing || closed || row.Offline || ExternalOffline || row.WorkspaceMedia is not null) return;
        using var lease = await LoadGalleryPhotoAsync(row, PhotoPreviewStage.StagePreviewEdge, token);
    }

    // --- Shared action callbacks ---

    private PhotoPreviewHostCapabilities BuildPreviewCapabilities(DesktopAssetRow row)
    {
        var path = ResolveLocalPhotoPath(row);
        var hasLocal = path is not null && File.Exists(path);
        var canCommands = CanUseAssetCommands(host.Controller.State) && !openingGalleryPhotos;
        var canGalleryActions = galleryMode && !ExternalOffline && canCommands && !row.Offline;
        var canTrash = hasLocal && !IsExternal && !ProtectedFile(path!) && (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows());

        return new PhotoPreviewHostCapabilities
        {
            CanEditWatermark = canGalleryActions,
            CanColorGrade = canGalleryActions,
            CanFavorite = ShowingGalleryFiles && !ExternalOffline && canCommands,
            CanTag = ShowingGalleryFiles && !ExternalOffline && canCommands,
            CanDelete = canCommands && (canTrash || (!IsExternal && ShowingGalleryFiles)),
            CanReveal = hasLocal,
            CanOpenDefault = hasLocal,
            CanCopyPath = hasLocal && Clipboard is not null,
            CanCopyImage = !row.Offline && Clipboard is not null,
            InfoVisible = browser.InfoOpen
        };
    }

    private string? ResolveLocalPhotoPath(DesktopAssetRow row)
    {
        if (row.WorkspaceMedia is { } media)
        {
            var original = OriginalPath(media);
            if (original is not null && Path.IsPathFullyQualified(original)) return original;
            return Path.IsPathFullyQualified(media.Artifact.FilePath) ? media.Artifact.FilePath : null;
        }
        return Path.IsPathFullyQualified(row.Id) ? row.Id : null;
    }

    private async Task CopyPreviewStageImageAsync(PhotoPreviewStage stage)
    {
        if (Clipboard is not { } clipboard) return;
        var pngBytes = await Task.Run(stage.EncodeCurrentImageAsPng);
        if (pngBytes is not { Length: > 0 } || closed || closing) return;
        var tempPath = Path.Combine(Path.GetTempPath(), $"watermark-copy-{Guid.NewGuid():N}.png");
        try
        {
            await File.WriteAllBytesAsync(tempPath, pngBytes);
            await CopyOriginalFilesAsync([tempPath]);
            if (!closed) ShowToast("已复制图片到剪贴板");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!closed) ShowToast($"复制图片失败：{ex.Message}", true);
        }
    }

    private async Task TogglePhotoFavoriteAsync(string id)
    {
        if (!ShowingGalleryFiles || ExternalOffline) return;
        currentPath = id;
        await ApplyCullKeyAsync(Key.F);
        SyncOpenPhotoOverlays();
    }

    private void FocusTagEditorForPhoto(string id)
    {
        inspectedFile = (BrowserSelection, id);
        SetDetailsOpen(true);
        details.FocusTagEditorWhenReady();
    }

    private async Task EditPhotoFromPreviewAsync(string id)
    {
        ClosePhotoOverlays();
        if (ShowingGalleryFiles && galleryMode)
            await EditGalleryPhotosAsync([id]);
    }

    private async Task OpenColorGradeFromPreviewAsync(string id)
    {
        ClosePhotoOverlays();
        if (ShowingGalleryFiles && galleryMode)
            await OpenImageToolAsync(true, id);
    }

    private async Task DeletePhotoFromPreviewAsync(string id)
    {
        var targets = ExpandSyncedPairPaths(id).Where(indexedGalleryFiles.ContainsKey).ToArray();
        if (ShowingGalleryFiles && targets.Length > 0)
        {
            if (!IsExternal && targets.All(p => !ProtectedFile(p)) && (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows()))
            {
                await TrashOriginalsAsync(targets, p => ShowingGalleryFiles && Path.IsPathFullyQualified(p) && !ProtectedFile(p));
            }
            else if (!IsExternal)
            {
                await RemoveGalleryFilesAsync(targets);
            }
            SyncOpenPhotoOverlays();
        }
    }

    private void RevealPhotoFromPreview(string id)
    {
        var row = mediaPane.VisibleRows.FirstOrDefault(r => r.Id == id);
        if (row is not null && ResolveLocalPhotoPath(row) is { } path && File.Exists(path))
            GalleryFileActions.Reveal(path);
    }

    private void OpenDefaultPhotoFromPreview(string id)
    {
        var row = mediaPane.VisibleRows.FirstOrDefault(r => r.Id == id);
        if (row is not null && ResolveLocalPhotoPath(row) is { } path && File.Exists(path))
            GalleryFileActions.Open(path);
    }

    private async Task CopyPhotoPathFromPreviewAsync(string id)
    {
        var row = mediaPane.VisibleRows.FirstOrDefault(r => r.Id == id);
        if (row is not null && ResolveLocalPhotoPath(row) is { } path && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(path);
            if (!closed) ShowToast("已复制文件路径");
        }
    }
}
