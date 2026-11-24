using Color = Avalonia.Media.Color;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed class MainWindow : Window
{
    private readonly TemplateCanvas canvas = new();
    private readonly DesignerLayerTree layers = new();
    private readonly TemplateInspector inspector = new();
    private readonly DesignerToolbar toolbar;
    private readonly Grid editorWorkspace;
    private readonly TextBlock status = new() { Margin = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly NativeToast toast = new();
    private WMTemplateEditorState editor = null!;
    private WMNativeDesignerSession renderer = null!;
    private Task renderTask = Task.CompletedTask;
    private long presentedVersion = -1;
    private string? templateDirectory;
    private bool closing;
    private bool closeApproved;
    private bool ownerCloseApproved;
    private bool saving;
    private TaskCompletionSource? saveCompletion;
    private bool editingContent;
    private bool pickingResource;
    private readonly IWMResourceLibraryService resourceLibrary;
    private readonly TaskCompletionSource closedCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string? defaultTemplatesRoot;
    private readonly Func<WMCanvas, Task>? applyInstance;
    private readonly Func<WMCanvas, string, Task>? saveTemplate;
    private readonly NativeTemplateInstancePresenter? instancePreview;
    private long LatestPreviewVersion => instancePreview?.LatestVersion ?? renderer.LatestVersion;
    public event Action<string>? TemplateSaved;

    public MainWindow(WMCanvas? document = null, string? configPath = null, string? defaultTemplatesRoot = null,
        Func<WMCanvas, Task>? applyInstance = null, IWMResourceLibraryService? resources = null, NativeTemplateInstancePresenter? instancePreview = null,
        Func<WMCanvas, string, Task>? saveTemplate = null)
    {
        this.instancePreview = instancePreview;
        applyInstance ??= instancePreview is null ? null : draft => instancePreview.CommitAsync(draft);
        this.applyInstance = applyInstance;
        this.saveTemplate = saveTemplate;
        if (instancePreview is not null) inspector.PrimarySourceSize = () => instancePreview.SourceSize;
        resourceLibrary = resources ?? new WMResourceLibraryService(new APIHelper());
        this.defaultTemplatesRoot = defaultTemplatesRoot;
        ClosingBehavior = WindowClosingBehavior.OwnerWindowOnly;
        templateDirectory = configPath is null ? null : Path.GetDirectoryName(configPath);
        Title = "轻影 / 模板编辑器";
        Width = 1360; Height = 860; MinWidth = 1000; MinHeight = 640;
        var root = new Grid { RowDefinitions = new RowDefinitions("48,*,30") };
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
        commands.Add(MenuCommand("images", "图片工作台", () =>
        {
            if (Owner is PhotoWorkspaceWindow workspace) workspace.Activate();
            else new PhotoWorkspaceWindow(() => editor.Draft).Show();
            return Task.CompletedTask;
        }));
        commands.Add(MenuCommand("export", "导出预览", ExportAsync));
        toolbar.MoreMenu.ItemsSource = commands;
        root.Children.Add(toolbar);
        var work = editorWorkspace = new Grid { ColumnDefinitions = new ColumnDefinitions("248,*,300") };
        layers.AddRequested = AddAsync;
        layers.GetFrame = () => renderTask.IsCompleted && presentedVersion == LatestPreviewVersion ? canvas.CurrentFrame : null;
        layers.ConfirmDeleteAsync = (name, descendants) => NativeDialogs.ConfirmAsync(this, "删除图层", $"删除“{name}”及其 {descendants} 个子图层？删除后仍可通过撤销恢复。");
        layers.Failed += message => ShowToast(message, true);
        layers.BusyChanged += RefreshToolbar;
        work.Children.Add(layers);
        work.Children.Add(At(canvas, 0, 1));
        work.Children.Add(At(inspector, 0, 2));
        root.Children.Add(At(work, 1, 0));
        root.Children.Add(At(status, 2, 0));
        var overlay = new Grid();
        overlay.Children.Add(root);
        overlay.Children.Add(toast);
        Content = overlay;
        inspector.ReportError = message => ShowToast(message, true);
        inspector.DeleteRequested = layers.DeleteAsync;
        inspector.DuplicateRequested = layers.Duplicate;
        inspector.EditTextContentRequested = EditTextContentAsync;
        canvas.RenameRequested += _ => inspector.FocusName();
        canvas.DeleteRequested += id => _ = layers.DeleteAsync(id);
        canvas.SaveRequested += async () => await RunCommandAsync(SaveAsync);
        inspector.GetFrame = () => canvas.CurrentFrame;
        inspector.PickResourceAsync = async kind =>
        {
            if (pickingResource) return null;
            pickingResource = true; RefreshToolbar();
            try { return await NativeResourcePicker.PickAsync(this, kind, resourceLibrary); }
            finally { pickingResource = false; RefreshToolbar(); }
        };
        KeyDown += HandleShortcut;
        Closing += async (_, e) =>
        {
            if (closeApproved) return;
            e.Cancel = true;
            if (closing || saving || editingContent || pickingResource || layers.IsBusy) return;
            closing = true;
            try
            {
                if (!ownerCloseApproved && !await ConfirmDiscardAsync()) return;
                inspector.Dispose();
                layers.Dispose();
                var instanceDisposal = instancePreview?.DisposeAsync().AsTask();
                await renderTask;
                await renderer.DisposeAsync();
                if (instanceDisposal is not null) await instanceDisposal;
                canvas.Dispose();
                toast.Dispose();
                closeApproved = true;
                // Resource disposal can complete synchronously inside Closing; close on the
                // next dispatcher turn so the window framework can finish the canceled request.
                Dispatcher.UIThread.Post(Close);
            }
            finally { closing = false; }
        };
        Closed += (_, _) => closedCompletion.TrySetResult();
        LoadDocument(document ?? NewCanvas());
    }

    public async Task<bool> RequestCloseAsync(bool waitForSave = false)
    {
        if (closeApproved) return true;
        // An owner close must drain an ordinary template save before releasing
        // its library. Direct/instance close requests retain their busy guard.
        if (waitForSave && saving && applyInstance is null && saveCompletion is { } pendingSave)
            await pendingSave.Task;
        if (closing || saving || editingContent || pickingResource || layers.IsBusy || !await ConfirmDiscardAsync()) return false;
        ownerCloseApproved = true; Close(); await closedCompletion.Task; return true;
    }

    private static T At<T>(T control, int row, int column) where T : Control
    { Grid.SetRow(control, row); Grid.SetColumn(control, column); return control; }

    private async Task RunCommandAsync(Func<Task> action)
    { try { await action(); } catch (Exception ex) { if (!closing && !closeApproved) ShowToast(ex.Message, true); } }

    private MenuItem MenuCommand(string icon, string label, Func<Task> action)
    {
        var item = new MenuItem { Header = label, Icon = new PhosphorIcon(icon) };
        item.Click += async (_, _) => await RunCommandAsync(action); return item;
    }

    private void RefreshToolbar()
    {
        if (editor is null) return;
        editorWorkspace.IsEnabled = !saving && !editingContent && !pickingResource && !layers.IsBusy;
        toolbar.Present(editor.Draft.Name, editor.IsDirty,
            editor.CanUndo && !editor.IsTransactionActive && !saving && !editingContent && !pickingResource && !layers.IsBusy,
            editor.CanRedo && !editor.IsTransactionActive && !saving && !editingContent && !pickingResource && !layers.IsBusy, canvas.Zoom, saving);
    }

    private static WMCanvas NewCanvas() => new()
    {
        Name = "未命名模板", LayoutSchemaVersion = 2,
        CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
        ImageProperties = new WMImage { Show = false }, BackgroundColor = "#FFFFFFFF"
    };

    private void LoadDocument(WMCanvas document)
    {
        editor = WMTemplateEditorState.Create(document);
        presentedVersion = -1;
        renderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        canvas.Editor = editor;
        canvas.Fit();
        editor.Changed += RefreshToolbar;
        editor.DetailedChanged += change =>
        {
            RefreshToolbar();
            canvas.InvalidateVisual();
            if (change.Phase != WMTemplateChangePhase.Update && change.Phase != WMTemplateChangePhase.Begin)
                RebuildPanels();
            if (!change.IsSelectionOnly && change.Phase != WMTemplateChangePhase.Begin)
                renderTask = RenderAsync(change);
        };
        RebuildPanels();
        renderTask = RenderAsync(WMTemplateChangeSet.Initial());
    }

    private async Task RenderAsync(WMTemplateChangeSet change)
    {
        try
        {
            if (instancePreview is not null)
            {
                var bound = await instancePreview.RenderAsync(editor.Draft, change);
                if (bound is null || closeApproved || !instancePreview.Present(canvas, bound)) return;
                presentedVersion = bound.Version; status.Text = $"{bound.Artifact.Width} × {bound.Artifact.Height}"; return;
            }
            var requestedRenderer = renderer;
            using var result = await requestedRenderer.RenderAsync(editor.Draft, change);
            if (result is null || closeApproved || !ReferenceEquals(renderer, requestedRenderer)
                || result.Version != requestedRenderer.LatestVersion) return;
            canvas.Present(result);
            presentedVersion = result.Version;
            status.Text = $"{result.Frame.CanvasWidth} × {result.Frame.CanvasHeight}";
        }
        catch (Exception ex) { ShowToast($"预览失败：{ex.Message}", true); }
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
            if (closing || closeApproved || !ReferenceEquals(editor, requestedEditor)) return;
            if (!Global.TryGetFont(Global.DefaultFont, out _))
                throw new IOException("默认字体未就绪，请联网重试或导入包含字体资源的模板。");
        }
        IWMControl? added = null;
        Edit("添加图层", () =>
        {
            added = WMControlTree.Add(editor.Draft, type, parent);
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
            await NativeTextContentDialog.EditAsync(this, origin, id, () => ReferenceEquals(editor, origin));
        }
        finally { editingContent = false; RefreshToolbar(); }
    }

    private async Task NewAsync()
    {
        if (applyInstance is not null || saving || editingContent || pickingResource || layers.IsBusy) return;
        if (!await ConfirmDiscardAsync()) return;
        await renderTask;
        await renderer.DisposeAsync();
        templateDirectory = null;
        LoadDocument(NewCanvas());
    }

    private async Task OpenAsync()
    {
        if (applyInstance is not null || saving || editingContent || pickingResource || layers.IsBusy) return;
        if (!await ConfirmDiscardAsync()) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        { Title = "打开模板 config.json", FileTypeFilter = [new FilePickerFileType("模板") { Patterns = ["*.json"] }] });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path is null) return;
        var document = await WMTemplateDocument.LoadAsync(path);
        var directory = Path.GetDirectoryName(path)!;
        await renderTask;
        await renderer.DisposeAsync();
        templateDirectory = directory;
        LoadDocument(document);
    }

    private async Task SaveAsync()
    {
        if (saving || editingContent || pickingResource || layers.IsBusy) return;
        canvas.CommitKeyboardMove();
        if (canvas.IsInteracting || !inspector.CommitPendingInputs()) return;
        inspector.CloseEditors();
        if (editor.IsTransactionActive) return;
        saving = true;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        saveCompletion = completion;
        RefreshToolbar();
        try { await SaveCoreAsync(); }
        finally { saving = false; RefreshToolbar(); completion.TrySetResult(); }
    }

    private async Task SaveCoreAsync()
    {
        if (applyInstance is not null)
        {
            if (instancePreview is not null) await renderTask;
            await applyInstance(editor.Draft); editor.MarkSaved();
            saving = false; RefreshToolbar();
            await RequestCloseAsync(); return;
        }
        while (true)
        {
            var latest = renderTask;
            await latest;
            if (ReferenceEquals(latest, renderTask)) break;
        }
        string root;
        if (templateDirectory is null && defaultTemplatesRoot is not null) root = defaultTemplatesRoot;
        else if (templateDirectory is null)
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "选择模板库文件夹" });
            root = folders.FirstOrDefault()?.TryGetLocalPath() ?? "";
            if (root.Length == 0) return;
        }
        else
        {
            // Store publishes <root>/<ID>; never overwrite a differently named imported folder.
            root = Directory.GetParent(templateDirectory)!.FullName;
            if (!string.Equals(Path.GetFileName(templateDirectory), editor.Draft.ID, StringComparison.OrdinalIgnoreCase))
                root = templateDirectory;
        }
        if (saveTemplate is not null) await saveTemplate(editor.Draft, root);
        else await new WMTemplateStore().SaveAsync(editor.Draft, root);
        templateDirectory = Path.Combine(root, editor.Draft.ID);
        editor.MarkSaved();
        RebuildPanels();
        TemplateSaved?.Invoke(editor.Draft.ID);
        ShowToast("模板已保存");
    }

    private async Task ExportAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        { Title = "导出当前预览", SuggestedFileName = editor.Draft.Name + (instancePreview is null ? ".jpg" : ".png"), DefaultExtension = instancePreview is null ? "jpg" : "png" });
        if (file is null) return;
        await renderTask;
        var current = instancePreview?.Current;
        WMDesignRenderResult? result = null;
        if (instancePreview is not null)
        { if (current is null || current.Version != instancePreview.LatestVersion || !instancePreview.IsCurrent) throw new InvalidOperationException("当前实例预览已失效，请重新打开编辑器。"); }
        else { result = await renderer.FlushAsync(); if (result is null) return; }
        await using var output = await file.OpenWriteAsync(); output.SetLength(0);
        if (current is not null)
        { await using var input = File.OpenRead(current.Artifact.FilePath); await input.CopyToAsync(output); }
        else await output.WriteAsync(result!.ImageBytes);
        ShowToast("预览已导出");
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        var validInputs = inspector.CommitPendingInputs();
        inspector.CloseEditors();
        if (validInputs && !editor.IsDirty) return true;
        var dialog = new Window { Title = "未保存的修改", Width = 360, Height = 160, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var content = new StackPanel { Margin = new Thickness(20), Spacing = 18 };
        content.Children.Add(new TextBlock { Text = "当前模板有未保存的修改，是否放弃？" });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "继续编辑" };
        cancel.Click += (_, _) => dialog.Close(false);
        var discard = new Button { Content = "放弃修改" };
        discard.Click += (_, _) => dialog.Close(true);
        buttons.Children.Add(cancel); buttons.Children.Add(discard); content.Children.Add(buttons); dialog.Content = content;
        return await dialog.ShowDialog<bool>(this);
    }

    private async void HandleShortcut(object? sender, KeyEventArgs e)
    {
        if (saving || editingContent || pickingResource || layers.IsBusy) { e.Handled = true; return; }
        var command = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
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
            { e.Handled = true; await layers.DeleteAsync(id); }
        }
        catch (Exception ex) { ShowToast(ex.Message, true); }
    }

    private void ShowToast(string message, bool error = false)
    {
        toast.Show(message, error);
    }
}
