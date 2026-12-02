using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerCanvasFocusTests
{
    [AvaloniaFact]
    public async Task FullDesigner_FocusBorderFollowsLayerClickTabDragAndUndo()
    {
        await using var scene = await Scene.OpenAsync();
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var initialMetrics = scene.Renderer.Metrics!;
        var line = scene.LineCenter();
        scene.CheckBorder("initial");

        scene.Click(scene.Canvas, line);
        Assert.True(scene.Canvas.IsFocused);
        Assert.Equal("LINE", scene.Editor.SelectedControlId);
        scene.CheckBorder("layerFromInitialFocus");
        scene.Key(PhysicalKey.Tab);
        Assert.True(scene.Name.IsFocused);
        scene.CheckBorder("nameViaTab");
        scene.Key(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.True(scene.Canvas.IsFocused);
        scene.CheckBorder("canvasViaShiftTab");
        Assert.Equal(initialMetrics, scene.Renderer.Metrics);
        Assert.Equal(1, scene.Editor.HistoryCount);

        var start = scene.Canvas.TranslatePoint(line, scene.Window)!.Value;
        var end = start + new Vector(46, 13);
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        scene.Window.MouseUp(end, MouseButton.Left);
        await scene.SettleAsync();
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.Equal(initialMetrics.CompositeCount + 1, scene.Renderer.Metrics!.CompositeCount);
        Assert.Equal(initialMetrics.DecodeCount, scene.Renderer.Metrics.DecodeCount);
        Assert.Equal(initialMetrics.EncodeCount, scene.Renderer.Metrics.EncodeCount);
        scene.CheckBorder("dragFromKeyboardFocusedCanvas");
        scene.Key(PhysicalKey.Z, RawInputModifiers.Control);
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
        scene.CheckBorder("dragFromKeyboardFocusedCanvas");

        scene.Click(scene.Canvas, new Point(scene.Canvas.Bounds.Width - 12, 90));
        Assert.Null(scene.Editor.SelectedControlId);
        scene.CheckBorder("blankFromKeyboardFocusedCanvas");
        var row = Assert.Single(scene.Window.GetVisualDescendants().OfType<Border>(), child => AutomationProperties.GetAutomationId(child) == "layer-row-LINE");
        scene.Click(row, new Point(73, row.Bounds.Height / 2));
        Assert.False(scene.Canvas.IsFocused);
        scene.CheckBorder("layerTree");
        scene.Click(scene.Canvas, line);
        Assert.True(scene.Canvas.IsFocused);
        scene.CheckBorder("layerFromPointerFocusedRow");
        scene.Key(PhysicalKey.ArrowRight);
        await scene.SettleAsync();
        scene.CheckBorder("arrowOnPointerFocusedCanvas");
        scene.Key(PhysicalKey.Z, RawInputModifiers.Control);
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
    }

    [AvaloniaFact]
    public async Task FullDesigner_PointerFocusStaysHiddenAndKeyboardFocusTransfersFromName()
    {
        await using var scene = await Scene.OpenAsync();
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics;
        var line = scene.LineCenter();
        scene.Click(scene.Canvas, new Point(scene.Canvas.Bounds.Width - 12, 90));
        Assert.True(scene.Canvas.IsFocused);
        scene.CheckBorder("blankFromInitialFocus");
        scene.Click(scene.Canvas, line);
        scene.CheckBorder("layerWithinPointerFocusedCanvas");
        scene.Click(scene.Name, new Point(25, scene.Name.Bounds.Height / 2));
        Assert.True(scene.Name.IsFocused);
        scene.Click(scene.Canvas, line);
        scene.CheckBorder("layerFromPointerFocusedName");
        scene.Key(PhysicalKey.Tab);
        Assert.True(scene.Name.IsFocused);
        scene.CheckBorder("nameViaTab");
        scene.Click(scene.Canvas, line);
        scene.CheckBorder("layerFromKeyboardFocusedName");
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(metrics, scene.Renderer.Metrics);
        Assert.Equal(1, scene.Editor.HistoryCount);
    }

    private static JsonDocument Baseline()
    {
        using var resource = typeof(DesktopDesignerCanvasFocusTests).Assembly.GetManifestResourceStream(
            "Watermark.Avalonia.Tests.Fixtures.DesktopDesignerCanvasFocusBrowserBaseline.json")!;
        return JsonDocument.Parse(resource);
    }

    internal static void CheckBorderPixels(TemplateCanvas canvas, bool visible)
    {
        using var baseline = Baseline();
        CheckBorderPixels(canvas, visible, baseline.RootElement);
    }

    private static void CheckBorderPixels(TemplateCanvas canvas, bool visible, JsonElement sample)
    {
        const int scale = 2;
        var background = sample.GetProperty("stageColor").EnumerateArray().Select(channel => channel.GetDouble()).ToArray();
        var shade = sample.GetProperty("borderColor").EnumerateArray().Select(channel => channel.GetDouble()).ToArray();
        var thickness = sample.GetProperty("borderWidth").GetInt32() * scale;
        using var target = new RenderTargetBitmap(PixelSize.FromSize(canvas.Bounds.Size, scale));
        using (var context = target.CreateDrawingContext())
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
        {
            if (canvas.StageBackground is ISolidColorBrush { Color.A: 0 })
            {
                // The inline applied canvas is transparent over the workspace backdrop.
                var fill = new SolidColorBrush(global::Avalonia.Media.Color.FromRgb((byte)background[0], (byte)background[1], (byte)background[2]));
                context.FillRectangle(fill, new Rect(canvas.Bounds.Size));
            }
            canvas.Render(context);
        }
        using var buffer = new MemoryStream();
        target.Save(buffer);
        using var image = SKBitmap.Decode(buffer.ToArray());
        for (var depth = 0; depth <= thickness; depth++)
        {
            var edge = visible && depth < thickness;
            var expected = background.Select((channel, index) => edge ? Math.Round(channel * (1 - shade[3]) + shade[index] * shade[3]) : channel).ToArray();
            foreach (var (x, y) in new[] { (40, depth), (depth, 40), (40, image.Height - depth - 1), (image.Width - depth - 1, 40) })
            {
                var pixel = image.GetPixel(x, y);
                Assert.True(Math.Abs(expected[0] - pixel.Red) <= 1 && Math.Abs(expected[1] - pixel.Green) <= 1 && Math.Abs(expected[2] - pixel.Blue) <= 1,
                    $"Focus edge at {x},{y}, visible={visible}: expected [{string.Join(", ", expected)}], actual {pixel}");
            }
        }
    }

    private sealed class Scene(MainWindow window, TemplateCanvas canvas, JsonDocument baseline) : IAsyncDisposable
    {
        public MainWindow Window { get; } = window;
        public TemplateCanvas Canvas { get; } = canvas;
        public WMTemplateEditorState Editor => Canvas.Editor!;
        public WMNativeDesignerSession Renderer => (WMNativeDesignerSession)NativeDesignerTestAccess.Field(Window.Designer, "renderer");
        public TextBox Name => Assert.Single(Window.GetVisualDescendants().OfType<TextBox>(), input => AutomationProperties.GetName(input) == "名称");

        public static async Task<Scene> OpenAsync()
        {
            var document = new WMCanvas
            {
                ID = "CANVAS-FOCUS", Name = "模板", LayoutSchemaVersion = 2,
                ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF",
                CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
                Children = [new WMLine { ID = "LINE", Name = "分割线", PNode = new(0, "0"), Thickness = 2,
                    Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(40) }, LengthPercent = 40 }]
            };
            var baseline = Baseline();
            var size = baseline.RootElement.GetProperty("clientSize");
            var window = new MainWindow(document) { MinWidth = 900, Width = size[0].GetDouble(), Height = size[1].GetDouble() };
            window.Show();
            window.UpdateLayout();
            var scene = new Scene(window, Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>()), baseline);
            await scene.SettleAsync();
            // The embedded designer initially focuses its outer dialog content.
            Assert.True(window.Designer.Focus());
            return scene;
        }

        public Point LineCenter()
        {
            var bounds = Assert.Single(Canvas.CurrentFrame!.Layers).Bounds;
            return Canvas.ViewTransform.Transform(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
        }

        public void Click(Control target, Point point)
        {
            var position = target.TranslatePoint(point, Window)!.Value;
            Window.MouseDown(position, MouseButton.Left);
            Window.MouseUp(position, MouseButton.Left);
            Pump();
        }

        public void Key(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.KeyPressQwerty(key, modifiers);
            Window.KeyReleaseQwerty(key, modifiers);
            Pump();
        }

        public void CheckBorder(string phase)
        {
            var style = baseline.RootElement;
            var placement = style.GetProperty("viewport").EnumerateArray().Select(value => value.GetDouble()).ToArray();
            var origin = Canvas.TranslatePoint(default, Window)!.Value;
            Assert.Equal(placement, new[] { origin.X, origin.Y, Canvas.Bounds.Width, Canvas.Bounds.Height });
            CheckBorderPixels(Canvas, style.GetProperty("focusVisible").GetProperty(phase).GetBoolean(), style);
        }

        public async Task SettleAsync()
        {
            await ((Task)NativeDesignerTestAccess.Field(Window.Designer, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));
            Pump();
        }

        private void Pump() { Dispatcher.UIThread.RunJobs(); Window.UpdateLayout(); }

        public async ValueTask DisposeAsync()
        {
            baseline.Dispose();
            Editor.MarkSaved();
            await Window.RequestCloseAsync();
        }
    }
}
