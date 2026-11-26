using System.Text.Json;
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
    public async Task LayerSelection_ShowsOriginalBasicPropertiesAndRetainsCompleteEditing(string kind, string type, string completeCommand)
    {
        using var resource = GetType().Assembly.GetManifestResourceStream(
            "Watermark.Avalonia.Tests.Fixtures.DesktopDesignerNodePropertiesBrowserBaseline.json")!;
        using var baseline = JsonDocument.Parse(resource);
        var sample = baseline.RootElement.GetProperty(kind);
        var size = baseline.RootElement.GetProperty("clientSize");
        var window = new MainWindow(Design()) { MinWidth = 900, Width = size[0].GetDouble(), Height = size[1].GetDouble() };
        window.Show();
        try
        {
            await Settle(window);
            var inspector = Find<TemplateInspector>(window);
            var tree = Find<DesignerLayerTree>(window);
            var editor = Find<TemplateCanvas>(window).Editor!;
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var metrics = renderer.Metrics;
            var original = Global.CanvasSerialize(editor.Draft);
            var history = editor.HistoryCount;

            Select(window, tree, kind);
            Assert.Equal(kind, editor.SelectedControlId);
            var heading = sample.GetProperty("heading").GetString();
            var section = Find<Border>(inspector, control =>
                control.Child is StackPanel { Children: [TextBlock title, ..] } &&
                (int)title.FontWeight == 780);
            Assert.Equal(heading, Assert.IsAssignableFrom<TextBlock>(Assert.IsType<StackPanel>(section.Child).Children[0]).Text);
            Rectangle(section, window, sample.GetProperty("section"));
            var badge = Badge(inspector, kind);
            Rectangle(badge, window, baseline.RootElement.GetProperty("badge"));
            Assert.Equal($"{type}，显示完整属性", AutomationProperties.GetName(badge));
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == completeCommand);
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<TextBlock>(), label => label.Text is "位置" or "变换");

            if (sample.TryGetProperty("colorSwatch", out var swatch))
            {
                var color = Find<InspectorColorField>(section);
                Rectangle(color.Swatch, window, swatch);
                var frame = Find<Border>(color, child => AutomationProperties.GetAutomationId(child) == "inspector-color-input");
                Rectangle(frame, window, sample.GetProperty("colorInput"));
                Near(frame.Bounds.Height / 2,
                    color.Hex.TranslatePoint(new Point(0, color.Hex.Bounds.Height / 2), frame)!.Value.Y, "颜色文本框中心");
            }

            if (kind == "text")
            {
                var font = Find<NativeSelect>(section, select => AutomationProperties.GetName(select) == "字体");
                Rectangle(font, window, sample.GetProperty("font"));
                var import = Find<Button>(section, button => AutomationProperties.GetName(button) == "导入字体");
                Rectangle(import, window, sample.GetProperty("import"));
                foreach (var (label, key) in new[] { ("字号", "sizeTrack"), ("字距", "spacingTrack") })
                    Track(section, window, label, sample.GetProperty(key));
            }
            else
            {
                var switches = section.GetVisualDescendants().OfType<InspectorSwitchField>().ToArray();
                Assert.Equal(kind == "container" ? ["允许作为可替换图片槽"] :
                    new[] { "允许作为可替换图片槽", "白色转透明", "自动识别品牌 Logo" }, switches.Select(field => field.Caption.Text));
                foreach (var (field, measurement) in switches.Zip(sample.GetProperty("switches").EnumerateArray()))
                {
                    Rectangle(field, window, measurement.GetProperty("card"));
                    Rectangle(Find<Border>(field.Toggle, control => control.Name == "SwitchTrack"), window, measurement.GetProperty("track"));
                    Rectangle(Find<Border>(field.Toggle, control => control.Name == "SwitchThumb"), window, measurement.GetProperty("thumb"));
                    Near(field.Bounds.Height / 2, field.Caption.TranslatePoint(new Point(0, field.Caption.Bounds.Height / 2), field)!.Value.Y, field.Caption.Text!);
                    Assert.Equal(measurement.GetProperty("lines").GetInt32(), field.Caption.TextLayout.TextLines.Count);
                }
            }

            Assert.True(badge.Focus(NavigationMethod.Tab));
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Pump(window);
            Assert.True(Badge(inspector, kind).IsFocused);
            Assert.Equal($"{type}，显示基础属性", AutomationProperties.GetName(Badge(inspector, kind)));
            Assert.True(Find<Button>(inspector, button => AutomationProperties.GetName(button) == completeCommand).IsEnabled);
            Assert.Contains(inspector.GetVisualDescendants().OfType<InspectorNumericField>(), field =>
                AutomationProperties.GetName(field.Number) == "水平坐标");
            Select(window, tree, kind == "container" ? "text" : "container");
            Assert.Equal(kind == "container" ? "text" : "container", editor.SelectedControlId);
            Select(window, tree, kind);
            Assert.Equal(kind, editor.SelectedControlId);
            Assert.Equal($"{type}，显示完整属性", AutomationProperties.GetName(Badge(inspector, kind)));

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
            new WMContainer { ID = "container", Name = "容器" },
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

    private static Button Badge(Control inspector, string kind) =>
        Find<Button>(inspector, button => AutomationProperties.GetAutomationId(button) == $"desktop-{kind}-properties-toggle");

    private static void Select(Window window, DesignerLayerTree tree, string kind)
    {
        var row = Find<Border>(tree, child => AutomationProperties.GetAutomationId(child) == $"layer-row-{kind}");
        var point = row.TranslatePoint(new Point(72, row.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Pump(window);
    }

    private static void Track(Control section, Window window, string label, JsonElement source)
    {
        var numeric = Find<InspectorNumericField>(section, field => AutomationProperties.GetName(field.Number) == label);
        var rail = Find<Border>(numeric.Track, border => border.Name == "PART_ContinuousRail");
        var thumb = Find<Border>(numeric.Track, border => border.Name == "PART_ThumbSurface");
        var origin = rail.TranslatePoint(default, window)!.Value;
        var middle = source[1].GetDouble() + source[3].GetDouble() / 2;
        Near(source[0].GetDouble(), origin.X, $"{label} 滑轨左沿");
        Near(source[2].GetDouble(), rail.Bounds.Width, $"{label} 滑轨宽度");
        Near(middle, origin.Y + rail.Bounds.Height / 2, $"{label} 滑轨中心");
        Near(middle, thumb.TranslatePoint(new Point(0, thumb.Bounds.Height / 2), window)!.Value.Y, $"{label} 手柄中心");
    }

    private static void Rectangle(Control control, Window window, JsonElement source)
    {
        var origin = control.TranslatePoint(default, window)!.Value;
        var bounds = new[] { origin.X, origin.Y, control.Bounds.Width, control.Bounds.Height };
        for (var i = 0; i < bounds.Length; i++)
            Near(source[i].GetDouble(), bounds[i], $"{control.GetType().Name} bounds[{i}]");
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
