using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileLayerTreeTests
{
    [AvaloniaTheory]
    [InlineData("undo")]
    [InlineData("redo")]
    [InlineData("edit")]
    [InlineData("transaction")]
    public async Task ChangedDraftDuringTouchDrag_ReleasesCaptureAndRejectsTheOldPointerUp(string action)
    {
        await using var fixture = await CreateAsync(); var editor = fixture.Editor;
        editor.Mutate("预备名称", () => editor.Draft.Name = "修改后");
        if (action == "redo") editor.Undo();
        fixture.Tree.Present(editor); fixture.Window.UpdateLayout();
        using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
        var grip = ById<Border>(fixture.Tree, "drag-A");
        var start = grip.TranslatePoint(grip.Bounds.Center, fixture.Window)!.Value;
        var row = ById<Border>(fixture.Tree, "layer-row-B");
        var end = row.TranslatePoint(new Point(70, row.Bounds.Height - 2), fixture.Window)!.Value;
        Touch(grip, pointer, fixture.Window, start, InputElement.PointerPressedEvent);
        Touch(fixture.Tree, pointer, fixture.Window, end, InputElement.PointerMovedEvent);
        Assert.Same(fixture.Tree, pointer.Captured);
        switch (action)
        {
            case "undo": Assert.True(editor.Undo()); break;
            case "redo": Assert.True(editor.Redo()); break;
            case "edit": editor.Mutate("其他编辑", () => editor.Draft.BackgroundColor = "#112233FF"); break;
            default: editor.BeginTransaction("其他交互"); editor.CancelTransaction(); break;
        }
        var expected = Global.CanvasSerialize(editor.Draft); var history = editor.HistoryCount; var cursor = editor.HistoryCursor;
        Assert.Null(pointer.Captured); Assert.False(fixture.Tree.TryHandleBack());
        Touch(fixture.Tree, pointer, fixture.Window, end, InputElement.PointerReleasedEvent);
        Assert.Equal(expected, Global.CanvasSerialize(editor.Draft));
        Assert.Equal(history, editor.HistoryCount); Assert.Equal(cursor, editor.HistoryCursor);
    }

    [AvaloniaFact]
    public async Task ReplacedEditor_UnsubscribesTheOldDocumentWithoutCancellingTheNewDrag()
    {
        await using var fixture = await CreateAsync(); var replacement = WMTemplateEditorState.Create(Document());
        fixture.Tree.Present(replacement); fixture.Window.UpdateLayout();
        using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
        var grip = ById<Border>(fixture.Tree, "drag-A"); var start = grip.TranslatePoint(grip.Bounds.Center, fixture.Window)!.Value;
        Touch(grip, pointer, fixture.Window, start, InputElement.PointerPressedEvent);
        fixture.Editor.Mutate("旧文档迟到编辑", () => fixture.Editor.Draft.Name = "旧文档");
        Assert.Same(fixture.Tree, pointer.Captured);
        replacement.Select("B"); Assert.Null(pointer.Captured);
        Assert.False(fixture.Tree.TryHandleBack()); Assert.Equal(1, replacement.HistoryCount);
    }

    [AvaloniaFact]
    public async Task TouchGrip_MovesOnceWithoutAMouseButton_AndIgnoresUnownedCaptureLoss()
    {
        await using var fixture = await CreateAsync(); var tree = fixture.Tree;
        using var first = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
        using var second = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, false);
        var grip = ById<Border>(tree, "drag-A"); var start = grip.TranslatePoint(grip.Bounds.Center, fixture.Window)!.Value;
        Touch(grip, first, fixture.Window, start, InputElement.PointerPressedEvent); Assert.Same(tree, first.Captured);
        var other = ById<Border>(tree, "drag-B"); Touch(other, second, fixture.Window, start, InputElement.PointerPressedEvent); Assert.Null(second.Captured);
        tree.RaiseEvent(new PointerCaptureLostEventArgs(tree, second)); Assert.Same(tree, first.Captured);
        var row = ById<Border>(tree, "layer-row-B"); var end = row.TranslatePoint(new Point(70, row.Bounds.Height - 2), fixture.Window)!.Value;
        Touch(tree, first, fixture.Window, end, InputElement.PointerMovedEvent); Touch(tree, first, fixture.Window, end, InputElement.PointerReleasedEvent);
        Assert.Null(first.Captured); Assert.Equal(new[] { "B", "A" }, fixture.Editor.Draft.Children.Select(node => node.ID)); Assert.Equal(2, fixture.Editor.HistoryCount);
        fixture.Editor.Undo(); Assert.Equal(new[] { "A", "B" }, fixture.Editor.Draft.Children.Select(node => node.ID));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InterruptedTouch_ReleasesCaptureWithoutCommitting(bool detach)
    {
        await using var fixture = await CreateAsync(); using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
        var grip = ById<Border>(fixture.Tree, "drag-A"); var start = grip.TranslatePoint(default, fixture.Window)!.Value;
        Touch(grip, pointer, fixture.Window, start, InputElement.PointerPressedEvent); Assert.Same(fixture.Tree, pointer.Captured);
        if (detach) fixture.Window.Content = null; else fixture.Tree.IsEnabled = false;
        Assert.Null(pointer.Captured); Assert.False(fixture.Tree.TryHandleBack()); Assert.Equal(1, fixture.Editor.HistoryCount);
    }

    [AvaloniaFact]
    public async Task ActionMenus_UseAnOverlayAndAreDismissedOnDocumentReplacement()
    {
        await using var fixture = await CreateAsync(); var tree = fixture.Tree;
        ById<Button>(tree, "more-A").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); fixture.Window.UpdateLayout();
        var popup = Assert.Single(tree.GetVisualDescendants().OfType<Popup>()); Assert.True(popup.IsOpen); Assert.True(popup.ShouldUseOverlayLayer); Assert.Empty(fixture.Window.OwnedWindows);
        var copy = Assert.Single(popup.Child!.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "复制");
        Assert.Contains(copy.GetVisualDescendants().OfType<PhosphorIcon>(), icon => icon.Width == 14);
        copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.False(popup.IsOpen); Assert.Equal(3, fixture.Editor.Draft.Children.Count);
        tree.Present(fixture.Editor); ById<Button>(tree, "more-A").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.True(popup.IsOpen);
        tree.Present(WMTemplateEditorState.Create(Document())); Assert.False(popup.IsOpen);
        var add = Assert.Single(tree.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "添加图层");
        add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.True(popup.IsOpen); Assert.True(tree.TryHandleBack()); Assert.False(popup.IsOpen);
    }

    private static T ById<T>(Control root, string id) where T : Control => Assert.Single(root.GetVisualDescendants().OfType<T>(), control => AutomationProperties.GetAutomationId(control) == id);
    private static void Touch(Control target, IPointer pointer, Window window, Point point, RoutedEvent routedEvent)
    {
        var properties = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other);
        target.RaiseEvent(routedEvent == InputElement.PointerPressedEvent
            ? new PointerPressedEventArgs(target, pointer, window, point, 0, properties, KeyModifiers.None)
            : routedEvent == InputElement.PointerReleasedEvent
                ? new PointerReleasedEventArgs(target, pointer, window, point, 1, properties, KeyModifiers.None, MouseButton.Left)
                : new PointerEventArgs(routedEvent, target, pointer, window, point, 1, properties, KeyModifiers.None));
    }
    private static WMCanvas Document() => new() { LayoutSchemaVersion = 2, ImageProperties = new() { Show = false }, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }, Children = new[] { "A", "B" }.Select((id, index) => (IWMControl)new WMLine { ID = id, Style = new() { Position = WMPosition.Absolute, Top = WMStyleLength.Percent(10 + index * 20), Width = WMStyleLength.Percent(40) } }).ToList() };
    private static async Task<Fixture> CreateAsync()
    {
        var editor = WMTemplateEditorState.Create(Document()); var renderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        var frame = await renderer.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial()); var tree = new DesignerLayerTree(true) { GetFrame = () => frame?.Frame }; tree.Present(editor);
        var window = new Window { Width = 393, Height = 600, Content = tree }; window.Show(); window.UpdateLayout(); return new(window, tree, editor, renderer, frame!);
    }
    private sealed record Fixture(Window Window, DesignerLayerTree Tree, WMTemplateEditorState Editor, WMNativeDesignerSession Renderer, WMNativeDesignFrame Frame) : IAsyncDisposable
    { public async ValueTask DisposeAsync() { Window.Close(); Tree.Dispose(); Frame.Dispose(); await Renderer.DisposeAsync(); } }
}
