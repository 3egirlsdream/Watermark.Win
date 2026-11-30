using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
    public void ScopeCheckboxKeepsTheKeyboardOutlineOnTheSquareAndPreservesFooterLayout()
    {
        var footer = new DesktopAppliedTemplateFooter { VerticalAlignment = VerticalAlignment.Top };
        var changes = new List<WMApplyScope>();
        var commands = new List<string>();
        footer.ScopeChanged += changes.Add;
        footer.CancelRequested += () => commands.Add("cancel");
        footer.SaveTemplateRequested += () => commands.Add("save-template");
        footer.ApplyRequested += () => commands.Add("apply");
        footer.Present(WMApplyScope.Current, 2, ready: true, busy: false);
        var window = new Window { Width = 310, Height = 220, Content = footer };
        window.Show();
        try
        {
            window.UpdateLayout();
            var scope = Assert.IsType<CheckBox>(Find(footer, "applied-scope"));
            var square = Find(footer, "applied-scope-box");
            var label = Find(footer, "applied-scope-label");
            var apply = Find(footer, "applied-apply");
            var initialGeometry = new[] { Bounds(square), Bounds(label), Bounds(apply) };
            var outline = Assert.Single(scope.GetVisualDescendants().OfType<DesktopAccountFocusOutline>());
            Assert.Null(scope.FocusAdorner);
            Assert.False(scope.ClipToBounds);
            Assert.False(outline.IsVisible);

            Assert.True(Find(footer, "applied-cancel").Focus(NavigationMethod.Tab));
            Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            window.UpdateLayout();
            Assert.True(scope.IsFocused && outline.IsVisible);
            Assert.Equal(Bounds(square).Inflate(4), Bounds(outline));
            Assert.Equal(initialGeometry, new[] { Bounds(square), Bounds(label), Bounds(apply) });

            Press(PhysicalKey.Space);
            Assert.Equal([WMApplyScope.Selected], changes);
            Assert.Empty(commands);
            footer.Present(WMApplyScope.Selected, 2, ready: true, busy: false);
            window.UpdateLayout();
            Assert.True(scope.IsFocused && outline.IsVisible);
            Assert.Equal("应用模板到 2 张图片", Assert.IsAssignableFrom<TextBlock>(Find(footer, "applied-apply-label")).Text);
            Press(PhysicalKey.Tab);
            Assert.False(outline.IsVisible);
            Assert.True(Find(footer, "applied-cancel").IsFocused);
        }
        finally { window.Close(); }

        Rect Bounds(Control element) => new(element.TranslatePoint(default, footer)!.Value, element.Bounds.Size);
        void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, modifiers);
            window.KeyReleaseQwerty(key, modifiers);
        }
    }

    [AvaloniaFact]
    public void FooterCommandsShowPressedAndBusyFeedbackWithoutMovingOrActivating()
    {
        var footer = new DesktopAppliedTemplateFooter { VerticalAlignment = VerticalAlignment.Top };
        var committed = 0;
        footer.ApplyRequested += () => committed++;
        footer.Present(WMApplyScope.Current, 2, ready: true, busy: false);
        var window = new Window { Width = 339, Height = 220, Content = footer };
        window.Show();
        try
        {
            window.UpdateLayout();
            var commands = new[] { "applied-cancel", "applied-save-template", "applied-apply" }
                .Select(id => Assert.IsAssignableFrom<Button>(Find(footer, id))).ToArray();
            var apply = commands[2];
            var frame = Assert.Single(apply.GetVisualDescendants().OfType<Border>(),
                border => border.Name == "PART_WorkspaceButtonFrame");
            frame.Transitions = null;
            foreach (var command in commands) command.Transitions = null;
            var label = Find(footer, "applied-apply-label");
            var geometry = new[] { Bounds(apply), Bounds(label) };
            Assert.Equal(3, frame.BoxShadow.Count);
            Assert.Equal(3, frame.BoxShadow[0].OffsetY);
            var point = Bounds(apply).Center;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            Assert.True(apply.IsPressed);
            Assert.Equal(5, frame.BoxShadow[0].OffsetY);
            Assert.Equal(0, committed);
            var outside = new Point(2, 190);
            window.MouseMove(outside);
            window.MouseUp(outside, MouseButton.Left);
            Assert.False(apply.IsPressed);
            Assert.Equal(0, committed);

            footer.Present(WMApplyScope.Current, 2, ready: true, busy: true, allowScopeChangeWhileBusy: true);
            window.UpdateLayout();
            Assert.All(commands, command =>
            {
                Assert.False(command.IsEffectivelyEnabled);
                Assert.Equal(.38, command.Opacity);
            });
            Assert.True(Find(footer, "applied-scope").IsEffectivelyEnabled);
            Assert.Equal(0, frame.BoxShadow.Count);
            Assert.Equal(geometry, new[] { Bounds(apply), Bounds(label) });

            footer.Present(WMApplyScope.Current, 2, ready: true, busy: false);
            Assert.All(commands, command => Assert.Equal(1, command.Opacity));
            Assert.Equal(3, frame.BoxShadow[0].OffsetY);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(1, committed);
        }
        finally { window.Close(); }

        Rect Bounds(Control control) => new(control.TranslatePoint(default, window)!.Value, control.Bounds.Size);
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
            var id = element.Name.Replace("applied-full-editor", "applied-save-template", StringComparison.Ordinal);
            var control = Find(root, id);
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
