using Color = Avalonia.Media.Color;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

/// <summary>Designer content shared by the workspace dialog and standalone host.</summary>
public sealed partial class DesktopTemplateDesigner : UserControl, IAsyncDisposable
{
    private readonly TemplateCanvas canvas = new() { DesktopDesignerViewport = true };
    private readonly DesignerLayerTree layers = new();
    private readonly TemplateInspector inspector = new() { CompactDesktopLayerProperties = true };
    private readonly DesignerToolbar toolbar;
    private readonly Grid editorWorkspace;
    private readonly Grid overlayRoot, editorRoot;
    private readonly NativeToast toast = new();
    private WMTemplateEditorState editor = null!;
    private WMNativeDesignerSession renderer = null!;
    private Task renderTask = Task.CompletedTask;
    private Task retiredDocuments = Task.CompletedTask;
    private long presentedVersion = -1;
    private long documentSwitchVersion;
    private string? templateDirectory;
    private bool closing;
    private bool closeApproved;
    private DesktopDesignerExitDialog? exitDialog;
    private bool saving;
    private TaskCompletionSource? saveCompletion;
    private bool editingContent;
    private Control? layerDeleteFocus;
    private bool pickingResource;
    private bool disposing;
    private readonly IWMResourceLibraryService resourceLibrary;
    private readonly TaskCompletionSource closedCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string? defaultTemplatesRoot;
    private readonly Func<WMCanvas, Task>? applyInstance;
    private readonly Func<WMCanvas, string, Task>? saveTemplate;
    private readonly WMNativeTemplateLibraryHost? templateLibrary;
    private readonly NativeTemplateInstancePresenter? instancePreview;
    private long LatestPreviewVersion => instancePreview?.LatestVersion ?? renderer.LatestVersion;
    public event Action<string>? TemplateSaved;
    public event Action? Closed;
    public bool IsClosed => closeApproved;
    public Task PendingDisposal => closedCompletion.Task;
    private Window HostWindow => TopLevel.GetTopLevel(this) as Window
        ?? throw new InvalidOperationException("设计器尚未连接到桌面宿主。");

