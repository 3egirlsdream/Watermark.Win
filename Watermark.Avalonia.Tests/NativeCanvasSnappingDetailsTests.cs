using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using SkiaSharp;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativeCanvasSnappingTests
{
    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public async Task RepeatedResizeAtTheSameGuide_DoesNotScheduleRedundantRevisions(bool corner)
    {
        await using var f = await CreateAsync(); using var pointer = NewPointer(false); var b = Bounds(f); var scale = f.Canvas.ViewTransform.M11;
        var start = new Point(b.X + b.Width, b.Y + b.Height * (corner ? 1 : .5)).Transform(f.Canvas.ViewTransform);
        var end = start + new Vector((b.ParentWidth / 2 - b.X - b.Width) * scale + 3, corner ? (b.ParentHeight / 2 - b.Y - b.Height) * scale + 3 : 0);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent);
        var json = Global.CanvasSerialize(f.Editor.Draft); var revision = f.Editor.CurrentRevision;
        foreach (var offset in new[] { 1d, -1d, 1.5, -1.5 })
        {
            Send(f, pointer, end + new Vector(offset, corner ? -offset : 0), InputElement.PointerMovedEvent);
            Assert.Equal(json, Global.CanvasSerialize(f.Editor.Draft)); Assert.Equal(revision, f.Editor.CurrentRevision);
        }
        Send(f, pointer, end, InputElement.PointerReleasedEvent); Assert.Equal(2, f.Editor.HistoryCount);
    }

    [AvaloniaTheory]
    [InlineData("between", false)] [InlineData("before", false)] [InlineData("after", false)]
    [InlineData("between", true)] [InlineData("before", true)] [InlineData("after", true)]
    public async Task Drag_EqualizesGapsBetweenBeforeAndAfterVisibleNodes(string placement, bool vertical)
    {
        var first = placement == "before" ? 40d : 7d; var second = placement == "between" ? 51d : placement == "before" ? 65d : 32d;
        var desired = placement == "between" ? 28d : placement == "before" ? 13d : 57d;
        await using var f = await CreateAsync(configure: doc =>
        {
            doc.Children[0].Style.Width = doc.Children[0].Style.Height = WMStyleLength.Percent(10);
            foreach (var (id, position) in new[] { ("A", first), ("B", second) })
                doc.Children.Add(new WMContainer { ID = id, Style = new() { Position = WMPosition.Absolute,
                    Left = WMStyleLength.Percent(vertical ? 35 : position), Top = WMStyleLength.Percent(vertical ? position : 35),
                    Width = WMStyleLength.Percent(vertical ? 10 : 8), Height = WMStyleLength.Percent(vertical ? 8 : 10) } });
        });
        using var pointer = NewPointer(false); var b = Bounds(f); var start = Center(f); var scale = f.Canvas.ViewTransform.M11;
        var end = start + new Vector(((vertical ? 35 : desired) * b.ParentWidth / 100 - b.X) * scale + (vertical ? 0 : 3),
            ((vertical ? desired : 35) * b.ParentHeight / 100 - b.Y) * scale + (vertical ? 3 : 0));
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent);
        var moving = CurrentRect(f); Assert.Equal(desired, (vertical ? moving.Top / b.ParentHeight : moving.Left / b.ParentWidth) * 100, 4);
        Assert.True(PinkPixels(f) > 15); Send(f, pointer, end, InputElement.PointerReleasedEvent); Assert.Equal(0, PinkPixels(f));
    }

    [AvaloniaTheory]
    [InlineData("w")] [InlineData("e")] [InlineData("n")] [InlineData("s")] [InlineData("se")]
    public async Task Resize_SnapsActiveEdgesAndPreservesOppositeAnchors(string handle)
    {
        await using var f = await CreateAsync(); using var pointer = NewPointer(false); var b = Bounds(f);
        var start = new Point(handle.Contains('w') ? b.X : handle.Contains('e') ? b.X + b.Width : b.X + b.Width / 2,
            handle.Contains('n') ? b.Y : handle.Contains('s') ? b.Y + b.Height : b.Y + b.Height / 2).Transform(f.Canvas.ViewTransform);
        var end = start + new Vector(handle.Contains('w') ? -b.X * f.Canvas.ViewTransform.M11 + 3 : handle.Contains('e') ? (b.ParentWidth / 2 - b.X - b.Width) * f.Canvas.ViewTransform.M11 + 3 : 0,
            handle.Contains('n') ? -b.Y * f.Canvas.ViewTransform.M22 + 3 : handle.Contains('s') ? (b.ParentHeight / 2 - b.Y - b.Height) * f.Canvas.ViewTransform.M22 + 3 : 0);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent);
        Assert.True(PinkPixels(f) > 20);
        Send(f, pointer, end, InputElement.PointerReleasedEvent);
        Assert.Equal(0, PinkPixels(f));
        using var rendered = await f.Renderer.RenderAsync(f.Editor.Draft, new(f.Editor.CurrentRevision, WMTemplateChangePhase.Commit, WMTemplateChangeKind.Layout, ["NODE"], "Resize"));
        f.Canvas.Present(rendered!); var actual = ScreenRect(f, Bounds(f)); var original = ScreenRect(f, b);
        var canvasOrigin = new Point().Transform(f.Canvas.ViewTransform); var canvasCenter = new Point(b.ParentWidth / 2, b.ParentHeight / 2).Transform(f.Canvas.ViewTransform);
        if (handle.Contains('w')) { Assert.Equal(canvasOrigin.X, actual.Left, 4); Assert.Equal(original.Right, actual.Right, 4); }
        else if (handle.Contains('e')) { Assert.Equal(canvasCenter.X, actual.Right, 4); Assert.Equal(original.Left, actual.Left, 4); }
        else Assert.Equal(original.Left, actual.Left, 4);
        if (handle.Contains('n')) { Assert.Equal(canvasOrigin.Y, actual.Top, 4); Assert.Equal(original.Bottom, actual.Bottom, 4); }
        else if (handle.Contains('s')) { Assert.Equal(canvasCenter.Y, actual.Bottom, 4); Assert.Equal(original.Top, actual.Top, 4); }
        else Assert.Equal(original.Top, actual.Top, 4);
        Assert.Equal(2, f.Editor.HistoryCount); Assert.Equal(1, Node(f).Style.Transform.ScaleX); Assert.Equal(1, Node(f).Style.Transform.ScaleY);
    }

    [AvaloniaTheory]
    [InlineData("release")] [InlineData("escape")] [InlineData("disable")] [InlineData("detach")] [InlineData("snapping")]
    public async Task Guides_AreViewportOnlyAndClearOnEveryGestureExit(string action)
    {
        await using var f = await CreateAsync(); using var pointer = NewPointer(false); var b = Bounds(f); var start = Center(f);
        var before = Global.CanvasSerialize(f.Editor.Draft); var end = start + new Vector((b.ParentWidth / 2 - b.X - b.Width / 2) * f.Canvas.ViewTransform.M11 + 3, 0);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent); Assert.True(PinkPixels(f) > 100);
        if (action == "release") Send(f, pointer, end, InputElement.PointerReleasedEvent);
        else if (action == "escape") SendKey(f, Key.Escape, true);
        else if (action == "disable") f.Canvas.IsEnabled = false;
        else if (action == "detach") f.Window.Content = null;
        else f.Canvas.SnappingEnabled = false;
        Assert.Equal(0, PinkPixels(f));
        if (action is "escape" or "disable" or "detach") { Assert.Equal(before, Global.CanvasSerialize(f.Editor.Draft)); Assert.Null(pointer.Captured); }
        if (action == "snapping") Send(f, pointer, end, InputElement.PointerReleasedEvent);
        Assert.False(f.Editor.IsTransactionActive);
        Assert.DoesNotContain("Snap", Global.CanvasSerialize(f.Editor.Draft), StringComparison.OrdinalIgnoreCase);
    }

    [AvaloniaFact]
    public async Task AltKeys_ClearGuidesImmediatelyAndDisabledSnappingPreservesRawGeometry()
    {
        await using var f = await CreateAsync(); using var pointer = NewPointer(false); var b = Bounds(f); var start = Center(f);
        var end = start + new Vector((b.ParentWidth / 2 - b.X - b.Width / 2) * f.Canvas.ViewTransform.M11 + 3, 0);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent); Assert.True(PinkPixels(f) > 100);
        SendKey(f, Key.LeftAlt, true); Assert.Equal(0, PinkPixels(f)); Send(f, pointer, end, InputElement.PointerMovedEvent);
        Assert.Equal(3, (CurrentRect(f).Center.X - b.ParentWidth / 2) * f.Canvas.ViewTransform.M11, 4);
        SendKey(f, Key.LeftAlt, false); Send(f, pointer, end, InputElement.PointerMovedEvent); Assert.True(PinkPixels(f) > 100);
        f.Canvas.SnappingEnabled = false; Send(f, pointer, end, InputElement.PointerMovedEvent);
        Assert.Equal(3, (CurrentRect(f).Center.X - b.ParentWidth / 2) * f.Canvas.ViewTransform.M11, 4);
        Send(f, pointer, end, InputElement.PointerReleasedEvent); Assert.Equal(2, f.Editor.HistoryCount);
    }

    [AvaloniaFact]
    public async Task SnappedDrag_ReusesTheSharedSceneAndExportMatchesCanonicalPixels()
    {
        await using var f = await CreateAsync(target: true); using var pointer = NewPointer(false); var b = Bounds(f); var start = Center(f);
        var metrics = f.Renderer.Metrics!; var feedback = 0; f.Canvas.Snapped += () => feedback++;
        var changes = new List<WMTemplateChangeSet>(); f.Editor.DetailedChanged += changes.Add;
        var end = start + new Vector((b.ParentWidth / 2 - b.X - b.Width / 2) * f.Canvas.ViewTransform.M11 + 3, 0);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent);
        Assert.Equal(1, feedback); using var rendered = await f.Renderer.RenderAsync(f.Editor.Draft, changes.Last()); f.Canvas.Present(rendered!);
        var ready = f.Renderer.Metrics!; Assert.Equal(metrics.DecodeCount, ready.DecodeCount); Assert.Equal(metrics.LayerRasterCount, ready.LayerRasterCount);
        Assert.Equal(metrics.CompositeCount + 1, ready.CompositeCount); Assert.Equal(metrics.EncodeCount, ready.EncodeCount);
        var revisions = f.Editor.CurrentRevision;
        Send(f, pointer, end - new Vector(1, 0), InputElement.PointerMovedEvent); Assert.Equal(revisions, f.Editor.CurrentRevision);
        PinkPixels(f); PinkPixels(f); Assert.Equal(ready, f.Renderer.Metrics); Assert.Equal(1, feedback);
        Send(f, pointer, end, InputElement.PointerReleasedEvent); using var committed = await f.Renderer.RenderAsync(f.Editor.Draft, changes.Last());
        var committedMetrics = f.Renderer.Metrics!;
        Assert.Equal(ready.DecodeCount, committedMetrics.DecodeCount); Assert.Equal(ready.LayoutCount, committedMetrics.LayoutCount);
        Assert.Equal(ready.LayerRasterCount, committedMetrics.LayerRasterCount); Assert.Equal(ready.CompositeCount, committedMetrics.CompositeCount);
        Assert.Equal(ready.EncodeCount, committedMetrics.EncodeCount); Assert.True(committedMetrics.CacheHitCount > ready.CacheHitCount);
        var exported = await f.Renderer.FlushAsync(); var canonical = await new WatermarkHelper().GenerationDesignPreviewAsync(f.Editor.Draft, null);
        using var expected = SKBitmap.Decode(canonical.ImageBytes); using var actual = SKBitmap.Decode(exported!.ImageBytes); Assert.Equal(expected.Pixels, actual.Pixels);
        var flushed = f.Renderer.Metrics; await f.Renderer.FlushAsync(); Assert.Equal(flushed, f.Renderer.Metrics);
    }

    private static void SendKey(Fixture f, Key key, bool down) => f.Canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = down ? InputElement.KeyDownEvent : InputElement.KeyUpEvent, Key = key });
    private static Matrix Local(WMDesignBounds b) => Matrix.CreateTranslation(-b.Width / 2, -b.Height / 2) * Matrix.CreateScale(b.Transform.ScaleX, b.Transform.ScaleY)
        * Matrix.CreateRotation(b.Transform.Rotation * Math.PI / 180) * Matrix.CreateTranslation(b.X + b.Width / 2 + b.ParentWidth * b.Transform.OffsetXPercent / 100, b.Y + b.Height / 2 + b.ParentHeight * b.Transform.OffsetYPercent / 100);
    private static Rect ScreenRect(Fixture f, WMDesignBounds b)
    {
        var matrix = Local(b); var parent = b.ParentId;
        while (f.Canvas.CurrentFrame!.Layers.FirstOrDefault(layer => layer.NodeId == parent) is { } layer) { matrix *= Local(layer.Bounds); parent = layer.ParentId; }
        matrix *= f.Canvas.ViewTransform;
        var corners = new[] { new Point(), new Point(b.Width, 0), new Point(0, b.Height), new Point(b.Width, b.Height) }.Select(point => point.Transform(matrix)).ToArray();
        return new Rect(new Point(corners.Min(p => p.X), corners.Min(p => p.Y)), new Point(corners.Max(p => p.X), corners.Max(p => p.Y)));
    }
    private static int PinkPixels(Fixture f)
    {
        using var image = new RenderTargetBitmap(new PixelSize(800, 600)); image.Render(f.Canvas); using var stream = new MemoryStream(); image.Save(stream); stream.Position = 0;
        // A one-pixel guide at an integer coordinate covers half of each adjacent pixel.
        using var bitmap = SKBitmap.Decode(stream); return bitmap.Pixels.Count(color => color.Red > 240 && color.Green is > 60 and < 200
            && color.Blue - color.Green is > 10 and < 40 && color.Red - color.Green > 45);
    }
}
