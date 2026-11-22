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
    private readonly StackPanel layers = new() { Spacing = 4, Margin = new Thickness(10) };
    private readonly TemplateInspector inspector = new();
    private readonly DesignerToolbar toolbar;
    private readonly Grid editorWorkspace;
    private readonly TextBlock status = new() { Margin = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly NativeToast toast = new();
    private WMTemplateEditorState editor = null!;
    private WMNativeDesignerSession renderer = null!;
    private Task renderTask = Task.CompletedTask;
    private string? templateDirectory;
    private bool closing;
    private bool closeApproved;
    private bool ownerCloseApproved;
    private bool saving;
    private readonly TaskCompletionSource closedCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string? defaultTemplatesRoot;
    private readonly Func<WMCanvas, Task>? applyInstance;
    public event Action<string>? TemplateSaved;

    public MainWindow(WMCanvas? document = null, string? configPath = null, string? defaultTemplatesRoot = null,
        Func<WMCanvas, Task>? applyInstance = null)
    {
        this.applyInstance = applyInstance;
        this.defaultTemplatesRoot = defaultTemplatesRoot;
        ClosingBehavior = WindowClosingBehavior.OwnerWindowOnly;
        templateDirectory = configPath is null ? null : Path.GetDirectoryName(configPath);
        Title = "轻影 / 模板编辑器";
        Width = 1360; Height = 860; MinWidth = 1000; MinHeight = 640;
        var root = new Grid { RowDefinitions = new RowDefinitions("48,*,30") };
        toolbar = new DesignerToolbar(applyInstance is not null);
        toolbar.ExitRequested += Close;
        toolbar.UndoRequested += () => { if (!saving) editor.Undo(); };
        toolbar.RedoRequested += () => { if (!saving) editor.Redo(); };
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
        var left = new DockPanel { Background = Brushes.White };
        var add = new WrapPanel { Margin = new Thickness(8), Orientation = Orientation.Horizontal };
        foreach (var item in new[] { ("square", "容器", typeof(WMContainer)), ("text-t", "文字", typeof(WMText)),
                     ("image", "图片", typeof(WMLogo)), ("minus", "线条", typeof(WMLine)) })
            add.Children.Add(Tool(item.Item1, item.Item2, () => AddAsync(item.Item3)));
        DockPanel.SetDock(add, Dock.Top);
        left.Children.Add(add);
        left.Children.Add(new ScrollViewer { Content = layers });
        work.Children.Add(left);
        work.Children.Add(At(canvas, 0, 1));
        work.Children.Add(At(inspector, 0, 2));
        root.Children.Add(At(work, 1, 0));
        root.Children.Add(At(status, 2, 0));
        var overlay = new Grid();
        overlay.Children.Add(root);
        overlay.Children.Add(toast);
        Content = overlay;
        inspector.ReportError = message => ShowToast(message, true);
        inspector.GetFrame = () => canvas.CurrentFrame;
        inspector.PickResourceAsync = async kind =>
        {
            var options = new FilePickerOpenOptions
            {
                Title = kind == InspectorResourceKind.Font ? "选择字体" : "选择图片",
                FileTypeFilter = kind == InspectorResourceKind.Font
                    ? [new FilePickerFileType("字体") { Patterns = ["*.ttf", "*.otf", "*.ttc"] }]
                    : [FilePickerFileTypes.ImageAll]
            };
            var files = await StorageProvider.OpenFilePickerAsync(options);
            return files.FirstOrDefault()?.TryGetLocalPath();
        };
        KeyDown += HandleShortcut;
        Closing += async (_, e) =>
        {
            if (closeApproved) return;
            e.Cancel = true;
            if (closing || saving) return;
            closing = true;
            try
            {
                if (!ownerCloseApproved && !await ConfirmDiscardAsync()) return;
                inspector.Dispose();
                await renderTask;
                await renderer.DisposeAsync();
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

    public async Task<bool> RequestCloseAsync()
    {
        if (closeApproved) return true;
        if (closing || saving || !await ConfirmDiscardAsync()) return false;
        ownerCloseApproved = true; Close(); await closedCompletion.Task; return true;
    }

    private static T At<T>(T control, int row, int column) where T : Control
    { Grid.SetRow(control, row); Grid.SetColumn(control, column); return control; }

    private async Task RunCommandAsync(Func<Task> action)
    { try { await action(); } catch (Exception ex) { ShowToast(ex.Message, true); } }

    private MenuItem MenuCommand(string icon, string label, Func<Task> action)
    {
        var item = new MenuItem { Header = label, Icon = new PhosphorIcon(icon) };
        item.Click += async (_, _) => await RunCommandAsync(action); return item;
    }

    private void RefreshToolbar()
    {
        if (editor is null) return;
        editorWorkspace.IsEnabled = !saving;
        toolbar.Present(editor.Draft.Name, editor.IsDirty,
            editor.CanUndo && !editor.IsTransactionActive && !saving, editor.CanRedo && !editor.IsTransactionActive && !saving, canvas.Zoom, saving);
    }

    private Button Tool(string icon, string text, Func<Task> action)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new PhosphorIcon(icon));
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = content, Classes = { "tool" } };
        ToolTip.SetTip(button, text);
        button.Click += async (_, _) => { try { await action(); } catch (Exception ex) { ShowToast(ex.Message, true); } };
        return button;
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
        renderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        canvas.Editor = editor;
        canvas.Fit();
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
            var requestedRenderer = renderer;
            using var result = await requestedRenderer.RenderAsync(editor.Draft, change);
            if (result is null || closeApproved || !ReferenceEquals(renderer, requestedRenderer)
                || result.Version != requestedRenderer.LatestVersion) return;
            canvas.Present(result);
            status.Text = $"{result.Frame.CanvasWidth} × {result.Frame.CanvasHeight}";
        }
        catch (Exception ex) { ShowToast($"预览失败：{ex.Message}", true); }
    }

    private void RebuildPanels()
    {
        RefreshToolbar();
        layers.Children.Clear();
        foreach (var node in WMControlTree.Flatten(editor.Draft))
        {
            var depth = WMControlTree.FindParent(editor.Draft, node.ID) is null ? 0 : 1;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var button = new Button
            {
                Content = string.IsNullOrWhiteSpace(node.Name) ? NodeLabel(node) : node.Name,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(depth * 12, 0, 0, 0),
                Background = node.ID == editor.SelectedControlId ? new SolidColorBrush(Color.Parse("#E8EDF8")) : Brushes.Transparent
            };
            button.Click += (_, _) => editor.Select(node.ID);
            Point? dragOrigin = null;
            button.PointerPressed += (_, e) => dragOrigin = e.GetPosition(button);
            button.PointerMoved += async (_, e) =>
            {
                if (dragOrigin is not { } start || !e.GetCurrentPoint(button).Properties.IsLeftButtonPressed
                    || ((Vector)(e.GetPosition(button) - start)).Length < 6) return;
                dragOrigin = null;
                var data = new DataObject();
                data.Set("watermark-layer", node.ID);
                await DragDrop.DoDragDrop(e, data, DragDropEffects.Move);
            };
            DragDrop.SetAllowDrop(button, true);
            button.AddHandler(DragDrop.DragOverEvent, (_, e) =>
                e.DragEffects = e.Data.Contains("watermark-layer") ? DragDropEffects.Move : DragDropEffects.None);
            button.AddHandler(DragDrop.DropEvent, (_, e) =>
            {
                if (e.Data.Get("watermark-layer") is not string sourceId || sourceId == node.ID) return;
                try
                {
                    var parent = WMControlTree.FindParent(editor.Draft, node.ID);
                    var siblings = parent?.Controls ?? editor.Draft.Children;
                    var index = siblings.IndexOf(node);
                    if (canvas.CurrentFrame is not { } current) return;
                    Edit("调整图层顺序", () =>
                    {
                        if (!WMControlTree.MovePreservingVisualBounds(editor.Draft, sourceId, parent?.ID,
                            index, current.Layers.Select(layer => layer.Bounds).ToArray(), current.CanvasWidth, current.CanvasHeight))
                            throw new InvalidOperationException("不能移动到该图层位置。");
                    });
                }
                catch (Exception ex) { ShowToast(ex.Message, true); }
            });
            row.Children.Add(button);
            row.Children.Add(At(Tool(node.IsLocked ? "lock" : "lock-open", "", () =>
            {
                editor.Mutate("锁定图层", () => node.IsLocked = !node.IsLocked, WMTemplateChangeKind.Selection, [node.ID]);
                return Task.CompletedTask;
            }), 0, 1));
            layers.Children.Add(row);
        }
        inspector.Display(editor);
    }

    private static string NodeLabel(IWMControl node) => node switch
    { WMText => "文字", WMLogo => "图片", WMLine => "分割线", _ => "容器" };

    private void Edit(string label, Action mutation)
    {
        var kind = WMTemplatePropertyChangeClassifier.Classify(editor.SelectedControlId is null, label)
            | WMTemplateChangeKind.Layout;
        if (label is "添加图层" or "复制图层" or "删除图层" or "调整图层顺序")
            kind |= WMTemplateChangeKind.Order | WMTemplateChangeKind.Resource;
        editor.Mutate(label, mutation, kind, editor.SelectedControlId is { } id ? [id] : []);
    }

    private async Task AddAsync(Type type)
    {
        if (type == typeof(WMText))
        {
            await new APIHelper().DownloadFonts([Global.DefaultFont]);
            if (!Global.TryGetFont(Global.DefaultFont, out _))
                throw new IOException("默认字体未就绪，请联网重试或导入包含字体资源的模板。");
        }
        IWMControl? added = null;
        var parent = editor.SelectedControlId is { } selectedId && WMControlTree.Find(editor.Draft, selectedId) is WMContainer
            ? selectedId : null;
        Edit("添加图层", () => added = WMControlTree.Add(editor.Draft, type, parent));
        editor.Select(added?.ID);
        await Task.CompletedTask;
    }

    private async Task NewAsync()
    {
        if (saving) return;
        if (!await ConfirmDiscardAsync()) return;
        await renderTask;
        await renderer.DisposeAsync();
        templateDirectory = null;
        LoadDocument(NewCanvas());
    }

    private async Task OpenAsync()
    {
        if (saving) return;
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
        if (saving) return;
        saving = true; RefreshToolbar();
        try { await SaveCoreAsync(); }
        finally { saving = false; RefreshToolbar(); }
    }

    private async Task SaveCoreAsync()
    {
        if (applyInstance is not null)
        {
            await applyInstance(editor.Draft); editor.MarkSaved();
            saving = false; RefreshToolbar();
            await RequestCloseAsync(); return;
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
        await new WMTemplateStore().SaveAsync(editor.Draft, root);
        templateDirectory = Path.Combine(root, editor.Draft.ID);
        editor.MarkSaved();
        RebuildPanels();
        TemplateSaved?.Invoke(editor.Draft.ID);
        ShowToast("模板已保存");
    }

    private async Task ExportAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        { Title = "导出当前预览", SuggestedFileName = editor.Draft.Name + ".jpg", DefaultExtension = "jpg" });
        if (file is null) return;
        await renderTask;
        var result = await renderer.FlushAsync();
        if (result is null) return;
        await using var output = await file.OpenWriteAsync();
        output.SetLength(0);
        await output.WriteAsync(result.ImageBytes);
        ShowToast("预览已导出");
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        if (!editor.IsDirty) return true;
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
        if (saving) { e.Handled = true; return; }
        if (e.Source is TextBox or NumericUpDown) return;
        try
        {
            var command = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
            if (command && e.Key == Key.S) { e.Handled = true; await SaveAsync(); }
            else if (command && e.Key == Key.O) { e.Handled = true; await OpenAsync(); }
            else if (command && e.Key == Key.Z) { e.Handled = true; if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) editor.Redo(); else editor.Undo(); }
            else if (command && e.Key == Key.Y) { e.Handled = true; editor.Redo(); }
            else if (e.Key == Key.Escape && editor.IsTransactionActive) { e.Handled = true; canvas.CancelGesture(); }
            else if (e.Key == Key.Delete && editor.SelectedControlId is { } id)
            { e.Handled = true; Edit("删除图层", () => WMControlTree.Remove(editor.Draft, id)); editor.Select(null); }
        }
        catch (Exception ex) { ShowToast(ex.Message, true); }
    }

    private void ShowToast(string message, bool error = false)
    {
        toast.Show(message, error);
    }
}
