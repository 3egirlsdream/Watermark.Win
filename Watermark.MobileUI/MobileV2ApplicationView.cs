using Avalonia;
using Avalonia.Controls;
using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Studios;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

public sealed class MobileV2ApplicationView : UserControl, IMobileApplicationRoot
{
    private readonly MobileApplicationServices services;
    private readonly string rootDir;
    private readonly string cacheDir;
    private readonly IReadOnlyDictionary<MobileStudioFeature, Func<MobileStudioLaunchContext, CancellationToken, Task<Control>>>? studioFactories;
    private readonly CancellationTokenSource lifetime = new();
    private readonly MobileTaskGroup operations = new();
    private Task? startup;
    private bool disposed;

    public MobilePrivacyStartupGate Privacy { get; }
    public MobileGalleryShell? Shell { get; private set; }
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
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
        return Shell = new(catalog, preferences, storage, previews, copier, services.Back, services.Haptic,
            services.SystemAppearance, gallery => new MobileSettingsPage(gallery, services, exportPreferences, cacheDir), router,
            services.SystemPhotos, albumStore, albumCache);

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
            // The system photo library is requested on the first launch so the album tab can render
            // previews without interrupting navigation later. A denial is handled by the tab itself.
            if (services.SystemPhotos is { } library)
            {
                try { await library.RequestAccessAsync(lifetime.Token); }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { throw; }
                catch (Exception ex) { Console.Error.WriteLine("请求相册权限失败 " + ex.GetType().Name); }
            }
            if (!disposed) await services.Templates.Library.ForceReloadAsync(lifetime.Token);
        });
        return startup.WaitAsync(token);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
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
