using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private CancellationTokenSource? startupWorkspaceLoad;

    private async Task InitializeWorkbenchAsync(bool loadInstalledSettings, bool resumeRecent)
    {
        if (startupWorkspaceLoad is not null || initialized) return;
        using var startup = new CancellationTokenSource();
        startupWorkspaceLoad = startup;
        var token = startup.Token;
        try
        {
            if (loadInstalledSettings)
            {
                try { await application.Settings.LoadAsync(token); }
                catch (Exception ex)
                {
                    token.ThrowIfCancellationRequested();
                    ShowToast($"读取设置失败：{ex.Message}", true);
                }
            }
            token.ThrowIfCancellationRequested();
            var restored = false;
            if (resumeRecent)
            {
                // Keep the original desktop's five-candidate order. Template
                // design drafts have their own opening and recovery flow.
                var recent = await host.Sessions.ListRecentAsync(5, token);
                var candidate = recent.FirstOrDefault(session => session.Mode != WMWorkspaceMode.TemplateDesign);
                if (candidate is not null) restored = await host.OpenAsync(candidate.Id, token);
            }
            if (!restored && host.Controller.State.Recovery is null) await host.CreateAsync(token);
            token.ThrowIfCancellationRequested();
            initialized = true;
            Refresh();
            await templateLibrary.Library.RefreshChangedAsync(token);
            token.ThrowIfCancellationRequested();
            RefreshLibrary();
            if (loadInstalledSettings) _ = RefreshStoredAccountAsync();
        }
        catch (OperationCanceledException) when (startup.IsCancellationRequested)
        {
        }
        finally { startupWorkspaceLoad = null; }
    }
}
