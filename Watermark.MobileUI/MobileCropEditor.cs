using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

public enum MobileCropOutcome { Applied, Canceled }

/// <summary>A mobile workspace crop surface over the canonical controller, source URL and export transform.</summary>
public sealed class MobileCropEditor : UserControl, IMobileNavigationGuard, IMobileSafeAreaAware, IMobileAsyncPage
{
    private readonly MobileTaskGroup operations = new();
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    private Task<T> Own<T>(Func<Task<T>> work) => operations.Run(work);
    private readonly WMNativeWorkspaceHost host;
    private readonly Func<MobileCropOutcome, Task> finished;
    private readonly IWMHapticFeedback? haptic;
    private readonly Grid root = new() { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Background = MobileVisuals.Brush("#10151E") };
    private readonly Border toolbar;
    private readonly Border toolPanel;
    private readonly TextBlock empty = MobileVisuals.Text("正在准备裁切…", 12, MobileVisuals.Muted);
    private readonly Button cancel, reset, apply;
    private readonly CancellationTokenSource lifetime = new();
    private string? sessionId, mediaId, sourceUrl;
    private long generation;
    private Thickness safeArea;
    private bool started, completed, disposed;
    private int refreshQueued;
    public CropCanvas Canvas { get; } = new();
    public MobileCropControls Tools { get; }
    public bool IsBusy { get; private set; }
    public bool IsActive => !disposed && started && !completed && IsSameSource() && host.Controller.State.TransientEditMode == WMWorkspaceMode.Crop;
    public event Action<string, bool>? Notice;

