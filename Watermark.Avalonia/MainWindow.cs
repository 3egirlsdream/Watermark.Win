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
    private readonly StackPanel inspector = new() { Spacing = 12, Margin = new Thickness(16) };
    private readonly TextBlock title = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock status = new() { Margin = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border toast;
    private readonly TextBlock toastText = new();
    private readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private WMTemplateEditorState editor = null!;
    private WMNativeDesignerSession renderer = null!;
    private Task renderTask = Task.CompletedTask;
    private string? templateDirectory;
    private bool closing;
    private bool closeApproved;

    public MainWindow()
    {
        Title = "轻影 / Watermark";
        Width = 1360; Height = 860; MinWidth = 1000; MinHeight = 640;
        var root = new Grid { RowDefinitions = new RowDefinitions("44,*,30") };
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Background = Brushes.White };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(10, 6) };
        actions.Children.Add(Tool("plus-square", "新建", NewAsync));
        actions.Children.Add(Tool("folder-open", "打开模板", OpenAsync));
        actions.Children.Add(Tool("floppy-disk", "保存", SaveAsync));
        actions.Children.Add(Tool("arrow-counter-clockwise", "撤销", () => { editor.Undo(); return Task.CompletedTask; }));
        actions.Children.Add(Tool("arrow-clockwise", "重做", () => { editor.Redo(); return Task.CompletedTask; }));
        toolbar.Children.Add(actions);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        toolbar.Children.Add(At(title, 0, 1));
        var end = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(10, 6) };
        end.Children.Add(Tool("corners-out", "适应画布", () => { canvas.Fit(); return Task.CompletedTask; }));
        end.Children.Add(Tool("export", "导出预览", ExportAsync));
        toolbar.Children.Add(At(end, 0, 2));
        root.Children.Add(toolbar);
        var work = new Grid { ColumnDefinitions = new ColumnDefinitions("216,*,300") };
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
        work.Children.Add(At(new ScrollViewer { Content = inspector, Background = Brushes.White }, 0, 2));
        root.Children.Add(At(work, 1, 0));
        root.Children.Add(At(status, 2, 0));
        var overlay = new Grid();
        overlay.Children.Add(root);
        toast = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#292B31")), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 10), Margin = new Thickness(20, 20, 20, 50),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            IsVisible = false, Child = toastText
        };
        toastText.Foreground = Brushes.White;
        overlay.Children.Add(toast);
        Content = overlay;
        toastTimer.Tick += (_, _) => { toast.IsVisible = false; toastTimer.Stop(); };
        KeyDown += HandleShortcut;
        Closing += async (_, e) =>
        {
            if (closeApproved) return;
            e.Cancel = true;
            if (closing) return;
            closing = true;
            try
            {
                if (!await ConfirmDiscardAsync()) return;
                await renderTask;
                await renderer.DisposeAsync();
                canvas.Dispose();
                toastTimer.Stop();
                closeApproved = true;
                Close();
            }
            finally { closing = false; }
        };
        LoadDocument(NewCanvas());
    }

    private static T At<T>(T control, int row, int column) where T : Control
    { Grid.SetRow(control, row); Grid.SetColumn(control, column); return control; }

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
        editor.DetailedChanged += change =>
        {
            title.Text = editor.Draft.Name + (editor.IsDirty ? " •" : "");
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
            using var result = await renderer.RenderAsync(editor.Draft, change);
            if (result is null || closeApproved) return;
            canvas.Present(result);
            status.Text = $"{result.Frame.CanvasWidth} × {result.Frame.CanvasHeight}";
        }
        catch (Exception ex) { ShowToast($"预览失败：{ex.Message}", true); }
    }

    private void RebuildPanels()
    {
        title.Text = editor.Draft.Name + (editor.IsDirty ? " •" : "");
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
        inspector.Children.Clear();
        var selected = editor.SelectedControlId is { } id ? WMControlTree.Find(editor.Draft, id) : null;
        inspector.Children.Add(new TextBlock { Text = selected is null ? "画布" : NodeLabel(selected), FontWeight = FontWeight.SemiBold, FontSize = 14 });
        if (selected is null)
        {
            TextField("模板名称", editor.Draft.Name, value => editor.Draft.Name = value);
            Number("画布宽度", editor.Draft.CanvasSizing.ReferenceWidth, value => editor.Draft.CanvasSizing.ReferenceWidth = (int)value, 1, 30000);
            Number("画布高度", editor.Draft.CanvasSizing.ReferenceHeight, value => editor.Draft.CanvasSizing.ReferenceHeight = (int)value, 1, 30000);
            TextField("背景颜色", editor.Draft.BackgroundColor, value => editor.Draft.BackgroundColor = value);
            return;
        }
        TextField("名称", selected.Name ?? "", value => selected.Name = value);
        var visible = new CheckBox { Content = "显示", IsChecked = selected.Enabled };
        visible.IsCheckedChanged += (_, _) => Edit("显示图层", () => selected.Enabled = visible.IsChecked == true);
        inspector.Children.Add(visible);
        Number("宽度 %（0 为自动）", selected.Style.Width.IsAuto ? 0 : selected.Style.Width.Value,
            value => selected.Style.Width = value == 0 ? WMStyleLength.Auto() : WMStyleLength.Percent(value), 0, 1000);
        Number("高度 %（0 为自动）", selected.Style.Height.IsAuto ? 0 : selected.Style.Height.Value,
            value => selected.Style.Height = value == 0 ? WMStyleLength.Auto() : WMStyleLength.Percent(value), 0, 1000);
        if (selected.Style.Position == WMPosition.Absolute)
        {
            Number("左侧 %", selected.Style.Left?.Value ?? 0, value => { selected.Style.Left = WMStyleLength.Percent(value); selected.Style.Right = null; }, -100, 100);
            Number("顶部 %", selected.Style.Top?.Value ?? 0, value => { selected.Style.Top = WMStyleLength.Percent(value); selected.Style.Bottom = null; }, -100, 100);
            Number("旋转 °", selected.Style.Transform.Rotation, value => selected.Style.Transform.Rotation = value, -360, 360);
        }
        if (selected is WMText text)
        {
            inspector.Children.Add(Tool("text-aa", "选择字体文件", async () =>
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                { Title = "选择字体", FileTypeFilter = [new FilePickerFileType("字体") { Patterns = ["*.ttf", "*.otf", "*.ttc"] }] });
                var path = files.FirstOrDefault()?.TryGetLocalPath();
                if (path is not null) Edit("替换字体", () => text.FontFamily = path);
            }));
            Number("字号", text.FontSize, value => text.FontSize = value, .1, 25);
            Number("字距", text.LetterSpacing, value => text.LetterSpacing = value, -1, 3, .1);
            TextField("文字颜色", text.FontColor, value => text.FontColor = value);
            foreach (var exif in text.Exifs)
            {
                TextField("EXIF Key（空为固定文字）", exif.Key ?? "", value => exif.Key = value);
                TextField("前缀 / 固定文字", exif.Prefix ?? "", value => exif.Prefix = value);
                TextField("后缀", exif.Suffix ?? "", value => exif.Suffix = value);
            }
        }
        if (selected is WMLine line)
        {
            Number("粗细", line.Thickness, value => line.Thickness = (int)value, 1, 100);
            TextField("颜色", line.Color, value => line.Color = value);
        }
        if (selected is WMLogo logo)
            inspector.Children.Add(Tool("image", "选择图片", async () =>
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "选择图片", FileTypeFilter = [FilePickerFileTypes.ImageAll] });
                var path = files.FirstOrDefault()?.TryGetLocalPath();
                if (path is not null) Edit("替换图片", () => { logo.Path = path; logo.AutoSetLogo = false; });
            }));
        var commands = new WrapPanel();
        commands.Children.Add(Tool("copy", "复制", () => { Edit("复制图层", () => WMControlTree.Duplicate(editor.Draft, selected.ID)); return Task.CompletedTask; }));
        commands.Children.Add(Tool("trash", "删除", () => { Edit("删除图层", () => WMControlTree.Remove(editor.Draft, selected.ID)); editor.Select(null); return Task.CompletedTask; }));
        inspector.Children.Add(commands);
    }

    private static string NodeLabel(IWMControl node) => node switch
    { WMText => "文字", WMLogo => "图片", WMLine => "分割线", _ => "容器" };

    private void TextField(string label, string value, Action<string> apply)
    {
        inspector.Children.Add(new TextBlock { Text = label, Foreground = Brushes.DimGray });
        var input = new TextBox { Text = value };
        input.LostFocus += (_, _) => { if (input.Text != value) Edit(label, () => apply(input.Text ?? "")); };
        inspector.Children.Add(input);
    }

    private void Number(string label, double value, Action<double> apply, double min, double max, double step = 1)
    {
        inspector.Children.Add(new TextBlock { Text = label, Foreground = Brushes.DimGray });
        var input = new NumericUpDown { Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step, Value = (decimal)Math.Clamp(value, min, max) };
        input.LostFocus += (_, _) => { if (input.Value is { } next && (double)next != value) Edit(label, () => apply((double)next)); };
        inspector.Children.Add(input);
    }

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
        Edit("添加图层", () => added = WMControlTree.Add(editor.Draft, type, null));
        editor.Select(added?.ID);
        await Task.CompletedTask;
    }

    private async Task NewAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        await renderTask;
        await renderer.DisposeAsync();
        templateDirectory = null;
        LoadDocument(NewCanvas());
        canvas.Fit();
    }

    private async Task OpenAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        { Title = "打开模板 config.json", FileTypeFilter = [new FilePickerFileType("模板") { Patterns = ["*.json"] }] });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path is null) return;
        var json = await File.ReadAllTextAsync(path);
        Newtonsoft.Json.Linq.JObject.Parse(json); // ReadConfig tolerates corrupt input; the editor must report it.
        var document = Global.ReadConfig(json);
        var directory = Path.GetDirectoryName(path)!;
        foreach (var node in Global.EnumerateControls(document))
        {
            if (node is WMLogo logo && !string.IsNullOrWhiteSpace(logo.Path) && !Path.IsPathRooted(logo.Path)) logo.Path = Path.Combine(directory, logo.Path);
            if (node is WMContainer container && !string.IsNullOrWhiteSpace(container.Path) && !Path.IsPathRooted(container.Path)) container.Path = Path.Combine(directory, container.Path);
            if (node is WMText text && !Path.IsPathRooted(text.FontFamily)
                && File.Exists(Path.Combine(directory, text.FontFamily))) text.FontFamily = Path.Combine(directory, text.FontFamily);
        }
        var photo = Path.Combine(directory, "default.jpg");
        if (File.Exists(photo)) document.Path = photo;
        await renderTask;
        await renderer.DisposeAsync();
        templateDirectory = directory;
        LoadDocument(document);
        canvas.Fit();
    }

    private async Task SaveAsync()
    {
        string root;
        if (templateDirectory is null)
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
        toastText.Text = message;
        toast.Background = new SolidColorBrush(Color.Parse(error ? "#A82D36" : "#292B31"));
        toast.IsVisible = true;
        toastTimer.Stop(); toastTimer.Start();
    }
}
