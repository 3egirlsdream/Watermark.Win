using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Watermark.Avalonia.Platforms.MacOS;

namespace Watermark.Avalonia;

public sealed partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        if (OperatingSystem.IsWindows())
            AddWindowsWindowIconStyle();
    }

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
            if (windows || (mac && !NativeDesktopUpdateHost.IsStoreBuild))
                workbench.Opened += async (_, _) => await workbench.CheckStartupUpdateAsync();
            if (windows || mac)
                workbench.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (mac)
            {
                workbench.Title = "轻影 Litograph";
                NativeMenu.SetMenu(this, ApplicationMenu.Create(new MacApplicationMenuActions(
                    ShowAbout: workbench.ShowAboutFromMenu,
                    OpenPreferences: workbench.OpenPreferencesFromMenu,
                    HideApplication: HideMacApplication,
                    HideOtherApplications: HideOtherMacApplications,
                    ShowAllApplications: UnhideAllMacApplications,
                    QuitApplication: () => desktop.Shutdown())));
                NativeMenu.SetMenu(workbench, ApplicationMenu.CreateMainMenu(
                    workbench.CreateMacMenuActions(ArrangeMacWindowsInFront),
                    NativeDesktopUpdateHost.IsStoreBuild));
            }
            desktop.MainWindow = workbench;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
