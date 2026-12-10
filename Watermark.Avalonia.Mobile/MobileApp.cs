using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Watermark.MobileUI;
using Watermark.MobileUI.Platform;
using Watermark.Razor.Workspace;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Mobile;

public sealed partial class MobileApp : global::Avalonia.Application
{
    private MobileApplicationHost? host;
    private MobileStagingCache? cache;
    private Task shutdown = Task.CompletedTask;
    private static readonly WMSystemBackDispatcher Back = new();
#if ANDROID
    private readonly AndroidMemoryPressureService memoryPressure = new();
    private readonly AndroidSystemAppearance appearance = new();
    private readonly MobileForegroundScreen foregroundScreen = new();
    private AndroidGalleryStorageService? storage;
#elif IOS
    private readonly IOSMemoryPressureService memoryPressure = new();
    private IOSPlatformServices? platform;
#endif

    public override void Initialize()
    {
#if ANDROID
        Global.DeviceType = DeviceType.Andorid;
        AndroidFontFamilyMappings.Initialize();
#elif IOS
        Global.DeviceType = DeviceType.IOS;
#endif
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime lifetime) Attach(lifetime);
        base.OnFrameworkInitializationCompleted();
    }

    private void Attach(ISingleViewApplicationLifetime lifetime)
    {
        if (host is not null)
        {
            if (!ReferenceEquals(lifetime.MainView, host)) lifetime.MainView = host;
            return;
        }

        var previousShutdown = shutdown;
        MobileApplicationHost? next = null;
        next = MobileApplicationHost.ForRoot(async token =>
        {
            await previousShutdown.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            var external = new Watermark.Avalonia.NativeExternalActions(next!.RequireTopLevel);
#if ANDROID
            var directory = global::Android.App.Application.Context.CacheDir!.AbsolutePath;
            var staging = new MobileStagingCache(Path.Combine(directory, "gallery-staging"), memoryPressure: memoryPressure);
            cache = staging;
            var gallery = new AndroidGalleryStorageService(staging);
            storage = gallery;
            try
            {
                return await MobileApplicationFactory.CreateV2Async(gallery, new AndroidBatchExportSink(), external,
                    new AndroidUpdateHost(), new AndroidAlipayLauncher(), AndroidHostIdentity.Key, new Capabilities(),
                    new Watermark.Avalonia.NativeDiagnosticReportExporter(next.RequireTopLevel), Back, new AndroidHapticFeedback(),
                    gallery, new AndroidShareService(), memoryPressure, appearance, directory,
                    stagingCache: staging, longOperation: new((_, _) => foregroundScreen.Begin()),
                    systemPhotos: new AndroidSystemPhotoLibrary());
            }
            catch
            {
                staging.Dispose();
                if (ReferenceEquals(storage, gallery)) storage = null;
                if (ReferenceEquals(cache, staging)) cache = null;
                throw;
            }
#elif IOS
            var staging = new MobileStagingCache(Path.Combine(Path.GetTempPath(), "gallery-staging"), memoryPressure: memoryPressure);
            cache = staging;
            var services = new IOSPlatformServices(AppDelegate.CurrentController, staging);
            platform = services;
            try
            {
                await IOSGalleryPaths.RestoreAfterContainerMoveAsync(Global.AppPath.BasePath, token);
                return await MobileApplicationFactory.CreateV2Async(services.Storage, services, external,
                    new IOSUpdateHost(external), new IOSAlipayLauncher(), IOSIdentity.Key, new Capabilities(), services, Back,
                    new IOSHapticFeedback(), services.Storage, services, memoryPressure, new IOSSystemAppearance(),
                    stagingCache: staging, longOperation: AppDelegate.LongOperation,
                    storeMembership: OperatingSystem.IsIOSVersionAtLeast(15) ? IOSStoreMembership.Instance : null,
                    systemPhotos: new IOSSystemPhotoLibrary());
            }
            catch
            {
                if (ReferenceEquals(platform, services)) platform = null;
                if (ReferenceEquals(cache, staging)) cache = null;
                staging.Dispose();
                await services.DisposeAsync();
                throw;
            }
#endif
        }
#if ANDROID
        , systemBack: () => { if (!Back.TryDispatch()) MainActivity.Require().MoveTaskToBack(true); }
#endif
        );
        host = next;
        lifetime.MainView = next;
    }

    internal static async Task SuspendAsync(CancellationToken token = default)
    {
        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
                Current is MobileApp { host.ApplicationRoot: { } view } ? view.SuspendAsync(token) : Task.CompletedTask);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Console.WriteLine("Litograph background save: " + ex.GetType().Name); }
    }

    private Task Release(Task? platformRequests = null)
    {
        if (host is not { } old) return shutdown;
        host = null;
        if (ApplicationLifetime is ISingleViewApplicationLifetime lifetime) lifetime.MainView = null;
        old.Dispose();
#if ANDROID
        storage = null;
        var requests = platformRequests ?? Task.CompletedTask;
#elif IOS
        var requests = platform?.DisposeAsync().AsTask() ?? Task.CompletedTask;
        platform = null;
#endif
        var staging = cache;
        cache = null;
        return shutdown = DrainAsync(shutdown, old.PendingDisposal, requests, staging);
    }

    private static async Task DrainAsync(Task previous, Task view, Task requests, MobileStagingCache? staging)
    {
        try { await Task.WhenAll(previous, view, requests); }
        catch (Exception ex) { Console.WriteLine("Litograph application shutdown: " + ex.GetType().Name); }
        finally { staging?.Dispose(); }
    }

