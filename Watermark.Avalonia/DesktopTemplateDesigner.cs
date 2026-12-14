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
using Watermark.Razor.Components.Mac.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

/// <summary>Designer content shared by the workspace dialog and standalone host.</summary>
public sealed partial class DesktopTemplateDesigner : UserControl, IAsyncDisposable
{
    private readonly TemplateCanvas canvas = new() { DesktopDesignerViewport = true };
    private readonly DesignerLayerTree layers = new();
    private readonly TemplateInspector inspector = new();
    private readonly TemplateLayoutOverlay layoutOverlay;
    private readonly DesignerToolbar toolbar;
    private readonly Grid editorWorkspace;
    private readonly Grid overlayRoot, editorRoot;
    private readonly NativeToast toast = new();
    private readonly TextBlock statusCanvasInfo = new() { FontSize = 11, FontFamily = StudioTheme.MonoFont, Foreground = StudioTheme.InkSecondary, VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center };
    private readonly TextBlock statusSelectionInfo = new() { FontSize = 11, FontFamily = StudioTheme.MonoFont, Foreground = StudioTheme.InkPrimary, VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center };
    private readonly TextBlock statusHints = new() { Text = "拖动图层编辑 · 拖动空白处平移 · 滚轮缩放 · 双击文字编辑 · Alt临时关闭吸附", FontSize = 10, Foreground = StudioTheme.InkMuted, VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center };
    private ContextMenu? canvasContextMenu;
    private bool userResizedPanels;
    private WMTemplateEditorState editor = null!;
    private readonly ComponentDesignHost designHost = new();
    private CancellationTokenSource? instanceSourceCts;
    private Task instanceSourceTask = Task.CompletedTask;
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
    public WMComponentDesignEngine DesignEngine => designHost.Engine;
    public event Action<string>? TemplateSaved;
    public event Action? Closed;
    public bool IsClosed => closeApproved;
    public Task PendingDisposal => closedCompletion.Task;
    internal void SetToolbarBackButtonVisible(bool visible) => toolbar.SetBackButtonVisible(visible);
    private Window HostWindow => TopLevel.GetTopLevel(this) as Window
        ?? throw new InvalidOperationException("设计器尚未连接到桌面宿主。");

    private readonly IWMTemplateRenderer exportRenderer;