    public DesktopTemplateDesigner(WMCanvas? document = null, string? configPath = null, string? defaultTemplatesRoot = null,
        Func<WMCanvas, Task>? applyInstance = null, IWMResourceLibraryService? resources = null, NativeTemplateInstancePresenter? instancePreview = null,
        Func<WMCanvas, string, Task>? saveTemplate = null, IWMPosterAssetLibrary? posterAssets = null,
        Func<string, Stream?>? openAssetPreview = null, WMNativeTemplateLibraryHost? templateLibrary = null)
    {
        this.instancePreview = instancePreview;
        applyInstance ??= instancePreview is null ? null : draft => instancePreview.CommitAsync(draft);
        this.applyInstance = applyInstance;
        this.saveTemplate = saveTemplate;
        this.templateLibrary = templateLibrary;
        this.posterAssets = posterAssets;
        this.openAssetPreview = openAssetPreview;
        if (instancePreview is not null) inspector.PrimarySourceSize = () => instancePreview.SourceSize;
        resourceLibrary = resources ?? new WMResourceLibraryService(new APIHelper());
        this.defaultTemplatesRoot = defaultTemplatesRoot;
        templateDirectory = configPath is null ? null : Path.GetDirectoryName(configPath);
        Focusable = true; ClipToBounds = true;
        Background = new SolidColorBrush(Color.Parse("#EEF1F5"));
        var root = editorRoot = new Grid { RowDefinitions = new RowDefinitions("48,*") };
        toolbar = new DesignerToolbar(applyInstance is not null);
        toolbar.ExitRequested += Close;
        toolbar.UndoRequested += () => { if (!saving && !editingContent && !pickingResource && !layers.IsBusy) editor.Undo(); };
        toolbar.RedoRequested += () => { if (!saving && !editingContent && !pickingResource && !layers.IsBusy) editor.Redo(); };
        toolbar.FitRequested += canvas.Fit;
        toolbar.ZoomRequested += canvas.SetZoom;
        toolbar.SaveRequested += async () => await RunCommandAsync(SaveAsync);
        canvas.ZoomChanged += _ => RefreshToolbar();
        var commands = new List<MenuItem>();
        if (applyInstance is null)
        {
            commands.Add(MenuCommand("plus-square", "新建", NewAsync));
            commands.Add(MenuCommand("folder-open", "打开模板", OpenAsync));
        }
        commands.Add(MenuCommand("images", "图片工作台", async () =>
        {
            if (HostWindow is PhotoWorkspaceWindow) await RequestCloseAsync();
            else new PhotoWorkspaceWindow(() => editor.Draft).Show();
        }));
        commands.Add(MenuCommand("export", "导出预览", ExportAsync));
        toolbar.MoreMenu.ItemsSource = commands;
        root.Children.Add(toolbar);
        var work = editorWorkspace = new Grid { ColumnDefinitions = new ColumnDefinitions("248,*,300"), ClipToBounds = true };
        work.ColumnDefinitions[1].MinWidth = 360;
        layers.AddRequested = AddAsync;
        layers.GetFrame = () => renderTask.IsCompleted && presentedVersion == LatestPreviewVersion ? canvas.CurrentFrame : null;
        layers.ConfirmDeleteAsync = (name, descendants) => ConfirmLayerDeleteAsync(name, descendants, fromInspector: false);
        layers.Failed += message => ShowToast(message, true);
        layers.BusyChanged += OnLayerBusyChanged;
        work.Children.Add(layers);
        canvasStage = new Grid { Children = { canvas } };
        work.Children.Add(At(new Border { Child = canvasStage, BorderThickness = new Thickness(1, 0),
            BorderBrush = new SolidColorBrush(Color.Parse("#D7DDE6")), ClipToBounds = true }, 0, 1));
        work.Children.Add(At(inspector, 0, 2));
        root.Children.Add(At(work, 1, 0));
        var overlay = overlayRoot = new Grid();
        overlay.Children.Add(root);
        overlay.Children.Add(toast);
        Content = overlay;
        inspector.ReportError = message => ShowToast(message, true);
        inspector.DeleteRequested = id => layers.DeleteAsync(id, (name, descendants) => ConfirmLayerDeleteAsync(name, descendants, fromInspector: true));
        inspector.DuplicateRequested = layers.Duplicate;
        inspector.EditTextContentRequested = EditTextContentAsync;
        inspector.EditAssetRequested = OpenAssetEditor;
        canvas.RenameRequested += _ => inspector.FocusName();
        canvas.DeleteRequested += id => _ = DeleteCanvasLayerAsync(id);
        canvas.SaveRequested += async () => await RunCommandAsync(SaveAsync);
        inspector.GetFrame = () => canvas.CurrentFrame;
        inspector.PickResourceAsync = async kind =>
        {
            if (pickingResource) return null;
            pickingResource = true; RefreshToolbar();
            try { return await NativeResourcePicker.PickAsync(HostWindow, kind, resourceLibrary); }
            finally { pickingResource = false; RefreshToolbar(); }
        };
        KeyDown += HandleShortcut;
        LoadDocument(document ?? NewCanvas());
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // Resolve the columns before the canvas sees its first viewport.
        // Resizing an existing viewport preserves its current zoom and frame.
        var assetsOpen = assetEditor is not null;
        var compact = availableSize.Width <= 1040;
        var columns = editorWorkspace.ColumnDefinitions;
        columns[0].Width = new GridLength(assetsOpen || compact ? 220 : 248);
        columns[1].MinWidth = assetsOpen || !compact ? 360 : 320;
        columns[2].Width = new GridLength(assetsOpen ? Math.Clamp(availableSize.Width - 580, 420, 520) : compact ? 270 : 300);
        return base.MeasureOverride(availableSize);
    }

