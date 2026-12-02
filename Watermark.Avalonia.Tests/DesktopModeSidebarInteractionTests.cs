using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopModeSidebarInteractionTests
{
    [AvaloniaTheory]
    [InlineData("ColorGrade", 0)]
    [InlineData("ColorGrade", 2)]
    [InlineData("ColorGrade", 3)]
    [InlineData("ColorGrade", 4)]
    [InlineData("MultiFrame", 0)]
    [InlineData("MultiFrame", 2)]
    public async Task Sidebar_FocusHoverAndPressPreserveOriginalStyleAndActivateOnce(string mode, int index)
    {
        using var baseline = JsonDocument.Parse(typeof(DesktopModeSidebarInteractionTests).Assembly
            .GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopSidebarInteractionBrowserBaseline.json")!);
        var sample = baseline.RootElement.GetProperty("buttons").EnumerateArray().Single(candidate =>
            candidate.GetProperty("mode").GetString() == mode && candidate.GetProperty("index").GetInt32() == index);
        var state = DesktopSidebarSamples.Create(mode == "ColorGrade" ? "color-reference-260-600" : "multi-260-600");
        var sidebar = new DesktopModeSidebar();
        var events = new List<string>();
        sidebar.ChooseReferenceRequested += () => events.Add("reference");
        sidebar.ResetColorRequested += () => events.Add("reset");
        sidebar.PresetRequested += events.Add;
        sidebar.FrameToggled += events.Add;
        sidebar.Present(state, null, _ => null);
        var outside = new Button { Content = "Outside", Focusable = true };
        Grid.SetColumn(outside, 1);
        var window = new Window
        {
            Width = 460, Height = 560,
            Content = new Grid { ColumnDefinitions = new ColumnDefinitions("260,*"), Children = { sidebar, outside } }
        };
        window.Show();
        try
        {
            window.UpdateLayout();
            var button = sidebar.GetVisualDescendants().OfType<Button>().Where(control => control.IsEffectivelyVisible
                && AutomationProperties.GetAutomationId(control) is "sidebar-action" or "sidebar-reference" or "sidebar-preset" or "sidebar-frame")
                .ElementAt(index);
            Assert.Equal(CssLength(sample.GetProperty("radius")), button.CornerRadius.TopLeft);
            var geometry = Geometry();
            var point = button.TranslatePoint(button.Bounds.Center - button.Bounds.Position, window)!.Value;
            var tint = button.GetVisualDescendants().OfType<Border>().SingleOrDefault(child => child.Name == "PART_InteractionTint");
            var outline = ((Panel?)button.Parent)?.Children.OfType<Border>().SingleOrDefault(child => child.Name == "SidebarFocusOutline");
            var padding = button.BorderThickness;
            var color = mode == "ColorGrade";
            var chosen = color ? (index is 0 or 2 ? "reference" : $"preset-{index - 3}") : $"media-{index}";
            Assert.Equal(color && index != 2, tint is not null);
            Assert.Equal(!color || index == 2, outline is not null);

            outside.Focus();
            window.MouseMove(new Point(340, 200));
            await CheckAsync("rest");
            using var plain = outline is not null ? Render() : null;

            Assert.True(button.Focus(NavigationMethod.Tab));
            await CheckAsync("focus");
            if (outline is not null)
            {
                using var focused = Render();
                var card = Inside(button, sidebar);
                var distance = -outline.Margin.Left - outline.BorderThickness.Left / 2;
                foreach (var x in new[] { card.Left - distance, card.Right + distance })
                {
                    var before = plain!.GetPixel((int)(x * 2), (int)(card.Center.Y * 2));
                    var after = focused.GetPixel((int)(x * 2), (int)(card.Center.Y * 2));
                    Assert.True(after.Red < before.Red - 20, $"The visible stroke was clipped at x={x}.");
                }
            }
            window.MouseMove(point);
            await CheckAsync("focus-hover");

            outside.Focus();
            await CheckAsync("hover");
            window.MouseDown(point, MouseButton.Left);
            await CheckAsync("press");
            Assert.Empty(events);
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(new[] { chosen }, events);

            window.MouseMove(new Point(340, 200));
            outside.Focus();
            Assert.True(button.Focus(NavigationMethod.Tab));
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.Equal(new[] { chosen, chosen }, events);
            await CheckAsync("focus");

            async Task CheckAsync(string appearance)
            {
                var expected = sample.GetProperty("states").GetProperty(appearance);
                Assert.Equal(CssColor(expected.GetProperty("background")), Ink(button.Background));
                var border = expected.GetProperty("border");
                Assert.Equal(new Thickness(CssLength(border[1])), button.BorderThickness);
                if (padding.Left > 0) Assert.Equal(CssColor(border[0]), Ink(button.BorderBrush));
                Assert.Equal(Number(expected.GetProperty("opacity")), button.Opacity);
                if (tint is not null)
                {
                    var expectedTint = expected.GetProperty("tint");
                    var opacity = Number(expectedTint[1]);
                    var deadline = DateTime.UtcNow.AddSeconds(3);
                    while (Math.Abs(opacity - tint.Opacity) > .001 && DateTime.UtcNow < deadline)
                        await Task.Delay(25);
                    Assert.InRange(Math.Abs(opacity - tint.Opacity), 0, .001);
                    Assert.Equal(CssColor(expectedTint[0]), Ink(tint.Background));
                    Assert.Equal(button.CornerRadius, tint.CornerRadius);
                }
                if (outline is not null)
                {
                    var expectedOutline = expected.GetProperty("outline");
                    var visible = expectedOutline[2].GetString() != "none";
                    Assert.Equal(visible, outline.IsVisible);
                    if (visible)
                    {
                        var thickness = CssLength(expectedOutline[1]);
                        var outset = thickness + CssLength(expectedOutline[3]);
                        window.UpdateLayout();
                        Assert.Equal(new Thickness(thickness), outline.BorderThickness);
                        Assert.Equal(CssColor(expectedOutline[0]), Ink(outline.BorderBrush));
                        Assert.Equal(new Rect(button.Bounds.Size).Inflate(outset), Inside(outline, button));
                    }
                }
                Assert.Equal(geometry, Geometry());
            }

            Rect[] Geometry() => button.GetVisualDescendants().OfType<Control>()
                .Where(control => control is TextBlock or PhosphorIcon or Image).Select(control => Inside(control, window))
                .Prepend(Inside(button, window)).ToArray();

            SKBitmap Render()
            {
                using var target = new RenderTargetBitmap(PixelSize.FromSize(sidebar.Bounds.Size, 2), new Vector(192, 192));
                target.Render(sidebar);
                using var bytes = new MemoryStream();
                target.Save(bytes);
                return SKBitmap.Decode(bytes.ToArray());
            }
        }
        finally { window.Close(); }
    }

    private static Rect Inside(Control visual, Control relative) => new(visual.TranslatePoint(default, relative)!.Value, visual.Bounds.Size);
    private static double Number(JsonElement value) => double.Parse(value.GetString()!, CultureInfo.InvariantCulture);
    private static double CssLength(JsonElement value) => double.Parse(value.GetString()![..^2], CultureInfo.InvariantCulture);
    private static Color Ink(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    private static Color CssColor(JsonElement value)
    {
        var parts = Regex.Matches(value.GetString()!, @"[\d.]+").Select(part => double.Parse(part.Value, CultureInfo.InvariantCulture)).ToArray();
        var alpha = parts.Length == 4 ? (byte)Math.Round(parts[3] * 255) : byte.MaxValue;
        return Color.FromArgb(alpha, (byte)parts[0], (byte)parts[1], (byte)parts[2]);
    }
}
