using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private static readonly TimeSpan StartupUpdateDelay = TimeSpan.FromSeconds(10);
    private bool startupUpdateStarted;

    internal async Task CheckStartupUpdateAsync(TimeSpan? delay = null)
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
            if (closing || closed || !IsVisible
                || updates.State is { HasChecked: true } or { IsChecking: true } or { IsDownloading: true }) return;

            var state = await updates.CheckAsync(lifetime.Token).WaitAsync(lifetime.Token);
            if (closing || closed || !IsVisible) return;
            if (state.HasError)
            {
                await RecordStartupUpdateFailureAsync(state.Message ?? "更新服务暂时不可用。");
                return;
            }
            if (!ReferenceEquals(state, updates.State) || !state.UpdateAvailable
                || state.AvailableVersion is not { Length: > 0 } version) return;

            toast.Show($"发现新版本 {version}", false, "查看更新",
                () => _ = RunAsync(ShowUpdateSettingsAsync), dismissible: true, duration: TimeSpan.FromSeconds(15), clickBody: true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!closed && !closing) await RecordStartupUpdateFailureAsync(ex.Message);
        }
        finally { Closed -= CancelOnClose; }
    }

    private async Task RecordStartupUpdateFailureAsync(string message)
    {
        try
        {
            await host.Traces.RecordLogAsync(new WMDiagnosticLogEvent(DateTime.UtcNow, WMDiagnosticLogLevel.Warning,
                "Application.Update", "startup-update-check-failed", message));
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceWarning("Failed to record the startup update check: {0}", exception.Message);
        }
    }
}
