using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Studios;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

public sealed class MobileV2ApplicationView : UserControl, IMobileApplicationRoot
{
    internal static readonly TimeSpan StartupUpdateDelay = TimeSpan.FromSeconds(4);

    private readonly MobileApplicationServices services;
    private readonly string rootDir;
    private readonly string cacheDir;
    private readonly IReadOnlyDictionary<MobileStudioFeature, Func<MobileStudioLaunchContext, CancellationToken, Task<Control>>>? studioFactories;
    private readonly CancellationTokenSource lifetime = new();
    private readonly MobileTaskGroup operations = new();
    private Task? startup;
    private MobileUpdateDialog? activeUpdateDialog;
    private bool startupUpdateStarted;
    private bool updateSubscribed;
    private bool disposed;

    public MobilePrivacyStartupGate Privacy { get; }
    public MobileGalleryShell? Shell { get; private set; }
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public TimeSpan StartupUpdateCheckDelay { get; set; } = StartupUpdateDelay;
    public Task PendingStartupUpdate { get; private set; } = Task.CompletedTask;
    Control IMobileApplicationRoot.View => this;
    internal MobileOverlayHost? ConfirmationHost =>
        Shell?.CurrentPage is MobileSettingsPage settingsPage ? settingsPage.Dialogs : Shell?.Dialogs;

    public MobileV2ApplicationView(MobileApplicationServices services, string rootDir, string cacheDir,
        IReadOnlyDictionary<MobileStudioFeature, Func<MobileStudioLaunchContext, CancellationToken, Task<Control>>>? studioFactories = null)
    {
        this.services = services;
        this.rootDir = rootDir;
        this.cacheDir = cacheDir;
        this.studioFactories = studioFactories;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        Privacy = new(services.Settings, new Startup(this), services.External, CreateShell, services.Back, requireConsent: true);
        Content = Privacy;
    }

    private Control CreateShell()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var storage = services.Storage ?? throw new InvalidOperationException("移动端图库缺少存储服务。");
        var catalog = new MobileGalleryCatalog(rootDir);
        var albumStore = new MobileSystemAlbumStore(rootDir);
        var albumCache = new MobileSystemAlbumCache(rootDir);
        var preferences = new MobilePhotoBrowserStateStore(rootDir);
        var previews = new MobileThumbnailAndMetadataService(storage, cacheDir, services.MemoryPressure);
        var copier = new MobileExternalCopyService(rootDir, catalog, storage, previews.ReadMetadataAsync);
        var exportPreferences = new MobileExportPreferencesStore(rootDir);
        var factories = new Dictionary<MobileStudioFeature, Func<MobileStudioLaunchContext, CancellationToken, Task<Control>>>
        {
            [MobileStudioFeature.Watermark] = (context, ct) => Task.FromResult<Control>(
                new MobileWatermarkStudioPage(services, Shell!, exportPreferences, cacheDir, context, ct)),
            [MobileStudioFeature.Collage] = (context, ct) => Task.FromResult<Control>(
                new MobileCollageStudioPage(services, Shell!, exportPreferences, cacheDir, context, ct)),
            [MobileStudioFeature.ColorGrade] = (context, ct) => Task.FromResult<Control>(
                new MobileColorStudioPage(services, Shell!, exportPreferences, preferences, cacheDir, context, ct)),
            [MobileStudioFeature.StarTrail] = (context, ct) => Task.FromResult<Control>(
                new MobileStarTrailStudioPage(services, Shell!, exportPreferences, cacheDir, context, ct))
        };
        if (studioFactories is not null)
            foreach (var (feature, factory) in studioFactories) factories[feature] = factory;
        var router = new GalleryStudioRouter(() => Shell!, ExportAsync, factories);
        Shell = new(catalog, preferences, storage, previews, copier, services.Back, services.Haptic,
            services.SystemAppearance, gallery => new MobileSettingsPage(gallery, services, exportPreferences, cacheDir), router,
            services.SystemPhotos, albumStore, albumCache, templatesMarket: CreateMarketPage);
        if (!updateSubscribed)
        {
            updateSubscribed = true;
            services.Updates.Changed += OnUpdateStateChanged;
        }
        SyncUpdateBadge();
        return Shell;

        Control CreateMarketPage(MobileGalleryShell gallery)
        {
            var page = new MobileTemplatesPage(
                services.Templates, services.Marketplace, services.Workspace, services.Assets, services.Photos,
                new GalleryTemplateHost(gallery), UseMarketTemplateAsync, services.Haptic, services.Back,
                url => services.OpenAssetPreview(url) ?? services.Workspace.Surfaces.OpenRead(url) ?? services.Templates.Surfaces.OpenRead(url),
                initialTab: MobileTemplateTab.Market, embedded: true);
            page.LoginRequested += () =>
            {
                if (gallery.CurrentPage is MobileSettingsPage existing) { existing.OpenAccount(); return; }
                var settings = new MobileSettingsPage(gallery, services, exportPreferences, cacheDir);
                gallery.PushPage(settings);
                settings.OpenAccount();
            };
            page.Notice += (message, error) => gallery.ShowToast(message, error);
            return page;
        }

