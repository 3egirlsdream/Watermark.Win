using Avalonia.Controls;
using Avalonia.Threading;
using Watermark.Avalonia;
using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Platform;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

/// <summary>Real application services for native mobile hosts. Platform code sets Global.DeviceType/paths before calling this factory.</summary>
public static class MobileApplicationFactory
{
    public static async Task<MobileV2ApplicationView> CreateV2Async(IWMPhotoPicker photos, IWMExportSink exports,
        IWMExternalActionService external, IWMAppUpdateHost updates, IWMAlipayAppLauncher alipay,
        Func<string> deviceKey, IWMHostCapabilities capabilities, IWMDiagnosticReportExporter reports,
        IWMSystemBackDispatcher? back = null, IWMHapticFeedback? haptic = null,
        IMobileGalleryStorageService? storage = null, IMobileShareService? share = null,
        IMobileMemoryPressureService? memoryPressure = null, IWMSystemAppearance? systemAppearance = null, string? cacheDir = null,
        IReadOnlyDictionary<MobileStudioFeature, Func<MobileStudioLaunchContext, CancellationToken, Task<Control>>>? studioFactories = null,
        MobileStagingCache? stagingCache = null, MobileLongOperation? longOperation = null, WMAppleStoreMembership? storeMembership = null,
        IMobileSystemPhotoLibrary? systemPhotos = null)
    {
        ArgumentNullException.ThrowIfNull(storage);
        if (!Global.IsMobile) throw new InvalidOperationException("请先初始化 Android 或 iOS 移动宿主。");
        MobileV2ApplicationView? view = null;
        WMNativeWorkspaceHost? workspace = null; WMNativeTemplateLibraryHost? templates = null; WMNativePosterAssetLibrary? assets = null;
        try
        {
            var root = Global.AppPath.BasePath;
            workspace = new(Path.Combine(root, "workspaces"), exports, traceStore: new WMWorkspaceTraceStore(Path.Combine(root, "Cache", "diagnostics")));
            templates = new(root); assets = new(photos);
            var api = new APIHelper(); var accounts = new WMAccountService(api, deviceKey, workspace.Traces);
            IWMMembershipService membership = storeMembership as IWMMembershipService ?? new WMMembershipService(new WMMembershipPaymentGateway(api), alipay, new WMPendingMembershipStore(),
                new WMSystemMembershipPaymentClock(), accounts, external,
                allowsExternalPurchase: capabilities.AllowsExternalMembershipPurchase);
            storeMembership?.BindAccount(accounts);
            Task<bool> Confirm(string title, string message) => Dispatcher.UIThread.InvokeAsync(async () =>
                view?.ConfirmationHost is { } host && await host.ConfirmAsync(title, message));
            var marketplace = new WMTemplateMarketplaceService(api, templates.Store, templates.Library, accounts, Confirm, () => accounts.RefreshAsync());
            return view = new MobileV2ApplicationView(new MobileApplicationServices
            {
                Workspace = workspace, Templates = templates, Photos = photos, Assets = assets, OpenAssetPreview = assets.Surfaces.OpenRead,
                Accounts = accounts, Marketplace = marketplace, Admin = new WMAdminDashboardService(api, accounts), Membership = membership,
                Settings = new WMAppSettingsService(accounts), Cache = new WMCacheMaintenanceService(workspace.Sessions, api), Updates = new WMAppUpdateService(updates),
                Resources = new WMResourceLibraryService(api), External = external, Capabilities = capabilities,
                Startup = new WMApplicationStartupService(accounts, membership, deviceKey, api, workspace.Traces),
                Diagnostics = new(workspace.Diagnostics, workspace.Traces, reports), Back = back ?? new WMSystemBackDispatcher(), Haptic = haptic,
                Storage = storage, Share = share, ExportSink = exports, MemoryPressure = memoryPressure, SystemAppearance = systemAppearance,
                StagingCache = stagingCache, LongOperation = longOperation, SystemPhotos = systemPhotos
            }, root, cacheDir ?? Path.Combine(root, "Cache"), studioFactories);
        }
        catch
        {
            try { if (assets is not null) await assets.DisposeAsync(); }
            finally { try { if (templates is not null) await templates.DisposeAsync(); } finally { if (workspace is not null) await workspace.DisposeAsync(); } }
            throw;
        }
    }
}
