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
    [InlineData(false, false, false, 27, 165)]
    [InlineData(true, false, false, 23, 126)]
    [InlineData(false, true, true, 27, 165)]
    public async Task LineResize_StepsTheLiveLengthAndKeepsTheOriginalRasterUntilRelease(
        bool vertical, bool isolated, bool cancel, int travel, double expectedLength)
    {
        var line = new WMLine
        {
            ID = "LINE", PNode = new(0, isolated ? "PARENT" : "0"), Thickness = 2,
            Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal,
            Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(40),
                Width = vertical ? WMStyleLength.Auto() : WMStyleLength.Percent(40),
                Height = vertical ? WMStyleLength.Percent(40) : WMStyleLength.Auto() }
        };
        var document = new WMCanvas
        {
            Name = "分割线实时拖动", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
            Children = isolated ? [new WMContainer
            {
                ID = "PARENT", PNode = new(0, "0"), BackgroundColor = "#DFF0FFFF", Controls = [line],
                Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(100),
                    Height = WMStyleLength.Percent(100), Overflow = WMOverflow.Hidden }
            }] : [line]
        };
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("LINE");
            const double zoom = .319;
            canvas.SetZoom(zoom);
            canvas.SnappingEnabled = false;
            var original = Global.CanvasSerialize(editor.Draft);
            var originalFrame = canvas.CurrentFrame!;
            var layer = Assert.Single(originalFrame.Layers, item => item.NodeId == "LINE");
            Assert.Equal(!isolated, layer.HasSurface);
            var bounds = layer.Bounds;
            var grip = vertical ? new Point(bounds.Width / 2, bounds.Height) : new Point(bounds.Width, bounds.Height / 2);
            var parent = isolated ? Local(FindBounds(canvas, "PARENT")) : Matrix.Identity;
            var start = canvas.TranslatePoint(grip.Transform(Local(bounds) * parent * canvas.ViewTransform), window)!.Value;
            var end = start + (vertical ? new Vector(3, travel) : new Vector(travel, 4));
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var initialMetrics = renderer.Metrics!;

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            var preparedFrame = canvas.CurrentFrame;
            var exact = FindBounds(canvas, "LINE");
            var startingLength = (vertical ? bounds.Height : bounds.Width) * zoom;
            Assert.Equal(startingLength + travel, (vertical ? exact.Height : exact.Width) * zoom, 5);
            Assert.Equal(bounds.X, exact.X, 6);
            Assert.Equal(bounds.Y, exact.Y, 6);
            var held = NativeDesignerTestAccess.Field(canvas, "resizePresentation");
            Assert.NotNull(held);
            Assert.Same(originalFrame, held.GetType().GetProperty("Frame")!.GetValue(held));
            Assert.Same(layer, held.GetType().GetProperty("OriginalLayer")!.GetValue(held));
            var shown = Assert.IsType<WMDesignSceneLayer>(held.GetType().GetProperty("Selection")!.GetValue(held)).Bounds;
            Assert.Equal(expectedLength, (vertical ? shown.Height : shown.Width) * zoom, 5);
            Assert.Equal(bounds.X, shown.X, 6);
            Assert.Equal(bounds.Y, shown.Y, 6);
            Assert.Equal(vertical ? bounds.Width : bounds.Height, vertical ? shown.Width : shown.Height, 6);
            Assert.Equal(!isolated, held.GetType().GetProperty("Artwork")!.GetValue(held) is not null);
            var matrix = Assert.IsType<Matrix>(held.GetType().GetProperty("ArtworkTransform")!.GetValue(held));
            Assert.Equal(isolated || vertical ? 1 : shown.Width / bounds.Width, matrix.M11, 6);
            Assert.Equal(isolated || !vertical ? 1 : shown.Height / bounds.Height, matrix.M22, 6);

            var prepared = renderer.Metrics!;
            Assert.Equal(initialMetrics.DecodeCount, prepared.DecodeCount);
            Assert.Equal(initialMetrics.LayoutCount + 1, prepared.LayoutCount);
            Assert.Equal(initialMetrics.LayerRasterCount + 1, prepared.LayerRasterCount);
            Assert.Equal(initialMetrics.CompositeCount + 1, prepared.CompositeCount);
            Assert.Equal(initialMetrics.EncodeCount, prepared.EncodeCount);
            var liveDraft = Global.CanvasSerialize(editor.Draft);
            end += vertical ? new Vector(2, 0) : new Vector(0, 2);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            Assert.Equal(liveDraft, Global.CanvasSerialize(editor.Draft));
            Assert.Same(preparedFrame, canvas.CurrentFrame);
            Assert.Equal(prepared, renderer.Metrics);
            Assert.Equal(1, editor.HistoryCount);

            if (cancel) canvas.CancelGesture();
            else window.MouseUp(end, MouseButton.Left);
            await Settled(window);
            Assert.False(editor.IsTransactionActive);
            Assert.Equal(cancel ? 1 : 2, editor.HistoryCount);
            var released = Assert.IsType<WMLine>(WMControlTree.Find(editor.Draft, "LINE"));
            Assert.Equal(2, released.Thickness);
            Assert.True((vertical ? released.Style.Width : released.Style.Height).IsAuto);
            if (!cancel)
            {
                Assert.Equal(liveDraft, Global.CanvasSerialize(editor.Draft));
                Assert.Equal(prepared.CompositeCount, renderer.Metrics!.CompositeCount);
                Assert.Equal(prepared.LayerRasterCount, renderer.Metrics.LayerRasterCount);
                Assert.True(editor.Undo());
                await Settled(window);
            }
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
    [InlineData("se", 20, -18, false, false, false)]
    [InlineData("e", 17, 3, false, false, true)]
    [InlineData("n", 3, -9, false, false, false)]
    [InlineData("se", 20, 0, true, false, false)]
    [InlineData("se", 20, -18, false, true, false)]
    public async Task LogoResize_ShowsTheOriginalRasterUntilRelease(
        string handle, int dx, int dy, bool locked, bool isolated, bool cancel)
    {
        var imagePath = CreateLogo();
        var logo = new WMLogo
        {
            ID = "LOGO", PNode = new(0, isolated ? "PARENT" : "0"), Path = imagePath,
            Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(24),
                Top = WMStyleLength.Percent(31), Width = WMStyleLength.Percent(350d / 1080 * 100),
                Height = WMStyleLength.Percent(210d / 810 * 100) }
        };
        var document = new WMCanvas
        {
            Name = "Logo 实时缩放", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
            Children = isolated ? [new WMContainer
            {
                ID = "PARENT", PNode = new(0, "0"), BackgroundColor = "#DFF0FFFF", Controls = [logo],
                Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(100),
                    Height = WMStyleLength.Percent(100), Overflow = WMOverflow.Hidden }
            }] : [logo]
        };
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("LOGO");
            editor.SetLogoAspectRatioLocked("LOGO", locked);
            const double zoom = .319;
            canvas.SetZoom(zoom);
            canvas.SnappingEnabled = false;
            var original = Global.CanvasSerialize(editor.Draft);
            var initialFrame = canvas.CurrentFrame!;
            var layer = Assert.Single(initialFrame.Layers, item => item.NodeId == "LOGO");
            Assert.Equal(!isolated, layer.HasSurface);
            var bounds = layer.Bounds;
            var grip = handle switch
            {
                "e" => new Point(bounds.Width, bounds.Height / 2),
                "n" => new Point(bounds.Width / 2, 0),
                _ => new Point(bounds.Width, bounds.Height)
            };
            var parent = isolated ? Local(FindBounds(canvas, "PARENT")) : Matrix.Identity;
            var start = canvas.TranslatePoint(grip.Transform(Local(bounds) * parent * canvas.ViewTransform), window)!.Value;
            var end = start + new Vector(dx, dy);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var initialMetrics = renderer.Metrics!;

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);

            var held = NativeDesignerTestAccess.Field(canvas, "resizePresentation");
            Assert.NotNull(held);
            var originalLayer = Assert.IsType<WMDesignSceneLayer>(held.GetType().GetProperty("OriginalLayer")!.GetValue(held));
            Assert.Same(layer, originalLayer);
            var shown = Assert.IsType<WMDesignSceneLayer>(held.GetType().GetProperty("Selection")!.GetValue(held)).Bounds;
            var matrix = Assert.IsType<Matrix>(held.GetType().GetProperty("ArtworkTransform")!.GetValue(held));
            var exact = FindBounds(canvas, "LOGO");
            Assert.Equal(!isolated, held.GetType().GetProperty("Artwork")!.GetValue(held) is not null);
            Assert.Same(initialFrame, held.GetType().GetProperty("Frame")!.GetValue(held));
            Assert.NotSame(initialFrame, canvas.CurrentFrame);
            Assert.Equal(isolated ? 1 : shown.Width / bounds.Width, matrix.M11, 6);
            Assert.Equal(isolated ? 1 : shown.Height / bounds.Height, matrix.M22, 6);
            switch (handle)
            {
                case "e":
                    Assert.Equal((129d, 67d), (Math.Round(shown.Width * zoom, 5), Math.Round(shown.Height * zoom, 5)));
                    Assert.Equal(bounds.Height, exact.Height, 7);
                    Assert.Equal(bounds.Y + bounds.Height / 2, shown.Y + shown.Height / 2, 7);
                    break;
                case "n":
                    Assert.Equal((112d, 76d), (Math.Round(shown.Width * zoom, 5), Math.Round(shown.Height * zoom, 5)));
                    Assert.Equal(bounds.Width, exact.Width, 7);
                    Assert.Equal(bounds.X + bounds.Width / 2, shown.X + shown.Width / 2, 7);
                    break;
                default:
                    if (locked) Assert.Equal(bounds.Width / bounds.Height, shown.Width / shown.Height, 7);
                    else Assert.Equal((132d, 49d), (Math.Round(shown.Width * zoom, 5), Math.Round(shown.Height * zoom, 5)));
                    break;
            }
            Assert.True(editor.IsTransactionActive);
            Assert.Equal(1, editor.HistoryCount);
            var prepared = renderer.Metrics!;
            Assert.Equal(initialMetrics.DecodeCount, prepared.DecodeCount);
            Assert.Equal(initialMetrics.LayoutCount + 1, prepared.LayoutCount);
            Assert.Equal(initialMetrics.LayerRasterCount + 1, prepared.LayerRasterCount);
            Assert.Equal(initialMetrics.CompositeCount + 1, prepared.CompositeCount);
            Assert.Equal(initialMetrics.EncodeCount, prepared.EncodeCount);

            if (cancel) canvas.CancelGesture();
            else window.MouseUp(end, MouseButton.Left);
            await Settled(window);
            Assert.False(editor.IsTransactionActive);
            Assert.Equal(cancel ? 1 : 2, editor.HistoryCount);
            if (!cancel)
            {
                Assert.Equal(exact, FindBounds(canvas, "LOGO"));
                var released = renderer.Metrics!;
                Assert.InRange(released.CacheHitCount, prepared.CacheHitCount, prepared.CacheHitCount + 1);
                Assert.Equal(prepared with { CacheHitCount = released.CacheHitCount }, released);
                Assert.True(editor.Undo());
                await Settled(window);
            }
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
            File.Delete(imagePath);
        }
    }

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
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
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
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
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

    [AvaloniaTheory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    public async Task TextCornerResize_ShowsTheLiveBoxOverTheOriginalSceneUntilRelease(
        bool isolated, bool cancel, bool withBackdrop)
    {
        var text = new WMText
        {
            ID = "TEXT", PNode = new(0, isolated ? "PARENT" : "0"), FontFamily = "Arial", FontSize = 4,
            EnableBorder = true, BorderPadding = 3, BorderWidth = 2,
            Exifs = [new() { Prefix = "Watermark V2" }],
            Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20),
                Top = WMStyleLength.Percent(40), Width = WMStyleLength.Percent(48) }
        };
        var document = new WMCanvas
        {
            Name = "文字角点实时缩放", LayoutSchemaVersion = 2, ImageProperties = new() { Show = false },
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
            Children = isolated ? [new WMContainer
            {
                ID = "PARENT", PNode = new(0, "0"), BackgroundColor = "#DFF0FFFF", Controls = [text],
                Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(15),
                    Top = WMStyleLength.Percent(20), Width = WMStyleLength.Percent(70),
                    Height = WMStyleLength.Percent(55), Overflow = WMOverflow.Hidden }
            }] : [text]
        };
        if (withBackdrop)
        {
            document.BackgroundColor = "#FFFFFFFF";
            document.Children.Add(new WMContainer
            {
                ID = "GLASS", PNode = new(1, "0"), BackgroundColor = "#DFF0FF40",
                ContainerProperties = new() { EnableGaussianBlur = true, GaussianDeep = 13, EnableRadius = true, CornerRadius = 12 },
                Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(24),
                    Top = WMStyleLength.Percent(37), Width = WMStyleLength.Percent(32),
                    Height = WMStyleLength.Percent(18), ZIndex = 1 }
            });
            document.Children.Add(new WMContainer
            {
                ID = "STRIPE", PNode = new(2, "0"), BackgroundColor = "#000000FF",
                Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(38),
                    Top = WMStyleLength.Percent(35), Width = WMStyleLength.Percent(2), Height = WMStyleLength.Percent(25) }
            });
        }
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("TEXT");
            const double zoom = .319;
            canvas.SetZoom(zoom);
            canvas.SnappingEnabled = false;
            var frame = canvas.CurrentFrame!;
            var layer = Assert.Single(frame.Layers, item => item.NodeId == "TEXT");
            Assert.Equal(!isolated, layer.HasSurface);
            if (isolated) Assert.True(frame.Layers.Single(item => item.NodeId == "PARENT").HasSurface);
            if (withBackdrop)
            {
                var glass = Assert.Single(frame.Layers, item => item.NodeId == "GLASS");
                Assert.True(glass.HasSurface);
                Assert.Equal(WMDesignSceneCompositeMode.Backdrop, glass.CompositeMode);
            }
            var bounds = layer.Bounds;
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var startMetrics = renderer.Metrics!;
            var original = Global.CanvasSerialize(editor.Draft);
            var parent = isolated ? Local(FindBounds(canvas, "PARENT")) : Matrix.Identity;
            var corner = cancel ? default : new Point(bounds.Width, bounds.Height);
            var start = canvas.TranslatePoint(corner.Transform(Local(bounds) * parent * canvas.ViewTransform), window)!.Value;
            var travel = cancel ? 27 : 34;
            var inset = 2d * (text.BorderWidth + text.BorderPadding) * frame.CanvasWidth / 1080;
            var diagonal = new Vector(bounds.Width - inset, bounds.Height - inset).Length;
            var ratio = 1 + (cancel ? -1 : 1) * travel / (zoom * diagonal);
            var expectedWidth = inset + (bounds.Width - inset) * ratio;
            var expectedHeight = inset + (bounds.Height - inset) * ratio;
            var end = start + new Vector(0, travel);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            var shown = Assert.IsType<WMDesignSceneLayer>(typeof(TemplateCanvas)
                .GetMethod("SelectionLayer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(canvas, null)).Bounds;
            Assert.Equal(expectedWidth * zoom, shown.Width * zoom, 4);
            Assert.Equal(expectedHeight * zoom, shown.Height * zoom, 4);
            var fixedCorner = new Point(bounds.X + (cancel ? bounds.Width : 0), bounds.Y + (cancel ? bounds.Height : 0));
            var shownFixedCorner = new Point(shown.X + (cancel ? shown.Width : 0), shown.Y + (cancel ? shown.Height : 0));
            Assert.InRange(((Vector)(shownFixedCorner - fixedCorner)).Length * zoom, 0, .00005);
            Assert.True(editor.IsTransactionActive);
            Assert.Equal(1, editor.HistoryCount);

            var held = NativeDesignerTestAccess.Field(canvas, "resizePresentation");
            var matrix = Assert.IsType<Matrix>(held.GetType().GetProperty("ArtworkTransform")!.GetValue(held));
            Assert.Equal(isolated ? 1 : expectedWidth / bounds.Width, matrix.M11, 5);
            Assert.Equal(isolated ? 1 : expectedHeight / bounds.Height, matrix.M22, 5);
            Assert.Equal(!isolated, held.GetType().GetProperty("Artwork")!.GetValue(held) is not null);
            if (withBackdrop)
            {
                // The stripe remains solid outside the glass, while the part
                // already drawn under it is sampled by the live rounded mask.
                using var target = new RenderTargetBitmap(PixelSize.FromSize(canvas.Bounds.Size, 2));
                using (var draw = target.CreateDrawingContext())
                using (draw.PushTransform(Matrix.CreateScale(2, 2)))
                    canvas.Render(draw);
                using var bytes = new MemoryStream();
                target.Save(bytes);
                bytes.Position = 0;
                using var pixels = SKBitmap.Decode(bytes);
                var inside = canvas.ViewTransform.Transform(new Point(frame.CanvasWidth * .39, frame.CanvasHeight * .50));
                var outside = canvas.ViewTransform.Transform(new Point(frame.CanvasWidth * .39, frame.CanvasHeight * .58));
                byte Sample(Point point) => pixels.GetPixel((int)(point.X * 2), (int)(point.Y * 2)).Red;
                Assert.InRange(Sample(inside), 105, 235);
                Assert.InRange(Sample(outside), 0, 5);
            }
            var preparedFrame = canvas.CurrentFrame;
            var prepared = renderer.Metrics!;
            Assert.Equal(startMetrics.DecodeCount, prepared.DecodeCount);
            Assert.Equal(startMetrics.LayoutCount + 1, prepared.LayoutCount);
            Assert.Equal(startMetrics.LayerRasterCount + 1, prepared.LayerRasterCount);
            Assert.Equal(startMetrics.CompositeCount + 1, prepared.CompositeCount);
            Assert.Equal(startMetrics.EncodeCount, prepared.EncodeCount);

            if (cancel) canvas.CancelGesture();
            else window.MouseUp(end, MouseButton.Left);
            await Settled(window);
            Assert.False(editor.IsTransactionActive);
            Assert.Equal(cancel ? 1 : 2, editor.HistoryCount);
            var settledText = Assert.IsType<WMText>(WMControlTree.Find(editor.Draft, "TEXT"));
            Assert.Equal(cancel ? 4 : 4 * ratio, settledText.FontSize, 5);
            Assert.True(settledText.Style.Height.IsAuto);
            Assert.Equal((1d, 1d), (settledText.Style.Transform.ScaleX, settledText.Style.Transform.ScaleY));
            if (!cancel)
            {
                Assert.Equal(preparedFrame!.Layers.Single(item => item.NodeId == "TEXT").Bounds.Height, FindBounds(canvas, "TEXT").Height);
                var released = renderer.Metrics!;
                Assert.InRange(released.CacheHitCount, prepared.CacheHitCount, prepared.CacheHitCount + 1);
                Assert.Equal(prepared with { CacheHitCount = released.CacheHitCount }, released);
                Assert.True(editor.Undo());
                await Settled(window);
            }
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
    [InlineData("e", false)]
    [InlineData("w", true)]
    public async Task IndependentTextSideResize_StretchesCachedGlyphsUntilRelease(string handle, bool cancel)
    {
        var document = new WMCanvas
        {
            Name = "文字实时缩放", LayoutSchemaVersion = 2,
            ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF",
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1600, ReferenceHeight = 1200 },
            Children = [new WMText
            {
                ID = "TEXT", PNode = new(0, "0"), FontFamily = "Arial", FontSize = 4, FontColor = "#E31726FF",
                EnableBorder = true, BorderPadding = 3, BorderWidth = 2, TextWrap = true,
                Exifs = [new() { Prefix = "Layout measurement wraps the editable text" }],
                Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20),
                    Top = WMStyleLength.Percent(40), Width = WMStyleLength.Percent(17.355) }
            }]
        };
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("TEXT");
            const double zoom = .319;
            canvas.SetZoom(zoom);
            canvas.SnappingEnabled = false;
            var layer = Assert.Single(canvas.CurrentFrame!.Layers, item => item.NodeId == "TEXT");
            Assert.True(layer.HasSurface);
            var bounds = layer.Bounds;
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var metrics = renderer.Metrics!;
            var center = new Point(handle == "e" ? bounds.Width : 0, bounds.Height / 2);
            var start = canvas.TranslatePoint(center.Transform(Local(bounds) * canvas.ViewTransform), window)!.Value;
            var end = start + new Vector(handle == "e" ? 32 : -32, 0);
            var inkArea = new Rect(bounds.X - 40 / zoom, bounds.Y, bounds.Width + 80 / zoom, bounds.Height + 10 / zoom)
                .TransformToAABB(canvas.ViewTransform);
            var original = Global.CanvasSerialize(editor.Draft);
            var startInk = LastInkRow();

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            Assert.True(editor.IsTransactionActive);
            var exact = FindBounds(canvas, "TEXT");
            Assert.True(exact.Height * zoom < bounds.Height * zoom - 10);
            var live = Assert.IsType<WMDesignSceneLayer>(typeof(TemplateCanvas)
                .GetMethod("SelectionLayer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(canvas, null)).Bounds;
            Assert.Equal(bounds.Height, live.Height, 5);
            Assert.Equal(92, live.Width * zoom, 4);
            Assert.InRange(LastInkRow(), startInk - 2, startInk + 2);
            var prepared = renderer.Metrics!;
            Assert.Equal(metrics.DecodeCount, prepared.DecodeCount);
            Assert.Equal(metrics.LayoutCount + 1, prepared.LayoutCount);
            Assert.Equal(metrics.LayerRasterCount + 1, prepared.LayerRasterCount);
            Assert.Equal(metrics.CompositeCount + 1, prepared.CompositeCount);
            Assert.Equal(metrics.EncodeCount, prepared.EncodeCount);

            if (cancel) canvas.CancelGesture();
            else window.MouseUp(end, MouseButton.Left);
            await Settled(window);
            Assert.Equal(cancel ? 1 : 2, editor.HistoryCount);
            if (cancel)
            {
                Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
                Assert.Equal(startInk, LastInkRow());
            }
            else
            {
                Assert.True(LastInkRow() < startInk - 20);
                var released = renderer.Metrics!;
                Assert.InRange(released.CacheHitCount, prepared.CacheHitCount, prepared.CacheHitCount + 1);
                Assert.Equal(prepared with { CacheHitCount = released.CacheHitCount }, released);
            }

            int LastInkRow()
            {
                using var target = new RenderTargetBitmap(PixelSize.FromSize(canvas.Bounds.Size, 2));
                using (var draw = target.CreateDrawingContext())
                using (draw.PushTransform(Matrix.CreateScale(2, 2)))
                    canvas.Render(draw);
                using var bytes = new MemoryStream();
                target.Save(bytes);
                bytes.Position = 0;
                using var rendered = SKBitmap.Decode(bytes);
                for (var y = (int)(inkArea.Bottom * 2); y >= (int)(inkArea.Top * 2); y--)
                    for (var x = (int)(inkArea.Left * 2); x <= (int)(inkArea.Right * 2); x++)
                        if (rendered.GetPixel(x, y) is { Red: > 160, Green: < 90, Blue: < 90 }) return y;
                throw new InvalidOperationException("画布未显示测试文字");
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
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public async Task IndependentFlowResize_TransformsOnlyTheSelectedBranchBeforeRelease(bool logical, bool vertical, bool cancel)
    {
        var node = FlowNode("NODE", 1, 31.4, 30.2);
        node.BackgroundColor = logical ? null : "#5C8FFFFF";
        if (logical)
        {
            node.Style.Overflow = WMOverflow.Visible;
            node.Controls = [new WMText
            {
                ID = "INK", PNode = new(0, "NODE"), FontFamily = "Arial", FontSize = 3, FontColor = "#E31928FF",
                Exifs = [new() { Prefix = "Aa" }],
                Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20),
                    Top = WMStyleLength.Percent(25), Width = WMStyleLength.Percent(60) }
            }];
        }
        var document = CreateFlowDesign(node, vertical);
        document.BackgroundColor = "#FFFFFFFF";
        var parent = Assert.IsType<WMContainer>(document.Children[0]);
        parent.BackgroundColor = null;
        parent.Style.Overflow = WMOverflow.Visible;
        Assert.IsType<WMContainer>(parent.Controls[2]).BackgroundColor = "#F08A5DFF";
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("NODE");
            const double zoom = .319;
            canvas.SetZoom(zoom);
            canvas.SnappingEnabled = false;
            var original = Global.CanvasSerialize(editor.Draft);
            var startFrame = canvas.CurrentFrame!;
            var originalLayer = Assert.Single(startFrame.Layers, layer => layer.NodeId == "NODE");
            Assert.False(Assert.Single(startFrame.Layers, layer => layer.NodeId == "PARENT").HasSurface);
            Assert.Equal(!logical, originalLayer.HasSurface);
            Assert.Equal(logical ? WMDesignSceneCompositeMode.LogicalGroup : WMDesignSceneCompositeMode.IsolationGroup,
                originalLayer.CompositeMode);
            var bounds = originalLayer.Bounds;
            var parentView = Local(FindBounds(canvas, "PARENT")) * canvas.ViewTransform;
            var grip = vertical ? new Point(bounds.Width / 2, bounds.Height) : new Point(bounds.Width, bounds.Height / 2);
            var start = canvas.TranslatePoint(grip.Transform(Local(bounds) * parentView), window)!.Value;
            var end = start + (vertical ? new Vector(0, 12) : new Vector(12, 0));
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var initial = renderer.Metrics!;
            using var before = Capture();

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            var preparedFrame = canvas.CurrentFrame;
            var afterSibling = FindBounds(canvas, "POST");
            var sample = new Point(afterSibling.X + afterSibling.Width * (vertical ? .5 : .85),
                afterSibling.Y + afterSibling.Height * (vertical ? .85 : .5)).Transform(parentView);
            using var moving = Capture();
            Assert.Equal(SKColors.White, Read(before, sample));
            Assert.Equal(Read(before, sample), Read(moving, sample));

            var held = NativeDesignerTestAccess.Field(canvas, "resizePresentation");
            Assert.NotNull(held);
            Assert.Same(startFrame, held.GetType().GetProperty("Frame")!.GetValue(held));
            Assert.NotNull(held.GetType().GetProperty("Artwork")!.GetValue(held));
            var overlay = Assert.IsType<WMDesignSceneLayer>(held.GetType().GetProperty("Selection")!.GetValue(held)).Bounds;
            var motion = Assert.IsType<Matrix>(held.GetType().GetProperty("ArtworkTransform")!.GetValue(held));
            Assert.Equal(vertical ? 49 : 61, overlay.Width * zoom, 5);
            Assert.Equal(vertical ? 41 : 29, overlay.Height * zoom, 5);
            Assert.Equal(overlay.Width / bounds.Width, motion.M11, 7);
            Assert.Equal(overlay.Height / bounds.Height, motion.M22, 7);
            var crop = originalLayer.SurfaceBounds;
            var center = logical ? new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2)
                : new Point(crop.X + crop.Width / 2, crop.Y + crop.Height / 2);
            var movedCenter = center.Transform(motion);
            Assert.Equal(vertical ? 0 : (overlay.Width - bounds.Width) / 2, movedCenter.X - center.X, 6);
            Assert.Equal(vertical ? (overlay.Height - bounds.Height) / 2 : 0, movedCenter.Y - center.Y, 6);
            if (logical)
            {
                var viewportMotion = parentView.Invert() * motion * parentView;
                var area = new Rect(0, 0, bounds.Width, bounds.Height).TransformToAABB(Local(bounds) * parentView);
                area = area.Union(area.TransformToAABB(viewportMotion)).Inflate(1);
                var originalInk = GetInkBounds(before, area);
                var shownInk = GetInkBounds(moving, area);
                var expectedInk = originalInk.TransformToAABB(viewportMotion);
                Assert.InRange(((Vector)(expectedInk.Center - shownInk.Center)).Length, 0, 1);
                Assert.True(vertical ? shownInk.Height > originalInk.Height : shownInk.Width > originalInk.Width);
            }
            Assert.Equal(1, editor.HistoryCount);

            var prepared = renderer.Metrics!;
            Assert.Equal(initial.DecodeCount, prepared.DecodeCount);
            Assert.Equal(initial.LayoutCount + 1, prepared.LayoutCount);
            Assert.Equal(initial.CompositeCount + 1, prepared.CompositeCount);
            Assert.Equal(initial.EncodeCount, prepared.EncodeCount);
            var draft = Global.CanvasSerialize(editor.Draft);
            end += vertical ? new Vector(0, .02) : new Vector(.02, 0);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            Assert.Same(preparedFrame, canvas.CurrentFrame);
            Assert.Equal(draft, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(prepared, renderer.Metrics);

            if (cancel) canvas.CancelGesture();
            else window.MouseUp(end, MouseButton.Left);
            await Settled(window);
            Assert.False(editor.IsTransactionActive);
            using var released = Capture();
            Assert.Equal(cancel ? SKColors.White : new SKColor(240, 138, 93), Read(released, sample));
            Assert.Equal(cancel ? 1 : 2, editor.HistoryCount);
            if (!cancel)
            {
                Assert.Equal(prepared.LayoutCount, renderer.Metrics!.LayoutCount);
                Assert.Equal(prepared.LayerRasterCount, renderer.Metrics.LayerRasterCount);
                Assert.Equal(prepared.CompositeCount, renderer.Metrics.CompositeCount);
                Assert.True(editor.Undo());
                await Settled(window);
            }
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));

            SKBitmap Capture()
            {
                using var target = new RenderTargetBitmap(PixelSize.FromSize(canvas.Bounds.Size, 2));
                using (var drawing = target.CreateDrawingContext())
                using (drawing.PushTransform(Matrix.CreateScale(2, 2)))
                    canvas.Render(drawing);
                using var bytes = new MemoryStream();
                target.Save(bytes);
                return SKBitmap.Decode(bytes.ToArray());
            }

            static SKColor Read(SKBitmap image, Point point) => image.GetPixel((int)(point.X * 2), (int)(point.Y * 2));

            static Rect GetInkBounds(SKBitmap image, Rect area)
            {
                var left = int.MaxValue;
                var top = int.MaxValue;
                var right = 0;
                var bottom = 0;
                for (var y = (int)(area.Top * 2); y < (int)(area.Bottom * 2); y++)
                    for (var x = (int)(area.Left * 2); x < (int)(area.Right * 2); x++)
                    {
                        if (image.GetPixel(x, y) is not { Red: > 170, Green: < 110, Blue: < 115 }) continue;
                        left = Math.Min(left, x);
                        top = Math.Min(top, y);
                        right = Math.Max(right, x);
                        bottom = Math.Max(bottom, y);
                    }
                Assert.True(right >= left && bottom >= top, "The group's red text is visible.");
                return new Rect(left / 2d, top / 2d, (right - left + 1) / 2d, (bottom - top + 1) / 2d);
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
    [InlineData(false, "e", 12, 0, 61, 29, false)]
    [InlineData(false, "w", -9, 0, 58, 29, false)]
    [InlineData(true, "s", 0, 12, 49, 41, false)]
    [InlineData(true, "n", 0, -9, 49, 38, true)]
    public async Task IsolatedFlowResize_HoldsSiblingPixelsUntilRelease(
        bool vertical, string handle, int dx, int dy, double liveWidth, double liveHeight, bool cancel)
    {
        var node = FlowNode("NODE", 1, 31.4, 30.2);
        var document = CreateFlowDesign(node, vertical);
        var parent = Assert.IsType<WMContainer>(document.Children[0]);
        parent.BackgroundColor = "#DFF0FFFF";
        Assert.IsType<WMContainer>(parent.Controls[2]).BackgroundColor = "#F08A5DFF";
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("NODE");
            const double zoom = .319;
            canvas.SetZoom(zoom);
            canvas.SnappingEnabled = false;
            var original = Global.CanvasSerialize(editor.Draft);
            var startFrame = canvas.CurrentFrame!;
            Assert.True(Assert.Single(startFrame.Layers, layer => layer.NodeId == "PARENT").HasSurface);
            Assert.False(Assert.Single(startFrame.Layers, layer => layer.NodeId == "NODE").HasSurface);
            var bounds = FindBounds(canvas, "NODE");
            var parentView = Local(FindBounds(canvas, "PARENT")) * canvas.ViewTransform;
            var grip = new Point(handle == "w" ? 0 : handle == "e" ? bounds.Width : bounds.Width / 2,
                handle == "n" ? 0 : handle == "s" ? bounds.Height : bounds.Height / 2);
            var start = canvas.TranslatePoint(grip.Transform(Local(bounds) * parentView), window)!.Value;
            var end = start + new Vector(dx, dy);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var initial = renderer.Metrics!;
            using var before = Capture();

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            Assert.True(editor.IsTransactionActive);
            Assert.Equal(1, editor.HistoryCount);
            var afterSibling = FindBounds(canvas, "POST");
            var sample = new Point(afterSibling.X + afterSibling.Width * (vertical ? .5 : .85),
                afterSibling.Y + afterSibling.Height * (vertical ? .85 : .5)).Transform(parentView);
            using var moving = Capture();
            Assert.Equal(new SKColor(223, 240, 255), Read(before, sample));
            Assert.Equal(Read(before, sample), Read(moving, sample));
            var overlay = Assert.IsType<WMDesignSceneLayer>(typeof(TemplateCanvas)
                .GetMethod("SelectionLayer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(canvas, null));
            Assert.Equal(liveWidth, overlay.Bounds.Width * zoom, 5);
            Assert.Equal(liveHeight, overlay.Bounds.Height * zoom, 5);
            Assert.Equal(0, overlay.Bounds.X - bounds.X
                + (handle == "w" ? overlay.Bounds.Width - bounds.Width : handle is "n" or "s" ? (overlay.Bounds.Width - bounds.Width) / 2 : 0), 6);
            Assert.Equal(0, overlay.Bounds.Y - bounds.Y
                + (handle == "n" ? overlay.Bounds.Height - bounds.Height : handle is "e" or "w" ? (overlay.Bounds.Height - bounds.Height) / 2 : 0), 6);

            var prepared = renderer.Metrics!;
            Assert.Equal(initial.DecodeCount, prepared.DecodeCount);
            Assert.Equal(initial.LayoutCount + 1, prepared.LayoutCount);
            Assert.Equal(initial.LayerRasterCount + 1, prepared.LayerRasterCount);
            Assert.Equal(initial.CompositeCount + 1, prepared.CompositeCount);
            Assert.Equal(initial.EncodeCount, prepared.EncodeCount);

            if (cancel) canvas.CancelGesture();
            else window.MouseUp(end, MouseButton.Left);
            await Settled(window);
            Assert.False(editor.IsTransactionActive);
            using var released = Capture();
            Assert.Equal(cancel ? Read(before, sample) : new SKColor(240, 138, 93), Read(released, sample));
            Assert.Equal(cancel ? 1 : 2, editor.HistoryCount);
            if (!cancel)
            {
                Assert.Equal(prepared.CompositeCount, renderer.Metrics!.CompositeCount);
                Assert.Equal(prepared.LayerRasterCount, renderer.Metrics.LayerRasterCount);
                Assert.Equal(prepared.LayoutCount, renderer.Metrics.LayoutCount);
                Assert.True(editor.Undo());
                await Settled(window);
            }
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));

            SKBitmap Capture()
            {
                using var target = new RenderTargetBitmap(PixelSize.FromSize(canvas.Bounds.Size, 2));
                using (var drawing = target.CreateDrawingContext())
                using (drawing.PushTransform(Matrix.CreateScale(2, 2)))
                    canvas.Render(drawing);
                using var bytes = new MemoryStream();
                target.Save(bytes);
                bytes.Position = 0;
                return SKBitmap.Decode(bytes);
            }

            static SKColor Read(SKBitmap image, Point point) => image.GetPixel((int)(point.X * 2), (int)(point.Y * 2));
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
        }
    }

    [AvaloniaTheory]
    [InlineData(false, .12, 39)]
    [InlineData(false, .22, 71)]
    [InlineData(false, .319, 103.675)]
    [InlineData(true, .12, 23)]
    [InlineData(true, .22, 42.9)]
    [InlineData(true, .319, 62)]
    public async Task LineResize_UsesTheOriginalViewportLengthAtTheParentEdge(bool vertical, double zoom, double expectedLength)
    {
        var line = Assert.IsType<WMLine>(CreateNode(vertical ? "vertical-line" : "horizontal-line", null));
        if (vertical)
        {
            line.Style.Left = WMStyleLength.Percent(25d / 340 * 100);
            line.Style.Top = WMStyleLength.Percent(15d / 210 * 100);
        }
        var window = new MainWindow(CreateDesign(line)) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("NODE");
            canvas.SetZoom(zoom);
            canvas.SnappingEnabled = false;
            var original = Global.CanvasSerialize(editor.Draft);
            var before = FindBounds(canvas, "NODE");
            var parent = FindBounds(canvas, "PARENT");
            var grip = new Point(vertical ? before.Width / 2 : before.Width, vertical ? before.Height : before.Height / 2);
            var start = canvas.TranslatePoint(grip.Transform(Local(before) * Local(parent) * canvas.ViewTransform), window)!.Value;
            var end = start + (vertical ? new Vector(3, 14) : new Vector(14, 3));
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var baseline = renderer.Metrics!;

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            var after = FindBounds(canvas, "NODE");
            var activeLength = vertical ? after.Height : after.Width;
            // The scene boundary uses a layout tolerance of 0.0001 units.
            Assert.InRange(Math.Abs(activeLength * zoom - expectedLength), 0, .00004);
            Assert.InRange(Math.Abs(after.X - before.X), 0, .0001);
            Assert.InRange(Math.Abs(after.Y - before.Y), 0, .0001);
            Assert.Equal(vertical ? before.Width : before.Height, vertical ? after.Width : after.Height, 6);
            var resized = Assert.IsType<WMLine>(WMControlTree.Find(editor.Draft, "NODE"));
            Assert.Equal(3, resized.Thickness);
            Assert.True(vertical ? resized.Style.Width.IsAuto : resized.Style.Height.IsAuto);
            Assert.Equal("PARENT", resized.PNode!.PID);
            var liveFrame = canvas.CurrentFrame;
            var liveDraft = Global.CanvasSerialize(editor.Draft);
            var liveMetrics = renderer.Metrics!;

            end += vertical ? new Vector(0, 5) : new Vector(5, 0);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            Assert.Same(liveFrame, canvas.CurrentFrame);
            window.MouseUp(end, MouseButton.Left);
            await Settled(window);

            Assert.Equal(liveDraft, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(baseline.DecodeCount, liveMetrics.DecodeCount);
            Assert.Equal(baseline.LayoutCount + 1, liveMetrics.LayoutCount);
            Assert.Equal(baseline.LayerRasterCount + 1, liveMetrics.LayerRasterCount);
            Assert.Equal(baseline.CompositeCount + 1, liveMetrics.CompositeCount);
            Assert.Equal(baseline.EncodeCount, liveMetrics.EncodeCount);
            Assert.Equal(liveMetrics.LayoutCount, renderer.Metrics!.LayoutCount);
            Assert.Equal(liveMetrics.LayerRasterCount, renderer.Metrics.LayerRasterCount);
            Assert.Equal(liveMetrics.CompositeCount, renderer.Metrics.CompositeCount);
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

    [AvaloniaTheory]
    [InlineData(false, .319, "e", 12, 0, 59.2212, 29.4236)]
    [InlineData(false, .319, "w", -9, 0, 56.3087, 29.4236)]
    [InlineData(false, .319, "se", 13, 9, 60.1921, 36.2686)]
    [InlineData(false, .22, "e", 8, 0, 40.7753, 20.2921)]
    [InlineData(true, .319, "s", 0, 12, 48.6226, 39.1319)]
    [InlineData(true, .319, "n", 0, -9, 48.6226, 36.2686)]
    [InlineData(true, .319, "se", 13, 9, 60.1921, 36.2686)]
    [InlineData(true, .22, "s", 0, 8, 33.5328, 26.7243)]
    public async Task ContainerResize_ReflowsSiblingsUsingWebViewViewportSteps(
        bool vertical, double zoom, string handle, int dx, int dy, double expectedWidth, double expectedHeight)
    {
        var node = FlowNode("NODE", 1, 31.4, 30.2);
        var doc = CreateFlowDesign(node, vertical);

        var window = new MainWindow(doc) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("NODE");
            canvas.SetZoom(zoom);
            canvas.SnappingEnabled = false;
            var original = Global.CanvasSerialize(editor.Draft);
            var before = FindBounds(canvas, "NODE");
            var leading = FindBounds(canvas, "PRE");
            var trailing = FindBounds(canvas, "POST");
            var parentBounds = FindBounds(canvas, "PARENT");
            var from = new Point(handle.Contains('w') ? 0 : handle.Contains('e') ? before.Width : before.Width / 2,
                handle.Contains('n') ? 0 : handle.Contains('s') ? before.Height : before.Height / 2);
            var start = canvas.TranslatePoint(from.Transform(Local(before) * Local(parentBounds) * canvas.ViewTransform), window)!.Value;
            var end = start + new Vector(dx, dy);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var beforeMetrics = renderer.Metrics!;

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            var draft = Global.CanvasSerialize(editor.Draft);
            var rendered = canvas.CurrentFrame;
            var movedMetrics = renderer.Metrics!;
            // This pointer move stays within the same viewport pixel step.
            end += new Vector(Math.Sign(dx) * .02, Math.Sign(dy) * .02);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            Assert.Same(rendered, canvas.CurrentFrame);
            Assert.Equal(draft, Global.CanvasSerialize(editor.Draft));
            window.MouseUp(end, MouseButton.Left);
            await Settled(window);

            var after = FindBounds(canvas, "NODE");
            var sibling = FindBounds(canvas, "POST");
            var resized = WMControlTree.Find(editor.Draft, "NODE")!;
            Assert.NotEqual(original, draft);
            Assert.Equal(draft, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(WMPosition.Static, resized.Style.Position);
            Assert.Equal("PARENT", resized.PNode!.PID);
            Assert.Equal(1, resized.PNode.SEQ);
            Assert.Null(resized.Style.Left);
            Assert.Null(resized.Style.Top);
            Assert.Equal((before.X, before.Y), (after.X, after.Y));
            var unchanged = FindBounds(canvas, "PRE");
            Assert.Equal((leading.X, leading.Y, leading.Width, leading.Height),
                (unchanged.X, unchanged.Y, unchanged.Width, unchanged.Height));
            Assert.Equal((trailing.Width, trailing.Height), (sibling.Width, sibling.Height));
            Assert.InRange(Math.Abs(after.Width * zoom - expectedWidth), 0, .00006);
            Assert.InRange(Math.Abs(after.Height * zoom - expectedHeight), 0, .00006);
            Assert.Equal(vertical ? 0 : after.Width - before.Width, sibling.X - trailing.X, 7);
            Assert.Equal(vertical ? after.Height - before.Height : 0, sibling.Y - trailing.Y, 7);
            Assert.Equal(2, editor.HistoryCount);
            Assert.Equal(beforeMetrics.LayoutCount + 1, movedMetrics.LayoutCount);
            Assert.Equal(beforeMetrics.CompositeCount + 1, movedMetrics.CompositeCount);
            Assert.Equal(movedMetrics.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(movedMetrics.LayoutCount, renderer.Metrics.LayoutCount);
            Assert.Equal(movedMetrics.LayerRasterCount, renderer.Metrics.LayerRasterCount);
            Assert.Equal(movedMetrics.CompositeCount, renderer.Metrics.CompositeCount);
            Assert.Equal(movedMetrics.EncodeCount, renderer.Metrics.EncodeCount);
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
        var window = new MainWindow(CreateFlowDesign(line, vertical)) { Width = 900, Height = 640, MinWidth = 900 };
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
    [InlineData(false, .319, "e", 12, 0, 61, 16.725808)]
    [InlineData(false, .319, "n", 0, -8, 48.625808, 25)]
    [InlineData(false, .319, "se", 18, 0, 67, 17)]
    [InlineData(false, .22, "e", 14, -9, 48, 11.53504)]
    [InlineData(true, .319, "e", 12, 0, 61, 16.725808)]
    [InlineData(true, .319, "se", 18, 0, 67, 13)]
    [InlineData(true, .319, "se", 18, 13, 66, 26)]
    public async Task ContainerResize_MatchesWebViewDimensionsInsideTheParent(
        bool transformed, double zoom, string handle, int dx, int dy, double expectedWidth, double expectedHeight)
    {
        var node = CreateNode("container", null);
        node.Style.Left = WMStyleLength.Percent(45d / 340 * 100);
        node.Style.Top = WMStyleLength.Percent(55d / 210 * 100);
        node.Style.Width = WMStyleLength.Percent(152.432 / 340 * 100);
        var document = CreateDesign(node);
        if (transformed)
        {
            document.Children[0].Style.Transform = new() { Rotation = 24, ScaleX = 1.2, ScaleY = .82 };
            node.Style.Transform = new() { Rotation = -18, ScaleX = .88, ScaleY = 1.12 };
        }

        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("NODE");
            canvas.SetZoom(zoom);
            canvas.SnappingEnabled = false;
            var original = Global.CanvasSerialize(editor.Draft);
            var before = FindBounds(canvas, "NODE");
            var parent = FindBounds(canvas, "PARENT");
            var parentView = Local(parent) * canvas.ViewTransform;
            var from = handle switch
            {
                "e" => new Point(before.Width, before.Height / 2),
                "n" => new Point(before.Width / 2, 0),
                _ => new Point(before.Width, before.Height)
            };
            var start = canvas.TranslatePoint(from.Transform(Local(before) * parentView), window)!.Value;
            var end = start + new Vector(dx, dy);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var initialMetrics = renderer.Metrics!;

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            var movedMetrics = renderer.Metrics!;
            var movedDraft = Global.CanvasSerialize(editor.Draft);
            window.MouseUp(end, MouseButton.Left);
            await Settled(window);

            var after = FindBounds(canvas, "NODE");
            var resized = WMControlTree.Find(editor.Draft, "NODE")!;
            Assert.NotEqual(original, movedDraft);
            Assert.Equal(movedDraft, Global.CanvasSerialize(editor.Draft));
            Assert.Equal("PARENT", resized.PNode!.PID);
            Assert.Equal(expectedWidth, after.Width * zoom, 6);
            Assert.Equal(expectedHeight, after.Height * zoom, 6);
            Assert.Equal((node.Style.Transform.ScaleX, node.Style.Transform.ScaleY, node.Style.Transform.Rotation),
                (resized.Style.Transform.ScaleX, resized.Style.Transform.ScaleY, resized.Style.Transform.Rotation));
            if (handle == "se" && !transformed)
            {
                var fixedBefore = default(Point).Transform(Local(before) * parentView);
                var fixedAfter = default(Point).Transform(Local(after) * parentView);
                Assert.Equal(fixedBefore.X, fixedAfter.X, 6);
                Assert.Equal(fixedBefore.Y, fixedAfter.Y, 6);
            }
            Assert.Equal(2, editor.HistoryCount);
            Assert.Equal(initialMetrics.DecodeCount, movedMetrics.DecodeCount);
            Assert.Equal(initialMetrics.LayoutCount + 1, movedMetrics.LayoutCount);
            Assert.Equal(initialMetrics.LayerRasterCount + 1, movedMetrics.LayerRasterCount);
            Assert.Equal(initialMetrics.CompositeCount + 1, movedMetrics.CompositeCount);
            Assert.Equal(initialMetrics.EncodeCount, movedMetrics.EncodeCount);
            var releasedMetrics = renderer.Metrics!;
            Assert.Equal(movedMetrics.DecodeCount, releasedMetrics.DecodeCount);
            Assert.Equal(movedMetrics.SurfaceDecodeCount, releasedMetrics.SurfaceDecodeCount);
            Assert.Equal(movedMetrics.LayoutCount, releasedMetrics.LayoutCount);
            Assert.Equal(movedMetrics.LayerRasterCount, releasedMetrics.LayerRasterCount);
            Assert.Equal(movedMetrics.CompositeCount, releasedMetrics.CompositeCount);
            Assert.Equal(movedMetrics.EncodeCount, releasedMetrics.EncodeCount);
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
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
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
    [InlineData("e", 12, 2, 61, 17, -1.38483, -1.52669, true)]
    [InlineData("n", 0, -8, 49, 25, -4.12891, -8.71533, true)]
    [InlineData("w", -14, -1, 63, 17, -9.43472, 8.57326, true)]
    [InlineData("s", -4, 12, 49, 33, 2.18033, -.712892, false)]
    [InlineData("n", -3, -15, 49, 26, -7.33637, -10.0352, true)]
    public Task RotatedLogoSideResize_UsesTheOriginalProjectedOrigin(string handle, int dx, int dy,
        double previewWidth, double previewHeight, double offsetX, double offsetY, bool useAlt) =>
        VerifyRotatedLogoSideResize(handle, dx, dy, previewWidth, previewHeight, offsetX, offsetY, useAlt);

    [AvaloniaFact]
    public Task RotatedLogoSideResize_CarriesBoundaryCorrectionsThroughTheReturnDrag() =>
        VerifyRotatedLogoSideResize("n", -3, -15, 49, 26, -7.33637, -10.0352, useAlt: true,
            remainingMoves:
            [
                (new Vector(-5, -23), 7.69742, 7.5098, 49, 26),
                (new Vector(-8, -30), 12.49833, 7.5211, 48.9794, 26.4333),
                (new Vector(0, -8), 16.73755, 6.92310, 49, 8.00001)
            ]);

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RotatedLogoSideResize_WithAltUsesOriginalGuideTiming(bool sendAltKeyDown) =>
        VerifyRotatedLogoSideResize("n", -3, -15, 34, 15, -7.62569, -6.98822, useAlt: true,
            zoom: .22, positionTolerance: .0014, sendAltKeyDown: sendAltKeyDown,
            remainingMoves:
            [
                (new Vector(-5, -23), 4.78293, 5.20955, 34, 18),
                (new Vector(-8, -30), 8.53742, 5.20962, 33.9507, 18.208),
                (new Vector(0, -8), 9.278256, 4.88363, 34, 8.00004)
            ]);

    private static async Task VerifyRotatedLogoSideResize(string handle, int dx, int dy,
        double previewWidth, double previewHeight, double offsetX, double offsetY, bool useAlt,
        double zoom = .319, double positionTolerance = .001, bool sendAltKeyDown = false,
        (Vector Travel, double X, double Y, double Width, double Height)[]? remainingMoves = null)
    {
        var path = CreateLogo();
        var logo = Assert.IsType<WMLogo>(CreateNode("logo", path));
        logo.Percent = 10;
        logo.Style.Left = WMStyleLength.Percent(45d / 340 * 100);
        logo.Style.Top = WMStyleLength.Percent(55d / 210 * 100);
        logo.Style.Width = WMStyleLength.Percent(152.432 / 340 * 100);
        logo.Style.Transform = new() { Rotation = -18, ScaleX = .88, ScaleY = 1.12 };
        var document = CreateDesign(logo);
        document.Children[0].Style.Transform = new() { Rotation = 24, ScaleX = 1.2, ScaleY = .82 };
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("NODE");
            canvas.SetZoom(zoom);
            var before = FindBounds(canvas, "NODE");
            var original = Global.CanvasSerialize(editor.Draft);
            var widthGesture = handle is "e" or "w";
            var grip = handle switch
            {
                "e" => new Point(before.Width, before.Height / 2),
                "w" => new Point(0, before.Height / 2),
                "n" => new Point(before.Width / 2, 0),
                _ => new Point(before.Width / 2, before.Height)
            };
            var start = canvas.TranslatePoint(grip.Transform(Local(before) * Local(FindBounds(canvas, "PARENT")) * canvas.ViewTransform), window)!.Value;
            var end = start + new Vector(dx, dy);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var initial = renderer.Metrics!;

            var modifiers = useAlt ? RawInputModifiers.Alt : RawInputModifiers.None;
            if (sendAltKeyDown)
            {
                Assert.True(canvas.Focus());
                window.KeyPressQwerty(PhysicalKey.AltLeft, modifiers);
            }
            window.MouseDown(start, MouseButton.Left, modifiers);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton | modifiers);
            await Settled(window);
            if (useAlt) Assert.Empty((System.Collections.IEnumerable)NativeDesignerTestAccess.Field(canvas, "snapGuides"));

            var held = NativeDesignerTestAccess.Field(canvas, "resizePresentation");
            var selection = Assert.IsType<WMDesignSceneLayer>(held.GetType().GetProperty("Selection")!.GetValue(held)).Bounds;
            var live = (selection.X * zoom, selection.Y * zoom, selection.Width * zoom, selection.Height * zoom);
            Assert.True(Math.Abs(live.Item1 - (before.X * zoom + offsetX)) < positionTolerance
                && Math.Abs(live.Item2 - (before.Y * zoom + offsetY)) < positionTolerance
                && Math.Abs(live.Item3 - previewWidth) < .001 && Math.Abs(live.Item4 - previewHeight) < .001,
                $"WebView2 origin and size {(before.X * zoom + offsetX, before.Y * zoom + offsetY, previewWidth, previewHeight)}, Avalonia {live}");
            Assert.True(editor.IsTransactionActive);
            var canonical = FindBounds(canvas, "NODE");
            Assert.Equal(selection.X, canonical.X, 7);
            Assert.Equal(selection.Y, canonical.Y, 7);
            Assert.Equal(widthGesture ? before.Height : before.Width, widthGesture ? canonical.Height : canonical.Width, 7);
            Assert.Equal(widthGesture ? previewWidth : previewHeight, (widthGesture ? canonical.Width : canonical.Height) * zoom, 6);
            Assert.Equal((.88, 1.12, -18d), (canonical.Transform.ScaleX, canonical.Transform.ScaleY, canonical.Transform.Rotation));
            var prepared = renderer.Metrics!;
            Assert.Equal(initial.DecodeCount, prepared.DecodeCount);
            Assert.Equal(initial.LayoutCount + 1, prepared.LayoutCount);
            Assert.Equal(initial.LayerRasterCount + 1, prepared.LayerRasterCount);
            Assert.Equal(initial.CompositeCount + 1, prepared.CompositeCount);
            Assert.Equal(initial.EncodeCount, prepared.EncodeCount);

            if (remainingMoves is not null)
            {
                // These are consecutive moves in one original WebView2 gesture.
                foreach (var (travel, x, y, width, height) in remainingMoves)
                {
                    end = start + travel;
                    window.MouseMove(end, RawInputModifiers.LeftMouseButton | modifiers);
                    await Settled(window);
                    selection = Assert.IsType<WMDesignSceneLayer>(held.GetType().GetProperty("Selection")!.GetValue(held)).Bounds;
                    Assert.InRange(Math.Abs(selection.X * zoom - x), 0, .006);
                    Assert.InRange(Math.Abs(selection.Y * zoom - y), 0, .006);
                    Assert.InRange(Math.Abs(selection.Width * zoom - width), 0, .001);
                    Assert.InRange(Math.Abs(selection.Height * zoom - height), 0, .001);
                    var next = renderer.Metrics!;
                    Assert.Equal(prepared.DecodeCount, next.DecodeCount);
                    Assert.Equal(prepared.LayoutCount + 1, next.LayoutCount);
                    Assert.Equal(prepared.CompositeCount + 1, next.CompositeCount);
                    Assert.Equal(prepared.EncodeCount, next.EncodeCount);
                    window.MouseMove(end, RawInputModifiers.LeftMouseButton | modifiers);
                    await Settled(window);
                    Assert.Equal(next, renderer.Metrics);
                    prepared = next;
                }
                canonical = FindBounds(canvas, "NODE");
                Assert.Equal(before.Width, canonical.Width, 7);
                Assert.Equal(8, canonical.Height * zoom, 6);
            }

            window.MouseUp(end, MouseButton.Left, modifiers);
            await Settled(window);
            Assert.Equal(canonical, FindBounds(canvas, "NODE"));
            var released = renderer.Metrics!;
            Assert.Equal(prepared with { CacheHitCount = released.CacheHitCount }, released);
            Assert.Equal(2, editor.HistoryCount);
            Assert.True(editor.Undo());
            await Settled(window);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            if (remainingMoves is not null)
            {
                // A new gesture starts from the restored layout, including after cancellation.
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    window.MouseDown(start, MouseButton.Left, modifiers);
                    window.MouseMove(start + new Vector(dx, dy), RawInputModifiers.LeftMouseButton | modifiers);
                    await Settled(window);
                    Assert.Equal(previewHeight, FindBounds(canvas, "NODE").Height * zoom, 6);
                    canvas.CancelGesture();
                    await Settled(window);
                    Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
                    Assert.False(canvas.IsInteracting);
                }
            }
        }
        finally
        {
            if (sendAltKeyDown) window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
            File.Delete(path);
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
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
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
    [InlineData("container", true, true)]
    [InlineData("container", false, true)]
    [InlineData("logo", true, true)]
    [InlineData("logo", false, true)]
    [InlineData("container", true, false)]
    [InlineData("container", false, false)]
    [InlineData("logo", true, false)]
    [InlineData("logo", false, false)]
    public async Task DesktopSideResize_MatchesTheOriginalPreviewAndSavedBoundsOfAnOversizedChild(string kind, bool horizontal, bool useAlt)
    {
        const double zoom = .319;
        var imagePath = kind == "logo" ? CreateLogo() : null;
        var node = CreateNode(kind, imagePath);
        var (x, y, width, height) = horizontal ? (5d, 32.5, 330d, 145d) : (60d, 2.5, 220d, 205d);
        node.Style.Left = WMStyleLength.Percent(x / 340 * 100);
        node.Style.Top = WMStyleLength.Percent(y / 210 * 100);
        node.Style.Width = WMStyleLength.Percent(width / 340 * 100);
        node.Style.Height = WMStyleLength.Percent(height / 210 * 100);
        node.Style.Transform = new() { Rotation = -18, ScaleX = .88, ScaleY = 1.12 };
        var document = CreateDesign(node);
        document.Children[0].Style.Transform = new() { Rotation = 24, ScaleX = 1.2, ScaleY = .82 };

        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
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
            Assert.True(ParentBox(before).Height > before.ParentHeight);
            var parent = FindBounds(canvas, "PARENT");
            var grip = horizontal ? new Point(before.Width, before.Height / 2) : new Point(before.Width / 2, 0);
            var start = canvas.TranslatePoint(grip.Transform(Local(before) * Local(parent) * canvas.ViewTransform), window)!.Value;
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var metrics = renderer.Metrics!;
            var modifiers = useAlt ? RawInputModifiers.Alt : RawInputModifiers.None;
            // WebView2 snapshots at 31.9% zoom, including the return to the first pointer location.
            (Vector Travel, double X, double Y, double Width, double Height)[] moves = (horizontal, useAlt) switch
            {
                (true, true) =>
                [
                    (new(15, 4), 2.269296, 14.56267, 97, 38),
                    (new(30, 8), 1.82382, 15.12888, 102.464, 36.7322),
                    (new(37, 10), 1.82382, 15.12888, 102.464, 36.7322),
                    (new(-4, -1), 4.87842, 18.91363, 65, 38),
                    (new(15, 4), 3.32925, 16.33025, 84, 38)
                ],
                (true, false) =>
                [
                    (new(15, 4), 2.269296, 14.56267, 97, 38),
                    (new(30, 8), 1.330625, 14.26437, 97, 33),
                    (new(37, 10), 2.59503, 15.21614, 104, 33),
                    (new(-4, -1), 8.30662, 17.43328, 51, 33),
                    (new(15, 4), 5.02486, 21.0853, 87, 33)
                ],
                _ =>
                [
                    (new(-3, -15), 34.2957, 7.75342, 44.6835, 51.4832),
                    (new(-6, -30), 38.3749, 7.36781, 36, 53),
                    (new(-8, -37), 39.748, 6.22659, 32.7221, 54.5368),
                    (new(1, 4), useAlt ? 46.6239 : 46.1047, useAlt ? 48.0468 : 44.949,
                        33, useAlt ? 14 : 17),
                    (new(-3, -15), 43.3359, 28.4275, 33, 33)
                ]
            };

            window.MouseDown(start, MouseButton.Left, modifiers);
            for (var index = 0; index < moves.Length; index++)
            {
                var (travel, expectedX, expectedY, expectedWidth, expectedHeight) = moves[index];
                var frame = canvas.CurrentFrame;
                var previousDraft = Global.CanvasSerialize(editor.Draft);
                window.MouseMove(start + travel, RawInputModifiers.LeftMouseButton | modifiers);
                await Settled(window);

                var held = NativeDesignerTestAccess.Field(canvas, "resizePresentation");
                var preview = Assert.IsType<WMDesignSceneLayer>(held.GetType().GetProperty("Selection")!.GetValue(held)).Bounds;
                var resized = FindBounds(canvas, "NODE");
                Assert.InRange(Math.Abs(preview.X * zoom - expectedX), 0, .003);
                Assert.InRange(Math.Abs(preview.Y * zoom - expectedY), 0, .003);
                Assert.InRange(Math.Abs(preview.Width * zoom - expectedWidth), 0, .001);
                Assert.InRange(Math.Abs(preview.Height * zoom - expectedHeight), 0, .001);
                Assert.Equal(preview.X, resized.X, 7);
                Assert.Equal(preview.Y, resized.Y, 7);
                Assert.Equal(horizontal ? preview.Width : preview.Height, horizontal ? resized.Width : resized.Height, 7);
                Assert.Equal(horizontal ? before.Height : before.Width, horizontal ? resized.Height : resized.Width, 7);
                Assert.Equal(TransformValues(before.Transform), TransformValues(resized.Transform));
                var currentParent = FindBounds(canvas, "PARENT");
                Assert.Equal((parent.X, parent.Y, parent.Width, parent.Height),
                    (currentParent.X, currentParent.Y, currentParent.Width, currentParent.Height));
                Assert.Equal(TransformValues(parent.Transform), TransformValues(currentParent.Transform));

                var next = renderer.Metrics!;
                var unchanged = horizontal && useAlt && index == 2;
                if (unchanged)
                {
                    Assert.Same(frame, canvas.CurrentFrame);
                    Assert.Equal(previousDraft, Global.CanvasSerialize(editor.Draft));
                }
                var delta = unchanged ? 0 : 1;
                Assert.Equal(metrics.DecodeCount, next.DecodeCount);
                Assert.Equal(metrics.LayoutCount + delta, next.LayoutCount);
                Assert.Equal(metrics.LayerRasterCount + delta, next.LayerRasterCount);
                Assert.Equal(metrics.CompositeCount + delta, next.CompositeCount);
                Assert.Equal(metrics.EncodeCount, next.EncodeCount);
                window.MouseMove(start + travel, RawInputModifiers.LeftMouseButton | modifiers);
                await Settled(window);
                Assert.Equal(next, renderer.Metrics);
                metrics = next;
            }

            var draft = Global.CanvasSerialize(editor.Draft);
            window.MouseUp(start + moves[^1].Travel, MouseButton.Left, modifiers);
            await Settled(window);
            Assert.Equal(draft, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(2, editor.HistoryCount);
            var released = renderer.Metrics!;
            Assert.Equal(metrics with { CacheHitCount = released.CacheHitCount }, released);
            Assert.True(editor.Undo());
            await Settled(window);
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
            Assert.True(editor.Redo());
            await Settled(window);
            Assert.Equal(draft, Global.CanvasSerialize(editor.Draft));
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
            if (imagePath is not null) File.Delete(imagePath);
        }

        static Rect ParentBox(WMDesignBounds bounds) =>
            new Rect(new Size(bounds.Width, bounds.Height)).TransformToAABB(Local(bounds));

        static (double OffsetX, double OffsetY, double Rotation, double ScaleX, double ScaleY) TransformValues(WMTransform transform) =>
            (transform.OffsetXPercent, transform.OffsetYPercent, transform.Rotation, transform.ScaleX, transform.ScaleY);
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
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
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

    [AvaloniaTheory]
    [InlineData("surface", true, false)]
    [InlineData("group", true, false)]
    [InlineData("flattened", true, false)]
    [InlineData("surface", false, true)]
    [InlineData("group", false, false)]
    public async Task AbsoluteContainerResize_PreservesAndTransformsTheOriginalArtworkDuringTheGesture(
        string presentation, bool nested, bool cancel)
    {
        var node = Assert.IsType<WMContainer>(CreateNode("container", null));
        var logical = presentation == "group";
        var flattened = presentation == "flattened";
        node.BackgroundColor = logical ? null : "#FFABCDEF";
        node.Style.Overflow = logical ? WMOverflow.Visible : WMOverflow.Hidden;
        node.Style.Left = WMStyleLength.Percent(nested ? 45d / 340 * 100 : 31);
        node.Style.Top = WMStyleLength.Percent(nested ? 55d / 210 * 100 : 35);
        node.Style.Width = WMStyleLength.Percent(152.432 / (nested ? 340 : 1080) * 100);
        node.Style.Height = WMStyleLength.Percent(52.432 / (nested ? 210 : 810) * 100);
        node.Style.Transform = new() { Rotation = -18, ScaleX = .88, ScaleY = 1.12 };
        node.Controls = [new WMText
        {
            ID = "INK", PNode = new(0, "NODE"), FontFamily = "Arial", FontSize = 3, FontColor = "#E31928FF",
            Exifs = [new() { Prefix = "Aa" }],
            Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20),
                Top = WMStyleLength.Percent(25), Width = WMStyleLength.Percent(60) }
        }];
        var document = CreateDesign(node);
        if (nested)
        {
            var parent = Assert.IsType<WMContainer>(document.Children[0]);
            parent.BackgroundColor = flattened ? "#DFF0FFFF" : null;
            parent.Style.Overflow = flattened ? WMOverflow.Hidden : WMOverflow.Visible;
            parent.Style.Transform = new() { Rotation = 24, ScaleX = 1.2, ScaleY = .82 };
        }
        else
        {
            node.PNode = new(0, "0");
            document.Children = [node];
        }

        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
        window.Show();
        var canvas = Assert.Single(window.GetVisualDescendants().OfType<TemplateCanvas>());
        var editor = canvas.Editor!;
        try
        {
            await Settled(window);
            editor.Select("NODE");
            const double zoom = .319;
            canvas.SetZoom(zoom);
            canvas.SnappingEnabled = false;
            var original = Global.CanvasSerialize(editor.Draft);
            var originalFrame = canvas.CurrentFrame!;
            var originalLayer = Assert.Single(originalFrame.Layers, layer => layer.NodeId == "NODE");
            Assert.Equal(!logical && !flattened, originalLayer.HasSurface);
            var bounds = originalLayer.Bounds;
            var parentView = (nested ? Local(FindBounds(canvas, "PARENT")) : Matrix.Identity) * canvas.ViewTransform;
            var childView = Local(bounds) * parentView;
            var grip = new Point(bounds.Width, bounds.Height / 2);
            var start = canvas.TranslatePoint(grip.Transform(childView), window)!.Value;
            var end = start + new Vector(18, 0);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var initial = renderer.Metrics!;
            using var before = CaptureArtwork(canvas);

            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            await Settled(window);
            Assert.True(editor.IsTransactionActive);
            Assert.Equal(1, editor.HistoryCount);
            var draftBounds = FindBounds(canvas, "NODE");
            var held = NativeDesignerTestAccess.Field(canvas, "resizePresentation");
            Assert.NotNull(held);
            Assert.Same(originalFrame, held.GetType().GetProperty("Frame")!.GetValue(held));
            var selection = Assert.IsType<WMDesignSceneLayer>(held.GetType().GetProperty("Selection")!.GetValue(held)).Bounds;
            Assert.Equal(draftBounds.Width, selection.Width, 5);
            Assert.Equal(17, selection.Height * zoom, 6);
            Assert.Equal(16.725808, draftBounds.Height * zoom, 6);
            Assert.Equal(bounds.Transform.Rotation, selection.Transform.Rotation);
            var centerShift = new Point(selection.X - bounds.X + (selection.Width - bounds.Width) / 2,
                selection.Y - bounds.Y + (selection.Height - bounds.Height) / 2);

            // The group moves in its own axes. Baked pixels move in the parent axes around the raster crop.
            var basis = logical ? childView : parentView;
            var crop = originalLayer.SurfaceBounds;
            var center = logical ? new Point(bounds.Width / 2, bounds.Height / 2)
                : new Point(crop.X + crop.Width / 2, crop.Y + crop.Height / 2);
            var ghost = Matrix.CreateTranslation(-center.X, -center.Y)
                * Matrix.CreateScale(selection.Width / bounds.Width, selection.Height / bounds.Height)
                * Matrix.CreateTranslation(center.X + centerShift.X, center.Y + centerShift.Y);
            var expectedMotion = flattened ? Matrix.Identity : basis.Invert() * ghost * basis;
            var area = new Rect(0, 0, bounds.Width, bounds.Height).TransformToAABB(childView).Inflate(25);
            using var moving = CaptureArtwork(canvas);
            var expectedInk = RedInkBounds(before, area, expectedMotion);
            var heldInk = RedInkBounds(moving, area, Matrix.Identity);
            Assert.InRange(((Vector)(expectedInk.Center - heldInk.Center)).Length, 0, flattened ? 0 : .8);
            Assert.InRange(Math.Abs(expectedInk.Width - heldInk.Width), 0, flattened ? 0 : 1.2);

            var prepared = renderer.Metrics!;
            Assert.Equal(initial.DecodeCount, prepared.DecodeCount);
            Assert.Equal(initial.LayoutCount + 1, prepared.LayoutCount);
            Assert.Equal(initial.CompositeCount + 1, prepared.CompositeCount);
            Assert.Equal(initial.EncodeCount, prepared.EncodeCount);
            if (cancel) canvas.CancelGesture();
            else window.MouseUp(end, MouseButton.Left);
            await Settled(window);
            Assert.False(editor.IsTransactionActive);
            Assert.Equal(cancel ? 1 : 2, editor.HistoryCount);
            using var released = CaptureArtwork(canvas);
            var confirmedInk = RedInkBounds(released, area, Matrix.Identity);
            if (cancel)
                Assert.Equal(RedInkBounds(before, area, Matrix.Identity), confirmedInk);
            else
            {
                Assert.NotEqual(heldInk, confirmedInk);
                Assert.Equal(draftBounds, FindBounds(canvas, "NODE"));
                Assert.Equal(prepared.LayoutCount, renderer.Metrics!.LayoutCount);
                Assert.Equal(prepared.LayerRasterCount, renderer.Metrics.LayerRasterCount);
                Assert.Equal(prepared.CompositeCount, renderer.Metrics.CompositeCount);
                Assert.True(editor.Undo());
                await Settled(window);
            }
            Assert.Equal(original, Global.CanvasSerialize(editor.Draft));
        }
        finally
        {
            canvas.CancelGesture();
            editor.MarkSaved();
            await window.RequestCloseAsync();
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
        var window = new MainWindow(document) { Width = 900, Height = 640, MinWidth = 900 };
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

    private static Rect RedInkBounds(SKBitmap image, Rect area, Matrix transform)
    {
        Rect? bounds = null;
        for (var y = (int)(area.Top * 2); y < (int)(area.Bottom * 2); y++)
            for (var x = (int)(area.Left * 2); x < (int)(area.Right * 2); x++)
            {
                if (image.GetPixel(x, y) is not { Red: > 170, Green: < 110, Blue: < 115 }) continue;
                var pixel = new Rect(x / 2d, y / 2d, .5, .5).TransformToAABB(transform);
                bounds = bounds?.Union(pixel) ?? pixel;
            }
        Assert.True(bounds.HasValue, "The container's red text is visible.");
        return bounds.Value;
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
