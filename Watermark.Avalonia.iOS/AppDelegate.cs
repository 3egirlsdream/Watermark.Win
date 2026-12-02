using Avalonia.iOS;
using Foundation;
using UIKit;
using Avalonia.Threading;

namespace Watermark.Avalonia.iOS;

[Register("AppDelegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<IOSApplication>
{
    [Export("applicationDidEnterBackground:")]
    public async void EnteredBackground(UIApplication application)
    {
        using var expiration = new CancellationTokenSource();
        nint task = UIApplication.BackgroundTaskInvalid;
        void Finish() { var active = Interlocked.Exchange(ref task, UIApplication.BackgroundTaskInvalid); if (active != UIApplication.BackgroundTaskInvalid) application.EndBackgroundTask(active); }
        task = application.BeginBackgroundTask("Litograph.SaveDraft", () => { try { expiration.Cancel(); } catch (ObjectDisposedException) { } finally { Finish(); } });
        try { await IOSApplication.SuspendAsync(expiration.Token); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { NSLog("Background save: " + ex.GetType().Name); }
        finally { await Dispatcher.UIThread.InvokeAsync(Finish); }
    }
    [Export("applicationWillTerminate:")]
    public async void Terminating(UIApplication application)
    {
        try { await IOSApplication.ShutdownAsync(); }
        catch (Exception ex) { NSLog("Application shutdown: " + ex.GetType().Name); }
    }
    private static void NSLog(string message) => Console.WriteLine("Litograph: " + message);
}
