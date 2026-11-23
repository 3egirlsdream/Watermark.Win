using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

/// <summary>The original 300px common-image dialog, with bounded loading and owned bitmap lifetime.</summary>
public sealed class NativeImageWindow : Window, IAsyncDisposable
{
    private readonly NativeMarketImageCache images;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Image image = new() { Stretch = Stretch.Uniform };
    private readonly Grid body = new() { Background = Brushes.White, Focusable = true };
    private readonly StackPanel state = new() { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock status = new() { Text = "正在加载图片…", TextAlignment = TextAlignment.Center, FontSize = 12 };
    private readonly Button retry = new() { Content = "重新加载", IsVisible = false };
    private bool closed, loading;
    private Task? disposal;
    public string ImageUrl { get; }
    public Task PendingLoad { get; private set; } = Task.CompletedTask;

    public NativeImageWindow(string title, string url, Func<string, CancellationToken, Task<Bitmap?>>? loader = null)
    {
        Title = title; ImageUrl = url; Width = Height = 300; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = Brushes.White;
        images = new(loader, maximumBytes: 4 * 1024 * 1024, decodeWidth: 300, maximumCachedPreviews: 1);
        AutomationProperties.SetName(image, title + "图片"); AutomationProperties.SetName(retry, "重新加载图片");
        state.Children.Add(status); state.Children.Add(retry);
        body.Children.Add(image); body.Children.Add(state); Content = body;
        // A loaded image has no focusable child. Keep a keyboard target so Esc
        // also reaches this dialog in a real native window, not only headless tests.
        Opened += (_, _) => { body.Focus(); StartLoading(); }; retry.Click += (_, _) => StartLoading();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        Closed += (_, _) => { Stop(); _ = DisposeAsync(); };
    }

    private void StartLoading()
    {
        if (!closed && !loading) PendingLoad = LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (closed || loading) return;
        var restoreFocus = retry.IsFocused;
        loading = true; status.Text = "正在加载图片…"; state.IsVisible = true; retry.IsVisible = false;
        if (restoreFocus) body.Focus();
        try
        {
            images.Clear();
            var bitmap = await images.GetAsync(ImageUrl, lifetime.Token);
            if (closed) return;
            image.Source = bitmap; state.IsVisible = bitmap is null;
            if (bitmap is null) { status.Text = "图片加载失败，请重试。"; retry.IsVisible = true; }
        }
        catch (OperationCanceledException) when (closed) { }
        catch { if (!closed) { status.Text = "图片加载失败，请重试。"; retry.IsVisible = true; } }
        finally { loading = false; }
    }

    private void Stop()
    {
        if (closed) return; closed = true; image.Source = null; lifetime.Cancel(); images.Dispose();
    }
    public ValueTask DisposeAsync()
    {
        if (disposal is null) { Stop(); disposal = DrainAsync(); }
        return new(disposal);
    }
    private async Task DrainAsync()
    {
        try { await PendingLoad; }
        finally { lifetime.Dispose(); }
    }
}
