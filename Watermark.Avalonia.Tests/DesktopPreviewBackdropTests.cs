using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopPreviewBackdropTests
{
    [AvaloniaTheory]
    [InlineData(1)][InlineData(2)]
    public void LoadingCard_BlursOnlyItsBackdropAtTheOriginalCssSigma(int scale)
    {
        using var bitmap = Stripes();
        var image = new Image { Source = bitmap, Stretch = Stretch.Fill };
        using var view = new DesktopPreviewControls(image, new Control { IsVisible = false }, new Control { IsVisible = false });
        var window = new Window { Content = view, Width = 660, Height = 650 };
        window.Show(); view.Present("one", true, "模板预览", false, false, true); window.UpdateLayout();
        try
        {
            using var original = Render(view, scale);
            view.Present("one", true, "模板预览", true, false, true); window.UpdateLayout();
            using var actual = Render(view, scale);
            var card = Id(view, "desktop-preview-busy"); var origin = card.TranslatePoint(default, view)!.Value;
            Assert.Equal(72, card.Bounds.Width); Assert.Equal(68.5, card.Bounds.Height);
            using var expected = new SKBitmap(actual.Info);
            using (var canvas = new SKCanvas(expected))
            using (var blur = SKImageFilter.CreateBlur(10 * scale, 10 * scale, SKShaderTileMode.Clamp))
            using (var paint = new SKPaint { ImageFilter = blur })
            {
                canvas.DrawBitmap(original, 0, 0, paint);
                using var tint = new SKPaint { Color = new SKColor(255, 255, 255, 224) };
                canvas.DrawRect(new SKRect(0, 0, expected.Width, expected.Height), tint);
            }
            var differences = new List<int>();
            // These pixels are inside the card but outside its spinner, text and rounded edge.
            for (var y = 12; y <= 50; y += 3)
            {
                var x = (int)((origin.X + 8) * scale); var py = (int)((origin.Y + y) * scale);
                var a = actual.GetPixel(x, py); var e = expected.GetPixel(x, py);
                Assert.InRange(Math.Abs(a.Red - e.Red), 0, 2);
                var unfiltered = original.GetPixel(x, py).Red * 31 / 255 + 224;
                differences.Add(Math.Abs(a.Red - unfiltered));
            }
            Assert.True(differences.Max() >= 8, "The card must filter its backdrop, rather than only tinting sharp stripes.");
            Assert.Equal(original.GetPixel(100 * scale, 500 * scale), actual.GetPixel(100 * scale, 500 * scale));
            Assert.True(Frames(view) > 0); Assert.Same(bitmap, image.Source);
            // Remove only the foreground to verify the filter's rounded clip separately.
            var border = (Border)card; border.Width = 72; border.Height = 68.5;
            border.Background = Brushes.Transparent; border.BorderThickness = default; border.BoxShadow = default; border.Child = null;
            window.UpdateLayout(); using var filterOnly = Render(view, scale);
            foreach (var point in new[] { origin + new Vector(1, 1), origin + new Vector(-1, 20) })
                Assert.Equal(original.GetPixel((int)(point.X * scale), (int)(point.Y * scale)), filterOnly.GetPixel((int)(point.X * scale), (int)(point.Y * scale)));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task CompositedFrames_DoNotAccumulateCardPixels_AndStopWhenHiddenOrDisposed()
    {
        using var bitmap = Stripes(); var image = new Image { Source = bitmap, Stretch = Stretch.Fill };
        using var view = new DesktopPreviewControls(image, new Control { IsVisible = false }, new Control { IsVisible = false });
        view.Present("one", true, "模板预览", true, false, true);
        var parent = new Grid { Children = { view } }; var window = new Window { Content = parent, Width = 660, Height = 650 };
        window.Show(); window.UpdateLayout();
        try
        {
            await Tick(); using var first = Capture(window); var start = Frames(view);
            var card = Id(view, "desktop-preview-busy"); var p = card.TranslatePoint(new Point(8, 20), view)!.Value;
            for (var i = 0; i < 12; i++) { await Tick(); using var frame = Capture(window); Assert.Equal(first.GetPixel((int)p.X, (int)p.Y), frame.GetPixel((int)p.X, (int)p.Y)); }
            Assert.True(Frames(view) > start + 5);
            parent.IsVisible = false; await Tick(); var hidden = Frames(view); await Tick(); Assert.Equal(hidden, Frames(view));
            parent.IsVisible = true; await WaitForFrame(view, hidden); Assert.True(Frames(view) > hidden);
            view.Present("one", true, "模板预览", false, false, true); await Tick(); var idle = Frames(view); await Tick(); Assert.Equal(idle, Frames(view));
            view.Present("one", true, "模板预览", true, false, true); await WaitForFrame(view, idle); Assert.True(Frames(view) > idle);
            view.Dispose(); await Tick(); var disposed = Frames(view); await Tick(); Assert.Equal(disposed, Frames(view));
            Assert.Same(bitmap, image.Source); Assert.Equal(240, bitmap.PixelSize.Width);
        }
        finally { window.Close(); }
    }

    private static async Task Tick() { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); await Task.Delay(20); }
    private static async Task WaitForFrame(Control view, long previous)
    {
        // A headless render tick can run before the composition update for the visible card is submitted.
        var deadline = DateTime.UtcNow.AddSeconds(3);
        do { await Tick(); } while (Frames(view) <= previous && DateTime.UtcNow < deadline);
    }
    private static Control Id(Control root, string id) => root.GetVisualDescendants().OfType<Control>().Single(c => AutomationProperties.GetAutomationId(c) == id);
    private static long Frames(Control root) { var b = Id(root, "desktop-preview-backdrop"); return (long)b.GetType().GetProperty("Frames")!.GetValue(b)!; }
    private static SKBitmap Render(Control control, int scale)
    {
        using var target = new RenderTargetBitmap(new PixelSize((int)control.Bounds.Width * scale, (int)control.Bounds.Height * scale), new Vector(96 * scale, 96 * scale));
        target.Render(control); using var bytes = new MemoryStream(); target.Save(bytes); return SKBitmap.Decode(bytes.ToArray());
    }
    private static SKBitmap Capture(Window window)
    {
        using var target = window.CaptureRenderedFrame()!; using var bytes = new MemoryStream(); target.Save(bytes); return SKBitmap.Decode(bytes.ToArray());
    }
    private static Bitmap Stripes()
    {
        using var pixels = new SKBitmap(240, 160);
        for (var y = 0; y < pixels.Height; y++) for (var x = 0; x < pixels.Width; x++) pixels.SetPixel(x, y, (x / 2) % 2 == 0 ? SKColors.Black : SKColors.White);
        using var bytes = pixels.Encode(SKEncodedImageFormat.Png, 100); return new Bitmap(new MemoryStream(bytes.ToArray()));
    }
}
