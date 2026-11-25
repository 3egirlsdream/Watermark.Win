using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopAppliedTemplateBrowserTests
{
    [AvaloniaTheory]
    [InlineData("current")]
    [InlineData("selected")]
    [InlineData("none-selected")]
    [InlineData("narrow")]
    public void FooterMatchesTheOriginalDesktopGridAndPublishesOnlyUserScopeChanges(string scenario)
    {
        using var baseline = ReadBaseline();
        var sample = baseline.RootElement.GetProperty("cases").GetProperty(scenario);
        var elements = sample.GetProperty("footer");
        var rect = elements.GetProperty("applied-footer");
        var expectedScope = sample.GetProperty("selectedScope").GetBoolean() ? WMApplyScope.Selected : WMApplyScope.Current;
        var count = sample.GetProperty("selectedCount").GetInt32();
        var footer = new DesktopAppliedTemplateFooter { VerticalAlignment = VerticalAlignment.Top };
        var changes = new List<WMApplyScope>();
        footer.ScopeChanged += changes.Add;
        footer.Present(expectedScope, count, ready: true, busy: false);
        var window = new Window { Width = rect[2].GetDouble(), Height = 220, Content = footer };
        window.Show();
        try
        {
            window.UpdateLayout();
            CompareGeometry(footer, elements, rect, scenario);
            Assert.Equal(sample.GetProperty("applyText").GetString(), Assert.IsAssignableFrom<TextBlock>(Find(footer, "applied-apply-label")).Text);
            Assert.Empty(changes);
            var scope = Assert.IsType<CheckBox>(Find(footer, "applied-scope"));
            scope.IsChecked = scope.IsChecked != true;
            Assert.Equal(expectedScope == WMApplyScope.Selected ? WMApplyScope.Current : WMApplyScope.Selected, Assert.Single(changes));
            footer.Present(expectedScope, count, ready: true, busy: true);
            Assert.Single(changes);
            Assert.False(scope.IsEffectivelyEnabled);
            Assert.False(Find(footer, "applied-apply").IsEffectivelyEnabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void AppliedPreviewMatchesOriginalPreparingAndProgressStates()
    {
        using var baseline = ReadBaseline();
        var sample = baseline.RootElement.GetProperty("cases").GetProperty("loading");
        var canvas = sample.GetProperty("canvas");
        var borrowedSurface = new Border();
        using var preview = new DesktopPreviewControls(new Image(), new Border(), borrowedSurface);
        preview.Present("workbench", true, "模板预览", true, false, true, applyingTemplate: true, appliedReady: false, updatingApplied: true);
        var window = new Window { Width = canvas[2].GetDouble(), Height = canvas[3].GetDouble(), Content = preview };
        window.Show();
        try
        {
            window.UpdateLayout();
            CompareGeometry(preview, sample.GetProperty("loading"), canvas, "loading");
            Assert.False(Find(preview, "desktop-preview-toolbar").IsEffectivelyVisible);
            Assert.False(Find(preview, "desktop-preview-busy").IsEffectivelyVisible);
            preview.Present("workbench", true, "模板预览", false, false, true, applyingTemplate: true);
            Assert.DoesNotContain(preview.GetVisualDescendants().OfType<Control>(),
                control => AutomationProperties.GetAutomationId(control) == "applied-loading-spinner");
            Assert.False(Find(preview, "applied-render-progress").IsEffectivelyVisible);
            Assert.Contains(borrowedSurface, preview.GetVisualDescendants());
        }
        finally { window.Close(); }
    }

    private static JsonDocument ReadBaseline()
    {
        using var source = typeof(DesktopAppliedTemplateBrowserTests).Assembly.GetManifestResourceStream(
            "Watermark.Avalonia.Tests.Fixtures.DesktopAppliedTemplateBrowserBaseline.json");
        return JsonDocument.Parse(source!);
    }

    private static void CompareGeometry(Control root, JsonElement expected, JsonElement origin, string scenario)
    {
        foreach (var element in expected.EnumerateObject())
        {
            var control = Find(root, element.Name);
            Assert.True(control.IsEffectivelyVisible);
            var point = control.TranslatePoint(default, root)!.Value;
            double[] actual = [point.X + origin[0].GetDouble(), point.Y + origin[1].GetDouble(), control.Bounds.Width, control.Bounds.Height];
            for (var axis = 0; axis < actual.Length; axis++)
            {
                var browser = element.Value[axis].GetDouble();
                Assert.True(Math.Abs(actual[axis] - browser) <= .075,
                    $"{scenario}/{element.Name}[{axis}]: WebView2 {browser} DIP, Avalonia {actual[axis]} DIP.");
            }
        }
    }

    private static Control Find(Control root, string id) =>
        Assert.Single(root.GetSelfAndVisualDescendants().OfType<Control>(), control => AutomationProperties.GetAutomationId(control) == id);
}
