using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeImageWindowTests
{
    [AvaloniaFact]
    public async Task CommonImage_PreservesOriginal300pxContain_AndDecodesOnceUntilEscape()
    {
        var calls = 0; var bitmap = Pixels();
        await using var window = new NativeImageWindow("安卓版", "https://qr.example.test/image", (_, _) => { calls++; return Task.FromResult<Bitmap?>(bitmap); });
        window.Show(); await window.PendingLoad; window.UpdateLayout();
        try
        {
            Assert.Equal(300, window.Bounds.Width); Assert.Equal(300, window.Bounds.Height);
            Assert.False(window.CanResize);
            Assert.True(Assert.IsType<Grid>(window.Content).IsFocused);
            var image = Assert.Single(window.GetVisualDescendants().OfType<Image>());
            Assert.Same(bitmap, image.Source); Assert.Equal(Stretch.Uniform, image.Stretch);
            using var render = new RenderTargetBitmap(new PixelSize(300, 300)); render.Render(Assert.IsType<Grid>(window.Content));
            using var png = new MemoryStream(); render.Save(png); png.Position = 0; using var pixels = SKBitmap.Decode(png);
            Assert.Equal(SKColors.White, pixels.GetPixel(150, 10)); Assert.Equal(SKColors.Red, pixels.GetPixel(150, 150));
            window.UpdateLayout(); window.InvalidateVisual(); Assert.Equal(1, calls);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.False(window.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Closing_CancelsAndDrainsALateImage_WithoutPublishingDisposedPixels()
    {
        var late = new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously); CancellationToken token = default;
        var window = new NativeImageWindow("安卓版", "https://qr.example.test/late", (_, cancellation) => { token = cancellation; return late.Task; });
        window.Show(); var loading = window.PendingLoad;
        // A queued repeat click must not replace the task that owns the in-flight bitmap.
        Assert.Single(window.GetVisualDescendants().OfType<Button>()).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Same(loading, window.PendingLoad);
        var image = Assert.Single(window.GetVisualDescendants().OfType<Image>());
        window.Close(); Assert.True(token.IsCancellationRequested);
        var disposal = window.DisposeAsync().AsTask(); Assert.False(disposal.IsCompleted);
        var bitmap = Pixels(); late.SetResult(bitmap); await disposal;
        Assert.Null(image.Source);
        Assert.Equal(1, bitmap.DisposeCalls);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedImage_CanRetryThroughTheSameBoundedLoader(bool throws)
    {
        var calls = 0;
        await using var window = new NativeImageWindow("安卓版", "https://qr.example.test/retry", (_, _) =>
        { calls++; return calls == 1 ? throws ? Task.FromException<Bitmap?>(new IOException("offline")) : Task.FromResult<Bitmap?>(null) : Task.FromResult<Bitmap?>(Pixels()); });
        window.Show(); await window.PendingLoad; window.UpdateLayout();
        try
        {
            var retry = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "重新加载图片");
            Assert.True(retry.IsEffectivelyVisible); Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "图片加载失败，请重试。");
            retry.Focus(); Assert.True(retry.IsFocused);
            retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await window.PendingLoad; window.UpdateLayout();
            Assert.Equal(2, calls); Assert.False(retry.IsEffectivelyVisible);
            Assert.NotNull(Assert.Single(window.GetVisualDescendants().OfType<Image>()).Source);
            Assert.True(Assert.IsType<Grid>(window.Content).IsFocused);
        }
        finally { window.Close(); }
    }

    internal static TrackingBitmap Pixels()
    {
        using var pixels = new SKBitmap(400, 200); pixels.Erase(SKColors.Red);
        using var data = pixels.Encode(SKEncodedImageFormat.Png, 100); using var stream = new MemoryStream(data.ToArray()); return new TrackingBitmap(stream);
    }
    internal sealed class TrackingBitmap(Stream stream) : Bitmap(stream)
    {
        public int DisposeCalls { get; private set; }
        public override void Dispose() { DisposeCalls++; base.Dispose(); }
    }
}
