using Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

/// <summary>Platform adapters and the existing application services; injectable as one group for offline UI tests.</summary>
public sealed record NativeApplicationServices(
    IWMMembershipService Membership,
    IWMAppSettingsService Settings,
    IWMCacheMaintenanceService Cache,
    IWMAppUpdateService Updates,
    IWMResourceLibraryService Resources,
    IWMExternalActionService External)
{
    public static NativeApplicationServices Create(Window owner, IWMAccountService accounts, IWMWorkspaceSessionStore sessions,
        Func<TopLevel>? externalOwner = null)
    {
        var api = new APIHelper(); var external = new NativeExternalActions(externalOwner ?? (() => owner));
        IWMMembershipService membership = NativeDesktopUpdateHost.IsStoreBuild && OperatingSystem.IsMacOS()
            ? Platforms.MacOS.StoreMembership.Instance
            : new WMMembershipService(new WMMembershipPaymentGateway(api), new DesktopAlipayLauncher(),
                new WMPendingMembershipStore(), new WMSystemMembershipPaymentClock(), accounts, external);
        return new NativeApplicationServices(membership,
            new WMAppSettingsService(accounts), new WMCacheMaintenanceService(sessions, api),
            new WMAppUpdateService(new NativeDesktopUpdateHost(external)), new WMResourceLibraryService(api, installDefaultLogos: true), external);
    }
    private sealed class DesktopAlipayLauncher : IWMAlipayAppLauncher
    {
        public Task<WMAlipayAppLaunchResult> LaunchAsync(string orderInfo, CancellationToken token = default)
        { token.ThrowIfCancellationRequested(); return Task.FromResult(WMAlipayAppLaunchResult.Unsupported); }
    }
}
