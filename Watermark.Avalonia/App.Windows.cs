using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Watermark.Avalonia;

public sealed partial class App
{
    [SupportedOSPlatform("windows")]
    private static void ConfigureWindowsWorkbench(PhotoWorkspaceWindow window)
    {
        window.Title = "轻影 Litograph";
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        using var icon = AssetLoader.Open(new Uri($"avares://{typeof(App).Assembly.GetName().Name}/Assets/app.ico"));
        window.Icon = new WindowIcon(icon);
    }
}
