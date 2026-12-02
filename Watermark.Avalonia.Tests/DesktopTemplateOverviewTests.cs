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
