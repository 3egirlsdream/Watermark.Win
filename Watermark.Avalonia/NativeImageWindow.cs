using Avalonia.Input;
using Avalonia.Media.Imaging;

namespace Watermark.Avalonia;

/// <summary>Standalone MacExplorer/FKFinder DialogWindow host for the common image presentation.</summary>
public sealed class NativeImageWindow : DesktopDialogWindow, IAsyncDisposable
{
    private readonly NativeCommonImageSurface surface;
    public string ImageUrl { get; }
    public Task PendingLoad => surface.PendingLoad;

    public NativeImageWindow(string title, string url, Func<string, CancellationToken, Task<Bitmap?>>? loader = null)
    {
        Title = title;
        ImageUrl = url;
        Width = 332;
        Height = 368;
        surface = new NativeCommonImageSurface(title, url, loader);
        Content = surface.View;
        Opened += (_, _) => surface.View.Focus();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        Closed += (_, _) => _ = DisposeAsync();
    }

    public ValueTask DisposeAsync() => new(surface.StopAsync());
}