    public async Task<bool> RequestCloseAsync(bool waitForSave = false)
    {
        if (closeApproved) return true;
        // An owner close must drain an ordinary template save before releasing
        // its library. Direct/instance close requests retain their busy guard.
        if (waitForSave && saving && applyInstance is null && saveCompletion is { } pendingSave)
            await pendingSave.Task;
        if (closing || disposing || saving || exitDialog is not null || editingContent || pickingResource || layers.IsBusy) return false;
        closing = true;
        try
        {
            CloseAssetEditor();
            if (!await ConfirmLeaveAsync()) return false;
            await DisposeAsync(); return true;
        }
        finally { closing = false; }
    }

    private async void Close() => await RunCommandAsync(async () => { await RequestCloseAsync(); });

    public ValueTask DisposeAsync()
    {
        if (!disposing) { disposing = true; _ = DisposeCoreAsync(); }
        return new ValueTask(closedCompletion.Task);
    }

    private async Task DisposeCoreAsync()
    {
        try
        {
            IsEnabled = false;
            if (exitDialog is { } prompt) await prompt.DisposeAsync();
            foreach (var dialog in overlayRoot.Children.OfType<DesktopLayerDeleteDialog>().ToArray()) await dialog.DisposeAsync();
            CloseAssetEditor();
            await assetDisposal;
            if (saving && saveCompletion is { } pendingSave) await pendingSave.Task;
            foreach (var dialog in overlayRoot.Children.OfType<DesktopTextContentDialog>().ToArray()) await dialog.DisposeAsync();
            inspector.Dispose(); layers.Dispose();
            var instanceDisposal = instancePreview?.DisposeAsync().AsTask();
            await renderTask; await renderer.DisposeAsync();
            await retiredDocuments;
            if (instanceDisposal is not null) await instanceDisposal;
            canvas.Dispose(); toast.Dispose(); closeApproved = true; IsVisible = false;
            closedCompletion.TrySetResult(); Closed?.Invoke();
        }
        catch (Exception ex) { closedCompletion.TrySetException(ex); }
    }

    private static T At<T>(T control, int row, int column) where T : Control
    { Grid.SetRow(control, row); Grid.SetColumn(control, column); return control; }

    private async Task RunCommandAsync(Func<Task> action)
    { if (disposing) return; try { await action(); } catch (Exception ex) { if (!closing && !disposing) ShowToast(ex.Message, true); } }

    private MenuItem MenuCommand(string icon, string label, Func<Task> action)
    {
        var item = new MenuItem { Header = label, Icon = new PhosphorIcon(icon) };
        item.Click += async (_, _) => await RunCommandAsync(action); return item;
    }

    private void RefreshToolbar()
    {
        if (editor is null || disposing) return;
        editorWorkspace.IsEnabled = !saving && !editingContent && !pickingResource && !layers.IsBusy;
        toolbar.Present(editor.Draft.Name, editor.IsDirty,
            editor.CanUndo && !editor.IsTransactionActive && !saving && !editingContent && !pickingResource && !layers.IsBusy,
            editor.CanRedo && !editor.IsTransactionActive && !saving && !editingContent && !pickingResource && !layers.IsBusy, canvas.Zoom, saving);
    }

