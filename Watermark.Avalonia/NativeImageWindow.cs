using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Watermark.Avalonia;

/// <summary>Standalone host for the common image presentation.</summary>
public sealed class NativeImageWindow : Window, IAsyncDisposable
{
    private readonly NativeCommonImageSurface surface;
    public string ImageUrl { get; }
    public Task PendingLoad => surface.PendingLoad;

    public NativeImageWindow(string title, string url, Func<string, CancellationToken, Task<Bitmap?>>? loader = null)
    {
        Title = title; ImageUrl = url; Width = Height = 300; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Brushes.White;
        surface = new NativeCommonImageSurface(title, url, loader);
        Content = surface.View;
        Opened += (_, _) => surface.View.Focus();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        Closed += (_, _) => _ = DisposeAsync();
    }

    public ValueTask DisposeAsync() => new(surface.StopAsync());
}
