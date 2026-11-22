using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>Owns the export drawer's controller subscriptions, jobs and completion choice in a mobile workspace.</summary>
public sealed class MobileExportSession : IMobileAsyncPage
{
    private readonly MobileTaskGroup operations = new();
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    private Task<T> Own<T>(Func<Task<T>> work) => operations.Run(work);
    private readonly WMNativeWorkspaceHost host;
    private readonly MobileOverlayHost dialogs;
    private readonly Func<Task> completedExit;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? exportCancellation;
    private MobileDialog<bool>? drawer, completion;
    private string? sessionId;
    private long generation;
    private bool running, disposed;
    private int refreshQueued;
    private Task<bool>? operation;
    public MobileExportControls Controls { get; }
    public bool IsOpen => drawer is not null;
    public bool IsBusy => running;
    public Task PendingOperation => operation ?? Task.CompletedTask;
    public event Action<string, bool>? Notice;

    public MobileExportSession(WMNativeWorkspaceHost host, MobileOverlayHost dialogs, Func<Task> completedExit,
        IWMHapticFeedback? haptic = null, IWMSystemBackDispatcher? systemBack = null)
    {
        this.host = host; this.dialogs = dialogs; this.completedExit = completedExit;
        Controls = new MobileExportControls(haptic, systemBack);
        Controls.DraftChanged += OnDraftChanged; Controls.RunOrCancelRequested += OnRun;
        Controls.RetryRequested += OnRetry; Controls.CloseRequested += Close;
        host.Controller.Changed += StateChanged;
    }
    public Task<bool> ShowAsync(Size viewport) => Own(() => ShowAsyncCore(viewport));
    private async Task<bool> ShowAsyncCore(Size viewport)
    {
        if (disposed || drawer is not null || running || completion is not null) return false;
        var state = host.Controller.State;
        if (state.SessionId is null || state.Media.Count == 0) { Notice?.Invoke("请先导入照片。", false); return false; }
        if (state.HasTransientEdits) { Notice?.Invoke("请先应用或取消当前编辑。", false); return false; }
        if (state.MultiFrameTool.IsBusy || state.CollageTool.IsBusy) { Notice?.Invoke("请等待当前任务完成或先取消任务。", false); return false; }
        sessionId = state.SessionId; generation = state.SessionGeneration;
        Resize(viewport); Refresh();
        var wide = viewport.Width >= 720;
        var dialog = dialogs.Show<bool>(Controls, !wide, () => disposed || !IsCurrent() || !running && !host.Controller.State.ExportTool.IsBusy,
            Appearance(wide));
        drawer = dialog;
        try { return await dialog.Result; }
        finally { if (ReferenceEquals(drawer, dialog)) drawer = null; }
    }
    public void Resize(Size viewport)
    {
        if (disposed) return;
        var wide = viewport.Width >= 720;
        Controls.Width = wide ? 520 : double.NaN;
        Controls.MaxHeight = Math.Max(0, Math.Min(viewport.Height * .86, wide ? 720 : double.PositiveInfinity) - (wide ? 0 : dialogs.BottomSafeArea));
        drawer?.UpdatePresentation(!wide, Appearance(wide));
    }
    private static MobileOverlayAppearance Appearance(bool wide) => new(wide ? new CornerRadius(16) : new CornerRadius(26, 26, 0, 0), MobileVisuals.Brush("#F6F8FB"), 520);
    private bool IsCurrent() => host.Controller.State.SessionId == sessionId && host.Controller.State.SessionGeneration == generation;
    private async void OnDraftChanged(WMExportDraft draft)
    {
        if (disposed || running || !IsCurrent()) return;
        try { await host.Controller.UpdateExportDraftAsync(draft, lifetime.Token); if (!disposed && IsCurrent()) Refresh(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!disposed && IsCurrent()) Notice?.Invoke(ex.Message, true); }
    }
    private async void OnRun() => await RunOrCancelAsync();
    private async void OnRetry() => await RunOrCancelAsync(true);
    private void Close() { if (!disposed && !running) drawer?.Close(false); }
    public Task<bool> RunOrCancelAsync(bool retry = false)
    {
        if (disposed || !IsCurrent()) return Task.FromResult(false);
        if (running || host.Controller.State.ExportTool.IsBusy) return CancelAsync();
        operation = RunAsync(retry); return operation;
    }
    private async Task<bool> CancelAsync()
    {
        try { exportCancellation?.Cancel(); if (host.Controller.State.ExportTool.IsBusy) await host.Controller.CancelActiveJobAsync(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!disposed && IsCurrent()) Notice?.Invoke(ex.Message, true); }
        return false;
    }
    private Task<bool> RunAsync(bool retry) => Own(() => RunAsyncCore(retry));
    private async Task<bool> RunAsyncCore(bool retry)
    {
        var state = host.Controller.State;
        if (state.HasTransientEdits || state.ExportTool.IsBusy || state.MultiFrameTool.IsBusy || state.CollageTool.IsBusy
            || (retry ? state.ExportTool.FailedMediaIds.Count == 0 : state.Media.All(item => !item.IsSelected))) return false;
        running = true; exportCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = exportCancellation.Token; Refresh(); var succeeded = false;
        try
        {
            if (retry) await host.Controller.RetryFailedExportAsync(token);
            else await host.Controller.StartExportAsync(cancellationToken: token);
            if (disposed || !IsCurrent() || token.IsCancellationRequested) return false;
            state = host.Controller.State;
            succeeded = state.ExportTool.Results.Count > 0 && state.ExportTool.Results.All(item => item.Status == WMExportItemStatus.Succeeded);
            if (state.ErrorMessage is { Length: > 0 } error) Notice?.Invoke(error, true);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!disposed && IsCurrent()) Notice?.Invoke(ex.Message, true); }
        finally
        {
            running = false; exportCancellation.Dispose(); exportCancellation = null;
            if (!disposed && IsCurrent()) Refresh();
        }
        if (!succeeded || disposed || !IsCurrent()) return false;
        drawer?.Close(false);
        await ShowCompletionAsync(); return true;
    }
    private async Task ShowCompletionAsync()
    {
        if (disposed || !IsCurrent()) return;
        var panel = new StackPanel { Spacing = 14, Margin = new Thickness(24) };
        panel.Children.Add(MobileVisuals.Icon("check", 32, MobileVisuals.Primary));
        var title = MobileVisuals.Text("导出完成", 18, weight: FontWeight.Bold); title.HorizontalAlignment = HorizontalAlignment.Center; panel.Children.Add(title);
        var text = MobileVisuals.Text("照片已保存。你可以继续编辑，或完成任务并清理本次临时会话。", 13, MobileVisuals.Muted); text.TextWrapping = TextWrapping.Wrap; panel.Children.Add(text);
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 10 };
        var keep = MobileVisuals.Button("继续编辑", MobileVisuals.Text("继续编辑", 13, weight: FontWeight.Bold));
        var finish = MobileVisuals.Button("完成并退出", MobileVisuals.Text("完成并退出", 13, Brushes.White, FontWeight.Bold));
        foreach (var button in new[] { keep, finish }) { button.Classes.Add("color-action"); button.CornerRadius = new CornerRadius(10); button.HorizontalContentAlignment = HorizontalAlignment.Center; }
        keep.Background = MobileVisuals.Brush("#EEF1F5"); finish.Background = MobileVisuals.Primary;
        actions.Children.Add(keep); Grid.SetColumn(finish, 1); actions.Children.Add(finish); panel.Children.Add(actions);
        var dialog = dialogs.Show<bool>(panel, false); completion = dialog;
        keep.Click += (_, _) => dialog.Close(false); finish.Click += (_, _) => dialog.Close(true);
        try
        {
            if (await dialog.Result && !disposed && IsCurrent())
            {
                await host.Controller.DiscardAsync();
                if (!disposed) await completedExit();
            }
        }
        catch (Exception ex) { if (!disposed) Notice?.Invoke(ex.Message, true); }
        finally { if (ReferenceEquals(completion, dialog)) completion = null; }
    }
    private void StateChanged(WMWorkspaceState _)
    {
        if (disposed || drawer is null && completion is null && !running || Interlocked.Exchange(ref refreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref refreshQueued, 0); if (!disposed) { if (IsCurrent()) Refresh(); else { completion?.Close(false); drawer?.Close(false); } } });
    }
    private void Refresh()
    {
        if (disposed) return;
        var state = host.Controller.State;
        if (running && !state.ExportTool.IsBusy) state = state with { ExportTool = state.ExportTool with { IsBusy = true } };
        Controls.Present(state, host.Capabilities.Probe(WMImagingFeature.Png16).IsAvailable, host.Capabilities.Probe(WMImagingFeature.Tiff16).IsAvailable);
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true; host.Controller.Changed -= StateChanged; lifetime.Cancel(); exportCancellation?.Cancel();
        completion?.Close(false); drawer?.Close(false); completion = drawer = null;
        Controls.DraftChanged -= OnDraftChanged; Controls.RunOrCancelRequested -= OnRun; Controls.RetryRequested -= OnRetry; Controls.CloseRequested -= Close;
        Controls.Dispose();
        PendingDisposal = DrainAsync();
        async Task DrainAsync() { await operations.DrainAsync(); lifetime.Dispose(); }
    }
}
