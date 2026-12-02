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
    [AvaloniaFact]
    public async Task DesktopDrag_ShiftChangesTranslationOnlyOnceThePointerMoves()
    {
        const RawInputModifiers held = RawInputModifiers.LeftMouseButton;
        var travel = new Vector(33, 20);
        foreach (var (initialShift, continueMoving) in new[] { (false, false), (true, false), (false, true) })
        {
            await using var scene = await Scene.OpenAsync();
            scene.Canvas.SnappingEnabled = false;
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
            var step = 10 * scene.Canvas.Zoom;
            Vector Snap(Vector delta) => new(Math.Round(delta.X / step) * step, Math.Round(delta.Y / step) * step);
            var expected = initialShift ? Snap(travel) : travel;
            scene.AssertMovement(expected);
            var moved = Global.CanvasSerialize(scene.Editor.Draft);
            var preview = scene.Canvas.CurrentFrame;
            var metrics = scene.Renderer.Metrics!;
            Assert.Equal(before.CompositeCount, metrics.CompositeCount);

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
                expected = Snap(pointer - start);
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
            Assert.Equal(metrics.CompositeCount + 1, committedMetrics.CompositeCount);
            Assert.Equal(metrics.LayoutCount + 1, committedMetrics.LayoutCount);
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
        scene.Canvas.SnappingEnabled = false;
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var metrics = scene.Renderer.Metrics!;
        var start = scene.LineCenter();

        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseUp(start, MouseButton.Left);
        await scene.SettleAsync();
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(1, scene.Editor.HistoryCount);
        Assert.Equal(metrics.CompositeCount, scene.Renderer.Metrics!.CompositeCount);

        var movement = new Vector(34, 23);
        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseUp(start + movement, MouseButton.Left);
        await scene.SettleAsync();

        scene.AssertMovement(movement);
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
        scene.Canvas.SnappingEnabled = false;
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
        scene.Canvas.SnappingEnabled = false;
        var original = Global.CanvasSerialize(scene.Editor.Draft);
        var before = scene.Canvas.CurrentFrame!.Layers.Single().Bounds;
        var start = scene.LineCenter() + new Vector(before.Width * scene.Canvas.Zoom / 2, 0);
        var metrics = scene.Renderer.Metrics!;
        var terminal = start + new Vector(34, 23);

        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(start + new Vector(30, 20), RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();
        Assert.True(scene.Editor.IsTransactionActive);
        Assert.InRange((scene.VisibleLine.Width - before.Width) * scene.Canvas.Zoom, 28, 32);
        var first = scene.Renderer.Metrics!;
        Assert.Equal(metrics.LayoutCount, first.LayoutCount);
        Assert.Equal(metrics.LayerRasterCount, first.LayerRasterCount);
        Assert.Equal(metrics.CompositeCount, first.CompositeCount);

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
        Assert.InRange((after.Width - before.Width) * scene.Canvas.Zoom, 32, 36);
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
        Assert.Equal(previewMetrics.LayoutCount + 1, committedMetrics.LayoutCount);
        Assert.Equal(previewMetrics.LayerRasterCount + 1, committedMetrics.LayerRasterCount);
        Assert.Equal(previewMetrics.CompositeCount + 1, committedMetrics.CompositeCount);
        Assert.Equal(previewMetrics.EncodeCount, committedMetrics.EncodeCount);
        Assert.True(scene.Editor.Undo());
        Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));

        void AssertSize()
        {
            var resized = scene.VisibleLine;
            Assert.InRange((vertical ? resized.Height : resized.Width) * zoom, 2, length - 1);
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
            Assert.InRange(Math.Abs(fixedEndDelta * zoom), 0, .01);
            var model = Assert.IsType<WMLine>(WMControlTree.Find(scene.Editor.Draft, "LINE"));
            Assert.Equal(2, model.Thickness);
            Assert.True((vertical ? model.Style.Width : model.Style.Height).IsAuto);
            Assert.Equal(1, model.Style.Transform.ScaleX);
            Assert.Equal(1, model.Style.Transform.ScaleY);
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
        const double length = 8;
        var movement = new Vector(30, 18);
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
        var end = start + movement;

        scene.Window.MouseDown(start, MouseButton.Left);
        scene.Window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        await scene.SettleAsync();
        scene.Window.MouseUp(end, MouseButton.Left);
        await scene.SettleAsync();
        scene.AssertMovement(movement);
        Assert.Equal(length, DisplayLength(), 5);
        Assert.Equal(2, scene.Editor.HistoryCount);
        Assert.Equal(metrics.CompositeCount + 1, scene.Renderer.Metrics!.CompositeCount);
        Assert.Equal(metrics.LayoutCount + 1, scene.Renderer.Metrics.LayoutCount);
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

        public WMDesignBounds VisibleLine => ((WMDesignSceneLayer)typeof(TemplateCanvas)
            .GetMethod("SelectionLayer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(Canvas, null)!).Bounds;

        public Point LineCenter()
        {
            var line = Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "LINE").Bounds;
            return Canvas.TranslatePoint(Canvas.ViewTransform.Transform(new Point(line.X + line.Width / 2, line.Y + line.Height / 2)), Window)!.Value;
        }

        public void AssertMovement(Vector expected)
        {
            var line = Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "LINE").Bounds;
            var transform = Assert.IsType<WMLine>(WMControlTree.Find(Editor.Draft, "LINE")).Style.Transform;
            Assert.InRange(Math.Abs(expected.X - transform.OffsetXPercent * line.ParentWidth * Canvas.Zoom / 100), 0, 1);
            Assert.InRange(Math.Abs(expected.Y - transform.OffsetYPercent * line.ParentHeight * Canvas.Zoom / 100), 0, 1);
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
