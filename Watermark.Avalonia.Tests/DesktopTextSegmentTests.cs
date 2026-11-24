using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;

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
