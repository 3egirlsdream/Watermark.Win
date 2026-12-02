using System.Diagnostics;
using Avalonia.Controls;
using Watermark.Avalonia.Galleries;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private Task SelectAssetAsync(string id)
    {
        inspectedFile = null;
        if (!ShowingGalleryFiles) return SelectWorkspacePhotoAsync(id);
        if (!galleryMode) return EditGalleryPhotosAsync([id], selection: checkedPaths.ToArray());
        currentPath = id;
        PresentGalleryFiles();
        return Task.CompletedTask;
    }

    private async Task ToggleAssetAsync(string id)
    {
        if (!ShowingGalleryFiles) { await host.Controller.ToggleMediaSelectionAsync(id); return; }
        if (!galleryMode)
        {
            var selected = new HashSet<string>(checkedPaths, PhotoGalleryCatalog.Paths);
            if (!selected.Remove(id)) selected.Add(id);
            await EditGalleryPhotosAsync([currentPath ?? id], selection: selected.ToArray());
            return;
        }
        if (!checkedPaths.Remove(id)) checkedPaths.Add(id);
        PresentGalleryFiles();
        await RememberChecksAsync();
    }

    private async Task ReturnToGalleryAsync()
    {
        if (openingGalleryPhotos || !CanUseAssetCommands(host.Controller.State)) return;
        if (IsEditingLibraryTemplate && !await ConfirmCloseDirectTemplateEditorAsync()) return;
        DismissTour();
        HideAssetHover();
        StopMediaPaneAnimation();
        galleryMode = true;
        mediaPaneVisible = true;
        mediaSignature = null;
        ApplyGalleryLayout();
        PresentGalleryFiles();
        await ReloadGalleryAsync();
    }

    private void EnterWatermarkWorkspace(bool refresh = true)
    {
        if (!galleryMode) return;
        var width = mediaPaneHost.Bounds.Width;
        StopMediaPaneAnimation();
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
        var left = applicationContent.ColumnDefinitions[0];
        var right = applicationContent.ColumnDefinitions[2];
        var visible = !libraryPage.IsVisible;
        Grid.SetColumn(assetHoverLayer, galleryMode ? 0 : 2);
        Grid.SetColumnSpan(assetHoverLayer, galleryMode ? 3 : 1);
        galleryToolbar.IsVisible = galleryMode;
        UpdateExternalActions();
        mediaPane.ShowGalleryColumns = galleryMode;
        galleryOverview.IsVisible = ShowingGalleryOverview;
        mediaPane.IsVisible = mediaPaneHost.IsVisible = visible && (galleryMode || mediaPaneVisible);
        mediaSplitter.IsEnabled = true;
        mediaSplitter.IsVisible = visible && !galleryMode && mediaPaneVisible;
        workspacePage.IsVisible = visible && !galleryMode;
        left.MaxWidth = galleryMode ? double.PositiveInfinity : MaxMediaPaneWidth;
        left.MinWidth = !galleryMode && mediaPaneVisible ? MinMediaPaneWidth : 0;
        right.MinWidth = galleryMode ? 0 : 420;
        right.Width = galleryMode ? new GridLength(0) : GridLength.Star;
        left.Width = galleryMode ? GridLength.Star : new GridLength(mediaPaneVisible ? lastExpandedMediaWidth : 0);
        applicationContent.ColumnDefinitions[1].Width = new GridLength(!galleryMode && mediaPaneVisible ? 1 : 0);
        UpdateWorkspaceColumns(Bounds.Width);
        UpdateSidebarToggleVisual();
        UpdateTitleBarNavigation();
        LayoutPhotoDetails();
        SyncPhotoDetails();
    }
}
