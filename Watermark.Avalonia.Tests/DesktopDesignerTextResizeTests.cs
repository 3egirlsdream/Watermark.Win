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
    [InlineData(true, .319, true, 32, 4, 92)]
    [InlineData(true, .319, false, 15, -4, 45)]
    [InlineData(true, .319, true, -75, 0, 8)]
    [InlineData(true, .22, true, 24, -3, 65)]
    [InlineData(false, .319, true, 17, 3, null)]
    [InlineData(false, .319, false, 9, -4, null)]
    [InlineData(false, .22, true, 11, 0, null)]
    public async Task SideResize_ChangesWidthInViewportStepsAndRemeasuresAutoHeight(
        bool wraps, double zoom, bool east, int dx, int dy, int? browserFixedWidth)
    {
        var design = Design();
        var node = Assert.IsType<WMText>(Assert.Single(design.Children));
        node.TextWrap = wraps;
        node.Style.Width = wraps ? WMStyleLength.Percent(187.434 / 1080 * 100) : WMStyleLength.Auto();
        if (wraps) node.Exifs = [new() { Prefix = "Layout measurement wraps the editable text" }];
        var window = new MainWindow(design) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("TEXT");
            canvas.SetZoom(zoom);
            canvas.SnappingEnabled = false;
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var originalMetrics = renderer.Metrics!;
            var original = Global.CanvasSerialize(editor.Draft);
            var before = Bounds(canvas);
            var grip = new Point(east ? before.Width : 0, before.Height / 2);
            var start = canvas.TranslatePoint(grip.Transform(LayerView(before, canvas)), window)!.Value;
            var end = start + new Vector(dx, dy);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            var resized = Global.CanvasSerialize(editor.Draft);
            var frame = canvas.CurrentFrame;
            var liveMetrics = renderer.Metrics!;
            end += new Vector(Math.Sign(dx) * .02, 0);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            Assert.Same(frame, canvas.CurrentFrame);
            Assert.Equal(resized, Global.CanvasSerialize(editor.Draft));
            window.MouseUp(end, MouseButton.Left);
            await Settled(window);

            var after = Bounds(canvas);
            var text = Assert.IsType<WMText>(Assert.Single(editor.Draft.Children));
            // Auto width and line height start from the font available to the test runner.
            var beforeWidth = before.Width * zoom;
            var beforeHeight = before.Height * zoom;
            var expectedWidth = browserFixedWidth ?? (int)Math.Round(beforeWidth + (east ? dx : -dx));
            Assert.Equal(expectedWidth, after.Width * zoom, 6);
            if (wraps)
                Assert.Equal(Math.Sign(beforeWidth - expectedWidth), Math.Sign(after.Height - before.Height));
            else
                Assert.Equal(before.Height, after.Height, 6);
            Near(before.Y * zoom + (beforeHeight - Math.Round(beforeHeight)) / 2, after.Y * zoom, .000001);
            Assert.Equal(east ? before.X : before.X + before.Width, east ? after.X : after.X + after.Width, 6);
            Assert.Equal(node.FontSize, text.FontSize);
            Assert.Equal(node.BorderWidth, text.BorderWidth);
            Assert.Equal(node.BorderPadding, text.BorderPadding);
            Assert.Equal(node.TextWrap, text.TextWrap);
            Assert.Equal(WMStyleUnit.Percent, text.Style.Width.Unit);
            Assert.True(text.Style.Height.IsAuto);
            Assert.Equal(resized, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(2, editor.HistoryCount);
            Assert.Equal(originalMetrics.LayoutCount + 1, liveMetrics.LayoutCount);
            Assert.Equal(originalMetrics.CompositeCount + 1, liveMetrics.CompositeCount);
            Assert.Equal(liveMetrics.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(liveMetrics.LayoutCount, renderer.Metrics.LayoutCount);
            Assert.Equal(liveMetrics.LayerRasterCount, renderer.Metrics.LayerRasterCount);
            Assert.Equal(liveMetrics.CompositeCount, renderer.Metrics.CompositeCount);
            Assert.Equal(liveMetrics.EncodeCount, renderer.Metrics.EncodeCount);
            Assert.True(editor.Undo());
            await Settled(window);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaTheory]
    [InlineData("grow")]
    [InlineData("shrink")]
    [InlineData("nested")]
    [InlineData("overflow")]
    public async Task CornerResize_MatchesOriginalPointerTravelAndSavedLayout(string variant)
    {
        using var resource = typeof(DesktopDesignerTextResizeTests).Assembly.GetManifestResourceStream(
            "Watermark.Avalonia.Tests.Fixtures.DesktopDesignerTextResizeBrowserBaseline.json")!;
        using var baseline = JsonDocument.Parse(resource);
        var reference = baseline.RootElement;
        var sample = reference.GetProperty("samples").GetProperty(variant);
        var size = reference.GetProperty("clientSize");
        var nested = sample.TryGetProperty("parentChildWidth", out var childWidth);
        var scaleX = nested ? sample.GetProperty("scaleX").GetDouble() : 1;
        var design = Design(nested ? childWidth.GetDouble() : null, scaleX);
        var window = new MainWindow(design) { Width = size[0].GetDouble(), Height = size[1].GetDouble(), MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("TEXT");
            canvas.SetZoom(reference.GetProperty("zoom").GetDouble());
            var original = Global.CanvasSerialize(editor.Draft);
            var before = Bounds(canvas);
            CompareRectangle(before, canvas, nested ? sample.GetProperty("before") : reference.GetProperty("before"));
            var corner = sample.GetProperty("corner").GetString() == "se" ? new Point(before.Width, before.Height) : default;
            var start = canvas.TranslatePoint(corner.Transform(LayerView(before, canvas)), window)!.Value;
            var motion = sample.GetProperty("pointerDelta");
            var delta = new Vector(motion[0].GetDouble(), motion[1].GetDouble());
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + delta / 2, RawInputModifiers.LeftMouseButton);
            window.MouseMove(start + delta, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var liveMetrics = renderer.Metrics!;
            window.MouseUp(start + delta, MouseButton.Left);
            await Settled(window);

            var root = Assert.Single(editor.Draft.Children!);
            var text = Assert.IsType<WMText>(nested ? Assert.Single(Assert.IsType<WMContainer>(root).Controls!) : root);
            Near(sample.GetProperty("fontSize").GetDouble(), text.FontSize, .0001);
            Near(sample.GetProperty("widthPercent").GetDouble(), text.Style.Width.Value, .0001);
            Near(sample.GetProperty("leftPercent").GetDouble(), text.Style.Left!.Value, .0001);
            Near(sample.GetProperty("topPercent").GetDouble(), text.Style.Top!.Value, .0001);
            Assert.True(text.Style.Height.IsAuto);
            Assert.Equal(2, text.BorderWidth);
            Assert.Equal(3, text.BorderPadding);
            Assert.Equal(scaleX, text.Style.Transform.ScaleX);
            Assert.Equal(1, text.Style.Transform.ScaleY);
            Assert.Equal(nested ? "PARENT" : "0", text.PNode!.PID);
            CompareRectangle(Bounds(canvas), canvas, sample.GetProperty("after"));
            Assert.Equal(2, editor.HistoryCount);
            Assert.Equal(liveMetrics.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(liveMetrics.LayoutCount, renderer.Metrics.LayoutCount);
            Assert.Equal(liveMetrics.LayerRasterCount, renderer.Metrics.LayerRasterCount);
            Assert.Equal(liveMetrics.CompositeCount, renderer.Metrics.CompositeCount);
            Assert.Equal(liveMetrics.EncodeCount, renderer.Metrics.EncodeCount);
            var resized = Global.CanvasSerialize(editor.Draft);
            Assert.True(editor.Undo());
            await Settled(window);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.True(editor.Redo());
            await Settled(window);
            Assert.Equal(resized, Global.CanvasSerialize(editor.Draft));
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaTheory]
    [InlineData(288, 1)]
    [InlineData(320, 1.5)]
    public async Task CornerResize_PointerTravelBeyondTheParentReusesTheLastFrame(double childWidth, double scaleX)
    {
        var window = new MainWindow(Design(childWidth, scaleX)) { Width = 900, Height = 640, MinWidth = 900 };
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
            Assert.Equal(metrics.LayoutCount, renderer.Metrics.LayoutCount);
            Assert.Equal(metrics.LayerRasterCount, renderer.Metrics.LayerRasterCount);
            Assert.Equal(metrics.CompositeCount, renderer.Metrics.CompositeCount);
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
        var window = new MainWindow(design) { Width = 900, Height = 640, MinWidth = 900 };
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
            Assert.Equal(liveMetrics.LayoutCount, renderer.Metrics!.LayoutCount);
            Assert.Equal(liveMetrics.LayerRasterCount, renderer.Metrics.LayerRasterCount);
            Assert.Equal(liveMetrics.CompositeCount, renderer.Metrics.CompositeCount);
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

    private static void CompareRectangle(WMDesignBounds bounds, TemplateCanvas canvas, JsonElement expected)
    {
        var paper = canvas.ViewTransform.Transform(default);
        var rect = new Rect(new Size(bounds.Width, bounds.Height)).TransformToAABB(LayerView(bounds, canvas));
        var actual = new[] { rect.X - paper.X, rect.Y - paper.Y, rect.Width, rect.Height };
        for (var axis = 0; axis < actual.Length; axis++) Near(expected[axis].GetDouble(), actual[axis], .016);
    }

    private static void Near(double expected, double actual, double tolerance) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"Expected {expected}, actual {actual}, tolerance {tolerance}");
}
