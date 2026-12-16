using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

/// <summary>Single-view mobile composition of the canonical editor, native scene and template store.</summary>
public sealed class MobileTemplateDesignerPage : UserControl, IMobileNavigationGuard, IMobileSafeAreaAware, IMobileAsyncPage
{
    private readonly WMNativeTemplateLibraryHost library;
    private readonly IWMPosterAssetLibrary assets;
    private readonly Func<string, Stream?> openAssetPreview;
    private readonly MobilePageNavigator shell;
    private readonly IWMHapticFeedback? haptic;
    private readonly IWMSystemBackDispatcher? back;
    private readonly IDisposable? backRegistration;
    private readonly Func<WMCanvas, CancellationToken, Task>? applyInstance;
    private readonly Func<CancellationToken, Task<string>> fontForNewText;
    private readonly Func<InspectorResourceKind, CancellationToken, Task<string?>> resourcePicker;
    private readonly CancellationTokenSource lifetime = new();
    private readonly WMNativeDesignerSession renderer;
    private readonly NativeTemplateInstancePresenter? instancePreview;
    private readonly WMNativeTemplateDraftSession? draftSession;
    private long LatestPreviewVersion => instancePreview?.LatestVersion ?? renderer.LatestVersion;
    private readonly NativeImageDimensions imageDimensions = new();
    private readonly Grid root = new() { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Background = MobileVisuals.Brush("#EEF1F5") };
    private readonly Grid workspace = new() { RowDefinitions = new RowDefinitions("*,Auto") };
    private readonly Grid stage = new();
    private readonly Border toolbar, panel, rail;
    private readonly Border panelContent = new();
    private readonly StackPanel toolButtons = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly TextBlock name = MobileVisuals.Text("", 12, weight: FontWeight.SemiBold);
    private readonly TextBlock status = MobileVisuals.Text("正在准备模板…", 12, MobileVisuals.Muted);
    private readonly ProgressBar progress = new() { Height = 2, IsIndeterminate = true, VerticalAlignment = VerticalAlignment.Top };
    private readonly Button undo, redo, save, exit;
    private readonly TemplateInspector inspector;
    private readonly DesignerLayerTree layers = new(true);
    private readonly MobileCanvasControls canvasSettings;
    private readonly Dictionary<string, Button> railButtons = [];
    private readonly WMPosterEditorPresentationState presentation = new();
    private readonly HashSet<Task> requests = [];
    private CancellationTokenSource? operation;
    private MobileDesignerAssets? assetBrowser;
    private WMPosterAssetSelectionSession? assetSelection;
    private WMPosterAssetReference? selectedAsset;
    private TextContentEditor? textContent;
    private string? textTarget;
    private long textRevision, presentedVersion = -1;
    private Thickness safeArea;
    private string? observedSelection;
    private string savedPrimaryPath;
    private TextBox? canvasName;
    private bool acting, disposed, rendering, resizing;
    public TemplateCanvas Canvas { get; } = new() { MobileStyle = true, ViewportInset = 16, StageBackground = MobileVisuals.Brush("#E9EDF2") };
    public WMTemplateEditorState Editor { get; }
    public CropCanvas AssetCrop { get; } = new();
    public MobileCropControls AssetCropTools { get; }
    public WMPosterMobilePanel Panel => presentation.Panel;
    public string? ActiveToolId => presentation.ActiveToolId;
    public WMDesignSceneMetricsSnapshot? Metrics => renderer.Metrics;
    public bool IsBusy => acting || layers.IsBusy || assetBrowser?.IsBusy == true;
    public bool IsDirty => Editor.IsDirty || Editor.Draft.Path != savedPrimaryPath;
    public Task PendingRender { get; private set; } = Task.CompletedTask;
    public Task<bool> PendingSave { get; private set; } = Task.FromResult(false);
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public event Action<string>? Saved;
    public event Action<string, bool>? Notice;
    private bool CanEdit => !disposed && !IsBusy && textContent is null && assetSelection is null;
    private IWMControl? Selected => Editor.SelectedControlId is { } id ? WMControlTree.Find(Editor.Draft, id) : null;