    private void OnLayerBusyChanged()
    {
        if (layers.IsBusy) layerDeleteFocus = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        RefreshToolbar();
        if (layers.IsBusy || layerDeleteFocus is not { } focus) return;
        layerDeleteFocus = null;
        Dispatcher.UIThread.Post(() =>
        {
            if (!disposing && !layers.IsBusy && focus is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true }
                && focus.GetVisualRoot() is not null) focus.Focus();
        }, DispatcherPriority.Input);
    }

    private Task<bool> ConfirmLayerDeleteAsync(string name, int descendants, bool fromInspector) =>
        DesktopLayerDeleteDialog.ConfirmAsync(HostWindow, overlayRoot, editorRoot, name, descendants, fromInspector);

    private Task DeleteCanvasLayerAsync(string id) =>
        layers.DeleteAsync(id, (name, descendants) => NativeDialogs.ConfirmAsync(HostWindow, "删除图层", $"删除“{name}”及其 {descendants} 个子图层？此操作可以撤销。"));

    private static WMCanvas NewCanvas() => new()
    {
        Name = "未命名模板", LayoutSchemaVersion = 2,
        CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
        ImageProperties = new WMImage { Show = false }, BackgroundColor = "#FFFFFFFF"
    };

    private void LoadDocument(WMCanvas document)
    {
        var loaded = WMTemplateEditorState.Create(document, trackDefaultPrimary: applyInstance is null);
        if (editor is not null) editor.Changed -= RefreshToolbar;
        editor = loaded;
        presentedVersion = -1;
        renderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()),
            retainNativePresentation: instancePreview is null);
        canvas.Editor = editor;
        canvas.ClearPreview();
        editor.Changed += RefreshToolbar;
        editor.DetailedChanged += change =>
        {
            if (disposing || !ReferenceEquals(loaded, editor)) return;
            if (change.IsSelectionOnly && assetEditor is { } assets && editor.SelectedControlId != assets.TargetControlId)
            {
                CloseAssetEditor();
                return;
            }
            RefreshToolbar();
            canvas.InvalidateVisual();
            if (change.Phase != WMTemplateChangePhase.Update && change.Phase != WMTemplateChangePhase.Begin)
                RebuildPanels();
            var holdingGesture = change.Phase == WMTemplateChangePhase.Update
                && (canvas.HoldsWorkspaceGesturePreview || canvas.DefersLayerTransformRender);
            if (!change.IsSelectionOnly && change.Phase != WMTemplateChangePhase.Begin && !holdingGesture)
                renderTask = RenderAsync(change);
        };
        RebuildPanels();
        renderTask = RenderAsync(WMTemplateChangeSet.Initial());
    }

    private async Task RenderAsync(WMTemplateChangeSet change)
    {
        var requestedEditor = editor;
        try
        {
            if (instancePreview is not null)
            {
                var bound = await instancePreview.RenderAsync(editor.Draft, change);
                if (bound is null || disposing || !instancePreview.Present(canvas, bound)) return;
                presentedVersion = bound.Version; return;
            }
            var requestedRenderer = renderer;
            using var result = await requestedRenderer.RenderAsync(editor.Draft, change);
            if (result is null || disposing || !ReferenceEquals(renderer, requestedRenderer)
                || result.Version != requestedRenderer.LatestVersion) return;
            canvas.Present(result, change.Revision);
            presentedVersion = result.Version;
        }
        catch (Exception ex)
        {
            if (!disposing && ReferenceEquals(editor, requestedEditor))
            {
                if (change.Revision == editor.CurrentRevision)
                {
                    presentedVersion = -1;
                    canvas.EndFailedPresentation();
                }
                ShowToast($"预览失败：{ex.Message}", true);
            }
        }
    }

    private void RebuildPanels()
    {
        RefreshToolbar();
        layers.Present(editor);
        inspector.Display(editor);
    }

    private void Edit(string label, Action mutation)
    {
        var kind = WMTemplatePropertyChangeClassifier.Classify(editor.SelectedControlId is null, label)
            | WMTemplateChangeKind.Layout;
        if (label is "添加图层" or "复制图层" or "删除图层" or "调整图层顺序")
            kind |= WMTemplateChangeKind.Order | WMTemplateChangeKind.Resource;
        editor.Mutate(label, mutation, kind, editor.SelectedControlId is { } id ? [id] : []);
    }

    private async Task AddAsync(Type type, string? parent)
    {
        var requestedEditor = editor;
        if (type == typeof(WMText))
        {
            await new APIHelper().DownloadFonts([Global.DefaultFont]);
            if (closing || disposing || !ReferenceEquals(editor, requestedEditor)) return;
            if (!Global.TryGetFont(Global.DefaultFont, out _))
                throw new IOException("默认字体未就绪，请联网重试或导入包含字体资源的模板。");
        }
        IWMControl? added = null;
        Edit("添加图层", () =>
        {
            added = WMControlTree.Add(editor.Draft, type, parent);
            // The reader supplies this compatibility default when restoring a snapshot.
            added.EnsureTransform();
            added.Name = type == typeof(WMContainer) ? "新容器" : type == typeof(WMText) ? "新文字" : type == typeof(WMLogo) ? "新图标" : "新分割线";
        });
        editor.Select(added?.ID);
        await Task.CompletedTask;
    }

    private async Task EditTextContentAsync(string id)
    {
        if (saving || editingContent || pickingResource || layers.IsBusy || editor.IsTransactionActive
            || WMControlTree.Find(editor.Draft, id) is not WMText { IsLocked: false } text) return;
        var origin = editor;
        editingContent = true; RefreshToolbar();
        try
        {
            await NativeTextContentDialog.EditAsync(HostWindow, overlayRoot, editorRoot, origin, id, () => !disposing && ReferenceEquals(editor, origin));
        }
        finally
        {
            editingContent = false; RefreshToolbar();
            if (!disposing && ReferenceEquals(editor, origin)) inspector.FocusTextContent(id);
        }
    }

    private async Task NewAsync()
    {
        if (!CanSwitchDocument) return;
        await SwitchDocumentAsync(++documentSwitchVersion, NewCanvas(), null);
    }

    private async Task OpenAsync()
    {
        if (!CanSwitchDocument) return;
        var request = ++documentSwitchVersion;
        try
        {
            var files = await HostWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            { Title = "打开模板 config.json", FileTypeFilter = [new FilePickerFileType("模板") { Patterns = ["*.json"] }] });
            var path = ReadPickedLocalPath(files, readPath: IsCurrentDocumentSwitch(request));
            if (path is null) return;
            var document = await WMTemplateDocument.LoadAsync(path);
            await SwitchDocumentAsync(request, document, Path.GetDirectoryName(path));
        }
        catch when (disposing || request != documentSwitchVersion) { }
    }

    private bool CanSwitchDocument => applyInstance is null && !closing && !disposing && !saving && exitDialog is null
        && !editingContent && !pickingResource && !layers.IsBusy && assetEditor is null
        && !canvas.IsInteracting && !editor.IsTransactionActive;

    private bool IsCurrentDocumentSwitch(long request) => request == documentSwitchVersion && CanSwitchDocument;

    private async Task SwitchDocumentAsync(long request, WMCanvas document, string? directory)
    {
        if (!IsCurrentDocumentSwitch(request)) return;
        await renderTask;
        if (!IsCurrentDocumentSwitch(request) || !await ConfirmLeaveAsync() || !IsCurrentDocumentSwitch(request)) return;
        var previousRenderer = renderer;
        var previousRender = renderTask;
        LoadDocument(document);
        templateDirectory = directory;
        // The document changes on the UI thread before disposal can yield to another command.
        retiredDocuments = Task.WhenAll(retiredDocuments, previousRender, previousRenderer.DisposeAsync().AsTask());
        await retiredDocuments;
    }

    private async Task SaveAsync()
    {
        if (closing || exitDialog is not null) return;
        if (await TrySaveAsync() && applyInstance is not null) await RequestCloseAsync();
    }

    private async Task<bool> TrySaveAsync()
    {
        if (disposing || saving || editingContent || pickingResource || layers.IsBusy) return false;
        if (assetEditor is not null)
        {
            ShowToast("请先确认或取消素材替换。");
            return false;
        }
        canvas.CommitKeyboardMove();
        if (canvas.IsInteracting) return false;
        layers.CommitPendingRename();
        if (!inspector.CommitPendingInputs()) return false;
        inspector.CloseEditors();
        if (editor.IsTransactionActive) return false;
        saving = true;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        saveCompletion = completion;
        RefreshToolbar();
        try { return await SaveCoreAsync(); }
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
        finally { saving = false; RefreshToolbar(); completion.TrySetResult(); }
    }

    private async Task<bool> SaveCoreAsync()
    {
        if (applyInstance is not null)
        {
            if (instancePreview is not null) await renderTask;
            await applyInstance(editor.Draft); editor.MarkSaved();
            return true;
        }
        while (true)
        {
            var latest = renderTask;
            await latest;
            if (ReferenceEquals(latest, renderTask)) break;
        }
        var configPath = templateDirectory is null ? null : Path.Combine(templateDirectory, "config.json");
        var saveInLibraryFolder = saveTemplate is null && configPath is not null && templateLibrary?.OwnsConfigPath(configPath) == true;
        string root;
        if (saveInLibraryFolder) root = templateLibrary!.TemplatesRoot;
        else if (templateDirectory is null && defaultTemplatesRoot is not null) root = defaultTemplatesRoot;
        else if (templateDirectory is null)
        {
            var folders = await HostWindow.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "选择模板库文件夹" });
            root = ReadPickedLocalPath(folders) ?? "";
            if (root.Length == 0 || disposing) return false;
        }
        else
        {
            // Store publishes <root>/<ID>; never overwrite a differently named imported folder.
            root = Directory.GetParent(templateDirectory)!.FullName;
            if (!string.Equals(Path.GetFileName(templateDirectory), editor.Draft.ID, StringComparison.OrdinalIgnoreCase))
                root = templateDirectory;
        }
        if (saveTemplate is not null)
        {
            await saveTemplate(editor.Draft, root);
            editor.MarkSaved();
        }
        else
        {
            var paths = saveInLibraryFolder
                ? await templateLibrary!.SaveForEditorAsync(editor.Draft, configPath!)
                : templateLibrary is not null && Path.GetRelativePath(templateLibrary.TemplatesRoot, Path.GetFullPath(root)) == "."
                    ? await templateLibrary.SaveForEditorAsync(editor.Draft)
                    : await new WMTemplateStore().SaveForEditorAsync(editor.Draft, root);
            editor.MarkSavedWithResources(paths);
        }
        if (!saveInLibraryFolder) templateDirectory = Path.Combine(root, editor.Draft.ID);
        RebuildPanels();
        TemplateSaved?.Invoke(editor.Draft.ID);
        ShowToast("模板已保存");
        return true;
    }

    private async Task ExportAsync()
    {
        if (assetEditor is not null) return;
        var requestedEditor = editor;
        using var file = await HostWindow.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        { Title = "导出当前预览", SuggestedFileName = requestedEditor.Draft.Name + (instancePreview is null ? ".jpg" : ".png"), DefaultExtension = instancePreview is null ? "jpg" : "png" });
        if (file is null || !OwnsExport()) return;
        Task latest;
        do
        {
            latest = renderTask;
            await latest;
            if (!OwnsExport()) return;
        } while (!ReferenceEquals(latest, renderTask));
        var version = LatestPreviewVersion;
        var current = instancePreview?.Current;
        WMDesignRenderResult? result = null;
        if (instancePreview is not null)
        {
            if (current is null || current.Version != version || !instancePreview.IsCurrent)
                throw new InvalidOperationException("当前实例预览已失效，请重新打开编辑器。");
        }
        else
        {
            if (presentedVersion != version)
                throw new InvalidOperationException("当前预览未生成，请先恢复预览再导出。");
            result = await renderer.FlushAsync();
            if (result is null) return;
        }
        if (!OwnsExport() || !ReferenceEquals(latest, renderTask) || version != LatestPreviewVersion) return;
        await using var input = current is null ? null : File.OpenRead(current.Artifact.FilePath);
        await using var output = await file.OpenWriteAsync();
        if (!OwnsExport() || instancePreview?.IsCurrent == false) return;
        output.SetLength(0);
        if (input is not null) await input.CopyToAsync(output);
        else await output.WriteAsync(result!.ImageBytes);
        if (OwnsExport()) ShowToast("预览已导出");

        bool OwnsExport() => !disposing && ReferenceEquals(editor, requestedEditor);
    }

    private static string? ReadPickedLocalPath<T>(IReadOnlyList<T> items, bool readPath = true) where T : class, IStorageItem
    {
        try { return readPath ? items.FirstOrDefault()?.TryGetLocalPath() : null; }
        finally
        {
            foreach (var item in items.Distinct<T>(ReferenceEqualityComparer.Instance)) item.Dispose();
        }
    }

    private async Task<bool> ConfirmLeaveAsync()
    {
        layers.CommitPendingRename();
        var validInputs = inspector.CommitPendingInputs();
        inspector.CloseEditors();
        if (validInputs && !editor.IsDirty) return true;
        var dialog = new DesktopDesignerExitDialog(HostWindow, editorRoot, async () =>
        {
            try { return await TrySaveAsync(); }
            catch (Exception ex) { ShowToast(ex.Message, true); return false; }
        });
        exitDialog = dialog;
        overlayRoot.Children.Insert(overlayRoot.Children.IndexOf(toast), dialog);
        try { return await dialog.Result; }
        finally
        {
            overlayRoot.Children.Remove(dialog);
            await dialog.DisposeAsync();
            exitDialog = null;
        }
    }

    internal void HandleHostShortcut(KeyEventArgs e) { if (!e.Handled) HandleShortcut(this, e); }

    private async void HandleShortcut(object? sender, KeyEventArgs e)
    {
        // The modal isolates the background. Leave its keys available for the window's tab navigation.
        if (editingContent || exitDialog is not null) return;
        if (disposing || saving || pickingResource || layers.IsBusy) { e.Handled = true; return; }
        var command = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (assetEditor is { } assets)
        {
            if (e.Key == Key.Escape) { assets.Back(); e.Handled = true; }
            else if (command && e.Key == Key.S) { ShowToast("请先确认或取消素材替换。"); e.Handled = true; }
            else if (e.Source is not TextBox && command && e.Key != Key.Tab) e.Handled = true;
            return;
        }
        if ((e.Source is TextBox or NumericUpDown) && !(command && e.Key == Key.S)) return;
        try
        {
            canvas.CommitKeyboardMove();
            if (command && e.Key == Key.S) { e.Handled = true; await SaveAsync(); }
            else if (command && e.Key == Key.O) { e.Handled = true; await OpenAsync(); }
            else if (command && e.Key == Key.Z) { e.Handled = true; if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) editor.Redo(); else editor.Undo(); }
            else if (command && e.Key == Key.Y) { e.Handled = true; editor.Redo(); }
            else if (command && e.Key == Key.D && editor.SelectedControlId is { } copyId) { e.Handled = true; TemplateLayerCommands.Duplicate(editor, copyId, appendCopySuffix: false); }
            else if (e.Key == Key.Escape && editor.IsTransactionActive) { e.Handled = true; canvas.CancelGesture(); }
            else if (e.Key == Key.F2 && editor.SelectedControlId is { } renameId)
            { e.Handled = true; layers.BeginRename(renameId); }
            else if (e.Key is Key.Delete or Key.Back && editor.SelectedControlId is { } id)
            { e.Handled = true; await DeleteCanvasLayerAsync(id); }
        }
        catch (Exception ex) { ShowToast(ex.Message, true); }
    }

    private void ShowToast(string message, bool error = false)
    {
        if (!disposing) toast.Show(message, error);
    }
}
