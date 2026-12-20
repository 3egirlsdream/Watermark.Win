using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.MobileUI.Gallery;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Studios;

public abstract partial class MobileStudioPage
{
    private MobileTemplateDesignContext? templateDesign;
    private WMNativeDesignerSession? designRenderer;
    private NativeTemplateInstancePresenter? instancePreview;
    private WMNativeTemplateDraftSession? draftSession;
    private Func<WMCanvas, CancellationToken, Task>? applyInstance;
    private Func<CancellationToken, Task<string>>? fontForNewText;
    private Func<InspectorResourceKind, CancellationToken, Task<string?>>? resourcePicker;
    private CancellationTokenSource? designOperation;
    private MobileDesignerAssets? assetBrowser;
    private WMPosterAssetSelectionSession? assetSelection;
    private WMPosterAssetReference? selectedAsset;
    private TextContentEditor? textContent;
    private string? textTarget;
    private long textRevision, presentedDesignVersion = -1;
    private string savedPrimaryPath = "";
    private bool designRendering, assetCropActive, textFieldLibraryOpen;
    private Task pendingDesignRender = Task.CompletedTask;
    private readonly HashSet<Task> designRequests = [];

    private long LatestDesignVersion => instancePreview?.LatestVersion ?? designRenderer?.LatestVersion ?? 0;

    public bool IsTemplateDesignMode => templateDesign is not null;
    public WMPosterMobilePanel Panel { get; protected set; }
    public string? ActiveToolId { get; protected set; }
    public CropCanvas AssetCrop { get; } = new() { IsVisible = false };
    public MobileCropControls? AssetCropTools { get; private set; }
    public WMDesignSceneMetricsSnapshot? Metrics => designRenderer?.Metrics;
    public bool IsDirty => templateDesign is not null && Editor is { } ed && (ed.IsDirty || ed.Draft.Path != savedPrimaryPath);
    public Task PendingRender => pendingDesignRender;
    public Task<bool> PendingSave { get; private set; } = Task.FromResult(false);
    public event Action<string>? Saved;
    public event Action<string, bool>? Notice;