    public MobileTemplateDesignerPage(WMCanvas document, WMNativeTemplateLibraryHost library, IWMPosterAssetLibrary assets,
        Func<string, Stream?> openAssetPreview, MobilePageNavigator shell, IWMHapticFeedback? haptic = null,
        IWMSystemBackDispatcher? systemBack = null, Func<WMCanvas, CancellationToken, Task>? applyInstance = null,
        Func<CancellationToken, Task<string>>? fontForNewText = null,
        Func<InspectorResourceKind, CancellationToken, Task<string?>>? resourcePicker = null, NativeTemplateInstancePresenter? instancePreview = null,
        WMNativeTemplateDraftSession? draftSession = null)
    {
        this.library = library; this.assets = assets; this.openAssetPreview = openAssetPreview; this.shell = shell;
        this.haptic = haptic; back = systemBack; this.instancePreview = instancePreview;
        applyInstance ??= instancePreview is null ? null : instancePreview.CommitAsync; this.applyInstance = applyInstance;
        if (draftSession is not null && applyInstance is not null) throw new ArgumentException("模板草稿与当前图片实例不能共用设计器会话。", nameof(draftSession));
        this.draftSession = draftSession;
        this.fontForNewText = fontForNewText ?? EnsureDefaultFontAsync; this.resourcePicker = resourcePicker ?? PickResourceAsync;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        Editor = draftSession?.Editor ?? WMTemplateEditorState.Create(document); savedPrimaryPath = draftSession?.Document.Path ?? Editor.Draft.Path; Canvas.Editor = Editor;
        observedSelection = Editor.SelectedControlId;
        renderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        var commands = new Grid { ColumnDefinitions = new ColumnDefinitions("36,*,36,36,36,64"), Height = 51, Margin = new Thickness(3, 0) };
        exit = Command("返回上一页", "caret-left", 36); commands.Children.Add(exit); Grid.SetColumn(name, 1); commands.Children.Add(name); name.Margin = new Thickness(2, 0); name.TextTrimming = TextTrimming.CharacterEllipsis;
        undo = Command("撤销", "arrow-counter-clockwise", 36); Grid.SetColumn(undo, 2); commands.Children.Add(undo);
        redo = Command("重做", "arrow-clockwise", 36); Grid.SetColumn(redo, 3); commands.Children.Add(redo);
        var fit = Command("更多画布操作", "dots-three", 36); Grid.SetColumn(fit, 4); commands.Children.Add(fit); fit.Click += (_, _) => { if (CanEdit) Canvas.Fit(); };
        var saveContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center }; saveContent.Children.Add(MobileVisuals.Icon("floppy-disk", 16, Brushes.White)); saveContent.Children.Add(MobileVisuals.Text(applyInstance is null ? "保存" : "完成", 13, Brushes.White, FontWeight.Bold));
        save = MobileVisuals.Button(applyInstance is null ? "保存模板" : "完成实例编辑", saveContent); save.Classes.Add("color-action"); save.MinHeight = save.Height = 36; save.CornerRadius = new CornerRadius(8); save.Background = MobileVisuals.Primary; save.HorizontalContentAlignment = HorizontalAlignment.Center; Grid.SetColumn(save, 5); commands.Children.Add(save);
        toolbar = new Border { Child = commands, Height = 52, Background = Brushes.White, BorderBrush = MobileVisuals.Divider, BorderThickness = new Thickness(0, 0, 0, 1) }; root.Children.Add(toolbar);
        stage.Children.Add(Canvas); AssetCrop.IsVisible = false; stage.Children.Add(AssetCrop); status.HorizontalAlignment = HorizontalAlignment.Center; stage.Children.Add(status); stage.Children.Add(progress); workspace.Children.Add(stage);
        panel = new Border { Child = panelContent, Background = MobileVisuals.Brush("#F4F4F4"), CornerRadius = new CornerRadius(11, 11, 0, 0), ClipToBounds = true, BorderBrush = MobileVisuals.Divider, BorderThickness = new Thickness(0, 1, 0, 0) }; Grid.SetRow(panel, 1); workspace.Children.Add(panel); Grid.SetRow(workspace, 1); root.Children.Add(workspace);
        rail = new Border { Background = MobileVisuals.Brush("#FAFAFB"), BorderBrush = MobileVisuals.Divider, BorderThickness = new Thickness(0, 1, 0, 0), Child = new ScrollViewer { Content = toolButtons, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled } }; Grid.SetRow(rail, 2); root.Children.Add(rail); Content = root;
        canvasSettings = new MobileCanvasControls(() => Editor, () => CanEdit, haptic, systemBack,
            () => instancePreview?.SourceSize ?? imageDimensions.Read(Editor.Draft.Path, Editor.Draft.CanvasSizing.ReferenceWidth, Editor.Draft.CanvasSizing.ReferenceHeight));
        canvasSettings.Notice += ShowNotice; canvasSettings.ChoosePrimaryRequested += ChoosePrimary;
        inspector = new TemplateInspector { MobileStyle = true, NumericFactory = request => MobileDesignerFields.Create(request, haptic, back),
            CloseRequested = ClosePanel,
            ReportError = message => ShowNotice(message, true), GetFrame = CurrentFrame, PickResourceAsync = PickForInspectorAsync,
            DeleteRequested = layers.DeleteAsync, DuplicateRequested = layers.Duplicate, EditTextContentRequested = id => OpenTextAsync(id) };
        if (instancePreview is not null) inspector.PrimarySourceSize = () => instancePreview.SourceSize;
        inspector.Display(Editor);
        layers.GetFrame = CurrentFrame; layers.AddRequested = AddAsync;
        layers.ConfirmDeleteAsync = (label, count) => shell.Dialogs.ConfirmAsync("删除图层", $"删除“{label}”及其 {count} 个子图层？删除后仍可通过撤销恢复。", "删除");
        layers.Failed += message => ShowNotice(message, true); layers.BusyChanged += Refresh;
        layers.Present(Editor);
        Canvas.RenameRequested += _ => inspector.FocusName();
        Canvas.DeleteRequested += id => _ = layers.DeleteAsync(id);
        Canvas.SaveRequested += () => PendingSave = SaveAsync();
        Canvas.Snapped += () => haptic?.Perform();
        AssetCropTools = new MobileCropControls(haptic, systemBack); AssetCropTools.SetPosterStyle(true); AssetCropTools.SettingsChanged += PreviewCrop; AssetCrop.SettingsChanged += PreviewCrop;
        AssetCropTools.LayoutChanged += Resize; AssetCrop.ApplyRequested += () => _ = ConfirmAssetAsync(); AssetCrop.CancelRequested += BackToAssets;
        exit.Click += async (_, _) => await shell.BackAsync(); undo.Click += (_, _) => Undo(); redo.Click += (_, _) => Redo(); save.Click += (_, _) => PendingSave = SaveAsync();
        Editor.Changed += EditorChanged; Editor.DetailedChanged += DetailedChanged;
        if (draftSession is not null) draftSession.Failed += DraftFailed;
        SizeChanged += (_, _) => Resize(); backRegistration = back?.Register(TryHandleBack);
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { e.Handled = TryHandleBack(); if (!e.Handled) { _ = shell.BackAsync(); e.Handled = true; } } };
        BuildRail(); Refresh(); QueueRender(WMTemplateChangeSet.Initial());
    }
    private static Button Command(string label, string icon, double width)
    { var button = MobileVisuals.Button(label, MobileVisuals.Icon(icon, 20)); button.Width = width; button.Height = button.MinHeight = 44; button.HorizontalContentAlignment = HorizontalAlignment.Center; button.CornerRadius = new CornerRadius(11); return button; }
    private void ShowNotice(string message, bool error = false) { if (disposed) return; shell.ShowToast(message, error); Notice?.Invoke(message, error); }
    private void DraftFailed(string message) => ShowNotice(message, true);
    public Task FlushDraftAsync(CancellationToken token = default) => draftSession?.FlushAsync(token) ?? Task.CompletedTask;
    public Task SuspendAsync(CancellationToken token = default)
    {
        if (disposed) return Task.CompletedTask;
        Canvas.CancelGesture(); CommitCanvasName(); inspector.CommitPendingInputs(); canvasSettings.CommitPendingInputs(); CloseInputs();
        return FlushDraftAsync(token);
    }
    private WMDesignSceneFrame? CurrentFrame() => !disposed && PendingRender.IsCompleted && presentedVersion == LatestPreviewVersion ? Canvas.CurrentFrame : null;
    private void DetailedChanged(WMTemplateChangeSet change) { if (!disposed && !change.IsSelectionOnly && change.Phase != WMTemplateChangePhase.Begin) QueueRender(change); }
    private void QueueRender(WMTemplateChangeSet change)
    {
        rendering = true; Refresh();
        var request = instancePreview is null ? renderer.RenderAsync(Editor.Draft, change, lifetime.Token) : null;
        var boundRequest = instancePreview?.RenderAsync(Editor.Draft, change, lifetime.Token); var version = LatestPreviewVersion;
        PendingRender = PresentAsync(); Track(PendingRender);
        async Task PresentAsync()
        {
            try
            {
                if (boundRequest is not null)
                {
                    var bound = await boundRequest;
                    if (disposed || bound is null || !instancePreview!.Present(Canvas,bound)) return;
                    presentedVersion = bound.Version;
                }
                else
                {
                    using var result = await request!; if (disposed || result is null || result.Version != renderer.LatestVersion) return;
                    Canvas.Present(result, change.Revision);
                    presentedVersion = result.Version;
                }
                status.IsVisible = false;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!disposed) { status.Text = "预览暂不可用"; status.IsVisible = true; ShowNotice(ex.Message, true); } }
            finally { if (!disposed && version == LatestPreviewVersion) rendering = false; if (!disposed) Refresh(); }
        }
    }
    private void Track(Task task) { requests.Add(task); _ = ObserveAsync(task); }
    private async Task ObserveAsync(Task task) { try { await task; } catch { } finally { requests.Remove(task); } }
    public async Task WaitForRenderAsync() { while (true) { var latest = PendingRender; await latest; if (ReferenceEquals(latest, PendingRender)) return; } }
    private void EditorChanged()
    {
        if (disposed) return;
        if (observedSelection != Editor.SelectedControlId)
        {
            observedSelection = Editor.SelectedControlId;
            CancelAsset(); CloseText(); presentation.ClosePanel(); DetachPanel();
            BuildRail();
        }
        Refresh();
    }
    private void BuildRail()
    {
        toolButtons.Children.Clear(); railButtons.Clear();
        foreach (var tool in WMPosterEditorPresentationState.ToolsFor(Selected))
        {
            var content = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(new Border { Child = MobileVisuals.Icon(tool.Icon, 22, MobileVisuals.Brush("#767676")), Width = 42, Height = 28, CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Center });
            var railLabel = MobileVisuals.Text(tool.Label, 10, MobileVisuals.Brush("#767676"), FontWeight.SemiBold);
            railLabel.HorizontalAlignment = HorizontalAlignment.Center; railLabel.TextAlignment = TextAlignment.Center;
            content.Children.Add(railLabel);
            var button = MobileVisuals.Button(tool.Label + "工具", content); button.MinWidth = 48; button.MinHeight = 70; button.HorizontalContentAlignment = HorizontalAlignment.Center; button.Click += async (_, _) => await OpenToolAsync(tool.Id); toolButtons.Children.Add(button); railButtons[tool.Id] = button;
        }
        Resize();
    }
    public async Task<bool> OpenToolAsync(string id)
    {
        if (disposed || IsBusy || Editor.IsTransactionActive && assetSelection is null) return false;
        var tool = WMPosterEditorPresentationState.ToolsFor(Selected).FirstOrDefault(item => item.Id == id); if (tool is null) return false;
        if (Selected?.IsLocked == true && tool.Panel is WMPosterMobilePanel.AssetLibrary or WMPosterMobilePanel.TextContent) { ShowNotice("图层已锁定，解锁后再编辑。", true); return false; }
        CloseInputs(); CancelAsset(); CloseText(); DetachPanel(); presentation.Open(tool);
        switch (tool.Panel)
        {
            case WMPosterMobilePanel.Layers: layers.Present(Editor); panelContent.Child = layers; break;
            case WMPosterMobilePanel.Add: panelContent.Child = AddPanel(); break;
            case WMPosterMobilePanel.TextContent: await OpenTextAsync(Editor.SelectedControlId!); break;
            case WMPosterMobilePanel.AssetLibrary: OpenAssets(); break;
            case WMPosterMobilePanel.Properties:
                if (Selected is null)
                {
                    var key = tool.Id switch { "canvas-size" => WMMobileEditorTool.TemplateCanvasSize, "canvas-insets" => WMMobileEditorTool.TemplateCanvasInsets, "canvas-frame" => WMMobileEditorTool.TemplateCanvasFrame, "canvas-image" => WMMobileEditorTool.TemplateCanvasImage, _ => WMMobileEditorTool.TemplateCanvas };
                    canvasSettings.Present();
                    var body = new StackPanel { Spacing = 10 };
                    if (key == WMMobileEditorTool.TemplateCanvas)
                    {
                        canvasName = new TextBox { Text = Editor.Draft.Name, Watermark = "模板名称", MinHeight = 40, FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center };
                        global::Avalonia.Automation.AutomationProperties.SetName(canvasName, "模板名称");
                        canvasName.LostFocus += (_, _) => CommitCanvasName();
                        canvasName.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitCanvasName(); e.Handled = true; } };
                        body.Children.Add(canvasName);
                    }
                    body.Children.Add(canvasSettings.Views[key]);
                    panelContent.Child = MobileScrollPhysics.Attach(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Margin = new Thickness(12) });
                }
                else { inspector.SectionFilter = tool.InspectorSection; panelContent.Child = inspector; }
                break;
        }
        haptic?.Perform(); Refresh(); return true;
    }
    private Control AddPanel()
    {
        var body = new StackPanel { Margin = new Thickness(12), Spacing = 10 }; body.Children.Add(MobileVisuals.Text("添加对象", 13, weight: FontWeight.Bold)); body.Children.Add(MobileVisuals.Text("添加后可在画布上拖动、缩放和旋转", 10, MobileVisuals.Muted));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 8, RowSpacing = 8 }; var index = 0;
        foreach (var (type, label, detail, icon) in new[] { (typeof(WMText), "文字", "标题或说明", "text-t"), (typeof(WMLogo), "图片", "Logo 与图片槽", "image"), (typeof(WMContainer), "形状", "背景与容器", "square"), (typeof(WMLine), "线条", "分割与装饰", "minus") })
        {
            var text = new StackPanel { Spacing = 2 }; text.Children.Add(MobileVisuals.Text(label, 12, weight: FontWeight.Bold)); text.Children.Add(MobileVisuals.Text(detail, 9, MobileVisuals.Muted)); var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 }; content.Children.Add(MobileVisuals.Icon(icon)); content.Children.Add(text);
            var button = MobileVisuals.Button("添加" + label, content); button.MinHeight = 58; button.Padding = new Thickness(11, 7); button.Background = MobileVisuals.Brush("#F8F9FB"); button.CornerRadius = new CornerRadius(9); button.BorderThickness = new Thickness(1); button.BorderBrush = MobileVisuals.Divider; button.Click += async (_, _) => await AddAsync(type, null); Grid.SetColumn(button, index % 2); Grid.SetRow(button, index++ / 2); grid.Children.Add(button);
        }
        body.Children.Add(grid); return MobileScrollPhysics.Attach(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
    }
    public Task AddAsync(Type type, string? parent) { var task = AddCoreAsync(type, parent); Track(task); return task; }
    private async Task AddCoreAsync(Type type, string? parent)
    {
        if (!CanEdit || Editor.IsTransactionActive) return; acting = true; Refresh(); var token = lifetime.Token;
        try
        {
            var font = type == typeof(WMText) ? await fontForNewText(token) : null; token.ThrowIfCancellationRequested(); if (disposed) return;
            IWMControl? added = null;
            Editor.Mutate("添加图层", () => { added = WMControlTree.Add(Editor.Draft, type, parent); added.Name = type == typeof(WMText) ? "新文字" : type == typeof(WMLogo) ? "新图标" : type == typeof(WMContainer) ? "新容器" : "新分割线"; if (added is WMText text && font is not null) text.FontFamily = font; }, WMTemplateChangeKind.Layout | WMTemplateChangeKind.Order | WMTemplateChangeKind.Paint);
            Editor.Select(added!.ID); haptic?.Perform();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ShowNotice(ex.Message, true); }
        finally { acting = false; if (!disposed) Refresh(); }
    }
    public void Undo() { if (CanEdit && !Editor.IsTransactionActive && Editor.CanUndo) { CloseInputs(); Editor.Undo(); haptic?.Perform(); } }
    public void Redo() { if (CanEdit && !Editor.IsTransactionActive && Editor.CanRedo) { CloseInputs(); Editor.Redo(); haptic?.Perform(); } }
    public Task<bool> SaveAsync() { PendingSave = SaveAndFinishAsync(); Track(PendingSave); return PendingSave; }
    private async Task<bool> SaveAndFinishAsync()
    {
        var saved = await SaveCoreAsync();
        if (saved && applyInstance is not null && !disposed && !shell.IsNavigating)
        { ClosePanel(); await shell.BackAsync(); }
        return saved;
    }
    private async Task<bool> SaveCoreAsync()
    {
        if (!CanEdit || Editor.IsTransactionActive || Canvas.IsInteracting) return false;
        CommitCanvasName(); if (!inspector.CommitPendingInputs() || !canvasSettings.CommitPendingInputs()) return false; CloseInputs(); acting = true; Refresh(); var token = lifetime.Token;
        try
        {
            await WaitForRenderAsync(); token.ThrowIfCancellationRequested();
            if (applyInstance is not null) await applyInstance(WMTemplateEditorState.Create(Editor.Draft).Draft, token);
            else
            {
                Task SaveTemplate() => library.SaveAsync(Editor.Draft, token);
                if (draftSession is not null) await draftSession.SaveAsync(SaveTemplate, token); else await SaveTemplate();
            }
            token.ThrowIfCancellationRequested(); if (disposed) return false;
            if (draftSession is null) Editor.MarkSaved(); savedPrimaryPath = Editor.Draft.Path; Saved?.Invoke(Editor.Draft.ID); ShowNotice(applyInstance is null ? "模板已保存" : "当前图片模板已应用"); return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { ShowNotice(ex.Message, true); return false; }
        finally { acting = false; if (!disposed) Refresh(); }
    }
    private void DetachPanel()
    {
        canvasName = null;
        foreach (var view in canvasSettings.Views.Values)
        { if (view.Parent is global::Avalonia.Controls.Panel owner) owner.Children.Remove(view); else if (view.Parent is ContentControl content) content.Content = null; }
        if (panelContent.Child is ScrollViewer scroll) scroll.Content = null;
        if (AssetCropTools.Parent is global::Avalonia.Controls.Panel parent) parent.Children.Remove(AssetCropTools);
        panelContent.Child = null;
    }

    private void CommitCanvasName()
    { if (!disposed && !acting && canvasName is { } input && input.Text != Editor.Draft.Name) Editor.Mutate("修改模板名称", () => Editor.Draft.Name = input.Text ?? "", WMTemplateChangeKind.Selection); }
    private void CloseInputs() { CommitCanvasName(); canvasSettings.CloseEditors(); inspector.CloseEditors(); }
    public bool TryHandleBack()
    {
        if (disposed || !ReferenceEquals(shell.CurrentPage, this) || shell.Dialogs.Count > 0) return false;
        foreach(var choice in this.GetVisualDescendants().OfType<NativeSelect>())if(choice.TryHandleBack())return true;
        if (assetBrowser?.TryHandleBack() == true || canvasSettings.TryHandleBack() || layers.TryHandleBack()) return true;
        foreach (var field in this.GetVisualDescendants().OfType<MobileNumericField>()) if (field.IsPickerOpen) { field.ClosePicker(true); return true; }
        foreach (var color in this.GetVisualDescendants().OfType<InspectorColorField>()) if (color.IsPaletteOpen) { color.ClosePalette(); return true; }
        if (IsBusy) { operation?.Cancel(); return true; }
        if (textContent?.TryHandleBack() == true) return true;
        if (presentation.Panel == WMPosterMobilePanel.AssetCrop) { BackToAssets(); return true; }
        if (presentation.HasOpenPanel) { ClosePanel(); return true; }
        if (Canvas.IsInteracting) { Canvas.CancelGesture(); return true; }
        return false;
    }
    public async Task<bool> CanLeaveAsync()
    {
        if (disposed) return true; if (IsBusy) return false;
        if (presentation.HasOpenPanel) { ClosePanel(); return false; }
        inspector.CommitPendingInputs(); canvasSettings.CommitPendingInputs(); CloseInputs(); Canvas.CancelGesture(); if (!IsDirty) return true;
        var body = new StackPanel { Spacing = 12, Margin = new Thickness(22) }; body.Children.Add(MobileVisuals.Text("保存模板更改？", 18, weight: FontWeight.Bold)); body.Children.Add(MobileVisuals.Text("退出前可保存当前修改，或放弃本次编辑。", 12, MobileVisuals.Muted));
        var dialog = shell.Dialogs.Show<string>(body);
        foreach (var (choice, label) in new[] { ("save", "保存并退出"), ("discard", "放弃更改"), ("continue", "继续编辑") })
        { var button = MobileVisuals.Button(label, MobileVisuals.Text(label, 13, choice == "save" ? Brushes.White : MobileVisuals.Ink)); button.HorizontalContentAlignment = HorizontalAlignment.Center; button.CornerRadius = new CornerRadius(9); button.Background = choice == "save" ? MobileVisuals.Primary : MobileVisuals.Brush("#EEF1F5"); button.Click += (_, _) => dialog.Close(choice); body.Children.Add(button); }
        var result = await dialog.Result; if (disposed) return true;
        if (result == "discard") { if (draftSession is not null) await draftSession.DiscardAsync(lifetime.Token); return true; }
        return result == "save" && await SaveAsync();
    }
    public void ClosePanel() { CloseInputs(); CancelAsset(); CloseText(); DetachPanel(); presentation.ClosePanel(); Refresh(); }
    private void Refresh()
    {
        if (disposed) return;
        name.Text = (string.IsNullOrWhiteSpace(Editor.Draft.Name) ? "未命名模板" : Editor.Draft.Name) + (IsDirty ? " •" : "");
        if (canvasName is { IsKeyboardFocusWithin: false } input && input.Text != Editor.Draft.Name) input.Text = Editor.Draft.Name; undo.IsEnabled = CanEdit && !Editor.IsTransactionActive && Editor.CanUndo; redo.IsEnabled = CanEdit && !Editor.IsTransactionActive && Editor.CanRedo;
        save.IsEnabled = CanEdit && !Editor.IsTransactionActive; exit.IsEnabled = !IsBusy;
        Canvas.IsEnabled = CanEdit && (!Editor.IsTransactionActive || Canvas.IsInteracting); layers.IsEnabled = !IsBusy; inspector.IsEnabled = CanEdit && !Canvas.IsInteracting; progress.IsVisible = rendering;
        foreach (var pair in railButtons) { pair.Value.IsEnabled = !IsBusy && (!Editor.IsTransactionActive || assetSelection is not null); ((Border)((StackPanel)pair.Value.Content!).Children[0]).Background = pair.Key == presentation.ActiveToolId ? MobileVisuals.Brush("#FFC200") : Brushes.Transparent; }
        if (presentation.Panel == WMPosterMobilePanel.Layers) layers.Present(Editor);
        canvasSettings.Present(); Resize();
    }
    public void ApplySafeArea(Thickness padding) { safeArea = padding; Resize(); }
    private void Resize()
    {
        if (disposed || resizing) return; resizing = true;
        try
        {
            var height = Math.Max(240, Bounds.Height); var full = presentation.HasOpenPanel && presentation.Space == WMMobileEditorSpace.Large && presentation.Panel != WMPosterMobilePanel.Properties;
            root.Margin = new Thickness(safeArea.Left, safeArea.Top, safeArea.Right, 0); toolbar.IsVisible = !full; rail.Height = 78 + safeArea.Bottom; rail.Padding = new Thickness(8, 4, 22, 4 + safeArea.Bottom);
            var width = Math.Max(200, Bounds.Width - safeArea.Left - safeArea.Right - 30 - 2 * Math.Max(0, railButtons.Count - 1)); foreach (var button in railButtons.Values) button.Width = Math.Max(48, width / Math.Max(1, railButtons.Count));
            panel.IsVisible = presentation.HasOpenPanel;
            var workHeight = Math.Max(0, height - safeArea.Top - rail.Height - (full ? 0 : 52));
            var dockedHeight = Math.Min(300, Math.Min(height * .38, Math.Max(140, workHeight - 160)));
            panel.Height = !presentation.HasOpenPanel ? 0 : full ? workHeight : dockedHeight;
            if (presentation.Panel == WMPosterMobilePanel.AssetCrop) AssetCropTools.SetLayout(Bounds.Width >= 768, 0);
            stage.IsVisible = !full; Canvas.IsVisible = presentation.Panel != WMPosterMobilePanel.AssetCrop; AssetCrop.IsVisible = presentation.Panel == WMPosterMobilePanel.AssetCrop;
        }
        finally { resizing = false; }
    }
    // Asset and detached text panels share the same page lifetime and domain editor.
    private void OpenAssets()
    {
        if (Selected is not { IsLocked: false } target || !WMPosterAssetSlots.Supports(target)) { presentation.ClosePanel(); return; }
        assetSelection = WMPosterAssetSelectionSession.Begin(Editor, target);
        assetBrowser = new MobileDesignerAssets(Editor.Draft.ID, TemplateLayerCommands.DisplayName(target), assets, openAssetPreview);
        assetBrowser.PreviewRequested += asset => { if (!disposed && assetSelection is { } selection) { selection.Preview(asset); selectedAsset = asset; } };
        assetBrowser.NextRequested += OpenCrop; assetBrowser.CancelRequested += ClosePanel; assetBrowser.Notice += ShowNotice; assetBrowser.BusyChanged += Refresh;
        panelContent.Child = assetBrowser; _ = assetBrowser.LoadAsync(WMPosterAssetSource.Recent);
    }
    private void OpenCrop()
    {
        if (assetSelection is null || selectedAsset is not { } asset) return;
        presentation.OpenRelatedPanel(WMPosterMobilePanel.AssetCrop, WMMobileEditorSpace.Medium);
        if (AssetCropTools.Parent is global::Avalonia.Controls.Panel previous) previous.Children.Remove(AssetCropTools);
        var cropPanel = new Grid { RowDefinitions = new RowDefinitions("58,*,44,54"), Background = MobileVisuals.Brush("#FBFBFC") };
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("38,*,Auto"), Margin = new Thickness(12, 7), ColumnSpacing = 10 };
        var back = Command("返回素材库", "arrow-left", 38); back.Click += (_, _) => BackToAssets(); heading.Children.Add(back);
        var title = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center }; title.Children.Add(MobileVisuals.Text("裁剪与适配", 15, weight: FontWeight.Bold)); title.Children.Add(MobileVisuals.Text("完成后记入一次撤销", 10, MobileVisuals.Muted)); Grid.SetColumn(title, 1); heading.Children.Add(title);
        var step = MobileVisuals.Text("2 / 2", 10, MobileVisuals.Muted); Grid.SetColumn(step, 2); heading.Children.Add(step); cropPanel.Children.Add(heading);
        var body = new StackPanel { Spacing = 11, Margin = new Thickness(12, 12, 12, 14) }; body.Children.Add(MobileVisuals.Text("适配方式", 10, MobileVisuals.Muted, FontWeight.SemiBold));
        var fitGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 7 }; var fitButtons = new Dictionary<WMPosterAssetFit, Button>();
        foreach (var (fit, label, detail, icon) in new[] { (WMPosterAssetFit.Cover, "裁满", "填满槽位", "arrows-out-line-horizontal"), (WMPosterAssetFit.Contain, "完整", "显示全图", "resize"), (WMPosterAssetFit.Fill, "拉伸", "铺满边界", "arrows-left-right") })
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 }; content.Children.Add(MobileVisuals.Icon(icon, 22, MobileVisuals.Brush("#66676D")));
            var text = new StackPanel { Spacing = 3 }; text.Children.Add(MobileVisuals.Text(label, 11, weight: FontWeight.Bold)); text.Children.Add(MobileVisuals.Text(detail, 9, MobileVisuals.Muted)); content.Children.Add(text);
            var button = MobileVisuals.Button("适配 " + label, content); button.MinHeight = 48; button.Padding = new Thickness(8, 6); button.CornerRadius = new CornerRadius(8); button.BorderThickness = new Thickness(1);
            button.Click += (_, _) => { if (assetSelection is null) return; assetSelection.PreviewFit(fit); RefreshFit(); };
            Grid.SetColumn(button, fitButtons.Count); fitButtons[fit] = button; fitGrid.Children.Add(button);
        }
        void RefreshFit() { foreach (var pair in fitButtons) { pair.Value.Background = MobileVisuals.Brush(pair.Key == assetSelection?.Fit ? "#FFF8D9" : "#F2F2F3"); pair.Value.BorderBrush = pair.Key == assetSelection?.Fit ? MobileVisuals.Brush("#E4BE1B") : Brushes.Transparent; } }
        RefreshFit(); body.Children.Add(fitGrid); body.Children.Add(AssetCropTools);
        var scroll = MobileScrollPhysics.Attach(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }); Grid.SetRow(scroll, 1); cropPanel.Children.Add(scroll);
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Margin = new Thickness(12, 3), ColumnSpacing = 10 };
        var reset = MobileVisuals.Button("重置素材裁切", MobileVisuals.Text("重置", 12)); reset.HorizontalContentAlignment = HorizontalAlignment.Center;
        reset.Click += (_, _) => { assetSelection?.PreviewFit(WMPosterAssetFit.Cover); PreviewCrop(WMCropSettings.Identity); RefreshFit(); }; actions.Children.Add(reset);
        var done = MobileVisuals.Button("完成素材替换", MobileVisuals.Text("完成", 12, Brushes.White, FontWeight.Bold)); done.Background = MobileVisuals.Primary; done.CornerRadius = new CornerRadius(9); done.HorizontalContentAlignment = HorizontalAlignment.Center; done.Click += async (_, _) => await ConfirmAssetAsync(); Grid.SetColumn(done, 1); actions.Children.Add(done); Grid.SetRow(actions, 2); cropPanel.Children.Add(actions);
        var edits = new Grid { ColumnDefinitions = new ColumnDefinitions(Selected is WMLogo ? "*,*,*,*" : "*,*") };
        var tools = new List<(string Id, string Label, string Icon)> { ("replace", "替换", "arrows-clockwise"), ("crop", "裁剪", "crop") };
        if (Selected is WMLogo) { tools.Add(("white-transparent", "白转透明", "drop-half")); tools.Add(("lock-ratio", "锁比例", "lock")); }
        foreach (var tool in tools)
        {
            var content = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(MobileVisuals.Icon(tool.Icon, 22, weight: "light"));
            var toolLabel = MobileVisuals.Text(tool.Label, 10);
            toolLabel.HorizontalAlignment = HorizontalAlignment.Center; toolLabel.TextAlignment = TextAlignment.Center;
            content.Children.Add(toolLabel);
            var button = MobileVisuals.Button("素材工具 " + tool.Label, content); button.HorizontalContentAlignment = HorizontalAlignment.Center; Grid.SetColumn(button, edits.Children.Count); edits.Children.Add(button);
            button.Click += (_, _) =>
            {
                if (disposed || assetSelection is null) return;
                if (tool.Id == "replace") BackToAssets(); else if (tool.Id == "crop") AssetCrop.Focus();
                else if (Selected is WMLogo logo)
                {
                    if (tool.Id == "white-transparent") Editor.Mutate("白色转透明", () => logo.White2Transparent = !logo.White2Transparent, WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint, [logo.ID]);
                    else Editor.SetLogoAspectRatioLocked(logo.ID, !Editor.IsLogoAspectRatioLocked(logo.ID));
                    button.Background = MobileVisuals.Brush((tool.Id == "white-transparent" ? logo.White2Transparent : Editor.IsLogoAspectRatioLocked(logo.ID)) ? "#FFF8D9" : "#00FFFFFF");
                }
            };
            if (tool.Id == "crop" || Selected is WMLogo logo && (tool.Id == "white-transparent" && logo.White2Transparent || tool.Id == "lock-ratio" && Editor.IsLogoAspectRatioLocked(logo.ID))) button.Background = MobileVisuals.Brush("#FFF8D9");
        }
        Grid.SetRow(edits, 3); cropPanel.Children.Add(edits); panelContent.Child = cropPanel;
        using var stream = openAssetPreview(asset.PreviewUrl); AssetCrop.SetSource(asset.Id + ":" + asset.PreviewUrl, stream, asset.PixelWidth, asset.PixelHeight); AssetCrop.SetSettings(assetSelection.CropSettings); AssetCropTools.Present(assetSelection.CropSettings, asset.PixelWidth, asset.PixelHeight); Refresh();
    }
    private void PreviewCrop(WMCropSettings value)
    { if (disposed || assetSelection is null || selectedAsset is not { } asset) return; assetSelection.PreviewCrop(value); AssetCrop.SetSettings(assetSelection.CropSettings); AssetCropTools.Present(assetSelection.CropSettings, asset.PixelWidth, asset.PixelHeight); }
    private void BackToAssets() { if (assetBrowser is null) return; presentation.OpenRelatedPanel(WMPosterMobilePanel.AssetLibrary, WMMobileEditorSpace.Large); panelContent.Child = assetBrowser; Refresh(); }
    public Task<bool> ConfirmAssetAsync() { var task = ConfirmAssetCoreAsync(); Track(task); return task; }
    private async Task<bool> ConfirmAssetCoreAsync()
    {
        if (disposed || acting || assetSelection is not { CanConfirm: true } selection || selectedAsset is not { } asset) return false;
        acting = true; Refresh();
        try { await assets.RememberUseAsync(asset, lifetime.Token); lifetime.Token.ThrowIfCancellationRequested(); if (disposed || !ReferenceEquals(assetSelection, selection)) return false; selection.Confirm(); assetSelection = null; ReleaseAssetBrowser(); DetachPanel(); presentation.ClosePanel(); haptic?.Perform(); return true; }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { ShowNotice(ex.Message, true); return false; }
        finally { acting = false; if (!disposed) Refresh(); }
    }
    private void CancelAsset() { var selection = assetSelection; assetSelection = null; selection?.Cancel(); ReleaseAssetBrowser(); selectedAsset = null; }
    private void ReleaseAssetBrowser() { if (assetBrowser is null) return; if (ReferenceEquals(panelContent.Child, assetBrowser)) DetachPanel(); var browser = assetBrowser; assetBrowser = null; browser.Dispose(); Track(browser.PendingLoad); Track(browser.PendingImport); }
    private Task OpenTextAsync(string id)
    {
        if (disposed || IsBusy || WMControlTree.Find(Editor.Draft, id) is not WMText { IsLocked: false } text || Editor.IsTransactionActive) return Task.CompletedTask;
        CloseText(); textTarget = id; textRevision = Editor.CurrentRevision;
        var sources = TemplatePhotoSources.Build(Editor.Draft);
        textContent = new TextContentEditor(text, sources, mobileStyle: true, numericFactory: request => MobileDesignerFields.Create(request, haptic, back));
        textContent.Completed += CompleteText; textContent.Cancelled += ClosePanel; textContent.FieldLibraryChanged += open => { presentation.SetTextFieldLibraryOpen(open); Resize(); };
        var tool = WMPosterEditorPresentationState.ToolsFor(text).First(item => item.Id == "text-content"); presentation.Open(tool); panelContent.Child = textContent; Refresh(); return Task.CompletedTask;
    }
    private void CompleteText()
    {
        if (textContent is not { } content || textTarget is not { } id || Editor.SelectedControlId != id || Editor.CurrentRevision != textRevision || WMControlTree.Find(Editor.Draft, id) is not WMText { IsLocked: false } text) { ClosePanel(); return; }
        if (!content.CommitPendingInputs()) return;
        var entries = content.CopyEntries(); var source = content.BoundContainerId; CloseText();
        Editor.Mutate("配置文字内容", () => { text.Exifs = entries; text.BindedContainerId = source; }, WMTemplateChangeKind.Resource | WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint, [id]);
        DetachPanel(); presentation.ClosePanel(); haptic?.Perform(); Refresh();
    }
    private void CloseText() { if (textContent is null) return; if (ReferenceEquals(panelContent.Child, textContent)) DetachPanel(); textContent.Dispose(); textContent = null; textTarget = null; }
    private async void ChoosePrimary() { await PickForInspectorAsync(InspectorResourceKind.Photo, primary: true); }
    private Task<string?> PickForInspectorAsync(InspectorResourceKind kind) => PickForInspectorAsync(kind, false);
    private Task<string?> PickForInspectorAsync(InspectorResourceKind kind, bool primary) { var task = PickCoreAsync(kind, primary); Track(task); return task; }
    private async Task<string?> PickCoreAsync(InspectorResourceKind kind, bool primary)
    {
        if (!CanEdit) return null; CloseInputs(); var revision = Editor.CurrentRevision; var draft = Editor.Draft; var id = Editor.SelectedControlId;
        acting = true; operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); var cancellation = operation; Refresh();
        try
        {
            var result = await resourcePicker(kind, cancellation.Token); cancellation.Token.ThrowIfCancellationRequested();
            if (disposed || Editor.CurrentRevision != revision || !ReferenceEquals(Editor.Draft, draft) || Editor.SelectedControlId != id) return null;
            if (primary && result is not null) Editor.Mutate("选择默认主图", () => { Editor.Draft.Path = result; WMPosterAssetSlots.EnsurePrimary(Editor.Draft).DefaultAssetId = "default"; }, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint);
            return result;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) { ShowNotice(ex.Message, true); return null; }
        finally { if (ReferenceEquals(operation, cancellation)) operation = null; cancellation.Dispose(); acting = false; if (!disposed) Refresh(); }
    }
    private async Task<string?> PickResourceAsync(InspectorResourceKind kind, CancellationToken token)
    {
        if (kind != InspectorResourceKind.Font)
        {
            var draft = Editor.Draft; var id = Editor.SelectedControlId; var revision = Editor.CurrentRevision;
            var selected = await assets.ImportFromDeviceAsync(token); token.ThrowIfCancellationRequested();
            if (disposed || !ReferenceEquals(Editor.Draft, draft) || Editor.SelectedControlId != id || Editor.CurrentRevision != revision || selected.Count == 0) return null;
            await assets.RememberUseAsync(selected[0], token); return selected[0].ResourcePath;
        }
        var provider = TopLevel.GetTopLevel(this)?.StorageProvider ?? throw new InvalidOperationException("当前设备暂不能选择字体文件。");
        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "导入字体", FileTypeFilter = [new FilePickerFileType("字体") { Patterns = ["*.ttf", "*.otf"] }] }); token.ThrowIfCancellationRequested();
        if (files.FirstOrDefault() is not { } file) return null;
        await using var stream = await file.OpenReadAsync(); return await NativeFontImport.ImportAsync(new WMResourceLibraryService(new APIHelper()), file.Name, stream, token: token);
    }
    private static async Task<string> EnsureDefaultFontAsync(CancellationToken token)
    { if (!Global.TryGetFont(Global.DefaultFont, out _)) { var result = await new WMResourceLibraryService(new APIHelper()).DownloadFontAsync(Global.DefaultFont, token); if (!result.Succeeded) throw new IOException(result.Message); } token.ThrowIfCancellationRequested(); return Global.DefaultFont; }
    public void Dispose()
    {
        if (disposed) return; disposed = true; lifetime.Cancel(); operation?.Cancel(); backRegistration?.Dispose();
        Editor.Changed -= EditorChanged; Editor.DetailedChanged -= DetailedChanged; DetachPanel(); CancelAsset(); CloseText(); canvasSettings.Dispose(); inspector.Dispose(); layers.Dispose(); Canvas.Dispose(); AssetCrop.Dispose(); AssetCropTools.Dispose();
        if (draftSession is not null) draftSession.Failed -= DraftFailed;
        PendingDisposal = DisposeAsync();
        async Task DisposeAsync()
        {
            try { await Task.WhenAll(requests.ToArray()); }
            finally
            {
                try { await renderer.DisposeAsync(); }
                finally
                {
                    try { if (instancePreview is not null) await instancePreview.DisposeAsync(); }
                    finally { try { if (draftSession is not null) await draftSession.DisposeAsync(); } finally { lifetime.Dispose(); } }
                }
            }
        }
    }
}