#if ANDROID
    internal static void SetForegroundWindow(MainActivity activity, bool foreground)
    {
        if (Current is not MobileApp app) return;
        if (!foreground) app.foregroundScreen.ClearWindow(activity.SetKeepScreenOn);
        else if (ReferenceEquals(MainActivity.Instance, activity)) app.foregroundScreen.SetWindow(activity.SetKeepScreenOn);
    }

    internal static void PrepareActivity()
    {
        // Avalonia creates the replacement view before disposing the previous parent.
        if (Current is MobileApp { ApplicationLifetime: ISingleViewApplicationLifetime lifetime, host: not null })
            lifetime.MainView = null;
    }

    internal static void AttachActivity()
    {
        if (Current is MobileApp { ApplicationLifetime: ISingleViewApplicationLifetime lifetime } app)
        {
            app.Attach(lifetime);
            app.appearance.Apply();
        }
    }

    internal static void ReleaseActivity(Task requests)
    {
        if (Current is MobileApp app) _ = app.Release(requests);
    }

    internal static void NotifyVolumesChanged()
    {
        if (Current is MobileApp app) app.storage?.NotifyVolumesChanged();
    }

    internal static void ReportMemoryPressure(global::Android.Content.TrimMemory level)
    {
        if (Current is MobileApp app) app.memoryPressure.Report(level);
    }
#elif IOS
    internal static Task ShutdownAsync() => Dispatcher.UIThread.InvokeAsync(() =>
        Current is MobileApp app ? app.Release() : Task.CompletedTask);

    internal static void ReportMemoryPressure()
    {
        if (Current is MobileApp app) app.memoryPressure.Report();
    }

    internal static void NotifyVolumesChanged()
    {
        if (Current is MobileApp app) app.platform?.Storage.NotifyVolumesChanged();
    }

    internal static void RefreshStoreMembership()
    {
        if (Current is MobileApp { host.ApplicationRoot: { } } && OperatingSystem.IsIOSVersionAtLeast(15))
            IOSStoreMembership.Instance.RefreshOnActivation();
    }
#endif

    private sealed class Capabilities : IWMHostCapabilities
    {
        public bool IsMacAppStore => false;
        public bool AllowsExternalMembershipPurchase => OperatingSystem.IsAndroid();
    }
}
