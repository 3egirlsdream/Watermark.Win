using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTemplateOverviewTests
{
    [AvaloniaTheory]
    [InlineData("narrow")]
    [InlineData("boundary")]
    [InlineData("wide")]
    public void IdleTemplateOverviewMatchesTheOriginalWindow(string scenario)
    {
        using var stream = GetType().Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopTemplateOverviewBrowserBaseline.json");
        using var baseline = JsonDocument.Parse(stream!);
        var sample = baseline.RootElement.GetProperty("cases").GetProperty(scenario);
        var layout = sample.GetProperty("panel");
        var overview = new DesktopTemplateOverview(new StackPanel()) { Width = layout[2].GetDouble(), Height = layout[3].GetDouble() };
        var host = new Canvas { Children = { overview } };
        Canvas.SetLeft(overview, layout[0].GetDouble());
        Canvas.SetTop(overview, layout[1].GetDouble());
        var client = sample.GetProperty("client");
        var window = new Window { Width = client[0].GetDouble(), Height = client[1].GetDouble(), Content = host };
        window.Show();
        try
        {
            Check(overview, "panel");
            Check(Id(overview, "card"), "card");
            Check(Id(overview, "label"), "eyebrow");
            Check(Id(overview, "title"), "title");
            var help = Assert.IsAssignableFrom<TextBlock>(Id(overview, "hint"));
            Check(help, "hint");
            Assert.Equal("导入图片并选择模板后，在这里调整画布、画幅和图层。", help.Text);
            Assert.Equal(sample.GetProperty("hintLines").GetInt32(), help.TextLayout.TextLines.Count);
        }
        finally { window.Close(); }

        void Check(Control control, string name)
        {
            var origin = control.TranslatePoint(default, host)!.Value;
            var bounds = control.Bounds;
            var expected = sample.GetProperty(name);
            double[] actual = [origin.X, origin.Y, bounds.Width, bounds.Height];
            for (var i = 0; i < actual.Length; i++)
                Assert.True(Math.Abs(actual[i] - expected[i].GetDouble()) < .03,
                    $"{scenario}/{name}[{i}]: WebView2 {expected[i]} DIP, Avalonia {actual[i]} DIP.");
        }
    }

    [AvaloniaFact]
    public void TemplateActionsReplaceTheEmptyHintAndKeepTheirControls()
    {
        var apply = new Button { Content = "应用所选模板" };
        var overview = new DesktopTemplateOverview(new StackPanel { Children = { apply } });
        var window = new Window { Width = 310, Height = 420, Content = overview };
        window.Show();
        try
        {
            var title = Assert.IsAssignableFrom<TextBlock>(Id(overview, "title"));
            var hint = Id(overview, "hint");
            Assert.True(hint.IsEffectivelyVisible);
            Assert.False(apply.IsEffectivelyVisible);
            overview.Present("旅行模板", true);
            Assert.Equal("旅行模板", title.Text);
            Assert.True(apply.IsEffectivelyVisible);
            Assert.False(hint.IsEffectivelyVisible);
            overview.Present(null, false);
            Assert.Equal("未选择模板", title.Text);
            Assert.True(hint.IsEffectivelyVisible);
            Assert.False(apply.IsEffectivelyVisible);
        }
        finally { window.Close(); }
    }

    private static Control Id(DesktopTemplateOverview overview, string suffix) => overview.GetVisualDescendants()
        .OfType<Control>().Single(control => AutomationProperties.GetAutomationId(control) == "template-overview-" + suffix);
}
