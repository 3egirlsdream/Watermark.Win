using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Automation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Reflection;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeCanvasKeyboardTests
{
    [AvaloniaFact]
    public async Task MainWindowKeyboardCommands_UseCanonicalHistoryAndReuseGeometrySurfaces()
    {
        var document = new WMCanvas { LayoutSchemaVersion = 2, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }, ImageProperties = new() { Show = false }, Children = [new WMContainer { ID = "NODE", Name = "原名称", BackgroundColor = "#4318FFFF", Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(25), Top = WMStyleLength.Percent(25), Width = WMStyleLength.Percent(20), Height = WMStyleLength.Percent(20) } }] };
        var window = new MainWindow(document); window.Show(); var canvas = window.GetVisualDescendants().OfType<TemplateCanvas>().Single();
        async Task Settled()
        {
            var limit = DateTime.UtcNow.AddSeconds(10);
            while ((canvas.CurrentFrame is null || !((Task)typeof(MainWindow).GetField("renderTask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!).IsCompleted) && DateTime.UtcNow < limit) await Task.Delay(10);
            Assert.NotNull(canvas.CurrentFrame);
            Assert.True(((Task)typeof(MainWindow).GetField("renderTask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!).IsCompleted);
        }
        try
        {
            await Settled(); var editor = canvas.Editor!; editor.Select("NODE"); Assert.True(canvas.Focus()); Assert.True(canvas.IsKeyboardFocusWithin);
            var trace = new List<WMTemplateChangeSet>(); editor.DetailedChanged += trace.Add;
            var renderer = (WMNativeDesignerSession)typeof(MainWindow).GetField("renderer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var before = renderer.Metrics!;
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None); window.KeyReleaseQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None); await Settled();
            Assert.True(editor.HistoryCount == 2, $"History={editor.HistoryCount}; Focus={window.FocusManager?.GetFocusedElement()}; Changes={string.Join(';', trace.Select(change => change.Phase.ToString() + '/' + change.Label))}"); Assert.False(editor.IsTransactionActive);
            Assert.Equal(before.DecodeCount, renderer.Metrics!.DecodeCount); Assert.Equal(before.LayerRasterCount, renderer.Metrics.LayerRasterCount);
            Assert.Equal(before.EncodeCount, renderer.Metrics.EncodeCount); Assert.Equal(before.CompositeCount + 1, renderer.Metrics.CompositeCount);
            window.KeyPressQwerty(PhysicalKey.D, RawInputModifiers.Control); await Settled();
            Assert.Equal(2, editor.Draft.Children.Count); Assert.Equal("原名称", editor.Draft.Children[1].Name);
            Assert.NotEqual("NODE", editor.SelectedControlId); Assert.Equal(3, editor.HistoryCount);
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control); await Settled(); Assert.Single(editor.Draft.Children);
            editor.Select("NODE"); canvas.Focus(); window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); Dispatcher.UIThread.RunJobs();
            var input = Assert.Single(window.GetVisualDescendants().OfType<TemplateInspector>()).GetVisualDescendants().OfType<TextBox>().First();
            Assert.True(input.IsKeyboardFocusWithin); var history = editor.HistoryCount;
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None); Assert.Equal(history, editor.HistoryCount);
            canvas.Focus(); window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None); await Settled();
            Assert.Empty(editor.Draft.Children); Assert.False(editor.IsTransactionActive);
        }
        finally { canvas.Editor!.MarkSaved(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task RepeatedArrows_UseCanvasPixelsAndOneUndoEntry_AndShiftUsesTenPixels()
    {
        await using var fixture = await CreateAsync(); var editor = fixture.Editor; var canvas = fixture.Canvas;
        var history = editor.HistoryCount;
        var bounds = canvas.CurrentFrame!.Layers.Single().Bounds;
        SendKey(canvas, Key.Right); SendKey(canvas, Key.Right); SendKey(canvas, Key.Down, KeyModifiers.Shift);
        Assert.True(editor.IsTransactionActive); Assert.Equal(history, editor.HistoryCount);
        var transform = editor.Draft.Children[0].Style.Transform;
        Assert.Equal(2, transform.OffsetXPercent * bounds.ParentWidth / 100, 5); Assert.Equal(10, transform.OffsetYPercent * bounds.ParentHeight / 100, 5);
        SendKey(canvas, Key.Down, release: true);
        Assert.False(editor.IsTransactionActive); Assert.Equal(history + 1, editor.HistoryCount);
        Assert.True(editor.Undo()); Assert.Equal(0, editor.Draft.Children[0].Style.Transform.OffsetXPercent);
        Assert.Equal(0, editor.Draft.Children[0].Style.Transform.OffsetYPercent);
        Assert.True(editor.Redo()); Assert.Equal(2, editor.Draft.Children[0].Style.Transform.OffsetXPercent * bounds.ParentWidth / 100, 5);
    }

    [AvaloniaTheory]
    [InlineData("escape")]
    [InlineData("disable")]
    [InlineData("detach")]
    public async Task InterruptedKeyboardMove_RollsBackItsOwnedTransaction(string action)
    {
        await using var fixture = await CreateAsync(); var before = Global.CanvasSerialize(fixture.Editor.Draft);
        SendKey(fixture.Canvas, Key.Right); Assert.True(fixture.Editor.IsTransactionActive);
        if (action == "escape") SendKey(fixture.Canvas, Key.Escape);
        else if (action == "disable") fixture.Canvas.IsEnabled = false;
        else fixture.Window.Content = null;
        Assert.False(fixture.Editor.IsTransactionActive); Assert.False(fixture.Canvas.IsInteracting);
        Assert.Equal(before, Global.CanvasSerialize(fixture.Editor.Draft)); Assert.Equal(1, fixture.Editor.HistoryCount);
    }

    [AvaloniaFact]
    public async Task LosingFocus_CommitsTheMove_AndArrowsCannotMoveLockedOrHiddenNodes()
    {
        await using var fixture = await CreateAsync(); SendKey(fixture.Canvas, Key.Right); Assert.True(fixture.Editor.IsTransactionActive);
        var focus = new Button { Content = "其他控件" }; fixture.Panel.Children.Add(focus); focus.Focus();
        Assert.False(fixture.Editor.IsTransactionActive); Assert.Equal(2, fixture.Editor.HistoryCount);
        fixture.Canvas.Focus();
        foreach (var state in new[] { "locked", "hidden" })
        {
            fixture.Editor.Mutate("受限节点", () => { var node = fixture.Editor.Draft.Children[0]; node.IsLocked = state == "locked"; node.Enabled = state != "hidden"; });
            var before = Global.CanvasSerialize(fixture.Editor.Draft); var history = fixture.Editor.HistoryCount;
            SendKey(fixture.Canvas, Key.Left); SendKey(fixture.Canvas, Key.Left, release: true);
            Assert.Equal(before, Global.CanvasSerialize(fixture.Editor.Draft)); Assert.Equal(history, fixture.Editor.HistoryCount);
            Assert.False(fixture.Editor.IsTransactionActive);
        }
    }

    [AvaloniaFact]
    public async Task FlowChild_CannotAcquireAnInvalidTransformFromArrowKeys()
    {
        await using var fixture = await CreateAsync();
        fixture.Editor.Mutate("流式容器", () =>
        {
            var parent = new WMContainer { ID = "PARENT", Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(100), Height = WMStyleLength.Percent(100) } };
            var added = WMControlTree.Add(fixture.Editor.Draft, parent, null);
            Assert.True(WMControlTree.Move(fixture.Editor.Draft, "NODE", added.ID, 0));
            var child = WMControlTree.Find(fixture.Editor.Draft, "NODE")!; child.Style.Position = WMPosition.Static; child.Style.Transform = new WMTransform();
        });
        using var frame = await fixture.Renderer.RenderAsync(fixture.Editor.Draft, WMTemplateChangeSet.Initial()); fixture.Canvas.Present(frame!);
        var before = Global.CanvasSerialize(fixture.Editor.Draft); var history = fixture.Editor.HistoryCount;
        SendKey(fixture.Canvas, Key.Left); SendKey(fixture.Canvas, Key.Left, release: true);
        Assert.Equal(before, Global.CanvasSerialize(fixture.Editor.Draft)); Assert.Equal(history, fixture.Editor.HistoryCount);
        Assert.False(fixture.Editor.IsTransactionActive);
    }

    [AvaloniaFact]
    public async Task SpaceDrag_PansTheViewportWithoutSelectingOrEditingLayers()
    {
        await using var fixture = await CreateAsync(); var canvas = fixture.Canvas;
        var before = Global.CanvasSerialize(fixture.Editor.Draft); var history = fixture.Editor.HistoryCount;
        var frame = canvas.CurrentFrame!; var bounds = frame.Layers.Single().Bounds;
        var start = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2).Transform(canvas.ViewTransform);
        var original = canvas.ViewTransform;
        SendKey(canvas, Key.Space);
        fixture.Window.MouseDown(start, MouseButton.Left); fixture.Window.MouseMove(start + new Vector(40, 20));
        Assert.False(fixture.Editor.IsTransactionActive);
        SendKey(canvas, Key.Space, release: true); fixture.Window.MouseUp(start + new Vector(40, 20), MouseButton.Left);
        Assert.False(canvas.IsInteracting); Assert.Equal(before, Global.CanvasSerialize(fixture.Editor.Draft));
        Assert.Equal(history, fixture.Editor.HistoryCount); Assert.Equal(original.M31 + 40, canvas.ViewTransform.M31, 5);
        Assert.Equal(original.M32 + 20, canvas.ViewTransform.M32, 5);
    }

    [AvaloniaFact]
    public async Task KeyboardZoom_UsesOriginalStepsAndFitWithoutEditingTheDocument()
    {
        await using var fixture = await CreateAsync(); var before = Global.CanvasSerialize(fixture.Editor.Draft);
        SendKey(fixture.Canvas, Key.OemPlus, KeyModifiers.Control); Assert.Equal(1.1, fixture.Canvas.Zoom, 5);
        SendKey(fixture.Canvas, Key.OemMinus, KeyModifiers.Control); Assert.Equal(1, fixture.Canvas.Zoom, 5);
        SendKey(fixture.Canvas, Key.OemPlus, KeyModifiers.Control); SendKey(fixture.Canvas, Key.D0, KeyModifiers.Control);
        Assert.Equal(1, fixture.Canvas.Zoom); Assert.Equal(before, Global.CanvasSerialize(fixture.Editor.Draft));
        Assert.Equal(1, fixture.Editor.HistoryCount);
    }

    [AvaloniaFact]
    public async Task BoundaryNudges_KeepTheOriginalVisibleRootStrip_AndDoNotOpenNoOpTransactions()
    {
        await using var fixture = await CreateAsync(); var editor = fixture.Editor;
        var bounds = fixture.Canvas.CurrentFrame!.Layers.Single().Bounds;
        for (var index = 0; index < Math.Ceiling(bounds.X + bounds.Width) + 5; index++) SendKey(fixture.Canvas, Key.Left);
        Assert.Equal(24, bounds.X + bounds.Width + editor.Draft.Children[0].Style.Transform.OffsetXPercent * bounds.ParentWidth / 100, 5);
        Assert.Equal(1, editor.HistoryCount); SendKey(fixture.Canvas, Key.Left, release: true);
        Assert.Equal(2, editor.HistoryCount); var before = Global.CanvasSerialize(editor.Draft);
        SendKey(fixture.Canvas, Key.Left); Assert.False(editor.IsTransactionActive);
        SendKey(fixture.Canvas, Key.Left, release: true); Assert.Equal(2, editor.HistoryCount);
        Assert.Equal(before, Global.CanvasSerialize(editor.Draft));
    }

    [AvaloniaFact]
    public async Task AnUnrelatedTransaction_IsNeitherChangedNorEndedByCanvasKeys()
    {
        await using var fixture = await CreateAsync(); fixture.Editor.BeginTransaction("其他参数");
        var before = Global.CanvasSerialize(fixture.Editor.Draft);
        SendKey(fixture.Canvas, Key.Right); SendKey(fixture.Canvas, Key.Right, release: true);
        SendKey(fixture.Canvas, Key.Escape); fixture.Canvas.ClearPreview();
        Assert.True(fixture.Editor.IsTransactionActive); Assert.Equal(before, Global.CanvasSerialize(fixture.Editor.Draft));
        fixture.Editor.CancelTransaction();
    }

    private static void SendKey(Control control, Key key, KeyModifiers modifiers = KeyModifiers.None, bool release = false) =>
        control.RaiseEvent(new KeyEventArgs { RoutedEvent = release ? InputElement.KeyUpEvent : InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });

    private static async Task<Fixture> CreateAsync()
    {
        var document = new WMCanvas { LayoutSchemaVersion = 2, CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }, BackgroundColor = "#FFFFFFFF", ImageProperties = new() { Show = false } };
        document.Children.Add(new WMContainer { ID = "NODE", BackgroundColor = "#4318FFFF", Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(25), Top = WMStyleLength.Percent(25), Width = WMStyleLength.Percent(20), Height = WMStyleLength.Percent(20) } });
        var editor = WMTemplateEditorState.Create(document); editor.Select("NODE");
        var renderer = new WMNativeDesignerSession(new WMDesignSceneRenderer(new WatermarkHelper()));
        using var frame = await renderer.RenderAsync(editor.Draft, WMTemplateChangeSet.Initial());
        var canvas = new TemplateCanvas { Editor = editor }; canvas.Present(frame!);
        var panel = new Grid(); panel.Children.Add(canvas); var window = new Window { Width = 800, Height = 600, Content = panel }; window.Show(); window.UpdateLayout(); canvas.Focus();
        return new(window, panel, canvas, editor, renderer);
    }
    private sealed record Fixture(Window Window, Grid Panel, TemplateCanvas Canvas, WMTemplateEditorState Editor, WMNativeDesignerSession Renderer) : IAsyncDisposable
    { public async ValueTask DisposeAsync() { Window.Close(); Canvas.Dispose(); await Renderer.DisposeAsync(); } }
}
