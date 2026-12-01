using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Watermark.Avalonia;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            NativeApplicationPaths.Initialize();
            if (OperatingSystem.IsMacOS())
                SetMacApplicationIcon();

            var windows = OperatingSystem.IsWindows();
            var workbench = new PhotoWorkspaceWindow(resumeRecentOnStartup: windows || OperatingSystem.IsMacOS());
            if (windows)
            {
                ConfigureWindowsWorkbench(workbench);
                workbench.Opened += async (_, _) => await workbench.CheckStartupUpdateAsync(DateTime.Today);
            }
            desktop.MainWindow = workbench;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
