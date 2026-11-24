using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerToolbarBrowserTests
{
    [Fact]
    public void BrowserBaseline_StillUsesUnmodifiedOriginalToolbarAndHostStyles()
    {
        using var baseline = Baseline(); var root = Repository();
        foreach (var source in baseline.RootElement.GetProperty("sourceSha256").EnumerateObject())
            Assert.Equal(source.Value.GetString(), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, source.Name)))).ToLowerInvariant());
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

    private static Button Command(Control root, string name) => root.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
    private static void Geometry(Control control, Window window, JsonElement rect)
    {
        var origin = control.TranslatePoint(default, window)!.Value;
        foreach (var (axis, value) in new[] { ("x", origin.X), ("y", origin.Y), ("width", control.Bounds.Width), ("height", control.Bounds.Height) })
            Assert.True(Math.Abs(rect.GetProperty(axis).GetDouble() - value) < .6, $"{AutomationProperties.GetName(control) ?? control.GetType().Name} {axis}: browser={rect.GetProperty(axis)} native={value}");
    }
    private static void Near(double expected, double actual) => Assert.InRange(Math.Abs(expected - actual), 0, .01);
    private static void Pump(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private static JsonDocument Baseline() => JsonDocument.Parse(typeof(DesktopDesignerToolbarBrowserTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopDesignerToolbarBrowserBaseline.json")!);
    private static string Repository() { for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent) if (File.Exists(Path.Combine(dir.FullName, "Watermark.sln"))) return dir.FullName; throw new DirectoryNotFoundException(); }
}