    public DesktopTemplateDesigner(WMCanvas? document = null, string? configPath = null, string? defaultTemplatesRoot = null,
        Func<WMCanvas, Task>? applyInstance = null, IWMResourceLibraryService? resources = null, NativeTemplateInstancePresenter? instancePreview = null,
        Func<WMCanvas, string, Task>? saveTemplate = null, IWMPosterAssetLibrary? posterAssets = null,
        Func<string, Stream?>? openAssetPreview = null, WMNativeTemplateLibraryHost? templateLibrary = null, IWMTemplateRenderer? exportRenderer = null,
        Func<string, bool, IWMPhotoPicker>? collagePhotoPicker = null)
    {
        collagePhotos = new CollagePhotoPicker(() => editor, () => !disposing && !closing && !saving && !pickingResource
            && assetEditor is null && !canvas.IsInteracting,
            collagePhotoPicker ?? ((title, multiple) => NativePhotoPicker.ForWindow(HostWindow, title, multiple)),
            busy => { pickingResource = busy; RefreshToolbar(); }, ShowToast);
        this.exportRenderer = exportRenderer ?? new WMTemplateRenderer(new WatermarkHelper());
        this.instancePreview = instancePreview;
        applyInstance ??= instancePreview is null ? null : draft => instancePreview.CommitDirectAsync(draft);
        this.applyInstance = applyInstance;
        designHost.Presented += _ =>
        {
            if (!disposing) RefreshStatusBar();
        };
        designHost.Failed += message =>
        {
            if (!disposing)
            {
                canvas.EndFailedPresentation();
                ShowToast($"预览失败：{message}", true);
            }
        };
        this.saveTemplate = saveTemplate;
        this.templateLibrary = templateLibrary;
        this.posterAssets = posterAssets;
        this.openAssetPreview = openAssetPreview;
        if (instancePreview is not null) inspector.PrimarySourceSize = () => instancePreview.SourceSize;
        resourceLibrary = resources ?? new WMResourceLibraryService(new APIHelper(), installDefaultLogos: true);
        this.defaultTemplatesRoot = defaultTemplatesRoot;
        templateDirectory = configPath is null ? null : Path.GetDirectoryName(configPath);
        Focusable = true; ClipToBounds = true;
        Background = StudioTheme.PanelSurface;
        var root = editorRoot = new Grid { RowDefinitions = new RowDefinitions("50,*,28") };
        toolbar = new DesignerToolbar(applyInstance is not null);
        toolbar.ExitRequested += Close;
        toolbar.UndoRequested += () => { if (!saving && !editingContent && !pickingResource && !layers.IsBusy) editor.Undo(); };
        toolbar.RedoRequested += () => { if (!saving && !editingContent && !pickingResource && !layers.IsBusy) editor.Redo(); };
        toolbar.FitRequested += canvas.Fit;
        toolbar.ZoomRequested += canvas.SetZoom;
        toolbar.SaveRequested += async () => await RunCommandAsync(SaveAsync);
        toolbar.ExportRequested += async () => await RunCommandAsync(ExportAsync);
        toolbar.QuickAddRequested += async type => await RunCommandAsync(() => AddAsync(type, ToolbarInsertContainer(type)?.ID));
        toolbar.SnapToggled += enabled => { canvas.SnappingEnabled = enabled; RefreshToolbar(); };
        canvas.ZoomChanged += _ => RefreshToolbar();
        var commands = new List<MenuItem>();
        if (applyInstance is null)
        {
            commands.Add(MenuCommand("plus-square", "新建空白模板", NewAsync));
            commands.Add(MenuCommand("folder-open", "打开模板 config.json", OpenAsync));
        }
        commands.Add(MenuCommand("shield-check", "校验模板配置", ValidateTemplateNowAsync));
        commands.Add(MenuCommand("images", "返回图片工作台", async () =>
        {
            if (HostWindow is PhotoWorkspaceWindow) await RequestCloseAsync();
            else new PhotoWorkspaceWindow(() => editor.Draft).Show();
        }));
        commands.Add(MenuCommand("export", "导出当前预览", ExportAsync));
        toolbar.MoreMenu.ItemsSource = commands;
        root.Children.Add(toolbar);
        var work = editorWorkspace = new Grid { ColumnDefinitions = new ColumnDefinitions("256,1,*,1,320"), ClipToBounds = true };
        work.ColumnDefinitions[0].MinWidth = 200; work.ColumnDefinitions[0].MaxWidth = 380;
        work.ColumnDefinitions[2].MinWidth = 340;
        work.ColumnDefinitions[4].MinWidth = 270; work.ColumnDefinitions[4].MaxWidth = 440;
        layers.AddRequested = AddAsync;
        layers.GetFrame = () => canvas.CurrentFrame;
        layers.ConfirmDeleteAsync = (name, descendants) => ConfirmLayerDeleteAsync(name, descendants, fromInspector: false);
        layers.Failed += message => ShowToast(message, true);
        layers.BusyChanged += OnLayerBusyChanged;
        layers.PickCollagePhotosRequested = collagePhotos.PickAsync;
        work.Children.Add(layers);
        var leftSplitter = CreateStudioSplitter();
        work.Children.Add(At(leftSplitter, 0, 1));
        layoutOverlay = new TemplateLayoutOverlay(canvas) { ReportError = message => ShowToast(message, true) };
        if (instancePreview is not null) layoutOverlay.PrimarySourceSize = () => instancePreview.SourceSize;
        canvasStage = new Grid { Children = { canvas, layoutOverlay } };
        work.Children.Add(At(new Border { Child = canvasStage, ClipToBounds = true }, 0, 2));
        var rightSplitter = CreateStudioSplitter();
        work.Children.Add(At(rightSplitter, 0, 3));
        work.Children.Add(At(inspector, 0, 4));
        root.Children.Add(At(work, 1, 0));
        var statusBar = BuildStatusBar();
        root.Children.Add(At(statusBar, 2, 0));
        var overlay = overlayRoot = new Grid();
        overlay.Children.Add(root);
        overlay.Children.Add(toast);
        Content = overlay;
        inspector.ReportError = message => ShowToast(message, true);
        inspector.DeleteRequested = id => layers.DeleteAsync(id, (name, descendants) => ConfirmLayerDeleteAsync(name, descendants, fromInspector: true));
        inspector.DuplicateRequested = layers.Duplicate;
        inspector.EditTextContentRequested = EditTextContentAsync;
        inspector.EditAssetRequested = OpenAssetEditor;
        inspector.PickCollagePhotoRequested = collagePhotos.PickAsync;
        canvas.RenameRequested += _ => inspector.FocusName();
        canvas.DeleteRequested += id => _ = DeleteCanvasLayerAsync(id);
        canvas.SaveRequested += async () => await RunCommandAsync(SaveAsync);
        canvas.EditTextRequested += async id => await RunCommandAsync(() => EditTextContentAsync(id));
        canvas.EditAssetRequested += id =>
        {
            if (WMControlTree.Find(editor.Draft, id) is { IsLocked: false } node) OpenAssetEditor(node);
        };
        canvas.PickCollagePhotoRequested += id => _ = collagePhotos.PickAsync(id);
        canvas.CanvasContextRequested += ShowCanvasContextMenu;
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
        var assetsOpen = assetEditor is not null;
        var compact = availableSize.Width <= 1040;
        var columns = editorWorkspace.ColumnDefinitions;
        if (!userResizedPanels || assetsOpen)
        {
            columns[0].Width = new GridLength(assetsOpen || compact ? 224 : 256);
            columns[2].MinWidth = assetsOpen || !compact ? 360 : 300;
            columns[4].Width = new GridLength(assetsOpen ? Math.Clamp(availableSize.Width - 600, 420, 520) : compact ? 280 : 320);
        }
        return base.MeasureOverride(availableSize);
    }

