using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeCanvasRotationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-rotation-" + Guid.NewGuid().ToString("N"));

    [AvaloniaTheory]
    [InlineData("container", false)] [InlineData("container", true)]
    [InlineData("text", false)] [InlineData("text", true)]
    [InlineData("logo", false)] [InlineData("logo", true)]
    [InlineData("line", false)] [InlineData("line", true)]
    public async Task RotationHandle_RotatesEveryAbsoluteNodeWithOneUndoAndExactCanonicalPixels(string kind, bool touch)
    {
        await using var f = await CreateAsync(kind); var original = Global.CanvasSerialize(f.Editor.Draft);
        var before = f.Renderer.Metrics!; using var pointer = Pointer(touch);
        var (center, start) = RotationPoints(f);
        Send(f, pointer, start, InputElement.PointerPressedEvent);
        foreach (var angle in new[] { 30d, 60d, 90d }) Send(f, pointer, Turn(center, start, angle), InputElement.PointerMovedEvent);
        Send(f, pointer, Turn(center, start, 90), InputElement.PointerReleasedEvent);
        Assert.Equal(90, Node(f).Style.Transform.Rotation, 4); Assert.Equal(2, f.Editor.HistoryCount);
        Assert.False(f.Editor.IsTransactionActive); Assert.Null(pointer.Captured);
        Assert.Equal(1, Node(f).Style.Transform.ScaleX); Assert.Equal(1, Node(f).Style.Transform.ScaleY);
        using var settled = await f.Renderer.RenderAsync(f.Editor.Draft,
            new(f.Editor.CurrentRevision, WMTemplateChangePhase.Commit, WMTemplateChangeKind.Geometry | WMTemplateChangeKind.Paint, ["NODE"], "旋转"));
        Assert.Equal(before.DecodeCount, f.Renderer.Metrics!.DecodeCount); Assert.Equal(before.EncodeCount, f.Renderer.Metrics.EncodeCount);
        var exported = await f.Renderer.FlushAsync(); var canonical = await new WatermarkHelper().GenerationDesignPreviewAsync(f.Editor.Draft, null);
        using var actual = SKBitmap.Decode(exported!.ImageBytes); using var expected = SKBitmap.Decode(canonical.ImageBytes);
        Assert.Equal(expected.Pixels, actual.Pixels); var ready = f.Renderer.Metrics;
        await f.Renderer.FlushAsync(); Assert.Equal(ready, f.Renderer.Metrics);
        Assert.True(f.Editor.Undo()); Assert.Equal(original, Global.CanvasSerialize(f.Editor.Draft));
        using var restored = await f.Renderer.RenderAsync(f.Editor.Draft, WMTemplateChangeSet.Initial());
        Assert.Equal(f.Pixels, Assert.IsType<SKBitmap>(restored!.Surface).Pixels);
    }

    [AvaloniaTheory]
    [InlineData(22, 15)] [InlineData(23, 30)] [InlineData(-22, -15)] [InlineData(-23, -30)]
    public async Task ShiftRotation_UsesTheOriginalFifteenDegreeSteps(double angle, double expected)
    {
        await using var f = await CreateAsync("container"); using var pointer = Pointer(false); var (center, start) = RotationPoints(f);
        Send(f, pointer, start, InputElement.PointerPressedEvent);
        Send(f, pointer, Turn(center, start, angle), InputElement.PointerMovedEvent, KeyModifiers.Shift);
        Send(f, pointer, Turn(center, start, angle), InputElement.PointerReleasedEvent, KeyModifiers.Shift);
        Assert.Equal(expected, Node(f).Style.Transform.Rotation, 4); Assert.Equal(2, f.Editor.HistoryCount);
    }

    [AvaloniaFact]
    public async Task Rotation_CrossesMultipleTurnsAndRoundTripsTheOriginalNormalizedAngle()
    {
        await using var f = await CreateAsync("container"); using var pointer = Pointer(false); var (center, start) = RotationPoints(f);
        Send(f, pointer, start, InputElement.PointerPressedEvent);
        for (var angle = 45; angle <= 450; angle += 45) Send(f, pointer, Turn(center, start, angle), InputElement.PointerMovedEvent);
        Send(f, pointer, Turn(center, start, 450), InputElement.PointerReleasedEvent);
        Assert.Equal(90, Node(f).Style.Transform.Rotation, 4); Assert.Equal(2, f.Editor.HistoryCount);
        Assert.Equal(90, WMControlTree.Find(Global.ReadConfig(Global.CanvasSerialize(f.Editor.Draft)), "NODE")!.Style.Transform.Rotation, 4);
    }

    [AvaloniaTheory]
    [InlineData(.5, false)] [InlineData(2, false)] [InlineData(.5, true)] [InlineData(2, true)]
    public async Task RotationGrip_KeepsItsViewportSizeAndCenterUnderParentTransforms(double zoom, bool mobile)
    {
        await using var f = await CreateAsync("container", nested: true, mobileStyle: mobile); f.Canvas.SetZoom(zoom);
        var b = Bounds(f); var parent = f.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "PARENT").Bounds;
        var matrix = LocalMatrix(b) * LocalMatrix(parent) * f.Canvas.ViewTransform;
        var top = new Point(b.Width / 2, 0).Transform(matrix);
        var direction = (Vector)(new Point(0, -1).Transform(matrix) - new Point().Transform(matrix));
        var center = top + direction / direction.Length * 40;
        using var pixels = Raster(f);
        Assert.Equal(SKColor.Parse("#2563EB"), pixels.GetPixel((int)Math.Round(center.X), (int)Math.Round(center.Y)));
        var row = (int)Math.Round(center.Y); var left = (int)Math.Round(center.X);
        // Include partially covered antialiased outline pixels, while excluding
        // the white ring and the neutral shadow around the original blue grip.
        var blue = Enumerable.Range(left - 16, 33).Where(x => { var pixel = pixels.GetPixel(x, row); return pixel.Blue - pixel.Red > 40 && pixel.Blue - pixel.Green > 20 && pixel.Green > 60; }).ToArray();
        Assert.NotEmpty(blue); Assert.InRange(blue.Max() - blue.Min() + 1, mobile ? 22 : 11, mobile ? 25 : 14);
    }

    [AvaloniaFact]
    public async Task FlowSelection_DoesNotRenderAnAbsoluteRotationGrip()
    {
        await using var f = await CreateAsync("text", nested: true);
        f.Editor.Mutate("流式文字", () => { var node = Node(f); node.Style.Position = WMPosition.Static; node.Style.Transform = new WMTransform(); });
        using var frame = await f.Renderer.RenderAsync(f.Editor.Draft, WMTemplateChangeSet.Initial()); f.Canvas.Present(frame!);
        var b = Bounds(f); var parent = f.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "PARENT").Bounds;
        var matrix = LocalMatrix(b) * LocalMatrix(parent) * f.Canvas.ViewTransform;
        var top = new Point(b.Width / 2, 0).Transform(matrix); var direction = (Vector)(new Point(0, -1).Transform(matrix) - new Point().Transform(matrix));
        var center = top + direction / direction.Length * 40; using var pixels = Raster(f);
        Assert.NotEqual(SKColor.Parse("#2563EB"), pixels.GetPixel((int)Math.Round(center.X), (int)Math.Round(center.Y)));
    }

    [AvaloniaFact]
    public async Task RotatedChild_ReusesOriginalScaleAndOffsetConstraintsToStayInsideItsParent()
    {
        await using var f = await CreateAsync("container", nested: true, largeChild: true); using var pointer = Pointer(false);
        var b = Bounds(f); var parent = f.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "PARENT").Bounds;
        var parentMatrix = LocalMatrix(parent) * f.Canvas.ViewTransform; var center = new Point(b.X + b.Width / 2, b.Y + b.Height / 2);
        var top = new Point(b.Width / 2, 0).Transform(LocalMatrix(b) * parentMatrix);
        var axis = (Vector)(new Point(0, -1).Transform(LocalMatrix(b) * parentMatrix) - new Point().Transform(LocalMatrix(b) * parentMatrix));
        var start = top + axis / axis.Length * 40; var end = Turn(center, start.Transform(parentMatrix.Invert()), 45).Transform(parentMatrix);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent); Send(f, pointer, end, InputElement.PointerReleasedEvent);
        var node = Node(f); Assert.Equal(45, node.Style.Transform.Rotation, 4); Assert.True(node.Style.Transform.ScaleX < 1);
        Assert.Equal(90, node.Style.Width.Value); Assert.Equal(90, node.Style.Height.Value);
        var moved = LocalMatrix(b with { Transform = node.Style.Transform });
        foreach (var corner in new[] { new Point(), new Point(b.Width, 0), new Point(b.Width, b.Height), new Point(0, b.Height) })
        { var point = corner.Transform(moved); Assert.InRange(point.X, -.0001, b.ParentWidth + .0001); Assert.InRange(point.Y, -.0001, b.ParentHeight + .0001); }
    }

    private static SKBitmap Raster(Fixture f)
    {
        using var target = new RenderTargetBitmap(new PixelSize(800, 600)); target.Render(f.Canvas);
        using var png = new MemoryStream(); target.Save(png); png.Position = 0; return SKBitmap.Decode(png);
    }

    [AvaloniaFact]
    public async Task Rotation_InvertsRotatedAndNonuniformParentTransforms()
    {
        await using var f = await CreateAsync("container", nested: true); using var pointer = Pointer(false);
        var bounds = Bounds(f); var parent = f.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "PARENT").Bounds;
        var parentMatrix = LocalMatrix(parent) * f.Canvas.ViewTransform;
        var localCenter = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        var start = new Point(bounds.Width / 2, 0).Transform(LocalMatrix(bounds) * parentMatrix);
        var direction = (Vector)(new Point(0, -1).Transform(LocalMatrix(bounds) * parentMatrix) - new Point().Transform(LocalMatrix(bounds) * parentMatrix));
        start += direction / direction.Length * 40;
        var end = Turn(localCenter, start.Transform(parentMatrix.Invert()), 75).Transform(parentMatrix);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent); Send(f, pointer, end, InputElement.PointerReleasedEvent);
        Assert.Equal(90, Node(f).Style.Transform.Rotation, 4); Assert.Equal(25, WMControlTree.Find(f.Editor.Draft, "PARENT")!.Style.Transform.Rotation);
        Assert.Equal(2, f.Editor.HistoryCount);
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public async Task LockedAncestor_BlocksPointerAndKeyboardTransforms(bool touch)
    {
        await using var f = await CreateAsync("container", nested: true, lockedParent: true); using var pointer = Pointer(touch);
        var bounds = Bounds(f); var parent = f.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "PARENT").Bounds;
        var center = new Point(bounds.Width / 2, bounds.Height / 2).Transform(LocalMatrix(bounds) * LocalMatrix(parent) * f.Canvas.ViewTransform);
        var before = Global.CanvasSerialize(f.Editor.Draft);
        Send(f, pointer, center, InputElement.PointerPressedEvent); Send(f, pointer, center + new Vector(30, 20), InputElement.PointerMovedEvent); Send(f, pointer, center + new Vector(30, 20), InputElement.PointerReleasedEvent);
        f.Editor.Select("NODE"); f.Canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right });
        f.Canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Right });
        Assert.Equal(before, Global.CanvasSerialize(f.Editor.Draft)); Assert.Equal(1, f.Editor.HistoryCount); Assert.False(f.Editor.IsTransactionActive);
    }

    [AvaloniaTheory]
    [InlineData("escape")] [InlineData("disable")] [InlineData("detach")]
    public async Task InterruptedRotation_RestoresTheDraftAndReleasesCapture(string action)
    {
        await using var f = await CreateAsync("container"); using var pointer = Pointer(true); var (center, start) = RotationPoints(f);
        var before = Global.CanvasSerialize(f.Editor.Draft); Send(f, pointer, start, InputElement.PointerPressedEvent);
        Send(f, pointer, Turn(center, start, 45), InputElement.PointerMovedEvent); Assert.True(f.Editor.IsTransactionActive);
        if (action == "escape") f.Canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        else if (action == "disable") f.Canvas.IsEnabled = false;
        else f.Window.Content = null;
        Assert.Equal(before, Global.CanvasSerialize(f.Editor.Draft)); Assert.False(f.Editor.IsTransactionActive); Assert.Null(pointer.Captured);
        Assert.Equal(1, f.Editor.HistoryCount);
    }

    [AvaloniaFact]
    public async Task ShiftDrag_RoundsParentSpaceMovementToTenCanvasPixels()
    {
        await using var f = await CreateAsync("container"); using var pointer = Pointer(false); var bounds = Bounds(f);
        var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2).Transform(f.Canvas.ViewTransform);
        var end = center + new Vector(16 * f.Canvas.ViewTransform.M11, -14 * f.Canvas.ViewTransform.M22);
        Send(f, pointer, center, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent, KeyModifiers.Shift); Send(f, pointer, end, InputElement.PointerReleasedEvent);
        Assert.Equal(20, Node(f).Style.Transform.OffsetXPercent * bounds.ParentWidth / 100, 4);
        Assert.Equal(-10, Node(f).Style.Transform.OffsetYPercent * bounds.ParentHeight / 100, 4);
    }

    private static IWMControl Node(Fixture f) => WMControlTree.Find(f.Editor.Draft, "NODE")!;
    private static WMDesignBounds Bounds(Fixture f) => f.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "NODE").Bounds;
    private static Matrix LocalMatrix(WMDesignBounds b) => Matrix.CreateTranslation(-b.Width / 2, -b.Height / 2) * Matrix.CreateScale(b.Transform.ScaleX, b.Transform.ScaleY)
        * Matrix.CreateRotation(b.Transform.Rotation * Math.PI / 180) * Matrix.CreateTranslation(b.X + b.Width / 2 + b.ParentWidth * b.Transform.OffsetXPercent / 100, b.Y + b.Height / 2 + b.ParentHeight * b.Transform.OffsetYPercent / 100);
    private static (Point Center, Point Handle) RotationPoints(Fixture f)
    {
        var b = Bounds(f); var matrix = LocalMatrix(b) * f.Canvas.ViewTransform;
        var center = new Point(b.Width / 2, b.Height / 2).Transform(matrix); var top = new Point(b.Width / 2, 0).Transform(matrix);
        var direction = (Vector)(new Point(0, -1).Transform(matrix) - new Point().Transform(matrix));
        return (center, top + direction / direction.Length * 40);
    }
    private static Point Turn(Point center, Point point, double angle) => center + (Vector)Matrix.CreateRotation(angle * Math.PI / 180).Transform((Point)(point - center));
    private static Pointer Pointer(bool touch) => new(global::Avalonia.Input.Pointer.GetNextFreeId(), touch ? PointerType.Touch : PointerType.Mouse, true);
    private static void Send(Fixture f, IPointer pointer, Point point, RoutedEvent routed, KeyModifiers modifiers = KeyModifiers.None)
    {
        var released = routed == InputElement.PointerReleasedEvent;
        var properties = new PointerPointProperties(pointer.Type == PointerType.Touch || released ? RawInputModifiers.None : RawInputModifiers.LeftMouseButton,
            released ? PointerUpdateKind.LeftButtonReleased : routed == InputElement.PointerPressedEvent ? PointerUpdateKind.LeftButtonPressed : PointerUpdateKind.Other);
        f.Canvas.RaiseEvent(routed == InputElement.PointerPressedEvent ? new PointerPressedEventArgs(f.Canvas, pointer, f.Window, point, 0, properties, modifiers)
            : released ? new PointerReleasedEventArgs(f.Canvas, pointer, f.Window, point, 1, properties, modifiers, MouseButton.Left)
            : new PointerEventArgs(routed, f.Canvas, pointer, f.Window, point, 1, properties, modifiers));
    }
    private async Task<Fixture> CreateAsync(string kind, bool nested = false, bool lockedParent = false, bool mobileStyle = false, bool largeChild = false)
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, "logo.png");
        using (var image = new SKBitmap(24, 16)) { image.Erase(SKColors.Blue); using var painter = new SKCanvas(image); using var paint = new SKPaint { Color = SKColors.Yellow }; painter.DrawRect(0, 0, 10, 8, paint); using var data = image.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, data.ToArray()); }
        var style = new WMStyle { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(25), Top = WMStyleLength.Percent(25), Width = WMStyleLength.Percent(30), Height = WMStyleLength.Percent(20) };
        IWMControl node = kind switch { "logo" => new WMLogo { ID = "NODE", Path = path, Percent = 20, Style = style }, "text" => new WMText { ID = "NODE", FontSize = 2, FontFamily = "Arial", Exifs = [new() { Prefix = "Rotate" }], Style = style }, "line" => new WMLine { ID = "NODE", Thickness = 4, Color = "#FF0000FF", Style = style }, _ => new WMContainer { ID = "NODE", BackgroundColor = "#4318FFFF", Style = style } };
        if (node is WMLine or WMText) style.Height = WMStyleLength.Auto();
        var document = new WMCanvas { LayoutSchemaVersion = 2, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }, ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF" };
        if (nested)
        {
            node.Style.Transform.Rotation = 15;
            if (largeChild) { style.Width = WMStyleLength.Percent(90); style.Height = WMStyleLength.Percent(90); style.Top = style.Left = WMStyleLength.Percent(5); node.Style.Transform.Rotation = 0; }
            var parent = new WMContainer { ID = "PARENT", IsLocked = lockedParent, Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(80), Height = WMStyleLength.Percent(80), Left = WMStyleLength.Percent(10), Top = WMStyleLength.Percent(10), Transform = new() { ScaleX = 1.2, ScaleY = .7, Rotation = 25 } } };
            parent.Controls.Add(node); document.Children.Add(parent);
        }
        else document.Children.Add(node);
        var editor = WMTemplateEditorState.Create(document, trackDefaultPrimary: false); editor.Select("NODE"); var renderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        using var frame = await renderer.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial()); var canvas = new TemplateCanvas { Editor = editor, MobileStyle = mobileStyle }; canvas.Present(frame!);
        var window = new Window { Width = 800, Height = 600, Content = canvas }; window.Show(); window.UpdateLayout(); return new(window, canvas, editor, renderer, Assert.IsType<SKBitmap>(frame!.Surface).Pixels);
    }
    private sealed record Fixture(Window Window, TemplateCanvas Canvas, WMTemplateEditorState Editor, WMNativeDesignerSession Renderer, SKColor[] Pixels) : IAsyncDisposable
    { public async ValueTask DisposeAsync() { Window.Close(); Canvas.Dispose(); await Renderer.DisposeAsync(); } }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
