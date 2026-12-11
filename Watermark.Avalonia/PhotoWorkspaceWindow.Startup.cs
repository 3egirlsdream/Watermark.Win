using Microsoft.Data.Sqlite;
using Watermark.Avalonia.Galleries;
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
            // Kick off all startup I/O concurrently on background threads instead of waiting serially.
            var settingsTask = loadInstalledSettings ? LoadSettingsSafeAsync(token) : Task.CompletedTask;
            var browserTask = ReadBrowserSafeAsync(token);
            var galleriesTask = ReadGalleriesSafeAsync(token);
            var hostTask = host.CreateAsync(token);

            // Render the home gallery tabs and cards as soon as browser + galleries load (before workspace/volume scan).
            await Task.WhenAll(browserTask, galleriesTask);
            token.ThrowIfCancellationRequested();

            if (browserTask.Result is { } loadedBrowser)
            {
                browser = loadedBrowser;
                photoListScopeInitialized = false;
                SyncPhotoListPreferences();
                mediaPane.SetAppearance(browser.Grid ?? new());
                mediaPane.GalleryView.SetStripHeight(browser.GalleryStripHeight);
                mediaPane.SetViewMode(browser.ViewMode, notify: false);
                details.SetKnownTags(browser.TagLibrary);
                details.SetMode(browser.Histogram);
                details.SetSections(browser.CollapsedSections);
                LayoutPhotoDetails();
            }

            if (galleriesTask.Result is { } loadedGalleries)
            {
                SetGalleryOptions(loadedGalleries, null);
            }

            // Pre-warm persisted photo metadata cache in the background before the first album click.
            _ = photoMetadata.RestoreAsync();

            // Paint home screen immediately while session creation and settings finish in parallel.
            if (getTemplate is null)
            {
                PresentGalleryFiles();
                Refresh();
            }

            await Task.WhenAll(settingsTask, hostTask);
            token.ThrowIfCancellationRequested();

            initialized = true;
            if (getTemplate is not null) EnterWatermarkWorkspace(refresh: false);
            PresentGalleryFiles();
            Refresh();

            if (ShowStartupTour && !browser.HasSeenStartupTour && galleryMode && !libraryPage.IsVisible)
            {
                StartGalleryTour();
                UpdateBrowser(state => state with { HasSeenStartupTour = true });
            }

            // Refresh removable/external storage volumes without blocking initial home screen paint.
            volumeTimer.Start();
            _ = RefreshVolumesOnStartupAsync(token);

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

    private async Task LoadSettingsSafeAsync(CancellationToken token)
    {
        try { await application.Settings.LoadAsync(token); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            token.ThrowIfCancellationRequested();
            ShowToast($"读取设置失败：{ex.Message}", true);
        }
    }

    private async Task<PhotoBrowserState?> ReadBrowserSafeAsync(CancellationToken token)
    {
        try { return (await browserStore.ReadAsync(token)).Normalize(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or SqliteException)
        {
            ShowToast($"读取浏览设置失败：{ex.Message}", true);
            return null;
        }
    }

    private async Task<PhotoGallery[]?> ReadGalleriesSafeAsync(CancellationToken token)
    {
        try { return await galleryCatalog.ReadAsync(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or SqliteException)
        {
            ShowToast($"读取图库配置失败：{ex.Message}", true);
            return null;
        }
    }

    private async Task RefreshVolumesOnStartupAsync(CancellationToken token)
    {
        try
        {
            if (closed || closing || token.IsCancellationRequested) return;
            await RefreshVolumesAsync(force: true);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"外置存储扫描失败：{ex.Message}");
        }
    }
}
