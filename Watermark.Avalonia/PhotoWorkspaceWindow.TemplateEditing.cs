using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly Grid workspaceStage;
    private DesktopPosterAssetEditor? appliedAssetEditor;
    private Task appliedAssetDisposal = Task.CompletedTask;

    private async Task OpenPhotoTemplateEditorAsync()
    {
        var initial = host.Controller.State;
        if (!CanUseAssetCommands(initial)) return;
        if (initial.CurrentMediaId is null)
        {
            await ImportAsync();
            if (!IsWorkspaceContextCurrent(initial)) return;
        }
        await CreatePhotoTemplateAsync();
    }

    private async Task CreatePhotoTemplateAsync()
    {
        var initial = host.Controller.State;
        var version = ++templateApplicationVersion;
        if (initial.CurrentMediaId is null || !CanUseAssetCommands(initial) || appliedLayers.IsBusy) return;
        if (appliedSession.HasEdits && !await ConfirmAsync("新建模板", "放弃当前水印的未应用调整并新建模板？", warning: true)) return;
        if (!IsCurrent()) return;

        var template = new WMCanvas
        {
            Name = "未命名模板",
            LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.FollowPrimary }
        };
        WMPosterAssetSlots.EnsurePrimary(template);
        previewPane.EndComparison();
        moreMenu.Close();
        accountButton.Close();
        await appliedSession.StopPendingPreviewAsync();
        if (!IsCurrent()) return;
        await host.Controller.SetModeAsync(WMWorkspaceMode.Template);
        if (!IsCurrent()) return;

        var edit = CreateWorkspaceTemplateEdit(template, libraryFolder: null, includePhoto: true);
        await PreviewWorkspaceTemplateAsync(edit, WMApplyScope.Current, initial,
            () => IsCurrent() && host.Controller.State.Mode == WMWorkspaceMode.Template, setApplyScope: true);
        if (!IsCurrent() || !ReferenceEquals(host.Controller.State.TemplateEdit, edit)) return;
        ShowLibrary(false);
        appliedLayers.IsVisible = true;
        Refresh();

        bool IsCurrent() => version == templateApplicationVersion && IsWorkspaceContextCurrent(initial)
            && host.Controller.State.CurrentMediaId == initial.CurrentMediaId;
    }

    private async Task PreviewWorkspaceTemplateAsync(WMWorkspaceTemplateEdit edit, WMApplyScope scope,
        WMWorkspaceState initial, Func<bool> isCurrent, bool setApplyScope)
    {
        if (setApplyScope) host.Controller.SetApplyScope(scope);
        await host.Controller.PreviewTemplateAsync(edit, scope,
            requiredGeneration: initial.SessionGeneration, requiredMediaId: initial.CurrentMediaId);
        if (!isCurrent() || !ReferenceEquals(host.Controller.State.TemplateEdit, edit)) return;
        ThrowWorkspaceError();
        browsingWatermarkTemplates = false;
        Refresh();
    }

    private Task ToggleAppliedLayersAsync()
    {
        if (!CanEditApplied) return Task.CompletedTask;
        appliedLayers.IsVisible = !appliedLayers.IsVisible;
        if (appliedLayers.IsVisible) appliedLayers.Present(appliedSession.Editor);
        toggleAppliedLayers.Classes.Set("active", appliedLayers.IsVisible);
        return Task.CompletedTask;
    }

    private Task AddAppliedLayerAsync(Type type, string? parent)
    {
        if (!CanEditApplied || appliedSession.Editor is not { } editor) return Task.CompletedTask;
        var initial = host.Controller.State;
        bool IsCurrent() => CanEditApplied && ReferenceEquals(appliedSession.Editor, editor)
            && IsWorkspaceContextCurrent(initial) && host.Controller.State.CurrentMediaId == initial.CurrentMediaId;
        return TemplateLayerCommands.AddAsync(editor, type, parent, IsCurrent);
    }

    private bool CommitAppliedInputs()
    {
        if (editingApplied || appliedSession.IsBusy || appliedLayers.IsBusy || appliedAssetEditor is not null || appliedSession.Editor is null) return false;
        appliedCanvas.CommitKeyboardMove();
        appliedLayers.CommitPendingRename();
        if (!appliedInspector.CommitPendingInputs() || !appliedLayout.CommitPendingInputs() || appliedCanvas.IsInteracting) return false;
        appliedInspector.CloseEditors();
        return appliedSession.Editor is { IsTransactionActive: false };
    }

    private async Task SaveCurrentPhotoTemplateAsync()
    {
        if (!CommitAppliedInputs() || appliedSession.Editor is not { } editor) return;
        var state = host.Controller.State;
        if (state.CurrentMedia is not { } photo || !appliedSession.Present(state) || !ReferenceEquals(appliedSession.Editor, editor)) return;
        var configPath = FindTemplatePackage(state)?.Path;
        editingApplied = true;
        Refresh();
        try
        {
            await templateLibrary.SavePhotoTemplateAsync(editor.Draft, photo.Artifact, sourceConfigPath: configPath);
            ShowToast("已保存到我的模板");
        }
        finally
        {
            editingApplied = false;
            if (!closed) Refresh();
        }
    }

    private void OpenAppliedAssetEditor(IWMControl target)
    {
        if (!CanEditApplied || appliedSession.Editor is not { } editor || target.IsLocked || !WMPosterAssetSlots.Supports(target)) return;
        var configPath = FindTemplatePackage(host.Controller.State)?.Path;
        var library = new WMNativePosterAssetLibrary(photoPickers("选择素材照片", false),
            configPath is null ? null : Path.GetDirectoryName(configPath), allowDefaultTemplateDirectory: false);
        try
        {
            var panel = new DesktopPosterAssetEditor(editor, target, library, library.Surfaces.OpenRead, library);
            appliedAssetEditor = panel;
            panel.Notice += ShowToast;
            panel.CloseRequested += EndAssetEdit;
            panel.CropVisibilityChanged += show =>
            {
                if (!ReferenceEquals(appliedAssetEditor, panel)) return;
                panel.CropView.IsVisible = show;
                Refresh();
            };
            workspaceInspector.Children.Add(panel);
            workspaceStage.Children.Add(panel.CropView);
            Refresh();
            panel.Start();
            panel.FocusEntry();
        }
        catch (Exception ex)
        {
            if (appliedAssetEditor is not null) CloseAppliedAssetEditor();
            else appliedAssetDisposal = Task.WhenAll(appliedAssetDisposal, library.DisposeAsync().AsTask());
            Refresh();
            ShowToast(ex.Message, true);
        }

        void EndAssetEdit()
        {
            CloseAppliedAssetEditor();
            Refresh();
            Dispatcher.UIThread.Post(() =>
            {
                if (appliedAssetEditor is not null || !ReferenceEquals(appliedSession.Editor, editor)) return;
                var choose = appliedInspector.GetVisualDescendants().OfType<InspectorResourceField>().FirstOrDefault()?.Choose;
                if (choose is not { IsEffectivelyVisible: true } || !choose.Focus()) appliedCanvas.Focus();
            });
        }
    }

    private void CloseAppliedAssetEditor()
    {
        if (appliedAssetEditor is not { } panel) return;
        appliedAssetEditor = null;
        panel.Notice -= ShowToast;
        workspaceInspector.Children.Remove(panel);
        workspaceStage.Children.Remove(panel.CropView);
        appliedAssetDisposal = Task.WhenAll(appliedAssetDisposal, panel.DisposeAsync().AsTask());
    }
}
