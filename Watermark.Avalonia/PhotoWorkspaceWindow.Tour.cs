using Avalonia.Threading;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    internal bool ShowStartupTour { get; init; }

    private readonly DesktopTourOverlay tourOverlay = new();
    private bool galleryTour;
    private bool IsGalleryTourActive => galleryTour && tourOverlay.Mode == DesktopTourMode.Spotlight;

    private void StartGalleryTour()
    {
        galleryTour = true;
        tourOverlay.ShowTour(BuildTourSteps(), title: "工作台入门");
    }

    private async Task StartNewTemplateFlowAsync()
    {
        if (closed || closing || !CanUseAssetCommands(host.Controller.State)) return;
        if (IsEditingLibraryTemplate && !await ConfirmCloseDirectTemplateEditorAsync()) return;
        if (closed || closing || !CanUseAssetCommands(host.Controller.State)) return;

        if (templatePage.IsVisible && templatePage.Category == Watermark.Shared.Models.WMTemplateKind.Collage)
        {
            await OpenCollageDesignerAsync(null, use: false);
            return;
        }

        CloseTitleBarMenus();
        accountButton.Close();
        previewPane.EndComparison();
        if (libraryPage.IsVisible) ShowLibrary(false);

        EnterWatermarkWorkspace();
        var state = host.Controller.State;
        if (state.CurrentMediaId is not null)
        {
            DismissTour();
            var created = await CreatePhotoTemplateAsync();
            if (created && !closed && !closing && appliedSession.Editor is not null && !IsEditingLibraryTemplate)
                ScheduleDesignCoachmark();
            return;
        }

        StartNewTemplateSpotlightTour();
    }

    private void StartNewTemplateSpotlightTour()
    {
        if (closed || closing) return;
        if (!mediaPaneVisible) ToggleMediaPane();
        galleryTour = false;
        Refresh();
        tourOverlay.ShowTour(BuildTourSteps(), host.Controller.State.Media.Count == 0 ? 0 : 1);
        Dispatcher.UIThread.Post(() => tourOverlay.RefreshLayout(), DispatcherPriority.Loaded);
    }

    private void ScheduleDesignCoachmark()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (closed || closing || !appliedLayoutActive || IsEditingLibraryTemplate
                || appliedComponents.IsExpanded || browsingWatermarkTemplates || libraryPage.IsVisible)
                return;
            var hint = new DesktopTourStep(
                Id: "coachmark-design",
                ShortLabel: "模板设计",
                Title: "新模板已就绪，开始设计",
                Description: "在画布左上角的面板添加组件、调整图层和布局。在右侧调整样式，完成后点击「保存为模板」。",
                ResolveTarget: () => appliedComponents.ToggleButton,
                PrimaryActionText: "展开组件面板",
                PrimaryAction: () =>
                {
                    DismissTour();
                    if (appliedComponents.IsEffectivelyVisible) appliedComponents.ExpandPinned();
                    return Task.CompletedTask;
                },
                CutoutPadding: 5,
                CutoutRadius: 11);
            tourOverlay.ShowCoachmark(hint);
            Dispatcher.UIThread.Post(() => tourOverlay.RefreshLayout(), DispatcherPriority.Render);
        }, DispatcherPriority.Loaded);
    }

    private DesktopTourStep[] BuildGallerySteps()
    {
        var local = galleries.FirstOrDefault(g => g.External is null);
        var hasPhotos = mediaPane.VisibleRows.Count > 0;
        return
        [
            new("gallery", "设置图库", "选择照片图库",
                local is null ? "点击页签旁的「＋」新建本地图库。"
                    : $"可以从「{local.Name}」开始，也可以点击其他本地图库页签，或用「＋」新建图库。",
                () => galleryTabGroup, local is null ? "新建图库" : "打开图库",
                () => RunAsync(local is null ? CreateGalleryAsync : () => OpenGalleryAsync(local))),
            new("folder", "选择文件夹", "为图库选择来源文件夹",
                "选择存放照片的文件夹。轻影会在图库中列出其中的照片，原图保留在原位置。",
                () => galleryAddFolder, "选择文件夹", () => RunAsync(AddActiveGalleryFoldersAsync)),
            new("gallery-import", "导入图片", "将图片导入图库",
                hasPhotos ? "点击「导入图片」添加其他照片，也可以直接使用图库中已有的照片。"
                    : "点击「导入图片」，从电脑选择一张或多张照片。",
                () => galleryImport, hasPhotos ? "使用图库照片" : "导入图片",
                () => hasPhotos ? UseGalleryPhotosForTourAsync() : RunAsync(ImportAsync)),
            new("watermark", "设置水印", "为图库照片设置水印",
                templateLibrary.Library.Templates.Count > 0
                    ? "右键点击照片，在「设置水印」中选择模板。要自己设计水印，双击照片或点击下方按钮。"
                    : "双击要添加水印的照片，或选中照片后点击「进入水印编辑」，接下来可以设计自己的模板。",
                () => mediaPane.MediaViewport, "进入水印编辑", () => RunAsync(OpenTourPhotoAsync),
                PrimaryActionEnabled: hasPhotos && !ExternalOffline && !openingGalleryPhotos)
        ];
    }

    private Task UseGalleryPhotosForTourAsync()
    {
        if (mediaPane.VisibleRows.Count > 0) UpdateTourStep("watermark");
        return Task.CompletedTask;
    }

    private Task OpenTourPhotoAsync()
    {
        var paths = SelectedGalleryPaths();
        if (paths.Length == 0 && mediaPane.VisibleRows.FirstOrDefault() is { } first) paths = [first.Id];
        return EditGalleryPhotosAsync(paths);
    }

    private DesktopTourStep[] BuildTourSteps()
    {
        var state = host.Controller.State;
        var hasSelectedPhoto = state.CurrentMediaId is not null;
        DesktopTourStep[] firstSteps = galleryTour ? BuildGallerySteps() :
        [
            new DesktopTourStep(
                Id: "import",
                ShortLabel: "导入图片",
                Title: "导入底图照片",
                Description: "点击高亮区域或下方按钮导入照片。模板设计会在主界面基于真实照片实时预览与读取 EXIF。",
                ResolveTarget: () => emptyPreview.IsEffectivelyVisible ? emptyPreview : mediaPane.ImportButton,
                PrimaryActionText: "导入图片",
                PrimaryAction: () => RunAsync(ImportAsync),
                CutoutPadding: 8,
                CutoutRadius: 12),
            new DesktopTourStep(
                Id: "select",
                ShortLabel: "选择图片",
                Title: "选择底图照片",
                Description: hasSelectedPhoto
                    ? "左侧素材区已选中当前照片。你可以点击其它照片切换底图，或直接进入下一步。"
                    : "在左侧素材区点击一张图片，作为新模板的预览底图。",
                ResolveTarget: () => mediaPane.MediaViewport,
                PrimaryActionText: hasSelectedPhoto ? "使用当前图片" : "选择首张图片",
                PrimaryAction: () => RunAsync(ConfirmTourPhotoSelectionAsync),
                PrimaryActionEnabled: state.Media.Count > 0,
                CutoutPadding: 6,
                CutoutRadius: 10)
        ];
        return
        [
            .. firstSteps,
            new DesktopTourStep(
                Id: "edit",
                ShortLabel: "编辑",
                Title: "进入模板编辑",
                Description: state.TemplateId is null
                    ? "点击画布上方的「设计模板」，在当前照片上新建水印模板。"
                    : "点击画布上方的「编辑模板」，在当前照片上调整水印。",
                ResolveTarget: () => previewPane.DesignTemplateButton,
                PrimaryActionText: "进入模板编辑",
                PrimaryAction: () => RunAsync(EnterTourTemplateEditingAsync),
                PrimaryActionEnabled: hasSelectedPhoto && CanUseAssetCommands(state)
                    && previewPane.DesignTemplateButton.IsEffectivelyVisible && previewPane.DesignTemplateButton.IsEffectivelyEnabled,
                CutoutPadding: 6,
                CutoutRadius: 999),
            new DesktopTourStep(
                Id: "design",
                ShortLabel: "模板设计",
                Title: "开始设计水印模板",
                Description: "在画布左上角的面板添加组件、调整图层和布局。在右侧调整属性，完成后点击「保存为模板」。",
                ResolveTarget: () => appliedComponents.ToggleButton,
                PrimaryActionText: "开始设计",
                PrimaryAction: () =>
                {
                    DismissTour();
                    if (appliedComponents.IsEffectivelyVisible) appliedComponents.ExpandPinned();
                    return Task.CompletedTask;
                },
                PrimaryActionEnabled: appliedLayoutActive && !IsEditingLibraryTemplate,
                CutoutPadding: 5,
                CutoutRadius: 11)
        ];
    }

    private async Task ConfirmTourPhotoSelectionAsync()
    {
        var state = host.Controller.State;
        if (state.Media.Count == 0) return;
        if (state.CurrentMediaId is null)
            await SelectWorkspacePhotoAsync(state.Media[0].Id);
        else
            NotifyTourPhotoSelected();
    }

    private async Task EnterTourTemplateEditingAsync()
    {
        if (galleryTour) await EditCurrentPhotoTemplateAsync();
        else await CreatePhotoTemplateAsync();
        SyncTourWithWorkspaceState();
    }

    private void NotifyTourPhotoSelected()
    {
        if (tourOverlay.CurrentStepId == "select" && host.Controller.State.CurrentMediaId is not null)
            UpdateTourStep("edit");
    }

    private void UpdateTourStep(string id)
    {
        var steps = BuildTourSteps();
        tourOverlay.UpdateSteps(steps, Array.FindIndex(steps, step => step.Id == id));
    }

    private void SyncTourWithWorkspaceState()
    {
        if (!tourOverlay.IsActive) return;
        if (closed || closing || libraryPage.IsVisible || exportDialog is { IsVisible: true } || IsEditingLibraryTemplate)
        {
            DismissTour();
            return;
        }

        var state = host.Controller.State;
        if (tourOverlay.Mode == DesktopTourMode.Coachmark)
        {
            if (!appliedLayoutActive || browsingWatermarkTemplates || appliedComponents.IsExpanded
                || appliedSession.Editor is { Draft.Children.Count: > 0 })
            {
                DismissTour();
                return;
            }
            tourOverlay.RefreshLayout();
            return;
        }

        var current = tourOverlay.CurrentStepId;
        if (galleryTour && galleryMode)
        {
            var next = activeGallery switch
            {
                null => "gallery",
                { External: not null } => !ExternalOffline && mediaPane.VisibleRows.Count > 0 ? "watermark" : "gallery",
                { Folders.Length: 0, Files.Length: 0 } => "folder",
                _ when mediaPane.VisibleRows.Count > 0 && (current == "watermark" || activeGallery.Files.Length > 0) => "watermark",
                _ => "gallery-import"
            };
            UpdateTourStep(next);
            return;
        }

        if ((galleryTour && state.CurrentMediaId is null) || (current == "design" && (!appliedLayoutActive || appliedComponents.IsExpanded)))
        {
            DismissTour();
            return;
        }

        var nextStep = current switch
        {
            _ when appliedLayoutActive => "design",
            _ when state.Media.Count == 0 => "import",
            "import" or "select" => "select",
            _ when state.CurrentMediaId is null => "select",
            _ => "edit"
        };
        UpdateTourStep(nextStep);
    }

    private void DismissTour()
    {
        if (tourOverlay.IsActive) tourOverlay.Dismiss();
    }
}
