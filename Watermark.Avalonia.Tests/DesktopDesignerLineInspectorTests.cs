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
    [AvaloniaFact]
    public async Task LayoutToggleOpensLinePlacementWithoutChangingTheTemplate()
    {
        var document = Design();
        var window = new MainWindow(document);
        window.Show();
        var editor = Child<TemplateCanvas>(window).Editor!;
        try
        {
            await Settled(window);
            var inspector = Child<TemplateInspector>(window);
            var overlay = Child<TemplateLayoutOverlay>(window);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window.Designer, "renderer");
            var before = renderer.Metrics;
            var original = Global.CanvasSerialize(editor.Draft);
            editor.Select("LINE");
            Pump(window);
            var trigger = Child<Button>(overlay, button => AutomationProperties.GetName(button) == "布局");
            Assert.True(trigger.Focus(NavigationMethod.Tab));
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Pump(window);
            Assert.True(overlay.IsOpen);
            Assert.Equal(1, editor.HistoryCount);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(before, renderer.Metrics);
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<InspectorNumericField>(), field =>
                AutomationProperties.GetName(field.Number) == "水平坐标");

            Child<Expander>(overlay, options => AutomationProperties.GetName(options) == "高级布局").IsExpanded = true;
            Pump(window);
            var distance = Number(overlay, "水平坐标");
            distance.Number.Value = 5;
            distance.CloseEditor();
            await Settled(window);
            Assert.Equal(5, Assert.IsType<WMLine>(editor.Draft.Children[0]).Style.Transform.OffsetXPercent);
            Assert.Equal(2, editor.HistoryCount);
            trigger.Focus(NavigationMethod.Tab);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Pump(window);
            Assert.False(overlay.IsOpen);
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
    private static InspectorNumericField Number(Control root, string name) => Child<InspectorNumericField>(root, field => AutomationProperties.GetName(field.Number) == name);
    private static void Pump(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private static async Task Settled(MainWindow window)
    {
        await ((Task)NativeDesignerTestAccess.Field(window.Designer, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));
        Pump(window);
    }

}
