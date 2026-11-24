using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTemplateMarketMotionTests
{
    [AvaloniaFact]
    public async Task CardAndDownload_InterpolateUsingTheOriginalCurveAndHonorKeyboardFocus()
    {
        using var reference = ReadReference();
        await using var fixture = await Fixture.OpenAsync(reference.RootElement);
        var card = fixture.Card;
        var download = fixture.Download;
        var recommend = fixture.Recommend;
        var fade = Assert.Single(download.Transitions!.OfType<DoubleTransition>());
        var slide = Assert.Single(download.Transitions!.OfType<TransformOperationsTransition>());
        var lift = Assert.Single(card.Transitions!.OfType<TransformOperationsTransition>());
        foreach (var transition in card.Transitions!.Concat(download.Transitions!).Concat(recommend.Transitions!).Cast<TransitionBase>())
            Assert.Equal(TimeSpan.FromMilliseconds(140), transition.Duration);
        foreach (var direction in new[] { "enter", "leave" })
        {
            var enter = direction == "enter";
            foreach (var step in reference.RootElement.GetProperty(direction).EnumerateArray())
            {
                var fraction = step.GetProperty("time").GetDouble() / 140;
                var opacity = fade.Easing.Ease(fraction);
                var move = slide.Easing.Ease(fraction);
                var cardLift = lift.Easing.Ease(fraction);
                Assert.InRange(Math.Abs((enter ? opacity : 1 - opacity) - step.GetProperty("opacity").GetDouble()), 0, .001);
                Assert.InRange(Math.Abs(4 * (enter ? 1 - move : move) - step.GetProperty("downloadY").GetDouble()), 0, .004);
                Assert.InRange(Math.Abs(-(enter ? cardLift : 1 - cardLift) - step.GetProperty("cardY").GetDouble()), 0, .001);
            }
        }

        Assert.Equal(0, download.Opacity);
        fixture.HoverCard();
        await UntilAsync(() => download.Opacity is > 0 and < 1);
        Assert.InRange(download.RenderTransform!.Value.M32, 0, 4);
        await UntilAsync(() => download.Opacity == 1 && card.RenderTransform!.Value.M32 == -1);
        Assert.Equal(0, download.RenderTransform!.Value.M32);
        Assert.Equal(Color.Parse("#B9D1EF"), Assert.IsAssignableFrom<ISolidColorBrush>(card.BorderBrush).Color);
        Assert.Equal(22, card.BoxShadow[0].Blur);

        fixture.LeaveCard();
        await UntilAsync(() => download.Opacity == 0 && card.RenderTransform!.Value.M32 == 0);
        Assert.Equal(4, download.RenderTransform!.Value.M32);
        Assert.Equal(Color.Parse("#DFE4EA"), Assert.IsAssignableFrom<ISolidColorBrush>(card.BorderBrush).Color);
        Assert.True(download.Focus(NavigationMethod.Tab));
        await UntilAsync(() => download.Opacity == 1);
        Assert.Equal(0, card.RenderTransform!.Value.M32);
        Assert.True(fixture.Search.Focus(NavigationMethod.Tab));
        await UntilAsync(() => download.Opacity == 0);
        Assert.Same(fixture.Stripes, fixture.Picture.Source);
        Assert.Equal(1, fixture.Loads);
    }

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task OverlayButtons_FilterOnlyTheirRoundedBackdropAndFadeAsAGroup(int scale)
    {
        using var reference = ReadReference();
        await using var fixture = await Fixture.OpenAsync(reference.RootElement, scale);
        var download = fixture.Download;
        var recommend = fixture.Recommend;
        var downloadBlur = Find(download, "market-button-backdrop");
        var recommendBlur = Find(recommend, "market-button-backdrop");
        using var idle = Render(fixture.Surface);
        Assert.Equal(0, Frames(downloadBlur));
        Assert.True(Frames(recommendBlur) > 0);
        fixture.HoverCard();
        await UntilAsync(() => download.Opacity == 1 && fixture.Card.RenderTransform!.Value.M32 == -1);
        using var shown = Render(fixture.Surface);
        Assert.True(Frames(downloadBlur) > 0);
        var stable = fixture.Picture.TranslatePoint(new Point(10, 20), fixture.View)!.Value;
        Assert.Equal(idle.GetPixel((int)(stable.X * scale), (int)(stable.Y * scale)), shown.GetPixel((int)(stable.X * scale), (int)(stable.Y * scale)));

        var pixels = reference.RootElement.GetProperty("pixels");
        foreach (var (key, button) in new[] { ("download", download), ("recommend", recommend) })
        {
            var origin = button.TranslatePoint(default, fixture.View)!.Value;
            var channels = ReadPixels(shown, origin, pixels.GetProperty(key), scale);
            var expected = pixels.GetProperty(key).EnumerateArray().Select(p => p.GetProperty("hover").GetInt32()).ToArray();
            Assert.All(channels.Zip(expected), pair => Assert.InRange(Math.Abs(pair.First.Red - pair.Second), 0, 4));
            Assert.All(channels, color => Assert.Equal(color.Red, color.Green));
            var phase = ReadPixels(idle, origin, pixels.GetProperty(key), scale);
            if (key == "download") Assert.True(phase.Max(color => color.Red) - phase.Min(color => color.Red) >= 240);
        }

        var downloadOrigin = download.TranslatePoint(default, fixture.View)!.Value;
        download.Transitions = null;
        download.Opacity = .5;
        using var half = Render(fixture.Surface);
        var positions = pixels.GetProperty("download");
        var actualHalf = ReadPixels(half, downloadOrigin, positions, scale);
        var opaque = ReadPixels(shown, downloadOrigin, positions, scale);
        var background = ReadPixels(idle, downloadOrigin, positions, scale);
        for (var i = 0; i < actualHalf.Length; i++)
            Assert.InRange(Math.Abs(actualHalf[i].Red - (opaque[i].Red + background[i].Red) / 2d), 0, 2);

        download.ClearValue(Visual.OpacityProperty);
        fixture.LeaveCard();
        await UntilAsync(() => download.Opacity == 0);
        var sampled = Frames(downloadBlur);
        using var left = Render(fixture.Surface);
        Assert.Equal(sampled, Frames(downloadBlur));
        Assert.Equal(background, ReadPixels(left, downloadOrigin, positions, scale));
        Assert.Same(fixture.Stripes, fixture.Picture.Source);
        Assert.Equal(1, fixture.Loads);
    }

    private static JsonDocument ReadReference()
    {
        using var stream = typeof(DesktopTemplateMarketMotionTests).Assembly.GetManifestResourceStream(
            "Watermark.Avalonia.Tests.Fixtures.DesktopTemplateMarketMotionBaseline.json")!;
        return JsonDocument.Parse(stream);
    }

    private static SKColor[] ReadPixels(SKBitmap bitmap, Point origin, JsonElement positions, int scale) => positions.EnumerateArray()
        .Select(p => bitmap.GetPixel((int)((origin.X + p.GetProperty("x").GetInt32()) * scale),
            (int)((origin.Y + p.GetProperty("y").GetInt32()) * scale))).ToArray();

    private static Control Find(Control root, string id) => root.GetVisualDescendants().OfType<Control>()
        .Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static long Frames(Control control) => (long)control.GetType().GetProperty("Frames")!.GetValue(control)!;

    private static async Task UntilAsync(Func<bool> predicate)
    {
        var timeout = DateTime.UtcNow.AddSeconds(3);
        while (!predicate() && DateTime.UtcNow < timeout)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(8);
        }
        Assert.True(predicate());
    }

    private static SKBitmap Render(Control control)
    {
        using var target = new RenderTargetBitmap(new PixelSize((int)control.Bounds.Width, (int)control.Bounds.Height));
        target.Render(control);
        using var bytes = new MemoryStream();
        target.Save(bytes);
        return SKBitmap.Decode(bytes.ToArray());
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public Window Window { get; private init; } = null!;
        public Control Surface { get; private init; } = null!;
        public TemplateMarketControls View { get; private init; } = null!;
        public Bitmap Stripes { get; private init; } = null!;
        public int Loads { get; private set; }
        public Border Card => (Border)Find(View, "market-card");
        public Button Download => (Button)Find(Card, "market-download");
        public Button Recommend => (Button)Find(Card, "market-recommend");
        public TextBox Search => (TextBox)Find(View, "market-input");
        public Image Picture => Card.GetVisualDescendants().OfType<Image>().Single();

        public static async Task<Fixture> OpenAsync(JsonElement sample, int scale = 1)
        {
            using var image = new SKBitmap(240, 180);
            using (var canvas = new SKCanvas(image))
            using (var brush = new SKPaint { Color = SKColors.Black })
            {
                canvas.Clear(SKColors.White);
                for (var x = 0; x < image.Width; x += 32) canvas.DrawRect(x, 0, 16, 180, brush);
            }
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            using var bytes = new MemoryStream(png.ToArray());
            var stripes = new Bitmap(bytes);
            var service = DispatchProxy.Create<IWMTemplateMarketplaceService, DesktopTemplateMarketTests.ReferenceMarket>();
            Fixture? fixture = null;
            var view = new TemplateMarketControls(service, _ => false, () => true, (_, _) =>
            {
                fixture!.Loads++;
                return Task.FromResult<Bitmap?>(stripes);
            });
            var width = sample.GetProperty("viewport").GetDouble();
            // A layout scale exercises the same device matrix without the immediate
            // renderer's separate DPI transform in its box-shadow drawing path.
            var surface = new LayoutTransformControl { Child = view, LayoutTransform = new ScaleTransform(scale, scale) };
            var window = new Window { Width = (width - 154) * scale, Height = 581 * scale, Content = surface };
            fixture = new Fixture { Window = window, Surface = surface, View = view, Stripes = stripes };
            view.SetDesktopViewportWidth(width);
            try
            {
                window.Show();
                await view.ActivateAsync(WMTemplateMarketCategory.Recommended, "市场动效样本");
                window.UpdateLayout();
                await UntilAsync(() => ReferenceEquals(fixture.Picture.Source, stripes));
                Assert.Equal(sample.GetProperty("previewWidth").GetDouble(), Find(view, "market-preview").Bounds.Width, 5);
                return fixture;
            }
            catch { await fixture.DisposeAsync(); throw; }
        }

        public void HoverCard() => Window.MouseMove(Card.TranslatePoint(new Point(75, 40), Window)!.Value);
        public void LeaveCard() => Window.MouseMove(View.TranslatePoint(new Point(400, 75), Window)!.Value);

        public async ValueTask DisposeAsync()
        {
            await View.DisposeAsync();
            Window.Close();
        }
    }
}
