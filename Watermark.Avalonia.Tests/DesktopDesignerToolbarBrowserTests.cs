using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerToolbarBrowserTests
{
    [Fact]
    public void BrowserBaseline_StillUsesUnmodifiedOriginalToolbarAndHostStyles()
    {
        using var baseline = Baseline();
        LegacyBrowserBaseline.AssertSourceHashes(baseline);
    }

    [AvaloniaTheory]
    [InlineData("desktop-clean")][InlineData("desktop-dirty")][InlineData("desktop-short")]
    [InlineData("desktop-maximum")][InlineData("desktop-long")][InlineData("desktop-saving")][InlineData("desktop-instance")]
    public void OriginalBrowserGeometryIconsAndStates_ArePreserved(string sample)
    {
        using var baseline = Baseline(); var data = baseline.RootElement.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("name").GetString() == sample);
        var elements = data.GetProperty("elements"); var buttons = data.GetProperty("buttons").EnumerateArray().Where(b => b.GetProperty("rect").GetProperty("width").GetDouble() > 0).ToArray();
        var saving = elements.GetProperty(".save-spinner").GetArrayLength() > 0;
        var toolbar = new DesignerToolbar(sample == "desktop-instance");
        toolbar.Present(elements.GetProperty(".template-name")[0].GetProperty("text").GetString()!, elements.GetProperty(".unsaved-dot").GetArrayLength() > 0,
            !buttons[1].GetProperty("disabled").GetBoolean(), !buttons[2].GetProperty("disabled").GetBoolean(),
            double.Parse(elements.GetProperty(".zoom-readout")[0].GetProperty("text").GetString()!.TrimEnd('%'), CultureInfo.InvariantCulture) / 100, saving);
        var window = new Window { Width = data.GetProperty("viewport").GetProperty("width").GetDouble(), Height = 100,
            Content = new StackPanel { Children = { toolbar } } }; window.Show(); Pump(window);
        try
        {
            Geometry(toolbar, window, data.GetProperty("toolbar").GetProperty("rect"));
            Assert.Equal(7, toolbar.GetVisualDescendants().OfType<Button>().Count());
            Assert.DoesNotContain(toolbar.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "更多模板操作");
            foreach (var reference in buttons)
            {
                var label = reference.GetProperty("label").GetString() ?? (sample == "desktop-instance" ? "应用到工作台" : "保存");
                var button = Command(toolbar, label);
                Geometry(button, window, reference.GetProperty("rect"));
                Assert.Equal(!reference.GetProperty("disabled").GetBoolean(), button.IsEnabled);
                var expectedOpacity = double.Parse(reference.GetProperty("opacity").GetString()!, CultureInfo.InvariantCulture);
                Assert.True(Math.Abs(expectedOpacity - button.Opacity) < .01, $"{label}: browser opacity={expectedOpacity}, native={button.Opacity}, enabled={button.IsEnabled}, classes={button.Classes}");
                var icons = reference.GetProperty("icons").EnumerateArray().ToArray();
                var actual = button.GetVisualDescendants().OfType<PhosphorIcon>().Where(i => i.IsVisible).ToArray();
                Assert.Equal(icons.Length, actual.Length);
                for (var i = 0; i < icons.Length; i++) Geometry(actual[i], window, icons[i].GetProperty("rect"));
            }
            var title = toolbar.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == elements.GetProperty(".template-name")[0].GetProperty("text").GetString());
            Geometry(title, window, elements.GetProperty(".template-name")[0].GetProperty("rect"));
            var zoom = toolbar.GetVisualDescendants().OfType<TextBlock>().Single(t => AutomationProperties.GetName(t) == "画布缩放比例");
            Geometry(zoom, window, elements.GetProperty(".zoom-readout")[0].GetProperty("rect"));
            Assert.Equal(13, title.FontSize); Assert.Equal(19.5, title.LineHeight); Assert.Equal(FontWeight.Bold, title.FontWeight);
            Assert.Equal(11, zoom.FontSize); Assert.Equal(16.5, zoom.LineHeight);
            var save = Command(toolbar, sample == "desktop-instance" ? "应用到工作台" : "保存");
            Assert.Equal(Color.Parse("#4318FF"), Assert.IsType<SolidColorBrush>(save.Background).Color);
            Assert.Equal(new CornerRadius(4), save.CornerRadius);
            var copy = save.GetVisualDescendants().OfType<TextBlock>().Single();
            Assert.Equal(FontWeight.Medium, copy.FontWeight); Near(15d / 14, copy.LetterSpacing);
            Geometry(copy, window, buttons[^1].GetProperty("spans").EnumerateArray().Last().GetProperty("rect"));
            Assert.Equal(saving, save.GetVisualDescendants().OfType<Grid>().Single(g => AutomationProperties.GetName(g) == "正在保存").IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task OriginalBrowserFocusAndHover_KeepAllSevenButtonsAndTheirContentsInPlace()
    {
        using var baseline = InteractionBaseline();
        var data = baseline.RootElement;
        var toolbar = new DesignerToolbar();
        toolbar.Present("工具栏参照", false, true, true, 1);
        var window = new Window { Width = data.GetProperty("desktopWidth").GetDouble(), Height = 100, Content = new StackPanel { Children = { toolbar } } };
        window.Show(); Pump(window);
        try
        {
            window.MouseMove(new Point(500, 90));
            var focus = data.GetProperty("focus").EnumerateArray().ToArray();
            var first = Command(toolbar, focus[0].GetProperty("name").GetString()!);
            Assert.True(first.Focus(NavigationMethod.Tab));
            for (var index = 0; index < focus.Length; index++)
            {
                var expected = focus[index];
                var button = Command(toolbar, expected.GetProperty("name").GetString()!);
                var tint = Tint(button);
                await Until(window, () => Math.Abs(tint.Opacity - expected.GetProperty("opacity").GetDouble()) < .001);
                Assert.Same(button, window.FocusManager!.GetFocusedElement());
                Assert.Equal("none", expected.GetProperty("outline").GetString());
                Assert.Null(button.FocusAdorner);
                Assert.Equal(new CornerRadius(expected.GetProperty("radius").GetDouble()), tint.CornerRadius);
                Assert.Equal(Color.Parse(expected.GetProperty("color").GetString()!), Assert.IsAssignableFrom<ISolidColorBrush>(tint.Background).Color);
                InteractionRect(button, toolbar, expected.GetProperty("bounds"));
                InteractionRect(Assert.Single(button.GetVisualDescendants().OfType<PhosphorIcon>()), button, expected.GetProperty("icon"));
                if (button.Content is StackPanel content) InteractionRect(content, button, expected.GetProperty("content"));
                if (index + 1 < focus.Length)
                {
                    window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                    window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                    Pump(window);
                }
            }

            foreach (var hover in data.GetProperty("hover").EnumerateObject())
            {
                var button = Command(toolbar, hover.Name);
                var tint = Tint(button);
                window.MouseMove(button.TranslatePoint(new Point(12, 12), window)!.Value);
                await Until(window, () => Math.Abs(tint.Opacity - hover.Value.GetDouble()) < .001);
            }
            toolbar.Present("工具栏参照", false, false, false, 4, saving: true);
            await Until(window, () => Tint(Command(toolbar, "放大")).Opacity == 0 && Tint(Command(toolbar, "保存")).Opacity == 0);
            Assert.False(Command(toolbar, "放大").IsEnabled);
            Assert.False(Command(toolbar, "保存").IsEnabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("放大", false)]
    [InlineData("保存", false)]
    [InlineData("返回上一页", true)]
    public async Task OriginalBrowserRipple_IsClippedAndFadesWithoutChangingCommandDispatch(string name, bool keyboard)
    {
        using var baseline = InteractionBaseline();
        var expected = baseline.RootElement.GetProperty("ripples").GetProperty(name);
        var toolbar = new DesignerToolbar();
        toolbar.Present("工具栏参照", false, true, true, 1);
        var commands = 0;
        toolbar.ZoomRequested += _ => commands++;
        toolbar.SaveRequested += () => commands++;
        toolbar.ExitRequested += () => commands++;
        var window = new Window { Width = 1100, Height = 100, Content = new StackPanel { Children = { toolbar } } };
        window.Show(); Pump(window);
        try
        {
            var button = Command(toolbar, name);
            var layer = button.GetVisualDescendants().OfType<Grid>().Single(grid => grid.Name == "PART_InteractionLayers").Children[1];
            var waves = (System.Collections.IList)NativeDesignerTestAccess.Field(layer, "waves");
            Assert.Empty(waves);
            var buttonOrigin = button.TranslatePoint(default, toolbar)!.Value;
            var click = button.TranslatePoint(new Point(button.Bounds.Width - 8, 16), window)!.Value;
            var sample = buttonOrigin + new Point(button.Bounds.Width - 8, 16);
            var corner = buttonOrigin;
            Near(expected.GetProperty("diameter").GetDouble(), Math.Sqrt(Math.Pow(Math.Round(layer.Bounds.Width), 2) + Math.Pow(Math.Round(layer.Bounds.Height), 2)));
            if (keyboard)
            {
                window.MouseMove(new Point(500, 90));
                Assert.True(button.Focus(NavigationMethod.Tab));
            }
            else window.MouseMove(click);
            await Until(window, () => Tint(button).Opacity == (keyboard ? .12 : .04));
            var idle = Pixels(toolbar, sample, corner);

            if (keyboard) window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            else window.MouseDown(click, MouseButton.Left);
            Assert.Single(waves);
            var wave = waves[0]!;
            var origin = (Point?)wave.GetType().GetProperty("Origin")!.GetValue(wave);
            if (keyboard) Assert.Null(origin);
            else
            {
                Assert.NotNull(origin);
                Near(button.Bounds.Width - 8, origin.Value.X);
                Near(16, origin.Value.Y);
            }
            await Task.Delay(270);
            Pump(window);
            var active = Pixels(toolbar, sample, corner);
            Assert.Equal(idle.Corner, active.Corner);
            var color = Assert.IsAssignableFrom<ISolidColorBrush>(button.Foreground).Color;
            var opacity = expected.GetProperty("peakOpacity").GetDouble();
            foreach (var (before, peak, ink) in new[] { (idle.Body.Red, active.Body.Red, color.R), (idle.Body.Green, active.Body.Green, color.G), (idle.Body.Blue, active.Body.Blue, color.B) })
                Assert.InRange(Math.Abs(peak - (before + opacity * (ink - before))), 0, 2);

            if (keyboard) window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            else window.MouseUp(click, MouseButton.Left);
            Assert.Equal(1, commands);
            Assert.Single(waves);
            await Until(window, () => waves.Count == 0);
            Assert.Equal(idle, Pixels(toolbar, sample, corner));
            if (keyboard) window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            else window.MouseDown(click, MouseButton.Left);
            Assert.Single(waves);
            window.Content = null;
            Assert.Empty(waves);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task SavingSpinner_AnimatesOnlyWhileSavingAndAttached()
    {
        var toolbar = new DesignerToolbar(); toolbar.Present("正在保存的模板", true, true, false, 1, saving: true);
        var spinner = (Grid)NativeDesignerTestAccess.Field(toolbar, "saveSpinner");
        Assert.DoesNotContain("spinning", spinner.Classes);
        var window = new Window { Width = 1100, Height = 100, Content = toolbar }; window.Show(); Pump(window);
        try
        {
            Assert.Contains("spinning", spinner.Classes); var rotation = Assert.IsType<RotateTransform>(spinner.RenderTransform);
            var start = rotation.Angle; await Task.Delay(100); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Pump(window);
            Assert.NotEqual(start, rotation.Angle);
            window.Content = null; Assert.DoesNotContain("spinning", spinner.Classes);
            window.Content = toolbar; Pump(window); Assert.Contains("spinning", spinner.Classes);
            toolbar.Present("保存完毕", false, true, false, 1, saving: false); Pump(window);
            Assert.DoesNotContain("spinning", spinner.Classes); Assert.False(spinner.IsVisible);
            Assert.True(Command(toolbar, "保存").IsEnabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.F10, RawInputModifiers.Shift)]
    [InlineData(PhysicalKey.ContextMenu, RawInputModifiers.None)]
    public void ToolbarContextCommands_RemainReachableByPointerAndKeyboard(PhysicalKey key, RawInputModifiers modifiers)
    {
        var toolbar = new DesignerToolbar(); var calls = 0; var command = new MenuItem { Header = "打开模板" }; command.Click += (_, _) => calls++;
        toolbar.MoreMenu.Items.Add(command);
        var window = new Window { Width = 1100, Height = 100, Content = new StackPanel { Children = { toolbar } } }; window.Show(); Pump(window);
        try
        {
            window.MouseDown(new Point(300, 24), MouseButton.Right); window.MouseUp(new Point(300, 24), MouseButton.Right); Pump(window);
            Assert.True(toolbar.MoreMenu.IsOpen); command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); toolbar.MoreMenu.Close(); Assert.Equal(1, calls);
            Command(toolbar, "返回上一页").Focus();
            window.KeyPressQwerty(key, modifiers); Pump(window);
            Assert.False(toolbar.MoreMenu.IsOpen); // A native popup would consume and dismiss on this key's release.
            window.KeyReleaseQwerty(key, modifiers); Pump(window);
            Assert.True(toolbar.MoreMenu.IsOpen);
            Assert.InRange(toolbar.MoreMenu.PointToScreen(default).X - Command(toolbar, "返回上一页").PointToScreen(default).X, -1, 1);
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Assert.Equal(2, calls);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None); Pump(window);
            Assert.False(toolbar.MoreMenu.IsOpen);
        }
        finally { toolbar.MoreMenu.Close(); window.Close(); }
    }

    [AvaloniaFact]
    public void MoreTemplateOperations_ReopensBelowTheButtonAfterEscape()
    {
        var toolbar = new DesignerToolbar();
        toolbar.MoreMenu.Items.Add(new MenuItem { Header = "打开模板" });
        var window = new Window { Width = 1100, Height = 160, Content = new StackPanel { Children = { toolbar } } };
        window.Show();
        Pump(window);
        try
        {
            var button = Command(toolbar, "更多模板操作");
            var position = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            var menuAnchor = button.PointToScreen(new Point(0, button.Bounds.Height));

            for (var attempt = 0; attempt < 2; attempt++)
            {
                window.MouseDown(position, MouseButton.Left);
                window.MouseUp(position, MouseButton.Left);
                Pump(window);

                Assert.True(toolbar.MoreMenu.IsOpen);
                var menuOrigin = toolbar.MoreMenu.PointToScreen(default);
                Assert.InRange(menuOrigin.X - menuAnchor.X, -1, 1);
                Assert.InRange(menuOrigin.Y - menuAnchor.Y, -1, 1);

                window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                Pump(window);
                Assert.False(toolbar.MoreMenu.IsOpen);
            }
        }
        finally { toolbar.MoreMenu.Close(); window.Close(); }
    }

    private static Button Command(Control root, string name) => root.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
    private static Border Tint(Button button) => Assert.Single(button.GetVisualDescendants().OfType<Border>(), border => border.Name == "PART_InteractionTint");
    private static void InteractionRect(Control control, Control relativeTo, JsonElement expected)
    {
        var point = control.TranslatePoint(default, relativeTo)!.Value;
        var actual = new[] { point.X, point.Y, control.Bounds.Width, control.Bounds.Height };
        for (var index = 0; index < actual.Length; index++)
            Assert.InRange(Math.Abs(actual[index] - expected[index].GetDouble()), 0, .6);
    }
    private static (SKColor Body, SKColor Corner) Pixels(Control surface, Point body, Point corner)
    {
        using var target = new RenderTargetBitmap(PixelSize.FromSize(surface.Bounds.Size, 1));
        target.Render(surface);
        using var buffer = new MemoryStream();
        target.Save(buffer);
        using var image = SKBitmap.Decode(buffer.ToArray());
        SKColor Pixel(Point point) => image.GetPixel((int)point.X, (int)point.Y);
        return (Pixel(body), Pixel(corner));
    }
    private static async Task Until(Window window, Func<bool> predicate)
    {
        var until = DateTime.UtcNow.AddSeconds(2);
        while (!predicate() && DateTime.UtcNow < until)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Pump(window);
            await Task.Delay(8);
        }
        Assert.True(predicate());
    }
    private static void Geometry(Control control, Window window, JsonElement rect)
    {
        var origin = control.TranslatePoint(default, window)!.Value;
        foreach (var (axis, value) in new[] { ("x", origin.X), ("y", origin.Y), ("width", control.Bounds.Width), ("height", control.Bounds.Height) })
            Assert.True(Math.Abs(rect.GetProperty(axis).GetDouble() - value) < .6, $"{AutomationProperties.GetName(control) ?? control.GetType().Name} {axis}: browser={rect.GetProperty(axis)} native={value}");
    }
    private static void Near(double expected, double actual) => Assert.InRange(Math.Abs(expected - actual), 0, .01);
    private static void Pump(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private static JsonDocument Baseline() => JsonDocument.Parse(typeof(DesktopDesignerToolbarBrowserTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopDesignerToolbarBrowserBaseline.json")!);
    private static JsonDocument InteractionBaseline() => JsonDocument.Parse(typeof(DesktopDesignerToolbarBrowserTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopDesignerToolbarInteractionBrowserBaseline.json")!);
}
