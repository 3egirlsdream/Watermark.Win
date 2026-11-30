using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeInspectorSectionsTests
{
    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public void DesktopFrame_UsesOriginalLabelsAndTheSameDisabledHints(bool effects)
    {
        var editor = Editor(effects); editor.Select(null); using var inspector = new TemplateInspector(); inspector.Display(editor);
        var window = new Window { Width = 300, Height = 1000, Content = inspector }; window.Show(); Pump();
        try
        {
            var group = inspector.GetVisualDescendants().OfType<StackPanel>().Single(panel => panel.Children.FirstOrDefault() is TextBlock { Text: "外框外观" });
            Assert.Equal(effects ? new[] { "圆角半径", "阴影范围", "模糊强度" } : Array.Empty<string>(), VisibleNumbers(group).Select(field => AutomationProperties.GetName(field.Number)));
            var hints = Hints(group); Assert.Equal(effects ? 0 : 3, hints.Length); foreach (var hint in hints) { CheckHint(hint); Assert.StartsWith("在“外框”中", ((TextBlock)hint.Child!).Text); }
        }
        finally { window.Close(); }
    }

    public static IEnumerable<object[]> EffectCases =>
        from width in new[] { 320, 393 }
        from enabled in new[] { false, true }
        from section in new[] { WMTemplateMobileInspectorSection.ContainerCorner, WMTemplateMobileInspectorSection.ContainerShadow, WMTemplateMobileInspectorSection.ContainerBlur, WMTemplateMobileInspectorSection.ContainerImage }
        select new object[] { width, enabled, section };

    [AvaloniaTheory]
    [MemberData(nameof(EffectCases))]
    public void ContainerEffects_OnlyShowTheRequestedParametersAndOriginalDisabledHints(int width, bool enabled, WMTemplateMobileInspectorSection section)
    {
        using var inspector = new TemplateInspector { MobileStyle = true, SectionFilter = section }; var editor = Editor(enabled); inspector.Display(editor);
        var window = new Window { Width = width, Height = 870, Content = inspector }; window.Show(); Pump();
        try
        {
            var expected = section switch { WMTemplateMobileInspectorSection.ContainerCorner => new[] { "圆角半径" }, WMTemplateMobileInspectorSection.ContainerShadow => new[] { "阴影范围" }, WMTemplateMobileInspectorSection.ContainerBlur => new[] { "模糊强度" }, _ => new[] { "圆角半径", "阴影范围", "模糊强度" } };
            Assert.Equal(enabled ? expected : [], VisibleNumbers(inspector).Select(field => AutomationProperties.GetName(field.Number)));
            Assert.Equal(section == WMTemplateMobileInspectorSection.ContainerImage ? 5 : 0, inspector.GetVisualDescendants().OfType<ToggleSwitch>().Count(toggle => toggle.IsEffectivelyVisible));
            Assert.Contains(inspector.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == "容器效果");
            var hints = Hints(inspector); Assert.Equal(enabled ? 0 : expected.Length, hints.Length);
            foreach (var hint in hints) CheckHint(hint);
            Assert.Equal(enabled && section is WMTemplateMobileInspectorSection.ContainerShadow or WMTemplateMobileInspectorSection.ContainerImage ? 1 : 0,
                inspector.GetVisualDescendants().OfType<InspectorColorField>().Count(field => field.IsEffectivelyVisible));
            foreach (var label in expected)
            {
                var hint = label switch { "圆角半径" => "在“图片”中开启圆角后可调整半径。", "阴影范围" => "在“图片”中开启阴影后可调整样式。", _ => "在“图片”中开启背景模糊后可调整强度。" };
                if (!enabled) Assert.Contains(hints, field => ((TextBlock)field.Child!).Text == hint);
            }
            Assert.Equal(1, editor.HistoryCount); Assert.False(editor.IsTransactionActive);
        }
        finally { window.Close(); }
    }

    public static IEnumerable<object[]> SpacingCases =>
        from width in new[] { 320, 393 }
        from section in new[] { WMTemplateMobileInspectorSection.MarginTop, WMTemplateMobileInspectorSection.MarginRight, WMTemplateMobileInspectorSection.MarginBottom, WMTemplateMobileInspectorSection.MarginLeft, WMTemplateMobileInspectorSection.Padding, WMTemplateMobileInspectorSection.Overflow, WMTemplateMobileInspectorSection.Spacing }
        select new object[] { width, section };

    [AvaloniaTheory]
    [MemberData(nameof(SpacingCases))]
    public void SpacingSections_KeepOriginalSideLabelsAndIsolatePaddingAndOverflow(int width, WMTemplateMobileInspectorSection section)
    {
        using var inspector = new TemplateInspector { MobileStyle = true, SectionFilter = section }; var editor = Editor(true); inspector.Display(editor);
        var window = new Window { Width = width, Height = 870, Content = inspector }; window.Show(); Pump();
        try
        {
            var expected = section switch { WMTemplateMobileInspectorSection.MarginTop => new[] { "上外边距" }, WMTemplateMobileInspectorSection.MarginRight => new[] { "右外边距" }, WMTemplateMobileInspectorSection.MarginBottom => new[] { "下外边距" }, WMTemplateMobileInspectorSection.MarginLeft => new[] { "左外边距" }, WMTemplateMobileInspectorSection.Padding => new[] { "统一内边距" }, WMTemplateMobileInspectorSection.Overflow => [], _ => new[] { "上外边距", "右外边距", "下外边距", "左外边距", "统一内边距" } };
            Assert.Equal(expected, VisibleNumbers(inspector).Select(field => AutomationProperties.GetName(field.Number)));
            Assert.Equal(section is WMTemplateMobileInspectorSection.Overflow or WMTemplateMobileInspectorSection.Spacing ? 1 : 0,
                inspector.GetVisualDescendants().OfType<InspectorOptionGroup<WMOverflow>>().Count(field => field.IsEffectivelyVisible));
            var title = section switch { WMTemplateMobileInspectorSection.MarginTop => "上边距（相对画布短边）", WMTemplateMobileInspectorSection.MarginRight => "右边距（相对画布短边）", WMTemplateMobileInspectorSection.MarginBottom => "下边距（相对画布短边）", WMTemplateMobileInspectorSection.MarginLeft => "左边距（相对画布短边）", WMTemplateMobileInspectorSection.Padding => "内边距（相对画布短边）", WMTemplateMobileInspectorSection.Overflow => "溢出内容", _ => "间距（相对画布短边）" };
            Assert.Contains(inspector.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == title);
            foreach (var field in VisibleNumbers(inspector)) { Assert.Equal(.1m, field.Number.Increment); Assert.Equal(25m, field.Number.Maximum); Assert.Equal(AutomationProperties.GetName(field.Number) == "统一内边距" ? 0m : -25m, field.Number.Minimum); }
            Assert.Equal(1, editor.HistoryCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(320, false, false)] [InlineData(393, false, false)] [InlineData(320, true, false)] [InlineData(393, true, false)]
    [InlineData(320, false, true)] [InlineData(393, false, true)] [InlineData(320, true, true)] [InlineData(393, true, true)]
    public void MobileCanvasEffects_ShowOriginalHintsUntilEnabled(int width, bool frame, bool enabled)
    {
        var editor = Editor(enabled); using var controls = new MobileCanvasControls(() => editor, () => true); controls.Present();
        var view = controls.Views[frame ? WMMobileEditorTool.TemplateCanvasFrame : WMMobileEditorTool.TemplateCanvasImage];
        var window = new Window { Width = width, Height = 870, Content = view }; window.Show(); Pump();
        try
        {
            var hints = Hints(view); Assert.Equal(enabled ? 0 : 3, hints.Length); foreach (var hint in hints) CheckHint(hint);
            if (!enabled) Assert.All(hints, hint => Assert.StartsWith(frame ? "在“外框”中" : "在“图片”中", ((TextBlock)hint.Child!).Text));
            var toggle = view.GetVisualDescendants().OfType<ToggleSwitch>().Single(field => AutomationProperties.GetName(field) == (frame ? "外框圆角" : "图片圆角"));
            var before = Global.CanvasSerialize(editor.Draft); toggle.IsChecked = !enabled; controls.Present(); Pump(); Assert.Equal(enabled ? 1 : 2, Hints(view).Length);
            Assert.Equal(2, editor.HistoryCount); Assert.True(editor.Undo()); controls.Present(); Assert.Equal(before, Global.CanvasSerialize(editor.Draft));
        }
        finally { window.Close(); }
    }

    private static InspectorNumericField[] VisibleNumbers(Control root) => root.GetVisualDescendants().OfType<InspectorNumericField>().Where(field => field.IsEffectivelyVisible).ToArray();
    private static Border[] Hints(Control root) => root.GetVisualDescendants().OfType<Border>().Where(field => field.IsEffectivelyVisible && field.Classes.Contains("inspector-operation-hint")).ToArray();
    private static void CheckHint(Border hint)
    {
        Assert.Equal(new CornerRadius(8), hint.CornerRadius); Assert.Equal(new Thickness(10, 9), hint.Padding); Assert.Equal("#fff1f3f6", hint.Background!.ToString());
        var text = Assert.IsType<TextBlock>(hint.Child); Assert.Equal(11, text.FontSize); Assert.Equal(15.95, text.LineHeight, 3); Assert.Equal(TextWrapping.Wrap, text.TextWrapping); Assert.Equal("#ff6e7a89", text.Foreground!.ToString());
    }
    private static WMTemplateEditorState Editor(bool effects)
    {
        WMImage Properties() => new() { Show = true, EnableRadius = effects, EnableShadow = effects, EnableGaussianBlur = effects };
        var node = new WMContainer { ID = "NODE", ContainerProperties = Properties(), Style = new() { Position = WMPosition.Absolute, Margin = new(1, 2, 3, 4), Padding = new(2) } };
        var canvas = new WMCanvas { LayoutSchemaVersion = 2, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 600, ReferenceHeight = 400 }, ImageProperties = Properties(), FrameProperties = new() { EnableRadius = effects, EnableShadow = effects, EnableGaussianBlur = effects }, Children = [node] };
        WMPosterAssetSlots.EnsurePrimary(canvas); var editor = WMTemplateEditorState.Create(canvas, trackDefaultPrimary: false, upgradeLayoutToV3: false); editor.Select("NODE"); return editor;
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
}
