using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia;

/// <summary>Owns the common image, retry controls and the bounded loader.</summary>
internal sealed class NativeCommonImageSurface
{
    private readonly string url;
    private readonly NativeMarketImageCache images;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Image image = new() { Stretch = Stretch.Uniform };
    private readonly StackPanel state = new() { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock status = new() { Text = "正在加载图片…", TextAlignment = TextAlignment.Center, FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly Button retry = new() { Content = "重新加载", HorizontalAlignment = HorizontalAlignment.Center, IsVisible = false };
    private bool stopped, loading;
    private Task? disposal;
    public Grid View { get; } = new() { Height = 300, Background = Brushes.White, Focusable = true, UseLayoutRounding = false };
    public Task PendingLoad { get; private set; } = Task.CompletedTask;

    public NativeCommonImageSurface(string title, string url, Func<string, CancellationToken, Task<Bitmap?>>? loader)
    {
        this.url = url;
        // Keep the original 400px PNG samples for high-DPI display and let Image size the view.
        images = new(loader, maximumBytes: 4 * 1024 * 1024, decodeWidth: 400, maximumCachedPreviews: 1);
        AutomationProperties.SetName(image, title + "图片");
        AutomationProperties.SetAutomationId(image, "desktop-common-image-bitmap");
        AutomationProperties.SetName(retry, "重新加载图片");
        state.Children.Add(status);
        state.Children.Add(retry);
        View.Children.Add(image);
        View.Children.Add(state);
        View.AttachedToVisualTree += (_, _) => StartLoading();
        retry.Click += (_, _) => StartLoading();
    }

    private void StartLoading()
    {
        if (!stopped && !loading && image.Source is null) PendingLoad = LoadAsync();
    }

    private async Task LoadAsync()
    {
        var restoreFocus = retry.IsFocused;
        loading = true;
        status.Text = "正在加载图片…";
        state.IsVisible = true;
        retry.IsVisible = false;
        if (restoreFocus) View.Focus();
        try
        {
            images.Clear();
            var bitmap = await images.GetAsync(url, lifetime.Token);
            if (stopped) return;
            image.Source = bitmap;
            state.IsVisible = bitmap is null;
            if (bitmap is null) ShowFailure();
        }
        catch (OperationCanceledException) when (stopped) { }
        catch { if (!stopped) ShowFailure(); }
        finally { loading = false; }
    }

    private void ShowFailure()
    {
        status.Text = "图片加载失败，请重试。";
        retry.IsVisible = true;
    }

    public Task StopAsync()
    {
        if (disposal is not null) return disposal;
        stopped = true;
        image.Source = null;
        lifetime.Cancel();
        images.Dispose();
        return disposal = DrainAsync();
    }

    private async Task DrainAsync()
    {
        try { await PendingLoad; }
        finally { lifetime.Dispose(); }
    }
}
