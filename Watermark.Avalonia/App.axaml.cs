using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Watermark.Avalonia.Platforms.MacOS;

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
            var mac = OperatingSystem.IsMacOS();
            var workbench = new PhotoWorkspaceWindow { ShowStartupTour = true };
            if (windows)
            {
                ConfigureWindowsWorkbench(workbench);
                workbench.Opened += async (_, _) => await workbench.CheckStartupUpdateAsync(DateTime.Today);
            }
            else if (mac)
            {
                if (!NativeDesktopUpdateHost.IsStoreBuild)
                    workbench.Opened += async (_, _) => await workbench.CheckStartupUpdateAsync(DateTime.Today);
                workbench.Title = "轻影 Litograph";
                workbench.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                NativeMenu.SetMenu(this, ApplicationMenu.Create(
                    showMainWindow: () =>
                    {
                        if (!workbench.IsVisible) workbench.Show();
                        if (workbench.WindowState == WindowState.Minimized) workbench.WindowState = WindowState.Normal;
                        workbench.Activate();
                    },
                    openPreferences: () => workbench.OpenPreferencesFromMenu()));
            }
            desktop.MainWindow = workbench;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
