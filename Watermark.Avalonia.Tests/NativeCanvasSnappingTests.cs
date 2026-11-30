using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativeCanvasSnappingTests
{
    [AvaloniaTheory]
    [InlineData("left", false)] [InlineData("left", true)]
    [InlineData("center", false)] [InlineData("center", true)]
    [InlineData("right", false)] [InlineData("right", true)]
    [InlineData("top", false)] [InlineData("top", true)]
    [InlineData("middle", false)] [InlineData("middle", true)]
    [InlineData("bottom", false)] [InlineData("bottom", true)]
    public async Task Drag_SnapsToCanvasEdgesAndCenters_InOneUndoTransaction(string anchor, bool touch)
    {
        await using var f = await CreateAsync(); using var pointer = NewPointer(touch);
        var original = Global.CanvasSerialize(f.Editor.Draft); var b = Bounds(f); var start = Center(f);
        var horizontal = anchor is "left" or "center" or "right";
        var factor = anchor is "left" or "top" ? 0 : anchor is "center" or "middle" ? .5 : 1;
        var target = horizontal ? b.ParentWidth * factor : b.ParentHeight * factor;
        var current = horizontal ? b.X + b.Width * factor : b.Y + b.Height * factor;
        var movement = (target - current) * f.Canvas.ViewTransform.M11 + 3;
        var end = start + (horizontal ? new Vector(movement, 0) : new Vector(0, movement));
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent);
        var rect = CurrentRect(f); var actual = horizontal ? rect.X + rect.Width * factor : rect.Y + rect.Height * factor;
        Assert.Equal(target, actual, 4); Assert.Equal(1, f.Editor.HistoryCount);
        Send(f, pointer, end, InputElement.PointerReleasedEvent);
        Assert.Equal(2, f.Editor.HistoryCount); Assert.False(f.Editor.IsTransactionActive);
        Assert.True(f.Editor.Undo()); Assert.Equal(original, Global.CanvasSerialize(f.Editor.Draft));
    }

    [AvaloniaTheory]
    [InlineData(.5, 4, true)] [InlineData(2, 4, true)]
    [InlineData(.5, 6, false)] [InlineData(2, 6, false)]
    public async Task SnapThreshold_RemainsFiveViewportPixelsAtEveryZoom(double zoom, double offset, bool snaps)
    {
        await using var f = await CreateAsync(); f.Canvas.SetZoom(zoom); using var pointer = NewPointer(false);
        var b = Bounds(f); var start = Center(f); var scale = f.Canvas.ViewTransform.M11;
        var end = start + new Vector((b.ParentWidth / 2 - b.X - b.Width / 2) * scale + offset, 0);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent);
        var rect = CurrentRect(f); Assert.Equal(snaps ? 0 : offset, (rect.Center.X - b.ParentWidth / 2) * scale, 4);
        Send(f, pointer, end, InputElement.PointerReleasedEvent);
    }

    [AvaloniaFact]
    public async Task Alt_TemporarilyBypassesSnappingAndReleasingItRestoresTheSameGesture()
    {
        await using var f = await CreateAsync(); using var pointer = NewPointer(false);
        var b = Bounds(f); var start = Center(f); var scale = f.Canvas.ViewTransform.M11;
        var end = start + new Vector((b.ParentWidth / 2 - b.X - b.Width / 2) * scale + 3, 0);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent, KeyModifiers.Alt);
        Assert.Equal(3, (CurrentRect(f).Center.X - b.ParentWidth / 2) * scale, 4);
        Send(f, pointer, end, InputElement.PointerMovedEvent); Assert.Equal(b.ParentWidth / 2, CurrentRect(f).Center.X, 4);
        Send(f, pointer, end, InputElement.PointerReleasedEvent); Assert.Equal(2, f.Editor.HistoryCount);
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public async Task Drag_AlignsWithVisibleSiblingEdgesAndCenters(bool center)
    {
        await using var f = await CreateAsync(target: true); using var pointer = NewPointer(false);
        var b = Bounds(f); var target = f.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "TARGET").Bounds;
        var desired = center ? target.X + target.Width / 2 : target.X;
        var original = center ? b.X + b.Width / 2 : b.X + b.Width;
        var start = Center(f); var end = start + new Vector((desired - original) * f.Canvas.ViewTransform.M11 + 3, 0);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent);
        var rect = CurrentRect(f); Assert.Equal(desired, center ? rect.Center.X : rect.Right, 4);
        Send(f, pointer, end, InputElement.PointerReleasedEvent);
    }

    [AvaloniaTheory]
    [InlineData(false)] [InlineData(true)]
    public async Task HiddenNodesAndTheirChildren_DoNotAttractTheDraggedNode(bool hiddenParent)
    {
        await using var f = await CreateAsync(target: true, hidden: true, hiddenParent: hiddenParent); using var pointer = NewPointer(false);
        var b = Bounds(f); var scale = f.Canvas.ViewTransform.M11; var desired = b.ParentWidth * .57;
        var start = Center(f); var end = start + new Vector((desired - b.X - b.Width) * scale + 3, 0);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent);
        Assert.Equal(3, (CurrentRect(f).Right - desired) * scale, 4);
        Send(f, pointer, end, InputElement.PointerReleasedEvent);
    }

    [AvaloniaFact]
    public async Task MovingContainer_DoesNotSnapToItsOwnMovingDescendants()
    {
        await using var f = await CreateAsync(descendant: true); using var pointer = NewPointer(false);
        var start = Center(f); var end = start + new Vector(1.5, 0); var b = Bounds(f);
        Send(f, pointer, start, InputElement.PointerPressedEvent); Send(f, pointer, end, InputElement.PointerMovedEvent);
        Assert.Equal(1.5, (CurrentRect(f).Left - b.X) * f.Canvas.ViewTransform.M11, 4);
        Send(f, pointer, end, InputElement.PointerReleasedEvent);
    }

    [AvaloniaTheory]
    [InlineData("tap")]
    [InlineData("drag")]
    [InlineData("drag-with-shift")]
    [InlineData("return-to-child")]
    [InlineData("escape")]
    [InlineData("capture-lost")]
    public async Task DesktopCanvas_DistinguishesASubLayerTapFromASelectedContainerDrag(string action)
    {
        await using var f = await CreateAsync(descendant: true, desktop: true, configure: document =>
        {
            var parent = Assert.IsType<WMContainer>(Assert.Single(document.Children));
            var child = Assert.IsType<WMContainer>(Assert.Single(parent.Controls));
            child.Style.Left = child.Style.Top = WMStyleLength.Percent(0);
            child.Style.Width = child.Style.Height = WMStyleLength.Percent(100);
        });
        using var pointer = NewPointer(false);
        var start = Center(f);
        var original = Global.CanvasSerialize(f.Editor.Draft);
        var childBefore = WMControlTree.Find(f.Editor.Draft, "CHILD")!.Style.Transform.OffsetXPercent;
        var history = f.Editor.HistoryCount;
        var revision = f.Editor.CurrentRevision;
        var drag = action is "drag" or "drag-with-shift";
        var modifiers = action == "drag-with-shift" ? KeyModifiers.Shift : KeyModifiers.None;

        Send(f, pointer, start, InputElement.PointerPressedEvent);
        Send(f, pointer, start + new Vector(3, 4), InputElement.PointerMovedEvent);
        Assert.Equal("NODE", f.Editor.SelectedControlId);
        Assert.False(f.Editor.IsTransactionActive);
        Assert.Equal(revision, f.Editor.CurrentRevision);

        if (action != "tap")
        {
            Send(f, pointer, start + new Vector(6, 0), InputElement.PointerMovedEvent);
            Assert.True(f.Editor.IsTransactionActive);
            Assert.Equal(6, (CurrentRect(f).X - Bounds(f).X) * f.Canvas.ViewTransform.M11, 4);
            Assert.Equal(childBefore, WMControlTree.Find(f.Editor.Draft, "CHILD")!.Style.Transform.OffsetXPercent);
        }

        if (action == "escape")
            f.Canvas.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        if (action == "capture-lost")
        {
            pointer.Capture(null);
            Assert.False(f.Canvas.IsInteracting);
            Assert.False(f.Editor.IsTransactionActive);
            Assert.Equal(history + 1, f.Editor.HistoryCount);
        }
        var bounds = Bounds(f);
        var scale = f.Canvas.ViewTransform.M11;
        var nearCenter = (bounds.ParentHeight / 2 - bounds.Y - bounds.Height / 2) * scale + 3;
        var displacement = action is "tap" or "return-to-child" ? new Vector(5, 0) : new Vector(18, nearCenter);
        if (drag)
        {
            var preview = displacement - new Vector(12, 3);
            Send(f, pointer, start + preview, InputElement.PointerMovedEvent, modifiers);
            Assert.Equal(preview.X, (CurrentRect(f).X - bounds.X) * scale, 4);
            Assert.Equal(preview.Y, (CurrentRect(f).Y - bounds.Y) * scale, 4);
        }
        Send(f, pointer, start + displacement, InputElement.PointerReleasedEvent, modifiers);

        Assert.False(f.Canvas.IsInteracting);
        Assert.False(f.Editor.IsTransactionActive);
        Assert.Equal(action is "tap" or "return-to-child" ? "CHILD" : "NODE", f.Editor.SelectedControlId);
        Assert.Equal(history + (drag || action == "capture-lost" ? 1 : 0), f.Editor.HistoryCount);
        if (drag || action == "capture-lost")
        {
            var committed = drag ? displacement : new Vector(6, 0);
            Assert.Equal(committed.X, (CurrentRect(f).X - bounds.X) * scale, 4);
            Assert.Equal(committed.Y, (CurrentRect(f).Y - bounds.Y) * scale, 4);
            Assert.Equal(childBefore, WMControlTree.Find(f.Editor.Draft, "CHILD")!.Style.Transform.OffsetXPercent);
            var savedDraft = Global.CanvasSerialize(f.Editor.Draft);
            Assert.True(f.Editor.Undo());
            Assert.Equal(original, Global.CanvasSerialize(f.Editor.Draft));
            Assert.True(f.Editor.Redo());
            Assert.Equal(savedDraft, Global.CanvasSerialize(f.Editor.Draft));
            Assert.True(f.Editor.Undo());
        }
        Assert.Equal(original, Global.CanvasSerialize(f.Editor.Draft));
    }

    private static WMDesignBounds Bounds(Fixture f) => f.Canvas.CurrentFrame!.Layers.Single(layer => layer.NodeId == "NODE").Bounds;
    private static IWMControl Node(Fixture f) => WMControlTree.Find(f.Editor.Draft, "NODE")!;
    private static Rect CurrentRect(Fixture f)
    { var b = Bounds(f); var t = Node(f).Style.Transform; return new Rect(b.X + t.OffsetXPercent * b.ParentWidth / 100, b.Y + t.OffsetYPercent * b.ParentHeight / 100, b.Width, b.Height); }
    private static Point Center(Fixture f) { var b = Bounds(f); return new Point(b.X + b.Width / 2, b.Y + b.Height / 2).Transform(f.Canvas.ViewTransform); }
    private static Pointer NewPointer(bool touch) => new(Pointer.GetNextFreeId(), touch ? PointerType.Touch : PointerType.Mouse, true);
    private static void Send(Fixture f, IPointer pointer, Point point, RoutedEvent routed, KeyModifiers modifiers = KeyModifiers.None)
    {
        var released = routed == InputElement.PointerReleasedEvent;
        var properties = new PointerPointProperties(pointer.Type == PointerType.Touch || released ? RawInputModifiers.None : RawInputModifiers.LeftMouseButton,
            released ? PointerUpdateKind.LeftButtonReleased : routed == InputElement.PointerPressedEvent ? PointerUpdateKind.LeftButtonPressed : PointerUpdateKind.Other);
        f.Canvas.RaiseEvent(routed == InputElement.PointerPressedEvent ? new PointerPressedEventArgs(f.Canvas, pointer, f.Window, point, 0, properties, modifiers)
            : released ? new PointerReleasedEventArgs(f.Canvas, pointer, f.Window, point, 1, properties, modifiers, MouseButton.Left)
            : new PointerEventArgs(routed, f.Canvas, pointer, f.Window, point, 1, properties, modifiers));
    }
    private static async Task<Fixture> CreateAsync(bool target = false, bool hidden = false, bool hiddenParent = false, bool descendant = false, Action<WMCanvas>? configure = null, bool desktop = false)
    {
        var document = new WMCanvas { LayoutSchemaVersion = 2, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 600, ReferenceHeight = 400 }, ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF" };
        var node = new WMContainer { ID = "NODE", BackgroundColor = "#4318FFFF", Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(25), Width = WMStyleLength.Percent(10), Height = WMStyleLength.Percent(15) } };
        if (descendant) node.Controls.Add(new WMContainer { ID = "CHILD", Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(5), Top = WMStyleLength.Percent(5), Width = WMStyleLength.Percent(30), Height = WMStyleLength.Percent(30) } });
        document.Children.Add(node);
        if (target)
        {
            var other = new WMContainer { ID = "TARGET", Enabled = !hidden || hiddenParent, BackgroundColor = "#00AA00FF", Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(57), Top = WMStyleLength.Percent(60), Width = WMStyleLength.Percent(17), Height = WMStyleLength.Percent(15) } };
            if (hiddenParent) { var parent = new WMContainer { ID = "HIDDEN", Enabled = false, Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(100), Height = WMStyleLength.Percent(100) } }; parent.Controls.Add(other); document.Children.Add(parent); }
            else document.Children.Add(other);
        }
        configure?.Invoke(document);
        var editor = WMTemplateEditorState.Create(document, trackDefaultPrimary: false, upgradeLayoutToV3: false); editor.Select("NODE"); var renderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        using var frame = await renderer.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial()); var canvas = new TemplateCanvas { Editor = editor, DesktopDesignerViewport = desktop }; canvas.Present(frame!);
        var window = new Window { Width = 800, Height = 600, Content = canvas }; window.Show(); window.UpdateLayout(); return new(window, canvas, editor, renderer);
    }
    private sealed record Fixture(Window Window, TemplateCanvas Canvas, WMTemplateEditorState Editor, WMNativeDesignerSession Renderer) : IAsyncDisposable
    { public async ValueTask DisposeAsync() { Window.Close(); Canvas.Dispose(); await Renderer.DisposeAsync(); } }
}
