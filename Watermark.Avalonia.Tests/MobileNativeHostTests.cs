using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileProfileAccountTests
{
    [AvaloniaFact]
    public async Task MobileNativeHost_AttachesOnceAndRebindsToTheNewTopLevelWithoutRecreatingTheApplication()
    {
        await using var f = await ApplicationFixture.CreateAsync(show: false); var creates = 0;
        await using var host = new MobileApplicationHost(_ => { creates++; return Task.FromResult(f.View); });
        f.Window.Content = host; f.Window.Show(); await host.PendingLoad; await f.View.Privacy.PendingLoad;
        Assert.True(f.View.Privacy.IsResolved);
        Assert.Same(f.Window, host.RequireTopLevel()); Assert.Same(f.View, host.ApplicationView); Assert.Equal(1, creates);
        f.Window.Content = null; var replacement = new Window { Content = host, Width = 393, Height = 870 }; replacement.Show();
        try { await host.PendingLoad; Assert.Same(replacement, host.RequireTopLevel()); Assert.Same(f.View, host.ApplicationView); Assert.Equal(1, creates); Assert.Equal(0, f.Assets.Disposals); }
        finally { replacement.Close(); }
    }
    [AvaloniaFact]
    public async Task MobileNativeHost_KeepsItsSplashUntilThePrivacyGateHasResolved()
    {
        var read = new TaskCompletionSource<WMAppSettingsState>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var f = await ApplicationFixture.CreateAsync(show: false, configure: f => f.Settings.Load = (_, _) => read.Task);
        var creates = 0;
        await using var host = new MobileApplicationHost(_ => { creates++; return Task.FromResult(f.View); });
        f.Window.Content = host; f.Window.Show();
        await Until(() => creates == 1);
        Assert.Null(host.ApplicationView); Assert.Null(f.View.Privacy.ApplicationContent);
        var splash = Assert.Single(host.GetVisualDescendants().OfType<Image>()); Assert.Equal(58, splash.Width);
        read.SetResult(new WMAppSettingsState(false, 3, 8, true)); await host.PendingLoad;
        Assert.Same(f.View, host.ApplicationView); Assert.NotNull(f.View.Privacy.ApplicationContent);
    }
    [AvaloniaFact]
    public async Task MobileNativeHost_ClosingBeforeTheDeferredAttachmentDoesNotCreateApplicationServices()
    {
        var creates = 0;
        var host = new MobileApplicationHost(_ => { creates++; throw new InvalidOperationException("must not create after closing"); });
        var load = host.InitializeAsync(); host.Dispose(); await host.PendingDisposal; await load;
        Assert.Equal(0, creates); Assert.Null(host.ApplicationView);
    }
    [AvaloniaFact]
    public async Task MobileNativeHost_SystemBackFollowsTheCurrentTopLevelAndUnregistersOnClosing()
    {
        await using var f = await ApplicationFixture.CreateAsync(show: false); var backs = 0;
        await using var host = new MobileApplicationHost(_ => Task.FromResult(f.View), () => backs++);
        f.Window.Content = host; f.Window.Show(); await host.PendingLoad;
        static bool Back(Window window)
        {
            var args = new global::Avalonia.Interactivity.RoutedEventArgs(TopLevel.BackRequestedEvent);
            window.RaiseEvent(args); return args.Handled;
        }
        Assert.True(Back(f.Window)); Assert.Equal(1, backs); f.Window.Content = null;
        var replacement = new Window { Content = host, Width = 393, Height = 870 }; replacement.Show();
        try
        {
            Assert.False(Back(f.Window)); Assert.True(Back(replacement)); Assert.Equal(2, backs);
            await host.DisposeAsync(); Assert.False(Back(replacement)); Assert.Equal(2, backs);
        }
        finally { replacement.Close(); }
    }
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MobileNativeHost_ClosingDuringCreationDrainsAndReleasesTheLateApplicationWithoutAttachingIt(bool reentrant)
    {
        await using var f = await ApplicationFixture.CreateAsync(show: false); var result = new TaskCompletionSource<MobileV2ApplicationView>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        MobileApplicationHost host = null!; host = new(_ => { if (reentrant) host.Dispose(); entered.SetResult(); return result.Task; });
        f.Window.Content = host; f.Window.Show(); await entered.Task; if (!reentrant) host.Dispose(); Assert.False(host.PendingDisposal.IsCompleted);
        Assert.Null(f.View.Shell); result.SetResult(f.View); await host.PendingDisposal; await host.PendingLoad;
        Assert.Null(host.ApplicationView); Assert.Equal(1, f.Assets.Disposals); Assert.Equal(0, f.Startup.Calls);
    }
    [AvaloniaFact]
    public async Task MobileNativeHost_StartupFailureStaysRetryableAndDoesNotCreateParallelApplicationScopes()
    {
        await using var f = await ApplicationFixture.CreateAsync(show: false); var attempts = 0;
        await using var host = new MobileApplicationHost(_ => ++attempts == 1 ? Task.FromException<MobileV2ApplicationView>(new IOException("temporary failure")) : Task.FromResult(f.View));
        f.Window.Content = host; f.Window.Show(); await host.PendingLoad; f.Window.UpdateLayout();
        Assert.Null(host.ApplicationView); Assert.Contains("启动失败：temporary failure", Texts(host)); Assert.True(Button(host, "重试启动").IsVisible);
        Click(host, "重试启动"); await host.PendingLoad; Assert.Same(f.View, host.ApplicationView); Assert.Equal(2, attempts);
        await host.InitializeAsync(); Assert.Equal(2, attempts);
    }
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MobileNativeHost_DeferredWindowServicesResolveTheCurrentOwnerOnTheUiThreadForEveryOperation(bool report)
    {
        var marker = "first window"; var onUi = true; var resolutions = 0;
        TopLevel Owner() { resolutions++; onUi &= global::Avalonia.Threading.Dispatcher.UIThread.CheckAccess(); throw new IOException(marker); }
        var links = new Watermark.Avalonia.NativeExternalActions(Owner); var reports = new Watermark.Avalonia.NativeDiagnosticReportExporter(Owner);
        Task Invoke() => Task.Run(async () => { if (report) await reports.ExportAsync("not-read", "report.json"); else await links.OpenUrlAsync("https://example.test/"); });
        Assert.Equal(marker, (await Assert.ThrowsAsync<IOException>(Invoke)).Message); marker = "replacement window";
        Assert.Equal(marker, (await Assert.ThrowsAsync<IOException>(Invoke)).Message); Assert.Equal(2, resolutions); Assert.True(onUi);
    }
}
