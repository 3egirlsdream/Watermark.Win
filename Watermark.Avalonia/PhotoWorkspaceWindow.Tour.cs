using Avalonia.Controls;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private enum NewTemplateTourStep
    {
        ImportPhoto = 0,
        SelectPhoto = 1,
        EnterEdit = 2,
        TriggerDesign = 3
    }

    private readonly DesktopTourOverlay tourOverlay = new();
    private NewTemplateTourStep activeTourStep = NewTemplateTourStep.ImportPhoto;
    private bool tourAdvanceFromSelectionPending;

    private async Task StartNewTemplateFlowAsync()
    {
        if (closed || closing || !CanUseAssetCommands(host.Controller.State)) return;
        if (IsEditingLibraryTemplate && !await ConfirmCloseDirectTemplateEditorAsync()) return;
        if (closed || closing || !CanUseAssetCommands(host.Controller.State)) return;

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
        var state = host.Controller.State;
        activeTourStep = state.Media.Count == 0
            ? NewTemplateTourStep.ImportPhoto
            : NewTemplateTourStep.SelectPhoto;
        tourAdvanceFromSelectionPending = false;
        Refresh();
        tourOverlay.ShowTour(BuildNewTemplateTourSteps(), (int)activeTourStep);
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

    private IReadOnlyList<DesktopTourStep> BuildNewTemplateTourSteps()
    {
        var state = host.Controller.State;
        var hasSelectedPhoto = state.CurrentMediaId is not null;
        return
        [
            new DesktopTourStep(
                Id: "import",
                ShortLabel: "导入图片",
                Title: "第 1 步 · 导入底图照片",
                Description: "点击高亮区域或下方按钮导入照片。模板设计会在主界面基于真实照片实时预览与读取 EXIF。",
                ResolveTarget: () => emptyPreview.IsEffectivelyVisible ? emptyPreview : mediaPane.ImportButton,
                PrimaryActionText: "导入图片",
                PrimaryAction: () => RunAsync(ImportAsync),
                CutoutPadding: 8,
                CutoutRadius: 12),
            new DesktopTourStep(
                Id: "select",
                ShortLabel: "选择图片",
                Title: "第 2 步 · 选择底图照片",
                Description: hasSelectedPhoto
                    ? "左侧素材区已选中当前照片。你可以点击其它照片切换底图，或直接进入下一步。"
                    : "在左侧素材区点击一张图片，作为新模板的预览底图。",
                ResolveTarget: () => mediaPane.MediaViewport,
                PrimaryActionText: hasSelectedPhoto ? "使用当前图片" : "选择首张图片",
                PrimaryAction: () => RunAsync(ConfirmTourPhotoSelectionAsync),
                PrimaryActionEnabled: state.Media.Count > 0,
                CutoutPadding: 6,
                CutoutRadius: 10),
            new DesktopTourStep(
                Id: "edit",
                ShortLabel: "编辑",
                Title: "第 3 步 · 进入模板编辑",
                Description: "点击画布上方的「设计模板」（或点击下方按钮），即可在主界面新建空白模板并进入实时编辑。",
                ResolveTarget: () => previewPane.DesignTemplateButton.IsEffectivelyVisible
                    ? previewPane.DesignTemplateButton
                    : templateSidebar,
                PrimaryActionText: "进入模板编辑",
                PrimaryAction: () => RunAsync(EnterTourTemplateEditingAsync),
                PrimaryActionEnabled: hasSelectedPhoto && CanUseAssetCommands(state),
                CutoutPadding: 6,
                CutoutRadius: 999),
            new DesktopTourStep(
                Id: "design",
                ShortLabel: "模板设计",
                Title: "第 4 步 · 触发模板设计",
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
        {
            tourAdvanceFromSelectionPending = true;
            await SelectWorkspacePhotoAsync(state.Media[0].Id);
            return;
        }
        if (tourOverlay.Mode == DesktopTourMode.Spotlight && activeTourStep == NewTemplateTourStep.SelectPhoto)
        {
            activeTourStep = NewTemplateTourStep.EnterEdit;
            tourOverlay.UpdateSteps(BuildNewTemplateTourSteps(), (int)activeTourStep);
            Dispatcher.UIThread.Post(() => tourOverlay.RefreshLayout(), DispatcherPriority.Loaded);
        }
    }

    private async Task EnterTourTemplateEditingAsync()
    {
        var created = await CreatePhotoTemplateAsync();
        if (!created || closed || closing) return;
        if (tourOverlay.Mode == DesktopTourMode.Spotlight)
        {
            activeTourStep = NewTemplateTourStep.TriggerDesign;
            tourOverlay.UpdateSteps(BuildNewTemplateTourSteps(), (int)activeTourStep);
            Dispatcher.UIThread.Post(() => tourOverlay.RefreshLayout(), DispatcherPriority.Loaded);
        }
    }

    private void NotifyTourPhotoSelected()
    {
        if (tourOverlay.Mode != DesktopTourMode.Spotlight) return;
        if (activeTourStep == NewTemplateTourStep.SelectPhoto)
        {
            tourAdvanceFromSelectionPending = false;
            activeTourStep = NewTemplateTourStep.EnterEdit;
            tourOverlay.UpdateSteps(BuildNewTemplateTourSteps(), (int)activeTourStep);
            Dispatcher.UIThread.Post(() => tourOverlay.RefreshLayout(), DispatcherPriority.Loaded);
        }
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

        var nextStep = activeTourStep;
        switch (activeTourStep)
        {
            case NewTemplateTourStep.ImportPhoto:
                if (state.Media.Count > 0)
                    nextStep = NewTemplateTourStep.SelectPhoto;
                break;
            case NewTemplateTourStep.SelectPhoto:
                if (state.Media.Count == 0)
                    nextStep = NewTemplateTourStep.ImportPhoto;
                else if (tourAdvanceFromSelectionPending && state.CurrentMediaId is not null)
                {
                    tourAdvanceFromSelectionPending = false;
                    nextStep = NewTemplateTourStep.EnterEdit;
                }
                else if (appliedLayoutActive)
                {
                    nextStep = NewTemplateTourStep.TriggerDesign;
                }
                break;
            case NewTemplateTourStep.EnterEdit:
                if (state.Media.Count == 0)
                    nextStep = NewTemplateTourStep.ImportPhoto;
                else if (state.CurrentMediaId is null)
                    nextStep = NewTemplateTourStep.SelectPhoto;
                else if (appliedLayoutActive)
                    nextStep = NewTemplateTourStep.TriggerDesign;
                break;
            case NewTemplateTourStep.TriggerDesign:
                if (!appliedLayoutActive || appliedComponents.IsExpanded)
                {
                    DismissTour();
                    return;
                }
                break;
        }

        activeTourStep = nextStep;
        tourOverlay.UpdateSteps(BuildNewTemplateTourSteps(), (int)activeTourStep);
        Dispatcher.UIThread.Post(() => tourOverlay.RefreshLayout(), DispatcherPriority.Render);
    }

    private void DismissTour()
    {
        tourAdvanceFromSelectionPending = false;
        if (tourOverlay.IsActive) tourOverlay.Dismiss();
    }
}
