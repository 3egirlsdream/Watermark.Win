using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerRotationTests
{
    // WebView2 at 200% system scaling, with a 900 × 640 DIP client area.
    [AvaloniaTheory]
    [InlineData(false, .319, 374.055084, 272.808594, 28, 15, false, 40.1805)]
    [InlineData(false, .319, 374.055084, 272.808594, -24, 12, true, -30)]
    [InlineData(false, .22, 389.970642, 281.902344, -26, 13, false, -38.5215)]
    [InlineData(true, .319, 382.662735, 267.908340, 28, 15, false, 20.5379)]
    [InlineData(true, .319, 382.662735, 267.908340, -24, 12, true, -45)]
    [InlineData(true, .22, 398.548660, 279.042374, -26, 13, false, -57.5839)]
    public async Task Rotation_UsesTheOriginalScreenHandleAndPointerAngle(
        bool transformed, double zoom, double gripX, double gripY, int dx, int dy, bool shift, double expected)
    {
        var window = NativeDesignerTestAccess.LegacyLayoutWindow(Design(transformed));
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("NODE");
            canvas.SetZoom(zoom);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var initial = renderer.Metrics!;
            var original = Global.CanvasSerialize(editor.Draft);
            var grip = new Point(gripX, gripY);
            AssertGripColor(canvas, grip, window);

            var start = new Point(Math.Round(grip.X), Math.Round(grip.Y));
            var end = start + new Vector(dx, dy);
            var modifiers = shift ? RawInputModifiers.Shift : RawInputModifiers.None;
            window.MouseDown(start, MouseButton.Left, modifiers);
            window.MouseMove(end, modifiers | RawInputModifiers.LeftMouseButton);
            await Settled(window);
            var rotated = Global.CanvasSerialize(editor.Draft);
            var drawing = canvas.CurrentFrame;
            if (shift)
            {
                end += new Vector(.02, .02);
                window.MouseMove(end, modifiers | RawInputModifiers.LeftMouseButton);
                await Settled(window);
                Assert.Same(drawing, canvas.CurrentFrame);
                Assert.Equal(rotated, Global.CanvasSerialize(editor.Draft));
            }
            window.MouseUp(end, MouseButton.Left, modifiers);
            await Settled(window);

            var parent = Assert.IsType<WMContainer>(Assert.Single(editor.Draft.Children));
            var node = Assert.IsType<WMContainer>(Assert.Single(parent.Controls));
            Assert.InRange(Math.Abs(node.Style.Transform.Rotation - expected), 0, .02);
            Assert.Equal((transformed ? .88 : 1, transformed ? 1.12 : 1),
                (node.Style.Transform.ScaleX, node.Style.Transform.ScaleY));
            Assert.Equal((0d, 0d), (node.Style.Transform.OffsetXPercent, node.Style.Transform.OffsetYPercent));
            Assert.Equal(transformed ? 24 : 0, parent.Style.Transform.Rotation);
            Assert.Equal("PARENT", node.PNode!.PID);
            Assert.Equal(rotated, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(2, editor.HistoryCount);
            Assert.True(canvas.CurrentFrame!.IsExact);
            Assert.Equal(initial.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(initial.LayoutCount, renderer.Metrics.LayoutCount);
            Assert.Equal(initial.EncodeCount, renderer.Metrics.EncodeCount);
            Assert.True(editor.Undo());
            await Settled(window);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.True(editor.Redo());
            await Settled(window);
            Assert.Equal(rotated, Global.CanvasSerialize(editor.Draft));
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task TransformGestureMovesCachedArtworkBeforeAuthoritativeRender(bool rotate, bool cancel)
    {
        var window = rotate
            ? new MainWindow(AbsoluteRedLayerDesign()) { Width = 900, Height = 640, MinWidth = 900 }
            : NativeDesignerTestAccess.LegacyLayoutWindow(AbsoluteRedLayerDesign());
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            canvas.SetZoom(.319);
            canvas.SnappingEnabled = false;
            editor.Select(null);
            window.MouseMove(default);
            var unselectedArtwork = RedArtwork(canvas);
            editor.Select("NODE");
            var initial = canvas.CurrentFrame!;
            var bounds = Assert.Single(initial.Layers).Bounds;
            var preview = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var metrics = preview.Metrics!;
            var config = Global.CanvasSerialize(editor.Draft);
            var artwork = RedArtwork(canvas);
            var center = ToWindow(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
            var from = rotate ? center - new Vector(0, bounds.Height * canvas.Zoom / 2 + 40) : center;
            window.MouseDown(from, MouseButton.Left);
            Assert.True(editor.IsTransactionActive);
            var destination = from;
            var preparedFrame = initial;
            var preparedMetrics = metrics;
            var renderGate = (SemaphoreSlim)NativeDesignerTestAccess.Field(preview, "gate");
            foreach (var step in new[] { .5, 1 })
            {
                destination = rotate
                    ? center + (Vector)Matrix.CreateRotation(step * Math.PI / 2).Transform((Point)(from - center))
                    : from + new Vector(step * 48, 0);
                await renderGate.WaitAsync();
                try
                {
                    window.MouseMove(destination, RawInputModifiers.LeftMouseButton);
                    Assert.Same(preparedFrame, canvas.CurrentFrame);
                    Assert.Equal(1, editor.HistoryCount);
                    var moved = RedArtwork(canvas);
                    if (rotate)
                    {
                        Assert.True(moved.Height > artwork.Height);
                        Assert.InRange(((Vector)(moved.Center - artwork.Center)).Length, 0, 2);
                    }
                    else
                    {
                        Assert.InRange(moved.X - artwork.X, step * 48 - 1, step * 48 + 1);
                        Assert.InRange(moved.Center.Y - artwork.Center.Y, -1, 1);
                        Assert.Equal(0, Assert.Single(editor.Draft.Children).Style.Transform.OffsetYPercent, 6);
                    }
                }
                finally { renderGate.Release(); }
                await Settled(window);
                if (!rotate && step == .5)
                {
                    preparedFrame = canvas.CurrentFrame!;
                    preparedMetrics = preview.Metrics!;
                    Assert.Equal(metrics.CompositeCount + 1, preparedMetrics.CompositeCount);
                }
                Assert.Same(preparedFrame, canvas.CurrentFrame);
                Assert.Equal(preparedMetrics, preview.Metrics);
            }

            if (cancel) canvas.CancelGesture();
            else window.MouseUp(destination, MouseButton.Left);
            await Settled(window);
            Assert.False(editor.IsTransactionActive);
            Assert.Equal(cancel ? 1 : 2, editor.HistoryCount);
            Assert.Equal(preparedMetrics.CompositeCount + 1, preview.Metrics!.CompositeCount);
            Assert.Equal(metrics.DecodeCount, preview.Metrics.DecodeCount);
            Assert.Equal(metrics.EncodeCount, preview.Metrics.EncodeCount);
            if (!cancel)
            {
                Assert.NotSame(initial, canvas.CurrentFrame);
                Assert.True(editor.Undo());
                await Settled(window);
            }
            Assert.Equal(config, Global.CanvasSerialize(editor.Draft));
            editor.Select(null);
            window.MouseMove(default);
            Assert.Equal(unselectedArtwork, RedArtwork(canvas));

            Point ToWindow(Point p) => canvas.TranslatePoint(p.Transform(canvas.ViewTransform), window)!.Value;
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DragBackToStartRestoresAuthoritativeFrameAndAllowsAnotherDrag(bool intermediatePublished)
    {
        var window = NativeDesignerTestAccess.LegacyLayoutWindow(AbsoluteRedLayerDesign());
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            canvas.SetZoom(.319);
            canvas.SnappingEnabled = false;
            editor.Select("NODE");

            var bounds = Assert.Single(canvas.CurrentFrame!.Layers).Bounds;
            var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
            var start = canvas.TranslatePoint(center.Transform(canvas.ViewTransform), window)!.Value;
            var moved = start + new Vector(24, 0);
            var original = Global.CanvasSerialize(editor.Draft);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var metrics = renderer.Metrics!;
            var gate = (SemaphoreSlim)NativeDesignerTestAccess.Field(renderer, "gate");
            if (!intermediatePublished) await gate.WaitAsync();
            try
            {
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(moved, RawInputModifiers.LeftMouseButton);
                Assert.NotEqual(original, Global.CanvasSerialize(editor.Draft));
                if (intermediatePublished)
                {
                    await Settled(window);
                    Assert.True(Assert.Single(canvas.CurrentFrame!.Layers).Bounds.Transform.OffsetXPercent
                        > bounds.Transform.OffsetXPercent);
                }
                window.MouseMove(start, RawInputModifiers.LeftMouseButton);
                window.MouseUp(start, MouseButton.Left);
            }
            finally
            {
                if (!intermediatePublished) gate.Release();
            }

            Assert.False(editor.IsTransactionActive);
            Assert.Equal(1, editor.HistoryCount);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            await Settled(window);
            Assert.True(canvas.CurrentFrame!.IsExact);
            var restored = Assert.Single(canvas.CurrentFrame.Layers).Bounds;
            Assert.Equal(bounds.Transform.OffsetXPercent, restored.Transform.OffsetXPercent);
            Assert.Equal(bounds.Transform.OffsetYPercent, restored.Transform.OffsetYPercent);
            Assert.Equal(metrics.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(metrics.EncodeCount, renderer.Metrics.EncodeCount);

            window.MouseDown(start, MouseButton.Left);
            Assert.True(editor.IsTransactionActive);
            window.MouseMove(moved, RawInputModifiers.LeftMouseButton);
            window.MouseUp(moved, MouseButton.Left);
            await Settled(window);
            Assert.Equal(2, editor.HistoryCount);
            Assert.True(Assert.Single(canvas.CurrentFrame!.Layers).Bounds.Transform.OffsetXPercent
                > bounds.Transform.OffsetXPercent);
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public Task DragCanRestartWhenTheFinalFrameIsPublishedDuringTransactionEnd(bool returnToStart) =>
        VerifyDragCanRestartAfterEarlyRenderResult(returnToStart, fails: false);

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public Task DragCanRestartWhenTheFinalFrameFailsDuringTransactionEnd(bool returnToStart) =>
        VerifyDragCanRestartAfterEarlyRenderResult(returnToStart, fails: true);

    private static async Task VerifyDragCanRestartAfterEarlyRenderResult(bool returnToStart, bool fails)
    {
        var editor = WMTemplateEditorState.Create(AbsoluteRedLayerDesign(), trackDefaultPrimary: false, upgradeLayoutToV3: false);
        await using var renderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()),
            retainNativePresentation: true);
        using var canvas = new TemplateCanvas { Editor = editor, DesktopDesignerViewport = true, SnappingEnabled = false };
        var window = new global::Avalonia.Controls.Window { Width = 620, Height = 550, Content = canvas };
        window.Show();
        try
        {
            using var initial = Assert.IsType<WMNativeDesignFrame>(
                await renderer.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial()));
            canvas.Present(initial, editor.CurrentRevision);
            canvas.SetZoom(.319);
            editor.Select("NODE");
            var bounds = Assert.Single(initial.Frame.Layers).Bounds;
            var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
            var start = canvas.TranslatePoint(center.Transform(canvas.ViewTransform), window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Vector(24, 0), RawInputModifiers.LeftMouseButton);
            Assert.True(canvas.DefersLayerTransformRender);

            using var middle = Assert.IsType<WMNativeDesignFrame>(
                await renderer.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial()));
            canvas.Present(middle, editor.CurrentRevision);
            var end = returnToStart ? start : start + new Vector(48, 0);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);

            // Stage the render result, then publish it inside the transaction-end
            // event to exercise completion without relying on worker timing.
            using var final = fails ? null : Assert.IsType<WMNativeDesignFrame>(
                await renderer.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial()));
            void PublishFinalFrame(WMTemplateChangeSet change)
            {
                Assert.Equal(returnToStart ? WMTemplateChangePhase.Cancel : WMTemplateChangePhase.Commit, change.Phase);
                if (final is null) canvas.EndFailedPresentation();
                else canvas.Present(final, change.Revision);
            }

            editor.DetailedChanged += PublishFinalFrame;
            try { window.MouseUp(end, MouseButton.Left); }
            finally { editor.DetailedChanged -= PublishFinalFrame; }
            Assert.Same(final?.Frame ?? middle.Frame, canvas.CurrentFrame);
            Assert.Equal(returnToStart ? 1 : 2, editor.HistoryCount);
            Assert.False(editor.IsTransactionActive);

            var nextStart = fails ? start + new Vector(24, 0) : end;
            window.MouseDown(nextStart, MouseButton.Left);
            Assert.True(editor.IsTransactionActive);
            window.MouseUp(nextStart, MouseButton.Left);
            Assert.False(editor.IsTransactionActive);
        }
        finally { window.Close(); }
    }

    private static WMCanvas AbsoluteRedLayerDesign()
    {
        var document = Design(false);
        document.Children = [new WMContainer
        {
            ID = "NODE", PNode = new(0, "0"), BackgroundColor = "#FA120DFF",
            Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(22), Top = WMStyleLength.Percent(36),
                Width = WMStyleLength.Percent(28), Height = WMStyleLength.Percent(11) }
        }];
        return document;
    }

    private static Rect RedArtwork(TemplateCanvas canvas)
    {
        const double scale = 2;
        using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(canvas.Bounds.Size, scale));
        using (var context = bitmap.CreateDrawingContext())
        using (context.PushTransform(Matrix.CreateScale(scale, scale))) canvas.Render(context);
        using var data = new MemoryStream();
        bitmap.Save(data);
        data.Position = 0;
        using var pixels = SKBitmap.Decode(data);
        var left = pixels.Width;
        var top = pixels.Height;
        var right = -1;
        var bottom = -1;
        for (var y = 0; y < pixels.Height; y++)
        for (var x = 0; x < pixels.Width; x++)
        {
            if (pixels.GetPixel(x, y) is not { Red: > 220, Green: < 44, Blue: < 42 }) continue;
            left = Math.Min(left, x); top = Math.Min(top, y);
            right = Math.Max(right, x); bottom = Math.Max(bottom, y);
        }
        Assert.True(right >= left && bottom >= top);
        return new Rect(left / scale, top / scale, (right - left + 1) / scale, (bottom - top + 1) / scale);
    }

    private static void AssertGripColor(TemplateCanvas canvas, Point clientGrip, MainWindow window)
    {
        var grip = window.TranslatePoint(clientGrip, canvas)!.Value;
        const double scale = 2;
        using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(canvas.Bounds.Size, scale));
        using (var context = bitmap.CreateDrawingContext())
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            canvas.Render(context);
        using var data = new MemoryStream();
        bitmap.Save(data);
        data.Position = 0;
        using var pixels = SKBitmap.Decode(data);
        Assert.Equal(new SKColor(23, 105, 224), pixels.GetPixel((int)(grip.X * scale), (int)(grip.Y * scale)));
    }

    private static WMCanvas Design(bool transformed) => new()
    {
        Name = "旋转手柄验收", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF",
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
        Children = [new WMContainer
        {
            ID = "PARENT", PNode = new(0, "0"),
            Style = new()
            {
                Position = WMPosition.Absolute, Left = WMStyleLength.Percent(24), Top = WMStyleLength.Percent(31),
                Width = WMStyleLength.Percent(340d / 1080 * 100), Height = WMStyleLength.Percent(210d / 810 * 100),
                Transform = transformed ? new() { Rotation = 24, ScaleX = 1.2, ScaleY = .82 } : new()
            },
            Controls = [new WMContainer
            {
                ID = "NODE", PNode = new(0, "PARENT"), BackgroundColor = "#FFABCDEF",
                Style = new()
                {
                    Position = WMPosition.Absolute, Left = WMStyleLength.Percent(45d / 340 * 100),
                    Top = WMStyleLength.Percent(55d / 210 * 100), Width = WMStyleLength.Percent(152.432 / 340 * 100),
                    Height = WMStyleLength.Percent(52.432 / 210 * 100),
                    Transform = transformed ? new() { Rotation = -18, ScaleX = .88, ScaleY = 1.12 } : new()
                }
            }]
        }]
    };

    private static Task Settled(MainWindow window) =>
        ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));
}
