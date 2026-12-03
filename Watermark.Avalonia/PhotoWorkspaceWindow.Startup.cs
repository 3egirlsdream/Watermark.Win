using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private CancellationTokenSource? startupWorkspaceLoad;

    private async Task InitializeWorkbenchAsync(bool loadInstalledSettings)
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
            // Always launch into a clean blank window without resuming prior workspace sessions.
            await host.CreateAsync(token);
            token.ThrowIfCancellationRequested();
            try
            {
                browser = (await browserStore.ReadAsync()).Normalize();
                photoListScopeInitialized = false;
                SyncPhotoListPreferences();
                mediaPane.SetAppearance(browser.Grid ?? new());
                details.SetKnownTags(browser.TagLibrary);
                details.SetMode(browser.Histogram);
                details.SetSections(browser.CollapsedSections);
                LayoutPhotoDetails();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            { ShowToast($"读取浏览设置失败：{ex.Message}", true); }
            try { SetGalleryOptions(await galleryCatalog.ReadAsync(), null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            { ShowToast($"读取图库配置失败：{ex.Message}", true); }
            token.ThrowIfCancellationRequested();
            initialized = true;
            await RefreshVolumesAsync(force: true);
            token.ThrowIfCancellationRequested();
            volumeTimer.Start();
            if (getTemplate is not null) EnterWatermarkWorkspace(refresh: false);
            PresentGalleryFiles();
            Refresh();
            if (ShowStartupTour && !browser.HasSeenStartupTour && galleryMode && !libraryPage.IsVisible)
            {
                StartGalleryTour();
                UpdateBrowser(state => state with { HasSeenStartupTour = true });
            }
            await templateLibrary.Library.RefreshChangedAsync(token);
            token.ThrowIfCancellationRequested();
            RefreshLibrary();
            if (loadInstalledSettings)
            {
                _ = RefreshStoredAccountAsync();
                try { await application.Resources.EnsureDefaultLogosAsync(token); }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    // Opening the library retries a failed startup download.
                    System.Diagnostics.Trace.TraceWarning($"预置图标下载失败：{ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (startup.IsCancellationRequested)
        {
        }
        finally { startupWorkspaceLoad = null; }
    }
}
