using System.Collections;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerGuideDragTests
{
    [Fact]
    public void BrowserDragBaseline_UsesTheOriginalCanvasAndMoveableSources()
    {
        using var baseline = Baseline();
        LegacyBrowserBaseline.AssertSourceHashes(baseline);
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task DesktopDrag_GuidesMatchWebViewWithoutMovingTheLineAwayFromThePointer(int sampleIndex)
    {
        using var baseline = Baseline();
        var sample = baseline.RootElement.GetProperty("scenarios")[sampleIndex];
        await using var scene = await Scene.OpenAsync();
        Assert.Equal(baseline.RootElement.GetProperty("zoom").GetDouble(), scene.Canvas.Zoom);
        var samplePointer = sample.GetProperty("pointerDelta");
        var move = new Vector(samplePointer[0].GetDouble(), samplePointer[1].GetDouble());
        var sampleLayer = sample.GetProperty("layerDelta");
        var expected = new Vector(sampleLayer[0].GetDouble(), sampleLayer[1].GetDouble());
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics!;
        var start = scene.LineCenter();

        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(start + move, RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();
        scene.AssertMovement(expected);
        Assert.Equal(1, scene.Editor.HistoryCount);
        var guides = scene.Guides();
        var expectedGuides = sample.GetProperty("guides");
        Assert.Equal(expectedGuides.GetArrayLength(), guides.Length);
        if (guides.Length != 0)
        {
            var guide = Assert.Single(guides);
            Assert.Equal(expectedGuides[0].GetProperty("axis").GetString(), guide.Axis);
            Assert.InRange(Math.Abs(expectedGuides[0].GetProperty("offset").GetDouble() - guide.Offset), 0, .01);
        }

        if (guides.Length > 0)
        {
            scene.Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.Alt);
            Assert.Empty(scene.Guides());
            scene.AssertMovement(expected);
            scene.Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
            scene.Window.MouseMove(start + move, RawInputModifiers.LeftMouseButton);
            Assert.Single(scene.Guides());
        }
        scene.Window.MouseUp(start + move, MouseButton.Left);
        await scene.SettleAsync();
        scene.AssertMovement(expected);
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.Empty(scene.Guides());
        var after = scene.Renderer.Metrics!;
        Assert.Equal(metrics.DecodeCount, after.DecodeCount);
        Assert.Equal(metrics.LayerRasterCount, after.LayerRasterCount);
        Assert.Equal(metrics.CompositeCount + 1, after.CompositeCount);
        Assert.Equal(metrics.EncodeCount, after.EncodeCount);
        Assert.True(scene.Editor.Undo());
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData(5, 40)]
    [InlineData(65, 35)]
    public async Task DesktopDrag_UsesTheReleasePositionWithinTheOriginalTravelLimit(double lastTravel, double expectedX)
    {
        await using var scene = await Scene.OpenAsync();
        var start = scene.LineCenter();
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(start + new Vector(35, 26), RawInputModifiers.LeftMouseButton);
        scene.Window.MouseUp(start + new Vector(35 + lastTravel, 26), MouseButton.Left);
        await scene.SettleAsync();
        scene.AssertMovement(new Vector(expectedX, 26));
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.False(scene.Editor.IsTransactionActive);
        Assert.Empty(scene.Guides());
    }

    [AvaloniaFact]
    public async Task DesktopDrag_ShiftChangesTranslationOnlyOnceThePointerMoves()
    {
        const RawInputModifiers held = RawInputModifiers.LeftMouseButton;
        var travel = new Vector(33, 20);
        foreach (var (initialShift, continueMoving) in new[] { (false, false), (true, false), (false, true) })
        {
            await using var scene = await Scene.OpenAsync();
            var original = Global.CanvasSerialize(scene.Editor.Draft);
            var start = scene.LineCenter();
            var pointer = start + travel;
            var before = scene.Renderer.Metrics!;
            var history = scene.Editor.HistoryCount;
            var firstModifiers = initialShift ? RawInputModifiers.Shift : RawInputModifiers.None;
            var nextModifiers = initialShift ? RawInputModifiers.None : RawInputModifiers.Shift;
            scene.Window.MouseDown(start, MouseButton.Left, firstModifiers);
            scene.Window.MouseMove(pointer, held | firstModifiers);
            await scene.SettleAsync();
            var expected = initialShift ? new Vector(100, 60) * scene.Canvas.Zoom : travel;
            scene.AssertMovement(expected);
            var moved = Global.CanvasSerialize(scene.Editor.Draft);
            var preview = scene.Canvas.CurrentFrame;
            var metrics = scene.Renderer.Metrics!;
            Assert.Equal(before.CompositeCount + 1, metrics.CompositeCount);

            scene.Window.MouseMove(pointer, held | nextModifiers);
            await scene.SettleAsync();
            scene.AssertMovement(expected);
            Assert.Equal(moved, Global.CanvasSerialize(scene.Editor.Draft));
            Assert.Same(preview, scene.Canvas.CurrentFrame);
            Assert.Equal(metrics, scene.Renderer.Metrics);
            Assert.Equal(history, scene.Editor.HistoryCount);

            if (continueMoving)
            {
                pointer += new Vector(12, 9);
                expected = new Vector(140, 90) * scene.Canvas.Zoom;
                scene.Window.MouseMove(pointer, held | nextModifiers);
                await scene.SettleAsync();
                scene.AssertMovement(expected);
                Assert.Equal(metrics.CompositeCount, scene.Renderer.Metrics!.CompositeCount);
            }

            scene.Window.MouseUp(pointer, MouseButton.Left, nextModifiers);
            await scene.SettleAsync();
            scene.AssertMovement(expected);
            var committedMetrics = scene.Renderer.Metrics!;
            Assert.Equal(before.DecodeCount, committedMetrics.DecodeCount);
            Assert.Equal(before.EncodeCount, committedMetrics.EncodeCount);
            Assert.Equal(metrics.CompositeCount + (continueMoving ? 1 : 0), committedMetrics.CompositeCount);
            Assert.Equal(metrics.LayoutCount, committedMetrics.LayoutCount);
            Assert.Equal(metrics.LayerRasterCount, committedMetrics.LayerRasterCount);
            Assert.Equal(history + 1, scene.Editor.HistoryCount);
            var committed = Global.CanvasSerialize(scene.Editor.Draft);
            Assert.True(scene.Editor.Undo());
            await scene.SettleAsync();
            Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
            Assert.True(scene.Editor.Redo());
            await scene.SettleAsync();
            Assert.Equal(committed, Global.CanvasSerialize(scene.Editor.Draft));
        }
    }

    [AvaloniaFact]
    public async Task DesktopDrag_UsesTheReleaseWhenThereIsNoIntermediateMove()
    {
        await using var scene = await Scene.OpenAsync();
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics!;
        var start = scene.LineCenter();

        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseUp(start, MouseButton.Left);
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(1, scene.Editor.HistoryCount);
        Assert.Equal(metrics.CompositeCount, scene.Renderer.Metrics!.CompositeCount);

        using var baseline = Baseline();
        var release = baseline.RootElement.GetProperty("releaseOnly");
        var pointerDelta = release.GetProperty("pointerDelta");
        var layerDelta = release.GetProperty("layerDelta");
        var movement = new Vector(pointerDelta[0].GetDouble(), pointerDelta[1].GetDouble());
        var expected = new Vector(layerDelta[0].GetDouble(), layerDelta[1].GetDouble());
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseUp(start + movement, MouseButton.Left);
        await scene.SettleAsync();

        scene.AssertMovement(expected);
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.False(scene.Editor.IsTransactionActive);
        Assert.False(scene.Canvas.IsInteracting);
        Assert.Empty(scene.Guides());
        var after = scene.Renderer.Metrics!;
        Assert.Equal(metrics.CompositeCount + 1, after.CompositeCount);
        Assert.Equal(metrics.DecodeCount, after.DecodeCount);
        Assert.Equal(metrics.LayerRasterCount, after.LayerRasterCount);
        Assert.Equal(metrics.EncodeCount, after.EncodeCount);
        Assert.True(scene.Editor.Undo());
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData(4, 3, 34, 23)]
    [InlineData(65, 3, 95, 23)]
    public async Task DesktopDrag_EndsOnTheFirstMoveWithoutAnyButtonPressed(
        double terminalX, double terminalY, double expectedX, double expectedY)
    {
        await using var scene = await Scene.OpenAsync();
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics!;
        var start = scene.LineCenter();
        var moved = start + new Vector(30, 20);
        var last = moved + new Vector(terminalX, terminalY);
        using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);

        scene.Canvas.RaiseEvent(new PointerPressedEventArgs(scene.Canvas, pointer, scene.Window, start, 1,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        Move(moved, RawInputModifiers.LeftMouseButton);
        scene.AssertMovement(new Vector(30, 20));
        Assert.True(scene.Editor.IsTransactionActive);
        Move(last, RawInputModifiers.None);
        Assert.False(scene.Editor.IsTransactionActive);
        Assert.False(scene.Canvas.IsInteracting);
        Assert.Null(pointer.Captured);
        Move(last + new Vector(120, 70), RawInputModifiers.None);
        scene.Canvas.RaiseEvent(new PointerReleasedEventArgs(scene.Canvas, pointer, scene.Window, last, 5,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
            KeyModifiers.None, MouseButton.Left));
        await scene.SettleAsync();

        scene.AssertMovement(new Vector(expectedX, expectedY));
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.Empty(scene.Guides());
        var after = scene.Renderer.Metrics!;
        Assert.Equal(metrics.CompositeCount + 1, after.CompositeCount);
        Assert.Equal(metrics.DecodeCount, after.DecodeCount);
        Assert.Equal(metrics.LayerRasterCount, after.LayerRasterCount);
        Assert.Equal(metrics.EncodeCount, after.EncodeCount);
        Assert.True(scene.Editor.Undo());
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));

        void Move(Point position, RawInputModifiers buttons) =>
            scene.Canvas.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, scene.Canvas, pointer,
                scene.Window, position, 2,
                new PointerPointProperties(buttons, PointerUpdateKind.Other), KeyModifiers.None));
    }

    [AvaloniaFact]
    public async Task DesktopLineResize_UsesTheFirstMoveWithoutAnyButtonPressedBeforeSettling()
    {
        await using var scene = await Scene.OpenAsync();
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var before = scene.Canvas.CurrentFrame!.Layers.Single().Bounds;
        var start = scene.LineCenter() + new Vector(before.Width * scene.Canvas.Zoom / 2, 0);
        var metrics = scene.Renderer.Metrics!;
        var terminal = start + new Vector(34, 23);

        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(start + new Vector(30, 20), RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();
        Assert.True(scene.Editor.IsTransactionActive);
        Assert.Equal(168, scene.Canvas.CurrentFrame!.Layers.Single().Bounds.Width * scene.Canvas.Zoom, 6);
        var first = scene.Renderer.Metrics!;
        Assert.Equal(metrics.LayoutCount + 1, first.LayoutCount);
        Assert.Equal(metrics.LayerRasterCount + 1, first.LayerRasterCount);
        Assert.Equal(metrics.CompositeCount + 1, first.CompositeCount);

        scene.Window.MouseMove(terminal, RawInputModifiers.None);
        Assert.False(scene.Editor.IsTransactionActive);
        Assert.False(scene.Canvas.IsInteracting);
        await scene.SettleAsync();
        var rendered = scene.Renderer.Metrics!;
        Assert.Equal(metrics.DecodeCount, rendered.DecodeCount);
        Assert.Equal(first.LayoutCount + 1, rendered.LayoutCount);
        Assert.Equal(first.LayerRasterCount + 1, rendered.LayerRasterCount);
        Assert.Equal(first.CompositeCount + 1, rendered.CompositeCount);
        Assert.Equal(metrics.EncodeCount, rendered.EncodeCount);

        scene.Window.MouseMove(terminal + new Vector(120, 70), RawInputModifiers.None);
        scene.Window.MouseUp(terminal, MouseButton.Left);
        await scene.SettleAsync();

        var after = scene.Canvas.CurrentFrame!.Layers.Single().Bounds;
        Assert.Equal(172, after.Width * scene.Canvas.Zoom, 6);
        Assert.Equal(before.X, after.X, 6);
        Assert.Equal(before.Y, after.Y, 6);
        Assert.Equal(before.Height, after.Height, 6);
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.Equal(rendered, scene.Renderer.Metrics);
        Assert.True(scene.Editor.Undo());
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData(false, false, 0.319)]
    [InlineData(false, true, 0.319)]
    [InlineData(false, false, 0.22)]
    [InlineData(false, true, 0.22)]
    [InlineData(true, false, 0.319)]
    [InlineData(true, true, 0.22)]
    public async Task DesktopLineResize_ClampsTheLengthWithoutMovingTheOppositeEnd(bool vertical, bool leading, double zoom)
    {
        using var baseline = Baseline();
        var sample = baseline.RootElement.GetProperty("resizeMinimum").EnumerateArray().Single(item =>
            item.GetProperty("zoom").GetDouble() == zoom && item.GetProperty("handle").GetString() == (leading ? "w" : "e"));
        var minimum = sample.GetProperty("length").GetDouble();
        var referenceAnchorDelta = sample.GetProperty("fixedEndDelta").GetDouble();
        await using var scene = await Scene.OpenAsync(vertical);
        scene.Canvas.SetZoom(zoom);
        var line = scene.Canvas.CurrentFrame!.Layers.Single().Bounds;
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var length = (vertical ? line.Height : line.Width) * zoom;
        var sign = leading ? -1 : 1;
        var handleOffset = length / 2 * sign;
        var start = scene.LineCenter() + (vertical ? new Vector(0, handleOffset) : new Vector(handleOffset, 0));
        var inward = (length - 2) * -sign;
        var end = start + (vertical ? new Vector(9, inward) : new Vector(inward, 9));

        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();
        AssertSize();
        Assert.Equal(1, scene.Editor.HistoryCount);
        var previewMetrics = scene.Renderer.Metrics!;
        scene.Window.MouseUp(end, MouseButton.Left);
        await scene.SettleAsync();
        AssertSize();
        Assert.Equal(2, scene.Editor.HistoryCount);
        var committedMetrics = scene.Renderer.Metrics!;
        Assert.Equal(previewMetrics.DecodeCount, committedMetrics.DecodeCount);
        Assert.Equal(previewMetrics.LayoutCount, committedMetrics.LayoutCount);
        Assert.Equal(previewMetrics.LayerRasterCount, committedMetrics.LayerRasterCount);
        Assert.Equal(previewMetrics.CompositeCount, committedMetrics.CompositeCount);
        Assert.Equal(previewMetrics.EncodeCount, committedMetrics.EncodeCount);
        Assert.True(scene.Editor.Undo());
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));

        void AssertSize()
        {
            var resized = scene.Canvas.CurrentFrame!.Layers.Single().Bounds;
            Assert.Equal(minimum, (vertical ? resized.Height : resized.Width) * zoom, 5);
            double fixedEndDelta;
            if (vertical)
            {
                Assert.Equal(line.X, resized.X, 5);
                Assert.Equal(line.Width, resized.Width, 5);
                Assert.Equal(leading ? line.Y + line.Height : line.Y, leading ? resized.Y + resized.Height : resized.Y, 5);
                fixedEndDelta = resized.Y - line.Y + (leading ? resized.Height - line.Height : 0);
            }
            else
            {
                Assert.Equal(line.Y, resized.Y, 5);
                Assert.Equal(line.Height, resized.Height, 5);
                Assert.Equal(leading ? line.X + line.Width : line.X, leading ? resized.X + resized.Width : resized.X, 5);
                fixedEndDelta = resized.X - line.X + (leading ? resized.Width - line.Width : 0);
            }
            Assert.InRange(Math.Abs(fixedEndDelta * zoom - referenceAnchorDelta), 0, .01);
            var model = Assert.IsType<WMLine>(WMControlTree.Find(scene.Editor.Draft, "LINE"));
            Assert.Equal(2, model.Thickness);
            Assert.True((vertical ? model.Style.Width : model.Style.Height).IsAuto);
            Assert.Equal(1, model.Style.Transform.ScaleX);
            Assert.Equal(1, model.Style.Transform.ScaleY);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesktopLineOverlay_UsesTheOriginalMinimumForDrawingAndEndpointHitTesting(bool vertical)
    {
        using var baseline = Baseline();
        var reference = baseline.RootElement.GetProperty("lineOverlayMinimum");
        var zoom = reference.GetProperty("zoom").GetDouble();
        var thickness = reference.GetProperty("thicknessDip").GetDouble();
        await using var scene = await Scene.OpenAsync(vertical, configure: document => ((WMLine)document.Children.Single()).Thickness = 3);
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var originalMetrics = scene.Renderer.Metrics!;
        scene.Canvas.SetZoom(zoom);
        var bounds = scene.Canvas.CurrentFrame!.Layers.Single().Bounds;
        var lineOrigin = new Point(bounds.X, bounds.Y).Transform(scene.Canvas.ViewTransform);
        var length = (vertical ? bounds.Height : bounds.Width) * zoom;
        var along = vertical ? new Vector(0, 1) : new Vector(1, 0);
        var across = vertical ? new Vector(1, 0) : new Vector(0, 1);
        Assert.Equal(.36, (vertical ? bounds.Width : bounds.Height) * zoom, 6);

        // Oversample the rendered canvas to check the thin outline independently of the template surface.
        const double scale = 4;
        using var target = new RenderTargetBitmap(PixelSize.FromSize(scene.Canvas.Bounds.Size, scale));
        using (var context = target.CreateDrawingContext())
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            scene.Canvas.Render(context);
        using var buffer = new MemoryStream();
        target.Save(buffer);
        using var pixels = SKBitmap.Decode(buffer.ToArray());
        var inside = lineOrigin + along * (length / 4) + across * (thickness + .25);
        var outside = lineOrigin + along * (length / 4) + across * (thickness + .8);
        Assert.True(IsSelectionBlue(inside), $"Expected the far outline at {inside}");
        Assert.False(IsSelectionBlue(outside));
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(originalMetrics, scene.Renderer.Metrics);

        scene.Canvas.SnappingEnabled = false;
        var referenceHandle = reference.GetProperty("handleAcrossDip").GetDouble();
        var localStart = lineOrigin + along * length + across * (referenceHandle + 5.95);
        var start = scene.Canvas.TranslatePoint(localStart, scene.Window)!.Value;
        var end = start + along * 12 + across * 7;
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        scene.Window.MouseUp(end, MouseButton.Left);
        await scene.SettleAsync();
        var resized = scene.Canvas.CurrentFrame!.Layers.Single().Bounds;
        Assert.Equal(length + 12, (vertical ? resized.Height : resized.Width) * zoom, 5);
        Assert.Equal(bounds.X, resized.X, 5);
        Assert.Equal(bounds.Y, resized.Y, 5);
        Assert.Equal(vertical ? bounds.Width : bounds.Height, vertical ? resized.Width : resized.Height, 6);
        var line = Assert.IsType<WMLine>(WMControlTree.Find(scene.Editor.Draft, "LINE"));
        Assert.Equal(3, line.Thickness);
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.True(scene.Editor.Undo());
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));

        bool IsSelectionBlue(Point position)
        {
            var pixel = pixels.GetPixel((int)(position.X * scale), (int)(position.Y * scale));
            return pixel.Blue - pixel.Red > 55 && pixel.Green - pixel.Red > 25;
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesktopLineSelection_PaintsTheOriginalWhiteEdgeOutsideTheBlueOutline(bool vertical)
    {
        await using var scene = await Scene.OpenAsync(vertical, document =>
        {
            document.BackgroundColor = "#446688FF";
            ((WMLine)document.Children.Single()).Thickness = 3;
        });
        var canvas = scene.Canvas;
        canvas.SetZoom(.12);
        var frame = canvas.CurrentFrame!;
        var bounds = frame.Layers.Single().Bounds;
        var origin = new Point(bounds.X, bounds.Y).Transform(canvas.ViewTransform);
        var along = vertical ? new Vector(0, 1) : new Vector(1, 0);
        var across = vertical ? new Vector(1, 0) : new Vector(0, 1);
        var midpoint = origin + along * ((vertical ? bounds.Height : bounds.Width) * canvas.Zoom * .25);
        var draft = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics;
        const int scale = 8;
        using var pixels = RenderCanvasPixels(canvas, scale);
        var edge = Sample(1.25);
        var halo = Sample(1.75);
        var beyond = Sample(2.5);
        Assert.True(edge.Blue - edge.Red > 140, $"Expected the selection color, actual {edge}");
        Assert.True(halo.Red >= 224 && halo.Green >= 225 && halo.Blue >= 226,
            $"Expected the half-DIP white edge, actual {halo}");
        Assert.True(halo.Red - beyond.Red > 25, $"Expected the white edge to end, farther color {beyond}");
        Assert.Same(frame, canvas.CurrentFrame);
        Assert.Equal(metrics, scene.Renderer.Metrics);
        Assert.Equal(draft, Global.CanvasSerialize(scene.Editor.Draft));

        SKColor Sample(double offset)
        {
            var p = midpoint + across * offset;
            return pixels.GetPixel((int)(p.X * scale), (int)(p.Y * scale));
        }
    }

    [AvaloniaTheory]
    [InlineData(false, .319, 179.872009, 88.5)]
    [InlineData(false, .22, 123.359985, 61.5)]
    [InlineData(false, .12, 67.559998, 33.5)]
    [InlineData(true, .319, 91.5, 139.867981)]
    [InlineData(true, .22, 63.5, 95.839996)]
    [InlineData(true, .12, 34.5, 52.640015)]
    public async Task DesktopNestedLineGrips_MatchTheOriginalHandleCenter(
        bool vertical, double zoom, double referenceX, double referenceY)
    {
        await using var scene = await Scene.OpenAsync(vertical, configure: document =>
        {
            var line = (WMLine)document.Children.Single();
            line.PNode = new(0, "PARENT");
            line.Thickness = 3;
            line.Style = new()
            {
                Position = WMPosition.Absolute,
                Left = WMStyleLength.Percent((vertical ? 25d : 15d) / 340 * 100),
                Top = WMStyleLength.Percent((vertical ? 15d : 25d) / 210 * 100),
                Width = vertical ? WMStyleLength.Auto() : WMStyleLength.Percent(288d / 340 * 100),
                Height = vertical ? WMStyleLength.Percent(172d / 210 * 100) : WMStyleLength.Auto()
            };
            document.Children =
            [
                new WMContainer
                {
                    ID = "PARENT", PNode = new(0, "0"), Controls = [line],
                    Style = new()
                    {
                        Position = WMPosition.Absolute, Left = WMStyleLength.Percent(24), Top = WMStyleLength.Percent(31),
                        Width = WMStyleLength.Percent(340d / 1080 * 100), Height = WMStyleLength.Percent(210d / 810 * 100)
                    }
                }
            ];
        });
        var canvas = scene.Canvas;
        canvas.SetZoom(zoom);
        var paper = canvas.ViewTransform.Transform(default(Point));
        var center = canvas.TranslatePoint(paper + new Vector(referenceX, referenceY), scene.Window)!.Value;
        var along = vertical ? new Vector(0, 1) : new Vector(1, 0);
        var across = vertical ? new Vector(1, 0) : new Vector(0, 1);
        var handle = vertical ? "s" : "e";
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics;
        var frame = canvas.CurrentFrame;

        foreach (var sign in new[] { -1, 1 })
        {
            CheckHit(along * (2.9 * sign), handle);
            CheckHit(across * (5.9 * sign), handle);
            CheckHit(along * (3.1 * sign), null);
            CheckHit(across * (6.1 * sign), null);
        }

        scene.Window.MouseDown(center + across * 5.9, MouseButton.Left);
        Assert.Equal(handle, NativeDesignerTestAccess.Field(canvas, "handle"));
        scene.Window.MouseUp(center + across * 5.9, MouseButton.Left);
        await scene.SettleAsync();
        Assert.Same(frame, canvas.CurrentFrame);
        Assert.Equal(metrics, scene.Renderer.Metrics);
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(1, scene.Editor.HistoryCount);

        void CheckHit(Vector offset, string? expected)
        {
            scene.Window.MouseMove(center + offset);
            Assert.Equal(expected, NativeDesignerTestAccess.Field(canvas, "hoveredDesktopGrip"));
        }
    }

    [AvaloniaFact]
    public async Task DesktopCanvasCursor_FollowsLineHandlesAndViewportPanWithoutRendering()
    {
        await using var scene = await Scene.OpenAsync();
        var canvas = scene.Canvas;
        var center = scene.LineCenter();
        var bounds = canvas.CurrentFrame!.Layers.Single().Bounds;
        var length = bounds.Width * canvas.Zoom;
        var end = center + new Vector(length / 2, 0);
        var rotation = center - new Vector(0, bounds.Height * canvas.Zoom / 2 + 40);
        var blank = center + new Vector(35, 35);
        var layout = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics;

        scene.Window.MouseMove(center);
        Assert.Equal(nameof(StandardCursorType.SizeAll), canvas.Cursor?.ToString());
        scene.Window.MouseMove(end);
        Assert.Equal(nameof(StandardCursorType.SizeWestEast), canvas.Cursor?.ToString());
        scene.Window.MouseMove(rotation);
        var grab = Assert.IsType<Cursor>(canvas.Cursor);
        scene.Window.MouseDown(rotation, MouseButton.Left);
        var grabbing = Assert.IsType<Cursor>(canvas.Cursor);
        Assert.NotSame(grab, grabbing);
        scene.Window.MouseUp(rotation, MouseButton.Left);
        Assert.Same(grab, canvas.Cursor);

        scene.Window.MouseMove(blank);
        Assert.Null(canvas.Cursor);
        scene.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.Same(grab, canvas.Cursor);
        scene.Window.MouseDown(blank, MouseButton.Left);
        Assert.Same(grabbing, canvas.Cursor);
        var panStart = canvas.ViewTransform;
        scene.Window.MouseMove(blank + new Vector(18, 13));
        Assert.Same(grabbing, canvas.Cursor);
        Assert.NotEqual(panStart, canvas.ViewTransform);
        scene.Window.MouseUp(blank + new Vector(18, 13), MouseButton.Left);
        Assert.Same(grab, canvas.Cursor);
        scene.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.Null(canvas.Cursor);
        Assert.Equal(layout, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(metrics, scene.Renderer.Metrics);
        Assert.Equal(1, scene.Editor.HistoryCount);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesktopCanvas_BlankLeftDragPansAndClickDeselects(bool withinPaper)
    {
        await using var scene = await Scene.OpenAsync();
        var canvas = scene.Canvas;
        canvas.StageBackground = Brushes.Transparent;
        var view = canvas.ViewTransform;
        var frame = canvas.CurrentFrame!;
        var start = withinPaper
            ? new Point(frame.CanvasWidth * .2, frame.CanvasHeight * .2).Transform(view)
            : new Point(16, 24);
        var windowStart = canvas.TranslatePoint(start, scene.Window)!.Value;
        var selection = Assert.IsType<string>(scene.Editor.SelectedControlId);
        var document = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics;
        var history = scene.Editor.HistoryCount;
        var travel = new Vector(32, 22);

        scene.Window.MouseDown(windowStart, MouseButton.Left);
        scene.Window.MouseMove(windowStart + new Vector(2, 1), RawInputModifiers.LeftMouseButton);
        Assert.Equal(view, canvas.ViewTransform);
        Assert.Equal(selection, scene.Editor.SelectedControlId);
        scene.Window.MouseMove(windowStart + travel, RawInputModifiers.LeftMouseButton);
        Assert.NotNull(canvas.Cursor);
        scene.Window.MouseUp(windowStart + travel, MouseButton.Left);

        Assert.False(canvas.IsInteracting);
        Assert.Equal(view.M31 + travel.X, canvas.ViewTransform.M31, 6);
        Assert.Equal(view.M32 + travel.Y, canvas.ViewTransform.M32, 6);
        Assert.Equal(view.M11, canvas.ViewTransform.M11);
        Assert.Equal(selection, scene.Editor.SelectedControlId);
        Assert.Equal(document, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(history, scene.Editor.HistoryCount);
        Assert.Equal(metrics, scene.Renderer.Metrics);

        var panned = canvas.ViewTransform;
        scene.Window.MouseDown(windowStart + travel, MouseButton.Left);
        scene.Window.MouseUp(windowStart + travel, MouseButton.Left);
        Assert.Null(scene.Editor.SelectedControlId);
        Assert.Equal(panned, canvas.ViewTransform);
    }

    [AvaloniaFact]
    public async Task DesktopCanvasFeedback_DrawsOnlyTheHoveredGripOrLayerAndHidesSelectionWhilePanning()
    {
        await using var scene = await Scene.OpenAsync(configure: document => document.Children.Add(new WMContainer
        {
            ID = "BOX", PNode = new(1, "0"), Style = new()
            {
                Position = WMPosition.Absolute, Left = WMStyleLength.Percent(60), Top = WMStyleLength.Percent(52),
                Width = WMStyleLength.Percent(20), Height = WMStyleLength.Percent(19)
            }
        }));
        var canvas = scene.Canvas;
        var line = canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "LINE").Bounds;
        var container = canvas.CurrentFrame.Layers.Single(layer => layer.NodeId == "BOX").Bounds;
        var center = canvas.ViewTransform.Transform(new Point(line.X + line.Width / 2, line.Y + Math.Max(line.Height * canvas.Zoom, 1) / (2 * canvas.Zoom)));
        var east = center + new Vector(line.Width * canvas.Zoom / 2, 0);
        var rotation = center - new Vector(0, Math.Max(line.Height * canvas.Zoom, 1) / 2 + 40);
        var region = new Rect(container.X, container.Y, container.Width, container.Height).TransformToAABB(canvas.ViewTransform);
        var outline = new Point(region.Center.X, region.Bottom + 1.5);
        var eastHalo = east - new Vector(0, 8);
        var rotationHalo = rotation + new Vector(8, 0);
        var config = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics;
        var preview = canvas.CurrentFrame;
        var history = scene.Editor.HistoryCount;
        var blank = new Point(16, 24);

        Move(blank);
        using var idle = RenderCanvas();
        Assert.Equal(SKColors.White, Pixel(idle, eastHalo));
        Assert.Equal(SKColors.White, Pixel(idle, outline));
        Assert.Equal(new SKColor(23, 105, 224), Pixel(idle, rotation));

        Move(east);
        using var hoveredEast = RenderCanvas();
        AssertColor(hoveredEast, eastHalo, new SKColor(217, 230, 249), 7);
        Assert.Equal(Pixel(idle, rotationHalo), Pixel(hoveredEast, rotationHalo));
        Assert.Equal(SKColors.White, Pixel(hoveredEast, east));
        Assert.Equal(SKColors.White, Pixel(hoveredEast, east - new Vector(0, 11)));

        Move(rotation);
        using var hoveredRotate = RenderCanvas();
        AssertColor(hoveredRotate, rotationHalo, new SKColor(215, 229, 248), 8);
        Assert.Equal(Pixel(idle, eastHalo), Pixel(hoveredRotate, eastHalo));

        Move(region.Center);
        using var hoveredBox = RenderCanvas();
        AssertColor(hoveredBox, outline, new SKColor(98, 153, 234), 6);
        Assert.Equal(Pixel(idle, outline - new Vector(0, 1)), Pixel(hoveredBox, outline - new Vector(0, 1)));
        Assert.Equal("LINE", scene.Editor.SelectedControlId);

        canvas.Focus();
        Move(blank);
        scene.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        using var readyToPan = RenderCanvas();
        Assert.Equal(SKColors.White, Pixel(readyToPan, rotation));
        scene.Window.MouseDown(WindowPoint(blank), MouseButton.Left);
        var travel = new Vector(18, 13);
        Move(blank + travel);
        using var panning = RenderCanvas();
        Assert.Equal(SKColors.White, Pixel(panning, rotation + travel));
        scene.Window.MouseUp(WindowPoint(blank + travel), MouseButton.Left);
        scene.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        using var released = RenderCanvas();
        Assert.Equal(Pixel(idle, rotation), Pixel(released, rotation + travel));
        Assert.Equal(config, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(history, scene.Editor.HistoryCount);
        Assert.Same(preview, canvas.CurrentFrame);
        Assert.Equal(metrics, scene.Renderer.Metrics);

        Point WindowPoint(Point point) => canvas.TranslatePoint(point, scene.Window)!.Value;
        void Move(Point point) => scene.Window.MouseMove(WindowPoint(point));
        SKBitmap RenderCanvas() => RenderCanvasPixels(canvas);
        static SKColor Pixel(SKBitmap bitmap, Point point) => bitmap.GetPixel((int)(point.X * 2), (int)(point.Y * 2));
        static void AssertColor(SKBitmap bitmap, Point point, SKColor expected, int tolerance)
        {
            var actual = Pixel(bitmap, point);
            Assert.True(Math.Abs(actual.Red - expected.Red) <= tolerance && Math.Abs(actual.Green - expected.Green) <= tolerance
                && Math.Abs(actual.Blue - expected.Blue) <= tolerance, $"Expected {expected} at {point}, actual {actual}");
        }
    }

    [AvaloniaFact]
    public async Task DesktopCanvasSelectionShadow_FollowsPressAndCaptureLossWithoutRenderingTheTemplate()
    {
        await using var scene = await Scene.OpenAsync();
        var canvas = scene.Canvas;
        var line = canvas.CurrentFrame!.Layers.Single().Bounds;
        var center = canvas.ViewTransform.Transform(new Point(line.X + line.Width / 2, line.Y))
            + new Vector(0, Math.Max(line.Height * canvas.Zoom, 1) / 2);
        var west = center - new Vector(line.Width * canvas.Zoom / 2, 0);
        var east = center + new Vector(line.Width * canvas.Zoom / 2, 0);
        var press = canvas.TranslatePoint(east, scene.Window)!.Value;
        var shadow = west + new Vector(0, 9);
        var outside = west + new Vector(-14, 11);
        var frame = canvas.CurrentFrame;
        var config = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics;
        var history = scene.Editor.HistoryCount;

        scene.Window.MouseMove(press);
        using var idle = RenderCanvasPixels(canvas);
        var idleShadow = ShadowPixel(idle, shadow);
        scene.Window.MouseDown(press, MouseButton.Left);
        using var held = RenderCanvasPixels(canvas);
        var heldShadow = ShadowPixel(held, shadow);
        Assert.True(idleShadow.Red - heldShadow.Red >= 5 && heldShadow.Blue > heldShadow.Red,
            $"Expected a dark blue shadow at the opposite handle while pressed, idle {idleShadow}, pressed {heldShadow}");
        Assert.Equal(ShadowPixel(idle, west), ShadowPixel(held, west));
        Assert.Equal(ShadowPixel(idle, outside), ShadowPixel(held, outside));
        scene.Window.MouseUp(press, MouseButton.Left);
        using var released = RenderCanvasPixels(canvas);
        Assert.Equal(idleShadow, ShadowPixel(released, shadow));
        Assert.Same(frame, canvas.CurrentFrame);
        Assert.Equal(metrics, scene.Renderer.Metrics);

        scene.Window.MouseDown(press, MouseButton.Left);
        var pointer = Assert.IsAssignableFrom<IPointer>(NativeDesignerTestAccess.Field(canvas, "activePointer"));
        pointer.Capture(null);
        Assert.False(scene.Editor.IsTransactionActive);
        using var cancelled = RenderCanvasPixels(canvas);
        Assert.Equal(idleShadow, ShadowPixel(cancelled, shadow));
        scene.Window.MouseUp(press, MouseButton.Left);
        Assert.Equal(config, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(history, scene.Editor.HistoryCount);
        var afterCancellation = scene.Renderer.Metrics!;
        Assert.Equal(metrics!.DecodeCount, afterCancellation.DecodeCount);
        Assert.Equal(metrics.LayoutCount, afterCancellation.LayoutCount);
        Assert.Equal(metrics.LayerRasterCount, afterCancellation.LayerRasterCount);
        Assert.Equal(metrics.CompositeCount, afterCancellation.CompositeCount);
        Assert.Equal(metrics.EncodeCount, afterCancellation.EncodeCount);

        static SKColor ShadowPixel(SKBitmap bitmap, Point position) => bitmap.GetPixel((int)(position.X * 2), (int)(position.Y * 2));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesktopLineResize_HidesTheHoverHaloAfterPointerMovementAndRestoresItOnRelease(bool vertical)
    {
        await using var scene = await Scene.OpenAsync(vertical);
        var canvas = scene.Canvas;
        canvas.SetZoom(.319);
        var along = vertical ? new Vector(0, 1) : new Vector(1, 0);
        var across = vertical ? new Vector(1, 0) : new Vector(0, 1);
        var (_, end) = Endpoints();
        var target = canvas.TranslatePoint(end, scene.Window)!.Value;
        scene.Window.MouseMove(target);
        var idle = HaloContrast();
        Assert.InRange(idle, 15, 70);
        scene.Window.MouseDown(target, MouseButton.Left);
        scene.Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.Alt);
        var moved = target + along * 15;
        scene.Window.MouseMove(moved, RawInputModifiers.LeftMouseButton | RawInputModifiers.Alt);
        await scene.SettleAsync();
        Assert.True(scene.Editor.IsTransactionActive);
        Assert.InRange(HaloContrast(), -5, 5);
        scene.Window.MouseUp(moved, MouseButton.Left, RawInputModifiers.Alt);
        scene.Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        await scene.SettleAsync();
        Assert.InRange(HaloContrast(), 15, 70);
        Assert.Equal(2, scene.Editor.HistoryCount);

        (Point Start, Point End) Endpoints()
        {
            var bounds = canvas.CurrentFrame!.Layers.Single().Bounds;
            var lengths = vertical ? (bounds.Height, bounds.Width) : (bounds.Width, bounds.Height);
            var offset = Math.Max(lengths.Item2 * canvas.Zoom, 1) / 2;
            var start = new Point(bounds.X, bounds.Y).Transform(canvas.ViewTransform) + across * offset;
            return (start, start + along * (lengths.Item1 * canvas.Zoom));
        }

        int HaloContrast()
        {
            using var image = RenderCanvasPixels(canvas);
            var (start, end) = Endpoints();
            return Red(start - across * 8) - Red(end - across * 8);

            int Red(Point p) => image.GetPixel((int)(p.X * 2), (int)(p.Y * 2)).Red;
        }
    }

    private static SKBitmap RenderCanvasPixels(TemplateCanvas canvas, int scale = 2)
    {
        using var target = new RenderTargetBitmap(PixelSize.FromSize(canvas.Bounds.Size, scale));
        using (var context = target.CreateDrawingContext())
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            canvas.Render(context);
        using var buffer = new MemoryStream();
        target.Save(buffer);
        return SKBitmap.Decode(buffer.ToArray());
    }

    [AvaloniaFact]
    public async Task DesktopClickOnResizeGrip_DoesNotSnapWithAStationaryPointerMove()
    {
        await using var scene = await Scene.OpenAsync(configure: document =>
        {
            var line = Assert.IsType<WMLine>(document.Children.Single());
            line.PNode = new(0, "PARENT");
            line.Style.Left = WMStyleLength.Percent(15d / 340 * 100);
            line.Style.Top = WMStyleLength.Percent(25d / 210 * 100);
            line.LengthPercent = 288d / 340 * 100;
            document.Children = [new WMContainer
            {
                ID = "PARENT", PNode = new(0, "0"), Controls = [line], Style = new()
                {
                    Position = WMPosition.Absolute, Left = WMStyleLength.Percent(24), Top = WMStyleLength.Percent(31),
                    Width = WMStyleLength.Percent(340d / 1080 * 100), Height = WMStyleLength.Percent(210d / 810 * 100)
                }
            }];
        });
        var canvas = scene.Canvas;
        var line = canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "LINE").Bounds;
        var parent = canvas.CurrentFrame.Layers.Single(layer => layer.NodeId == "PARENT").Bounds;
        var end = canvas.ViewTransform.Transform(new Point(parent.X + line.X + line.Width, parent.Y + line.Y + line.Height / 2));
        var east = canvas.TranslatePoint(end, scene.Window)!.Value;
        var config = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics;
        var history = scene.Editor.HistoryCount;

        scene.Window.MouseMove(east);
        scene.Window.MouseDown(east, MouseButton.Left);
        scene.Window.MouseMove(east, RawInputModifiers.LeftMouseButton);
        scene.Window.MouseUp(east, MouseButton.Left);
        await scene.SettleAsync();

        Assert.Equal(config, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(history, scene.Editor.HistoryCount);
        Assert.Equal(metrics, scene.Renderer.Metrics);

        var moved = east + new Vector(14, 0);
        scene.Window.MouseDown(east, MouseButton.Left);
        scene.Window.MouseMove(moved, RawInputModifiers.LeftMouseButton);
        scene.Window.MouseUp(moved, MouseButton.Left);
        await scene.SettleAsync();
        Assert.Equal(history + 1, scene.Editor.HistoryCount);
        Assert.True(canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "LINE").Bounds.Width > line.Width);
        Assert.True(scene.Editor.Undo());
        await scene.SettleAsync();
        Assert.Equal(config, Global.CanvasSerialize(scene.Editor.Draft));

    }

    [AvaloniaFact]
    public async Task DesktopShortLineHitArea_DoesNotExtendPastItsEnds()
    {
        await using var scene = await Scene.OpenAsync(configure: document => ((WMLine)document.Children.Single()).LengthPercent = 8 / (.319 * 1080) * 100);
        scene.Editor.Select(null);
        var start = scene.LineCenter() + new Vector(7, 0);
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseUp(start + new Vector(30, 18), MouseButton.Left);
        Assert.Null(scene.Editor.SelectedControlId);
        Assert.Equal(1, scene.Editor.HistoryCount);
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData(false, .319, 0, 0)]
    [InlineData(true, .22, 0, 0)]
    [InlineData(false, .22, 31, 0)]
    [InlineData(true, .319, 31, 9)]
    public async Task DesktopShortLine_BodyMovesAndVisibleEndpointStillResizes(bool vertical, double zoom, double angle, double perpendicularHitOffset)
    {
        using var baseline = Baseline();
        var reference = baseline.RootElement.GetProperty("shortLineBody");
        var length = reference.GetProperty("length").GetDouble();
        var pointerDelta = reference.GetProperty("pointerDelta");
        var layerDelta = reference.GetProperty("layerDelta");
        await using var scene = await Scene.OpenAsync(vertical, configure: document =>
        {
            var line = Assert.IsType<WMLine>(document.Children.Single());
            line.LengthPercent = length / (zoom * (vertical ? 810 : 1080)) * 100;
            line.Style.Transform.Rotation = angle;
        });
        scene.Canvas.SetZoom(zoom);
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var originalBounds = scene.Canvas.CurrentFrame!.Layers.Single().Bounds;
        var metrics = scene.Renderer.Metrics!;
        var rotation = Matrix.CreateRotation(angle * Math.PI / 180);
        var along = (Vector)rotation.Transform(vertical ? new Point(0, 1) : new Point(1, 0));
        var across = (Vector)rotation.Transform(vertical ? new Point(1, 0) : new Point(0, 1));
        var start = scene.LineCenter() + across * perpendicularHitOffset;
        var end = start + new Vector(pointerDelta[0].GetDouble(), pointerDelta[1].GetDouble());

        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();
        scene.Window.MouseUp(end, MouseButton.Left);
        await scene.SettleAsync();
        scene.AssertMovement(new Vector(layerDelta[0].GetDouble(), layerDelta[1].GetDouble()));
        Assert.Equal(length, DisplayLength(), 5);
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.Equal(metrics.CompositeCount + 1, scene.Renderer.Metrics!.CompositeCount);
        Assert.Equal(metrics.LayoutCount, scene.Renderer.Metrics.LayoutCount);
        Assert.Equal(metrics.LayerRasterCount, scene.Renderer.Metrics.LayerRasterCount);
        Assert.True(scene.Editor.Undo());
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));

        scene.Canvas.SnappingEnabled = false;
        var fixedEnd = scene.LineCenter() - along * (length / 2);
        start = scene.LineCenter() + along * (length / 2 + 2) + across * 5;
        end = start + along * 12 + across * 7;
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        scene.Window.MouseUp(end, MouseButton.Left);
        await scene.SettleAsync();
        Assert.Equal(length + 12, DisplayLength(), 5);
        var finalEnd = scene.LineCenter() - along * (DisplayLength() / 2);
        Assert.Equal(fixedEnd.X, finalEnd.X, 5);
        Assert.Equal(fixedEnd.Y, finalEnd.Y, 5);
        var resized = scene.Canvas.CurrentFrame!.Layers.Single().Bounds;
        Assert.Equal(vertical ? originalBounds.Width : originalBounds.Height, vertical ? resized.Width : resized.Height, 5);
        Assert.Equal(2, scene.Editor.HistoryCount);

        double DisplayLength()
        {
            var bounds = scene.Canvas.CurrentFrame!.Layers.Single().Bounds;
            return (vertical ? bounds.Height : bounds.Width) * zoom;
        }
    }

    [AvaloniaFact]
    public async Task DesktopDrag_PreservesTheBetweenLayersSpacingGuideWithoutAttractingTheLayer()
    {
        await using var scene = await Scene.OpenAsync(configure: document =>
        {
            var line = Assert.IsType<WMLine>(document.Children.Single());
            line.Style.Top = WMStyleLength.Percent(45);
            line.LengthPercent = 10;
            foreach (var (id, left) in new[] { ("A", 7), ("B", 51) })
                document.Children.Add(new WMContainer
                {
                    ID = id, PNode = new(document.Children.Count, "0"), Style = new()
                    {
                        Position = WMPosition.Absolute, Left = WMStyleLength.Percent(left), Top = WMStyleLength.Percent(40),
                        Width = WMStyleLength.Percent(8), Height = WMStyleLength.Percent(10)
                    }
                });
        });
        var start = scene.LineCenter();
        var width = scene.Canvas.CurrentFrame!.CanvasWidth * scene.Canvas.Zoom;
        var move = new Vector(width * .08 + .5, 0);
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(start + move, RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();
        var spacing = Assert.Single(scene.Guides().Where(guide => guide.IsGap));
        Assert.Equal("x", spacing.Axis);
        Assert.Equal(width * .33, spacing.Offset, 6);
        scene.AssertMovement(move);
        scene.Window.MouseUp(start + move, MouseButton.Left);
        await scene.SettleAsync();
        scene.AssertMovement(move);
        Assert.Empty(scene.Guides());
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task DesktopDrag_DrawsThePaperGuideAndBoldSelectionEdges(int index)
    {
        using var baseline = Baseline();
        var style = baseline.RootElement.GetProperty("guideStyle");
        var sample = style.GetProperty("scenarios")[index];
        var vertical = sample.GetProperty("vertical").GetBoolean();
        var scale = style.GetProperty("displayScale").GetInt32();
        Assert.True(SKColor.TryParse(style.GetProperty("color").GetString(), out var color));
        await using var scene = await Scene.OpenAsync(vertical);
        var start = scene.LineCenter();
        var delta = sample.GetProperty("pointerDelta");
        var move = new Vector(delta[0].GetDouble(), delta[1].GetDouble());
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(start + move, RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();

        var paper = scene.Canvas.ViewTransform.Transform(default(Point));
        var main = RectFrom(sample.GetProperty("paperLine"));
        var selection = sample.GetProperty("selectionEdges");
        var first = RectFrom(selection[0]);
        var last = RectFrom(selection[1]);
        var mainCross = vertical ? main.Center.X : main.Center.Y;
        var mainSpan = vertical ? main.Height : main.Width;
        var markStart = vertical ? first.Top : first.Left;
        var markLength = vertical ? first.Height : first.Width;
        var firstCross = vertical ? first.Left : first.Top;
        var lastCross = vertical ? last.Right : last.Bottom;
        using var held = RenderCanvasPixels(scene.Canvas, scale);
        Assert.Single(scene.Guides());
        AssertRed(held, 15, mainCross);
        AssertRed(held, mainSpan - 12, mainCross);
        AssertOther(held, 15, mainCross + 1.2);
        // The first stripe is partially covered by the next stripe's white halo.
        var raster = sample.GetProperty("rasterSamples");
        AssertColor(markStart + markLength / 4, firstCross + .25, raster.GetProperty("firstBoldEdgeRgb"), tolerance: 8);
        AssertColorAt(raster.GetProperty("paperEdge"));
        if (raster.TryGetProperty("rotationCrossing", out var rotationCrossing)) AssertColorAt(rotationCrossing);
        AssertRed(held, markStart + markLength / 4, lastCross - .65);
        AssertOther(held, markStart + markLength / 4, lastCross + 1.2);
        // The grip remains white where it covers the red selection edges.
        var grip = Pixel(held, markStart, mainCross);
        Assert.True(grip.Red > 220 && grip.Green > 220 && grip.Blue > 220, $"Expected a white grip, actual {grip}");

        scene.Window.MouseUp(start + move, MouseButton.Left);
        await scene.SettleAsync();
        using var released = RenderCanvasPixels(scene.Canvas, scale);
        AssertOther(released, 15, mainCross);
        AssertOther(released, markStart + markLength / 4, firstCross + .25);
        AssertOther(released, markStart + markLength / 4, lastCross - .65);

        static Rect RectFrom(JsonElement value) => new(value[0].GetDouble(), value[1].GetDouble(), value[2].GetDouble(), value[3].GetDouble());
        SKColor Pixel(SKBitmap pixels, double along, double cross)
        {
            var point = vertical ? new Point(cross, along) : new Point(along, cross);
            return pixels.GetPixel((int)((paper.X + point.X) * scale), (int)((paper.Y + point.Y) * scale));
        }
        void AssertColorAt(JsonElement measured) => AssertColor(measured.GetProperty("along").GetDouble(),
            measured.GetProperty("cross").GetDouble(), measured.GetProperty("rgb"), tolerance: 3);

        void AssertColor(double along, double cross, JsonElement expected, int tolerance)
        {
            var actual = Pixel(held, along, cross);
            Assert.Equal((byte)255, actual.Alpha);
            Assert.True(Math.Abs(actual.Red - expected[0].GetInt32()) <= tolerance
                && Math.Abs(actual.Green - expected[1].GetInt32()) <= tolerance
                && Math.Abs(actual.Blue - expected[2].GetInt32()) <= tolerance,
                $"Guide sample ({along}, {cross}) expected RGB {expected}, actual {actual}");
        }

        void AssertRed(SKBitmap pixels, double along, double cross, int tolerance = 22)
        {
            var actual = Pixel(pixels, along, cross);
            Assert.True(actual.Red == color.Red && Math.Abs(actual.Green - color.Green) <= tolerance && Math.Abs(actual.Blue - color.Blue) <= tolerance,
                $"Guide sample ({along}, {cross}) expected {color}, actual {actual}");
        }
        void AssertOther(SKBitmap pixels, double along, double cross)
        {
            var actual = Pixel(pixels, along, cross);
            Assert.True(actual.Green > 130 || actual.Red < 220, $"Unexpected guide color at ({along}, {cross}): {actual}");
        }
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    public async Task DesktopLineResize_CommitsTheOriginalViewportStep(int index)
    {
        using var baseline = Baseline();
        var sample = baseline.RootElement.GetProperty("rootLineResize")[index];
        var direction = sample.GetProperty("handle").GetString();
        var vertical = direction is "n" or "s";
        var leading = direction is "n" or "w";
        var showsGuides = !sample.TryGetProperty("guides", out var guides) || guides.GetBoolean();
        var holdAlt = sample.TryGetProperty("alt", out var alt) && alt.GetBoolean();
        await using var scene = await Scene.OpenAsync(vertical);
        scene.Canvas.SetZoom(sample.GetProperty("zoom").GetDouble());
        var first = scene.Canvas.CurrentFrame!.Layers.Single().Bounds;
        var scale = scene.Canvas.Zoom;
        var half = (vertical ? first.Height : first.Width) * scale / 2 * (leading ? -1 : 1);
        var start = scene.LineCenter() + (vertical ? new Vector(0, half) : new Vector(half, 0));
        var delta = sample.GetProperty("pointerDelta");
        var end = start + new Vector(delta[0].GetDouble(), delta[1].GetDouble());
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var before = scene.Renderer.Metrics!;

        scene.Window.MouseDown(start, MouseButton.Left);
        if (holdAlt) scene.Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.Alt);
        scene.Window.MouseMove(start + (vertical ? new Vector(2, 0) : new Vector(0, 2)), RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(before, scene.Renderer.Metrics);
        scene.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();
        var preparedFrame = scene.Canvas.CurrentFrame;
        if (showsGuides) Assert.Equal(vertical ? "y" : "x", Assert.Single(scene.Guides()).Axis);
        else Assert.Empty(scene.Guides());
        AssertResize();
        var prepared = scene.Renderer.Metrics!;
        Assert.Equal(before.DecodeCount, prepared.DecodeCount);
        Assert.Equal(before.LayoutCount + 1, prepared.LayoutCount);
        Assert.Equal(before.LayerRasterCount + 1, prepared.LayerRasterCount);
        Assert.Equal(before.CompositeCount + 1, prepared.CompositeCount);
        Assert.Equal(before.EncodeCount, prepared.EncodeCount);

        // Travel within the snap range or perpendicular to the line retains the same draft and frame.
        var snapped = Global.CanvasSerialize(scene.Editor.Draft);
        end += vertical == showsGuides ? new Vector(0, 1) : new Vector(1, 0);
        scene.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();
        Assert.Equal(snapped, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Same(preparedFrame, scene.Canvas.CurrentFrame);
        Assert.Equal(prepared, scene.Renderer.Metrics);
        scene.Window.MouseUp(end, MouseButton.Left);
        if (holdAlt) scene.Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        await scene.SettleAsync();
        Assert.Empty(scene.Guides());
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.Equal(snapped, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(prepared.CompositeCount, scene.Renderer.Metrics!.CompositeCount);
        Assert.True(scene.Editor.Undo());
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.True(scene.Editor.Redo());
        await scene.SettleAsync();
        AssertResize();
        Assert.Equal(snapped, Global.CanvasSerialize(scene.Editor.Draft));

        void AssertResize()
        {
            var bounds = scene.Canvas.CurrentFrame!.Layers.Single().Bounds;
            var line = Assert.IsType<WMLine>(WMControlTree.Find(scene.Editor.Draft, "LINE"));
            Assert.Equal(sample.GetProperty("lengthDip").GetDouble(), (vertical ? bounds.Height : bounds.Width) * scale, 6);
            Assert.Equal(sample.GetProperty("lengthPercent").GetDouble(), line.LengthPercent, 8);
            Assert.Equal(sample.GetProperty("leftPercent").GetDouble(), line.Style.Left!.Value, 8);
            Assert.Equal(sample.GetProperty("topPercent").GetDouble(), line.Style.Top!.Value, 8);
            Assert.Equal(2, line.Thickness);
            Assert.True((vertical ? line.Style.Width : line.Style.Height).IsAuto);
            Assert.Equal(vertical ? first.X : first.Y, vertical ? bounds.X : bounds.Y, 8);
            Assert.Equal(vertical ? first.Width : first.Height, vertical ? bounds.Width : bounds.Height, 8);
            var fixedBefore = vertical ? first.Y + (leading ? first.Height : 0) : first.X + (leading ? first.Width : 0);
            var fixedAfter = vertical ? bounds.Y + (leading ? bounds.Height : 0) : bounds.X + (leading ? bounds.Width : 0);
            Assert.Equal(fixedBefore, fixedAfter, 8);
        }
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task DesktopLineResize_DrawsThePaperGuideWithTheOriginalAntialiasedEdges(int index)
    {
        using var baseline = Baseline();
        var style = baseline.RootElement.GetProperty("resizeGuideStyle");
        var sample = style.GetProperty("scenarios")[index];
        var vertical = sample.GetProperty("verticalLine").GetBoolean();
        var scale = style.GetProperty("displayScale").GetInt32();
        await using var scene = await Scene.OpenAsync(vertical);
        var initial = scene.Canvas.CurrentFrame!.Layers.Single().Bounds;
        var halfLength = (vertical ? initial.Height : initial.Width) * scene.Canvas.Zoom / 2;
        var start = scene.LineCenter() + (vertical ? new Vector(0, halfLength) : new Vector(halfLength, 0));
        var delta = sample.GetProperty("pointerDelta");
        var end = start + new Vector(delta[0].GetDouble(), delta[1].GetDouble());
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var before = scene.Renderer.Metrics!;

        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();
        var guide = Assert.Single(scene.Guides());
        Assert.Equal(vertical ? "y" : "x", guide.Axis);
        var samples = sample.GetProperty("edgeSamples");
        var visible = ReadGuideColors(scene.Canvas, scale, samples);
        var rendered = scene.Renderer.Metrics!;
        Assert.Equal(before.CompositeCount + 1, rendered.CompositeCount);
        Assert.Equal(before.DecodeCount, rendered.DecodeCount);
        Assert.Equal(before.EncodeCount, rendered.EncodeCount);
        Assert.Equal(1, scene.Editor.HistoryCount);

        scene.Window.MouseUp(end, MouseButton.Left);
        await scene.SettleAsync();
        Assert.Empty(scene.Guides());
        Assert.Equal(2, scene.Editor.HistoryCount);
        var after = scene.Renderer.Metrics!;
        Assert.Equal(rendered.CompositeCount, after.CompositeCount);
        Assert.Equal(rendered.LayoutCount, after.LayoutCount);
        Assert.Equal(rendered.LayerRasterCount, after.LayerRasterCount);
        Assert.Equal(rendered.DecodeCount, after.DecodeCount);
        Assert.Equal(rendered.EncodeCount, after.EncodeCount);
        AssertGuideColors(visible, samples, tolerance: 3);
        Assert.Equal(SKColors.White, ReadGuideColors(scene.Canvas, scale, samples)[0]);
        Assert.True(scene.Editor.Undo());
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task DesktopContainerCornerResize_DrawsTheBoldMarkOverTheSelectionEdge(int index)
    {
        using var baseline = Baseline();
        var style = baseline.RootElement.GetProperty("resizeGuideStyle");
        var sample = style.GetProperty("containerCorners")[index];
        var scale = style.GetProperty("displayScale").GetInt32();
        await using var scene = await Scene.OpenAsync(configure: document => document.Children = [new WMContainer
        {
            ID = "PARENT", PNode = new(0, "0"), Style = new()
            {
                Position = WMPosition.Absolute, Left = WMStyleLength.Percent(24), Top = WMStyleLength.Percent(31),
                Width = WMStyleLength.Percent(340d / 1080 * 100), Height = WMStyleLength.Percent(210d / 810 * 100)
            },
            Controls = [new WMContainer
            {
                ID = "NODE", PNode = new(0, "PARENT"), BackgroundColor = "#FFABCDEF", Style = new()
                {
                    Position = WMPosition.Absolute, Left = WMStyleLength.Percent(45d / 340 * 100), Top = WMStyleLength.Percent(55d / 210 * 100),
                    Width = WMStyleLength.Percent(152.432 / 340 * 100), Height = WMStyleLength.Percent(52.432 / 210 * 100)
                }
            }]
        }]);
        scene.Editor.Select("NODE");
        var parent = scene.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "PARENT").Bounds;
        var node = scene.Canvas.CurrentFrame.Layers.Single(layer => layer.NodeId == "NODE").Bounds;
        var corner = new Point(parent.X + node.X + node.Width, parent.Y + node.Y + node.Height).Transform(scene.Canvas.ViewTransform);
        var start = scene.Canvas.TranslatePoint(corner, scene.Window)!.Value;
        var delta = sample.GetProperty("pointerDelta");
        var end = start + new Vector(delta[0].GetDouble(), delta[1].GetDouble());
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();
        Assert.Equal(sample.GetProperty("axes").EnumerateArray().Select(axis => axis.GetString()),
            scene.Guides().Select(guide => guide.Axis).Order());
        var samples = sample.GetProperty("edgeSamples");
        AssertGuideColors(ReadGuideColors(scene.Canvas, scale, samples), samples, tolerance: 4);

        scene.Window.MouseUp(end, MouseButton.Left);
        await scene.SettleAsync();
        Assert.Empty(scene.Guides());
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.All(ReadGuideColors(scene.Canvas, scale, samples), color => Assert.NotEqual(new SKColor(255, 77, 103), color));
    }

    [AvaloniaTheory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    [InlineData(true, 4)]
    public async Task DesktopNestedLineResize_MatchesOriginalEndpoints(bool atParentEdge, int index)
    {
        using var baseline = Baseline();
        var sample = baseline.RootElement.GetProperty(atParentEdge ? "nestedLineParentEdgeResize" : "nestedLineResize")[index];
        var direction = sample.GetProperty("handle").GetString();
        var vertical = direction is "n" or "s";
        var leading = direction is "n" or "w";
        await using var scene = await Scene.OpenAsync(vertical, configure: document =>
        {
            var line = Assert.IsType<WMLine>(document.Children.Single());
            line.PNode = new(0, "PARENT");
            line.Thickness = 3;
            line.Style.Left = WMStyleLength.Percent((vertical ? 25d : 15d) / 340 * 100);
            line.Style.Top = WMStyleLength.Percent((vertical ? 15d : 25d) / 210 * 100);
            line.LengthPercent = (vertical ? 172d / 210 : 288d / 340) * 100;
            document.Children = [new WMContainer
            {
                ID = "PARENT", PNode = new(0, "0"), Controls = [line], Style = new()
                {
                    Position = WMPosition.Absolute, Left = WMStyleLength.Percent(24), Top = WMStyleLength.Percent(31),
                    Width = WMStyleLength.Percent(340d / 1080 * 100), Height = WMStyleLength.Percent(210d / 810 * 100)
                }
            }];
        });
        var parent = scene.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "PARENT").Bounds;
        var first = Bounds();
        var endpoint = vertical ? new Point(first.Width / 2, leading ? 0 : first.Height)
            : new Point(leading ? 0 : first.Width, first.Height / 2);
        var paperPoint = endpoint + new Vector(parent.X + first.X, parent.Y + first.Y);
        var start = scene.Canvas.TranslatePoint(paperPoint.Transform(scene.Canvas.ViewTransform), scene.Window)!.Value;
        var delta = sample.GetProperty("pointerDelta");
        var end = start + new Vector(delta[0].GetDouble(), delta[1].GetDouble());
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var before = scene.Renderer.Metrics!;

        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();
        if (atParentEdge) Assert.Contains(scene.Guides(), guide => guide.Axis == (vertical ? "y" : "x"));
        else Assert.Empty(scene.Guides());
        var current = Bounds();
        var line = Assert.IsType<WMLine>(WMControlTree.Find(scene.Editor.Draft, "LINE"));
        Assert.Equal(sample.GetProperty("lengthDip").GetDouble(), (vertical ? current.Height : current.Width) * scene.Canvas.Zoom, 6);
        Assert.Equal(sample.GetProperty("lengthPercent").GetDouble(), line.LengthPercent, 8);
        Assert.Equal(sample.GetProperty("leftPercent").GetDouble(), line.Style.Left!.Value, 8);
        Assert.Equal(sample.GetProperty("topPercent").GetDouble(), line.Style.Top!.Value, 8);
        Assert.Equal("PARENT", current.ParentId);
        Assert.Equal(3, line.Thickness);
        Assert.Equal(vertical ? first.Width : first.Height, vertical ? current.Width : current.Height, 8);
        Assert.Equal(FixedEnd(first), FixedEnd(current), atParentEdge ? 3 : 8);
        if (sample.TryGetProperty("edgeSamples", out var samples))
            AssertGuideColors(ReadGuideColors(scene.Canvas, scale: 2, samples), samples, tolerance: 3);

        var live = Global.CanvasSerialize(scene.Editor.Draft);
        var prepared = scene.Renderer.Metrics!;
        Assert.Equal(before.DecodeCount, prepared.DecodeCount);
        Assert.Equal(before.LayoutCount + 1, prepared.LayoutCount);
        Assert.Equal(before.LayerRasterCount + 1, prepared.LayerRasterCount);
        Assert.Equal(before.CompositeCount + 1, prepared.CompositeCount);
        Assert.Equal(before.EncodeCount, prepared.EncodeCount);
        end += vertical ? new Vector(2, 0) : new Vector(0, 2);
        scene.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();
        Assert.Equal(prepared, scene.Renderer.Metrics);
        scene.Window.MouseUp(end, MouseButton.Left);
        await scene.SettleAsync();
        Assert.Equal(prepared.CompositeCount, scene.Renderer.Metrics!.CompositeCount);
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.Equal(live, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.True(scene.Editor.Undo());
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.True(scene.Editor.Redo());
        await scene.SettleAsync();
        Assert.Equal(live, Global.CanvasSerialize(scene.Editor.Draft));

        WMDesignBounds Bounds() => scene.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "LINE").Bounds;
        double FixedEnd(WMDesignBounds b) => vertical
            ? b.Y + (leading ? b.Height : 0)
            : b.X + (leading ? b.Width : 0);
    }

    private static SKColor[] ReadGuideColors(TemplateCanvas canvas, int scale, JsonElement samples)
    {
        var paper = canvas.ViewTransform.Transform(default(Point));
        using var pixels = RenderCanvasPixels(canvas, scale);
        return samples.EnumerateArray().Select(entry =>
        {
            var point = entry.GetProperty("point");
            return pixels.GetPixel((int)((paper.X + point[0].GetDouble()) * scale), (int)((paper.Y + point[1].GetDouble()) * scale));
        }).ToArray();
    }

    private static void AssertGuideColors(SKColor[] visible, JsonElement samples, int tolerance)
    {
        for (var i = 0; i < visible.Length; i++)
        {
            var sample = samples[i];
            var expected = sample.GetProperty("rgb");
            var allowed = sample.TryGetProperty("tolerance", out var measuredTolerance) ? measuredTolerance.GetInt32() : tolerance;
            var actual = visible[i];
            Assert.Equal((byte)255, actual.Alpha);
            Assert.True(Math.Abs(actual.Red - expected[0].GetInt32()) <= allowed
                && Math.Abs(actual.Green - expected[1].GetInt32()) <= allowed
                && Math.Abs(actual.Blue - expected[2].GetInt32()) <= allowed,
                $"Reference guide sample {i} expected {expected}, actual {actual}");
        }
    }

    private static JsonDocument Baseline() => JsonDocument.Parse(typeof(DesktopDesignerGuideDragTests).Assembly.GetManifestResourceStream(
        "Watermark.Avalonia.Tests.Fixtures.DesktopDesignerGuideDragBrowserBaseline.json")!);

    private sealed class Scene(MainWindow window, TemplateCanvas canvas) : IAsyncDisposable
    {
        public MainWindow Window { get; } = window;
        public TemplateCanvas Canvas { get; } = canvas;
        public WMTemplateEditorState Editor => Canvas.Editor!;
        public WMNativeDesignerSession Renderer => (WMNativeDesignerSession)NativeDesignerTestAccess.Field(Window.Designer, "renderer");

        public static async Task<Scene> OpenAsync(bool vertical = false, Action<WMCanvas>? configure = null)
        {
            var document = new WMCanvas
            {
                ID = "DESKTOP-GUIDE", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF",
                CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
                Children = [new WMLine { ID = "LINE", PNode = new(0, "0"), Thickness = 2,
                    Orientation = vertical ? Watermark.Shared.Enums.Orientation.Vertical : Watermark.Shared.Enums.Orientation.Horizontal,
                    Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(40) }, LengthPercent = 40 }]
            };
            configure?.Invoke(document);
            var window = NativeDesignerTestAccess.LegacyLayoutWindow(document);
            window.Show();
            window.UpdateLayout();
            var scene = new Scene(window, Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>()));
            await scene.SettleAsync();
            scene.Editor.Select("LINE");
            return scene;
        }

        public Task SettleAsync() => ((Task)NativeDesignerTestAccess.Field(Window.Designer, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));

        public Point LineCenter()
        {
            var line = Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "LINE").Bounds;
            return Canvas.TranslatePoint(Canvas.ViewTransform.Transform(new Point(line.X + line.Width / 2, line.Y + line.Height / 2)), Window)!.Value;
        }

        public void AssertMovement(Vector expected)
        {
            var line = Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "LINE").Bounds;
            var transform = Assert.IsType<WMLine>(WMControlTree.Find(Editor.Draft, "LINE")).Style.Transform;
            Assert.Equal(expected.X, transform.OffsetXPercent * line.ParentWidth * Canvas.Zoom / 100, 6);
            Assert.Equal(expected.Y, transform.OffsetYPercent * line.ParentHeight * Canvas.Zoom / 100, 6);
        }

        public (string Axis, double Offset, bool IsGap)[] Guides()
        {
            var paper = Canvas.ViewTransform.Transform(default(Point));
            return ((IEnumerable)NativeDesignerTestAccess.Field(Canvas, "snapGuides")).Cast<object>().Select(guide =>
            {
                var candidate = guide.GetType().GetProperty("Candidate")!.GetValue(guide)!;
                var type = candidate.GetType();
                var vertical = (bool)type.GetProperty("Vertical")!.GetValue(candidate)!;
                var position = (double)type.GetProperty("Position")!.GetValue(candidate)!;
                return (vertical ? "x" : "y", position - (vertical ? paper.X : paper.Y), type.GetProperty("Gap")!.GetValue(candidate) is not null);
            }).ToArray();
        }

        public async ValueTask DisposeAsync()
        {
            Canvas.CancelGesture();
            Editor.MarkSaved();
            await Window.RequestCloseAsync();
        }
    }
}