        Task UseMarketTemplateAsync(Watermark.Shared.Models.WMCanvas canvas,
            IReadOnlyList<IWMPhotoImportSource> photos, CancellationToken ct) => operations.Run(async () =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, ct);
            linked.Token.ThrowIfCancellationRequested();
            if (Shell is not { } shell) return;
            var selection = new MobileTemplateSelection(canvas, photos);
            var context = new MobileStudioLaunchContext([], null, false, false) { Template = selection };
            MobileStudioPage page = selection.IsCollage
                ? new MobileCollageStudioPage(services, shell, exportPreferences, cacheDir, context, linked.Token)
                : new MobileWatermarkStudioPage(services, shell, exportPreferences, cacheDir, context, linked.Token);
            shell.PushPage(page);
            await page.Initialization;
        });

        async Task ExportAsync(MobileStudioLaunchContext context, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (Shell is not { } shell) return;
            var adapter = new GalleryDirectMobileExportAdapter(context.Entries, storage, services.ExportSink, cacheDir, exportPreferences);
            await MobileExportSheet.ShowAsync(shell.Dialogs, adapter, services.Share, services.Back, services.Haptic, shell.ShowToast,
                longOperation: services.LongOperation);
        }
    }

    public void ApplySafeArea(Thickness padding) => Privacy.ApplySafeArea(padding);

    public Task SuspendAsync(CancellationToken token = default) => disposed ? Task.CompletedTask : operations.Run(async () =>
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
        if (Shell?.CurrentPage is MobileSettingsPage settingsPage) await settingsPage.SuspendAsync(linked.Token);
    });

    private Task StartAsync(CancellationToken token)
    {
        startup ??= operations.Run(async () =>
        {
            await services.Startup.InitializeAfterPrivacyConsentAsync();
            if (!disposed) await services.Templates.Library.ForceReloadAsync(lifetime.Token);
            if (!disposed && services.IsAndroid) ScheduleStartupUpdateCheck();
        });
        return startup.WaitAsync(token);
    }

    private void ScheduleStartupUpdateCheck()
    {
        if (disposed || !services.IsAndroid || startupUpdateStarted) return;
        PendingStartupUpdate = operations.Run(() => CheckStartupUpdateAsync(StartupUpdateCheckDelay));
    }

    internal async Task CheckStartupUpdateAsync(TimeSpan? delay = null)
    {
        if (disposed || !services.IsAndroid || startupUpdateStarted) return;
        startupUpdateStarted = true;

        var updates = services.Updates;
        try
        {
            var wait = delay ?? StartupUpdateDelay;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, lifetime.Token);
            if (disposed || lifetime.IsCancellationRequested) return;
            if (updates.State is { HasChecked: true } or { IsChecking: true } or { IsDownloading: true }) return;

            var state = await updates.CheckAsync(lifetime.Token).WaitAsync(lifetime.Token);
            if (disposed || lifetime.IsCancellationRequested) return;
            if (state.HasError)
            {
                await RecordUpdateCheckFailureAsync("mobile-startup-update-check-failed", state.Message ?? "更新服务暂时不可用。");
                return;
            }
            if (!ReferenceEquals(state, updates.State) || !state.UpdateAvailable
                || string.IsNullOrWhiteSpace(state.AvailableVersion))
            {
                return;
            }
            await Dispatcher.UIThread.InvokeAsync(() => PresentStartupUpdatePrompt(state));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!disposed && !lifetime.IsCancellationRequested)
                await RecordUpdateCheckFailureAsync("mobile-startup-update-check-failed", ex.Message);
        }
    }

    private void OnUpdateStateChanged()
    {
        if (disposed) return;
        if (Dispatcher.UIThread.CheckAccess()) SyncUpdateBadge();
        else Dispatcher.UIThread.Post(() => { if (!disposed) SyncUpdateBadge(); });
    }

    private void SyncUpdateBadge()
    {
        if (disposed || Shell is not { } shell) return;
        var state = services.Updates.State;
        shell.SetUpdateBadge(state.UpdateAvailable || state.IsDownloading);
    }

    private void PresentStartupUpdatePrompt(WMUpdateState state)
    {
        if (disposed || Shell is not { } shell) return;
        SyncUpdateBadge();
        if (shell.CurrentPage is MobileSettingsPage) return;

        if (shell.IsOnHomePage && shell.Dialogs.Count == 0 && !shell.IsLeftDrawerOpen && !shell.IsRightDrawerOpen
            && activeUpdateDialog is null)
        {
            ShowInteractiveUpdateDialog(shell.Dialogs);
            return;
        }

        shell.ShowToast(
            $"发现新版本 {state.AvailableVersion}",
            false,
            "查看更新",
            OpenUpdateFromToast,
            dismissible: true,
            duration: TimeSpan.FromSeconds(10),
            clickBody: true);
    }

    private void OpenUpdateFromToast()
    {
        if (disposed || Shell is not { } shell) return;
        if (shell.CurrentPage is MobileSettingsPage) return;
        if (ConfirmationHost is { Count: 0 } host && activeUpdateDialog is null && !services.Updates.State.IsDownloading)
        {
            ShowInteractiveUpdateDialog(host);
            return;
        }
        shell.OpenSettings();
    }

    private void ShowInteractiveUpdateDialog(MobileOverlayHost host)
    {
        if (disposed || activeUpdateDialog is not null || Shell is not { } shell) return;
        var prompt = MobileUpdateDialog.ShowInteractive(
            host,
            services.Updates,
            services.IsAndroid,
            StartBackgroundUpdateAsync,
            onMovedToBackground: () =>
            {
                if (!disposed) shell.ShowToast("已在后台继续下载更新，可在设置中查看进度");
            });
        activeUpdateDialog = prompt;
        _ = operations.Run(async () =>
        {
            try { await prompt.Result; }
            finally
            {
                if (ReferenceEquals(activeUpdateDialog, prompt)) activeUpdateDialog = null;
                prompt.Dispose();
            }
        });
    }

    private Task<WMResourceResult> StartBackgroundUpdateAsync(CancellationToken dialogToken)
    {
        var completion = new TaskCompletionSource<WMResourceResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = operations.Run(async () =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, dialogToken);
            try
            {
                var result = await services.Updates.StartUpdateAsync(linked.Token);
                completion.TrySetResult(result);
                if (!disposed && !lifetime.IsCancellationRequested)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (!disposed) Shell?.ShowToast(result.Message, !result.Succeeded);
                    });
                }
            }
            catch (OperationCanceledException) when (dialogToken.IsCancellationRequested && !lifetime.IsCancellationRequested)
            {
                completion.TrySetCanceled(dialogToken);
                if (!disposed)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (!disposed) Shell?.ShowToast("已取消更新下载。");
                    });
                }
            }
            catch (OperationCanceledException ex)
            {
                completion.TrySetCanceled(ex.CancellationToken);
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
                if (!disposed && !lifetime.IsCancellationRequested)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (!disposed) Shell?.ShowToast(ex.Message, true);
                    });
                }
            }
        });
        return completion.Task;
    }

    private async Task RecordUpdateCheckFailureAsync(string eventName, string message)
    {
        try
        {
            await services.Diagnostics.Traces.RecordLogAsync(new WMDiagnosticLogEvent(
                DateTime.UtcNow,
                WMDiagnosticLogLevel.Warning,
                "Application.Update",
                eventName,
                message));
        }
        catch
        {
            // Startup update check failure logging is best-effort.
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (updateSubscribed)
        {
            updateSubscribed = false;
            services.Updates.Changed -= OnUpdateStateChanged;
        }
        activeUpdateDialog?.Dispose();
        activeUpdateDialog = null;
        lifetime.Cancel();
        Privacy.Dispose();
        Content = null;
        PendingDisposal = DrainAsync();
    }

    private async Task DrainAsync()
    {
        var errors = new List<Exception>();
        async Task Release(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex) { errors.Add(ex); }
        }

        await Release(() => Task.WhenAll(Privacy.PendingDisposal, operations.DrainAsync()));
        if (services.Assets is IAsyncDisposable assets) await Release(() => assets.DisposeAsync().AsTask());
        else if (services.Assets is IDisposable disposable) await Release(() => { disposable.Dispose(); return Task.CompletedTask; });
        await Release(() => services.Templates.DisposeAsync().AsTask());
        await Release(() => services.Workspace.DisposeAsync().AsTask());
        lifetime.Dispose();
        if (errors.Count > 0) throw new AggregateException(errors);
    }

    public ValueTask DisposeAsync() { Dispose(); return new(PendingDisposal); }

    private sealed class Startup(MobileV2ApplicationView owner) : IWMApplicationStartupService
    {
        public Task InitializeAfterPrivacyConsentAsync(CancellationToken cancellationToken = default) =>
            owner.StartAsync(cancellationToken);
    }
}
