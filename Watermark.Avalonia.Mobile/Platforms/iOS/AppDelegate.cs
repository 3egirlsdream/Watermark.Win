using Avalonia.iOS;
using Foundation;
using UIKit;
using Avalonia.Threading;
using Watermark.MobileUI.Platform;

namespace Watermark.Avalonia.Mobile;

[Register("AppDelegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<MobileApp>
{
    internal static MobileLongOperation LongOperation { get; } = new(BeginBackgroundOperation);

    protected override global::Avalonia.AppBuilder CustomizeAppBuilder(global::Avalonia.AppBuilder builder) =>
        base.CustomizeAppBuilder(builder)
            // Avalonia 12.2.1 still posts kinetic-scroll ticks at Input priority while
            // rendering keeps the Render priority. The default one-second starvation
            // timeout makes flings pause for about a second (AvaloniaUI/Avalonia#22749).
            .With(new DispatcherOptions { InputStarvationTimeout = TimeSpan.FromMilliseconds(50) });

    private static Action? BeginBackgroundOperation(string name, Action expire)
    {
        Dispatcher.UIThread.VerifyAccess();
        var application = UIApplication.SharedApplication;
        var task = application.BeginBackgroundTask(name, expire);
        return task == UIApplication.BackgroundTaskInvalid ? null : () =>
        {
            Dispatcher.UIThread.VerifyAccess();
            application.EndBackgroundTask(task);
        };
    }

    internal static UIViewController CurrentController() =>
        (UIApplication.SharedApplication.Delegate as AppDelegate)?.Window?.RootViewController
        ?? throw new InvalidOperationException("iOS 页面尚未就绪。");

    [Export("applicationDidReceiveMemoryWarning:")]
    public void ReceiveMemoryWarning(UIApplication application)
    {
        MobileApp.ReportMemoryPressure();
    }

    [Export("applicationDidBecomeActive:")]
    public void OnActivated(UIApplication application)
    {
        MobileApp.NotifyVolumesChanged();
        MobileApp.RefreshStoreMembership();
    }

    [Export("applicationDidEnterBackground:")]
    public async void EnteredBackground(UIApplication application)
    {
        try { await LongOperation.RunAsync("Litograph.SaveDraft", MobileApp.SuspendAsync, CancellationToken.None); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { NSLog("Background save: " + ex.GetType().Name); }
    }
    [Export("applicationWillTerminate:")]
    public async void Terminating(UIApplication application)
    {
        try { await MobileApp.ShutdownAsync(); }
        catch (Exception ex) { NSLog("Application shutdown: " + ex.GetType().Name); }
    }
    private static void NSLog(string message) => Console.WriteLine("Litograph: " + message);
}
