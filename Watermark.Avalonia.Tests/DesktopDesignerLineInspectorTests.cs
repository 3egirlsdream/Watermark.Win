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
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerLineInspectorTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectingLineFromTreeOrCanvas_ShowsTheOriginalBasicInspector(bool fromCanvas)
    {
        using var resource = typeof(DesktopDesignerLineInspectorTests).Assembly.GetManifestResourceStream(
            "Watermark.Avalonia.Tests.Fixtures.DesktopDesignerLineInspectorBrowserBaseline.json")!;
        using var document = JsonDocument.Parse(resource);
        var sample = document.RootElement;
        var dimensions = sample.GetProperty("clientSize");
        var window = new MainWindow(Design()) { MinWidth = 900, Width = dimensions[0].GetDouble(), Height = dimensions[1].GetDouble() };
        window.Show();
        try
        {
            await Settled(window);
            var canvas = Child<TemplateCanvas>(window);
            var tree = Child<DesignerLayerTree>(window);
            var row = Child<Border>(tree, child => AutomationProperties.GetAutomationId(child) == "layer-row-LINE");
            var bounds = Assert.Single(canvas.CurrentFrame!.Layers).Bounds;
            var line = canvas.ViewTransform.Transform(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
            if (fromCanvas) Click(window, canvas, line); else Click(window, row, new Point(72, row.Bounds.Height / 2));

            var inspector = Child<TemplateInspector>(window);
            Assert.Equal("LINE", canvas.Editor!.SelectedControlId);
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<TextBlock>(), child => child.Text is "位置" or "变换");
            var section = Child<Border>(inspector, child => child.Child is StackPanel { Children: [TextBlock { Text: "分割线" }, ..] });
            Rectangle(section, window, sample.GetProperty("section"));
            var options = section.GetVisualDescendants().OfType<RadioButton>().ToArray();
            Assert.Equal(new[] { "横向", "纵向" }, options.Select(AutomationProperties.GetName));
            Rectangle(options[0], window, sample.GetProperty("directions")[0]);
            Rectangle(options[1], window, sample.GetProperty("directions")[1]);
            foreach (var (label, measurement) in new[] { ("粗细", "thicknessTrack"), ("长度", "lengthTrack") })
            {
                var number = Number(section, label);
                var expected = sample.GetProperty(measurement);
                var center = expected[1].GetDouble() + expected[3].GetDouble() / 2;
                var rail = Child<Border>(number.Track, control => control.Name == "PART_ContinuousRail");
                var thumb = Child<Border>(number.Track, control => control.Name == "PART_ThumbSurface");
                var railOrigin = rail.TranslatePoint(default, window)!.Value;
                Near(expected[0].GetDouble(), railOrigin.X, $"{label} 滑轨左沿");
                Near(expected[2].GetDouble(), rail.Bounds.Width, $"{label} 滑轨宽度");
                Near(center, railOrigin.Y + rail.Bounds.Height / 2, $"{label} 滑轨中心");
                Near(center, thumb.TranslatePoint(new Point(0, thumb.Bounds.Height / 2), window)!.Value.Y, $"{label} 手柄中心");
            }
            var color = Child<InspectorColorField>(section);
            Rectangle(color.Swatch, window, sample.GetProperty("colorSwatch"));
            var colorFrame = Child<Border>(color, control => AutomationProperties.GetAutomationId(control) == "inspector-color-input");
            Rectangle(colorFrame, window, sample.GetProperty("colorInput"));
            Near(colorFrame.Bounds.Height / 2, color.Hex.TranslatePoint(new Point(0, color.Hex.Bounds.Height / 2), colorFrame)!.Value.Y, "颜色文本框中心");

            Click(window, row, new Point(72, row.Bounds.Height / 2), MouseButton.Right);
            var menu = Assert.IsType<ContextMenu>(row.ContextMenu);
            Assert.Equal(sample.GetProperty("menu").EnumerateArray().Select(x => x.GetString()), menu.Items.OfType<MenuItem>().Select(x => x.Header as string));
            menu.Close();
            Assert.Equal(1, canvas.Editor.HistoryCount);
            Assert.False(canvas.Editor.IsDirty);
        }
        finally { await window.RequestCloseAsync(); }
    }

    [AvaloniaFact]
    public async Task LineTypeBadge_OpensAndClosesEditableFullPropertiesWithoutChangingTheTemplate()
    {
        var window = new MainWindow(Design());
        window.Show();
        var editor = Child<TemplateCanvas>(window).Editor!;
        try
        {
            await Settled(window);
            var inspector = Child<TemplateInspector>(window);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window.Designer, "renderer");
            var before = renderer.Metrics;
            var original = Global.CanvasSerialize(editor.Draft);
            editor.Select("LINE"); Pump(window);
            var toggle = TypeButton(inspector);
            var badgeSize = toggle.Bounds.Size;
            Assert.Equal("分割线，显示完整属性", AutomationProperties.GetName(toggle));
            Assert.True(toggle.Focus(NavigationMethod.Tab));
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Pump(window);
            Assert.Equal("分割线，显示基础属性", AutomationProperties.GetName(TypeButton(inspector)));
            Assert.True(TypeButton(inspector).IsFocused);
            Assert.Equal(badgeSize, TypeButton(inspector).Bounds.Size);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(before, renderer.Metrics);
            Assert.Equal(1, editor.HistoryCount);

            var x = Number(inspector, "水平坐标");
            x.Number.Value = 5;
            x.CloseEditor();
            await Settled(window);
            Assert.Equal(5, Assert.IsType<WMLine>(editor.Draft.Children[0]).Style.Transform.OffsetXPercent);
            Assert.Equal(2, editor.HistoryCount);
            var expanded = TypeButton(inspector);
            Click(window, expanded, new Point(expanded.Bounds.Width / 2, expanded.Bounds.Height / 2));
            Assert.Equal("分割线，显示完整属性", AutomationProperties.GetName(TypeButton(inspector)));
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<InspectorNumericField>(), field => AutomationProperties.GetName(field.Number) == "水平坐标");

            TypeButton(inspector).Focus(NavigationMethod.Tab);
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Pump(window);
            Assert.Equal("分割线，显示基础属性", AutomationProperties.GetName(TypeButton(inspector)));
            editor.Select(null);
            editor.Select("LINE"); Pump(window);
            Assert.Equal("分割线，显示完整属性", AutomationProperties.GetName(TypeButton(inspector)));
            Assert.True(editor.Undo());
            await Settled(window);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally { editor.MarkSaved(); await window.RequestCloseAsync(); }
    }

    private static WMCanvas Design() => new()
    {
        ID = "LINE-INSPECTOR", Name = "完整设计器窄窗参照", LayoutSchemaVersion = 2,
        ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF",
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
        Children = [new WMLine { ID = "LINE", Name = "测试分割线", PNode = new(0, "0"), Thickness = 2,
            Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(40) }, LengthPercent = 40 }]
    };

    private static T Child<T>(Control root, Func<T, bool>? predicate = null) where T : Control =>
        Assert.Single(root.GetVisualDescendants().OfType<T>(), control => predicate?.Invoke(control) != false);
    private static Button TypeButton(Control root) => Child<Button>(root, child => AutomationProperties.GetAutomationId(child) == "desktop-line-properties-toggle");
    private static InspectorNumericField Number(Control root, string name) => Child<InspectorNumericField>(root, field => AutomationProperties.GetName(field.Number) == name);
    private static void Pump(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private static async Task Settled(MainWindow window)
    {
        await ((Task)NativeDesignerTestAccess.Field(window.Designer, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));
        Pump(window);
    }

    private static void Click(Window window, Control target, Point point, MouseButton button = MouseButton.Left)
    {
        var position = target.TranslatePoint(point, window)!.Value;
        window.MouseDown(position, button);
        window.MouseUp(position, button);
        Pump(window);
    }

    private static void Rectangle(Control control, Window window, JsonElement expected)
    {
        var position = control.TranslatePoint(default, window)!.Value;
        var actual = new[] { position.X, position.Y, control.Bounds.Width, control.Bounds.Height };
        for (var i = 0; i < actual.Length; i++)
            Assert.True(Math.Abs(expected[i].GetDouble() - actual[i]) <= .6, $"{control.GetType().Name} rectangle at {i}: original {expected}, native [{string.Join(",", actual)}]");
    }

    private static void Near(double expected, double actual, string field) =>
        Assert.True(Math.Abs(expected - actual) <= .6, $"{field}: original {expected}, native {actual}");
}
