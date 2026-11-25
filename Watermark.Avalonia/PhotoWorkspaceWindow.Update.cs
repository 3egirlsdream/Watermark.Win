using Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private bool startupUpdateStarted;

    internal async Task CheckStartupUpdateAsync(DateTime localDate)
    {
        var updates = application.Updates;
        if (startupUpdateStarted || closing || closed || !IsVisible || localDate.DayOfYear % 3 != 0
            || updates.State is { HasChecked: true } or { IsChecking: true } or { IsDownloading: true }) return;
        startupUpdateStarted = true;

        try
        {
            var state = await updates.CheckAsync();
            if (closing || closed || !IsVisible) return;
            if (state.HasError)
            {
                await RecordStartupUpdateFailureAsync(state.Message ?? "更新服务暂时不可用。");
                return;
            }
            if (!ReferenceEquals(state, updates.State) || !state.UpdateAvailable
                || state.AvailableVersion is not { Length: > 0 } version || StartupUpdateIsObstructed()) return;

            var prompt = new DesktopStartupUpdateWindow(version, state.ReleaseNotes ?? "");
            void RestorePrompt(object? sender, EventArgs args)
            {
                if (prompt.IsVisible && prompt.WindowState == WindowState.Minimized)
                {
                    prompt.WindowState = WindowState.Normal;
                    prompt.Activate();
                }
            }

            Activated += RestorePrompt;
            try
            {
                if (await prompt.ShowDialog<bool>(this) && !closing && !closed)
                    await ShowPreferencesAsync();
            }
            finally { Activated -= RestorePrompt; }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!closed && !closing) await RecordStartupUpdateFailureAsync(ex.Message);
        }
    }

    private bool StartupUpdateIsObstructed() => recovering || editingApplied || OwnedWindows.Any(window => window.IsVisible)
        || confirmationDialog is { IsOpen: true } || designerDialog is { IsOpen: true }
        || accountDialog is { IsOpen: true } || membershipDialog is { IsOpen: true }
        || templateUploadDialog is { IsOpen: true } || commonImageDialog is { IsOpen: true }
        || newTemplateDialog is { IsOpen: true } || posterAssignmentDialog is { IsOpen: true };

    private async Task RecordStartupUpdateFailureAsync(string message)
    {
        try
        {
            await host.Traces.RecordLogAsync(new WMDiagnosticLogEvent(DateTime.UtcNow, WMDiagnosticLogLevel.Warning,
                "Application.WindowsUpdate", "windows-auto-update-check-failed", message));
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceWarning("Failed to record the Windows update check: {0}", exception.Message);
        }
    }
}
