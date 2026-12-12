using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    internal static readonly TimeSpan StartupUpdateDelay = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan PeriodicUpdateCheckInterval = TimeSpan.FromHours(8);

    private bool startupUpdateStarted;
    private bool periodicUpdateStarted;
    private CancellationTokenSource? periodicUpdateCts;
    private Border updateAvailableFrame = null!;
    private Button updateAvailableButton = null!;
    private TextBlock updateAvailableLabel = null!;

    private Control CreateUpdateAvailableControl()
    {
        var icon = new PhosphorIcon("download-simple")
        {
            Width = 14,
            Height = 14,
            VerticalAlignment = VerticalAlignment.Center
        };
        TextElement.SetForeground(icon, Brushes.White);

        updateAvailableLabel = new TextBlock
        {
            Text = "有新版本",
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center
        };

        var indicatorDot = new Border
        {
            Width = 6,
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Background = StudioTheme.Brush("#DCFCE7"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(1, 0, 0, 0),
            IsHitTestVisible = false
        };

        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { icon, updateAvailableLabel, indicatorDot }
        };

        updateAvailableButton = new Button
        {
            Content = content,
            Classes = { "update-available", "compact" },
            Height = 28,
            MinHeight = 28,
            Padding = new Thickness(10, 0),
            CornerRadius = new CornerRadius(14),
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(updateAvailableButton, "desktop-titlebar-update");
        AutomationProperties.SetName(updateAvailableButton, "有新版本");
        updateAvailableButton.Click += async (_, _) => await RunAsync(ShowUpdateSettingsAsync);

        updateAvailableFrame = new Border
        {
            Child = updateAvailableButton,
            CornerRadius = new CornerRadius(14),
            Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
            Classes = { "workspace-toolbar-export" }
        };
        updateAvailableFrame[!Border.BoxShadowProperty] = updateAvailableFrame.GetResourceObservable("UpdateActionShadow").ToBinding();
        return updateAvailableFrame;
    }

    private void OnUpdateStateChanged()
    {
        if (closed || closing) return;
        if (Dispatcher.UIThread.CheckAccess()) SyncUpdateIndicator();
        else Dispatcher.UIThread.Post(SyncUpdateIndicator);
    }

    private void SyncUpdateIndicator()
    {
        if (closed || closing || updateAvailableFrame is null) return;
        var state = application.Updates.State;
        var visible = state.UpdateAvailable || state.IsDownloading;
        updateAvailableFrame.IsVisible = visible;
        if (!visible) return;

        var label = state.IsDownloading
            ? (state.DownloadProgress > 0 ? $"更新中 {state.DownloadProgress}%" : "下载更新中…")
            : "有新版本";
        updateAvailableLabel.Text = label;

        var tip = state.IsDownloading
            ? (state.Message ?? "正在下载新版本，点击查看进度")
            : state.AvailableVersion is { Length: > 0 } version
                ? $"发现新版本 {version}，点击前往更新"
                : "发现新版本，点击前往更新";
        ToolTip.SetTip(updateAvailableButton, tip);
        AutomationProperties.SetName(updateAvailableButton, label);
        AutomationProperties.SetHelpText(updateAvailableButton, tip);
    }

    internal async Task CheckStartupUpdateAsync(TimeSpan? delay = null, TimeSpan? periodicInterval = null)
    {
        var updates = application.Updates;
        if (startupUpdateStarted || closing || closed || !IsVisible) return;
        startupUpdateStarted = true;

        using var lifetime = new CancellationTokenSource();
        void CancelOnClose(object? sender, EventArgs args) => lifetime.Cancel();
        Closed += CancelOnClose;
        try
        {
            await Task.Delay(delay ?? StartupUpdateDelay, lifetime.Token);
            if (closing || closed || !IsVisible) return;
            if (updates.State is not ({ HasChecked: true } or { IsChecking: true } or { IsDownloading: true }))
            {
                var state = await updates.CheckAsync(lifetime.Token).WaitAsync(lifetime.Token);
                if (closing || closed || !IsVisible) return;
                if (state.HasError)
                {
                    await RecordUpdateCheckFailureAsync("startup-update-check-failed", state.Message ?? "更新服务暂时不可用。");
                }
                else if (ReferenceEquals(state, updates.State) && state.UpdateAvailable
                    && state.AvailableVersion is { Length: > 0 } version)
                {
                    toast.Show($"发现新版本 {version}", false, "查看更新",
                        () => _ = RunAsync(ShowUpdateSettingsAsync), dismissible: true, duration: TimeSpan.FromSeconds(15), clickBody: true);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!closed && !closing) await RecordUpdateCheckFailureAsync("startup-update-check-failed", ex.Message);
        }
        finally
        {
            Closed -= CancelOnClose;
            if (!closing && !closed && IsVisible)
                StartPeriodicUpdateCheck(periodicInterval ?? PeriodicUpdateCheckInterval);
        }
    }

    internal void StartPeriodicUpdateCheck(TimeSpan? interval = null)
    {
        if (periodicUpdateStarted || closing || closed || !IsVisible) return;
        var period = interval ?? PeriodicUpdateCheckInterval;
        if (period <= TimeSpan.Zero) return;
        periodicUpdateStarted = true;

        var cts = new CancellationTokenSource();
        periodicUpdateCts = cts;
        void CancelOnClose(object? sender, EventArgs args) => cts.Cancel();
        Closed += CancelOnClose;
        _ = RunPeriodicUpdateCheckLoopAsync(period, cts, CancelOnClose);
    }

    private async Task RunPeriodicUpdateCheckLoopAsync(TimeSpan period, CancellationTokenSource cts, EventHandler cancelOnClose)
    {
        var updates = application.Updates;
        try
        {
            using var timer = new PeriodicTimer(period);
            while (await timer.WaitForNextTickAsync(cts.Token))
            {
                if (closing || closed || !IsVisible) break;
                if (updates.State is { IsChecking: true } or { IsDownloading: true }) continue;

                try
                {
                    var state = await updates.CheckAsync(cts.Token).WaitAsync(cts.Token);
                    if (closing || closed || !IsVisible) break;
                    if (state.HasError)
                        await RecordUpdateCheckFailureAsync("periodic-update-check-failed", state.Message ?? "更新服务暂时不可用。");
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (!closed && !closing)
                        await RecordUpdateCheckFailureAsync("periodic-update-check-failed", ex.Message);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            Closed -= cancelOnClose;
            Interlocked.CompareExchange(ref periodicUpdateCts, null, cts);
            cts.Dispose();
        }
    }

    private void StopPeriodicUpdateCheck()
    {
        var cts = Interlocked.Exchange(ref periodicUpdateCts, null);
        if (cts is null) return;
        try { cts.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private async Task RecordUpdateCheckFailureAsync(string eventName, string message)
    {
        try
        {
            await host.Traces.RecordLogAsync(new WMDiagnosticLogEvent(DateTime.UtcNow, WMDiagnosticLogLevel.Warning,
                "Application.Update", eventName, message));
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceWarning("Failed to record the update check: {0}", exception.Message);
        }
    }
}
