using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Razor.Workspace;
using Watermark.Avalonia.Controls;

namespace Watermark.MobileUI;

/// <summary>The category tools supply their original dock/sidebar UI while the page owns the shared stage and commands.</summary>
public interface IMobileWorkspaceTools : IDisposable
{
    Control View { get; }
    Task PendingDisposal => Task.CompletedTask;
    bool IsBusy { get; }
    WMNativeAppliedTemplateSession? AppliedTemplateSession => null;
    WMMobileToolPresentation Presentation { get; }
    event Action? PresentationChanged;
    event Action? CropRequested;
    event Action? TemplateDesignerRequested { add { } remove { } }
    Task<MobileTemplateDesignerPage?> CreateTemplateDesignerAsync(MobileShell shell,NativePreviewBitmapCache cache) => Task.FromResult<MobileTemplateDesignerPage?>(null);
    event Action<string, bool>? Notice;
    void Present(WMWorkspaceState state);
    void SetLayout(bool sidebar, Thickness safeArea);
    bool TryHandleBack();
}

/// <summary>The mobile workspace page; it borrows its application-owned host and owns every displayed control.</summary>
public sealed class MobileWorkspacePage : UserControl, IMobileNavigationGuard, IMobileSafeAreaAware, IMobileAsyncPage
{
    private readonly MobileTaskGroup operations = new(), releases = new();
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    private Task<T> Own<T>(Func<Task<T>> work) => operations.Run(work);
    private readonly WMNativeWorkspaceHost host;
    private readonly MobileShell shell;
    private readonly IMobileWorkspaceTools tools;
    private readonly IWMHapticFeedback? haptic;
    private readonly IWMSystemBackDispatcher? systemBack;
    private readonly IDisposable? backRegistration;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Grid root = new() { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Background = MobileVisuals.Brush("#10151E") };
    private readonly Grid page = new();
    private readonly Border toolbar, panel;
    private readonly TextBlock title = MobileVisuals.Text("", 12.16, weight: FontWeight.Bold), subtitle = MobileVisuals.Text("", 9.6, MobileVisuals.Brush("#8290A3"));
    private readonly StackPanel titleBox, history, actions;
    private readonly Button back, undo, redo, compare, export, apply, cancel;
    private readonly StackPanel media = new() { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(12, 8) };
    private readonly ScrollViewer mediaScroll;
    private readonly MobileWorkspaceThumbnailCache thumbnails;
    private readonly string sessionId;
    private readonly long generation;
    private Thickness safeArea;
    private bool acting, disposed, sidebar;
    private int refreshQueued;
    private string? mediaSignature, lastMessage;
    public MobileWorkspacePreview Preview { get; }
    public MobileExportSession Export { get; }
    public MobileCropEditor? Crop { get; private set; }
    public int ThumbnailDecodeCount => thumbnails.DecodeCount;
    public int CachedThumbnailCount => thumbnails.Count;
    public bool IsBusy => acting || tools.IsBusy || Crop is { IsBusy: true } || Export.IsBusy || IsCurrent() &&
        (host.Controller.State.ExportTool.IsBusy || host.Controller.State.MultiFrameTool.IsBusy || host.Controller.State.CollageTool.IsBusy);