    private GridSplitter CreateStudioSplitter()
    {
        var splitter = new GridSplitter
        {
            ResizeDirection = GridResizeDirection.Columns,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            Classes = { "fk-splitter" }
        };
        splitter.DragCompleted += (_, _) => userResizedPanels = true;
        return splitter;
    }

    private Border BuildStatusBar()
    {
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 14, Margin = new Thickness(12, 0) };
        bar.Children.Add(statusCanvasInfo);
        bar.Children.Add(At(new Border { Width = 1, Height = 12, Background = StudioTheme.Border, VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center }, 0, 1));
        bar.Children.Add(At(statusSelectionInfo, 0, 2));
        bar.Children.Add(At(statusHints, 0, 3));
        return new Border
        {
            Height = 28,
            Background = StudioTheme.StatusBarSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = bar
        };
    }

    private WMContainer? ToolbarInsertContainer(Type type)
    {
        if (type == typeof(WMCollageTemplate) || editor.SelectedControlId is not { } selection) return null;
        var container = WMControlTree.Find(editor.Draft, selection) as WMContainer
            ?? WMControlTree.FindParent(editor.Draft, selection);
        if (container is null || WMCollageTemplate.IsFrame(editor.Draft, container) || container.IsLocked) return null;
        return type == typeof(WMContainer) && WMControlTree.FindParent(editor.Draft, container.ID) is not null
            ? null : container;
    }

    private Task ValidateTemplateNowAsync()
    {
        var dir = templateDirectory ?? defaultTemplatesRoot ?? Path.GetTempPath();
        var results = WMTemplateValidator.Validate(editor.Draft, dir);
        var errors = results.Where(e => e.Severity == WMValidationSeverity.Error).ToList();
        var warnings = results.Where(e => e.Severity == WMValidationSeverity.Warning).ToList();
        if (errors.Count == 0 && warnings.Count == 0)
            ShowToast("模板校验通过");
        else if (errors.Count > 0)
            ShowToast($"发现 {errors.Count} 处错误：{errors[0].Message}", error: true);
        else
            ShowToast($"结构通过，有 {warnings.Count} 条提示：{warnings[0].Message}");
        return Task.CompletedTask;
    }

    private void ShowCanvasContextMenu(string? nodeId, Point point)
    {
        if (disposing || saving || editingContent || pickingResource || layers.IsBusy || assetEditor is not null) return;
        canvasContextMenu?.Close();
        var menu = new ContextMenu();
        menu.Items.Add(MenuCommand("layout", "打开布局设置", () => { layoutOverlay.Open(); return Task.CompletedTask; }));
        if (nodeId is not null && WMControlTree.Find(editor.Draft, nodeId) is { } node)
        {
            if (node is WMText && !node.IsLocked)
                menu.Items.Add(MenuCommand("pencil", "编辑文字内容 / EXIF", () => EditTextContentAsync(node.ID)));
            if (WMCollageTemplate.IsFrame(editor.Draft, node) && !node.IsLocked)
                menu.Items.Add(MenuCommand("frame-corners", "选择照片", () => collagePhotos.PickAsync(node.ID)));
            else if (node is WMLogo or WMContainer && !node.IsLocked)
                menu.Items.Add(MenuCommand("image", "替换素材图片", () => { OpenAssetEditor(node); return Task.CompletedTask; }));
            if (node is WMContainer { IsLocked: false } && !WMCollageTemplate.IsFrame(editor.Draft, node))
                AddLayerMenuItems(menu, node.ID);
            if (!node.IsLocked && node.Style.Position == WMPosition.Absolute)
            {
                var reference = WMControlTree.FindParent(editor.Draft, node.ID) is null ? "画布" : "容器";
                menu.Items.Add(new Separator());
                menu.Items.Add(MenuCommand("align-center-horizontal", reference + "水平居中", () =>
                {
                    var bounds = canvas.CurrentFrame?.Layers.FirstOrDefault(layer => layer.NodeId == node.ID)?.Bounds;
                    Edit("水平居中", () => TemplateLayoutPanel.AlignToParent(node, horizontal: global::Avalonia.Layout.HorizontalAlignment.Center, bounds: bounds));
                    return Task.CompletedTask;
                }));
                menu.Items.Add(MenuCommand("align-center-vertical", reference + "垂直居中", () =>
                {
                    var bounds = canvas.CurrentFrame?.Layers.FirstOrDefault(layer => layer.NodeId == node.ID)?.Bounds;
                    Edit("垂直居中", () => TemplateLayoutPanel.AlignToParent(node, vertical: global::Avalonia.Layout.VerticalAlignment.Center, bounds: bounds));
                    return Task.CompletedTask;
                }));
                if (!WMCollageTemplate.IsFrame(editor.Draft, node))
                {
                    menu.Items.Add(MenuCommand("arrow-up", "置于顶层 (Z+1)", () =>
                    {
                        Edit("上移层级", () => node.Style.ZIndex = Math.Min(20, node.Style.ZIndex + 1));
                        return Task.CompletedTask;
                    }));
                    menu.Items.Add(MenuCommand("arrow-down", "置于底层 (Z-1)", () =>
                    {
                        Edit("下移层级", () => node.Style.ZIndex = Math.Max(-20, node.Style.ZIndex - 1));
                        return Task.CompletedTask;
                    }));
                }
            }
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuCommand("copy", "复制图层 (Ctrl+D)", () => { layers.Duplicate(node.ID); return Task.CompletedTask; }));
            menu.Items.Add(MenuCommand(node.Enabled ? "eye-slash" : "eye", node.Enabled ? "隐藏图层" : "显示图层", () =>
            {
                editor.Mutate("切换可见性", () => node.Enabled = !node.Enabled, WMTemplateChangeKind.Paint, [node.ID]);
                return Task.CompletedTask;
            }));
            menu.Items.Add(MenuCommand(node.IsLocked ? "lock-open" : "lock", node.IsLocked ? "解锁图层" : "锁定图层", () =>
            {
                editor.Mutate("切换锁定", () => node.IsLocked = !node.IsLocked, WMTemplateChangeKind.Selection, [node.ID]);
                return Task.CompletedTask;
            }));
            if (!node.IsLocked)
                menu.Items.Add(MenuCommand("trash", "删除图层 (Delete)", () => DeleteCanvasLayerAsync(node.ID)));
        }
        else
        {
            AddLayerMenuItems(menu, null);
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuCommand("corners-out", "适合窗口 (Ctrl+0)", () => { canvas.Fit(); return Task.CompletedTask; }));
            menu.Items.Add(MenuCommand("crosshair", canvas.SnappingEnabled ? "关闭对齐吸附" : "开启对齐吸附", () =>
            {
                canvas.SnappingEnabled = !canvas.SnappingEnabled;
                RefreshToolbar();
                return Task.CompletedTask;
            }));
        }
        canvasContextMenu = menu;
        canvas.ContextMenu = menu;
        menu.Open(canvas);
    }

    private void AddLayerMenuItems(ContextMenu menu, string? parent)
    {
        var suffix = parent is null ? "" : "到此容器";
        if (parent is null || WMControlTree.FindParent(editor.Draft, parent) is null)
        {
            var label = parent is not null ? "添加子容器到此容器" : "添加容器";
            menu.Items.Add(MenuCommand("bounding-box", label, () => AddAsync(typeof(WMContainer), parent)));
        }
        menu.Items.Add(MenuCommand("text-t", "添加文字" + suffix, () => AddAsync(typeof(WMText), parent)));
        menu.Items.Add(MenuCommand("shapes", "添加图标" + suffix, () => AddAsync(typeof(WMLogo), parent)));
        menu.Items.Add(MenuCommand("minus", "添加分割线" + suffix, () => AddAsync(typeof(WMLine), parent)));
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
            if (ModalHost is { } activeModalHost && !ReferenceEquals(activeModalHost, overlayRoot))
                foreach (var dialog in activeModalHost.Children.OfType<DesktopLayerDeleteDialog>().ToArray()) await dialog.DisposeAsync();
            CloseAssetEditor();
            await assetDisposal;
            if (saving && saveCompletion is { } pendingSave) await pendingSave.Task;
            foreach (var dialog in overlayRoot.Children.OfType<DesktopTextContentDialog>().ToArray()) await dialog.DisposeAsync();
            if (ModalHost is { } activeTextHost && !ReferenceEquals(activeTextHost, overlayRoot))
                foreach (var dialog in activeTextHost.Children.OfType<DesktopTextContentDialog>().ToArray()) await dialog.DisposeAsync();
            layoutOverlay.Dispose(); inspector.Dispose(); layers.Dispose();
            var instanceDisposal = instancePreview?.DisposeAsync().AsTask();
            instanceSourceCts?.Cancel();
            instanceSourceCts?.Dispose();
            instanceSourceCts = null;
            try { await instanceSourceTask; } catch { }
            designHost.Detach(clearCanvas: false);
            try { await designHost.WaitForIdleAsync(); } catch { }
            designHost.Dispose();
            if (instanceDisposal is not null) await instanceDisposal;
            collagePhotos.ReleaseFiles();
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

    private void OnEditorChanged()
    {
        if (editor is null || disposing || editor.IsTransactionActive) return;
        RefreshToolbar();
    }

    private void RefreshToolbar()
    {
        if (editor is null || disposing) return;
        editorWorkspace.IsEnabled = !saving && !editingContent && !pickingResource && !layers.IsBusy;
        toolbar.Present(editor.Draft.Name, editor.IsDirty,
            editor.CanUndo && !editor.IsTransactionActive && !saving && !editingContent && !pickingResource && !layers.IsBusy,
            editor.CanRedo && !editor.IsTransactionActive && !saving && !editingContent && !pickingResource && !layers.IsBusy,
            canvas.Zoom, saving, canvas.SnappingEnabled);
        toolbar.PresentInsertTargets(ToolbarInsertContainer(typeof(WMContainer)), ToolbarInsertContainer(typeof(WMText)));
        RefreshStatusBar();
    }

    private void RefreshStatusBar()
    {
        if (editor is null) return;
        var sizing = editor.Draft.CanvasSizing;
        var collage = editor.Draft.PosterManifest.Kind == WMTemplateKind.Collage;
        var modeText = collage ? WMCollageTemplate.AspectLabel(sizing) : sizing.Mode == WMCanvasSizingMode.FollowPrimary
            ? "跟随主图"
            : $"固定 {sizing.ReferenceWidth}×{sizing.ReferenceHeight}";
        var layerCount = WMControlTree.Flatten(editor.Draft).Count;
        statusHints.Text = collage ? "拖动组件调整位置 · 拖动已有照片调整取景 · 滚轮缩放照片 · Alt关闭吸附"
            : "拖动图层编辑 · 拖动空白处平移 · 滚轮缩放 · 双击文字编辑 · Alt临时关闭吸附";
        statusCanvasInfo.Text = $"{modeText}  ·  {layerCount} 图层  ·  缩放 {Math.Round(canvas.Zoom * 100):0}%";
        if (editor.SelectedControlId is { } selectedId && WMControlTree.Find(editor.Draft, selectedId) is { } selected)
        {
            var posKind = selected.Style.Position == WMPosition.Absolute ? "自由" : "流式";
            var lockText = selected.IsLocked ? " · 已锁定" : "";
            var bounds = canvas.CurrentFrame?.Layers.FirstOrDefault(l => l.NodeId == selectedId)?.Bounds;
            var geom = !collage && bounds is not null ? $"  ({bounds.Width:0}×{bounds.Height:0}px)" : "";
            statusSelectionInfo.Text = $"已选：{TemplateLayerCommands.DisplayName(selected)} [{posKind}{lockText}]{geom}";
        }
        else
        {
            statusSelectionInfo.Text = "已选：画布（点击图层编辑或从顶部快捷添加）";
        }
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
                && focus.IsAttachedToVisualTree()) focus.Focus();
        }, DispatcherPriority.Input);
    }

    private Grid ModalHost => TopLevel.GetTopLevel(this) is DesktopChromeWindow { WindowOverlayHost: { } host } ? host : overlayRoot;

    private Task<bool> ConfirmLayerDeleteAsync(string name, int descendants, bool fromInspector) =>
        DesktopLayerDeleteDialog.ConfirmAsync(HostWindow, ModalHost, editorRoot, name, descendants, fromInspector);

    private Task DeleteCanvasLayerAsync(string id) =>
        layers.DeleteAsync(id, (name, descendants) => NativeDialogs.ConfirmAsync(HostWindow, "删除图层", $"删除“{name}”及其 {descendants} 个子图层？此操作可以撤销。"));

    private static WMCanvas NewCanvas() => new()
    {
        Name = "未命名模板", PosterManifest = new WMPosterTemplateManifest { Kind = WMTemplateKind.Watermark }, LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion,
        CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
        ImageProperties = new WMImage { Show = false }, BackgroundColor = "#FFFFFFFF"
    };

    private readonly CollagePhotoPicker collagePhotos;

    private void LoadDocument(WMCanvas document)
    {
        var loaded = WMTemplateEditorState.Create(document, trackDefaultPrimary: applyInstance is null);
        collagePhotos.StageLegacyPhotos(loaded, templateDirectory);
        SetEditor(loaded);
    }

    private void SetEditor(WMTemplateEditorState loaded)
    {
        if (editor is not null) editor.Changed -= OnEditorChanged;
        editor = loaded;
        inspector.WatermarkToolsOnly = editor.Draft.PosterManifest.Kind != WMTemplateKind.Collage;
        layoutOverlay.Margin = editor.Draft.PosterManifest.Kind == WMTemplateKind.Collage ? new Thickness(20, 20, 0, 0) : default;
        designHost.Detach(clearCanvas: false);
        instanceSourceCts?.Cancel();
        instanceSourceCts?.Dispose();
        instanceSourceCts = null;
        canvas.Editor = editor;
        canvas.ClearPreview();
        editor.Changed += OnEditorChanged;
        editor.DetailedChanged += change =>
        {
            if (disposing || !ReferenceEquals(loaded, editor)) return;
            if (change.IsSelectionOnly && assetEditor is { } assets && editor.SelectedControlId != assets.TargetControlId)
            {
                CloseAssetEditor();
                return;
            }
            if (change.Phase == WMTemplateChangePhase.Update)
            {
                // Avoid calling RefreshToolbar() -> editor.IsDirty (full JSON serialize) on 120Hz pointer moves.
                canvas.InvalidateVisual();
                return;
            }
            RefreshToolbar();
            canvas.InvalidateVisual();
            if (change.Phase != WMTemplateChangePhase.Begin)
                RebuildPanels();
        };
        RebuildPanels();
        if (instancePreview is not null)
        {
            var cts = instanceSourceCts = new CancellationTokenSource();
            instanceSourceTask = AttachInstanceDesignAsync(loaded, cts.Token);
        }
        else
        {
            designHost.Attach(loaded, canvas);
        }
    }

    private async Task AttachInstanceDesignAsync(WMTemplateEditorState expectedEditor, CancellationToken token)
    {
        if (instancePreview is null) return;
        try
        {
            using var proxy = await instancePreview.AcquireDesignSourceAsync(token);
            if (disposing || token.IsCancellationRequested || !ReferenceEquals(editor, expectedEditor))
                return;
            designHost.Attach(expectedEditor, canvas, proxy);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!disposing && ReferenceEquals(editor, expectedEditor))
                ShowToast($"预览失败：{ex.Message}", true);
        }
    }

    private void RebuildPanels()
    {
        RefreshToolbar();
        toolbar.ShowCollageComponent(editor.Draft.PosterManifest.Kind == WMTemplateKind.Collage);
        layers.ReorderPhotoAssignments = applyInstance is not null && editor.Draft.PosterManifest.Kind == WMTemplateKind.Collage;
        layers.Present(editor);
        inspector.Display(editor);
        layoutOverlay.Display(editor);
    }

    private void Edit(string label, Action mutation)
    {
        var kind = WMTemplatePropertyChangeClassifier.Classify(editor.SelectedControlId is null, label)
            | WMTemplateChangeKind.Layout;
        if (label is "添加图层" or "复制图层" or "删除图层" or "调整图层顺序")
            kind |= WMTemplateChangeKind.Order | WMTemplateChangeKind.Resource;
        editor.Mutate(label, mutation, kind, editor.SelectedControlId is { } id ? [id] : []);
    }

    private Task AddAsync(Type type, string? parent)
    {
        var requestedEditor = editor;
        return TemplateLayerCommands.AddAsync(requestedEditor, type, parent,
            () => !closing && !disposing && ReferenceEquals(editor, requestedEditor));
    }

    private async Task EditTextContentAsync(string id)
    {
        if (saving || editingContent || pickingResource || layers.IsBusy || editor.IsTransactionActive
            || WMControlTree.Find(editor.Draft, id) is not WMText { IsLocked: false } text) return;
        var origin = editor;
        editingContent = true; RefreshToolbar();
        try
        {
            await NativeTextContentDialog.EditAsync(HostWindow, ModalHost, editorRoot, origin, id, () => !disposing && ReferenceEquals(editor, origin));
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
        await SwitchDocumentAsync(++documentSwitchVersion, editor.Draft.PosterManifest.Kind == WMTemplateKind.Collage ? WMCollageTemplate.Create() : NewCanvas(), null);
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
        await designHost.WaitForIdleAsync();
        if (!IsCurrentDocumentSwitch(request) || !await ConfirmLeaveAsync() || !IsCurrentDocumentSwitch(request)) return;
        templateDirectory = directory;
        LoadDocument(document);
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
        if (!inspector.CommitPendingInputs() || !layoutOverlay.CommitPendingInputs()) return false;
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
            await instanceSourceTask;
            await designHost.WaitForIdleAsync();
            await applyInstance(editor.Draft); editor.MarkSaved();
            return true;
        }
        await designHost.WaitForIdleAsync();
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
        if (requestedEditor.Draft.PosterManifest.Kind == WMTemplateKind.Collage)
        {
            canvas.CommitKeyboardMove();
            if (canvas.IsInteracting || !inspector.CommitPendingInputs() || !layoutOverlay.CommitPendingInputs()) return;
            if (!WMCollageTemplate.Frames(requestedEditor.Draft).Any(frame => !string.IsNullOrEmpty(frame.Path)))
            { ShowToast("请先为占位框选择照片。"); return; }
            var root = Directory.CreateTempSubdirectory("Litograph-CollageExport-").FullName;
            try
            {
                await using var host = new WMNativeWorkspaceHost(root, templateRenderer: exportRenderer, watermarkOnly: true);
                await host.CreateAsync();
                if (!OwnsExport()) return;
                var owner = HostWindow;
                var adapter = new Export.CollageDesktopExportAdapter(host, new NativeExternalActions(() => owner), requestedEditor.Draft);
                await using var dialog = new DesktopExportDialog(adapter);
                await dialog.ShowForAsync(owner);
            }
            finally
            {
                WMNativeWorkspaceHost.ReleaseStandaloneDatabases(root);
                WMTemplateStore.TryDeleteDirectory(root);
            }
            return;
        }
        using var file = await HostWindow.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        { Title = "导出当前预览", SuggestedFileName = requestedEditor.Draft.Name + (instancePreview is null ? ".jpg" : ".png"), DefaultExtension = instancePreview is null ? "jpg" : "png" });
        if (file is null || !OwnsExport()) return;
        await instanceSourceTask;
        await designHost.WaitForIdleAsync();
        if (!OwnsExport()) return;

        // Full unified output rendering runs ONLY here on explicit export.
        if (instancePreview is not null)
        {
            var bound = await instancePreview.RenderAsync(requestedEditor.Draft, WMTemplateChangeSet.Initial());
            if (!OwnsExport() || bound is null || !instancePreview.IsCurrent)
                throw new InvalidOperationException("当前实例预览已失效，请重新打开编辑器。");
            await using var input = File.OpenRead(bound.Artifact.FilePath);
            await using var output = await file.OpenWriteAsync();
            if (!OwnsExport() || !instancePreview.IsCurrent) return;
            output.SetLength(0);
            await input.CopyToAsync(output);
        }
        else
        {
            var exportBytes = await exportRenderer.RenderAsync(
                new WMTemplateRenderRequest(
                    requestedEditor.Draft,
                    IsPreview: false,
                    Format: SkiaSharp.SKEncodedImageFormat.Jpeg,
                    Quality: Global.Quality));
            if (!OwnsExport()) return;
            await using var output = await file.OpenWriteAsync();
            if (!OwnsExport()) return;
            output.SetLength(0);
            await output.WriteAsync(exportBytes);
        }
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
        var validInputs = inspector.CommitPendingInputs() & layoutOverlay.CommitPendingInputs();
        inspector.CloseEditors();
        if (validInputs && !editor.IsDirty) return true;
        var modalHost = ModalHost;
        var dialog = new DesktopDesignerExitDialog(HostWindow, editorRoot, async () =>
        {
            try { return await TrySaveAsync(); }
            catch (Exception ex) { ShowToast(ex.Message, true); return false; }
        });
        exitDialog = dialog;
        if (ReferenceEquals(modalHost, overlayRoot))
            overlayRoot.Children.Insert(overlayRoot.Children.IndexOf(toast), dialog);
        else
            modalHost.Children.Add(dialog);
        try { return await dialog.Result; }
        finally
        {
            modalHost.Children.Remove(dialog);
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
        if (e.Key == Key.Escape && !canvas.IsInteracting && layoutOverlay.TryClose()) { e.Handled = true; canvas.Focus(); return; }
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
