using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using System.Reflection;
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

    [Fact]
    public void Subscribe_ReappliesSafeAreaWhenRenderScalingUpdatesWithoutSafeAreaChanged()
    {
        var proxy = FakeInsetsManager.Create();
        var insets = (FakeInsetsManager)proxy;
        var scaling = 1.0;
        insets.SetPhysicalInsets(new Thickness(0, 135, 0, 66), () => scaling);
        EventHandler? scalingChanged = null;
        EventHandler? layoutUpdated = null;
        var applied = new List<Thickness>();

        using (var subscription = MobileSafeArea.Subscribe(
            proxy,
            () => scaling,
            h => scalingChanged += h,
            h => scalingChanged -= h,
            h => layoutUpdated += h,
            h => layoutUpdated -= h,
            applied.Add))
        {
            Assert.True(insets.DisplayEdgeToEdgePreference);
            Assert.Equal([new Thickness(0, 135, 0, 66)], applied);

            // Simulate Avalonia 12.2 Android SurfaceChanged updating RenderScaling from 1.0 to 3.0
            // without AndroidInsetsManager emitting SafeAreaChanged.
            scaling = 3.0;
            scalingChanged?.Invoke(null, EventArgs.Empty);
            Assert.Equal(new Thickness(0, 45, 0, 22), applied[^1]);
            Assert.Equal(2, applied.Count);

            // LayoutUpdated with unchanged scaling should not redundantly reapply.
            layoutUpdated?.Invoke(null, EventArgs.Empty);
            Assert.Equal(2, applied.Count);

            // LayoutUpdated after a scaling change should also refresh SafeAreaPadding.
            scaling = 2.0;
            layoutUpdated?.Invoke(null, EventArgs.Empty);
            Assert.Equal(new Thickness(0, 67.5, 0, 33), applied[^1]);
            Assert.Equal(3, applied.Count);
        }

        Assert.Null(scalingChanged);
        Assert.Null(layoutUpdated);
        insets.RaiseSafeAreaChanged(new Thickness(0, 20, 0, 10));
        Assert.Equal(3, applied.Count);
    }

    private sealed class InsetPage : Border, IMobileSafeAreaAware
    {
        public Thickness Safe { get; private set; }
        public void ApplySafeArea(Thickness padding) => Safe = padding;
    }

    // Avalonia's reference assembly marks IInsetsManager as not client-implementable.
    // DispatchProxy builds the test double at runtime, outside that compile-time guard.
    private class FakeInsetsManager : DispatchProxy
    {
        private Thickness physical;
        private Func<double> getScaling = () => 1.0;
        private bool? isSystemBarVisible;
        private bool displayEdgeToEdgePreference;
        private global::Avalonia.Media.Color? systemBarColor;
        private EventHandler<SafeAreaChangedArgs>? safeAreaChanged;

        public bool DisplayEdgeToEdgePreference => displayEdgeToEdgePreference;

        public static IInsetsManager Create() => DispatchProxy.Create<IInsetsManager, FakeInsetsManager>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            "get_IsSystemBarVisible" => isSystemBarVisible,
            "set_IsSystemBarVisible" => isSystemBarVisible = (bool?)args![0],
            "get_DisplayEdgeToEdgePreference" => displayEdgeToEdgePreference,
            "set_DisplayEdgeToEdgePreference" => displayEdgeToEdgePreference = (bool)args![0]!,
            "get_DisplaysEdgeToEdge" => displayEdgeToEdgePreference,
            "get_SafeAreaPadding" => new Thickness(physical.Left / getScaling(), physical.Top / getScaling(),
                physical.Right / getScaling(), physical.Bottom / getScaling()),
            "get_SystemBarColor" => systemBarColor,
            "set_SystemBarColor" => systemBarColor = (global::Avalonia.Media.Color?)args![0],
            "add_SafeAreaChanged" => Add((EventHandler<SafeAreaChangedArgs>)args![0]!),
            "remove_SafeAreaChanged" => Remove((EventHandler<SafeAreaChangedArgs>)args![0]!),
            _ => throw new NotSupportedException(targetMethod?.Name)
        };

        private object? Add(EventHandler<SafeAreaChangedArgs> handler) { safeAreaChanged += handler; return null; }
        private object? Remove(EventHandler<SafeAreaChangedArgs> handler) { safeAreaChanged -= handler; return null; }

        public void SetPhysicalInsets(Thickness rawPixels, Func<double> scalingProvider)
        {
            physical = rawPixels;
            getScaling = scalingProvider;
        }

        public void RaiseSafeAreaChanged(Thickness padding)
            => safeAreaChanged?.Invoke(this, new SafeAreaChangedArgs(padding));
    }

}
