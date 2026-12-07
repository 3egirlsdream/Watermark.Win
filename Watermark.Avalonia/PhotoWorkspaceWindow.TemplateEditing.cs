using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly Grid workspaceStage;
    private DesktopPosterAssetEditor? appliedAssetEditor;
    private Task appliedAssetDisposal = Task.CompletedTask;
    private WMTemplateEditorState? directTemplateEditor;
    private string? directTemplateConfigPath;
    private DesktopDesignerExitDialog? directTemplateExitDialog;

    private bool IsEditingLibraryTemplate => directTemplateEditor is not null;
    private WMTemplateEditorState? ActiveTemplateEditor => directTemplateEditor ?? appliedSession.Editor;

    private async Task EditCurrentPhotoTemplateAsync()
    {
        var state = host.Controller.State;
        if (!CanUseAssetCommands(state) || appliedLayers.IsBusy || appliedAssetEditor is not null) return;
        if (IsEditingLibraryTemplate)
        {
            if (libraryPage.IsVisible) ShowLibrary(false);
            appliedCanvas.Focus();
            return;
        }
        if (libraryPage.IsVisible) ShowLibrary(false);
        if (appliedSession.Editor is not null)
        {
            appliedCanvas.Focus();
            return;
        }
        if (state.CurrentMediaId is null)
        {
            StartNewTemplateSpotlightTour();
            return;
        }
        if (state.TemplateId is not null || getTemplate is not null)
        {
            await ApplyTemplateAsync();
            return;
        }
        await CreatePhotoTemplateAsync();
    }

    private async Task<bool> CreatePhotoTemplateAsync()
    {
        var initial = host.Controller.State;
        var version = ++templateApplicationVersion;
        if (initial.CurrentMediaId is null || !CanUseAssetCommands(initial) || appliedLayers.IsBusy) return false;
        if (IsEditingLibraryTemplate && !await ConfirmCloseDirectTemplateEditorAsync()) return false;
        if (!IsCurrent()) return false;
        if (appliedSession.HasEdits && !await ConfirmAsync("新建模板", "放弃当前水印的未应用调整并新建模板？", warning: true)) return false;
        if (!IsCurrent()) return false;

        var template = new WMCanvas
        {
            Name = "未命名模板",
            PosterManifest = new WMPosterTemplateManifest { Kind = WMTemplateKind.Watermark },
            LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion,
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.FollowPrimary }
        };
        WMPosterAssetSlots.EnsurePrimary(template);
        previewPane.EndComparison();
        CloseTitleBarMenus();
        accountButton.Close();
        await appliedSession.StopPendingPreviewAsync();
        if (!IsCurrent()) return false;
        await host.Controller.SetModeAsync(WMWorkspaceMode.Template);
        if (!IsCurrent()) return false;

        var edit = CreateWorkspaceTemplateEdit(template, libraryFolder: null, includePhoto: true);
        await PreviewWorkspaceTemplateAsync(edit, WMApplyScope.Current, initial,
            () => IsCurrent() && host.Controller.State.Mode == WMWorkspaceMode.Template, setApplyScope: true);
        if (!IsCurrent() || !ReferenceEquals(host.Controller.State.TemplateEdit, edit)) return false;
        ShowLibrary(false);
        Refresh();
        return true;

        bool IsCurrent() => version == templateApplicationVersion && IsWorkspaceContextCurrent(initial)
            && host.Controller.State.CurrentMediaId == initial.CurrentMediaId;
    }

    private async Task OpenLibraryTemplateEditorAsync(string? id, string? configPath = null,
        bool collage = false, bool use = false, bool pickFirst = false,
        IReadOnlyList<string>? initialPhotoPaths = null, bool fromGallery = false)
    {
        if (openingDesigner || closing || closed || editingApplied || appliedLayers.IsBusy || appliedAssetEditor is not null) return;
        var resolvedPath = configPath ?? (id is null ? null : templateLibrary.ConfigPath(id));
        if (initialPhotoPaths is null && id is not null && directTemplateEditor is not null && previewCollage == use && string.Equals(directTemplateConfigPath, resolvedPath, StringComparison.OrdinalIgnoreCase))
        {
            if (libraryPage.IsVisible) ShowLibrary(false);
            appliedCanvas.Focus();
            if (pickFirst) await collagePhotos.PickAsync();
            return;
        }
        if (directTemplateEditor is not null && !await ConfirmCloseDirectTemplateEditorAsync()) return;
        if (closing || closed) return;
        if (appliedSession.HasEdits)
        {
            if (!await ConfirmAsync("编辑模板", "放弃当前图片的未应用调整并编辑模板源文件？", warning: true)) return;
            await appliedSession.DiscardAsync();
            if (closing || closed) return;
        }

        openingDesigner = true;
        try
        {
            var document = resolvedPath is null ? WMCollageTemplate.Create() : await WMTemplateDocument.LoadAsync(resolvedPath);
            if (closing || closed) return;
            if ((id is not null && !string.Equals(document.ID, id, StringComparison.Ordinal))
                || (collage && document.PosterManifest.Kind != WMTemplateKind.Collage))
                throw new IOException("这个文件夹中的模板已更换，请刷新模板库后重试。");

            DismissTour();
            previewPane.EndComparison();
            CloseTitleBarMenus();
            accountButton.Close();
            var fromLibrary = libraryPage.IsVisible;
            if (fromLibrary) ShowLibrary(false);

            var editor = WMTemplateEditorState.Create(document, trackDefaultPrimary: !use);
            collagePhotos.StageLegacyPhotos(editor, Path.GetDirectoryName(resolvedPath));
            var openedFromGallery = fromGallery || (collage && galleryMode && !fromLibrary);
            EnterWatermarkWorkspace(refresh: false);
            previewCollage = use;
            returnCollageToLibrary = collage && fromLibrary;
            returnCollageToGallery = collage && openedFromGallery && !fromLibrary;
            SetDirectTemplateEditor(editor, resolvedPath);
            if (collage && initialPhotoPaths is { Count: > 0 })
                await collagePhotos.AssignFilesAsync(editor, initialPhotoPaths, markClean: use);
            if (collage && use && WMCollageTemplate.Frames(editor.Draft).FirstOrDefault() is { } firstFrame)
                editor.Select(firstFrame.ID);
            if (collage)
            {
                mediaPaneBeforeCollage = mediaPaneVisible;
                StopMediaPaneAnimation();
                mediaPaneVisible = false;
                ApplyGalleryLayout();
            }
            Refresh();
            appliedCanvas.Focus();
            if (pickFirst) await collagePhotos.PickAsync();
        }
        finally { openingDesigner = false; }
    }

    private void SetDirectTemplateEditor(WMTemplateEditorState editor, string? configPath)
    {
        if (directTemplateEditor is not null)
            directTemplateEditor.DetailedChanged -= OnDirectTemplateEditorChanged;
        directTemplateEditor = editor;
        directTemplateConfigPath = configPath;
        directTemplateEditor.DetailedChanged += OnDirectTemplateEditorChanged;
    }

    private void ClearDirectTemplateEditor()
    {
        if (directTemplateEditor is not null)
        {
            directTemplateEditor.DetailedChanged -= OnDirectTemplateEditorChanged;
            directTemplateEditor = null;
        }
        directTemplateConfigPath = null;
        previewCollage = false;
        returnCollageToLibrary = false;
        returnCollageToGallery = false;
        if (mediaPaneBeforeCollage is { } previous)
        {
            mediaPaneBeforeCollage = null;
            StopMediaPaneAnimation();
            mediaPaneVisible = previous;
            ApplyGalleryLayout();
        }
        else
        {
            UpdateSidebarToggleVisual();
            UpdateTitleBarNavigation();
        }
        collagePhotos.ReleaseFiles();
    }

    private void OnDirectTemplateEditorChanged(WMTemplateChangeSet change)
    {
        if (change.Phase is WMTemplateChangePhase.Begin or WMTemplateChangePhase.Update) return;
        if (closed || closing || directTemplateEditor is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (closed || closing || directTemplateEditor is null) return;
            RefreshDirectTemplateChrome();
        });
    }

    private void RefreshDirectTemplateChrome()
    {
        if (directTemplateEditor is not { } direct) return;
        var name = string.IsNullOrWhiteSpace(direct.Draft.Name) ? "未命名模板" : direct.Draft.Name;
        if (direct.IsTransactionActive) return;
        var dirty = direct.IsDirty;
        var isCollage = direct.Draft.PosterManifest.Kind == WMTemplateKind.Collage;
        directTemplateTitle.Text = previewCollage ? $"拼图预览 · {name}" : dirty ? $"{name} · 未保存" : name;
        appliedFooter.PresentLibraryTemplate(HasCurrentAppliedDesign, editingApplied || appliedLayers.IsBusy, dirty,
            previewCollage, directTemplateConfigPath is null, hideExit: isCollage);
    }

    private async Task SaveActiveTemplateAsync()
    {
        if (previewCollage) await OpenExportDialogAsync();
        else if (IsEditingLibraryTemplate) await SaveDirectTemplateAsync();
        else await CommitAppliedTemplateAsync();
    }

    private async Task<bool> SaveDirectTemplateAsync()
    {
        if (!CommitAppliedInputs() || directTemplateEditor is not { } editor) return false;
        var configPath = directTemplateConfigPath;
        editingApplied = true;
        Refresh();
        try
        {
            await appliedDesignHost.WaitForIdleAsync();
            IReadOnlyDictionary<string, string> paths;
            if (configPath is not null && templateLibrary.OwnsConfigPath(configPath))
                paths = await templateLibrary.SaveForEditorAsync(editor.Draft, configPath);
            else
                paths = await templateLibrary.SaveForEditorAsync(editor.Draft);
            editor.MarkSavedWithResources(paths);
            if (configPath is null || !templateLibrary.OwnsConfigPath(configPath))
                directTemplateConfigPath = templateLibrary.ConfigPath(editor.Draft.ID);
            ShowToast("模板已保存");
            return true;
        }
        catch (WMTemplateValidationException ex)
        {
            if (ex.Errors.FirstOrDefault()?.ControlId is { } id)
            {
                if (id == editor.Draft.ID) editor.Select(null);
                else if (WMControlTree.Find(editor.Draft, id) is not null) editor.Select(id);
            }
            ShowToast(ex.Message, true);
            return false;
        }
        finally
        {
            editingApplied = false;
            if (!closed) Refresh();
        }
    }

    private async Task SaveDirectTemplateAsCopyAsync()
    {
        if (!CommitAppliedInputs() || directTemplateEditor is not { } editor) return;
        var sourceDirectory = directTemplateConfigPath is null
            ? null
            : Path.GetDirectoryName(Path.GetFullPath(directTemplateConfigPath));
        editingApplied = true;
        Refresh();
        try
        {
            await appliedDesignHost.WaitForIdleAsync();
            var copy = Global.ReadConfig(Global.CanvasSerialize(editor.Draft));
            if (sourceDirectory is not null)
                WMTemplateDocument.ResolveResourcePaths(copy, sourceDirectory);
            copy.ID = Guid.NewGuid().ToString("N").ToUpperInvariant();
            copy.Version = 0;
            await templateLibrary.SaveForEditorAsync(copy);
            ShowToast("已另存为新模板");
        }
        catch (WMTemplateValidationException ex)
        {
            ShowToast(ex.Message, true);
        }
        finally
        {
            editingApplied = false;
            if (!closed) Refresh();
        }
    }

    private async Task<bool> ConfirmCloseDirectTemplateEditorAsync()
    {
        if (directTemplateEditor is null) return true;
        if (directTemplateExitDialog is { IsOpen: true } existing)
        {
            existing.KeepFocus();
            return false;
        }
        if (appliedAssetEditor is not null) CloseAppliedAssetEditor();

        appliedCanvas.CommitKeyboardMove();
        appliedLayers.CommitPendingRename();
        var validInputs = appliedInspector.CommitPendingInputs() & appliedLayout.CommitPendingInputs();
        appliedInspector.CloseEditors();

        if (validInputs && !directTemplateEditor.IsDirty)
        {
            ClearDirectTemplateEditor();
            Refresh();
            return true;
        }

        if (previewCollage)
        {
            if (!await ConfirmAsync("退出拼图预览", "放弃本次选图和取景调整？", warning: true)) return false;
            ClearDirectTemplateEditor();
            if (!closing) Refresh();
            return true;
        }
        CloseTitleBarMenus();
        accountButton.Close();
        var modalHost = ModalOverlayHost;
        var dialog = new DesktopDesignerExitDialog(this, applicationContent, async () =>
        {
            try { return await SaveDirectTemplateAsync(); }
            catch (Exception ex) { ShowToast(ex.Message, true); return false; }
        });
        directTemplateExitDialog = dialog;
        modalHost.Children.Add(dialog);
        bool approved;
        try { approved = await dialog.Result; }
        finally
        {
            modalHost.Children.Remove(dialog);
            await dialog.DisposeAsync();
            if (ReferenceEquals(directTemplateExitDialog, dialog)) directTemplateExitDialog = null;
        }

        if (!approved || closed) return false;
        ClearDirectTemplateEditor();
        if (!closing) Refresh();
        return true;
    }

    private async Task PreviewWorkspaceTemplateAsync(WMWorkspaceTemplateEdit edit, WMApplyScope scope,
        WMWorkspaceState initial, Func<bool> isCurrent, bool setApplyScope)
    {
        if (setApplyScope) host.Controller.SetApplyScope(scope);
        await host.Controller.PreviewTemplateAsync(edit, scope,
            requiredGeneration: initial.SessionGeneration, requiredMediaId: initial.CurrentMediaId);
        if (!isCurrent() || !ReferenceEquals(host.Controller.State.TemplateEdit, edit)) return;
        ThrowWorkspaceError();
        Refresh();
    }

    private Task AddAppliedLayerAsync(Type type, string? parent, int? insertionIndex = null, Point? canvasPositionPercent = null)
    {
        if (!CanEditApplied || ActiveTemplateEditor is not { } editor) return Task.CompletedTask;
        var initial = host.Controller.State;
        var isDirect = IsEditingLibraryTemplate;
        var revision = editor.CurrentRevision;
        bool IsCurrent() => CanEditApplied && ReferenceEquals(ActiveTemplateEditor, editor)
            && (isDirect || IsWorkspaceContextCurrent(initial) && host.Controller.State.CurrentMediaId == initial.CurrentMediaId)
            && (insertionIndex is null && canvasPositionPercent is null || editor.CurrentRevision == revision);
        return TemplateLayerCommands.AddAsync(editor, type, parent, IsCurrent,
            canvasPositionPercent: canvasPositionPercent, insertionIndex: insertionIndex);
    }

    private bool CommitAppliedInputs()
    {
        if (editingApplied || appliedSession.IsBusy || appliedLayers.IsBusy || appliedAssetEditor is not null || ActiveTemplateEditor is null) return false;
        appliedCanvas.CommitKeyboardMove();
        appliedLayers.CommitPendingRename();
        if (!appliedInspector.CommitPendingInputs() || !appliedLayout.CommitPendingInputs() || appliedCanvas.IsInteracting) return false;
        appliedInspector.CloseEditors();
        return ActiveTemplateEditor is { IsTransactionActive: false };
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
        if (!CanEditApplied || ActiveTemplateEditor is not { } editor || target.IsLocked || !WMPosterAssetSlots.Supports(target)) return;
        var isDirect = IsEditingLibraryTemplate;
        var configPath = isDirect ? directTemplateConfigPath : FindTemplatePackage(host.Controller.State)?.Path;
        var library = new WMNativePosterAssetLibrary(photoPickers("选择素材照片", false),
            configPath is null ? null : Path.GetDirectoryName(configPath), allowDefaultTemplateDirectory: isDirect);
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
                if (appliedAssetEditor is not null || !ReferenceEquals(ActiveTemplateEditor, editor)) return;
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
