using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeLayerTreeTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoryShortcutDuringLayerDrag_CancelsTheOldDropWithoutAddingAnotherEdit(bool redo)
    {
        var window = new MainWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!;
            editor.Mutate("预备名称", () => WMControlTree.Find(editor.Draft, "OUTSIDE")!.Name = "另一个名称", WMTemplateChangeKind.Selection);
            if (redo) editor.Undo();
            await Settled(window, renderer);
            var handle = Assert.Single(tree.GetVisualDescendants().OfType<Border>(), row => AutomationProperties.GetAutomationId(row) == "drag-OUTSIDE");
            var start = handle.TranslatePoint(new Point(8, 12), window)!.Value;
            var target = Row(tree, "ROOT").TranslatePoint(new Point(100, 16), window)!.Value;
            window.MouseDown(start, MouseButton.Left); window.MouseMove(target);
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control | (redo ? RawInputModifiers.Shift : RawInputModifiers.None));
            await Settled(window, renderer);
            Assert.Equal(redo ? "另一个名称" : "", WMControlTree.Find(editor.Draft, "OUTSIDE")!.Name ?? "");
            var expected = Global.CanvasSerialize(editor.Draft); var history = editor.HistoryCount; var cursor = editor.HistoryCursor;
            var metrics = renderer.Metrics;
            window.MouseUp(target, MouseButton.Left);
            Assert.Equal(expected, Global.CanvasSerialize(editor.Draft));
            Assert.Equal(history, editor.HistoryCount); Assert.Equal(cursor, editor.HistoryCursor);
            Assert.Equal(metrics, renderer.Metrics); Assert.False(tree.TryHandleBack());
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task Tree_ShowsTheRealDepthAndCollapseDoesNotEditOrRender()
    {
        var window = new MainWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!;
            var metrics = renderer.Metrics; var history = editor.HistoryCount;
            Assert.Equal(32, Row(tree, "INNER-LINE").Bounds.Height);
            Assert.Equal(28, Row(tree, "INNER-LINE").Padding.Left - Row(tree, "ROOT").Padding.Left);
            Click(Button(tree, "collapse-ROOT")); Assert.DoesNotContain(tree.GetVisualDescendants().OfType<Border>(), row => AutomationProperties.GetAutomationId(row) == "layer-row-INNER-LINE");
            Click(Button(tree, "collapse-ROOT")); Assert.NotNull(Row(tree, "INNER-LINE"));
            editor.Select("INNER-LINE"); Assert.Equal(history, editor.HistoryCount); Assert.Equal(metrics, renderer.Metrics);
            editor.BeginTransaction("空事务"); editor.CommitTransaction();
            Assert.Equal(editor.CanUndo, ByName(window, "撤销").IsEnabled);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task RenameVisibilityLockAndUndoUseTheCanonicalHistory()
    {
        var window = new MainWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!; var history = editor.HistoryCount;
            tree.BeginRename("OUTSIDE"); await Until(() => tree.GetVisualDescendants().OfType<TextBox>().Any());
            var input = Assert.Single(tree.GetVisualDescendants().OfType<TextBox>()); input.Text = "  改名后的线  "; input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal("改名后的线", WMControlTree.Find(editor.Draft, "OUTSIDE")!.Name); Assert.Equal(history + 1, editor.HistoryCount);
            tree.BeginRename("OUTSIDE"); input = Assert.Single(tree.GetVisualDescendants().OfType<TextBox>()); input.Text = "取消的名称";
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Assert.Equal("改名后的线", WMControlTree.Find(editor.Draft, "OUTSIDE")!.Name); Assert.Equal(history + 1, editor.HistoryCount);
            Click(Button(tree, "visible-OUTSIDE")); Assert.False(WMControlTree.Find(editor.Draft, "OUTSIDE")!.Enabled);
            await Settled(window, renderer); var paint = renderer.Metrics;
            Click(Button(tree, "lock-OUTSIDE")); Assert.True(WMControlTree.Find(editor.Draft, "OUTSIDE")!.IsLocked); Assert.Equal(paint, renderer.Metrics);
            editor.Undo(); Assert.False(WMControlTree.Find(editor.Draft, "OUTSIDE")!.IsLocked);
            editor.Undo(); Assert.True(WMControlTree.Find(editor.Draft, "OUTSIDE")!.Enabled);
            editor.Redo(); Assert.False(WMControlTree.Find(editor.Draft, "OUTSIDE")!.Enabled);
        }
        finally { await Close(window); }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RealPointerReparenting_MatchesTheCanonicalPixelsWithOneTransactionAndOneComposite(bool sameSize)
    {
        var document = Document(); document.Children.RemoveAt(0); // Use an empty transparent destination.
        document.Children.Insert(0, new WMContainer { ID = "TARGET", Style = new() { Position = WMPosition.Absolute,
            Left = WMStyleLength.Percent(sameSize ? 0 : 20), Top = WMStyleLength.Percent(sameSize ? 0 : 20),
            Width = WMStyleLength.Percent(sameSize ? 100 : 60), Height = WMStyleLength.Percent(sameSize ? 100 : 60), Overflow = WMOverflow.Visible } });
        var window = new MainWindow(document); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!;
            var before = renderer.Metrics!; var history = editor.HistoryCount;
            var original = await renderer.FlushAsync(); using var expected = SKBitmap.Decode(original!.ImageBytes);
            before = renderer.Metrics!;
            var handle = Assert.Single(tree.GetVisualDescendants().OfType<Border>(), row => AutomationProperties.GetAutomationId(row) == "drag-OUTSIDE");
            var start = handle.TranslatePoint(new Point(8, 12), window)!.Value; var target = Row(tree, "TARGET").TranslatePoint(new Point(100, 16), window)!.Value;
            window.MouseDown(start, MouseButton.Left); window.MouseMove(start + new Vector(6, 0)); window.MouseMove(target); window.MouseUp(target, MouseButton.Left);
            Assert.Equal("TARGET", WMControlTree.FindParent(editor.Draft, "OUTSIDE")?.ID); Assert.Equal(history + 1, editor.HistoryCount);
            await Settled(window, renderer); Assert.Equal(before.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(before.CompositeCount + 1, renderer.Metrics.CompositeCount);
            var result = await renderer.FlushAsync(); using var actual = SKBitmap.Decode(result!.ImageBytes);
            if (sameSize) Assert.Equal(expected.Pixels, actual.Pixels);
            var canonical = await new WatermarkHelper().GenerationDesignPreviewAsync(editor.Draft, null);
            using var reference = SKBitmap.Decode(canonical.ImageBytes); Assert.Equal(reference.Pixels, actual.Pixels);
            Assert.Equal(30, WMControlTree.Find(editor.Draft, "OUTSIDE")!.Style.Width.Value);
            editor.Undo(); Assert.Null(WMControlTree.FindParent(editor.Draft, "OUTSIDE"));
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task AThinRootLine_RemainsVisibleAfterMovingIntoANewShortContainer()
    {
        var document = Document(); document.Children.Clear();
        document.CanvasSizing.ReferenceWidth = 1080; document.CanvasSizing.ReferenceHeight = 1080;
        WMControlTree.Add(document, new WMLine { ID = "THIN", Thickness = 1 }, null);
        var lineId = document.Children[0].ID;
        var window = new MainWindow(document); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!;
            WMContainer? target = null;
            editor.Mutate("添加图层", () => target = (WMContainer)WMControlTree.Add(editor.Draft, typeof(WMContainer), null), WMTemplateChangeKind.All);
            await Settled(window, renderer);
            var original = await renderer.FlushAsync(); using var before = SKBitmap.Decode(original!.ImageBytes);
            Assert.Contains(before.Pixels, pixel => pixel.Red < 100 && pixel.Alpha > 0);
            var metrics = renderer.Metrics!;
            Assert.True(tree.MoveLayer(lineId, target!.ID, 0)); await Settled(window, renderer);
            Assert.Equal(metrics.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(metrics.CompositeCount + 1, renderer.Metrics.CompositeCount);
            Assert.Equal(metrics.EncodeCount, renderer.Metrics.EncodeCount);
            var result = await renderer.FlushAsync(); using var after = SKBitmap.Decode(result!.ImageBytes);
            var canonical = await new WatermarkHelper().GenerationDesignPreviewAsync(editor.Draft, null);
            using var reference = SKBitmap.Decode(canonical.ImageBytes);
            Assert.Equal(reference.Pixels, after.Pixels);
            Assert.Contains(after.Pixels, pixel => pixel.Red < 100 && pixel.Alpha > 0);
            Assert.Contains(surface.CurrentFrame!.Layers, layer => layer.NodeId == target.ID && layer.IsVisible);
            Assert.Contains(surface.CurrentFrame!.Layers, layer => layer.NodeId == lineId && layer.IsVisible && layer.ParentId == target.ID);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task InvalidMovesAndCancelledPointerDrags_DoNotChangeHistoryOrRender()
    {
        var window = new MainWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!; var history = editor.HistoryCount; var metrics = renderer.Metrics;
            Assert.False(tree.MoveLayer("ROOT", "ROOT", 0)); Assert.False(tree.MoveLayer("ROOT", "INNER", 0));
            Assert.False(tree.MoveLayer("OTHER", "INNER", 0)); Assert.False(tree.MoveLayer("OUTSIDE", null, -1));
            Assert.False(tree.MoveLayer("OUTSIDE", null, 100)); Assert.False(tree.MoveLayer("OUTSIDE", null, 1));
            var handle = Assert.Single(tree.GetVisualDescendants().OfType<Border>(), row => AutomationProperties.GetAutomationId(row) == "drag-OUTSIDE");
            var start = handle.TranslatePoint(new Point(8, 12), window)!.Value; var target = Row(tree, "ROOT").TranslatePoint(new Point(100, 16), window)!.Value;
            window.MouseDown(start, MouseButton.Left); window.MouseMove(target); window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); window.MouseUp(target, MouseButton.Left);
            Assert.Null(WMControlTree.FindParent(editor.Draft, "OUTSIDE")); Assert.Equal(history, editor.HistoryCount); Assert.Equal(metrics, renderer.Metrics);
            Click(Button(tree, "lock-OUTSIDE")); history = editor.HistoryCount; metrics = renderer.Metrics;
            Assert.False(tree.MoveLayer("OUTSIDE", "ROOT", 0)); Assert.Equal(history, editor.HistoryCount); Assert.Equal(metrics, renderer.Metrics);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task CopyAndConfirmedContainerDeletion_RemainUndoableAndBlockCloseWhilePending()
    {
        var window = new MainWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!; var history = editor.HistoryCount;
            tree.Duplicate("ROOT"); Assert.Equal(history + 1, editor.HistoryCount);
            var flattened = WMControlTree.Flatten(editor.Draft); Assert.Equal(flattened.Count, flattened.Select(node => node.ID).Distinct().Count());
            var copied = Assert.IsType<WMContainer>(editor.Draft.Children[1]); Assert.Equal(2, copied.Controls.Count); Assert.Equal(copied.ID, copied.Controls[0].PNode.PID);
            var confirm = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            tree.ConfirmDeleteAsync = (_, count) => { Assert.Equal(3, count); return confirm.Task; };
            var deleting = tree.DeleteAsync(copied.ID); Assert.True(tree.IsBusy); Assert.False(await window.RequestCloseAsync());
            window.Close(); Assert.True(window.IsVisible); confirm.SetResult(false); await deleting; Assert.NotNull(WMControlTree.Find(editor.Draft, copied.ID));
            tree.ConfirmDeleteAsync = (_, _) => Task.FromResult(true); await tree.DeleteAsync(copied.ID);
            Assert.Null(WMControlTree.Find(editor.Draft, copied.ID)); editor.Undo(); Assert.NotNull(WMControlTree.Find(editor.Draft, copied.ID));
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task InspectorCommands_UseTheSameConfirmationAndDuplicationAsTheLayerTree()
    {
        var document = Document(); document.Children[0].Name = null!;
        var window = new MainWindow(document); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!;
            editor.Select("ROOT");
            var inspector = window.GetVisualDescendants().OfType<TemplateInspector>().Single();
            await Until(() => inspector.GetVisualDescendants().OfType<TextBox>().Any(input => input.Text == "容器"));
            var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            tree.ConfirmDeleteAsync = (_, count) => { Assert.Equal(3, count); return pending.Task; };
            Click(Assert.Single(inspector.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "删除"));
            Assert.True(tree.IsBusy); Assert.False(await window.RequestCloseAsync());
            Assert.NotNull(WMControlTree.Find(editor.Draft, "ROOT")); pending.SetResult(false);
            await Until(() => !tree.IsBusy);
            Click(Assert.Single(inspector.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "复制"));
            var copy = Assert.IsType<WMContainer>(editor.Draft.Children[1]);
            Assert.Equal(copy.ID, editor.SelectedControlId); Assert.Equal("未命名容器 副本", copy.Name);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task ADelayedDeleteDecision_CannotDeleteFromAReplacementDocument()
    {
        using var tree = new DesignerLayerTree(); var first = WMTemplateEditorState.Create(Document()); tree.Present(first);
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        tree.ConfirmDeleteAsync = (_, _) => pending.Task; var deleting = tree.DeleteAsync("ROOT"); Assert.True(tree.IsBusy);
        var replacement = WMTemplateEditorState.Create(Document()); tree.Present(replacement); pending.SetResult(true); await deleting;
        Assert.NotNull(WMControlTree.Find(replacement.Draft, "ROOT")); Assert.Equal(1, replacement.HistoryCount);
    }

    [AvaloniaFact]
    public async Task ASelectionOnlyLock_ImmediatelyBlocksCanvasResizeWithoutRendering()
    {
        var window = new MainWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!; editor.Select("OUTSIDE");
            Click(Button(tree, "lock-OUTSIDE")); var history = editor.HistoryCount; var metrics = renderer.Metrics;
            var frame = surface.CurrentFrame!; var bounds = frame.Layers.Single(layer => layer.NodeId == "OUTSIDE").Bounds;
            var scale = Math.Min((surface.Bounds.Width - 80) / frame.CanvasWidth, (surface.Bounds.Height - 80) / frame.CanvasHeight);
            var local = new Point((surface.Bounds.Width - frame.CanvasWidth * scale) / 2 + (bounds.X + bounds.Width) * scale,
                (surface.Bounds.Height - frame.CanvasHeight * scale) / 2 + (bounds.Y + bounds.Height / 2) * scale);
            var point = surface.TranslatePoint(local, window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseMove(point + new Vector(40, 0)); window.MouseUp(point + new Vector(40, 0), MouseButton.Left);
            Assert.False(editor.IsTransactionActive); Assert.Equal(history, editor.HistoryCount); Assert.Equal(metrics, renderer.Metrics);
            Assert.Equal(30, WMControlTree.Find(editor.Draft, "OUTSIDE")!.Style.Width.Value);
            editor.BeginTransaction("未修改的参数"); Assert.False(ByName(window, "撤销").IsEnabled); editor.CommitTransaction(); Assert.True(ByName(window, "撤销").IsEnabled);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task ContextCommands_JoinFlowAndAddToTheChosenContainer()
    {
        var document = Document(); var child = ((WMContainer)document.Children[0]).Controls[1];
        child.Style.Position = WMPosition.Absolute; child.Style.Left = WMStyleLength.Percent(5); child.Style.Transform.ScaleX = 1.2;
        var window = new MainWindow(document); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!; var history = editor.HistoryCount;
            var point = Row(tree, "CHILD-LINE").TranslatePoint(new Point(90, 16), window)!.Value;
            window.MouseDown(point, MouseButton.Right); window.MouseUp(point, MouseButton.Right);
            var menu = Assert.IsType<ContextMenu>(Row(tree, "CHILD-LINE").ContextMenu);
            var join = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Header as string == "加入自动布局"); join.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); menu.Close();
            var joined = WMControlTree.Find(editor.Draft, "CHILD-LINE")!;
            Assert.Equal(WMPosition.Static, joined.Style.Position); Assert.Null(joined.Style.Left); Assert.Equal(1, joined.Style.Transform.ScaleX); Assert.Equal(history + 1, editor.HistoryCount);
            await Settled(window, renderer);
            point = Row(tree, "ROOT").TranslatePoint(new Point(90, 16), window)!.Value;
            window.MouseDown(point, MouseButton.Right); window.MouseUp(point, MouseButton.Right);
            menu = Assert.IsType<ContextMenu>(Row(tree, "ROOT").ContextMenu);
            var add = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Header as string == "添加线条到此容器"); add.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); menu.Close();
            var root = Assert.IsType<WMContainer>(WMControlTree.Find(editor.Draft, "ROOT")); Assert.Equal(3, root.Controls.Count);
            Assert.Equal(root.ID, root.Controls[^1].PNode.PID); Assert.Equal(WMPosition.Static, root.Controls[^1].Style.Position); Assert.Equal(history + 2, editor.HistoryCount);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task PointerHover_ExpandsCollapsedContainerAndTheFinalDropStaysOneEdit()
    {
        var window = new MainWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var editor = surface.Editor!; var history = editor.HistoryCount;
            Click(Button(tree, "collapse-ROOT")); await Task.Delay(30);
            var handle = Assert.Single(tree.GetVisualDescendants().OfType<Border>(), item => AutomationProperties.GetAutomationId(item) == "drag-OUTSIDE");
            var start = handle.TranslatePoint(new Point(8, 12), window)!.Value; var target = Row(tree, "ROOT").TranslatePoint(new Point(90, 16), window)!.Value;
            window.MouseDown(start, MouseButton.Left); window.MouseMove(target);
            await Until(() => tree.GetVisualDescendants().OfType<Border>().Any(item => AutomationProperties.GetAutomationId(item) == "layer-row-INNER-LINE"));
            Assert.Equal(history, editor.HistoryCount); Assert.Null(WMControlTree.FindParent(editor.Draft, "OUTSIDE"));
            window.MouseUp(target, MouseButton.Left); Assert.Equal("ROOT", WMControlTree.FindParent(editor.Draft, "OUTSIDE")?.ID); Assert.Equal(history + 1, editor.HistoryCount);
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task PointerAtTheScrollEdge_ScrollsTheTreeAndEscapeCancelsTheDrop()
    {
        var document = Document(); for (var index = 0; index < 40; index++) document.Children.Add(new WMLine { ID = "SCROLL-" + index, Thickness = 2,
            Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(20) } });
        var window = new MainWindow(document); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var history = surface.Editor!.HistoryCount;
            var viewport = tree.GetVisualDescendants().OfType<ScrollViewer>().Single();
            var handle = Assert.Single(tree.GetVisualDescendants().OfType<Border>(), item => AutomationProperties.GetAutomationId(item) == "drag-OUTSIDE");
            var start = handle.TranslatePoint(new Point(8, 12), window)!.Value;
            var edge = viewport.TranslatePoint(new Point(100, viewport.Bounds.Height - 5), window)!.Value;
            window.MouseDown(start, MouseButton.Left); window.MouseMove(edge); await Until(() => viewport.Offset.Y > 20);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); window.MouseUp(edge, MouseButton.Left);
            Assert.Equal(history, surface.Editor.HistoryCount); Assert.Null(WMControlTree.FindParent(surface.Editor.Draft, "OUTSIDE"));
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task SelectingStableRows_PreservesKeyboardFocusAndDoubleClickRename()
    {
        var window = new MainWindow(Document()); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window); var row = Row(tree, "OUTSIDE");
            var name = Assert.Single(row.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "未命名分割线");
            var point = name.TranslatePoint(new Point(Math.Min(12, name.Bounds.Width / 2), 12), window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
            Assert.Same(row, Row(tree, "OUTSIDE")); Assert.True(row.IsKeyboardFocusWithin);
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
            await Until(() => tree.GetVisualDescendants().OfType<TextBox>().Any());
            var input = Assert.Single(tree.GetVisualDescendants().OfType<TextBox>()); input.Text = "双击重命名";
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal("双击重命名", WMControlTree.Find(surface.Editor!.Draft, "OUTSIDE")!.Name);
            point = Row(tree, "ROOT").TranslatePoint(new Point(90, 16), window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left); Assert.True(Row(tree, "ROOT").IsKeyboardFocusWithin);
            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            Assert.DoesNotContain(tree.GetVisualDescendants().OfType<Border>(), item => AutomationProperties.GetAutomationId(item) == "layer-row-INNER-LINE");
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None); Assert.NotNull(Row(tree, "INNER-LINE"));
        }
        finally { await Close(window); }
    }

    [AvaloniaFact]
    public async Task EmptyDocument_ShowsTheOriginalEmptyStateAndRootAddMenu()
    {
        var document = Document(); document.Children.Clear(); var window = new MainWindow(document); window.Show();
        try
        {
            var (tree, surface, renderer) = await Ready(window);
            Assert.Contains(tree.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "暂无图层");
            NativeLayerTestActions.AddLine(window);
            var added = Assert.IsType<WMLine>(Assert.Single(surface.Editor!.Draft.Children)); Assert.Equal("0", added.PNode.PID);
            Assert.Equal(WMPosition.Absolute, added.Style.Position); Assert.Equal("新分割线", added.Name);
            surface.Editor.Undo(); Assert.Contains(tree.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "暂无图层");
        }
        finally { await Close(window); }
    }

    private static Border Row(DesignerLayerTree tree, string id) => Assert.Single(tree.GetVisualDescendants().OfType<Border>(), row => AutomationProperties.GetAutomationId(row) == "layer-row-" + id);
    private static Button Button(DesignerLayerTree tree, string id) => Assert.Single(tree.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetAutomationId(button) == id);
    private static Button ByName(Window window, string label) => Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == label);
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    private static async Task<(DesignerLayerTree, TemplateCanvas, WMNativeDesignerSession)> Ready(MainWindow window)
    {
        var surface = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
        var renderer = (WMNativeDesignerSession)typeof(MainWindow).GetField("renderer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        await Until(() => surface.CurrentFrame is not null); await Settled(window, renderer);
        return (window.GetVisualDescendants().OfType<DesignerLayerTree>().Single(), surface, renderer);
    }
    private static async Task Settled(MainWindow window, WMNativeDesignerSession renderer)
    { await Until(() => (Task)typeof(MainWindow).GetField("renderTask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)! is { IsCompleted: true }); }
    private static async Task Until(Func<bool> ready)
    { var end = DateTime.UtcNow.AddSeconds(10); while (!ready() && DateTime.UtcNow < end) await Task.Delay(10); Assert.True(ready()); }
    private static async Task Close(MainWindow window)
    { window.GetVisualDescendants().OfType<TemplateCanvas>().Single().Editor!.MarkSaved(); window.Close(); await Until(() => !window.IsVisible); }
    private static WMCanvas Document()
    {
        var canvas = new WMCanvas { Name = "原生图层树", LayoutSchemaVersion = 2, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }, ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF" };
        var root = new WMContainer { ID = "ROOT", Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(60), Height = WMStyleLength.Percent(60), Overflow = WMOverflow.Visible } };
        var inner = new WMContainer { ID = "INNER", Style = new() { Width = WMStyleLength.Percent(30), Height = WMStyleLength.Percent(30) } };
        inner.Controls.Add(new WMLine { ID = "INNER-LINE", Thickness = 2 }); root.Controls.Add(inner); root.Controls.Add(new WMLine { ID = "CHILD-LINE", Thickness = 2 }); canvas.Children.Add(root);
        canvas.Children.Add(new WMLine { ID = "OUTSIDE", Thickness = 2, Color = "#222222FF", Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(10), Top = WMStyleLength.Percent(10), Width = WMStyleLength.Percent(30) } });
        canvas.Children.Add(new WMContainer { ID = "OTHER", Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(10), Height = WMStyleLength.Percent(10) } });
        return canvas;
    }
}
