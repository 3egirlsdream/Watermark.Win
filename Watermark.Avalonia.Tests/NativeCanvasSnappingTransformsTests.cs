using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using SkiaSharp;
using Watermark.Razor.Workspace;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativeCanvasSnappingTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesktopCornerHit_UsesTheVisibleMouseGripAndRetainsTheLargerTouchTarget(bool touch)
    {
        await using var f = await CreateAsync(desktop: true);
        using var pointer = NewPointer(touch);
        f.Canvas.SnappingEnabled = false;
        var original = Global.CanvasSerialize(f.Editor.Draft);
        var bounds = Bounds(f);
        var width = Node(f).Style.Width;
        var height = Node(f).Style.Height;
        var corner = new Point(bounds.X + bounds.Width, bounds.Y).Transform(f.Canvas.ViewTransform);
        var besideGrip = corner + new Vector(-6, 5);
        var travel = new Vector(20, 9);

        if (!touch)
        {
            Send(f, pointer, corner + new Vector(4.35, -4.35), InputElement.PointerMovedEvent);
            Assert.Null(f.Canvas.Cursor);
        }
        Send(f, pointer, besideGrip, InputElement.PointerMovedEvent);
        if (!touch) Assert.Null(f.Canvas.Cursor);
        Send(f, pointer, besideGrip, InputElement.PointerPressedEvent);
        Send(f, pointer, besideGrip + travel, InputElement.PointerMovedEvent);
        Send(f, pointer, besideGrip + travel, InputElement.PointerReleasedEvent);

        Assert.Equal(2, f.Editor.HistoryCount);
        if (touch)
        {
            Assert.NotEqual(width, Node(f).Style.Width);
            Assert.NotEqual(height, Node(f).Style.Height);
        }
        else
        {
            Assert.Equal(width, Node(f).Style.Width);
            Assert.Equal(height, Node(f).Style.Height);
            Assert.Equal(travel.X, (CurrentRect(f).X - bounds.X) * f.Canvas.Zoom, 4);
            Assert.Equal(travel.Y, (CurrentRect(f).Y - bounds.Y) * f.Canvas.Zoom, 4);
        }
        Assert.True(f.Editor.Undo());
        Assert.Equal(original, Global.CanvasSerialize(f.Editor.Draft));

        Send(f, pointer, corner, InputElement.PointerMovedEvent);
        if (!touch) Assert.Equal(nameof(StandardCursorType.TopRightCorner), f.Canvas.Cursor?.ToString());
        Send(f, pointer, corner, InputElement.PointerPressedEvent);
        var outward = corner + new Vector(20, -13);
        Send(f, pointer, outward, InputElement.PointerMovedEvent);
        Send(f, pointer, outward, InputElement.PointerReleasedEvent);
        Assert.NotEqual(width, Node(f).Style.Width);
        Assert.NotEqual(height, Node(f).Style.Height);
    }

    [AvaloniaFact]
    public async Task DesktopRotationShadow_DoesNotCaptureClicksBesideTheHandle()
    {
        await using var f = await CreateAsync(desktop: true);
        using var pointer = NewPointer(false);
        var bounds = Bounds(f);
        var rotation = new Point(bounds.X + bounds.Width / 2, bounds.Y).Transform(f.Canvas.ViewTransform) - new Vector(0, 40);
        var outside = rotation + new Vector(7, 0);
        var original = Global.CanvasSerialize(f.Editor.Draft);
        var history = f.Editor.HistoryCount;

        Send(f, pointer, rotation, InputElement.PointerMovedEvent);
        Assert.NotNull(f.Canvas.Cursor);
        Send(f, pointer, outside, InputElement.PointerMovedEvent);
        Assert.Null(f.Canvas.Cursor);
        Send(f, pointer, outside, InputElement.PointerPressedEvent);
        Send(f, pointer, outside, InputElement.PointerReleasedEvent);
        Assert.Null(f.Editor.SelectedControlId);
        Assert.Equal(history, f.Editor.HistoryCount);
        Assert.Equal(original, Global.CanvasSerialize(f.Editor.Draft));
    }

    [AvaloniaFact]
    public async Task DesktopResizeCursor_TracksEightGripsAndResetsAfterCaptureLoss()
    {
        await using var f = await CreateAsync(desktop: true);
        using var pointer = NewPointer(false);
        var bounds = Bounds(f);
        var view = Local(bounds) * f.Canvas.ViewTransform;
        var grips = new[]
        {
            (new Point(0, 0), StandardCursorType.TopLeftCorner),
            (new Point(bounds.Width / 2, 0), StandardCursorType.SizeNorthSouth),
            (new Point(bounds.Width, 0), StandardCursorType.TopRightCorner),
            (new Point(bounds.Width, bounds.Height / 2), StandardCursorType.SizeWestEast),
            (new Point(bounds.Width, bounds.Height), StandardCursorType.TopLeftCorner),
            (new Point(bounds.Width / 2, bounds.Height), StandardCursorType.SizeNorthSouth),
            (new Point(0, bounds.Height), StandardCursorType.TopRightCorner),
            (new Point(0, bounds.Height / 2), StandardCursorType.SizeWestEast)
        };
        foreach (var (grip, type) in grips)
        {
            Send(f, pointer, grip.Transform(view), InputElement.PointerMovedEvent);
            Assert.Equal(type.ToString(), f.Canvas.Cursor?.ToString());
        }

        var original = Global.CanvasSerialize(f.Editor.Draft);
        var history = f.Editor.HistoryCount;
        var bottomRight = new Point(bounds.Width, bounds.Height).Transform(view);
        Send(f, pointer, bottomRight, InputElement.PointerPressedEvent);
        Send(f, pointer, bottomRight + new Vector(23, 19), InputElement.PointerMovedEvent);
        Assert.Equal(nameof(StandardCursorType.TopLeftCorner), f.Canvas.Cursor?.ToString());
        var resized = Global.CanvasSerialize(f.Editor.Draft);
        Assert.NotEqual(original, resized);
        pointer.Capture(null);
        Assert.Null(f.Canvas.Cursor);
        Assert.False(f.Editor.IsTransactionActive);
        Assert.Equal(resized, Global.CanvasSerialize(f.Editor.Draft));
        Assert.Equal(history + 1, f.Editor.HistoryCount);
        Send(f, pointer, bottomRight + new Vector(60, 70), InputElement.PointerReleasedEvent);
        Assert.Equal(resized, Global.CanvasSerialize(f.Editor.Draft));
        Assert.Equal(history + 1, f.Editor.HistoryCount);
        Assert.True(f.Editor.Undo());
        Assert.Equal(original, Global.CanvasSerialize(f.Editor.Draft));

        Send(f, pointer, bottomRight, InputElement.PointerMovedEvent);
        Assert.NotNull(f.Canvas.Cursor);
        Send(f, pointer, bottomRight, InputElement.PointerPressedEvent);
        Send(f, pointer, bottomRight + new Vector(23, 19), InputElement.PointerMovedEvent);
        Assert.True(f.Editor.IsTransactionActive);
        f.Canvas.IsEnabled = false;
        Assert.Null(f.Canvas.Cursor);
        Assert.False(f.Editor.IsTransactionActive);
        Assert.Equal(original, Global.CanvasSerialize(f.Editor.Draft));
    }

    [AvaloniaFact]
    public async Task AlmostStationaryEdge_DoesNotTurnSmallAttractionIntoAnEnormousResize()
    {
        await using var f = await CreateAsync(configure: doc => { doc.Children[0].Style.Left = WMStyleLength.Percent(50.1); doc.Children[0].Style.Transform.Rotation = .0001; });
        using var pointer = NewPointer(false); var b = Bounds(f); var localView = Local(b) * f.Canvas.ViewTransform;
        var start = new Point(b.Width, b.Height).Transform(localView); var end = new Point(b.Width + 33, b.Height + 21).Transform(localView);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent); Send(f, pointer, end, InputElement.PointerReleasedEvent);
        using var result = await f.Renderer.RenderAsync(f.Editor.Draft, WMTemplateChangeSet.Initial());
        var actual = result!.Frame.Layers.Single(layer => layer.NodeId == "NODE").Bounds;
        Assert.Equal(b.Width + 33, actual.Width, 4); Assert.Equal(b.Height + 21, actual.Height, 4);
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public async Task LineResize_SnapsTheLengthWithoutChangingThicknessOrPerpendicularPosition(bool vertical)
    {
        await using var f = await CreateAsync(configure: doc =>
        {
            var style = doc.Children[0].Style; if (vertical) style.Width = WMStyleLength.Auto(); else style.Height = WMStyleLength.Auto();
            doc.Children[0] = new WMLine { ID = "NODE", Thickness = 3, Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal, Color = "#AA0000FF", Style = style };
        });
        using var pointer = NewPointer(false); var b = Bounds(f); var scale = f.Canvas.ViewTransform.M11;
        var start = new Point(b.X + (vertical ? b.Width / 2 : b.Width), b.Y + (vertical ? b.Height : b.Height / 2)).Transform(f.Canvas.ViewTransform);
        var end = start + new Vector(vertical ? 4 : (b.ParentWidth / 2 - b.X - b.Width) * scale + 3,
            vertical ? (b.ParentHeight / 2 - b.Y - b.Height) * scale + 3 : 4);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent); Send(f, pointer, end, InputElement.PointerReleasedEvent);
        using var result = await f.Renderer.RenderAsync(f.Editor.Draft, WMTemplateChangeSet.Initial()); f.Canvas.Present(result!);
        var actual = ScreenRect(f, Bounds(f)); var initial = ScreenRect(f, b); var middle = new Point(b.ParentWidth / 2, b.ParentHeight / 2).Transform(f.Canvas.ViewTransform);
        if (vertical) { Assert.Equal(middle.Y, actual.Bottom, 4); Assert.Equal(initial.Top, actual.Top, 4); Assert.Equal(initial.Center.X, actual.Center.X, 4); Assert.Equal(initial.Width, actual.Width, 4); }
        else { Assert.Equal(middle.X, actual.Right, 4); Assert.Equal(initial.Left, actual.Left, 4); Assert.Equal(initial.Center.Y, actual.Center.Y, 4); Assert.Equal(initial.Height, actual.Height, 4); }
        Assert.Equal(3, Assert.IsType<WMLine>(Node(f)).Thickness); Assert.Equal(2, f.Editor.HistoryCount);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesktopCornerResize_UsesBothViewportMinimumsForLockedLogoOrFreeContainer(bool logo)
    {
        await using var f = await CreateAsync(desktop: true, configure: doc =>
        {
            var style = doc.Children[0].Style;
            style.Width = WMStyleLength.Percent(40);
            style.Height = WMStyleLength.Percent(10);
            if (logo) doc.Children[0] = new WMLogo { ID = "NODE", Style = style };
        });
        using var pointer = NewPointer(false);
        var b = Bounds(f);
        var initial = ScreenRect(f, b);
        var start = initial.BottomRight;
        var end = initial.TopLeft + new Vector(2, 2);
        Send(f, pointer, start, InputElement.PointerPressedEvent);
        Send(f, pointer, end, InputElement.PointerMovedEvent);
        Send(f, pointer, end, InputElement.PointerReleasedEvent);
        using var result = await f.Renderer.RenderAsync(f.Editor.Draft, WMTemplateChangeSet.Initial());
        f.Canvas.Present(result!);
        var resized = ScreenRect(f, Bounds(f));
        Assert.Equal(initial.Left, resized.Left, 5);
        Assert.Equal(initial.Top, resized.Top, 5);
        Assert.Equal(8, resized.Height, 5);
        Assert.Equal(logo ? 8 * initial.Width / initial.Height : 8, resized.Width, 5);
        Assert.Equal(2, f.Editor.HistoryCount);
        Assert.Equal(1, Node(f).Style.Transform.ScaleX);
        Assert.Equal(1, Node(f).Style.Transform.ScaleY);
    }

    [AvaloniaTheory]
    // Moveable sizes and origin shifts measured in the Windows WebView2 editor.
    [InlineData(.319, 1, -1, 20, -13, 128, 80, 0, -13.01)]
    [InlineData(.319, 1, 0, 17, 0, 125, 66.99, 0, -.005)]
    [InlineData(.319, 0, -1, 0, -9, 108.46, 76, .23, -9.01)]
    [InlineData(.319, -1, 0, 15, 0, 93, 66.99, 15.46, -.005)]
    [InlineData(.319, 1, 1, 17, 0, 125, 67, 0, 0)]
    [InlineData(.319, -1, 1, -100, 10, 208, 77, -99.54, 0)]
    [InlineData(.22, 1, -1, 20, -13, 95, 59, 0, -12.8)]
    public async Task DesktopRootContainerResize_UsesTheOriginalViewportPixelStep(
        double zoom, int directionX, int directionY, int dx, int dy,
        double expectedWidth, double expectedHeight, double expectedX, double expectedY)
    {
        await using var f = await CreateAsync(desktop: true, configure: document =>
        {
            document.CanvasSizing.ReferenceWidth = 1080;
            document.CanvasSizing.ReferenceHeight = 810;
            document.Children[0].Style.Width = WMStyleLength.Percent(340d / 1080 * 100);
            document.Children[0].Style.Height = WMStyleLength.Percent(210d / 810 * 100);
        });
        using var pointer = NewPointer(false);
        f.Canvas.SetZoom(zoom);
        f.Canvas.SnappingEnabled = false;
        var original = Global.CanvasSerialize(f.Editor.Draft);
        var bounds = Bounds(f);
        var initial = ScreenRect(f, bounds);
        var start = new Point(initial.X + initial.Width * (directionX + 1) / 2,
            initial.Y + initial.Height * (directionY + 1) / 2);
        var end = start + new Vector(dx, dy);

        Send(f, pointer, start, InputElement.PointerPressedEvent);
        Send(f, pointer, end, InputElement.PointerMovedEvent);
        var draft = Global.CanvasSerialize(f.Editor.Draft);
        Assert.NotEqual(original, draft);
        end += new Vector(directionX * .01, directionY * .01);
        Send(f, pointer, end, InputElement.PointerMovedEvent);
        Assert.Equal(draft, Global.CanvasSerialize(f.Editor.Draft));
        Send(f, pointer, end, InputElement.PointerReleasedEvent);

        using var result = await f.Renderer.RenderAsync(f.Editor.Draft, WMTemplateChangeSet.Initial());
        f.Canvas.Present(result!);
        var resized = ScreenRect(f, Bounds(f));
        Assert.Equal(expectedWidth, resized.Width, 6);
        Assert.Equal(expectedHeight, resized.Height, 6);
        Assert.Equal(expectedX, resized.X - initial.X, 6);
        Assert.Equal(expectedY, resized.Y - initial.Y, 6);
        Assert.Equal(2, f.Editor.HistoryCount);
        Assert.True(f.Editor.Undo());
        Assert.Equal(original, Global.CanvasSerialize(f.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData(true, .319, "e", 17, 3, 129, 66.99, 0, -.005)]
    [InlineData(true, .319, "n", 3, -9, 111.65, 76, -.175, -9.01)]
    [InlineData(false, .319, "se", 20, -18, 132, 49, 0, 0)]
    [InlineData(false, .319, "se", 0, 16, 112, 83, 0, 0)]
    [InlineData(false, .319, "se", -115, -60, 8, 8, 0, 0)]
    [InlineData(false, .22, "e", 11, 0, 88, 46.2, 0, .1)]
    public async Task DesktopFreeLogoHandles_UseWebViewPixelStepsAndKeepTheirAnchor(
        bool locked, double zoom, string handle, int dx, int dy,
        double expectedWidth, double expectedHeight, double expectedX, double expectedY)
    {
        await using var f = await CreateAsync(desktop: true, configure: document =>
        {
            document.CanvasSizing.ReferenceWidth = 1080;
            document.CanvasSizing.ReferenceHeight = 810;
            document.Children[0] = new WMLogo
            {
                ID = "NODE", Percent = 20,
                Style = new()
                {
                    Position = WMPosition.Absolute, Left = WMStyleLength.Percent(24), Top = WMStyleLength.Percent(31),
                    Width = WMStyleLength.Percent(350d / 1080 * 100), Height = WMStyleLength.Percent(210d / 810 * 100)
                }
            };
        });
        var original = Global.CanvasSerialize(f.Editor.Draft);
        f.Editor.SetLogoAspectRatioLocked("NODE", locked);
        Assert.Equal(original, Global.CanvasSerialize(f.Editor.Draft));
        f.Canvas.SetZoom(zoom);
        f.Canvas.SnappingEnabled = false;
        using var pointer = NewPointer(false);
        var initial = ScreenRect(f, Bounds(f));
        var start = handle switch
        {
            "e" => new Point(initial.Right, initial.Center.Y),
            "n" => new Point(initial.Center.X, initial.Top),
            _ => initial.BottomRight
        };
        var end = start + new Vector(dx, dy);

        Send(f, pointer, start, InputElement.PointerPressedEvent);
        Send(f, pointer, end, InputElement.PointerMovedEvent);
        var resizedDraft = Global.CanvasSerialize(f.Editor.Draft);
        Send(f, pointer, end, InputElement.PointerReleasedEvent);

        Assert.Equal(resizedDraft, Global.CanvasSerialize(f.Editor.Draft));
        using var result = await f.Renderer.RenderAsync(f.Editor.Draft, WMTemplateChangeSet.Initial());
        f.Canvas.Present(result!);
        var resized = ScreenRect(f, Bounds(f));
        Assert.Equal(expectedWidth, resized.Width, 6);
        Assert.Equal(expectedHeight, resized.Height, 6);
        Assert.Equal(expectedX, resized.X - initial.X, 6);
        Assert.Equal(expectedY, resized.Y - initial.Y, 6);
        Assert.Equal(locked, f.Editor.IsLogoAspectRatioLocked("NODE"));
        Assert.Equal(2, f.Editor.HistoryCount);
        Assert.True(f.Editor.Undo());
        Assert.Equal(original, Global.CanvasSerialize(f.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData("logo", false)] [InlineData("logo", true)] [InlineData("text", false)] [InlineData("text", true)]
    public async Task CornerResize_RetainsLogoAndTextRatiosAndFixedTextBorderInsets(string kind, bool border)
    {
        var path = Path.Combine(Path.GetTempPath(), "watermark-snap-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using (var image = new SKBitmap(24, 16)) { image.Erase(SKColors.Blue); using var data = image.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, data.ToArray()); }
            await using var f = await CreateAsync(configure: doc =>
            {
                var style = doc.Children[0].Style; style.Height = WMStyleLength.Auto(); style.Width = WMStyleLength.Percent(15);
                doc.Children[0] = kind == "logo" ? new WMLogo { ID = "NODE", Path = path, Style = style }
                    : new WMText { ID = "NODE", Style = style, FontFamily = "Arial", FontSize = 2, EnableBorder = border, BorderWidth = 2, BorderPadding = 4, Exifs = [new() { Prefix = "Snap" }] };
            });
            using var pointer = NewPointer(false); var b = Bounds(f); var original = Global.CanvasSerialize(f.Editor.Draft);
            var scale = f.Canvas.ViewTransform.M11; var inset = kind == "text" && border ? 12 * f.Canvas.CurrentFrame!.CanvasWidth / 1080 : 0;
            var desiredWidth = b.ParentWidth / 2 - b.X; var ratio = (desiredWidth - inset) / (b.Width - inset);
            var desiredHeight = (b.Height - inset) * ratio + inset;
            var start = new Point(b.X + b.Width, b.Y + b.Height).Transform(f.Canvas.ViewTransform);
            // Both raw pointer dimensions would be three viewport pixels too wide.
            var end = start + new Vector((desiredWidth - b.Width) * scale + 3, (desiredHeight - b.Height) * scale);
            Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent);
            Assert.True(PinkPixels(f) > 10); Send(f, pointer, end, InputElement.PointerReleasedEvent);
            using var result = await f.Renderer.RenderAsync(f.Editor.Draft, WMTemplateChangeSet.Initial()); f.Canvas.Present(result!);
            var actual = ScreenRect(f, Bounds(f)); var initial = ScreenRect(f, b);
            Assert.Equal(new Point(b.ParentWidth / 2, 0).Transform(f.Canvas.ViewTransform).X, actual.Right, 4);
            Assert.Equal(initial.Left, actual.Left, 4); Assert.Equal(initial.Top, actual.Top, 4);
            Assert.Equal(1, Node(f).Style.Transform.ScaleX); Assert.Equal(1, Node(f).Style.Transform.ScaleY);
            if (Node(f) is WMText text)
            {
                Assert.Equal(2 * ratio, text.FontSize, 4); Assert.True(text.Style.Height.IsAuto); Assert.Equal(2, text.BorderWidth); Assert.Equal(4, text.BorderPadding);
            }
            else Assert.Equal(b.Width / b.Height, Bounds(f).Width / Bounds(f).Height, 4);
            Assert.True(f.Editor.Undo()); Assert.Equal(original, Global.CanvasSerialize(f.Editor.Draft));
        }
        finally { File.Delete(path); }
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public async Task Drag_InvertsRotatedNonuniformParentTransformsAndPreservesTheOtherScreenAxis(bool touch)
    {
        await using var f = await NestedAsync(); using var pointer = NewPointer(touch); var b = Bounds(f);
        var parent = f.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "PARENT").Bounds; var parentView = Local(parent) * f.Canvas.ViewTransform;
        var initial = ScreenRect(f, b); var delta = new Point(31, 51).Transform(parentView) - new Point().Transform(parentView);
        var targetX = initial.Right + delta.X; await PlaceTargetsAsync(f, targetX, null);
        b = Bounds(f); var start = ScreenRect(f, b).Center; var end = start + (Vector)delta + new Vector(3, 0);
        var before = Global.CanvasSerialize(f.Editor.Draft); var history = f.Editor.HistoryCount;
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent);
        var actual = ScreenRect(f, b with { Transform = Node(f).Style.Transform });
        Assert.Equal(targetX, actual.Right, 4); Assert.Equal(initial.Top + delta.Y, actual.Top, 4);
        Send(f, pointer, end, InputElement.PointerReleasedEvent); Assert.Equal(history + 1, f.Editor.HistoryCount);
        Assert.True(f.Editor.Undo()); Assert.Equal(before, Global.CanvasSerialize(f.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData(15)] [InlineData(20)]
    public async Task CornerResize_SolvesScreenGuidesWithRotatedAndNonuniformParent(double rotation)
    {
        await using var f = await NestedAsync(rotation); using var pointer = NewPointer(false); var b = Bounds(f);
        var parent = f.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "PARENT").Bounds;
        var localView = Local(b) * Local(parent) * f.Canvas.ViewTransform;
        var desired = new[] { new Point(), new Point(b.Width + 43, 0), new Point(0, b.Height + 29), new Point(b.Width + 43, b.Height + 29) }.Select(point => point.Transform(localView)).ToArray();
        var right = desired.Max(p => p.X); var bottom = desired.Max(p => p.Y); await PlaceTargetsAsync(f, right, bottom);
        var start = new Point(b.Width, b.Height).Transform(localView);
        var end = new Point(b.Width + 43, b.Height + 29).Transform(localView) + new Vector(3, 2);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent);
        Assert.True(PinkPixels(f) > 10); Send(f, pointer, end, InputElement.PointerReleasedEvent);
        using var result = await f.Renderer.RenderAsync(f.Editor.Draft, WMTemplateChangeSet.Initial()); f.Canvas.Present(result!);
        var actual = ScreenRect(f, Bounds(f)); Assert.Equal(right, actual.Right, 4); Assert.Equal(bottom, actual.Bottom, 4);
        Assert.Equal(15 == rotation ? 15 : 20, Node(f).Style.Transform.Rotation); Assert.Equal(1, Node(f).Style.Transform.ScaleX);
        var opposite = new Point().Transform(Local(Bounds(f)) * Local(parent) * f.Canvas.ViewTransform);
        Assert.Equal(new Point().Transform(localView).X, opposite.X, 4); Assert.Equal(new Point().Transform(localView).Y, opposite.Y, 4);
    }

    private static Task<Fixture> NestedAsync(double rotation = 15) => CreateAsync(configure: doc =>
    {
        var node = doc.Children[0]; node.Style.Transform.Rotation = rotation;
        node.Style.Width = WMStyleLength.Percent(25); node.Style.Height = WMStyleLength.Percent(30);
        doc.Children.Clear(); var parent = new WMContainer { ID = "PARENT", Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(15), Top = WMStyleLength.Percent(15),
            Width = WMStyleLength.Percent(70), Height = WMStyleLength.Percent(65), Transform = new() { Rotation = 25, ScaleX = 1.2, ScaleY = .7 } } };
        parent.Controls.Add(node); doc.Children.Add(parent);
    });
    private static async Task PlaceTargetsAsync(Fixture f, double screenX, double? screenY)
    {
        var frame = f.Canvas.CurrentFrame!; var point = new Point(screenX, screenY ?? 0).Transform(f.Canvas.ViewTransform.Invert());
        f.Editor.Mutate("Targets", () =>
        {
            f.Editor.Draft.Children.Add(new WMContainer { ID = "X", Transform = new(), IsLocked = true, Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(point.X / frame.CanvasWidth * 100),
                Top = WMStyleLength.Percent(80), Width = WMStyleLength.Percent(2), Height = WMStyleLength.Percent(3) } });
            if (screenY is not null) f.Editor.Draft.Children.Add(new WMContainer { ID = "Y", Transform = new(), Style = new() { Position = WMPosition.Absolute, Top = WMStyleLength.Percent(point.Y / frame.CanvasHeight * 100),
                Left = WMStyleLength.Percent(80), Width = WMStyleLength.Percent(3), Height = WMStyleLength.Percent(2) } });
        });
        using var rendered = await f.Renderer.RenderAsync(f.Editor.Draft, WMTemplateChangeSet.Initial()); f.Canvas.Present(rendered!);
    }
}
