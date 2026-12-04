using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class TemplateCanvasTouchTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-touch-designer-" + Guid.NewGuid().ToString("N"));

    [AvaloniaTheory]
    [InlineData("container")]
    [InlineData("logo")]
    [InlineData("text")]
    [InlineData("line")]
    public async Task TouchDrag_CommitsOneCanonicalTransactionAndUndoRestoresTheOriginalPixels(string kind)
    {
        await using var fixture = await CreateAsync(kind);
        var editor = fixture.Editor; var canvas = fixture.Canvas;
        var original = Global.CanvasSerialize(editor.Draft); var before = fixture.Renderer.Metrics!;
        var center = Center(fixture); using var pointer = Finger();
        Touch(fixture, pointer, center, InputElement.PointerPressedEvent);
        for (var i = 1; i <= 40; i++) Touch(fixture, pointer, center + new Vector(i, i / 2d), InputElement.PointerMovedEvent);
        Touch(fixture, pointer, center + new Vector(40, 20), InputElement.PointerReleasedEvent);
        Assert.False(canvas.IsInteracting); Assert.Null(pointer.Captured);
        Assert.False(editor.IsTransactionActive); Assert.Equal(2, editor.HistoryCount);
        Assert.Equal(1, editor.Draft.Children[0].Style.Transform.ScaleX);
        Assert.NotEqual(0, editor.Draft.Children[0].Style.Transform.OffsetXPercent);
        using var moved = await fixture.Renderer.RenderAsync(editor.Draft, new(editor.CurrentRevision, WMTemplateChangePhase.Commit, WMTemplateChangeKind.Geometry, ["NODE"], "拖动"));
        Assert.Equal(before.DecodeCount, fixture.Renderer.Metrics!.DecodeCount);
        Assert.Equal(before.EncodeCount, fixture.Renderer.Metrics.EncodeCount);
        Assert.True(editor.Undo()); Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        using var restored = await fixture.Renderer.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial());
        Assert.Equal(fixture.Pixels, Pixels(restored!.Surface));
    }

    [AvaloniaTheory]
    [InlineData("logo", "e")]
    [InlineData("text", "e")]
    [InlineData("text", "se")]
    [InlineData("line", "e")]
    public async Task TouchResize_UsesLargerHitAreasAndPreservesTheCanonicalSizeSemantics(string kind, string handle)
    {
        await using var fixture = await CreateAsync(kind); var editor = fixture.Editor;
        editor.Select("NODE"); var bounds = fixture.Canvas.CurrentFrame!.Layers.Single().Bounds;
        var side = new Point(bounds.X + bounds.Width, bounds.Y + (handle == "se" ? bounds.Height : bounds.Height / 2));
        var start = side.Transform(fixture.Canvas.ViewTransform) + new Vector(15, 0);
        using var pointer = Finger();
        Touch(fixture, pointer, start, InputElement.PointerPressedEvent);
        Touch(fixture, pointer, start + new Vector(40, 20), InputElement.PointerMovedEvent);
        Touch(fixture, pointer, start + new Vector(80, 40), InputElement.PointerMovedEvent);
        Touch(fixture, pointer, start + new Vector(80, 40), InputElement.PointerReleasedEvent);
        var control = editor.Draft.Children[0];
        Assert.Equal(2, editor.HistoryCount); Assert.Equal(1, control.Style.Transform.ScaleX); Assert.Equal(1, control.Style.Transform.ScaleY);
        if (kind == "text" && handle == "se")
        { Assert.True(((WMText)control).FontSize > 4); Assert.True(control.Style.Height.IsAuto); }
        else
        {
            Assert.True(control.Style.Width.Value > 40);
            if (kind == "text") Assert.Equal(4, ((WMText)control).FontSize);
            if (kind == "logo") Assert.Equal(35, control.Style.Height.Value);
            if (kind == "line") { Assert.Equal(3, ((WMLine)control).Thickness); Assert.Equal(0, control.Style.Transform.OffsetYPercent); }
        }
    }

    [AvaloniaFact]
    public async Task SecondFinger_CancelsLayerDraftThenPinsViewportAnchorAndRebasesTheSurvivor()
    {
        await using var fixture = await CreateAsync("logo"); var editor = fixture.Editor; var canvas = fixture.Canvas;
        var original = Global.CanvasSerialize(editor.Draft); var metrics = fixture.Renderer.Metrics!;
        using var first = Finger(); using var second = Finger(false); using var third = Finger(false);
        var center = Center(fixture);
        Touch(fixture, first, center, InputElement.PointerPressedEvent);
        Touch(fixture, first, center + new Vector(12, 8), InputElement.PointerMovedEvent);
        Assert.True(editor.IsTransactionActive); Assert.NotEqual(original, Global.CanvasSerialize(editor.Draft));
        var a = center + new Vector(12, 8); var b = a + new Vector(100, 0); var midpoint = a + new Vector(50, 0);
        var anchor = midpoint.Transform(canvas.ViewTransform.Invert());
        Touch(fixture, second, b, InputElement.PointerPressedEvent);
        Assert.False(editor.IsTransactionActive); Assert.Equal(original, Global.CanvasSerialize(editor.Draft)); Assert.Equal(1, editor.HistoryCount);
        Touch(fixture, third, center, InputElement.PointerPressedEvent);
        Touch(fixture, third, center + new Vector(300, 0), InputElement.PointerMovedEvent);
        Touch(fixture, third, center, InputElement.PointerReleasedEvent);
        Assert.Null(third.Captured); Assert.Equal(1, canvas.Zoom);
        Touch(fixture, second, b + new Vector(100, 0), InputElement.PointerMovedEvent);
        Assert.Equal(2, canvas.Zoom, 8); AssertPoint(midpoint + new Vector(50, 0), anchor.Transform(canvas.ViewTransform));
        var beforeLift = canvas.ViewTransform;
        Touch(fixture, first, a, InputElement.PointerReleasedEvent);
        Assert.Equal(beforeLift, canvas.ViewTransform); Assert.Same(canvas, second.Captured);
        Touch(fixture, second, b + new Vector(115, 9), InputElement.PointerMovedEvent);
        AssertPoint(anchor.Transform(beforeLift) + new Vector(15, 9), anchor.Transform(canvas.ViewTransform));
        Touch(fixture, second, b, InputElement.PointerReleasedEvent);
        Assert.False(canvas.IsInteracting); Assert.Null(second.Captured);
        Assert.Equal(original, Global.CanvasSerialize(editor.Draft)); Assert.Equal(metrics, fixture.Renderer.Metrics);
    }

    [AvaloniaTheory]
    [InlineData("disable", false)]
    [InlineData("disable", true)]
    [InlineData("detach", false)]
    [InlineData("detach", true)]
    [InlineData("editor", false)]
    [InlineData("editor", true)]
    [InlineData("fit", false)]
    [InlineData("fit", true)]
    [InlineData("capture", false)]
    [InlineData("capture", true)]
    [InlineData("dispose", false)]
    [InlineData("dispose", true)]
    [InlineData("escape", false)]
    [InlineData("escape", true)]
    [InlineData("resize", false)]
    [InlineData("resize", true)]
    public async Task InterruptedGesture_RollsBackOnlyItsTransactionAndReleasesItsPointers(string interruption, bool twoFingers)
    {
        await using var fixture = await CreateAsync("logo"); var canvas = fixture.Canvas; var editor = fixture.Editor;
        var original = Global.CanvasSerialize(editor.Draft); using var pointer = Finger(); using var second = Finger(false);
        var center = Center(fixture); Touch(fixture, pointer, center, InputElement.PointerPressedEvent);
        Touch(fixture, pointer, center + new Vector(20, 10), InputElement.PointerMovedEvent);
        if (twoFingers) Touch(fixture, second, center + new Vector(120, 10), InputElement.PointerPressedEvent);
        switch (interruption)
        {
            case "disable": canvas.IsEnabled = false; break;
            case "detach": fixture.Window.Content = null; break;
            case "editor": canvas.Editor = WMTemplateEditorState.Create(new WMCanvas()); break;
            case "fit": canvas.Fit(); break;
            case "capture": pointer.Capture(fixture.Window); break;
            case "dispose": canvas.Dispose(); break;
            case "escape": canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape }); break;
            case "resize": fixture.Window.Width = 500; await Task.Delay(20); fixture.Window.UpdateLayout(); break;
        }
        Assert.False(canvas.IsInteracting); Assert.False(editor.IsTransactionActive); Assert.Null(second.Captured);
        Assert.Equal(original, Global.CanvasSerialize(editor.Draft)); Assert.Equal(1, editor.HistoryCount);
        if (interruption == "capture") Assert.Same(fixture.Window, pointer.Captured); else Assert.Null(pointer.Captured);
        Touch(fixture, pointer, center + new Vector(50, 30), InputElement.PointerMovedEvent);
        Assert.Equal(original, Global.CanvasSerialize(editor.Draft)); pointer.Capture(null);
    }

    [AvaloniaFact]
    public async Task CancelOrReplaceCanvas_DoesNotCancelThePropertyPanelsOwnTransaction()
    {
        await using var fixture = await CreateAsync("logo"); var editor = fixture.Editor;
        editor.BeginTransaction("属性滚轮"); editor.Mutate("改色", () => editor.Draft.BackgroundColor = "#FF0000FF");
        fixture.Canvas.CancelGesture(); Assert.True(editor.IsTransactionActive);
        using var pointer = Finger(); Touch(fixture, pointer, Center(fixture), InputElement.PointerPressedEvent);
        Assert.Null(pointer.Captured); Assert.True(editor.IsTransactionActive);
        fixture.Canvas.Editor = null; Assert.True(editor.IsTransactionActive);
        editor.CommitTransaction(); Assert.Equal("#FF0000FF", editor.Draft.BackgroundColor); Assert.Equal(2, editor.HistoryCount);
    }

    [AvaloniaFact]
    public async Task ViewportOnlyGestures_ClampZoomAndDoNotRequestAnySceneWorkOrChangeHistory()
    {
        await using var fixture = await CreateAsync("logo"); var canvas = fixture.Canvas; var editor = fixture.Editor;
        var requested = 0; editor.DetailedChanged += change => { if (!change.IsSelectionOnly && change.Phase != WMTemplateChangePhase.Begin) requested++; };
        var metrics = fixture.Renderer.Metrics; var frame = canvas.CurrentFrame;
        using var first = Finger(); using var second = Finger(false);
        var a = new Point(60, 60); var b = new Point(160, 60);
        Touch(fixture, first, a, InputElement.PointerPressedEvent);
        Touch(fixture, second, b, InputElement.PointerPressedEvent);
        Touch(fixture, second, b + new Vector(10000, 0), InputElement.PointerMovedEvent);
        Assert.Equal(TemplateCanvas.MaximumZoom, canvas.Zoom);
        Touch(fixture, second, a, InputElement.PointerMovedEvent);
        Assert.Equal(TemplateCanvas.MinimumZoom, canvas.Zoom);
        Touch(fixture, second, b, InputElement.PointerMovedEvent);
        Assert.Equal(1, canvas.Zoom);
        var before = canvas.ViewTransform; var anchor = a.Transform(before.Invert());
        var shift = new Vector(14, 9);
        Touch(fixture, first, a + shift, InputElement.PointerMovedEvent);
        Touch(fixture, second, b + shift, InputElement.PointerMovedEvent);
        AssertPoint(a + shift, anchor.Transform(canvas.ViewTransform));
        Touch(fixture, first, a + shift, InputElement.PointerReleasedEvent);
        Touch(fixture, second, b + shift, InputElement.PointerReleasedEvent);
        Assert.Equal(0, requested); Assert.Equal(1, editor.HistoryCount);
        Assert.Equal(metrics, fixture.Renderer.Metrics); Assert.Same(frame, canvas.CurrentFrame);
    }

    [AvaloniaFact]
    public async Task ExternalSelection_CancelsTheDragAndKeepsTheRequestedSelection()
    {
        await using var fixture = await CreateAsync("logo"); using var pointer = Finger(); var center = Center(fixture);
        Touch(fixture, pointer, center, InputElement.PointerPressedEvent);
        Touch(fixture, pointer, center + new Vector(30, 10), InputElement.PointerMovedEvent);
        fixture.Editor.Select(null);
        Assert.Null(fixture.Editor.SelectedControlId); Assert.False(fixture.Editor.IsTransactionActive);
        Assert.False(fixture.Canvas.IsInteracting); Assert.Null(pointer.Captured);
        Assert.Equal(0, fixture.Editor.Draft.Children[0].Style.Transform.OffsetXPercent); Assert.Equal(1, fixture.Editor.HistoryCount);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DocumentReplacementDuringSelectionOrPinchRollback_DoesNotRecaptureTheOldPointer(bool duringRollback)
    {
        await using var fixture = await CreateAsync("logo"); var replacement = WMTemplateEditorState.Create(new WMCanvas());
        using var first = Finger(); using var second = Finger(false); var center = Center(fixture);
        fixture.Editor.DetailedChanged += change =>
        {
            if (duringRollback ? change.Phase == WMTemplateChangePhase.Cancel : change.IsSelectionOnly)
                fixture.Canvas.Editor = replacement;
        };
        Touch(fixture, first, center, InputElement.PointerPressedEvent);
        if (duringRollback)
        {
            Touch(fixture, first, center + new Vector(20, 10), InputElement.PointerMovedEvent);
            Touch(fixture, second, center + new Vector(100, 0), InputElement.PointerPressedEvent);
        }
        Assert.Same(replacement, fixture.Canvas.Editor); Assert.False(replacement.IsTransactionActive);
        Assert.Null(first.Captured); Assert.Null(second.Captured); Assert.False(fixture.Canvas.IsInteracting);
        Assert.False(fixture.Editor.IsTransactionActive); Assert.Equal(1, fixture.Editor.HistoryCount);
    }

    [AvaloniaTheory]
    [InlineData(false, .5, -9)]
    [InlineData(false, .5, 9)]
    [InlineData(false, 2, -9)]
    [InlineData(false, 2, 9)]
    [InlineData(true, .5, -9)]
    [InlineData(true, .5, 9)]
    [InlineData(true, 2, -9)]
    [InlineData(true, 2, 9)]
    public async Task ThinLine_MouseDragHasACenteredTwentyPixelTargetAtAnyZoomWithoutChangingItsRaster(bool vertical, double zoom, double offset)
    {
        await using var fixture = await CreateAsync("line"); var editor = fixture.Editor; var canvas = fixture.Canvas;
        editor.Mutate("细线", () =>
        {
            var line = (WMLine)editor.Draft.Children[0]; line.Thickness = 1;
            if (vertical) { line.Orientation = Watermark.Shared.Enums.Orientation.Vertical; line.Style.Height = line.Style.Width; line.Style.Width = WMStyleLength.Auto(); }
        });
        using var initial = await fixture.Renderer.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial()); canvas.Present(initial!); canvas.SetZoom(zoom);
        var original = Global.CanvasSerialize(editor.Draft); var pixels = Pixels(initial!.Surface); var metrics = fixture.Renderer.Metrics;
        var start = Center(fixture) + (vertical ? new Vector(offset, 0) : new Vector(0, offset)); var end = start + new Vector(18, 22);
        using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        Mouse(fixture, pointer, start, InputElement.PointerPressedEvent); Assert.Equal("NODE", editor.SelectedControlId); Assert.True(editor.IsTransactionActive);
        Mouse(fixture, pointer, end, InputElement.PointerMovedEvent); Mouse(fixture, pointer, end, InputElement.PointerReleasedEvent);
        Assert.False(editor.IsTransactionActive); Assert.Equal(1, ((WMLine)editor.Draft.Children[0]).Thickness); Assert.Equal(metrics, fixture.Renderer.Metrics);
        Assert.True(editor.Undo()); Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        using var restored = await fixture.Renderer.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial()); Assert.Equal(pixels, Pixels(restored!.Surface));
    }

    private static void Mouse(Fixture fixture, IPointer pointer, Point point, global::Avalonia.Interactivity.RoutedEvent routedEvent)
    {
        var released = routedEvent == InputElement.PointerReleasedEvent;
        var properties = new PointerPointProperties(released ? RawInputModifiers.None : RawInputModifiers.LeftMouseButton,
            released ? PointerUpdateKind.LeftButtonReleased : routedEvent == InputElement.PointerPressedEvent ? PointerUpdateKind.LeftButtonPressed : PointerUpdateKind.Other);
        fixture.Canvas.RaiseEvent(routedEvent == InputElement.PointerPressedEvent
            ? new PointerPressedEventArgs(fixture.Canvas, pointer, fixture.Window, point, 0, properties, KeyModifiers.None)
            : released ? new PointerReleasedEventArgs(fixture.Canvas, pointer, fixture.Window, point, 1, properties, KeyModifiers.None, MouseButton.Left)
                : new PointerEventArgs(routedEvent, fixture.Canvas, pointer, fixture.Window, point, 1, properties, KeyModifiers.None));
    }

    [AvaloniaTheory]
    [InlineData(WMPosterAssetFit.Cover)]
    [InlineData(WMPosterAssetFit.Contain)]
    public async Task CollagePinchScalesPhotoAndMoveGripTranslatesFrame(WMPosterAssetFit fit)
    {
        await using var fixture = await CreateAsync("collage", fit);
        var canvas = fixture.Canvas;
        var owner = fixture.Editor;
        var frame = Assert.Single(WMCollageTemplate.Frames(owner.Draft));
        var slot = WMPosterAssetSlots.Find(owner.Draft, frame)!;
        var center = Center(fixture);
        using var first = Finger();
        using var second = Finger(false);
        var a = center - new Vector(12, 0);
        var b = center + new Vector(12, 0);
        Touch(fixture, first, a, InputElement.PointerPressedEvent);
        Touch(fixture, second, b, InputElement.PointerPressedEvent);
        Touch(fixture, second, b + new Vector(20, 0), InputElement.PointerMovedEvent);
        Touch(fixture, second, b + new Vector(20, 0), InputElement.PointerReleasedEvent);
        Touch(fixture, first, a, InputElement.PointerReleasedEvent);
        Assert.Equal(1, canvas.Zoom);
        Assert.Equal(2, owner.HistoryCount);
        Assert.Equal(0, frame.Style.Transform.OffsetXPercent);
        if (fit == WMPosterAssetFit.Cover) Assert.True(slot.GetCropSettings(120, 80).VisibleWidth < .9);
        else Assert.True(slot.ContainedPhotoView?.Zoom > 1.5);

        var bounds = canvas.CurrentFrame!.Layers.Single().Bounds;
        var grip = new Point(bounds.X + bounds.Width, bounds.Y).Transform(canvas.ViewTransform) + new Vector(-19, 19);
        Touch(fixture, first, grip, InputElement.PointerPressedEvent);
        Touch(fixture, first, grip + new Vector(22, 14), InputElement.PointerMovedEvent);
        Touch(fixture, first, grip + new Vector(22, 14), InputElement.PointerReleasedEvent);
        Assert.Equal(3, owner.HistoryCount);
        Assert.NotEqual(0, frame.Style.Transform.OffsetXPercent);
        Assert.True(owner.Undo());
        Assert.Equal(0, WMCollageTemplate.Frames(owner.Draft)[0].Style.Transform.OffsetXPercent);
    }

    private async Task<Fixture> CreateAsync(string kind, WMPosterAssetFit fit = WMPosterAssetFit.Cover)
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, "logo.png");
        using (var bitmap = new SKBitmap(120, 80)) { bitmap.Erase(SKColors.Blue); using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, encoded.ToArray()); }
        var style = new WMStyle { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(25), Top = WMStyleLength.Percent(30), Width = WMStyleLength.Percent(40), Height = WMStyleLength.Percent(35) };
        IWMControl node = kind switch
        {
            "logo" => new WMLogo { ID = "NODE", Path = path, Style = style },
            "text" => new WMText { ID = "NODE", FontFamily = "Arial", FontSize = 4, Exifs = [new() { Prefix = "Touch" }], Style = style },
            "line" => new WMLine { ID = "NODE", Thickness = 3, Style = style },
            _ => new WMContainer { ID = "NODE", BackgroundColor = "#0040FFFF", Style = style }
        };
        if (node is WMText or WMLine) node.Style.Height = WMStyleLength.Auto();
        var draft = new WMCanvas { LayoutSchemaVersion = 2, BackgroundColor = "#FFFFFFFF", ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }, Children = [node] };
        if (kind == "collage")
        {
            draft.PosterManifest.Kind = WMTemplateKind.Collage;
            var photo = (WMContainer)node;
            var slot = WMPosterAssetSlots.Ensure(draft, photo, "照片");
            slot.IsCollageFrame = true;
            slot.Fit = fit;
            WMCollageTemplate.Assign(draft, photo, path);
        }
        var editor = WMTemplateEditorState.Create(draft, trackDefaultPrimary: false);
        var renderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        using var frame = await renderer.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial());
        var canvas = new TemplateCanvas { Editor = editor }; canvas.Present(frame!);
        var window = new Window { Width = 430, Height = 600, Content = canvas }; window.Show(); window.UpdateLayout();
        return new(window, canvas, editor, renderer, Pixels(frame!.Surface));
    }
    private static byte[] Pixels(SKBitmap? surface) { Assert.NotNull(surface); using var image = SKImage.FromBitmap(surface); using var data = image.Encode(SKEncodedImageFormat.Png, 100); return data.ToArray(); }
    private static Point Center(Fixture fixture) { var bounds = fixture.Canvas.CurrentFrame!.Layers.Single().Bounds; return new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2).Transform(fixture.Canvas.ViewTransform); }
    private static Pointer Finger(bool primary = true) => new(Pointer.GetNextFreeId(), PointerType.Touch, primary);
    private static void AssertPoint(Point expected, Point actual) { Assert.Equal(expected.X, actual.X, 6); Assert.Equal(expected.Y, actual.Y, 6); }
    private static void Touch(Fixture fixture, IPointer pointer, Point point, global::Avalonia.Interactivity.RoutedEvent routedEvent)
    {
        var properties = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other);
        fixture.Canvas.RaiseEvent(routedEvent == InputElement.PointerPressedEvent
            ? new PointerPressedEventArgs(fixture.Canvas, pointer, fixture.Window, point, 0, properties, KeyModifiers.None)
            : routedEvent == InputElement.PointerReleasedEvent
                ? new PointerReleasedEventArgs(fixture.Canvas, pointer, fixture.Window, point, 1, properties, KeyModifiers.None, MouseButton.Left)
                : new PointerEventArgs(routedEvent, fixture.Canvas, pointer, fixture.Window, point, 1, properties, KeyModifiers.None));
    }
    private sealed record Fixture(Window Window, TemplateCanvas Canvas, WMTemplateEditorState Editor, WMNativeDesignerSession Renderer, byte[] Pixels) : IAsyncDisposable
    { public async ValueTask DisposeAsync() { Window.Close(); Canvas.Dispose(); await Renderer.DisposeAsync(); } }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
