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
using Watermark.Shared.Enums;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerNestedResizeTests
{
    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task NegativeRootLayer_DrawsUnderTheDesktopBaseAndRemainsInTheExport(
        bool transparentBase, bool logicalGroup)
    {
        var negative = new WMContainer
        {
            ID = "NEGATIVE", PNode = new(0, "0"),
            BackgroundColor = logicalGroup ? null : "#FF0000FF",
            Style = new() { Position = WMPosition.Absolute, ZIndex = -1,
                Left = WMStyleLength.Percent(25), Top = WMStyleLength.Percent(25),
                Width = WMStyleLength.Percent(30), Height = WMStyleLength.Percent(35) }
        };
        if (logicalGroup)
            negative.Controls.Add(new WMContainer
            {
                ID = "CHILD", PNode = new(0, negative.ID), BackgroundColor = "#FF0000FF",
                Style = new() { Position = WMPosition.Absolute, ZIndex = 3,
                    Width = WMStyleLength.Percent(100), Height = WMStyleLength.Percent(100) }
            });
        var positive = new WMContainer
        {
            ID = "POSITIVE", PNode = new(1, "0"), BackgroundColor = "#00AA00FF",
            Style = new() { Position = WMPosition.Absolute, ZIndex = 4,
                Left = WMStyleLength.Percent(45), Top = WMStyleLength.Percent(25),
                Width = WMStyleLength.Percent(35), Height = WMStyleLength.Percent(35) }
        };
        var document = new WMCanvas
        {
            Name = "画布底图层叠", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false },
            BackgroundColor = transparentBase ? "#0000FF80" : "#FFFFFFFF",
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 800, ReferenceHeight = 600 },
            Children = [negative, positive]
        };
        var window = NativeDesignerTestAccess.LegacyLayoutWindow(document);
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            canvas.SetZoom(.319);
            var frame = canvas.CurrentFrame!;
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var metrics = renderer.Metrics!;
            AssertPixels();
            var point = canvas.TranslatePoint(InCanvas(.35, .45), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(logicalGroup ? "CHILD" : "NEGATIVE", editor.SelectedControlId);
            AssertPixels();
            Assert.Equal(metrics, renderer.Metrics);
            Assert.Equal(1, editor.HistoryCount);
            Assert.False(editor.IsDirty);

            var exported = Assert.IsType<WMDesignRenderResult>(await renderer.FlushAsync());
            using var exportedPixels = SKBitmap.Decode(exported.ImageBytes);
            var exportPixel = exportedPixels.GetPixel((int)(exported.CanvasWidth * .35), (int)(exported.CanvasHeight * .45));
            Assert.InRange(exportPixel.Red, (byte)250, (byte)255);
            Assert.InRange(exportPixel.Green, (byte)0, (byte)5);
            Assert.InRange(exportPixel.Blue, (byte)0, (byte)5);
            var afterExport = renderer.Metrics!;
            Assert.Equal(metrics with { EncodeCount = metrics.EncodeCount + 1,
                EncodeElapsedMilliseconds = afterExport.EncodeElapsedMilliseconds }, afterExport);

            Point InCanvas(double x, double y) =>
                new Point(frame.CanvasWidth * x, frame.CanvasHeight * y).Transform(canvas.ViewTransform);

            void AssertPixels()
            {
                using var target = new RenderTargetBitmap(PixelSize.FromSize(canvas.Bounds.Size, 2));
                using (var context = target.CreateDrawingContext())
                using (context.PushTransform(Matrix.CreateScale(2, 2)))
                    canvas.Render(context);
                using var bytes = new MemoryStream();
                target.Save(bytes);
                using var pixels = SKBitmap.Decode(bytes.ToArray());
                var beneath = PixelAt(.35, .45);
                if (transparentBase)
                {
                    Assert.InRange(beneath.Red, (byte)126, (byte)128);
                    Assert.Equal(0, beneath.Green);
                    Assert.InRange(beneath.Blue, (byte)127, (byte)129);
                }
                else
                    Assert.Equal(SKColors.White, beneath);
                Assert.Equal(new SKColor(0, 170, 0), PixelAt(.50, .45));

                SKColor PixelAt(double x, double y)
                {
                    var point = InCanvas(x, y);
                    return pixels.GetPixel((int)(point.X * 2), (int)(point.Y * 2));
                }
            }
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaTheory]
    [InlineData(2, null, false, true)]
    [InlineData(3, null, false, false)]
    [InlineData(3, 1, false, true)]
    [InlineData(1, 3, false, false)]
    [InlineData(3, null, true, false)]
    public async Task DesktopSelection_UsesRootLayerOrderAtRestDuringResizeAndAfterRelease(
        int coverZ, int? groupZ, bool opaque, bool outlineInFront)
    {
        IWMControl selection = opaque
            ? new WMContainer { BackgroundColor = "#FAFAFAFF" }
            : new WMText
            {
                FontFamily = "Arial", FontSize = 4, EnableBorder = true, BorderPadding = 3, BorderWidth = 2,
                Exifs = [new() { Prefix = "Watermark V2" }]
            };
        selection.ID = "SELECTED";
        selection.PNode = new(0, "0");
        selection.Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20),
            Top = WMStyleLength.Percent(40), Width = WMStyleLength.Percent(48),
            Height = opaque ? WMStyleLength.Percent(10) : WMStyleLength.Auto() };
        var cover = new WMContainer
        {
            ID = "COVER", PNode = new(groupZ is null ? 1 : 0, groupZ is null ? "0" : "GROUP"),
            BackgroundColor = opaque ? "#FFFFFFFF" : "#FFFFFF32",
            ContainerProperties = new() { EnableGaussianBlur = !opaque, GaussianDeep = 13, EnableRadius = true, CornerRadius = 9 },
            Style = new() { Position = WMPosition.Absolute, ZIndex = coverZ, Left = WMStyleLength.Percent(24),
                Top = WMStyleLength.Percent(36), Width = WMStyleLength.Percent(32), Height = WMStyleLength.Percent(20) }
        };
        var document = new WMCanvas
        {
            Name = "选框叠放验收", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false },
            BackgroundColor = "#FFFFFFFF",
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
            Children = groupZ is null ? [selection, cover] : [selection, new WMContainer
            {
                ID = "GROUP", PNode = new(1, "0"), Controls = [cover],
                Style = new() { Position = WMPosition.Absolute, ZIndex = groupZ.Value, Width = WMStyleLength.Percent(100),
                    Height = WMStyleLength.Percent(100), Overflow = WMOverflow.Visible }
            }]
        };
        var window = NativeDesignerTestAccess.LegacyLayoutWindow(document);
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            canvas.SetZoom(.319);
            canvas.SnappingEnabled = false;
            editor.Select(selection.ID);
            var frame = canvas.CurrentFrame!;
            var bounds = FindBounds(canvas, selection.ID);
            if (groupZ is not null)
                Assert.Equal(WMDesignSceneCompositeMode.LogicalGroup, frame.Layers.Single(layer => layer.NodeId == "GROUP").CompositeMode);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var original = renderer.Metrics!;
            AssertOutline("idle");
            Assert.Equal(original, renderer.Metrics);

            var start = canvas.TranslatePoint(new Point(bounds.Width, bounds.Height)
                .Transform(Local(bounds) * canvas.ViewTransform), window)!.Value;
            var end = start + new Vector(0, 34);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            Assert.True(editor.IsTransactionActive);
            var held = renderer.Metrics!;
            AssertOutline("held");
            Assert.Equal(held, renderer.Metrics);

            window.MouseUp(end, MouseButton.Left);
            await Settled(window);
            Assert.Equal(2, editor.HistoryCount);
            AssertOutline("release");
            var released = renderer.Metrics!;
            Assert.Equal(original.DecodeCount, released.DecodeCount);
            Assert.Equal(original.EncodeCount, released.EncodeCount);
            Assert.Equal(held.LayoutCount, released.LayoutCount);
            Assert.Equal(held.LayerRasterCount, released.LayerRasterCount);
            Assert.Equal(held.CompositeCount, released.CompositeCount);

            void AssertOutline(string phase)
            {
                const double scale = 2;
                using var target = new RenderTargetBitmap(PixelSize.FromSize(canvas.Bounds.Size, scale));
                using (var context = target.CreateDrawingContext())
                using (context.PushTransform(Matrix.CreateScale(scale, scale)))
                    canvas.Render(context);
                using var bytes = new MemoryStream();
                target.Save(bytes);
                using var pixels = SKBitmap.Decode(bytes.ToArray());
                var inside = BluePixels(.30, .43);
                var outside = BluePixels(.57, .64);
                Assert.True(outside > 20, $"{phase}: {outside} outside pixels");
                Assert.True(outlineInFront ? inside > 50 : inside < 5, $"{phase}: {inside} inside pixels");

                int BluePixels(double startX, double endX)
                {
                    var top = new Point(frame.CanvasWidth * startX, bounds.Y).Transform(canvas.ViewTransform);
                    var right = new Point(frame.CanvasWidth * endX, bounds.Y).Transform(canvas.ViewTransform);
                    var count = 0;
                    for (var y = (int)((top.Y - 1.25) * scale); y <= (int)((top.Y + 1.25) * scale); y++)
                        for (var x = (int)(top.X * scale); x < (int)(right.X * scale); x++)
                        {
                            var pixel = pixels.GetPixel(x, y);
                            if (pixel is { Red: < 45, Green: > 85 and < 125, Blue: > 200 }) count++;
                        }
                    return count;
                }
            }
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    private static WMContainer FlowNode(string id, int order, double width, double height) => new()
    {
        ID = id, PNode = new(order, "PARENT"), BackgroundColor = "#50C878FF",
        Style = new()
        {
            Position = WMPosition.Static, Flex = WMFlex.None,
            Width = WMStyleLength.Percent(width), Height = WMStyleLength.Percent(height)
        }
    };

    [AvaloniaTheory]
    [InlineData(false, .319, 12, 61, 59.2212)]
    [InlineData(true, .319, 12, 41, 39.1319)]
    [InlineData(false, .22, 8, 42, 40.7753)]
    [InlineData(true, .22, 8, 28, 26.7243)]
    public async Task FlowLineResize_CommitsTheViewportStepAndReflowsTheFollowingLayer(
        bool vertical, double zoom, double travel, double heldLength, double committedLength)
    {
        var line = new WMLine
        {
            ID = "NODE", PNode = new(1, "PARENT"), Thickness = 3,
            Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal,
            Style = new() { Position = WMPosition.Static, Flex = WMFlex.None,
                Width = vertical ? WMStyleLength.Auto() : WMStyleLength.Percent(31.4),
                Height = vertical ? WMStyleLength.Percent(30.2) : WMStyleLength.Auto() }
        };
        var window = NativeDesignerTestAccess.LegacyLayoutWindow(CreateFlowDesign(line, vertical));
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("NODE");
            canvas.SetZoom(zoom);
            var original = Global.CanvasSerialize(editor.Draft);
            var before = FindBounds(canvas, "NODE");
            var sibling = FindBounds(canvas, "POST");
            var parent = FindBounds(canvas, "PARENT");
            var grip = vertical ? new Point(before.Width / 2, before.Height) : new Point(before.Width, before.Height / 2);
            var from = canvas.TranslatePoint(grip.Transform(Local(before) * Local(parent) * canvas.ViewTransform), window)!.Value;
            var to = from + (vertical ? new Vector(3, travel) : new Vector(travel, 3));
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var initial = renderer.Metrics!;

            window.MouseDown(from, MouseButton.Left);
            window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.Alt);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton | RawInputModifiers.Alt);
            await Settled(window);
            var moved = renderer.Metrics!;
            var prepared = canvas.CurrentFrame;
            Assert.Equal(initial.DecodeCount, moved.DecodeCount);
            Assert.Equal(initial.LayoutCount + 1, moved.LayoutCount);
            Assert.Equal(initial.CompositeCount + 1, moved.CompositeCount);
            Assert.Equal(initial.EncodeCount, moved.EncodeCount);
            var held = NativeDesignerTestAccess.Field(canvas, "resizePresentation");
            Assert.NotNull(held);
            var selection = Assert.IsType<WMDesignSceneLayer>(held.GetType().GetProperty("Selection")!.GetValue(held)).Bounds;
            Assert.Equal(heldLength, (vertical ? selection.Height : selection.Width) * zoom, 6);
            var after = FindBounds(canvas, "NODE");
            var following = FindBounds(canvas, "POST");
            Assert.InRange(Math.Abs(committedLength - (vertical ? after.Height : after.Width) * zoom), 0, .00006);
            Assert.Equal((before.X, before.Y), (after.X, after.Y));
            Assert.Equal(vertical ? before.Width : before.Height, vertical ? after.Width : after.Height, 6);
            Assert.Equal(vertical ? after.Height - before.Height : after.Width - before.Width,
                vertical ? following.Y - sibling.Y : following.X - sibling.X, 6);

            var draft = Global.CanvasSerialize(editor.Draft);
            window.MouseUp(to, MouseButton.Left, RawInputModifiers.Alt);
            window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
            await Settled(window);
            var released = canvas.CurrentFrame!;
            Assert.Equal(prepared!.BaseSurfaceKey, released.BaseSurfaceKey);
            Assert.Equal(prepared.Layers.Select(layer => layer.SurfaceKey), released.Layers.Select(layer => layer.SurfaceKey));
            var committed = renderer.Metrics!;
            Assert.True(committed.CacheHitCount >= moved.CacheHitCount);
            Assert.Equal(moved with { CacheHitCount = committed.CacheHitCount }, committed);
            Assert.Equal(draft, Global.CanvasSerialize(editor.Draft));
            var resized = Assert.IsType<WMLine>(WMControlTree.Find(editor.Draft, "NODE"));
            Assert.Equal(("PARENT", 1, WMPosition.Static), (resized.PNode!.PID, resized.PNode.SEQ, resized.Style.Position));
            Assert.Equal(3, resized.Thickness);
            Assert.True((vertical ? resized.Style.Width : resized.Style.Height).IsAuto);
            Assert.Equal(2, editor.HistoryCount);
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

    private static WMCanvas CreateFlowDesign(IWMControl node, bool vertical)
    {
        var document = CreateDesign(node);
        var parent = (WMContainer)document.Children[0];
        parent.Style.Width = WMStyleLength.Percent(500d / 1080 * 100);
        parent.Style.Height = WMStyleLength.Percent(320d / 810 * 100);
        parent.Style.FlexDirection = vertical ? Orientation.Vertical : Orientation.Horizontal;
        parent.Style.AlignItems = WMAlignItems.Start;
        parent.Style.Gap = .8;
        parent.Style.Padding = new WMThickness(.9);
        parent.Controls = [FlowNode("PRE", 0, 15, 17), node, FlowNode("POST", 2, 16, 17)];
        return document;
    }

    [AvaloniaTheory]
    [InlineData(.319, "e", 12, 0, 61, 17, -1.38483, -1.52669, false)]
    [InlineData(.319, "n", 0, -8, 49, 25, -4.12891, -8.71533, false)]
    [InlineData(.319, "se", 18, 0, 67, 13, -2.51905, -1.8557, false)]
    [InlineData(.319, "sw", -12, 3, 61, 22, -7.3292, 7.25076, false)]
    [InlineData(.319, "nw", -9, -7, 57, 22, -8.01054, -.530907, false)]
    [InlineData(.319, "se", 18, 13, 66, 26, -.555444, -2.38826, false)]
    [InlineData(.319, "ne", 13, -6, 57.111839, 24.312045, -2.0047, -8.98728, false)]
    [InlineData(.319, "se", 75, 50, 86.827523, 34.917865, .0333454, -4.60125, false)]
    [InlineData(.22, "se", 13, 8, 46, 17, -.567956, -1.65448, false)]
    [InlineData(.22, "e", 17, -9, 51, 12, -1.96759, -2.19803, false)]
    [InlineData(.319, "ne", 13, -6, 57.111839, 24.312045, -2.0047, -8.98728, true)]
    [InlineData(.319, "se", 18, 13, 66, 29, -.1273, -2.5368, true)]
    [InlineData(.319, "se", 75, 50, 86.827523, 34.917865, .0333454, -4.60125, true)]
    [InlineData(.22, "se", 13, 8, 50, 20, -.57232, -2.24711, true)]
    public async Task RotatedContainerResize_ProjectsTheLiveOriginIntoTheParentAxes(double zoom, string handle,
        int dx, int dy, double expectedWidth, double expectedHeight, double expectedOffsetX, double expectedOffsetY, bool snappingEnabled)
    {
        var node = CreateNode("container", null);
        node.Style.Left = WMStyleLength.Percent(45d / 340 * 100);
        node.Style.Top = WMStyleLength.Percent(55d / 210 * 100);
        node.Style.Width = WMStyleLength.Percent(152.432 / 340 * 100);
        node.Style.Transform = new() { Rotation = -18, ScaleX = .88, ScaleY = 1.12 };
        var document = CreateDesign(node);
        document.Children[0].Style.Transform = new() { Rotation = 24, ScaleX = 1.2, ScaleY = .82 };
        var window = NativeDesignerTestAccess.LegacyLayoutWindow(document);
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("NODE");
            canvas.SetZoom(zoom);
            canvas.SnappingEnabled = snappingEnabled;
            var before = FindBounds(canvas, "NODE");
            var initial = Global.CanvasSerialize(editor.Draft);
            var grip = handle switch
            {
                "e" => new Point(before.Width, before.Height / 2),
                "n" => new Point(before.Width / 2, 0),
                "ne" => new Point(before.Width, 0),
                "sw" => new Point(0, before.Height),
                "nw" => default,
                _ => new Point(before.Width, before.Height)
            };
            var parentView = Local(FindBounds(canvas, "PARENT")) * canvas.ViewTransform;
            var start = canvas.TranslatePoint(grip.Transform(Local(before) * parentView), window)!.Value;
            var end = start + new Vector(dx, dy);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var beforeDrag = renderer.Metrics!;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);

            var held = NativeDesignerTestAccess.Field(canvas, "resizePresentation");
            Assert.NotNull(held);
            var selection = Assert.IsType<WMDesignSceneLayer>(held.GetType().GetProperty("Selection")!.GetValue(held)).Bounds;
            Assert.Equal(expectedWidth, selection.Width * zoom, 6);
            Assert.Equal(expectedHeight, selection.Height * zoom, 6);
            Assert.InRange(Math.Abs((selection.X - before.X) * zoom - expectedOffsetX), 0, .001);
            Assert.InRange(Math.Abs((selection.Y - before.Y) * zoom - expectedOffsetY), 0, .001);

            var canonical = FindBounds(canvas, "NODE");
            Assert.Equal(selection.X, canonical.X, 7);
            Assert.Equal(selection.Y, canonical.Y, 7);
            if (handle.Length == 1)
            {
                Assert.Equal(handle == "e" ? before.Height : before.Width,
                    handle == "e" ? canonical.Height : canonical.Width, 7);
            }
            var prepared = renderer.Metrics!;
            Assert.Equal(beforeDrag.DecodeCount, prepared.DecodeCount);
            Assert.Equal(beforeDrag.LayoutCount + 1, prepared.LayoutCount);
            Assert.Equal(beforeDrag.LayerRasterCount + 1, prepared.LayerRasterCount);
            Assert.Equal(beforeDrag.CompositeCount + 1, prepared.CompositeCount);
            Assert.Equal(beforeDrag.EncodeCount, prepared.EncodeCount);
            window.MouseUp(end, MouseButton.Left);
            await Settled(window);
            Assert.Equal(canonical, FindBounds(canvas, "NODE"));
            Assert.Equal(prepared.LayoutCount, renderer.Metrics!.LayoutCount);
            Assert.Equal(prepared.LayerRasterCount, renderer.Metrics.LayerRasterCount);
            Assert.Equal(prepared.CompositeCount, renderer.Metrics.CompositeCount);
            Assert.Equal(2, editor.HistoryCount);
            Assert.True(editor.Undo());
            await Settled(window);
            Assert.Equal(initial, Global.CanvasSerialize(editor.Draft));
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaTheory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task DesktopContainerSideResize_CarriesParentLimitsThroughTheReturnDrag(bool horizontal, bool useAlt)
    {
        const double zoom = .319;
        var child = CreateNode("container", null);
        child.Style.Left = WMStyleLength.Percent(45d / 340 * 100);
        child.Style.Top = WMStyleLength.Percent(55d / 210 * 100);
        child.Style.Width = WMStyleLength.Percent(152.432 / 340 * 100);
        child.Style.Transform = new() { Rotation = -18, ScaleX = .88, ScaleY = 1.12 };
        var document = CreateDesign(child);
        document.Children[0].Style.Transform = new() { Rotation = 24, ScaleX = 1.2, ScaleY = .82 };
        var window = NativeDesignerTestAccess.LegacyLayoutWindow(document);
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("NODE");
            canvas.SetZoom(zoom);
            var original = Global.CanvasSerialize(editor.Draft);
            var before = FindBounds(canvas, "NODE");
            var grip = horizontal ? new Point(before.Width, before.Height / 2) : new Point(before.Width / 2, 0);
            var start = canvas.TranslatePoint(grip.Transform(
                Local(before) * Local(FindBounds(canvas, "PARENT")) * canvas.ViewTransform), window)!.Value;
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var metrics = renderer.Metrics!;
            var modifiers = useAlt ? RawInputModifiers.Alt : RawInputModifiers.None;

            // The final pointer location matches the first. Moveable still uses the corrections from the intermediate moves.
            (Vector Travel, double X, double Y, double Width, double Height)[] moves = (horizontal, useAlt) switch
            {
                (true, true) =>
                [
                    (new(15, 4), 12.75386, 15.79625, 63, 17),
                    (new(50, 8), 11.28321, 12.28793, 86.3003, 16.995),
                    (new(70, 10), 6.90333, 12.24726, 86, 17),
                    (new(-4, -1), 18.17954, 14.92132, 13, 17),
                    (new(15, 4), 18.01806, 21.54527, 31, 17)
                ],
                (true, false) =>
                [
                    (new(15, 4), 12.75386, 15.79625, 63, 17),
                    (new(50, 8), 11.28321, 12.28793, 86.3003, 16.995),
                    (new(70, 10), 6.90572, 9.66388, 67, 17),
                    (new(-4, -1), 19.59652, 18.340785, 8, 17),
                    (new(15, 4), 19.25229, 23.96771, 12, 17)
                ],
                _ =>
                [
                    (new(-3, -15), 7.01863, 7.5098, 49, 26),
                    (new(-5, -23), 7.69742, 7.5098, 49, 26),
                    (new(-8, -30), 12.49833, 7.5211, 48.9794, 26.4333),
                    (new(0, -8), 16.73755, 6.9231, 49, 8),
                    (new(-3, -15), 20.65908, 19.51857, 49, 12)
                ]
            };
            window.MouseDown(start, MouseButton.Left, modifiers);
            foreach (var (travel, x, y, width, height) in moves)
            {
                window.MouseMove(start + travel, RawInputModifiers.LeftMouseButton | modifiers);
                await Settled(window);

                var held = NativeDesignerTestAccess.Field(canvas, "resizePresentation");
                var preview = Assert.IsType<WMDesignSceneLayer>(held.GetType().GetProperty("Selection")!.GetValue(held)).Bounds;
                Assert.InRange(Math.Abs(preview.X * zoom - x), 0, .004);
                Assert.InRange(Math.Abs(preview.Y * zoom - y), 0, .004);
                Assert.InRange(Math.Abs(preview.Width * zoom - width), 0, .001);
                Assert.InRange(Math.Abs(preview.Height * zoom - height), 0, .001);
                var next = renderer.Metrics!;
                Assert.Equal(metrics.DecodeCount, next.DecodeCount);
                Assert.Equal(metrics.LayoutCount + 1, next.LayoutCount);
                Assert.Equal(metrics.LayerRasterCount + 1, next.LayerRasterCount);
                Assert.Equal(metrics.CompositeCount + 1, next.CompositeCount);
                Assert.Equal(metrics.EncodeCount, next.EncodeCount);
                window.MouseMove(start + travel, RawInputModifiers.LeftMouseButton | modifiers);
                await Settled(window);
                Assert.Equal(next, renderer.Metrics);
                metrics = next;
            }

            window.MouseUp(start + moves[^1].Travel, MouseButton.Left, modifiers);
            await Settled(window);
            var resized = FindBounds(canvas, "NODE");
            Assert.InRange(Math.Abs(resized.X * zoom - moves[^1].X), 0, .004);
            Assert.InRange(Math.Abs(resized.Y * zoom - moves[^1].Y), 0, .004);
            Assert.Equal(horizontal ? moves[^1].Width : moves[^1].Height, (horizontal ? resized.Width : resized.Height) * zoom, 6);
            Assert.Equal(horizontal ? before.Height : before.Width, horizontal ? resized.Height : resized.Width, 7);
            Assert.Equal((.88, 1.12, -18d), (resized.Transform.ScaleX, resized.Transform.ScaleY, resized.Transform.Rotation));
            Assert.Equal(2, editor.HistoryCount);
            var released = renderer.Metrics!;
            Assert.Equal(metrics with { CacheHitCount = released.CacheHitCount }, released);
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
    [InlineData("container")]
    [InlineData("logo")]
    [InlineData("horizontal-line")]
    [InlineData("vertical-line")]
    [InlineData("text-width")]
    public async Task ResizeBeyondParentEdge_ReusesTheDraftAndFrame(string kind)
    {
        var imagePath = kind == "logo" ? CreateLogo() : null;
        var node = CreateNode(kind, imagePath);
        var document = CreateDesign(node);
        var vertical = kind == "vertical-line";
        var corner = kind is "container" or "logo";
        var window = NativeDesignerTestAccess.LegacyLayoutWindow(document);
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("NODE");
            if (kind == "logo") Assert.True(editor.IsLogoAspectRatioLocked("NODE"));
            var before = FindBounds(canvas, "NODE");
            var parent = FindBounds(canvas, "PARENT");
            var original = Global.CanvasSerialize(editor.Draft);
            var x = before.X + before.Width * (vertical ? .5 : 1);
            var y = before.Y + before.Height * (vertical || corner ? 1 : .5);
            var start = canvas.TranslatePoint(new Point(parent.X + x, parent.Y + y).Transform(canvas.ViewTransform), window)!.Value;
            var direction = vertical ? new Vector(0, 1) : new Vector(1, 0);
            var cross = corner ? default : vertical ? new Vector(3, 0) : new Vector(0, 3);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + direction * 34 + cross, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var metrics = renderer.Metrics!;
            var frame = canvas.CurrentFrame;
            var clamped = Global.CanvasSerialize(editor.Draft);
            Assert.NotEqual(original, clamped);

            foreach (var distance in new[] { 48, 60, 72, 48 })
            {
                window.MouseMove(start + direction * distance + cross, RawInputModifiers.LeftMouseButton);
                await Settled(window);
                Assert.Same(frame, canvas.CurrentFrame);
                Assert.Equal(clamped, Global.CanvasSerialize(editor.Draft));
            }
            window.MouseUp(start + direction * 48 + cross, MouseButton.Left);
            await Settled(window);

            var updated = FindBounds(canvas, "NODE");
            var resized = WMControlTree.Find(editor.Draft, "NODE")!;
            var updatedParent = FindBounds(canvas, "PARENT");
            Assert.Equal((parent.X, parent.Y, parent.Width, parent.Height), (updatedParent.X, updatedParent.Y, updatedParent.Width, updatedParent.Height));
            Assert.Equal("PARENT", resized.PNode!.PID);
            Assert.Equal(clamped, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(metrics.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(metrics.LayoutCount, renderer.Metrics.LayoutCount);
            Assert.Equal(metrics.LayerRasterCount, renderer.Metrics.LayerRasterCount);
            Assert.Equal(metrics.CompositeCount, renderer.Metrics.CompositeCount);
            Assert.Equal(metrics.EncodeCount, renderer.Metrics.EncodeCount);
            Assert.Equal(2, editor.HistoryCount);
            Assert.Equal(before.X, updated.X, 3);
            Assert.Equal(before.Y, updated.Y, 3);
            if (vertical) Assert.Equal(parent.Height, updated.Y + updated.Height, 3);
            else Assert.Equal(parent.Width, updated.X + updated.Width, 3);
            if (kind == "container") Assert.Equal(before.Height, updated.Height, 6);
            if (kind == "logo") Assert.Equal(before.Width / before.Height, updated.Width / updated.Height, 6);
            if (resized is WMLine line)
            {
                Assert.Equal(3, line.Thickness);
                Assert.Equal(vertical ? before.Width : before.Height, vertical ? updated.Width : updated.Height, 6);
            }
            if (resized is WMText text)
            {
                Assert.Equal(4, text.FontSize);
                Assert.True(text.Style.Height.IsAuto);
            }
            Assert.True(editor.Undo());
            await Settled(window);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
            if (imagePath is not null) File.Delete(imagePath);
        }
    }

    [AvaloniaFact]
    public async Task DesktopBackdrop_UsesTheViewportClipAndReusesTheSceneWhenZooming()
    {
        var document = new WMCanvas
        {
            Name = "背景模糊裁切", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false },
            BackgroundColor = "#FFFFFFFF",
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1080, ReferenceHeight = 810 },
            Children =
            [
                new WMContainer { ID = "RED", PNode = new(0, "0"), BackgroundColor = "#FF0000FF", Style = Box(0, 30) },
                new WMContainer { ID = "BLACK", PNode = new(1, "0"), BackgroundColor = "#000000FF", Style = Box(50, 2) },
                new WMContainer
                {
                    ID = "PARENT", PNode = new(2, "0"), Style = Box(0, 100),
                    Controls = [new WMContainer
                    {
                        ID = "GLASS", PNode = new(0, "PARENT"), Style = Box(30, 40),
                        ContainerProperties = new() { EnableGaussianBlur = true, GaussianDeep = 32 }
                    }]
                }
            ]
        };
        var window = NativeDesignerTestAccess.LegacyLayoutWindow(document);
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select(null);
            var frame = canvas.CurrentFrame!;
            Assert.Equal(WMDesignSceneCompositeMode.Backdrop, frame.Layers.Single(layer => layer.NodeId == "GLASS").CompositeMode);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var original = renderer.Metrics;
            foreach (var zoom in new[] { .319, .22 })
            {
                canvas.SetZoom(zoom);
                using var image = CaptureArtwork(canvas);
                Assert.Equal(SKColors.Red, Sample(frame.CanvasWidth * .30, -5));
                Assert.Equal(SKColors.White, Sample(frame.CanvasWidth * .30, 4));
                Assert.InRange(Sample(frame.CanvasWidth * .51, 0).Green, 150, 245);

                SKColor Sample(double layoutX, double offsetDip)
                {
                    var point = new Point(layoutX, frame.CanvasHeight / 2d).Transform(canvas.ViewTransform);
                    return image.GetPixel((int)((point.X + offsetDip) * 2), (int)(point.Y * 2));
                }
            }
            Assert.Same(frame, canvas.CurrentFrame);
            Assert.Equal(original, renderer.Metrics);
            Assert.Equal(1, editor.HistoryCount);
        }
        finally
        {
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }

        static WMStyle Box(double left, double width) => new()
        {
            Position = WMPosition.Absolute, Left = WMStyleLength.Percent(left), Top = WMStyleLength.Percent(0),
            Width = WMStyleLength.Percent(width), Height = WMStyleLength.Percent(100), Overflow = WMOverflow.Visible
        };
    }

    private static SKBitmap CaptureArtwork(TemplateCanvas canvas)
    {
        using var target = new RenderTargetBitmap(PixelSize.FromSize(canvas.Bounds.Size, 2));
        using (var drawing = target.CreateDrawingContext())
        using (drawing.PushTransform(Matrix.CreateScale(2, 2)))
            canvas.Render(drawing);
        using var bytes = new MemoryStream();
        target.Save(bytes);
        return SKBitmap.Decode(bytes.ToArray());
    }

    private static string CreateLogo()
    {
        var path = Path.Combine(Path.GetTempPath(), $"watermark-boundary-{Guid.NewGuid():N}.png");
        using var image = new SKBitmap(24, 16);
        image.Erase(SKColors.Blue);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private static IWMControl CreateNode(string kind, string? imagePath)
    {
        IWMControl node = kind switch
        {
            "container" => new WMContainer { BackgroundColor = "#FFABCDEF" },
            "logo" => new WMLogo { Path = imagePath! },
            "horizontal-line" => new WMLine { Thickness = 3, Color = "#FF234567" },
            "vertical-line" => new WMLine { Thickness = 3, Color = "#FF234567", Orientation = Orientation.Vertical },
            "text-width" => new WMText { FontSize = 4, Exifs = [new() { Prefix = "Watermark V2" }] },
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        node.ID = "NODE";
        node.PNode = new(0, "PARENT");
        node.Style = new WMStyle
        {
            Position = WMPosition.Absolute, Left = WMStyleLength.Percent(15d / 340 * 100), Top = WMStyleLength.Percent(25d / 210 * 100),
            Width = kind == "vertical-line" ? WMStyleLength.Auto() : WMStyleLength.Percent(288d / 340 * 100),
            Height = kind switch
            {
                "horizontal-line" or "text-width" => WMStyleLength.Auto(),
                "vertical-line" => WMStyleLength.Percent(172d / 210 * 100),
                _ => WMStyleLength.Percent(52.432 / 210 * 100)
            }
        };
        return node;
    }

    private static WMCanvas CreateDesign(IWMControl node) => new()
    {
        Name = "嵌套节点边界", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF",
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
        Children = [new WMContainer
        {
            ID = "PARENT", PNode = new(0, "0"), Controls = [node],
            Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(24), Top = WMStyleLength.Percent(31),
                Width = WMStyleLength.Percent(340d / 1080 * 100), Height = WMStyleLength.Percent(210d / 810 * 100) }
        }]
    };

    private static WMDesignBounds FindBounds(TemplateCanvas canvas, string id) => canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == id).Bounds;

    private static Matrix Local(WMDesignBounds bounds) =>
        Matrix.CreateTranslation(-bounds.Width / 2, -bounds.Height / 2)
        * Matrix.CreateScale(bounds.Transform.ScaleX, bounds.Transform.ScaleY)
        * Matrix.CreateRotation(bounds.Transform.Rotation * Math.PI / 180)
        * Matrix.CreateTranslation(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);

    private static Task Settled(MainWindow window) => ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));
}
