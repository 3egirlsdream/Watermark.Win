using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerLayerHitTests
{
    // The points are the three reference taps in a 900 × 640 DIP client area.
    private static readonly Point Overlap = new(418, 323);
    private static readonly Point NegativeChild = new(487, 360);
    private static readonly Point EscapedChild = new(311, 385);

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanvasSelection_UsesTheTopmostSiblingBranchAndThenItsChildren(bool sameRootZIndex)
    {
        var document = Design();
        if (sameRootZIndex)
        {
            document.Children[0].Style.ZIndex = 0;
            document.Children[1].Style.ZIndex = 0;
        }
        var window = Open(document);
        var canvas = Canvas(window);
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            var renderer = Renderer(window);
            var initial = renderer.Metrics;
            var frame = canvas.CurrentFrame;
            var draft = Global.CanvasSerialize(editor.Draft);
            foreach (var (point, expected) in new[] { (Overlap, "FRONT"), (NegativeChild, "FRONT_CHILD"), (EscapedChild, "ESCAPE") })
            {
                window.MouseMove(point);
                Assert.Equal(expected, NativeDesignerTestAccess.Field(canvas, "hoveredDesktopLayer"));
                Tap(window, point);
                await Settled(window);
                Assert.Equal(expected, editor.SelectedControlId);
            }
            Assert.Equal(draft, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(1, editor.HistoryCount);
            Assert.Same(frame, canvas.CurrentFrame);
            Assert.Equal(initial, renderer.Metrics);
        }
        finally { await Close(window, canvas); }
    }

    [AvaloniaFact]
    public async Task CanvasDrag_ChangesOnlyTheFrontBranchAndReusesItsPreviewOnRelease()
    {
        var window = Open(Design());
        var canvas = Canvas(window);
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("ESCAPE");
            canvas.SnappingEnabled = false;
            var renderer = Renderer(window);
            var initial = renderer.Metrics!;
            var initialDraft = Global.CanvasSerialize(editor.Draft);
            var end = Overlap + new Vector(15, 9);
            window.MouseDown(Overlap, MouseButton.Left);
            window.MouseMove(end);
            await Settled(window);
            var moved = renderer.Metrics!;
            var frame = canvas.CurrentFrame!;
            window.MouseUp(end, MouseButton.Left);
            await Settled(window);

            Assert.Equal("FRONT", editor.SelectedControlId);
            var expectedDraft = Global.ReadConfig(initialDraft);
            var transform = WMControlTree.Find(expectedDraft, "FRONT")!.Style.Transform;
            transform.OffsetXPercent = 15 / canvas.Zoom / frame.CanvasWidth * 100;
            transform.OffsetYPercent = 9 / canvas.Zoom / frame.CanvasHeight * 100;
            var actualDraft = Global.ReadConfig(Global.CanvasSerialize(editor.Draft));
            var edited = WMControlTree.Find(actualDraft, "FRONT")!.Style.Transform;
            Assert.Equal(transform.OffsetXPercent, edited.OffsetXPercent, 8);
            Assert.Equal(transform.OffsetYPercent, edited.OffsetYPercent, 8);
            // Compare the rest of the serialized tree independently of transform float roundoff.
            edited.OffsetXPercent = transform.OffsetXPercent;
            edited.OffsetYPercent = transform.OffsetYPercent;
            Assert.Equal(Global.CanvasSerialize(expectedDraft), Global.CanvasSerialize(actualDraft));
            Assert.Equal(2, editor.HistoryCount);
            Assert.Equal(initial.DecodeCount, moved.DecodeCount);
            Assert.Equal(initial.LayoutCount, moved.LayoutCount);
            Assert.Equal(initial.LayerRasterCount, moved.LayerRasterCount);
            Assert.Equal(initial.CompositeCount + 1, moved.CompositeCount);
            Assert.Equal(initial.EncodeCount, moved.EncodeCount);
            var released = renderer.Metrics!;
            Assert.Equal(moved with { CacheHitCount = released.CacheHitCount }, released);
            Assert.True(editor.Undo());
            await Settled(window);
            Assert.Equal(initialDraft, Global.CanvasSerialize(editor.Draft));
        }
        finally { await Close(window, canvas); }
    }

    [AvaloniaFact]
    public async Task AppliedCanvas_UsesTheSameStackingWithBorrowedPreviewBounds()
    {
        var document = Design();
        var preview = await new WatermarkHelper().GenerationDesignPreviewAsync(document, null);
        var layout = new WMTemplateLayoutSnapshot(preview.CanvasWidth, preview.CanvasHeight, preview.ContentViewport, preview.Bounds);
        using var stream = new MemoryStream(preview.ImageBytes);
        using var bitmap = new Bitmap(stream);
        var editor = WMTemplateEditorState.Create(document);
        using var canvas = new TemplateCanvas { Editor = editor, DesktopDesignerViewport = true, AllowViewportPan = false };
        var window = new Window { Width = 620, Height = 550, Content = canvas };
        window.Show();
        try
        {
            canvas.PresentPreview(bitmap, layout, 1);
            canvas.SetZoom(.319);
            var frame = canvas.CurrentFrame;
            Tap(window, new Point(preview.CanvasWidth * .48, preview.CanvasHeight * .42).Transform(canvas.ViewTransform));
            Assert.Equal("FRONT", editor.SelectedControlId);
            Tap(window, new Point(preview.CanvasWidth * .68, preview.CanvasHeight * .56).Transform(canvas.ViewTransform));
            Assert.Equal("FRONT_CHILD", editor.SelectedControlId);
            Assert.Same(frame, canvas.CurrentFrame);
            Assert.Equal(1, editor.HistoryCount);
        }
        finally { window.Close(); }
    }

    private static WMCanvas Design()
    {
        var back = Node("BACK", "0", 0, -2, "#F8D083FF", 20, 24, 44, 53);
        back.Controls = [
            Node("BACK_CHILD", back.ID, 0, 8, "#F2933FFF", 10, 15, 86, 57),
            Node("ESCAPE", back.ID, 1, 4, "#67C2A8FF", -12, 70, 20, 24)];
        var front = Node("FRONT", "0", 1, 2, "#5588DDFF", 36, 32, 48, 44);
        front.Controls = [Node("FRONT_CHILD", front.ID, 0, -5, "#F37174FF", 52, 40, 34, 43)];
        return new WMCanvas
        {
            Name = "重叠图层验收", LayoutSchemaVersion = 2,
            ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF",
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
            Children = [back, front]
        };
    }

    private static WMContainer Node(string id, string parent, int sequence, int z, string color,
        double x, double y, double width, double height) => new()
        {
            ID = id, Name = id, PNode = new(sequence, parent), BackgroundColor = color,
            Style = new()
            {
                Position = WMPosition.Absolute, ZIndex = z, Overflow = WMOverflow.Visible,
                Left = WMStyleLength.Percent(x), Top = WMStyleLength.Percent(y),
                Width = WMStyleLength.Percent(width), Height = WMStyleLength.Percent(height)
            }
        };

    private static void Tap(Window window, Point point)
    {
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }

    private static MainWindow Open(WMCanvas document)
    {
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        return window;
    }

    private static TemplateCanvas Canvas(MainWindow window) =>
        Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());

    private static WMNativeDesignerSession Renderer(MainWindow window) =>
        (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");

    private static Task Settled(MainWindow window) =>
        ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));

    private static async Task Close(MainWindow window, TemplateCanvas canvas)
    {
        canvas.CancelGesture();
        canvas.Editor!.MarkSaved();
        await window.RequestCloseAsync();
    }
}
