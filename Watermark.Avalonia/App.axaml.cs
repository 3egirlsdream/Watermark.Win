using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Watermark.Avalonia.Platforms.MacOS;

namespace Watermark.Avalonia;

public sealed partial class App : Application
{
    private Action? macShowAboutAction;
    private Action? macOpenPreferencesAction;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        if (OperatingSystem.IsMacOS())
            EnsureMacApplicationMenu();
        if (OperatingSystem.IsWindows())
            AddWindowsWindowIconStyle();
    }

    internal void EnsureMacApplicationMenu()
    {
        if (!OperatingSystem.IsMacOS() || NativeMenu.GetMenu(this) is not null)
            return;

        // Avalonia exports the macOS application menu right after Initialize() and does not
        // observe later NativeMenu.MenuProperty replacements on Application.
        NativeMenu.SetMenu(this, ApplicationMenu.Create(new MacApplicationMenuActions(
            ShowAbout: () => macShowAboutAction?.Invoke(),
            OpenPreferences: () => macOpenPreferencesAction?.Invoke(),
            HideApplication: HideMacApplication,
            HideOtherApplications: HideOtherMacApplications,
            ShowAllApplications: UnhideAllMacApplications,
            QuitApplication: () => (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown())));
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (desktop.Args is { Length: > 0 } args &&
                Array.Exists(args, static a => string.Equals(a, "--folder-preview", StringComparison.OrdinalIgnoreCase)))
            {
                if (OperatingSystem.IsMacOS())
                    SetMacApplicationIcon();
                desktop.MainWindow = new FrostedFolderPreviewWindow();
                base.OnFrameworkInitializationCompleted();
                return;
            }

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
                macShowAboutAction = workbench.ShowAboutFromMenu;
                macOpenPreferencesAction = workbench.OpenPreferencesFromMenu;
                EnsureMacApplicationMenu();
                NativeMenu.SetMenu(workbench, ApplicationMenu.CreateMainMenu(
                    workbench.CreateMacMenuActions(ArrangeMacWindowsInFront),
                    NativeDesktopUpdateHost.IsStoreBuild));
            }
            desktop.MainWindow = workbench;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
