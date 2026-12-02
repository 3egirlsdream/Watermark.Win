using System.Text.Json;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTextSegmentTests
{
    [AvaloniaTheory]
    [InlineData("literal")]
    [InlineData("model")]
    [InlineData("break")]
    [InlineData("empty")]
    public async Task ComposerAndSegmentCard_MatchOriginalWebViewGeometry(string kind)
    {
        using var baseline = JsonDocument.Parse(typeof(DesktopTextSegmentTests).Assembly
            .GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopTextSegmentBrowserBaseline.json")!);
        var original = baseline.RootElement.GetProperty("cases").GetProperty(kind).GetProperty("elements");
        var literal = new WMExifConfigInfo { Prefix = "文字参照", SeparatorAfter = " " };
        var model = new WMExifConfigInfo { Key = "Model", Value = "CAMERA", SeparatorAfter = "" };
        var source = new WMText
        {
            Exifs = kind switch
            {
                "empty" => [],
                "break" => [new() { Prefix = "\n", SeparatorAfter = "" }, literal, model],
                "model" => [model, literal],
                _ => [literal, model]
            }
        };
        using var form = new TextContentEditor(source, fontNames: []);
        var background = new Grid();
        var root = new Grid { Children = { background } };
        var window = new Window { Width = 1280, Height = 850, Content = root, UseLayoutRounding = false };
        window.Show();
        await using var dialog = new DesktopTextContentDialog(window, background, form);
        root.Children.Add(dialog);
        Pump(window);
        try
        {
            var toolbar = ById(form, "text-composer-actions").Single();
            var heading = ById(form, "text-segment-heading").SingleOrDefault();
            var buttons = heading?.GetVisualDescendants().OfType<Button>().ToArray() ?? [];
            var tokens = ById(form, "text-composer-token");
            var tiles = ById(form, "text-segment-icon");
            var mapping = new Dictionary<string, IEnumerable<Control>>
            {
                [".composer-surface"] = ById(form, "text-composer"),
                [".literal-input"] = form.GetVisualDescendants().OfType<TextBox>().Where(t => AutomationProperties.GetName(t) == "自定义文字"),
                [".content-token"] = tokens,
                [".content-token .wm-icon"] = Icons(tokens),
                [".content-token strong"] = tokens.SelectMany(b => b.GetVisualDescendants().OfType<TextBlock>().Skip(1)),
                [".composer-toolbar"] = [toolbar],
                [".secondary-command"] = toolbar.GetVisualDescendants().OfType<Button>(),
                [".secondary-command .wm-icon"] = Icons([toolbar]),
                [".segment-settings"] = ById(form, "text-segment-card"),
                [".settings-heading"] = ById(form, "text-segment-heading"),
                [".settings-heading strong"] = ById(form, "text-segment-title"),
                [".settings-icon"] = tiles,
                [".settings-icon .wm-icon"] = Icons(tiles),
                [".settings-grid"] = ById(form, "text-segment-fields"),
                [".field-control input"] = ById(form, "text-segment-fields").SelectMany(c => c.GetVisualDescendants().OfType<TextBox>()),
                [".segment-actions button"] = buttons,
                [".segment-actions .wm-icon"] = Icons(buttons),
                [".settings-note"] = ById(form, "text-segment-break-note"),
                [".empty-composer"] = ById(form, "text-composer-empty")
            };
            var differences = new List<string>();
            foreach (var (selector, controls) in mapping)
            {
                var expected = original.GetProperty(selector).EnumerateArray().ToArray();
                var actual = controls.ToArray();
                Assert.Equal(expected.Length, actual.Length);
                for (var i = 0; i < actual.Length; i++)
                {
                    var rect = new Rect(actual[i].TranslatePoint(default, window)!.Value, actual[i].Bounds.Size);
                    var target = expected[i].GetProperty("rect");
                    foreach (var (axis, value) in new[] { ("x", rect.X), ("y", rect.Y), ("width", rect.Width), ("height", rect.Height) })
                        if (Math.Abs(value - target.GetProperty(axis).GetDouble()) > .6)
                            differences.Add($"{selector}[{i}].{axis}: {value:F3} / {target.GetProperty(axis)}");
                    if (selector == ".segment-actions button" && actual[i] is Button button)
                    {
                        Assert.Equal(expected[i].GetProperty("disabled").GetBoolean(), !button.IsEnabled);
                        Assert.Equal(expected[i].GetProperty("opacity").GetString() == "0.35" ? .35 : 1, button.Opacity);
                    }
                }
            }
            Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
        }
        finally { await dialog.DisposeAsync(); window.Close(); }
    }

    [AvaloniaFact]
    public void RetiredSegmentControlsCannotEditOrRemoveTheCurrentDraft()
    {
        var source = new WMText { Exifs = [new() { Prefix = "BEFORE" }, new() { Key = "Model" }] };
        using var form = new TextContentEditor(source, fontNames: []);
        var window = new Window { Content = form, Width = 980, Height = 760 };
        window.Show();
        Pump(window);
        try
        {
            var oldInput = form.GetVisualDescendants().OfType<TextBox>().Single(c => AutomationProperties.GetName(c) == "文字");
            var oldRemove = form.GetVisualDescendants().OfType<Button>().Single(c => AutomationProperties.GetName(c) == "删除片段");
            Click((Button)ById(form, "text-composer-token").Single());
            Pump(window);
            Click(oldRemove);
            oldInput.Text = "STALE";
            Assert.Equal(2, form.Entries.Count);
            Assert.Equal("BEFORE", form.Entries[0].Prefix);
            Assert.Equal("BEFORE", source.Exifs[0].Prefix);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DesktopComposer_SeparatesOriginalPointerSelectionAndKeyboardFocusStyles()
    {
        using var fixture = JsonDocument.Parse(typeof(DesktopTextSegmentTests).Assembly
            .GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopTextSegmentStatesBrowserBaseline.json")!);
        var cases = fixture.RootElement.GetProperty("cases");
        var source = new WMText { Exifs = [new() { Prefix = "文字参照", SeparatorAfter = " " }, new() { Key = "Model" }, new() { Prefix = "\n" }] };
        using var form = new TextContentEditor(source, fontNames: []);
        var window = new Window { Content = form, Width = 980, Height = 760, UseLayoutRounding = false };
        window.Show();
        Pump(window);
        try
        {
            var composer = Assert.IsType<Border>(ById(form, "text-composer").Single());
            var literal = NamedInput("自定义文字");
            var tokens = ById(form, "text-composer-token").Cast<Button>().ToArray();
            var field = tokens[0];
            var lineBreak = tokens[1];
            var positions = new Control[] { composer, literal, field, lineBreak }.Select(Frame).ToArray();
            var draft = JsonSerializer.Serialize(form.CopyEntries());

            MatchBorder("composerIdle", composer);
            MatchBorder("literalSelected", TextBorder(literal));
            MatchButton("fieldIdle", field);
            MatchButton("lineBreakIdle", lineBreak);

            window.MouseMove(Center(field)); Pump(window);
            MatchButton("fieldHover", field);

            Tap(literal);
            MatchBorder("composerFocused", composer);
            MatchBorder("literalFocused", TextBorder(literal));
            MatchOutline("literalFocused", FocusOutline(literal));

            Press(PhysicalKey.Tab);
            Assert.True(field.IsFocused);
            MatchButton("fieldFocused", field);
            Assert.False(FocusOutline(literal).IsVisible);
            Press(PhysicalKey.Enter);
            MatchButton("fieldSelected", field);
            MatchBorder("literalHover", TextBorder(literal));

            Press(PhysicalKey.Tab); Press(PhysicalKey.Space);
            Assert.True(lineBreak.IsFocused);
            MatchButton("lineBreakSelected", lineBreak);
            Assert.DoesNotContain("selected", literal.Classes);
            Assert.True(literal.Focus(NavigationMethod.Tab)); Pump(window);
            Assert.Contains("selected", lineBreak.Classes);

            Tap(literal);
            Assert.Contains("selected", literal.Classes);
            var settings = NamedInput("文字");
            Tap(settings);
            MatchBorder("composerIdle", composer);
            MatchBorder("settingFocused", TextBorder(settings));
            MatchOutline("settingFocused", FocusOutline(settings));
            var search = NamedInput("搜索照片信息");
            Tap(search);
            Assert.False(FocusOutline(settings).IsVisible);
            Assert.Equal("none", cases.GetProperty("searchFocused").GetProperty("outline").GetString());
            Assert.Equal(0, TextBorder(search).BorderThickness.Top);

            Assert.Equal(positions, new Control[] { composer, literal, field, lineBreak }.Select(Frame).ToArray());
            Assert.Equal(draft, JsonSerializer.Serialize(form.CopyEntries()));
            settings.Text = "EDITED";
            Assert.StartsWith("EDITED", form.PreviewText);
            Assert.Equal("EDITED", literal.Text);
            Assert.Equal("文字参照", source.Exifs[0].Prefix);

            TextBox NamedInput(string name) => form.GetVisualDescendants().OfType<TextBox>().Single(t => AutomationProperties.GetName(t) == name);
            Rect Frame(Control control) => new(control.TranslatePoint(default, window)!.Value, control.Bounds.Size);
            Point Center(Control control) => Frame(control).Center;
            void Tap(Control control) { var p = Center(control); window.MouseDown(p, MouseButton.Left); window.MouseUp(p, MouseButton.Left); Pump(window); }
            void Press(PhysicalKey key) { window.KeyPressQwerty(key, RawInputModifiers.None); window.KeyReleaseQwerty(key, RawInputModifiers.None); Pump(window); }
            void MatchBorder(string name, Border border) => MatchAppearance(cases.GetProperty(name), border.Background, border.BorderBrush, border.BoxShadow);
            void MatchButton(string name, Button button)
            {
                var expected = cases.GetProperty(name);
                var presenter = button.GetVisualDescendants().OfType<ContentPresenter>().Single(c => c.Name == "PART_ContentPresenter");
                MatchAppearance(expected, presenter.Background, presenter.BorderBrush, presenter.BoxShadow);
                var outline = FocusOutline(button);
                if (expected.GetProperty("focusVisible").GetBoolean()) MatchOutline(name, outline);
                else Assert.False(outline.IsVisible);
            }
            void MatchOutline(string name, Border outline)
            {
                var expected = cases.GetProperty(name);
                Assert.True(outline.IsVisible);
                Assert.Equal(ParseCssColor(expected.GetProperty("outlineColor").GetString()!), BrushColor(outline.BorderBrush));
                var width = CssPixels(expected.GetProperty("outlineWidth").GetString()!);
                Assert.Equal(new Thickness(width), outline.BorderThickness);
                Assert.Equal(new Thickness(-width - CssPixels(expected.GetProperty("outlineOffset").GetString()!)), outline.Margin);
            }
        }
        finally { window.Close(); }
    }

    private static Border TextBorder(TextBox box) => box.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_BorderElement");
    private static Border FocusOutline(Control control) => ((Grid)control.Parent!).Children.OfType<Border>().Single();

    private static void MatchAppearance(JsonElement expected, IBrush? background, IBrush? border, BoxShadows shadow)
    {
        Assert.Equal(ParseCssColor(expected.GetProperty("background").GetString()!), BrushColor(background));
        Assert.Equal(ParseCssColor(expected.GetProperty("border").GetString()!), BrushColor(border));
        var value = expected.GetProperty("shadow").GetString()!;
        if (value == "none") { Assert.Equal(0, shadow.Count); return; }
        var end = value.IndexOf(')') + 1;
        var sizes = value[end..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(CssPixels).ToArray();
        Assert.Equal(new BoxShadows(new BoxShadow
        {
            Color = ParseCssColor(value[..end]), OffsetX = sizes[0], OffsetY = sizes[1], Blur = sizes[2], Spread = sizes[3]
        }), shadow);
    }

    private static Color BrushColor(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
    private static double CssPixels(string value) => double.Parse(value[..^2], CultureInfo.InvariantCulture);
    private static Color ParseCssColor(string value)
    {
        var rgba = value[(value.IndexOf('(') + 1)..^1].Split(',').Select(component => double.Parse(component, CultureInfo.InvariantCulture)).ToArray();
        return Color.FromArgb(rgba.Length == 4 ? (byte)Math.Round(rgba[3] * 255) : (byte)255, (byte)rgba[0], (byte)rgba[1], (byte)rgba[2]);
    }

    private static Control[] ById(Control parent, string id) =>
        parent.GetVisualDescendants().OfType<Control>().Where(c => AutomationProperties.GetAutomationId(c) == id).ToArray();

    private static IEnumerable<Control> Icons(IEnumerable<Control> controls) =>
        controls.SelectMany(control => control.GetVisualDescendants().OfType<PhosphorIcon>());

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
