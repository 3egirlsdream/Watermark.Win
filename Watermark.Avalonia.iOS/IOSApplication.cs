using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Foundation;
using UIKit;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.iOS;

public sealed partial class IOSApplication : global::Avalonia.Application
{
    private MobileApplicationHost? host;
    private IOSPlatformServices? platform;
    private Task? shutdown;
    public override void Initialize()
    {
        Global.DeviceType = DeviceType.IOS; AvaloniaXamlLoader.Load(this);
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime lifetime)
        {
            MobileApplicationHost? next = null;
            next = new(async token =>
            {
                token.ThrowIfCancellationRequested(); var services = new IOSPlatformServices(CurrentController); platform = services;
                try
                {
                    var external = new Watermark.Avalonia.NativeExternalActions(next!.RequireTopLevel);
                    return await MobileApplicationFactory.CreateAsync(services, services, external, new IOSUpdateHost(external), new IOSAlipayLauncher(), IOSIdentity.Key,
                        new IOSCapabilities(), services, haptic: new IOSHapticFeedback());
                }
                catch { await services.DisposeAsync(); if (ReferenceEquals(platform, services)) platform = null; throw; }
            });
            host = next; lifetime.MainView = next;
        }
        base.OnFrameworkInitializationCompleted();
    }
    private static UIViewController CurrentController() => (UIApplication.SharedApplication.Delegate as AppDelegate)?.Window?.RootViewController
        ?? throw new InvalidOperationException("iOS 页面尚未就绪。");
    public static async Task SuspendAsync(CancellationToken token) => await Dispatcher.UIThread.InvokeAsync(() => Current is IOSApplication app && app.host?.ApplicationView is { } view ? view.SuspendAsync(token) : Task.CompletedTask);
    public static async Task ShutdownAsync() => await Dispatcher.UIThread.InvokeAsync(() => Current is IOSApplication app ? app.StartShutdown() : Task.CompletedTask);
    private Task StartShutdown()
    {
        if (shutdown is not null) return shutdown;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); shutdown = completion.Task;
        _ = Close(); return shutdown;
        async Task Close() { try { await CloseAsync(); completion.TrySetResult(); } catch (Exception ex) { completion.TrySetException(ex); } }
    }
    private async Task CloseAsync()
    {
        var previousHost = host; var previousPlatform = platform; host = null; platform = null;
        if (ApplicationLifetime is ISingleViewApplicationLifetime lifetime) lifetime.MainView = null;
        var requests = previousPlatform?.DisposeAsync().AsTask() ?? Task.CompletedTask;
        previousHost?.Dispose(); await Task.WhenAll(requests, previousHost?.PendingDisposal ?? Task.CompletedTask);
    }
    private sealed class IOSCapabilities : IWMHostCapabilities { public bool IsMacAppStore => false; }
}

internal static class IOSIdentity
{
    public static string Key()
    {
        // Called by the existing startup service only after local privacy consent.
        var identifier = UIDevice.CurrentDevice.IdentifierForVendor?.AsString();
        if (string.IsNullOrWhiteSpace(identifier))
        {
            const string key = "Watermark.DeviceIdentifier"; identifier = NSUserDefaults.StandardUserDefaults.StringForKey(key);
            if (string.IsNullOrWhiteSpace(identifier)) { identifier = Guid.NewGuid().ToString("N"); NSUserDefaults.StandardUserDefaults.SetString(identifier, key); }
        }
        return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(identifier.Replace("-", "", StringComparison.Ordinal) + "CATLNMSL")).Replace("-", "", StringComparison.Ordinal);
    }
}
internal sealed class IOSHapticFeedback : IWMHapticFeedback
{
    public void Perform() => Dispatcher.UIThread.Post(() =>
    {
        var view = (UIApplication.SharedApplication.Delegate as AppDelegate)?.Window?.RootViewController?.View; if (view is null) return;
#pragma warning disable CA1422 // Constructor is needed only on iOS versions before the 17.5 view-bound factory.
        using var feedback = OperatingSystem.IsIOSVersionAtLeast(17, 5) ? UIImpactFeedbackGenerator.GetFeedbackGenerator(UIImpactFeedbackStyle.Light, view) : new UIImpactFeedbackGenerator(UIImpactFeedbackStyle.Light);
#pragma warning restore CA1422
        feedback.Prepare(); feedback.ImpactOccurred();
    });
}
internal sealed class IOSAlipayLauncher : IWMAlipayAppLauncher
{
    public Task<WMAlipayAppLaunchResult> LaunchAsync(string orderInfo, CancellationToken token = default)
    { token.ThrowIfCancellationRequested(); return Task.FromResult(WMAlipayAppLaunchResult.Unsupported); }
}
internal sealed class IOSUpdateHost(IWMExternalActionService external) : IWMAppUpdateHost
{
    public bool IsMacAppStore => false;
    public bool UsesAppStore => true;
    public Version GetVersion() => Version.TryParse(NSBundle.MainBundle.InfoDictionary?["CFBundleShortVersionString"]?.ToString(), out var version) ? version : new(1, 2, 26);
    public string UpdateVersion => "";
    public string UpdateMessage => "请在 App Store 查看更新。";
    public string LinkPath => "https://apps.apple.com/app/id6504527992";
    public Task<bool> CheckUpdate() => Task.FromResult(false);
    public Task Update(Action<long, long> progress) => external.OpenUrlAsync(LinkPath);
}
