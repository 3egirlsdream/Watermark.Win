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
    public async Task FullDesigner_LayerClickTabDragAndUndoPreserveKeyboardAccess()
    {
        await using var scene = await Scene.OpenAsync();
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var initialMetrics = scene.Renderer.Metrics!;
        var line = scene.LineCenter();

        scene.Click(scene.Canvas, line);
        Assert.True(scene.Canvas.IsFocused);
        Assert.Equal("LINE", scene.Editor.SelectedControlId);
        scene.Key(PhysicalKey.Tab);
        Assert.NotSame(scene.Canvas, scene.Window.FocusManager!.GetFocusedElement());
        scene.Key(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.True(scene.Canvas.IsFocused);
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
        scene.Key(PhysicalKey.Z, RawInputModifiers.Control);
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));

        scene.Click(scene.Canvas, new Point(scene.Canvas.Bounds.Width - 12, 90));
        Assert.Null(scene.Editor.SelectedControlId);
        var row = Assert.Single(scene.Window.GetVisualDescendants().OfType<Border>(), child => AutomationProperties.GetAutomationId(child) == "layer-row-LINE");
        scene.Click(row, new Point(73, row.Bounds.Height / 2));
        Assert.False(scene.Canvas.IsFocused);
        scene.Click(scene.Canvas, line);
        Assert.True(scene.Canvas.IsFocused);
        scene.Key(PhysicalKey.ArrowRight);
        await scene.SettleAsync();
        scene.Key(PhysicalKey.Z, RawInputModifiers.Control);
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
    }

    [AvaloniaFact]
    public async Task FullDesigner_TransfersFocusBetweenTheNameAndCanvasWithoutEditing()
    {
        await using var scene = await Scene.OpenAsync();
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics;
        var line = scene.LineCenter();
        scene.Click(scene.Canvas, new Point(scene.Canvas.Bounds.Width - 12, 90));
        Assert.True(scene.Canvas.IsFocused);
        scene.Click(scene.Canvas, line);
        scene.Click(scene.Name, new Point(25, scene.Name.Bounds.Height / 2));
        Assert.True(scene.Name.IsFocused);
        scene.Click(scene.Canvas, line);
        scene.Key(PhysicalKey.Tab);
        var focused = Assert.IsAssignableFrom<Control>(scene.Window.FocusManager!.GetFocusedElement());
        Assert.Contains(scene.Window.Designer, focused.GetVisualAncestors());
        scene.Click(scene.Canvas, line);
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(metrics, scene.Renderer.Metrics);
        Assert.Equal(1, scene.Editor.HistoryCount);
    }

    internal static void CheckBorderPixels(TemplateCanvas canvas, bool visible)
    {
        const int scale = 2;
        using var target = new RenderTargetBitmap(PixelSize.FromSize(canvas.Bounds.Size, scale));
        using (var context = target.CreateDrawingContext())
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
        {
            canvas.Render(context);
        }
        using var buffer = new MemoryStream();
        target.Save(buffer);
        using var image = SKBitmap.Decode(buffer.ToArray());
        // Sample along a horizontal scan line away from the paper and grid intersections.
        Assert.Equal(visible, image.GetPixel(1, 37) != image.GetPixel(6, 37));
    }

    private sealed class Scene(MainWindow window, TemplateCanvas canvas) : IAsyncDisposable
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
            var window = new MainWindow(document) { Width = 1000, Height = 700 };
            window.Show();
            window.UpdateLayout();
            var scene = new Scene(window, Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>()));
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

        public async Task SettleAsync()
        {
            await ((Task)NativeDesignerTestAccess.Field(Window.Designer, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));
            Pump();
        }

        private void Pump() { Dispatcher.UIThread.RunJobs(); Window.UpdateLayout(); }

        public async ValueTask DisposeAsync()
        {
            Editor.MarkSaved();
            await Window.RequestCloseAsync();
        }
    }
}