    protected void InitializeDesignHost(MobileTemplateDesignContext context)
    {
        if (context.DraftSession is not null && context.ApplyInstance is not null)
            throw new ArgumentException("模板草稿与当前图片实例不能共用设计器会话。", nameof(context));

        templateDesign = context;
        draftSession = context.DraftSession;
        instancePreview = context.InstancePreview;
        applyInstance = context.ApplyInstance ?? (instancePreview is null ? null : instancePreview.CommitAsync);
        fontForNewText = context.FontForNewText ?? EnsureDefaultFontAsync;
        resourcePicker = context.ResourcePicker ?? PickDesignResourceAsync;

        var editor = draftSession?.Editor ?? WMTemplateEditorState.Create(context.Document);
        savedPrimaryPath = draftSession?.Document.Path ?? editor.Draft.Path;
        designRenderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));

        Stage.Children.Insert(1, AssetCrop);
        AssetCropTools = new MobileCropControls(Haptic, BackDispatcher);
        AssetCropTools.SetPosterStyle(true);
        AssetCropTools.SettingsChanged += PreviewAssetCrop;
        AssetCrop.SettingsChanged += PreviewAssetCrop;
        AssetCropTools.LayoutChanged += ArrangeStudio;
        AssetCrop.ApplyRequested += () => _ = ConfirmAssetAsync();
        AssetCrop.CancelRequested += BackToAssets;

        EnsureDesignerControls();
        if (instancePreview is not null)
            Inspector.PrimarySourceSize = () => instancePreview.SourceSize;
        Inspector.EditAssetRequested = node => { if (node is not null && Editor is not null) OpenAssets(node); };
        Inspector.CloseRequested = ClosePanel;
        Inspector.PickResourceAsync = kind => PickForInspectorAsync(kind, primary: false);

        Editor = editor;
        Canvas.Editor = editor;
        editor.Changed += OnEditorChanged;
        editor.DetailedChanged += OnDesignDetailedChanged;
        if (draftSession is not null) draftSession.Failed += OnDraftFailed;
        Layers.Present(editor);
        Inspector.Display(editor);

        Canvas.RenameRequested += _ => Inspector.FocusName();
        Canvas.DeleteRequested += id => _ = Run(() => Layers.DeleteAsync(id));
        Canvas.SaveRequested += () => PendingSave = SaveTemplateAsync();

        selectedId = editor.SelectedControlId;
        ready = true;
        UpdatePrimaryActionChrome();
        PresentSelection();
        SetLoading(null);
        RefreshPanel();
        RefreshCommands();
        QueueDesignRender(WMTemplateChangeSet.Initial());
    }

    private void OnDraftFailed(string message) => ShowNotice(message, error: true);

    protected void ShowNotice(string message, bool error = false)
    {
        if (disposing) return;
        StudioHost.ShowToast(message, error);
        Notice?.Invoke(message, error);
    }

    private void OnDesignDetailedChanged(WMTemplateChangeSet change)
    {
        if (disposing || change.IsSelectionOnly || change.Phase == WMTemplateChangePhase.Begin) return;
        QueueDesignRender(change);
    }

    private void QueueDesignRender(WMTemplateChangeSet change)
    {
        if (templateDesign is null || Editor is null || designRenderer is null) return;
        designRendering = true;
        loading.IsVisible = true;
        RefreshCommands();

        var request = instancePreview is null ? designRenderer.RenderAsync(Editor.Draft, change, Token) : null;
        var boundRequest = instancePreview?.RenderAsync(Editor.Draft, change, Token);
        var version = LatestDesignVersion;
        pendingDesignRender = PresentAsync();
        TrackDesignTask(pendingDesignRender);

        async Task PresentAsync()
        {
            try
            {
                if (boundRequest is not null)
                {
                    var bound = await boundRequest;
                    if (disposing || bound is null || !instancePreview!.Present(Canvas, bound)) return;
                    presentedDesignVersion = bound.Version;
                }
                else
                {
                    using var result = await request!;
                    if (disposing || result is null || result.Version != designRenderer.LatestVersion) return;
                    Canvas.Present(result, change.Revision);
                    presentedDesignVersion = result.Version;
                }
                message.IsVisible = false;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!disposing)
                {
                    message.Text = "预览暂不可用";
                    message.IsVisible = true;
                    ShowNotice(ex.Message, error: true);
                }
            }
            finally
            {
                if (!disposing && version == LatestDesignVersion)
                {
                    designRendering = false;
                    loading.IsVisible = false;
                }
                if (!disposing) RefreshCommands();
            }
        }
    }

    private void TrackDesignTask(Task task)
    {
        designRequests.Add(task);
        _ = ObserveAsync(task);

        async Task ObserveAsync(Task pending)
        {
            try { await pending; }
            catch { }
            finally { designRequests.Remove(pending); }
        }
    }

    private WMDesignSceneFrame? CurrentDesignFrame() =>
        templateDesign is null ? Canvas.CurrentFrame
        : !disposing && pendingDesignRender.IsCompleted && presentedDesignVersion == LatestDesignVersion ? Canvas.CurrentFrame : null;

    public async Task WaitForRenderAsync()
    {
        if (templateDesign is null)
        {
            await WaitForCanvasAsync();
            return;
        }
        while (true)
        {
            var latest = pendingDesignRender;
            await latest;
            if (ReferenceEquals(latest, pendingDesignRender)) return;
        }
    }

    public Task FlushDraftAsync(CancellationToken token = default) =>
        draftSession?.FlushAsync(token) ?? Task.CompletedTask;

    public Task SuspendAsync(CancellationToken token = default)
    {
        if (disposing) return Task.CompletedTask;
        Canvas.CancelGesture();
        CloseInputs();
        return FlushDraftAsync(token);
    }

    public Task<bool> SaveAsync() => SaveTemplateAsync();

    public Task<bool> SaveTemplateAsync()
    {
        PendingSave = SaveAndFinishDesignAsync();
        return PendingSave;
    }

    private async Task<bool> SaveAndFinishDesignAsync()
    {
        var core = SaveDesignCoreAsync();
        TrackDesignTask(core);
        var saved = await core;
        if (saved && applyInstance is not null && !disposedForNavigation)
        {
            ClosePanel();
            await StudioHost.PopPageAsync();
        }
        return saved;
    }

    private bool disposedForNavigation => disposing;

    private async Task<bool> SaveDesignCoreAsync()
    {
        if (templateDesign is null || !Ready || busy || Editor is not { } editor || editor.IsTransactionActive || Canvas.IsInteracting)
            return false;
        if (!CloseInputs()) return false;

        busy = true;
        RefreshCommands();
        try
        {
            await WaitForRenderAsync();
            Token.ThrowIfCancellationRequested();
            if (applyInstance is not null)
                await applyInstance(WMTemplateEditorState.Create(editor.Draft).Draft, Token);
            else
            {
                Task SaveToLibrary() => templateDesign.Library.SaveAsync(editor.Draft, Token);
                if (draftSession is not null) await draftSession.SaveAsync(SaveToLibrary, Token);
                else await SaveToLibrary();
            }
            Token.ThrowIfCancellationRequested();
            if (disposing) return false;
            if (draftSession is null) editor.MarkSaved();
            savedPrimaryPath = editor.Draft.Path;
            Saved?.Invoke(editor.Draft.ID);
            UpdateDesignHeading();
            ShowNotice(applyInstance is null ? "模板已保存" : "当前图片模板已应用");
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { ShowNotice(ex.Message, error: true); return false; }
        finally { busy = false; if (!disposing) RefreshCommands(); }
    }

    protected virtual void UpdateDesignHeading() { }

    protected async Task<bool> ConfirmDesignLeaveAsync()
    {
        if (templateDesign is null || !IsDirty) return true;
        if (!CloseInputs()) return false;
        if (!IsDirty) return true;

        var body = new StackPanel { Spacing = 12, Margin = new Thickness(22) };
        body.Children.Add(MobileVisuals.Text("保存模板更改？", 18, weight: FontWeight.Bold));
        body.Children.Add(MobileVisuals.Text("退出前可保存当前修改，或放弃本次编辑。", 12, MobileVisuals.Muted));
        var dialog = StudioHost.Dialogs.Show<string>(body);
        foreach (var (choice, label) in new[] { ("save", "保存并退出"), ("discard", "放弃更改"), ("continue", "继续编辑") })
        {
            var button = MobileVisuals.Button(label, MobileVisuals.Text(label, 13, choice == "save" ? Brushes.White : MobileVisuals.Ink));
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.CornerRadius = new CornerRadius(12);
            button.MinHeight = 44;
            button.Background = choice == "save" ? MobileVisuals.Primary : MobileVisuals.Brush("#EEF1F5");
            button.Click += (_, _) => dialog.Close(choice);
            body.Children.Add(button);
        }
        var result = await dialog.Result;
        if (disposing) return true;
        if (result == "discard")
        {
            if (draftSession is not null) await draftSession.DiscardAsync(Token);
            return true;
        }
        return result == "save" && await SaveTemplateAsync();
    }

    public bool TryHandleBack()
    {
        if (disposing || StudioHost.Dialogs.Count > 0) return false;
        foreach (var choice in this.GetVisualDescendants().OfType<NativeSelect>()) if (choice.TryHandleBack()) return true;
        if (assetBrowser?.TryHandleBack() == true || Layers.TryHandleBack() || TryHandleFeatureBack()) return true;
        foreach (var field in this.GetVisualDescendants().OfType<MobileNumericField>()) if (field.IsEffectivelyVisible && field.IsPickerOpen) { field.ClosePicker(true); return true; }
        foreach (var color in this.GetVisualDescendants().OfType<InspectorColorField>()) if (color.IsEffectivelyVisible && color.IsPaletteOpen) { color.ClosePalette(); return true; }
        if (busy) { designOperation?.Cancel(); return true; }
        if (textContent?.TryHandleBack() == true) return true;
        if (assetCropActive) { BackToAssets(); return true; }
        if (nudging)
        {
            nudge?.Finish();
            nudging = false;
            RefreshPanel();
            return true;
        }
        if (assetBrowser is not null || textContent is not null) { ClosePanel(); return true; }
        if (!collapsed) { ClosePanel(); return true; }
        if (Canvas.IsInteracting) { Canvas.CancelGesture(); return true; }
        return false;
    }

    protected virtual bool TryHandleFeatureBack() => false;

    public void OpenAssets(IWMControl target)
    {
        if (templateDesign is null || Editor is null || target.IsLocked || !WMPosterAssetSlots.Supports(target)) return;
        CloseInputs();
        CancelAsset();
        CloseText();
        assetSelection = WMPosterAssetSelectionSession.Begin(Editor, target);
        assetBrowser = new MobileDesignerAssets(Editor.Draft.ID, TemplateLayerCommands.DisplayName(target), templateDesign.Assets, templateDesign.OpenAssetPreview);
        assetBrowser.PreviewRequested += asset => { if (!disposing && assetSelection is { } selection) { selection.Preview(asset); selectedAsset = asset; } };
        assetBrowser.NextRequested += OpenAssetCrop;
        assetBrowser.CancelRequested += ClosePanel;
        assetBrowser.Notice += ShowNotice;
        assetBrowser.BusyChanged += RefreshCommands;
        collapsed = false;
        panelExpanded = true;
        assetCropActive = false;
        Panel = WMPosterMobilePanel.AssetLibrary;
        ActiveToolId = "asset-library";
        panelBody.Content = assetBrowser;
        ArrangeStudio();
        _ = assetBrowser.LoadAsync(WMPosterAssetSource.Recent);
    }

    private void OpenAssetCrop()
    {
        if (assetSelection is null || selectedAsset is not { } asset || AssetCropTools is null || templateDesign is null) return;
        assetCropActive = true;
        if (AssetCropTools.Parent is Panel previous) previous.Children.Remove(AssetCropTools);
        var cropPanel = new Grid { RowDefinitions = new RowDefinitions("48,*,44,54"), Background = MobileVisuals.Brush("#FBFBFC") };
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("38,*,Auto"), Margin = new Thickness(12, 4), ColumnSpacing = 10 };
        var backBtn = MobileVisuals.Button("返回素材库", MobileVisuals.Icon("arrow-left", 20));
        backBtn.Width = backBtn.Height = backBtn.MinHeight = 38;
        backBtn.HorizontalContentAlignment = HorizontalAlignment.Center;
        backBtn.Click += (_, _) => BackToAssets();
        heading.Children.Add(backBtn);
        var title = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(MobileVisuals.Text("裁剪与适配", 14.5, weight: FontWeight.Bold));
        title.Children.Add(MobileVisuals.Text("完成后记入一次撤销", 10, MobileVisuals.Muted));
        Grid.SetColumn(title, 1); heading.Children.Add(title);
        var step = MobileVisuals.Text("2 / 2", 10, MobileVisuals.Muted);
        Grid.SetColumn(step, 2); heading.Children.Add(step);
        cropPanel.Children.Add(heading);

        var body = new StackPanel { Spacing = 10, Margin = new Thickness(12, 10, 12, 12) };
        body.Children.Add(MobileVisuals.Text("适配方式", 10, MobileVisuals.Muted, FontWeight.SemiBold));
        var fitGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 7 };
        var fitButtons = new Dictionary<WMPosterAssetFit, Button>();
        foreach (var (fit, label, detail, icon) in new[] { (WMPosterAssetFit.Cover, "裁满", "填满槽位", "arrows-out-line-horizontal"), (WMPosterAssetFit.Contain, "完整", "显示全图", "resize"), (WMPosterAssetFit.Fill, "拉伸", "铺满边界", "arrows-left-right") })
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            content.Children.Add(MobileVisuals.Icon(icon, 20, MobileVisuals.Brush("#66676D")));
            var text = new StackPanel { Spacing = 2 };
            text.Children.Add(MobileVisuals.Text(label, 11, weight: FontWeight.Bold));
            text.Children.Add(MobileVisuals.Text(detail, 9, MobileVisuals.Muted));
            content.Children.Add(text);
            var button = MobileVisuals.Button("适配 " + label, content);
            button.MinHeight = 46; button.Padding = new Thickness(8, 6); button.CornerRadius = new CornerRadius(10); button.BorderThickness = new Thickness(1);
            button.Click += (_, _) => { if (assetSelection is null) return; assetSelection.PreviewFit(fit); RefreshFit(); };
            Grid.SetColumn(button, fitButtons.Count); fitButtons[fit] = button; fitGrid.Children.Add(button);
        }
        void RefreshFit()
        {
            foreach (var pair in fitButtons)
            {
                pair.Value.Background = MobileVisuals.Brush(pair.Key == assetSelection?.Fit ? "#FFF8D9" : "#F2F2F3");
                pair.Value.BorderBrush = pair.Key == assetSelection?.Fit ? MobileVisuals.Brush("#E4BE1B") : Brushes.Transparent;
            }
        }
        RefreshFit();
        body.Children.Add(fitGrid);
        body.Children.Add(AssetCropTools);
        var cropScroll = Vertical(body);
        Grid.SetRow(cropScroll, 1); cropPanel.Children.Add(cropScroll);

        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Margin = new Thickness(12, 2), ColumnSpacing = 10 };
        var reset = MobileVisuals.Button("重置素材裁切", MobileVisuals.Text("重置", 12));
        reset.HorizontalContentAlignment = HorizontalAlignment.Center;
        reset.Click += (_, _) => { assetSelection?.PreviewFit(WMPosterAssetFit.Cover); PreviewAssetCrop(WMCropSettings.Identity); RefreshFit(); };
        actions.Children.Add(reset);
        var done = MobileVisuals.Button("完成素材替换", MobileVisuals.Text("完成", 12, Brushes.White, FontWeight.Bold));
        done.Background = MobileVisuals.Primary; done.CornerRadius = new CornerRadius(10); done.HorizontalContentAlignment = HorizontalAlignment.Center;
        done.Click += async (_, _) => await ConfirmAssetAsync();
        Grid.SetColumn(done, 1); actions.Children.Add(done);
        Grid.SetRow(actions, 2); cropPanel.Children.Add(actions);

        var edits = new Grid { ColumnDefinitions = new ColumnDefinitions(Selected is WMLogo ? "*,*,*,*" : "*,*") };
        var cropTools = new List<(string Id, string Label, string Icon)> { ("replace", "替换", "arrows-clockwise"), ("crop", "裁剪", "crop") };
        if (Selected is WMLogo) { cropTools.Add(("white-transparent", "白转透明", "drop-half")); cropTools.Add(("lock-ratio", "锁比例", "lock")); }
        foreach (var tool in cropTools)
        {
            var content = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(MobileVisuals.Icon(tool.Icon, 20, weight: "light"));
            var toolLabel = MobileVisuals.Text(tool.Label, 10);
            toolLabel.HorizontalAlignment = HorizontalAlignment.Center; toolLabel.TextAlignment = TextAlignment.Center;
            content.Children.Add(toolLabel);
            var button = MobileVisuals.Button("素材工具 " + tool.Label, content);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(button, edits.Children.Count); edits.Children.Add(button);
            button.Click += (_, _) =>
            {
                if (disposing || assetSelection is null || Editor is null) return;
                if (tool.Id == "replace") BackToAssets();
                else if (tool.Id == "crop") AssetCrop.Focus();
                else if (Selected is WMLogo logo)
                {
                    if (tool.Id == "white-transparent") Editor.Mutate("白色转透明", () => logo.White2Transparent = !logo.White2Transparent, WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint, [logo.ID]);
                    else Editor.SetLogoAspectRatioLocked(logo.ID, !Editor.IsLogoAspectRatioLocked(logo.ID));
                    button.Background = MobileVisuals.Brush((tool.Id == "white-transparent" ? logo.White2Transparent : Editor.IsLogoAspectRatioLocked(logo.ID)) ? "#FFF8D9" : "#00FFFFFF");
                }
            };
            if (tool.Id == "crop" || Selected is WMLogo logo && (tool.Id == "white-transparent" && logo.White2Transparent || tool.Id == "lock-ratio" && Editor?.IsLogoAspectRatioLocked(logo.ID) == true))
                button.Background = MobileVisuals.Brush("#FFF8D9");
        }
        Grid.SetRow(edits, 3); cropPanel.Children.Add(edits);
        collapsed = false;
        panelExpanded = false;
        Panel = WMPosterMobilePanel.AssetCrop;
        panelBody.Content = cropPanel;
        using var stream = templateDesign.OpenAssetPreview(asset.PreviewUrl);
        AssetCrop.SetSource(asset.Id + ":" + asset.PreviewUrl, stream, asset.PixelWidth, asset.PixelHeight);
        AssetCrop.SetSettings(assetSelection.CropSettings);
        AssetCropTools.Present(assetSelection.CropSettings, asset.PixelWidth, asset.PixelHeight);
        ArrangeStudio();
    }

    private void PreviewAssetCrop(WMCropSettings value)
    {
        if (disposing || assetSelection is null || selectedAsset is not { } asset || AssetCropTools is null) return;
        assetSelection.PreviewCrop(value);
        AssetCrop.SetSettings(assetSelection.CropSettings);
        AssetCropTools.Present(assetSelection.CropSettings, asset.PixelWidth, asset.PixelHeight);
    }

    private void BackToAssets()
    {
        if (assetBrowser is null) return;
        assetCropActive = false;
        panelExpanded = true;
        Panel = WMPosterMobilePanel.AssetLibrary;
        panelBody.Content = assetBrowser;
        ArrangeStudio();
    }

    public Task<bool> ConfirmAssetAsync()
    {
        var task = ConfirmAssetCoreAsync();
        TrackDesignTask(task);
        return task;
    }

    private async Task<bool> ConfirmAssetCoreAsync()
    {
        if (disposing || busy || templateDesign is null || assetSelection is not { CanConfirm: true } selection || selectedAsset is not { } asset)
            return false;
        busy = true;
        RefreshCommands();
        try
        {
            await templateDesign.Assets.RememberUseAsync(asset, Token);
            Token.ThrowIfCancellationRequested();
            if (disposing || !ReferenceEquals(assetSelection, selection)) return false;
            selection.Confirm();
            assetSelection = null;
            assetCropActive = false;
            ReleaseAssetBrowser();
            panelExpanded = false;
            Panel = WMPosterMobilePanel.None;
            ActiveToolId = null;
            Haptic?.Perform();
            RefreshPanel();
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { ShowNotice(ex.Message, error: true); return false; }
        finally { busy = false; if (!disposing) RefreshCommands(); }
    }

    private void CancelAsset()
    {
        assetCropActive = false;
        var selection = assetSelection;
        assetSelection = null;
        selection?.Cancel();
        ReleaseAssetBrowser();
        selectedAsset = null;
    }

    private void ReleaseAssetBrowser()
    {
        if (assetBrowser is null) return;
        if (ReferenceEquals(panelBody.Content, assetBrowser)) panelBody.Content = null;
        var browser = assetBrowser;
        assetBrowser = null;
        browser.Dispose();
        TrackDesignTask(browser.PendingLoad);
        TrackDesignTask(browser.PendingImport);
    }

    private bool OpenDesignTextEditor(string id)
    {
        if (templateDesign is null || Editor is not { IsTransactionActive: false } editor || WMControlTree.Find(editor.Draft, id) is not WMText { IsLocked: false } text)
            return false;
        CloseInputs();
        CancelAsset();
        CloseText();
        textTarget = id;
        textRevision = editor.CurrentRevision;
        textFieldLibraryOpen = false;
        var sources = TemplatePhotoSources.Build(editor.Draft);
        textContent = new TextContentEditor(text, sources, mobileStyle: true,
            numericFactory: request => MobileDesignerFields.Create(request, Haptic, BackDispatcher));
        textContent.Completed += CompleteDesignText;
        textContent.Cancelled += ClosePanel;
        textContent.FieldLibraryChanged += open => { textFieldLibraryOpen = open; ArrangeStudio(); };
        collapsed = false;
        panelExpanded = true;
        Panel = WMPosterMobilePanel.TextContent;
        ActiveToolId = "text-content";
        panelBody.Content = textContent;
        ArrangeStudio();
        return true;
    }

    private void CompleteDesignText()
    {
        if (textContent is not { } content || textTarget is not { } id || Editor is not { } editor ||
            editor.SelectedControlId != id || editor.CurrentRevision != textRevision ||
            WMControlTree.Find(editor.Draft, id) is not WMText { IsLocked: false } text)
        {
            ClosePanel();
            return;
        }
        if (!content.CommitPendingInputs()) return;
        var entries = content.CopyEntries();
        var source = content.BoundContainerId;
        CloseText();
        editor.Mutate("配置文字内容", () => { text.Exifs = entries; text.BindedContainerId = source; },
            WMTemplateChangeKind.Resource | WMTemplateChangeKind.Layout | WMTemplateChangeKind.Paint, [id]);
        panelExpanded = false;
        Panel = WMPosterMobilePanel.None;
        ActiveToolId = null;
        Haptic?.Perform();
        RefreshPanel();
    }

    private void CloseText()
    {
        if (textContent is null) return;
        if (ReferenceEquals(panelBody.Content, textContent)) panelBody.Content = null;
        textContent.Dispose();
        textContent = null;
        textTarget = null;
        textFieldLibraryOpen = false;
    }

    protected Task<string?> PickForInspectorAsync(InspectorResourceKind kind, bool primary = false)
    {
        var task = PickDesignCoreAsync(kind, primary);
        TrackDesignTask(task);
        return task;
    }

    private async Task<string?> PickDesignCoreAsync(InspectorResourceKind kind, bool primary)
    {
        if (templateDesign is null || !Ready || busy || Editor is not { } editor) return null;
        CloseInputs();
        var revision = editor.CurrentRevision;
        var draft = editor.Draft;
        var id = editor.SelectedControlId;
        busy = true;
        designOperation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var cancellation = designOperation;
        RefreshCommands();
        try
        {
            var result = await (resourcePicker ?? PickDesignResourceAsync)(kind, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (disposing || editor.CurrentRevision != revision || !ReferenceEquals(editor.Draft, draft) || editor.SelectedControlId != id)
                return null;
            if (primary && result is not null)
                editor.Mutate("选择默认主图", () => { editor.Draft.Path = result; WMPosterAssetSlots.EnsurePrimary(editor.Draft).DefaultAssetId = "default"; },
                    WMTemplateChangeKind.Canvas | WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint);
            return result;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) { ShowNotice(ex.Message, error: true); return null; }
        finally
        {
            if (ReferenceEquals(designOperation, cancellation)) designOperation = null;
            cancellation.Dispose();
            busy = false;
            if (!disposing) RefreshCommands();
        }
    }

    private async Task<string?> PickDesignResourceAsync(InspectorResourceKind kind, CancellationToken token)
    {
        if (templateDesign is null || Editor is null) return null;
        if (kind != InspectorResourceKind.Font)
        {
            var draft = Editor.Draft;
            var id = Editor.SelectedControlId;
            var revision = Editor.CurrentRevision;
            var selected = await templateDesign.Assets.ImportFromDeviceAsync(token);
            token.ThrowIfCancellationRequested();
            if (disposing || !ReferenceEquals(Editor.Draft, draft) || Editor.SelectedControlId != id || Editor.CurrentRevision != revision || selected.Count == 0)
                return null;
            await templateDesign.Assets.RememberUseAsync(selected[0], token);
            return selected[0].ResourcePath;
        }
        var provider = TopLevel.GetTopLevel(this)?.StorageProvider ?? throw new InvalidOperationException("当前设备暂不能选择字体文件。");
        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "导入字体", FileTypeFilter = [new FilePickerFileType("字体") { Patterns = ["*.ttf", "*.otf"] }] });
        token.ThrowIfCancellationRequested();
        if (files.FirstOrDefault() is not { } file) return null;
        await using var stream = await file.OpenReadAsync();
        return await NativeFontImport.ImportAsync(ResourceService ?? new WMResourceLibraryService(new APIHelper()), file.Name, stream, token: token);
    }

    private async Task<string> EnsureDefaultFontAsync(CancellationToken token)
    {
        if (!Global.TryGetFont(Global.DefaultFont, out _))
        {
            var result = await (ResourceService ?? new WMResourceLibraryService(new APIHelper())).DownloadFontAsync(Global.DefaultFont, token);
            if (!result.Succeeded) throw new IOException(result.Message);
        }
        token.ThrowIfCancellationRequested();
        return Global.DefaultFont;
    }

    private void ReleaseDesignModeResources()
    {
        designOperation?.Cancel();
        CancelAsset();
        CloseText();
        if (Editor is not null) Editor.DetailedChanged -= OnDesignDetailedChanged;
        if (draftSession is not null) draftSession.Failed -= OnDraftFailed;
        AssetCrop.Dispose();
        AssetCropTools?.Dispose();
    }

    private async Task DisposeDesignModeAsync()
    {
        try { await Task.WhenAll(designRequests.ToArray()); }
        finally
        {
            try { if (designRenderer is not null) await designRenderer.DisposeAsync(); }
            finally
            {
                try { if (instancePreview is not null) await instancePreview.DisposeAsync(); }
                finally { if (draftSession is not null) await draftSession.DisposeAsync(); }
            }
        }
    }
}
