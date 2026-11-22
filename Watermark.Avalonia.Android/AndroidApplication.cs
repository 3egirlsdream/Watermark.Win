using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Android;

public sealed class AndroidApplication : global::Avalonia.Application
{
    private MobileApplicationHost? host;
    private Task shutdown = Task.CompletedTask;
    public static WMSystemBackDispatcher Back { get; } = new();
    public override void Initialize()
    {
        Global.DeviceType = DeviceType.Andorid;
        AndroidFontFamilyMappings.Initialize();
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new StyleInclude(new Uri("avares://Watermark.NativeUI/")) { Source = new("avares://Watermark.NativeUI/NativeTheme.axaml") });
    }
    public override void OnFrameworkInitializationCompleted() { AttachActivity(); base.OnFrameworkInitializationCompleted(); }
    public static void PrepareActivity()
    {
        // Avalonia 11 creates the replacement view with MainView before releasing the old view.
        // Detach first so a retained application never has two visual parents during recreation.
        if (Current is AndroidApplication app && app.ApplicationLifetime is ISingleViewApplicationLifetime lifetime && app.host is not null)
            lifetime.MainView = null;
    }
    public static void AttachActivity()
    {
        if (Current is not AndroidApplication app || app.ApplicationLifetime is not ISingleViewApplicationLifetime lifetime) return;
        if (app.host is not null) { lifetime.MainView = app.host; return; }
        MobileApplicationHost? next = null; var previousShutdown = app.shutdown;
        next = new(async token =>
        {
            await previousShutdown.WaitAsync(token); token.ThrowIfCancellationRequested();
            Func<global::Avalonia.Controls.TopLevel> owner = next!.RequireTopLevel;
            return await MobileApplicationFactory.CreateAsync(new Watermark.Andorid.WMAndroidPhotoPicker(), new Watermark.Andorid.WMAndroidExportSink(),
                new Watermark.Avalonia.NativeExternalActions(owner), new AndroidUpdateHost(), new AndroidAlipayLauncher(), AndroidHostIdentity.Key,
                new AndroidCapabilities(), new Watermark.Avalonia.NativeDiagnosticReportExporter(owner), Back, new AndroidHapticFeedback());
        }, systemBack: () => { if (!Back.TryDispatch()) MainActivity.Require().MoveTaskToBack(true); });
        app.host = next; lifetime.MainView = next;
    }
    public static void ReleaseActivity()
    {
        if (Current is not AndroidApplication app || app.host is not { } old) return;
        app.host = null; if (app.ApplicationLifetime is ISingleViewApplicationLifetime lifetime) lifetime.MainView = null;
        old.Dispose(); app.shutdown = DrainAsync(app.shutdown, old.PendingDisposal);
        static async Task DrainAsync(Task previous, Task current)
        { try { await Task.WhenAll(previous, current); } catch (Exception ex) { global::Android.Util.Log.Warn("Litograph", "Application shutdown: " + ex.GetType().Name); } }
    }
    public static async Task SuspendAsync()
    {
        try { await global::Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(async () => { if (Current is AndroidApplication app && app.host?.ApplicationView is { } view) await view.SuspendAsync(); }); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { global::Android.Util.Log.Warn("Litograph", "Background save: " + ex.GetType().Name); }
    }
    private sealed class AndroidCapabilities : IWMHostCapabilities { public bool IsMacAppStore => false; }
}
