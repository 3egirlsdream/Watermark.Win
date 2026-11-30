using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Watermark.Razor.Workspace;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

/// <summary>Original mobile template picker and five canvas groups; template library files remain untouched.</summary>
public sealed class MobileTemplateCategory : MobileWorkspaceCategory
{
    private static readonly MobileWorkspaceTool[] specs =
    [
        new(WMMobileEditorTool.TemplatePicker, "模板", "grid-four", WMMobileEditorSpace.Medium),
        new(WMMobileEditorTool.TemplateCanvas, "画布", "image-square", WMMobileEditorSpace.Medium),
        new(WMMobileEditorTool.TemplateCanvasSize, "尺寸", "corners-out", WMMobileEditorSpace.Small),
        new(WMMobileEditorTool.TemplateCanvasInsets, "边距", "frame-corners", WMMobileEditorSpace.Medium),
        new(WMMobileEditorTool.TemplateCanvasFrame, "外框", "frame-corners", WMMobileEditorSpace.Large),
        new(WMMobileEditorTool.TemplateCanvasImage, "图片效果", "magic-wand", WMMobileEditorSpace.Large)
    ];
    private readonly WMNativeTemplateLibraryHost library;
    private readonly IWMPosterAssetLibrary assets;
    private readonly WMNativeAppliedTemplateSession applied;
    private readonly StackPanel cards = new() { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(2, 2, 22, 5) };
    private readonly TextBlock count = new();
    private readonly TextBlock unavailable = new() { Text = "当前素材是已生成的海报成品，不能再次套用模板。请从模板库重新选择原始照片。", FontSize = 11, Foreground = MobileDockVisuals.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly Dictionary<string, (string Url, Bitmap Image)> thumbnails = [];
    private readonly Dictionary<WMMobileEditorTool, (Control Settings, Control Empty)> panels = [];
    private readonly List<Button> buttons = [];
    private readonly Button scopeCurrent, scopeSelected, apply, editInstance;
    private readonly IWMSystemBackDispatcher? back;
    private readonly Func<string,Stream?> openAssetPreview;
    public event Action? FullEditorRequested;
    private readonly StackPanel picker;
    private string? signature;
    private CancellationTokenSource? selection, operation;
    private bool busy, disposed;
    public MobileCanvasControls Settings { get; }
    public override WMNativeAppliedTemplateSession AppliedTemplateSession => applied;
    public override WMWorkspaceMode Mode => WMWorkspaceMode.Template;
    public override IReadOnlyList<MobileWorkspaceTool> Tools => specs;
    protected override bool ControllerJobIsBusy => busy || applied.IsCommitting;
    protected override WMWorkspaceJobKind JobKind => WMWorkspaceJobKind.DerivedMedia;
    protected override bool CanGenerate => false;
    protected override Task CommitAsync(CancellationToken token) => Task.CompletedTask;
    protected override Task ExecuteAsync(CancellationToken token) => Task.CompletedTask;
    public override Task PendingDisposal { get; protected set; } = Task.CompletedTask;
    public Task<bool> PendingSelection { get; private set; } = Task.FromResult(false);
    public Task<bool> PendingAsset { get; private set; } = Task.FromResult(false);

    public MobileTemplateCategory(WMNativeWorkspaceHost host, WMNativeTemplateLibraryHost library, IWMPosterAssetLibrary assets,
        IWMHapticFeedback? haptic = null, IWMSystemBackDispatcher? back = null, Func<string,Stream?>? openAssetPreview = null) : base(host, haptic)
    {
        this.library = library; this.assets = assets; this.back = back; this.openAssetPreview = openAssetPreview ?? host.Surfaces.OpenRead; applied = new WMNativeAppliedTemplateSession(host.Controller, upgradeLayoutToV3: false);
        Settings = new MobileCanvasControls(() => applied.Editor, () => CanEdit && applied.Editor is not null, haptic, back, () => (State.CurrentMedia?.Artifact.Width ?? 6000, State.CurrentMedia?.Artifact.Height ?? 6000));
        Settings.Notice += ShowNotice; Settings.ChoosePrimaryRequested += ChoosePrimary;
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        heading.Children.Add(MobileDockVisuals.Heading("选择模板", count)); var scopes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Margin = new Thickness(3) };
        scopeCurrent = Scope("当前图片", WMApplyScope.Current); scopeSelected = Scope("已选", WMApplyScope.Selected); scopes.Children.Add(scopeCurrent); scopes.Children.Add(scopeSelected);
        var scopeFrame = new Border { Child = scopes, Background = MobileVisuals.Brush("#EFEFF0"), CornerRadius = new CornerRadius(11), VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(scopeFrame, 1); heading.Children.Add(scopeFrame);
        picker = new StackPanel(); picker.Children.Add(heading); picker.Children.Add(MobileDockVisuals.Rail(cards)); var pickerView = new Grid(); pickerView.Children.Add(picker); pickerView.Children.Add(unavailable);
        var editContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        editContent.Children.Add(MobileVisuals.Icon("pencil",16)); editContent.Children.Add(MobileVisuals.Text("完整编辑",11));
        editInstance = MobileVisuals.Button("完整编辑当前图片模板",editContent); editInstance.MinHeight = 40; editInstance.HorizontalContentAlignment = HorizontalAlignment.Center;
        editInstance.Background = Brushes.White; editInstance.CornerRadius = new CornerRadius(9); editInstance.BorderBrush = MobileVisuals.Divider; editInstance.BorderThickness = new Thickness(1);
        editInstance.Click += (_,_) => { if(editInstance.IsEffectivelyEnabled) FullEditorRequested?.Invoke(); }; picker.Children.Add(editInstance);
        var views = new List<(WMMobileEditorTool, Control)> { (WMMobileEditorTool.TemplatePicker, pickerView) };
        foreach (var (tool, settings) in Settings.Views)
        {
            var placeholder = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MinHeight = 60 };
            placeholder.Children.Add(MobileVisuals.Icon("grid-four", 20, MobileDockVisuals.Muted)); placeholder.Children.Add(MobileVisuals.Text("请先为当前图片选择模板", 11, MobileDockVisuals.Muted));
            var panel = new Grid(); panel.Children.Add(settings); panel.Children.Add(placeholder); panels[tool] = (settings, placeholder); views.Add((tool, panel));
        }
        apply = MobileVisuals.Button("应用模板设置", MobileVisuals.Text("应用模板到当前图片", 12, Brushes.White, FontWeight.Bold)); apply.Classes.Remove("tool"); apply.Classes.Add("color-action"); apply.Background = MobileVisuals.Primary; apply.MinHeight = 40; apply.CornerRadius = new CornerRadius(9); apply.HorizontalContentAlignment = HorizontalAlignment.Center;
        apply.Click += async (_, _) => await ApplyAsync(); ((StackPanel)Settings.Views[WMMobileEditorTool.TemplateCanvasImage]).Children.Add(apply);
        InitializeViews(views); library.Library.Changed += LibraryChanged; applied.Changed += EditorChanged; applied.Failed += Failed; Present(State);
    }
    private void Failed(string message) => OnUi(() => ShowNotice(message, true));
    private void OnUi(Action action) { if (Dispatcher.UIThread.CheckAccess()) { if (!disposed) action(); } else Dispatcher.UIThread.Post(() => { if (!disposed) action(); }); }
    private void LibraryChanged() => OnUi(() => { signature = null; NotifyChanged(); });
    private void EditorChanged() => OnUi(NotifyChanged);
    private Button Scope(string label, WMApplyScope scope)
    {
        var button = MobileVisuals.Button("模板范围 " + label, MobileVisuals.Text(label, 8.96, MobileDockVisuals.Muted)); button.Classes.Add("color-action"); button.Height = button.MinHeight = 30; button.CornerRadius = new CornerRadius(8); button.Padding = new Thickness(9, 0); button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Click += async (_, _) => await SetScopeAsync(scope); return button;
    }
    public Task<bool> SetScopeAsync(WMApplyScope scope) => scope == State.ApplyScope || !Enum.IsDefined(scope) ? Task.FromResult(false) : ChangeAsync(async token =>
    {
        Host.Controller.SetApplyScope(scope);
        if (applied.Editor is { } editor && State.HasTransientEdits)
        {
            var generation = State.SessionGeneration; var mediaId = State.CurrentMediaId; var edit = WMWorkspaceTemplateEdit.FromCanvas(editor.Draft, editor.Draft.Path);
            await applied.StopPendingPreviewAsync(); token.ThrowIfCancellationRequested();
            if (!IsCurrent || State.Mode != Mode) throw new OperationCanceledException(token);
            await Host.Controller.PreviewTemplateAsync(edit, scope, token, generation, mediaId);
        }
    });
    public Task<bool> ReloadAsync() => Own(() => ReloadAsyncCore());
    private async Task<bool> ReloadAsyncCore()
    {
        if (!IsCurrent) return false;
        try { await library.Library.GetOrRefreshAsync(cancellationToken: LifetimeToken); if (!IsCurrent) return false; signature = null; Present(State); return true; }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { ShowNotice(ex.Message, true); return false; }
    }
    public Task<bool> SelectTemplateAsync(string? id)
    {
        if (!CanEdit || State.CurrentMedia?.Artifact.SourceOperation == WMImageOperationKind.Template) return Task.FromResult(false);
        WMWorkspaceTemplateEdit edit;
        if (id is null) edit = new(null, null);
        else if (State.TemplateId == id && applied.Editor is not null) edit = WMWorkspaceTemplateEdit.FromCanvas(applied.Editor.Draft, applied.Editor.Draft.Path);
        else if (library.Library.Templates.FirstOrDefault(item => item.ID == id)?.Canvas is { } canvas)
        {
            var path = Path.Combine(Path.GetDirectoryName(library.ConfigPath(id))!, "default.jpg");
            var compatibilityCanvas = WMTemplateEditorState.Create(canvas, trackDefaultPrimary: false, upgradeLayoutToV3: false).Draft;
            edit = WMWorkspaceTemplateEdit.FromCanvas(compatibilityCanvas,
                !string.IsNullOrWhiteSpace(canvas.Path) ? canvas.Path : File.Exists(path) ? path : "");
        }
        else return Task.FromResult(false);
        selection?.Cancel(); var cancellation = CancellationTokenSource.CreateLinkedTokenSource(LifetimeToken); selection = cancellation;
        applied.Reset(); PendingSelection = Own(() => PreviewSelectionAsync(edit, State.SessionGeneration, cancellation)); return PendingSelection;
    }
    private async Task<bool> PreviewSelectionAsync(WMWorkspaceTemplateEdit edit, long generation, CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        try { await Host.Controller.PreviewTemplateAsync(edit, State.ApplyScope, token, generation); if (!IsCurrent || token.IsCancellationRequested) return false; Haptic?.Perform(); Present(State); return true; }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { if (!token.IsCancellationRequested) ShowNotice(ex.Message, true); return false; }
        finally { if (ReferenceEquals(selection, cancellation)) selection = null; cancellation.Dispose(); }
    }
    private async void ChoosePrimary() => await ChoosePrimaryAsync();
    public Task<bool> ChoosePrimaryAsync() { PendingAsset = Own(ImportPrimaryAsync); return PendingAsset; }
    private async Task<bool> ImportPrimaryAsync()
    {
        if (!CanEdit || applied.Editor is not { } editor) return false;
        busy = true; var cancellation = CancellationTokenSource.CreateLinkedTokenSource(LifetimeToken); operation = cancellation; var token = cancellation.Token; Settings.CloseEditors(); NotifyChanged();
        try
        {
            var imported = await assets.ImportFromDeviceAsync(token); token.ThrowIfCancellationRequested();
            if (!IsCurrent || State.Mode != Mode || !ReferenceEquals(editor, applied.Editor) || imported.Count == 0) return false;
            var asset = imported[0]; await assets.RememberUseAsync(asset, token); token.ThrowIfCancellationRequested();
            if (!IsCurrent || State.Mode != Mode || !ReferenceEquals(editor, applied.Editor)) return false;
            editor.Mutate("选择默认图片", () => { editor.Draft.Path = asset.ResourcePath; var primary = WMPosterAssetSlots.EnsurePrimary(editor.Draft); primary.DefaultAssetId = "default"; WMPosterTemplateMigration.SynchronizeCompatibilityProperties(editor.Draft); }, WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint);
            Haptic?.Perform(); return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { ShowNotice(ex.Message, true); return false; }
        finally { busy = false; if (ReferenceEquals(operation, cancellation)) operation = null; cancellation.Dispose(); NotifyChanged(); }
    }
    public Task<bool> ApplyAsync() => Own(() => ApplyAsyncCore());
    private async Task<bool> ApplyAsyncCore()
    {
        if (!CanEdit || !State.HasTransientEdits && !applied.HasEdits) return false;
        try { if (applied.Editor is not null) await applied.CommitAsync(LifetimeToken); else await Host.Controller.CommitTemplateAsync(State.TemplateEdit ?? new(null, null), State.ApplyScope, LifetimeToken, State.SessionGeneration); if (!IsCurrent) return false; Haptic?.Perform(); ShowNotice("模板已应用"); Present(State); return true; }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { ShowNotice(ex.Message, true); return false; }
    }
    protected override void PresentCore(WMWorkspaceState state)
    {
        applied.Present(state, includeCommitted: true); Settings.Present();
        foreach (var (tool, panel) in panels)
        {
            var enabled = applied.Editor is not null; panel.Settings.IsVisible = enabled; panel.Empty.IsVisible = !enabled;
            if (tool == WMMobileEditorTool.TemplateCanvasInsets && applied.Editor is { Draft.HasPrimaryImage: false }) { panel.Settings.IsVisible = false; panel.Empty.IsVisible = true; ((TextBlock)((StackPanel)panel.Empty).Children[1]).Text = "当前模板未启用主图"; }
            else ((TextBlock)((StackPanel)panel.Empty).Children[1]).Text = "请先为当前图片选择模板";
        }
        picker.IsVisible = state.CurrentMedia?.Artifact.SourceOperation != WMImageOperationKind.Template; unavailable.IsVisible = !picker.IsVisible;
        editInstance.IsVisible = picker.IsVisible && applied.Editor is not null; editInstance.IsEnabled = CanEdit && applied.Editor is { IsTransactionActive: false };
        count.Text = $"{library.Library.Templates.Count} 个模板"; scopeCurrent.IsEnabled = scopeSelected.IsEnabled = CanEdit;
        ((TextBlock)scopeSelected.Content!).Text = $"已选 {state.Media.Count(item => item.IsSelected)}";
        scopeCurrent.Background = state.ApplyScope == WMApplyScope.Current ? Brushes.White : Brushes.Transparent; scopeSelected.Background = state.ApplyScope == WMApplyScope.Selected ? Brushes.White : Brushes.Transparent;
        var nextSignature = Landscape + ":" + state.TemplateId + ":" + string.Join('|', library.Library.Templates.Select(item => item.ID + ":" + item.Src + ":" + item.Canvas?.Name));
        if (signature != nextSignature) { signature = nextSignature; BuildCards(state); }
        foreach (var button in buttons) button.IsEnabled = CanEdit && picker.IsVisible;
        var applyParent = applied.Editor is null ? picker : (StackPanel)Settings.Views[WMMobileEditorTool.TemplateCanvasImage];
        if (!ReferenceEquals(apply.Parent, applyParent)) { if (apply.Parent is StackPanel previous) previous.Children.Remove(apply); applyParent.Children.Add(apply); }
        apply.IsVisible = Sidebar; apply.IsEnabled = CanEdit && (state.HasTransientEdits || applied.HasEdits); ((TextBlock)apply.Content!).Text = state.ApplyScope == WMApplyScope.Selected ? $"应用模板到 {state.Media.Count(item => item.IsSelected)} 张图片" : "应用模板到当前图片";
    }
    private void BuildCards(WMWorkspaceState state)
    {
        cards.Children.Clear(); buttons.Clear(); var wanted = new HashSet<string>(); AddCard(null, "无模板", null);
        foreach (var template in library.Library.Templates)
        {
            Bitmap? bitmap = null; wanted.Add(template.ID);
            if (thumbnails.TryGetValue(template.ID, out var entry) && entry.Url != template.Src) { entry.Image.Dispose(); thumbnails.Remove(template.ID); }
            if (thumbnails.TryGetValue(template.ID, out entry)) bitmap = entry.Image;
            else if (!string.IsNullOrWhiteSpace(template.Src)) try { using var stream = library.Surfaces.OpenRead(template.Src); if (stream is not null) { bitmap = Bitmap.DecodeToWidth(stream, 172); thumbnails[template.ID] = (template.Src, bitmap); } } catch (Exception ex) { ShowNotice(ex.Message, true); }
            AddCard(template.ID, template.Canvas?.Name ?? "未命名", bitmap);
        }
        foreach (var id in thumbnails.Keys.Where(id => !wanted.Contains(id)).ToArray()) { thumbnails[id].Image.Dispose(); thumbnails.Remove(id); }
        void AddCard(string? id, string name, Bitmap? bitmap)
        {
            var width = Landscape ? 74 : 86; var frame = new Border { Width = width, Height = Landscape ? 58 : 78, CornerRadius = new CornerRadius(13), ClipToBounds = true, BorderThickness = new Thickness(2), BorderBrush = state.TemplateId == id ? MobileDockVisuals.Accent : Brushes.Transparent, Background = MobileVisuals.Brush("#E8E8E8"), Child = bitmap is null ? MobileVisuals.Icon(id is null ? "prohibit" : "image", 24, MobileDockVisuals.Muted) : new Image { Source = bitmap, Stretch = Stretch.UniformToFill } };
            var panel = new StackPanel { Spacing = 4 }; panel.Children.Add(frame); var text = MobileVisuals.Text(name, 9.28, MobileDockVisuals.Muted); text.TextAlignment = TextAlignment.Center; text.TextTrimming = TextTrimming.CharacterEllipsis; panel.Children.Add(text);
            var button = MobileVisuals.Button("预览模板 " + name, panel); button.Classes.Add("color-action"); button.Width = width; button.HorizontalContentAlignment = HorizontalAlignment.Center; button.Click += async (_, _) => { if (button.IsEffectivelyEnabled) await SelectTemplateAsync(id); }; buttons.Add(button); cards.Children.Add(button);
        }
    }
    public Task<MobileTemplateDesignerPage?> CreateInstanceDesignerAsync(MobileShell shell,NativePreviewBitmapCache cache) => Own(() => CreateInstanceDesignerAsyncCore(shell, cache));
    private async Task<MobileTemplateDesignerPage?> CreateInstanceDesignerAsyncCore(MobileShell shell,NativePreviewBitmapCache cache)
    {
        if(!CanEdit || applied.Editor is not { IsTransactionActive: false } editor) return null;
        if(!Settings.CommitPendingInputs()) return null; Settings.CloseEditors();
        await PendingSelection.WaitAsync(LifetimeToken); await applied.WaitForPreviewAsync();
        if(!CanEdit || !ReferenceEquals(editor,applied.Editor) || editor.IsTransactionActive) return null;
        var presenter = new NativeTemplateInstancePresenter(Host.Controller.BeginTemplateInstanceDesign(),cache);
        try { return new MobileTemplateDesignerPage(editor.Draft,library,assets,openAssetPreview,shell,Haptic,back,instancePreview:presenter); }
        catch { await presenter.DisposeAsync();throw; }
    }
    public override bool SelectTool(WMMobileEditorTool tool) { if (tool != ActiveTool) Settings.CloseEditors(); return base.SelectTool(tool); }
    public override bool TryHandleBack() { if (Settings.TryHandleBack()) return true; if (busy) { operation?.Cancel(); return true; } return false; }
    public override void Deactivate() { selection?.Cancel(); operation?.Cancel(); Settings.CloseEditors(); applied.Reset(); base.Deactivate(); }
    public override void Dispose()
    {
        if (disposed) return; Deactivate(); disposed = true; library.Library.Changed -= LibraryChanged; applied.Changed -= EditorChanged; applied.Failed -= Failed; Settings.Notice -= ShowNotice; Settings.ChoosePrimaryRequested -= ChoosePrimary;
        Settings.Dispose(); var release = applied.DisposeAsync().AsTask(); cards.Children.Clear(); foreach (var entry in thumbnails.Values) entry.Image.Dispose(); thumbnails.Clear(); base.Dispose(); PendingDisposal = Task.WhenAll(PendingDisposal, release, PendingSelection, PendingAsset);
    }
}
