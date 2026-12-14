using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private DesktopGalleryImageTool? imageTool;
    private readonly IWMExportSink? imageToolExportSink;
    private Control galleryPane = null!;
    private bool leavingImageTool;
    private Vector imageToolGalleryOffset;

    private string[] ImageToolPaths(bool color, string? clicked = null)
    {
        if (!galleryMode || activeTab is null || ExternalOffline) return [];
        var selected = checkedPaths.Where(p => mediaPane.InFilter(p) && indexedGalleryFiles.ContainsKey(p)).ToArray();
        var current = clicked ?? currentPath;
        if (color && current is not null && indexedGalleryFiles.ContainsKey(current) && mediaPane.InFilter(current) &&
            (selected.Length == 0 || clicked is not null && !selected.Contains(current, PhotoGalleryCatalog.Paths)))
            return [current];
        if (current is not null && selected.Contains(current, PhotoGalleryCatalog.Paths))
            return [current, .. selected.Where(p => !PhotoGalleryCatalog.Paths.Equals(p, current))];
        return clicked is null ? selected : [];
    }

    private async Task OpenImageToolAsync(bool color, string? clicked = null, string[]? pathsOverride = null, string? presetId = null)
    {
        if (imageTool is not null || openingGalleryPhotos || !CanUseAssetCommands(host.Controller.State)) return;
        var paths = pathsOverride ?? ImageToolPaths(color, clicked);
        if (paths.Length < (color ? 1 : 2)) return;
        DismissTour();
        HideAssetHover();
        CloseTitleBarMenus();
        imageToolGalleryOffset = mediaPane.Scroller.Offset;
        var tool = new DesktopGalleryImageTool(color, activeGallery is { External: null } gallery ? gallery.Id : null,
            imageToolExportSink, () => PickWorkspacePhotosAsync("选择调色参考图", false), () => OpenExportDialogAsync(), action => RunAsync(action));
        StopMediaPaneAnimation();
        mediaPane.CloseMenus();
        imageTool = tool;
        tool.Inputs.SetAppearance(mediaPane.Appearance);
        tool.Inputs.ReadGalleryRatio = (row, allowDecode, token) => ReadGalleryRatioAsync(row, tool.Inputs.ThumbnailPixels, allowDecode, token);
        tool.BindInputs(paths.Select(path => indexedGalleryFiles[path].Row).ToArray(),
            (row, token) => LoadGalleryPhotoAsync(row, tool.Inputs.ThumbnailPixels, token),
            row => row.ThumbnailKey is { } key ? galleryThumbnails.TryAcquireCachedPhoto(key, tool.Inputs.ThumbnailPixels) : null);
        mediaPaneHost.Child = tool.Inputs;
        mediaPaneVisible = true;
        previewPane.SetImageToolContent(tool.PreviewSurface);
        appliedComponents.IsVisible = collageSidebar.IsVisible = canvasPhotoActionsBar.IsVisible = canvasPhotoActions.IsVisible = appliedCanvas.IsVisible = recoveryControls.IsVisible = false;
        watermarkActions.IsVisible = appliedSettings.IsVisible = false;
        workspaceInspector.Children.Add(tool);
        tool.AvailabilityChanged += PresentImageTool;
        ApplyGalleryLayout();
        PresentImageTool();
        try
        {
            var saved = color ? BindGalleryColorEdits(tool, paths) : null;
            await tool.InitializeAsync(paths, saved);
            if (presetId is not null) await tool.ApplyGalleryPresetAsync(presetId);
        }
        catch
        {
            if (ReferenceEquals(imageTool, tool)) await LeaveImageToolAsync();
            throw;
        }
    }

    private void PresentImageTool()
    {
        if (imageTool is not { } tool || leavingImageTool) return;
        var state = tool.Host.Controller.State;
        importProgressOverlay.Present(tool.ImportProgress, state.SessionGeneration, tool);
        previewPane.IsVisible = true;
        previewPane.Present(state.CurrentMediaId, state.PreviewUrl is not null || state.PreviewPresentation.BaseUrl is not null,
            tool.ToolTitle, tool.IsBusy, state.IsComparingOriginal, tool.IsColor && tool.Ready,
            splitCompareAvailable: tool.IsColor && tool.Ready, splitCompareActive: tool.IsSplitComparing);
        UpdateTitleBarNavigation();
    }

    private async Task LeaveImageToolAsync()
    {
        if (imageTool is not { } tool || leavingImageTool || exportDialog is not null) return;
        leavingImageTool = true;
        try
        {
            tool.AvailabilityChanged -= PresentImageTool;
            StopMediaPaneAnimation();
            previewPane.SetImageToolContent(null);
            workspaceInspector.Children.Remove(tool);
            await tool.DisposeAsync();
        }
        finally
        {
            imageTool = null;
            leavingImageTool = false;
            if (!closing && !closed)
            {
                mediaPaneHost.Child = galleryPane;
                mediaPaneVisible = true;
                ApplyGalleryLayout();
                Refresh();
                PresentGalleryFiles();
                mediaPaneHost.UpdateLayout();
                mediaPane.Scroller.Offset = imageToolGalleryOffset;
            }
        }
    }

    private async Task RegisterToolOutputsAsync(string galleryId, IReadOnlyList<WMExportItemResult> results)
    {
        var files = results.Where(r => r.Status == WMExportItemStatus.Succeeded)
            .Select(r => r.DestinationHandle).OfType<string>().Where(File.Exists)
            .Distinct(PhotoGalleryCatalog.Paths).ToArray();
        if (files.Length == 0) return;
        var gallery = galleries.FirstOrDefault(g => g.Id == galleryId && g.External is null);
        if (gallery is null) return;
        var sources = files.Select(p => new WMPhotoImportSource(Path.GetFileName(p),
            _ => Task.FromResult<Stream>(File.OpenRead(p)), localPath: p)).ToArray();
        await ImportIntoGalleryAsync(gallery, sources, openFromOverview: false);
    }

    private async Task HandleImageToolKeyAsync(KeyEventArgs e, DesktopGalleryImageTool tool)
    {
        var command = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        if (command && e.Key == Key.E)
        {
            e.Handled = true;
            await RunAsync(() => OpenExportDialogAsync());
        }
        else if (command && e.Key == Key.OemBackslash)
        {
            e.Handled = true;
            ToggleMediaPane();
        }
        else if (command && e.Key is Key.Z or Key.Y && e.Source is not TextBox)
        {
            e.Handled = true;
            await RunAsync(() => tool.MoveHistoryAsync(e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift)));
        }
        else if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            if (e.Source is TextBox or NumericUpDown) return;
            e.Handled = true;
            if (tool.TryCloseDropDown()) return;
            var state = tool.Host.Controller.State;
            if (state.CanCancel || state.ActiveJob.CanCancel || state.ColorGradeTool.ReferenceImportPending)
                await RunAsync(tool.Host.Controller.CancelActiveJobAsync);
            else if (!tool.IsBusy)
                await RunAsync(LeaveImageToolAsync);
        }
    }
}
