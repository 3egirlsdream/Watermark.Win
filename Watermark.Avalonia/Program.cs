using Avalonia;

namespace Watermark.Avalonia;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--version"])
        {
            Console.WriteLine(typeof(App).Assembly.GetName().Version!.ToString(3));
            return;
        }
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogFatal(e.ExceptionObject as Exception);
        try
        {
#if WATERMARK_NATIVE_AOT
            if (args is ["--verify-native-aot", var reportPath])
            {
                NativeAotSmoke.RunAsync(reportPath).GetAwaiter().GetResult();
                return;
            }
#endif
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            LogFatal(ex);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { DisableDefaultApplicationMenuItems = true })
            .LogToTrace();
#if WATERMARK_WINDOWS_UI_FONT
        if (OperatingSystem.IsWindows())
            WindowsUiFonts.Configure(builder);
#endif
        return builder;
    }

    private static void LogFatal(Exception? ex)
    {
        if (ex is null) return;
        try
        {
            var dir = Path.Combine(NativeApplicationPaths.DataRoot, "Cache", "diagnostics");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "fatal-startup.log"),
                $"[{DateTime.UtcNow:O}] {ex}{Environment.NewLine}");
        }
        catch
        {
        }
    }
}
