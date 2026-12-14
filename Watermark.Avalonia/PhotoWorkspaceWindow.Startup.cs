using Avalonia.Threading;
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
            // Phase 1: Ultra-fast initial home load — read only gallery definitions and a lightweight
            // favorite/tag summary without competing against workspace creation, full notes, or templates.
            var galleriesTask = ReadGalleriesSafeAsync(token);
            var homeSummaryTask = ReadHomeSummarySafeAsync(token);

            await Task.WhenAll(galleriesTask, homeSummaryTask);
            token.ThrowIfCancellationRequested();

            homeBrowserSummary = homeSummaryTask.Result;
            if (homeBrowserSummary is { } summary)
            {
                browser = browser with
                {
                    TagLibrary = summary.TagLibrary,
                    HasSeenStartupTour = summary.HasSeenStartupTour
                };
            }

            galleriesLoaded = true;
            SetGalleryOptions(galleriesTask.Result ?? galleries, null);
            if (getTemplate is null && ShowingGalleryOverview)
                mediaPane.IsEnabled = true;

            // Yield one render pass so the home folders paint immediately before Phase 2 background hydration.
            if (getTemplate is null)
                await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Render);
            token.ThrowIfCancellationRequested();

            // Phase 2: Hydrate full persisted browser state, settings, and workspace host in parallel.
            var hydration = EnsureBrowserHydratedAsync(token);
            var settingsTask = loadInstalledSettings ? LoadSettingsSafeAsync(token) : Task.CompletedTask;
            var hostTask = host.CreateAsync(token);

            await Task.WhenAll(hydration, settingsTask, hostTask);
            token.ThrowIfCancellationRequested();

            initialized = true;
            if (getTemplate is not null)
                EnterWatermarkWorkspace(refresh: false);
            if (!ShowingGalleryOverview)
                PresentGalleryFiles();
            Refresh();

            if (ShowStartupTour && !browser.HasSeenStartupTour && galleryMode && !libraryPage.IsVisible)
            {
                StartGalleryTour();
                UpdateBrowser(state => state with { HasSeenStartupTour = true });
            }

            // Phase 3: Defer heavy non-home startup work slightly on interactive launches so initial
            // mouse hover and 3D folder animations stay completely stutter-free.
            if (loadInstalledSettings)
                await Task.Delay(450, token);
            token.ThrowIfCancellationRequested();

            _ = photoMetadata.RestoreAsync();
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

    private Task EnsureBrowserHydratedAsync(CancellationToken token)
    {
        if (fullBrowserHydrated) return Task.CompletedTask;
        browserHydrationTask ??= HydrateFullBrowserStateAsync(token);
        return browserHydrationTask;
    }

    private async Task HydrateFullBrowserStateAsync(CancellationToken token)
    {
        var loadedBrowser = await ReadBrowserSafeAsync(token);
        token.ThrowIfCancellationRequested();
        if (closed || closing) return;

        if (loadedBrowser is not null)
        {
            browser = loadedBrowser;
            photoListScopeInitialized = false;
            SyncPhotoListPreferences();
            mediaPane.SetAppearance(browser.Grid ?? new());
            mediaPane.GalleryView.SetStripHeight(browser.GalleryStripHeight);
            mediaPane.SetMergePhotos(browser.MergePhotos, notify: false);
            mediaPane.SetViewMode(browser.ViewMode, notify: false);
            details.SetKnownTags(browser.TagLibrary);
            details.SetMode(browser.Histogram);
            details.SetSections(browser.CollapsedSections);
            LayoutPhotoDetails();
        }

        fullBrowserHydrated = true;
        SyncGalleryTabs();
        if (galleryOverview.IsVisible) BuildGalleryCards();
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

    private async Task<HomeBrowserSummary?> ReadHomeSummarySafeAsync(CancellationToken token)
    {
        try { return await browserStore.ReadHomeSummaryAsync(token); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or SqliteException)
        {
            return null;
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
