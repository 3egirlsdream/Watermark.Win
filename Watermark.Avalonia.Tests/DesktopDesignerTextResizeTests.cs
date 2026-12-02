using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerTextResizeTests
{
    [AvaloniaTheory]
    [InlineData(288, 1)]
    [InlineData(320, 1.5)]
    public async Task CornerResize_PointerTravelBeyondTheParentReusesTheLastFrame(double childWidth, double scaleX)
    {
        var window = NativeDesignerTestAccess.LegacyLayoutWindow(Design(childWidth, scaleX));
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("TEXT");
            var before = Bounds(canvas);
            var start = canvas.TranslatePoint(new Point(before.Width, before.Height).Transform(LayerView(before, canvas)), window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Vector(34, 0), RawInputModifiers.LeftMouseButton);
            await Settled(window);

            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var metrics = renderer.Metrics!;
            var clamped = Global.CanvasSerialize(editor.Draft);
            var frame = canvas.CurrentFrame;
            foreach (var distance in new[] { 48, 60, 72, 48 })
            {
                window.MouseMove(start + new Vector(distance, 0), RawInputModifiers.LeftMouseButton);
                await Settled(window);
                Assert.Same(frame, canvas.CurrentFrame);
                Assert.Equal(clamped, Global.CanvasSerialize(editor.Draft));
            }
            window.MouseUp(start + new Vector(48, 0), MouseButton.Left);
            await Settled(window);

            Assert.Equal(clamped, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(metrics.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(metrics.LayoutCount + 1, renderer.Metrics.LayoutCount);
            Assert.InRange(renderer.Metrics.LayerRasterCount - metrics.LayerRasterCount, 0, 1);
            Assert.Equal(metrics.CompositeCount + 1, renderer.Metrics.CompositeCount);
            Assert.Equal(metrics.EncodeCount, renderer.Metrics.EncodeCount);
            Assert.Equal(2, editor.HistoryCount);
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaTheory]
    [InlineData(24, 25, .25, .45)]
    [InlineData(.15, .1, -.5, -.7)]
    public async Task RotatedCornerResize_ClampsTheBoxWithTheFontAndStopsRenderingAtTheLimit(
        double startingFontSize, double limit, double firstTravel, double secondTravel)
    {
        var design = Design();
        var node = (WMText)design.Children!.Single();
        node.FontSize = startingFontSize;
        node.Exifs = [new() { Prefix = "V2" }];
        node.Style.Transform = new() { Rotation = 19, ScaleX = 1.3, ScaleY = .8 };
        var window = NativeDesignerTestAccess.LegacyLayoutWindow(design);
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("TEXT");
            var before = Bounds(canvas);
            var inset = 2 * (node.BorderWidth + node.BorderPadding) * canvas.CurrentFrame!.CanvasWidth / 1080d;
            var matrix = Local(before) * canvas.ViewTransform;
            var pointer = new Point(before.Width, before.Height).Transform(matrix);
            var diagonal = new Point(before.Width - inset, before.Height - inset).Transform(matrix) - default(Point).Transform(matrix);
            var start = canvas.TranslatePoint(pointer, window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + (Vector)diagonal * firstTravel, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var liveMetrics = renderer.Metrics!;
            var clamped = Global.CanvasSerialize(editor.Draft);

            var end = start + (Vector)diagonal * secondTravel;
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            await Settled(window);

            var text = Assert.IsType<WMText>(Assert.Single(editor.Draft.Children!));
            Assert.Equal(limit, text.FontSize, 7);
            var expectedWidth = (before.Width - inset) * limit / startingFontSize + inset;
            Near(expectedWidth, Bounds(canvas).Width, .00001);
            Assert.True(text.Style.Height.IsAuto);
            Assert.Equal(19, text.Style.Transform.Rotation);
            Assert.Equal(1.3, text.Style.Transform.ScaleX);
            Assert.Equal(.8, text.Style.Transform.ScaleY);
            Assert.Equal(clamped, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(liveMetrics.LayoutCount + 1, renderer.Metrics!.LayoutCount);
            Assert.InRange(renderer.Metrics.LayerRasterCount - liveMetrics.LayerRasterCount, 0, 1);
            Assert.Equal(liveMetrics.CompositeCount + 1, renderer.Metrics.CompositeCount);
            Assert.Equal(2, editor.HistoryCount);
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    private static WMCanvas Design(double? parentChildWidth = null, double scaleX = 1)
    {
        var text = new WMText
        {
            ID = "TEXT", Name = "文字缩放测试", PNode = new(0, "0"), FontSize = 4,
            EnableBorder = true, BorderWidth = 2, BorderPadding = 3,
            Exifs = [new() { Prefix = "Watermark V2" }],
            Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(40), Width = WMStyleLength.Percent(48) }
        };
        IWMControl root = text;
        if (parentChildWidth is { } width)
        {
            text.PNode = new(0, "PARENT");
            text.Style.Left = WMStyleLength.Percent(15d / 340 * 100);
            text.Style.Top = WMStyleLength.Percent(25d / 210 * 100);
            text.Style.Width = WMStyleLength.Percent(width / 340 * 100);
            text.Style.Transform.ScaleX = scaleX;
            root = new WMContainer
            {
                ID = "PARENT", Name = "文字父容器", PNode = new(0, "0"), Controls = [text],
                Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(24), Top = WMStyleLength.Percent(40),
                    Width = WMStyleLength.Percent(340d / 1080 * 100), Height = WMStyleLength.Percent(210d / 810 * 100),
                    Overflow = WMOverflow.Visible }
            };
        }
        return new WMCanvas
        {
            Name = "文字角点缩放", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF",
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 }, Children = [root]
        };
    }

    private static Task Settled(MainWindow window) => ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));
    private static WMDesignBounds Bounds(TemplateCanvas canvas) => canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "TEXT").Bounds;

    private static Matrix Local(WMDesignBounds bounds)
    {
        var transform = bounds.Transform;
        return Matrix.CreateTranslation(-bounds.Width / 2, -bounds.Height / 2)
            * Matrix.CreateScale(transform.ScaleX, transform.ScaleY)
            * Matrix.CreateRotation(transform.Rotation * Math.PI / 180)
            * Matrix.CreateTranslation(bounds.X + bounds.Width / 2 + transform.OffsetXPercent * bounds.ParentWidth / 100,
                bounds.Y + bounds.Height / 2 + transform.OffsetYPercent * bounds.ParentHeight / 100);
    }

    private static Matrix LayerView(WMDesignBounds bounds, TemplateCanvas canvas)
    {
        var parent = canvas.CurrentFrame!.Layers.FirstOrDefault(layer => layer.NodeId == bounds.ParentId);
        return Local(bounds) * (parent is null ? canvas.ViewTransform : LayerView(parent.Bounds, canvas));
    }

    private static void Near(double expected, double actual, double tolerance) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"Expected {expected}, actual {actual}, tolerance {tolerance}");
}
