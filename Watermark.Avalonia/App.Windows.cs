using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Styling;

namespace Watermark.Avalonia;

public sealed partial class App
{
    private void AddWindowsWindowIconStyle()
    {
        using var icon = AssetLoader.Open(new Uri($"avares://{typeof(App).Assembly.GetName().Name}/Assets/app.ico"));
        Styles.Add(new Style(selector => selector.Is<Window>())
        {
            Setters = { new Setter(Window.IconProperty, new WindowIcon(icon)) }
        });
    }
}
