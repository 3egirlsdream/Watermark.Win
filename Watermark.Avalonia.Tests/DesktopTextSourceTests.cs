using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTextSourceTests
{
    [AvaloniaTheory]
    [InlineData("default")]
    [InlineData("long")]
    [InlineData("missing")]
    [InlineData("single")]
    public async Task SourceRowMatchesOriginalBrowserGeometry(string scenario)
    {
        using var baseline = JsonDocument.Parse(typeof(DesktopTextSourceTests).Assembly
            .GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopTextSourceBrowserBaseline.json")!);
        var original = baseline.RootElement.GetProperty("cases").GetProperty(scenario).GetProperty("elements");
        var sources = new Dictionary<string, string> { ["A"] = "第一张照片" };
        if (scenario != "single")
            sources["B"] = scenario == "long" ? "这是一张容器名称很长的照片，用于检查来源选择器的最大宽度和文字省略" : "第二张照片";
        using var form = new TextContentEditor(new WMText
        {
            BindedContainerId = scenario switch { "long" => "B", "missing" => "removed", _ => "A" },
            Exifs = [new() { Prefix = "文字参照", SeparatorAfter = " " }, new() { Key = "Model", Value = "CAMERA", SeparatorAfter = "" }]
        }, sources, []);
        var background = new Grid();
        var root = new Grid { Children = { background } };
        var window = new Window { Content = root, Width = 1280, Height = 850, UseLayoutRounding = false };
        window.Show();
        await using var dialog = new DesktopTextContentDialog(window, background, form);
        root.Children.Add(dialog);
        Pump(window);
        try
        {
            var row = WithId(form, "text-composer-source-row");
            var label = WithId(form, "text-composer-source-label");
            var select = Descendants<NativeSelect>(row).ToArray();
            var trigger = select.SelectMany(s => WithId(s, "native-select-trigger")).ToArray();
            var matches = new Dictionary<string, IEnumerable<Control>>
            {
                [".source-row"] = row,
                [".source-label"] = label,
                [".source-label .wm-icon"] = Descendants<PhosphorIcon>(label),
                [".source-label strong"] = Descendants<TextBlock>(label).Take(1),
                [".source-label small"] = Descendants<TextBlock>(label).Skip(1),
                [".source-picker"] = select,
                [".source-picker .wm-select__trigger"] = trigger,
                [".source-picker .wm-select__trigger span"] = Descendants<TextBlock>(trigger),
                [".source-picker .wm-select__trigger .wm-icon"] = Descendants<PhosphorIcon>(trigger),
                [".segment-settings"] = WithId(form, "text-segment-card")
            };
            var differences = new List<string>();
            foreach (var (selector, items) in matches)
            {
                var actual = items.ToArray();
                var expected = original.GetProperty(selector).EnumerateArray().ToArray();
                Assert.Equal(expected.Length, actual.Length);
                for (var i = 0; i < actual.Length; i++)
                {
                    var rect = new Rect(actual[i].TranslatePoint(default, window)!.Value, actual[i].Bounds.Size);
                    var target = expected[i].GetProperty("rect");
                    foreach (var (axis, value) in new[] { ("x", rect.X), ("y", rect.Y), ("width", rect.Width), ("height", rect.Height) })
                        if (Math.Abs(value - target.GetProperty(axis).GetDouble()) > .6)
                            differences.Add($"{selector}.{axis}: {value:F3} / {target.GetProperty(axis)}");
                    if (actual[i] is TextBlock text) Assert.Equal(expected[i].GetProperty("text").GetString(), text.Text);
                }
            }
            Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences));
        }
        finally { await dialog.DisposeAsync(); window.Close(); }
    }

    private static IEnumerable<T> Descendants<T>(IEnumerable<Control> roots) where T : Control =>
        roots.SelectMany(head => head.GetVisualDescendants().OfType<T>());

    private static Control[] WithId(Control root, string id) =>
        root.GetVisualDescendants().OfType<Control>().Where(c => AutomationProperties.GetAutomationId(c) == id).ToArray();

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
