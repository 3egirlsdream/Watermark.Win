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
            var workbench = new PhotoWorkspaceWindow();
            if (OperatingSystem.IsWindows())
                workbench.Opened += async (_, _) => await workbench.CheckStartupUpdateAsync(DateTime.Today);
            desktop.MainWindow = workbench;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