    public MobileWorkspacePage(WMNativeWorkspaceHost host, MobileShell shell, IMobileWorkspaceTools tools,
        IWMHapticFeedback? haptic = null, IWMSystemBackDispatcher? systemBack = null, MobileWorkspaceThumbnailCache? thumbnailCache = null)
    {
        this.host = host; this.shell = shell; this.tools = tools; this.haptic = haptic; this.systemBack = systemBack;
        sessionId = host.Controller.State.SessionId ?? throw new InvalidOperationException("请先打开图片会话。");
        generation = host.Controller.State.SessionGeneration;
        if (thumbnailCache is not null && !thumbnailCache.IsFor(host)) throw new ArgumentException("缩略图缓存必须属于当前工作台宿主。", nameof(thumbnailCache));
        thumbnails = thumbnailCache ?? new MobileWorkspaceThumbnailCache(host); thumbnails.Notice += Notice;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        var commands = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Height = 43, ColumnSpacing = 4 };
        var leading = new Grid { ColumnDefinitions = new ColumnDefinitions("32,*") };
        back = IconButton("返回上一页", "caret-left", 32); back.Background = MobileVisuals.Brush("#F3F5F8"); leading.Children.Add(back);
        title.TextTrimming = subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
        titleBox = new StackPanel { Spacing = 2, Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        titleBox.Children.Add(title); titleBox.Children.Add(subtitle); Grid.SetColumn(titleBox, 1); leading.Children.Add(titleBox); commands.Children.Add(leading);
        actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        history = new StackPanel { Orientation = Orientation.Horizontal };
        undo = IconButton("撤销", "arrow-counter-clockwise", 30); redo = IconButton("重做", "arrow-clockwise", 30);
        undo.Height = redo.Height = undo.MinHeight = redo.MinHeight = 30; undo.CornerRadius = redo.CornerRadius = new CornerRadius(0);
        redo.BorderBrush = MobileVisuals.Brush("#141E293B"); redo.BorderThickness = new Thickness(1, 0, 0, 0); history.Children.Add(undo); history.Children.Add(redo);
        actions.Children.Add(new Border { Child = history, Background = MobileVisuals.Brush("#F3F5F8"), CornerRadius = new CornerRadius(9), ClipToBounds = true });
        cancel = TextButton("取消当前分类设置", "取消", MobileVisuals.Brush("#B88900")); cancel.Padding = new Thickness(5, 0); actions.Children.Add(cancel);
        apply = TextButton("应用当前分类设置", "应用", MobileVisuals.Brush("#252525"), "check"); apply.Background = MobileVisuals.Brush("#FFC200"); actions.Children.Add(apply);
        export = TextButton("导出作品", "导出", Brushes.White, "export"); export.Background = MobileVisuals.Primary; export.MinWidth = 54;
        // These filled actions keep the original disabled surface and text colors,
        // rather than the shared transparent icon-button disabled template.
        apply.Classes.Remove("tool"); export.Classes.Remove("tool");
        actions.Children.Add(new Border { Child = export, CornerRadius = new CornerRadius(9), BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 5, Blur = 14, Color = Color.Parse("#33155FCF") }) });
        compare = IconButton("查看原图", "arrows-left-right", 32); compare.Background = MobileVisuals.Brush("#F3F5F8"); actions.Children.Add(compare);
        Grid.SetColumn(actions, 1); commands.Children.Add(actions);
        toolbar = new Border { Child = commands, Background = MobileVisuals.Brush("#FAFFFFFF"), BorderBrush = MobileVisuals.Brush("#171E293B"), BorderThickness = new Thickness(0, 0, 0, 1),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 8, Blur = 24, Color = Color.Parse("#0F081220") }) };
        root.Children.Add(toolbar);
        Preview = new MobileWorkspacePreview(host); Preview.Notice += Notice;
        var stage = new Grid { ClipToBounds = true }; stage.Children.Add(Preview);
        mediaScroll = new ScrollViewer { Content = media, VerticalAlignment = VerticalAlignment.Bottom, Height = 72,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        stage.Children.Add(mediaScroll); Grid.SetRow(stage, 1); root.Children.Add(stage);
        panel = new Border { Child = tools.View, Background = MobileVisuals.Brush("#F4F4F4"), CornerRadius = new CornerRadius(18, 18, 0, 0), ClipToBounds = true,
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = -14, Blur = 38, Color = Color.Parse("#2E081220") }) };
        Grid.SetRow(panel, 2); root.Children.Add(panel); page.Children.Add(root); Content = page;
        Export = new MobileExportSession(host, shell.Dialogs, async () => { await shell.BackAsync(); }, haptic, systemBack); Export.Notice += Notice;
        back.Click += async (_, _) => await shell.BackAsync(); undo.Click += async (_, _) => await UndoAsync();
        redo.Click += async (_, _) => await RedoAsync();
        compare.Click += async (_, _) => await RunAsync(token => host.Controller.SetCompareOriginalAsync(!host.Controller.State.IsComparingOriginal, token), false);
        export.Click += async (_, _) => await OpenExportAsync(); apply.Click += async (_, _) => await ApplyCurrentEditAsync(); cancel.Click += async (_, _) => await CancelCurrentEditAsync();
        tools.PresentationChanged += ToolsChanged; tools.CropRequested += RequestCrop; tools.TemplateDesignerRequested += RequestTemplateDesigner; tools.Notice += Notice; host.Controller.Changed += StateChanged;
        SizeChanged += (_, _) => Resize(); backRegistration = systemBack?.Register(TryHandleBack);
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { if (systemBack is null) { e.Handled = TryHandleBack(); if (!e.Handled) { _ = shell.BackAsync(); e.Handled = true; } } else e.Handled = systemBack.TryDispatch(); } };
        Refresh();
    }
    private static Button IconButton(string name, string icon, double width)
    {
        var button = MobileVisuals.Button(name, MobileVisuals.Icon(icon, 18)); button.Classes.Add("color-action");
        button.Width = width; button.Height = button.MinHeight = 32; button.CornerRadius = new CornerRadius(9); button.HorizontalContentAlignment = HorizontalAlignment.Center; return button;
    }
    private static Button TextButton(string name, string text, IBrush color, string? icon = null)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
        if (icon is not null) content.Children.Add(MobileVisuals.Icon(icon, icon == "check" ? 17 : 16, color));
        content.Children.Add(MobileVisuals.Text(text, 10.4, color, FontWeight.Bold));
        var button = MobileVisuals.Button(name, content); button.Classes.Add("color-action"); button.MinHeight = button.Height = 32; button.Padding = new Thickness(8, 0);
        button.CornerRadius = new CornerRadius(9); button.HorizontalContentAlignment = HorizontalAlignment.Center; return button;
    }
    private bool IsCurrent() => host.Controller.State.SessionId == sessionId && host.Controller.State.SessionGeneration == generation;
    private void Notice(string message, bool error) { if (!disposed && IsCurrent()) shell.ShowToast(message, error); }
    private Task<bool> RunAsync(Func<CancellationToken, Task> command, bool exclusive = true) => Own(() => RunAsyncCore(command, exclusive));
    private async Task<bool> RunAsyncCore(Func<CancellationToken, Task> command, bool exclusive = true)
    {
        if (disposed || !IsCurrent() || IsBusy || Crop is not null) return false;
        if (exclusive) acting = true;
        try { Refresh(); await command(lifetime.Token); return !disposed && IsCurrent() && host.Controller.State.ErrorMessage is null; }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) { Notice(ex.Message, true); return false; }
        finally { if (exclusive) acting = false; if (!disposed) Refresh(); }
    }
    public Task<bool> OpenExportAsync() => Own(() => OpenExportAsyncCore());
    private async Task<bool> OpenExportAsyncCore()
    {
        if (disposed || !IsCurrent() || acting || HasDraft(host.Controller.State) || Crop is not null || tools.IsBusy || host.Controller.State.MultiFrameTool.IsBusy || host.Controller.State.CollageTool.IsBusy) return false;
        Preview.CancelPress(); return await Export.ShowAsync(Bounds.Size);
    }
    private async void RequestTemplateDesigner() => await OpenTemplateDesignerAsync();
    public Task<bool> OpenTemplateDesignerAsync() => Own(() => OpenTemplateDesignerAsyncCore());
    private async Task<bool> OpenTemplateDesignerAsyncCore()
    {
        if(disposed || !IsCurrent() || !ReferenceEquals(shell.CurrentPage,this) || IsBusy || Crop is not null || Export.IsBusy || host.Controller.State.Mode!=WMWorkspaceMode.Template) return false;
        acting=true; Preview.CancelPress(); Refresh(); MobileTemplateDesignerPage? designer=null;
        try
        {
            if(host.Controller.State.IsComparingOriginal) await host.Controller.SetCompareOriginalAsync(false,lifetime.Token);
            designer=await tools.CreateTemplateDesignerAsync(shell,Preview.BitmapCache);
            if(designer is null) return false;
            if(disposed || !IsCurrent() || !ReferenceEquals(shell.CurrentPage,this) || !shell.Push(designer,handlesBottomSafeArea:true))
            { designer.Dispose();await designer.PendingDisposal;return false; }
            haptic?.Perform(); return true;
        }
        catch(OperationCanceledException){if(designer is not null){designer.Dispose();await designer.PendingDisposal;}return false;}
        catch(Exception ex){if(designer is not null){designer.Dispose();await designer.PendingDisposal;}Notice(ex.Message,true);return false;}
        finally { acting=false;if(!disposed)Refresh(); }
    }
    private async void RequestCrop() => await OpenCropAsync();
    public Task<bool> OpenCropAsync() => Own(() => OpenCropAsyncCore());
    private async Task<bool> OpenCropAsyncCore()
    {
        if (disposed || !IsCurrent() || IsBusy || Crop is not null || HasDraft(host.Controller.State)) return false;
        Preview.CancelPress();
        var editor = new MobileCropEditor(host, _ => { CloseCrop(); return Task.CompletedTask; }, haptic, systemBack);
        Crop = editor; editor.Notice += Notice; acting = true; Refresh();
        try
        {
            if (!await editor.BeginAsync() || disposed || !IsCurrent()) { CloseCrop(); return false; }
            editor.ApplySafeArea(safeArea); root.IsVisible = false; page.Children.Add(editor); return true;
        }
        catch (Exception ex) { Notice(ex.Message, true); CloseCrop(); return false; }
        finally { acting = false; if (!disposed) Refresh(); }
    }
    private void CloseCrop()
    {
        if (Crop is not { } editor) return;
        Crop = null; page.Children.Remove(editor); editor.Notice -= Notice; _ = releases.Run(async () => { editor.Dispose(); await editor.PendingDisposal; }); root.IsVisible = true;
        if (!disposed) Refresh();
    }
    private bool HasDraft(WMWorkspaceState state) => state.HasTransientEdits || tools.AppliedTemplateSession?.HasEdits == true;
    public Task<bool> UndoAsync() => RunAsync(token => { if (tools.AppliedTemplateSession?.Editor is { CanUndo: true } editor && HasDraft(host.Controller.State)) { editor.Undo(); return Task.CompletedTask; } return host.Controller.UndoAsync(token); });
    public Task<bool> RedoAsync() => RunAsync(token => { if (tools.AppliedTemplateSession?.Editor is { CanRedo: true } editor && HasDraft(host.Controller.State)) { editor.Redo(); return Task.CompletedTask; } return host.Controller.RedoAsync(token); });
    public Task<bool> ApplyCurrentEditAsync() => RunAsync(async token =>
    {
        var state = host.Controller.State;
        if (!HasDraft(state)) return;
        if (state.Mode == WMWorkspaceMode.Template && tools.AppliedTemplateSession?.Editor is not null) await tools.AppliedTemplateSession.CommitAsync(token);
        else switch (state.TransientEditMode)
        {
            case WMWorkspaceMode.Template when state.TemplateEdit is { } edit:
                await host.Controller.CommitTemplateAsync(edit, state.ApplyScope, token);
                if (IsCurrent() && host.Controller.State.HasTransientEdits) await host.Controller.DiscardTransientEditsAsync(token);
                break;
            case WMWorkspaceMode.ColorGrade: await host.Controller.CommitColorDraftAsync(state.ApplyScope, token); break;
            case WMWorkspaceMode.MultiFrame: await host.Controller.CommitMultiFrameDraftAsync(token); break;
            case WMWorkspaceMode.Collage: await host.Controller.CommitCollageDraftAsync(token); break;
            case WMWorkspaceMode.Crop: await host.Controller.CommitCropDraftAsync(token); break;
        }
        if (!disposed && IsCurrent() && host.Controller.State.ErrorMessage is null) haptic?.Perform();
    });
    public Task<bool> CancelCurrentEditAsync() => RunAsync(async token =>
    {
        if (host.Controller.State.Mode == WMWorkspaceMode.Template && tools.AppliedTemplateSession?.Editor is not null) await tools.AppliedTemplateSession.DiscardAsync(token);
        else await host.Controller.DiscardTransientEditsAsync(token, generation);
        if (!disposed && IsCurrent()) haptic?.Perform();
    });
    public bool TryHandleBack()
    {
        if (disposed || !IsCurrent() || !ReferenceEquals(shell.CurrentPage,this) || shell.Dialogs.Count > 0) return false;
        if (tools.TryHandleBack()) return true;
        if (IsBusy) return true;
        if (Crop is { } crop) { _ = crop.CancelAsync(); return true; }
        if (HasDraft(host.Controller.State)) { _ = CancelCurrentEditAsync(); return true; }
        if (host.Controller.State.IsComparingOriginal) { _ = RunAsync(token => host.Controller.SetCompareOriginalAsync(false, token), false); return true; }
        return tools.TryHandleBack();
    }
    public Task<bool> CanLeaveAsync() => Own(() => CanLeaveAsyncCore());
    private async Task<bool> CanLeaveAsyncCore()
    {
        if (disposed || !IsCurrent()) return true;
        if (IsBusy) return false;
        if (Crop is { } crop) { await crop.CancelAsync(); return false; }
        if (HasDraft(host.Controller.State)) { await CancelCurrentEditAsync(); return false; }
        if (host.Controller.State.IsComparingOriginal) { await RunAsync(token => host.Controller.SetCompareOriginalAsync(false, token), false); return false; }
        if (tools.TryHandleBack()) return false;
        Preview.CancelPress(); await host.Controller.CloseAsync(); return true;
    }
    private void StateChanged(WMWorkspaceState _)
    {
        if (disposed || Interlocked.Exchange(ref refreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref refreshQueued, 0); if (!disposed) Refresh(); });
    }
    private void ToolsChanged() { Resize(); StateChanged(host.Controller.State); }
    private void Refresh()
    {
        if (disposed) return;
        var state = host.Controller.State; var current = IsCurrent();
        if (!current)
        {
            CloseCrop(); Preview.Present(new WMWorkspaceState()); tools.Present(new WMWorkspaceState()); panel.Child = null; ClearThumbnails(); mediaScroll.IsVisible = false;
            panel.IsEnabled = actions.IsEnabled = false; back.IsEnabled = true; title.Text = "会话已切换"; subtitle.Text = "返回创作页继续"; return;
        }
        panel.IsEnabled = actions.IsEnabled = true;
        var transient = HasDraft(state); var locked = IsBusy || Crop is not null;
        var localEditor = tools.AppliedTemplateSession?.Editor;
        undo.IsEnabled = !locked && (transient ? localEditor is { IsTransactionActive: false, CanUndo: true } : state.CanUndo);
        redo.IsEnabled = !locked && (transient ? localEditor is { IsTransactionActive: false, CanRedo: true } : state.CanRedo);
        compare.IsEnabled = !locked && !transient && state.CurrentMedia is not null;
        export.IsEnabled = !acting && Crop is null && !transient && state.Media.Count > 0 && !tools.IsBusy && !state.MultiFrameTool.IsBusy && !state.CollageTool.IsBusy;
        apply.IsVisible = transient && !sidebar; cancel.IsVisible = transient; apply.IsEnabled = cancel.IsEnabled = !locked; back.IsEnabled = !IsBusy;
        StyleFilledAction(apply, "#FFC200", "#252525", "#ECEEF1", "#A3A9B2");
        StyleFilledAction(export, "#155FCF", "#FFFFFF", "#DFE8F5", "#9BB9DF");
        if (export.Parent is Border exportFrame) exportFrame.BoxShadow = export.IsEnabled
            ? new BoxShadows(new BoxShadow { OffsetY = 5, Blur = 14, Color = Color.Parse("#33155FCF") }) : new BoxShadows();
        title.Text = transient ? ModeLabel(state.Mode) + "草稿" : state.CurrentMedia?.DisplayName ?? "图片工作台";
        subtitle.Text = state.IsComparingOriginal ? "正在查看原图" : transient ? "预览中 · 尚未应用" : state.Activity switch
        { WMWorkspaceActivity.Previewing => "正在更新预览", WMWorkspaceActivity.Exporting => "正在导出", _ => $"{state.Media.Count} 张素材" };
        compare.Background = MobileVisuals.Brush(state.IsComparingOriginal ? "#E5EDFB" : "#F3F5F8");
        var compareLabel = state.IsComparingOriginal ? "返回编辑预览" : "查看原图";
        AutomationProperties.SetName(compare, compareLabel); ToolTip.SetTip(compare, compareLabel);
        TextElement.SetForeground((Control)compare.Content!, state.IsComparingOriginal ? MobileVisuals.Primary : MobileVisuals.Ink);
        // Category presenters disable their settings while keeping their own job's
        // cancel action available. Only a page-owned commit/crop locks the whole panel.
        Preview.Present(state, Crop is not null); tools.View.IsEnabled = !acting && Crop is null; tools.Present(state); RefreshMedia(state, locked);
        if (!string.IsNullOrWhiteSpace(state.ErrorMessage))
        {
            var key = $"{state.SessionGeneration}:{state.ErrorMessage}";
            if (lastMessage != key) { lastMessage = key; Notice(state.ErrorMessage, true); }
        }
        else lastMessage = null;
        Resize();
    }
    private void RefreshMedia(WMWorkspaceState state, bool locked)
    {
        mediaScroll.IsVisible = state.Media.Count > 1; mediaScroll.IsEnabled = !locked;
        var signature = string.Join('|', state.Media.Select(item => $"{item.Id}:{item.IsSelected}:{host.Controller.GetMediaPreviewUrl(item.Id)}")) + ":" + state.CurrentMediaId;
        if (signature == mediaSignature) return; mediaSignature = signature;
        media.Children.Clear();
        foreach (var item in state.Media)
        {
            var thumbnail = thumbnails.Get(item);
            var frame = new Grid { Width = 56, Height = 56 };
            Control content = thumbnail is not null ? new Image { Source = thumbnail, Stretch = Stretch.UniformToFill } : MobileVisuals.Icon("image", 21, MobileVisuals.Brush("#788496"));
            var view = MobileVisuals.Button("查看 " + item.DisplayName, new Border { Child = content, CornerRadius = new CornerRadius(7), ClipToBounds = true }); view.Classes.Add("color-action");
            view.Width = view.Height = view.MinHeight = 52; view.HorizontalAlignment = HorizontalAlignment.Left; view.VerticalAlignment = VerticalAlignment.Top; view.CornerRadius = new CornerRadius(9);
            view.Background = MobileVisuals.Brush("#242C38"); view.BorderThickness = new Thickness(2); view.BorderBrush = state.CurrentMediaId == item.Id ? MobileVisuals.Brush("#4D91F5") : Brushes.Transparent;
            view.Click += async (_, _) => await RunAsync(token => host.Controller.SelectMediaAsync(item.Id, token), false); frame.Children.Add(view);
            var mark = new Border { Child = MobileVisuals.Icon(item.IsSelected ? "check" : "plus", 14, Brushes.White), Width = 24, Height = 24, CornerRadius = new CornerRadius(999),
                BorderBrush = item.IsSelected ? MobileVisuals.Primary : MobileVisuals.Brush("#B8FFFFFF"), BorderThickness = new Thickness(1), Background = item.IsSelected ? MobileVisuals.Primary : MobileVisuals.Brush("#D110151E") };
            var check = MobileVisuals.Button((item.IsSelected ? "取消选择 " : "选择 ") + item.DisplayName, mark); check.Classes.Add("color-action");
            check.Width = check.Height = check.MinHeight = 32; check.CornerRadius = new CornerRadius(9); check.HorizontalAlignment = HorizontalAlignment.Right; check.VerticalAlignment = VerticalAlignment.Bottom; check.HorizontalContentAlignment = HorizontalAlignment.Center;
            check.Click += async (_, _) => await RunAsync(token => host.Controller.ToggleMediaSelectionAsync(item.Id, token), false); frame.Children.Add(check); media.Children.Add(frame);
        }
        thumbnails.Prune(state.Media);
    }
    public void ApplySafeArea(Thickness padding)
    {
        safeArea = new Thickness(Math.Max(0, padding.Left), Math.Clamp(padding.Top, 0, 59), Math.Max(0, padding.Right), Math.Clamp(padding.Bottom, 0, 34)); Resize();
        Crop?.ApplySafeArea(safeArea);
    }
    private void Resize()
    {
        if (disposed) return;
        var width = Bounds.Width; var height = Bounds.Height; var narrow = width <= 370;
        sidebar = width >= 1024 || width >= 720 && height >= 561;
        toolbar.Height = 44 + safeArea.Top; toolbar.Padding = new Thickness(Math.Max(narrow ? 4 : 6, safeArea.Left), safeArea.Top, Math.Max(narrow ? 4 : 6, safeArea.Right), 0);
        titleBox.IsVisible = !narrow; titleBox.MaxWidth = width > height && height <= 560 && width < 1024 ? 180 : Math.Min(width * .30, 128);
        actions.Spacing = narrow ? 2 : 4; foreach (var button in new[] { undo, redo }) button.Width = narrow ? 29 : 30;
        apply.IsVisible = HasDraft(host.Controller.State) && !sidebar;
        ((StackPanel)apply.Content!).Children.OfType<TextBlock>().Single().IsVisible = !narrow;
        ((StackPanel)apply.Content!).Spacing = 3; apply.Padding = new Thickness(narrow ? 7 : 8, 0); cancel.Padding = new Thickness(narrow ? 3 : 5, 0);
        export.MinWidth = narrow ? 50 : 54; export.Padding = new Thickness(narrow ? 7 : 8, 0); mediaScroll.Margin = new Thickness(0, 0, 0, sidebar ? 0 : 1);
        media.Margin = new Thickness(12 + safeArea.Left, 8, 12 + safeArea.Right, 8);
        tools.SetLayout(sidebar, safeArea);
        if (sidebar)
        {
            root.ColumnDefinitions = new ColumnDefinitions(width >= 1024 ? "*,360" : "*,320"); root.RowDefinitions = new RowDefinitions("Auto,*");
            Grid.SetColumnSpan(toolbar, 2); Grid.SetColumn(panel, 1); Grid.SetRow(panel, 1); panel.Height = double.NaN;
            panel.CornerRadius = new CornerRadius(0); panel.BorderBrush = MobileVisuals.Divider; panel.BorderThickness = new Thickness(1, 0, 0, 0);
        }
        else
        {
            var landscape = width > height && height <= 560 && width < 1024;
            root.ColumnDefinitions = new ColumnDefinitions("*"); root.RowDefinitions = new RowDefinitions("Auto,*,Auto");
            Grid.SetColumnSpan(toolbar, 1); Grid.SetColumn(panel, 0); Grid.SetRow(panel, 2); panel.CornerRadius = landscape ? new CornerRadius(14, 14, 0, 0) : new CornerRadius(18, 18, 0, 0); panel.BorderThickness = new Thickness(0);
            var space = tools.Presentation.Space;
            panel.Height = (landscape ? space switch { WMMobileEditorSpace.Small => 196, WMMobileEditorSpace.Large => Math.Max(0, height - toolbar.Height - 12), _ => 264 }
                : space switch { WMMobileEditorSpace.Small => Math.Min(232, height * .30), WMMobileEditorSpace.Large => Math.Min(480, height * .62), _ => Math.Min(340, height * .44) })
                + (landscape && space == WMMobileEditorSpace.Large ? 0 : safeArea.Bottom);
        }
        Export.Resize(Bounds.Size);
    }
    private static string ModeLabel(WMWorkspaceMode mode) => mode switch
    { WMWorkspaceMode.ColorGrade => "调色", WMWorkspaceMode.MultiFrame => "多帧", WMWorkspaceMode.Collage => "拼图", WMWorkspaceMode.Crop => "裁切", _ => "模板" };
    private static void StyleFilledAction(Button button, string background, string ink, string disabledBackground, string disabledInk)
    {
        button.Background = MobileVisuals.Brush(button.IsEnabled ? background : disabledBackground);
        var foreground = MobileVisuals.Brush(button.IsEnabled ? ink : disabledInk);
        foreach (var child in ((StackPanel)button.Content!).Children) TextElement.SetForeground(child, foreground);
        if (button.IsEnabled) button.ClearValue(OpacityProperty); else button.Opacity = 1;
    }
    private void ClearThumbnails()
    {
        media.Children.Clear(); thumbnails.Clear(); mediaSignature = null;
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true; host.Controller.Changed -= StateChanged; backRegistration?.Dispose(); lifetime.Cancel();
        tools.PresentationChanged -= ToolsChanged; tools.CropRequested -= RequestCrop; tools.TemplateDesignerRequested -= RequestTemplateDesigner; tools.Notice -= Notice; Export.Notice -= Notice; Export.Dispose(); CloseCrop();
        Preview.Notice -= Notice; Preview.Dispose(); panel.Child = null; tools.Dispose(); ClearThumbnails();
        thumbnails.Notice -= Notice; thumbnails.Dispose(); Content = null;
        PendingDisposal = DrainAsync();
        async Task DrainAsync() { await Task.WhenAll(operations.DrainAsync(), releases.DrainAsync(), Export.PendingDisposal, tools.PendingDisposal); lifetime.Dispose(); }
    }
}
