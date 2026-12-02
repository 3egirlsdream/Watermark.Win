using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.MobileUI;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileSafeAreaTests
{
    [Theory]
    [InlineData(-12, 0)]
    [InlineData(double.NaN, 0)]
    [InlineData(double.PositiveInfinity, 0)]
    [InlineData(double.NegativeInfinity, 0)]
    [InlineData(72, 72)]
    [InlineData(4096, 4096)]
    public void Insets_RejectInvalidValuesAndRetainFiniteDeviceValues(double value, double expected)
        => Assert.Equal(expected, MobileSafeArea.NormalizeInset(value));

    [Fact]
    public void Insets_NormalizeEveryEdgeIndependently()
        => Assert.Equal(new Thickness(0, 72, 12, 48), MobileSafeArea.Normalize(new(double.NaN, 72, 12, 48)));

    [AvaloniaTheory]
    [InlineData(393, 851, 48)]
    [InlineData(932, 430, 48)]
    [InlineData(430, 932, 66)]
    public void NavigationAndSheets_ReserveTheWholeSystemInset(int width, int height, int bottom)
    {
        var page = new InsetPage();
        using var shell = new MobileShell(_ => page);
        var window = new Window { Width = width, Height = height, Content = shell };
        window.Show();
        try
        {
            shell.ApplySafeArea(new(8, 72, 12, bottom)); window.UpdateLayout();
            var create = shell.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "创作");
            var navigation = create.GetVisualAncestors().OfType<Border>().First();
            Assert.Equal(bottom, navigation.Padding.Bottom);
            Assert.Equal(width >= 720 ? height : 74 + bottom, navigation.Bounds.Height);
            Assert.True(create.TranslatePoint(new(0, create.Bounds.Height), window)!.Value.Y <= height - bottom);
            Assert.Equal(new Thickness(8, 72, 12, width >= 720 ? bottom : 0), page.Safe);
            var sheet = shell.Dialogs.Show<bool>(new TextBox()); window.UpdateLayout();
            var frame = Assert.Single(shell.Dialogs.GetVisualDescendants().OfType<Border>(), border => border.Child is TextBox);
            Assert.Equal(bottom, frame.Padding.Bottom);
            Assert.Equal(72, shell.Dialogs.Margin.Top);
            sheet.Close(false);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false, 58)]
    [InlineData(true, 48)]
    public void CropControls_ReserveTheAndroidThreeButtonNavigationHeight(bool wide, int expected)
    {
        using var controls = new MobileCropControls();
        controls.SetLayout(wide, 48);
        Assert.Equal(expected, Assert.IsType<Border>(controls.Content).Padding.Bottom);
    }

    private sealed class InsetPage : Border, IMobileSafeAreaAware
    {
        public Thickness Safe { get; private set; }
        public void ApplySafeArea(Thickness padding) => Safe = padding;
    }

    [AvaloniaFact]
    public void PhoneSeparator_RemainsVisibleInsideTheOriginalBarGeometry()
    {
        using var shell = new MobileShell(_ => new InsetPage());
        var window = new Window { Width = 393, Height = 851, Content = shell };
        window.Show();
        try
        {
            shell.ApplySafeArea(new(0, 24, 0, 48)); window.UpdateLayout();
            var navigation = Assert.Single(shell.GetVisualDescendants().OfType<Border>(), border => AutomationProperties.GetAutomationId(border) == "mobile-app-navigation");
            using var raster = new RenderTargetBitmap(new PixelSize(393, 122)); raster.Render(navigation);
            using var bytes = new MemoryStream(); raster.Save(bytes); bytes.Position = 0;
            using var pixels = SKBitmap.Decode(bytes);
            var line = pixels.GetPixel(2, 0); var fill = pixels.GetPixel(2, 2);
            Assert.Equal(SKColor.Parse("#FAFBFD"), fill);
            Assert.True(line.Red < fill.Red && line.Green < fill.Green && line.Blue < fill.Blue);
            Assert.Equal(fill, pixels.GetPixel(2, 121));
            Assert.Equal(new Thickness(12, 4, 12, 48), navigation.Padding);
        }
        finally { window.Close(); }
    }
}
