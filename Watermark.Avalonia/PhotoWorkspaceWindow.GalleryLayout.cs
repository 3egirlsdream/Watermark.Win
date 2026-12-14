using System.Diagnostics;
using Avalonia.Controls;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private (GalleryTab Tab, DesktopMediaStrip.ScrollPosition Position)? galleryPositionBeforeEditing;

    private Task SelectAssetAsync(string id)
    {
        inspectedFile = null;
        if (!ShowingGalleryFiles) return SelectWorkspacePhotoAsync(id);
        if (galleryMode && FindVisibleRow(id) is { IsSubAlbum: true, MergeGroup: { } subGroup })
        {
            EnterSubAlbum(subGroup);
            return Task.CompletedTask;
        }
        var targetPath = ResolvePrimaryPhotoPath(id);
        if (!galleryMode) return EditGalleryPhotosAsync([targetPath], selection: checkedPaths.ToArray());
        currentPath = id;
        if (!mediaPane.IsGalleryView && GalleryRecipe(targetPath) is not null) return OpenImageToolAsync(true, pathsOverride: [targetPath]);
        PresentGalleryFiles();
        return Task.CompletedTask;
    }

    private async Task ToggleAssetAsync(string id)
    {
        if (!ShowingGalleryFiles) { await host.Controller.ToggleMediaSelectionAsync(id); return; }
        var members = ExpandRowMemberPaths(id);
        if (!galleryMode)
        {
            var selected = new HashSet<string>(checkedPaths, PhotoGalleryCatalog.Paths);
            if (members.All(selected.Contains))
                foreach (var m in members) selected.Remove(m);
            else
                foreach (var m in members) selected.Add(m);
            await EditGalleryPhotosAsync([ResolvePrimaryPhotoPath(currentPath ?? id)], selection: selected.ToArray());
            return;
        }
        if (members.All(checkedPaths.Contains))
            foreach (var m in members) checkedPaths.Remove(m);
        else
            foreach (var m in members) checkedPaths.Add(m);
        PresentGalleryFiles();
        await RememberChecksAsync();
    }

    private async Task ReturnToGalleryAsync()
    {
        if (imageTool is not null) { await LeaveImageToolAsync(); return; }
        if (openingGalleryPhotos || !CanUseAssetCommands(host.Controller.State)) return;
        if (IsEditingLibraryTemplate && !await ConfirmCloseDirectTemplateEditorAsync()) return;
        DismissTour();
        ClosePhotoOverlays();
        HideAssetHover();
        StopMediaPaneAnimation();
        galleryMode = true;
        mediaPaneVisible = true;
        mediaSignature = null;
        var saved = galleryPositionBeforeEditing;
        galleryPositionBeforeEditing = null;
        ApplyGalleryLayout();
        PresentGalleryFiles();
        if (saved is { } bookmark && activeTab is { } tab && bookmark.Tab.Kind == tab.Kind && bookmark.Tab.Id == tab.Id)
        {
            mediaPane.RestoreScrollPosition(bookmark.Position);
            await ReloadGalleryAsync(updatedMarks: null, keepCurrentRows: true);
        }
        else await ReloadGalleryAsync();
    }

    private void EnterWatermarkWorkspace(bool refresh = true)
    {
        if (!galleryMode) return;
        ClearSubAlbumState();
        galleryPositionBeforeEditing = activeTab is { } tab && mediaPane.VisibleRows.Count > 0
            ? (tab, mediaPane.CaptureScrollPosition(currentPath)) : null;
        var width = mediaPaneHost.Bounds.Width;
        StopMediaPaneAnimation();
        ClosePhotoOverlays();
        galleryMode = false;
        enteredEditor = true;
        mediaPaneVisible = true;
        mediaSignature = null;
        galleryTabs.CloseMenus();
        mediaPane.CloseMenus();
        mediaPane.SetEmptyMessage("暂无素材", "将图片拖到这里，或点击底部导入按钮。");
        ApplyGalleryLayout();
        var target = applicationContent.ColumnDefinitions[0].Width.Value;
        if (width > target && IsVisible && !libraryPage.IsVisible && TryGetPlatformHandle() is { Handle: not 0 }
            && (!OperatingSystem.IsMacOS() || !Platforms.MacOS.MacWindowChrome.PrefersReducedMotion))
        {
            var generation = ++mediaPaneAnimationGeneration;
            var start = Stopwatch.GetTimestamp();
            var column = applicationContent.ColumnDefinitions[0];
            column.MaxWidth = double.PositiveInfinity;
            applicationContent.ColumnDefinitions[2].MinWidth = 0;
            column.Width = new GridLength(width);
            mediaSplitter.IsEnabled = false;
            mediaPaneAnimating = true;
            RequestAnimationFrame(Step);
            void Step(TimeSpan _)
            {
                if (closed || closing || generation != mediaPaneAnimationGeneration) return;
                var t = Math.Clamp(Stopwatch.GetElapsedTime(start).TotalMilliseconds / 220, 0, 1);
                column.Width = new GridLength(target + (width - target) * Math.Pow(1 - t, 3));
                if (t < 1) RequestAnimationFrame(Step);
                else { mediaPaneAnimating = false; ApplyGalleryLayout(); }
            }
        }
        if (refresh) Refresh();
    }

    private void ApplyGalleryLayout()
    {
        var browsing = galleryMode && imageTool is null;
        var left = applicationContent.ColumnDefinitions[0];
        var right = applicationContent.ColumnDefinitions[2];
        var visible = !libraryPage.IsVisible;
        Grid.SetColumn(assetHoverLayer, browsing ? 0 : 2);
        Grid.SetColumnSpan(assetHoverLayer, browsing ? 3 : 1);
        UpdateExternalActions();
        if (imageTool is null)
        {
            mediaPane.ShowGalleryColumns = browsing;
            mediaPane.AllowGalleryView = browsing;
        }
        SyncGalleryOverviewChrome();
        (imageTool?.Inputs ?? mediaPane).IsVisible = mediaPaneHost.IsVisible = visible && (browsing || mediaPaneVisible);
        mediaSplitter.IsEnabled = true;
        mediaSplitter.IsVisible = visible && !browsing && mediaPaneVisible;
        workspacePage.IsVisible = visible && !browsing;
        left.MaxWidth = browsing ? double.PositiveInfinity : MaxMediaPaneWidth;
        left.MinWidth = !browsing && mediaPaneVisible ? MinMediaPaneWidth : 0;
        right.MinWidth = browsing ? 0 : 420;
        right.Width = browsing ? new GridLength(0) : GridLength.Star;
        left.Width = browsing ? GridLength.Star : new GridLength(mediaPaneVisible ? lastExpandedMediaWidth : 0);
        applicationContent.ColumnDefinitions[1].Width = new GridLength(!browsing && mediaPaneVisible ? 1 : 0);
        UpdateWorkspaceColumns(Bounds.Width);
        UpdateSidebarToggleVisual();
        UpdateTitleBarNavigation();
        LayoutPhotoDetails();
        SyncPhotoDetails();
    }
}
