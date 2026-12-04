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
        using var shell = new MobilePageNavigator(page);
        var window = new Window { Width = width, Height = height, Content = shell };
        window.Show();
        try
        {
            shell.ApplySafeArea(new(8, 72, 12, bottom)); window.UpdateLayout();
            Assert.Equal(new Thickness(8, 72, 12, bottom), page.Safe);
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

}
