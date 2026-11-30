using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerNodePropertiesTests
{
    [AvaloniaTheory]
    [InlineData("container", "容器", "选择背景图片")]
    [InlineData("text", "文字", "编辑文字内容")]
    [InlineData("logo", "图标", "选择图片素材")]
    public async Task LayerSelection_ShowsContentAndAppearanceWithLayoutInTheCanvasOverlay(string kind, string type, string contentCommand)
    {
        var window = new MainWindow(Design()) { MinWidth = 900, Width = 1260, Height = 850 };
        window.Show();
        try
        {
            await Settle(window);
            var inspector = Find<TemplateInspector>(window);
            var overlay = Find<TemplateLayoutOverlay>(window);
            var tree = Find<DesignerLayerTree>(window);
            var editor = Find<TemplateCanvas>(window).Editor!;
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var metrics = renderer.Metrics;
            var original = Global.CanvasSerialize(editor.Draft);
            var history = editor.HistoryCount;

            overlay.Open();
            Select(window, tree, kind);
            Pump(window);
            Assert.Equal(kind, editor.SelectedControlId);
            var badge = Find<Border>(inspector, control => AutomationProperties.GetName(control) == "类型");
            Assert.Equal(type, Assert.IsType<TextBlock>(badge.Child).Text);
            Assert.True(Find<Button>(inspector, button => AutomationProperties.GetName(button) == contentCommand).IsEnabled);
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<Control>(), control =>
                AutomationProperties.GetName(control) is "水平参考对象" or "定位方式" or "层叠顺序");
            Assert.Contains(overlay.GetVisualDescendants().OfType<Control>(), field => AutomationProperties.GetName(field) == "定位方式");

            var field = inspector.GetVisualDescendants().OfType<InspectorColorField>().FirstOrDefault();
            if (field is not null)
                Near(((Control)field.Hex.Parent!).Bounds.Height / 2, field.Hex.TranslatePoint(new Point(0, field.Hex.Bounds.Height / 2), (Control)field.Hex.Parent!)!.Value.Y, "颜色文本框中心");

            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(history, editor.HistoryCount);
            Assert.Equal(metrics, renderer.Metrics);
            Assert.False(editor.IsDirty);
        }
        finally { await window.RequestCloseAsync(); }
    }

    [AvaloniaFact]
    public async Task NewLogo_TransparencyUndoAndRedoRestoreExactConfigurationWithoutDecodingAgain()
    {
        var document = Design();
        document.Children.Clear();
        var window = new MainWindow(document) { MinWidth = 900, Width = 900, Height = 640 };
        window.Show();
        var editor = Find<TemplateCanvas>(window).Editor!;
        try
        {
            await Settle(window);
            NativeLayerTestActions.AddLayer(window, "图标");
            await Settle(window);
            var logo = Assert.IsType<WMLogo>(Assert.Single(editor.Draft.Children));
            Assert.Equal(logo.ID, editor.SelectedControlId);
            var baseline = Global.CanvasSerialize(editor.Draft);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var before = renderer.Metrics!;
            var toggle = Find<ToggleSwitch>(Find<TemplateInspector>(window), control => AutomationProperties.GetName(control) == "白色转透明");
            var point = toggle.TranslatePoint(new Point(toggle.Bounds.Width / 2, toggle.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            await Settle(window);
            Assert.True(logo.White2Transparent);
            Assert.Equal(3, editor.HistoryCount);
            var enabled = Global.CanvasSerialize(editor.Draft);

            Assert.True(editor.Undo());
            await Settle(window);
            Assert.Equal(baseline, Global.CanvasSerialize(editor.Draft));
            Assert.True(editor.Redo());
            await Settle(window);
            Assert.Equal(enabled, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(before.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(before.ResourceDecodeCount, renderer.Metrics.ResourceDecodeCount);
            Assert.Equal(before.CompositeCount + 3, renderer.Metrics.CompositeCount);
            Assert.Equal(before.EncodeCount, renderer.Metrics.EncodeCount);
        }
        finally
        {
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    private static WMCanvas Design()
    {
        IWMControl[] layers =
        [
            new WMContainer { ID = "container", Name = "卡片", BackgroundColor = "#FFE4D6FF" },
            new WMText { ID = "text", Name = "文字", FontFamily = Global.DefaultFont, Exifs = [new() { Prefix = "文字" }] },
            new WMLogo { ID = "logo", Name = "图标" }
        ];
        foreach (var layer in layers)
            layer.Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(20) };
        return new WMCanvas
        {
            ID = "NODE-PROPERTIES", Name = "桌面属性参照", LayoutSchemaVersion = 2,
            ImageProperties = new() { Show = false }, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
            Children = [.. layers]
        };
    }

    private static T Find<T>(Control root, Func<T, bool>? predicate = null) where T : Control =>
        Assert.Single(root.GetVisualDescendants().OfType<T>(), control => predicate?.Invoke(control) != false);

    private static void Select(Window window, DesignerLayerTree tree, string kind)
    {
        var row = Find<Border>(tree, child => AutomationProperties.GetAutomationId(child) == $"layer-row-{kind}");
        var point = row.TranslatePoint(new Point(72, row.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Pump(window);
    }

    private static void Near(double expected, double actual, string field) =>
        Assert.True(Math.Abs(expected - actual) <= .6, $"{field}: original {expected}, native {actual}");

    private static void Pump(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }

    private static async Task Settle(Window window)
    {
        Pump(window);
        await ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));
        Pump(window);
    }
}