    public MobileCropEditor(WMNativeWorkspaceHost host, Func<MobileCropOutcome, Task> finished,
        IWMHapticFeedback? haptic = null, IWMSystemBackDispatcher? systemBack = null)
    {
        this.host = host; this.finished = finished; this.haptic = haptic;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        var commands = new Grid { ColumnDefinitions = new ColumnDefinitions("44,*,44,74"), Height = 43 };
        cancel = Button("取消裁切", MobileVisuals.Icon("caret-left", 30), 44, 40); commands.Children.Add(cancel);
        var title = MobileVisuals.Text("裁切", 16, weight: FontWeight.Bold); title.HorizontalAlignment = HorizontalAlignment.Center; title.IsHitTestVisible = false;
        Grid.SetColumnSpan(title, 4); commands.Children.Add(title);
        reset = Button("重置裁切", MobileVisuals.Icon("arrow-counter-clockwise", 25), 44, 40); Grid.SetColumn(reset, 2); commands.Children.Add(reset);
        var applyText = MobileVisuals.Text("应用", 11.52, MobileVisuals.Brush("#1C222C"), FontWeight.Bold);
        apply = Button("应用裁切", applyText, 64, 34); apply.Background = MobileVisuals.Brush("#FFD400"); apply.CornerRadius = new CornerRadius(999); apply.Margin = new Thickness(0, 0, 4, 0);
        Grid.SetColumn(apply, 3); commands.Children.Add(apply);
        toolbar = new Border { Child = commands, Background = MobileVisuals.Brush("#FAFFFFFF"), BorderBrush = MobileVisuals.Brush("#171E293B"), BorderThickness = new Thickness(0, 0, 0, 1) };
        root.Children.Add(toolbar);
        var stage = new Grid { ClipToBounds = true }; stage.Children.Add(Canvas); empty.HorizontalAlignment = HorizontalAlignment.Center; stage.Children.Add(empty);
        Grid.SetRow(stage, 1); root.Children.Add(stage);
        Tools = new MobileCropControls(haptic, systemBack); Tools.LayoutChanged += Resize;
        toolPanel = new Border { Child = Tools, Background = MobileVisuals.Brush("#0A1018") }; Grid.SetRow(toolPanel, 2); root.Children.Add(toolPanel);
        Content = root;
        Canvas.SettingsChanged += UpdateDraft; Tools.SettingsChanged += UpdateDraft;
        Canvas.ApplyRequested += OnApply; Canvas.CancelRequested += OnCancel;
        cancel.Click += async (_, _) => await CancelAsync(); apply.Click += async (_, _) => await ApplyAsync();
        reset.Click += (_, _) => { if (IsActive && !IsBusy) { haptic?.Perform(); UpdateDraft(WMCropSettings.Identity); } };
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { OnCancel(); e.Handled = true; } };
        SizeChanged += (_, _) => Resize(); host.Controller.Changed += StateChanged;
        Resize(); Refresh();
    }
    private static Button Button(string name, Control content, double width, double height)
    {
        var button = MobileVisuals.Button(name, content); button.Classes.Add("color-action");
        button.Width = width; button.Height = button.MinHeight = height; button.HorizontalAlignment = HorizontalAlignment.Center;
        button.HorizontalContentAlignment = HorizontalAlignment.Center; button.CornerRadius = new CornerRadius(9); return button;
    }
    public Task<bool> BeginAsync() => Own(() => BeginAsyncCore());
    private async Task<bool> BeginAsyncCore()
    {
        if (disposed || started || IsBusy) return false;
        var state = host.Controller.State;
        if (state.CurrentMedia is not { } media || state.SessionId is null) { Notice?.Invoke("当前没有可裁切的图片。", true); return false; }
        if (state.HasTransientEdits && state.TransientEditMode != WMWorkspaceMode.Crop) { Notice?.Invoke("请先应用或取消当前编辑。", true); return false; }
        if (host.Controller.GetMediaPreviewUrl(media.Id) is null) { Notice?.Invoke("图片预览尚未准备完成。", true); return false; }
        sessionId = state.SessionId; generation = state.SessionGeneration; mediaId = media.Id;
        IsBusy = true; Refresh(); var token = lifetime.Token;
        try
        {
            await host.Controller.BeginCropEditAsync(token);
            if (disposed || !IsSameSource()) return false;
            started = true; Canvas.FitView(); Refresh(); return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception ex) { if (!disposed) Notice?.Invoke(ex.Message, true); return false; }
        finally { IsBusy = false; if (!disposed) Refresh(); }
    }
    private bool IsSameSource()
    {
        var state = host.Controller.State;
        return state.SessionId == sessionId && state.SessionGeneration == generation && state.CurrentMediaId == mediaId;
    }
    private void UpdateDraft(WMCropSettings settings)
    {
        if (!IsActive || IsBusy) return;
        // This command updates memory only; dragging does not enqueue a render or an encode.
        _ = host.Controller.UpdateCropDraftAsync(settings, lifetime.Token); Refresh();
    }
    private async void OnApply() => await ApplyAsync();
    private async void OnCancel() => await CancelAsync();
    public Task<bool> ApplyAsync() => CompleteAsync(true, true);
    public Task<bool> CancelAsync() => Own(() => CancelAsyncCore());
    private async Task<bool> CancelAsyncCore()
    {
        if (disposed || completed || IsBusy) return false;
        if (IsActive) return await CompleteAsync(false, true);
        completed = true;
        try { await finished(MobileCropOutcome.Canceled); return true; }
        catch (Exception ex) { if (!disposed) Notice?.Invoke(ex.Message, true); return false; }
    }
    private Task<bool> CompleteAsync(bool commit, bool notify) => Own(() => CompleteAsyncCore(commit, notify));
    private async Task<bool> CompleteAsyncCore(bool commit, bool notify)
    {
        if (!IsActive || IsBusy) return false;
        IsBusy = true; Refresh(); var token = lifetime.Token;
        try
        {
            if (commit) await host.Controller.CommitCropDraftAsync(token);
            else { await host.Controller.DiscardTransientEditsAsync(token); haptic?.Perform(); }
            if (disposed || !IsSameSource()) return false;
            if (host.Controller.State.ErrorMessage is { Length: > 0 } error) { Notice?.Invoke(error, true); return false; }
            completed = true;
            if (notify) await finished(commit ? MobileCropOutcome.Applied : MobileCropOutcome.Canceled);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception ex) { if (!disposed) Notice?.Invoke(ex.Message, true); return false; }
        finally { IsBusy = false; if (!disposed) Refresh(); }
    }
    public Task<bool> CanLeaveAsync() => Own(() => CanLeaveAsyncCore());
    private async Task<bool> CanLeaveAsyncCore()
    {
        if (disposed || completed) return true;
        if (IsBusy) return false;
        if (!started || !IsSameSource()) return true;
        return !IsActive || await CompleteAsync(false, false);
    }
    private void StateChanged(WMWorkspaceState _) => QueueRefresh();
    private void QueueRefresh()
    {
        if (Interlocked.Exchange(ref refreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref refreshQueued, 0); if (!disposed) Refresh(); });
    }
    private void Refresh()
    {
        if (disposed) return;
        var state = host.Controller.State; var active = IsActive;
        Canvas.IsEnabled = Tools.IsEnabled = reset.IsEnabled = apply.IsEnabled = active && !IsBusy;
        cancel.IsEnabled = !completed && !IsBusy;
        if (active && state.CurrentMedia is { } media)
        {
            var url = host.Controller.GetMediaPreviewUrl(media.Id);
            if (sourceUrl != url)
            {
                using var stream = url is null ? null : host.Surfaces.OpenRead(url);
                Canvas.SetSource(url, stream, media.Artifact.Width, media.Artifact.Height); sourceUrl = url;
            }
            Canvas.SetSettings(state.CropTool.Draft); Tools.Present(state.CropTool.Draft, media.Artifact.Width, media.Artifact.Height);
        }
        Canvas.IsVisible = active; empty.IsVisible = !active;
        empty.Text = IsBusy ? "正在应用裁切…" : started && !completed ? "当前图片已切换" : "正在准备裁切…";
        AutomationProperties.SetHelpText(apply, IsBusy ? "正在应用" : "应用当前裁切并返回工作台");
    }
    public void ApplySafeArea(Thickness padding)
    {
        safeArea = new Thickness(Math.Max(0, padding.Left), Math.Clamp(padding.Top, 0, 59), Math.Max(0, padding.Right), Math.Clamp(padding.Bottom, 0, 34)); Resize();
    }
    private void Resize()
    {
        if (disposed) return;
        var sidebar = Bounds.Width >= 1024 || Bounds.Width >= 720 && Bounds.Height >= 561;
        toolbar.Height = 44 + safeArea.Top;
        toolbar.Padding = new Thickness(Math.Max(6, safeArea.Left), safeArea.Top, Math.Max(6, safeArea.Right), 0);
        if (sidebar)
        {
            root.ColumnDefinitions = new ColumnDefinitions("*,320"); root.RowDefinitions = new RowDefinitions("Auto,*");
            Grid.SetColumnSpan(toolbar, 2); Grid.SetColumn(toolPanel, 1); Grid.SetRow(toolPanel, 1);
            toolPanel.Height = double.NaN; toolPanel.Background = Brushes.White;
            toolPanel.Padding = new Thickness(14, 18, Math.Max(14, safeArea.Right), safeArea.Bottom);
            Tools.SetLayout(Bounds.Width >= 768, 0);
        }
        else
        {
            root.ColumnDefinitions = new ColumnDefinitions("*"); root.RowDefinitions = new RowDefinitions("Auto,*,Auto");
            Grid.SetColumnSpan(toolbar, 1); Grid.SetColumn(toolPanel, 0); Grid.SetRow(toolPanel, 2);
            toolPanel.Background = MobileVisuals.Brush("#0A1018"); toolPanel.Padding = new Thickness(safeArea.Left, 0, safeArea.Right, 0);
            toolPanel.Height = Math.Clamp(Bounds.Height * .22, 168, 184) + (Tools.IsStraightenOpen ? 44 : 0) + safeArea.Bottom;
            Tools.SetLayout(false, safeArea.Bottom);
        }
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true; host.Controller.Changed -= StateChanged; lifetime.Cancel();
        Canvas.SettingsChanged -= UpdateDraft; Canvas.ApplyRequested -= OnApply; Canvas.CancelRequested -= OnCancel;
        Tools.SettingsChanged -= UpdateDraft; Tools.LayoutChanged -= Resize; Canvas.Dispose(); Tools.Dispose(); Content = null;
        PendingDisposal = DrainAsync();
        async Task DrainAsync() { await operations.DrainAsync(); lifetime.Dispose(); }
    }
}
