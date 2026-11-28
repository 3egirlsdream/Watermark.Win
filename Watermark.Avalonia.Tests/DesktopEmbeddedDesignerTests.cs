using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopEmbeddedDesignerTests
{
    // The original fullscreen Windows designer changes both side panels at 1040 DIP.
    [AvaloniaTheory]
    [InlineData(1280, 800)]
    [InlineData(1100, 850)]
    [InlineData(1000, 640)]
    public async Task FullClientDesigner_MatchesOriginalGridAndResizesWithoutRendering(double width, double height)
    {
        await using var scene = new Scene(width, height);
        await scene.Settled();
        AssertGeometry();
        var renderer = scene.Renderer; var metrics = renderer.Metrics;
        var json = Global.CanvasSerialize(scene.Editor.Draft); var history = scene.Editor.HistoryCount;
        var frame = scene.Canvas.CurrentFrame; var zoom = scene.Canvas.Zoom;
        scene.Window.Width += 160; scene.Window.Height += 70; Pump(scene.Window);
        AssertGeometry();
        scene.Window.Width = 1040; Pump(scene.Window);
        AssertGeometry();
        Assert.Same(frame, scene.Canvas.CurrentFrame); Assert.Equal(zoom, scene.Canvas.Zoom);
        Assert.Equal(metrics, renderer.Metrics);
        Assert.Equal(json, Global.CanvasSerialize(scene.Editor.Draft)); Assert.Equal(history, scene.Editor.HistoryCount);
        Assert.Empty(scene.Window.OwnedWindows);

        void AssertGeometry()
        {
            var size = scene.Window.ClientSize;
            Assert.Equal(size, scene.Dialog.Bounds.Size); Assert.Equal(size, scene.Designer.Bounds.Size);
            Assert.Equal(default(Point), scene.Designer.TranslatePoint(default, scene.Window));
            var toolbar = scene.Designer.GetVisualDescendants().OfType<DesignerToolbar>().Single();
            var tree = scene.Designer.GetVisualDescendants().OfType<DesignerLayerTree>().Single();
            var inspector = scene.Designer.GetVisualDescendants().OfType<TemplateInspector>().Single();
            Assert.Equal(48, toolbar.Bounds.Height); Assert.Equal(size.Width, toolbar.Bounds.Width);
            var compact = size.Width <= 1040;
            var left = compact ? 220 : 248; var right = compact ? 270 : 300;
            Assert.Equal(left, tree.Bounds.Width); Assert.Equal(right, inspector.Bounds.Width);
            Assert.Equal(new Point(left + 1, 48), scene.Canvas.TranslatePoint(default, scene.Window));
            Assert.Equal(size.Width - left - right - 2, scene.Canvas.Bounds.Width);
            Assert.Equal(size.Height - 48, scene.Canvas.Bounds.Height);
            Assert.Equal(size.Height - 48, inspector.Bounds.Height);
        }
    }

    [AvaloniaFact]
    public async Task InitialFocusRoutesDesignerShortcutsAndBackgroundFocusCannotUndoOrDelete()
    {
        await using var scene = new Scene(); await scene.Settled();
        Assert.True(scene.Designer.IsFocused); Assert.False(scene.Background.IsHitTestVisible);
        scene.Editor.Select("NODE"); Pump(scene.Window);
        Press(PhysicalKey.D, RawInputModifiers.Control); await scene.Settled();
        Assert.Equal(2, scene.Editor.Draft.Children.Count); Assert.Equal(2, scene.Editor.HistoryCount);
        var json = Global.CanvasSerialize(scene.Editor.Draft); var metrics = scene.Renderer.Metrics;
        scene.Window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
        scene.Window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete });
        Pump(scene.Window); Assert.Equal(json, Global.CanvasSerialize(scene.Editor.Draft));
        Assert.Equal(metrics, scene.Renderer.Metrics); Assert.Equal(0, scene.BackgroundKeys);
        scene.Prior.Focus(); Pump(scene.Window); Assert.True(scene.Designer.IsFocused);
        Press(PhysicalKey.Z, RawInputModifiers.Control); await scene.Settled(); Assert.Single(scene.Editor.Draft.Children);
        for (var i = 0; i < 35; i++)
        {
            Press(PhysicalKey.Tab, i < 20 ? RawInputModifiers.None : RawInputModifiers.Shift);
            var focused = Assert.IsAssignableFrom<Control>(scene.Window.FocusManager!.GetFocusedElement());
            Assert.True(ReferenceEquals(focused, scene.Designer) || focused.GetVisualAncestors().Contains(scene.Designer));
        }
        Assert.Equal(0, scene.BackgroundKeys);
        scene.Editor.MarkSaved(); Assert.True(await scene.Designer.RequestCloseAsync());
        Assert.True(await scene.Dialog.Result); Pump(scene.Window);
        Assert.True(scene.Prior.IsFocused); Assert.True(scene.Background.IsHitTestVisible);
        Assert.Equal(KeyboardNavigationMode.Continue, KeyboardNavigation.GetTabNavigation(scene.Background));

        void Press(PhysicalKey key, RawInputModifiers modifiers)
        { scene.Window.KeyPressQwerty(key, modifiers); scene.Window.KeyReleaseQwerty(key, modifiers); Pump(scene.Window); }
    }

    [AvaloniaFact]
    public async Task PersistentEscapeKeepsEditsAndBackConfirmsWithTheActualWorkbenchOwner()
    {
        await using var scene = new Scene(); await scene.Settled();
        scene.Editor.Mutate("名称", () => scene.Editor.Draft.Name = "未保存的工作台修改"); await scene.Settled();
        scene.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); Pump(scene.Window);
        Assert.True(scene.Dialog.IsOpen); Assert.True(scene.Editor.IsDirty); Assert.Empty(scene.Window.OwnedWindows);
        var first = scene.Designer.RequestCloseAsync();
        var confirm = Assert.Single(ExitPrompts()); Assert.Same(scene.Window, TopLevel.GetTopLevel(confirm));
        Assert.Empty(scene.Window.OwnedWindows);
        Assert.False(await scene.Designer.RequestCloseAsync());
        Click(confirm.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "继续编辑"));
        Assert.False(await first); Assert.True(scene.Dialog.IsOpen); Assert.False(scene.Designer.IsClosed);
        Assert.Equal("未保存的工作台修改", scene.Editor.Draft.Name);
        var second = scene.Designer.RequestCloseAsync();
        Click(Assert.Single(ExitPrompts()).GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "放弃更改"));
        Assert.True(await second); Assert.True(await scene.Dialog.Result); await scene.Designer.PendingDisposal;
        Assert.True(scene.Designer.IsClosed); Assert.True(scene.Background.IsHitTestVisible);

        IEnumerable<Control> ExitPrompts() => scene.Designer.GetVisualDescendants().OfType<Control>()
            .Where(control => control.IsVisible && AutomationProperties.GetAutomationId(control) == "desktop-designer-exit-overlay");
    }

    [AvaloniaTheory]
    [InlineData(1100)]
    [InlineData(900)]
    public async Task DragInEmbeddedCanvasUsesOneHistoryEntryAndSharedCanonicalPixels(int width)
    {
        await using var scene = new Scene(width); await scene.Settled();
        var canvas = scene.Canvas; scene.Editor.Select("NODE"); Pump(scene.Window);
        var original = Global.CanvasSerialize(scene.Editor.Draft); var history = scene.Editor.HistoryCount;
        var metrics = scene.Renderer.Metrics!; var bounds = canvas.CurrentFrame!.Layers.Single().Bounds;
        var local = canvas.ViewTransform.Transform(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
        var start = canvas.TranslatePoint(local, scene.Window)!.Value;
        scene.Window.MouseDown(start, MouseButton.Left); scene.Window.MouseMove(start + new Vector(20, 10), RawInputModifiers.LeftMouseButton);
        scene.Window.MouseMove(start + new Vector(40, 20), RawInputModifiers.LeftMouseButton); scene.Window.MouseUp(start + new Vector(40, 20), MouseButton.Left);
        await scene.Settled(); Assert.Equal(history + 1, scene.Editor.HistoryCount); Assert.False(scene.Editor.IsTransactionActive);
        Assert.NotEqual(0, scene.Editor.Draft.Children[0].Style.Transform.OffsetXPercent);
        var after = scene.Renderer.Metrics!; Assert.Equal(metrics.DecodeCount, after.DecodeCount);
        Assert.Equal(metrics.EncodeCount, after.EncodeCount); Assert.Equal(metrics.LayerRasterCount, after.LayerRasterCount);
        Assert.InRange(after.CompositeCount - metrics.CompositeCount, 1, 2); // latest-wins may finish either pointer update
        var exported = await scene.Renderer.FlushAsync(); var flushed = scene.Renderer.Metrics;
        await scene.Renderer.FlushAsync(); Assert.Equal(flushed, scene.Renderer.Metrics);
        var canonical = await new WatermarkHelper().GenerationDesignPreviewAsync(scene.Editor.Draft, null);
        using var expected = SkiaSharp.SKBitmap.Decode(canonical.ImageBytes); using var actual = SkiaSharp.SKBitmap.Decode(exported!.ImageBytes);
        Assert.Equal(expected.Pixels, actual.Pixels);
        scene.Editor.Undo(); await scene.Settled(); Assert.Equal(original, Global.CanvasSerialize(scene.Editor.Draft));
    }

    [AvaloniaFact]
    public async Task CloseDuringNewDocumentWait_CannotResurrectARetiredDesignerSession()
    {
        await using var scene = new Scene(); await scene.Settled();
        var editor = scene.Editor; var renderer = scene.Renderer;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        NativeDesignerTestAccess.SetField(scene.Designer, "renderTask", release.Task);
        var creating = (Task)typeof(DesktopTemplateDesigner).GetMethod("NewAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(scene.Designer, null)!;
        var closing = scene.Designer.RequestCloseAsync();
        try { Assert.False(creating.IsCompleted); Assert.False(closing.IsCompleted); }
        finally { release.TrySetResult(); }
        await creating; Assert.True(await closing); await scene.Designer.PendingDisposal;
        Assert.Same(editor, scene.Editor); Assert.Same(renderer, scene.Renderer);
        Assert.True(scene.Designer.IsClosed); Assert.Null(scene.Canvas.CurrentFrame);
    }

    [AvaloniaFact]
    public async Task ForcedDetachDrainsPendingSaveAndDisposesExactlyOnceBeforeReopening()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var calls = 0;
        await using var scene = new Scene(save: async (_, _) => { calls++; await release.Task; }); await scene.Settled();
        scene.Editor.Mutate("名称", () => scene.Editor.Draft.Name = "延迟保存"); await scene.Settled();
        Click(scene.Designer.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "保存"));
        Assert.Equal(1, calls); var closed = 0; scene.Designer.Closed += () => closed++;
        scene.Root.Children.Remove(scene.Dialog); var disposal = scene.Dialog.DisposeAsync().AsTask();
        Assert.False(disposal.IsCompleted); Assert.False(scene.Designer.IsEnabled);
        release.SetResult(); await disposal.WaitAsync(TimeSpan.FromSeconds(15)); await scene.Designer.DisposeAsync();
        Assert.Equal(1, calls); Assert.Equal(1, closed); Assert.True(scene.Designer.IsClosed); Assert.False(scene.Editor.IsDirty);
        Assert.True(scene.Background.IsHitTestVisible); Pump(scene.Window);
        var next = new DesktopTemplateDesigner(Document()); var dialog = new DesktopTemplateDesignerDialog(scene.Window, scene.Background, next);
        scene.Root.Children.Add(dialog); Pump(scene.Window);
        Assert.False(scene.Background.IsHitTestVisible); Assert.True(next.IsFocused); Assert.Empty(scene.Window.OwnedWindows);
        Assert.True(await next.RequestCloseAsync()); await dialog.DisposeAsync(); scene.Root.Children.Remove(dialog);
        Assert.True(scene.Background.IsHitTestVisible); Assert.True(scene.Prior.IsFocused);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Pump(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private static WMCanvas Document() => new()
    {
        Name = "嵌入设计器", LayoutSchemaVersion = 2, BackgroundColor = "#FFFFFFFF", ImageProperties = new() { Show = false },
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 },
        Children = [new WMContainer { ID = "NODE", Name = "可拖动图层", BackgroundColor = "#2468ACFF",
            Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(25), Top = WMStyleLength.Percent(25), Width = WMStyleLength.Percent(20), Height = WMStyleLength.Percent(20) } }]
    };
    [AvaloniaFact]
    public async Task NestedTextDialog_TrapsFocusWithoutOuterDesignerUndoAndDetachCancelsItsDraft()
    {
        await using var scene = new Scene(); await scene.Settled();
        scene.Editor.Mutate("加入文字",()=>scene.Editor.Draft.Children.Add(new WMText{ID="TEXT",Exifs=[new(){Prefix="BEFORE",SeparatorAfter=""}],Style=new(){Position=WMPosition.Absolute,Width=WMStyleLength.Percent(80)}}));
        scene.Editor.Select("TEXT");await scene.Settled();
        NativeDesignerTestAccess.OpenFullProperties(scene.Designer);
        var original=Global.CanvasSerialize(scene.Editor.Draft);var history=scene.Editor.HistoryCount;var metrics=scene.Renderer.Metrics;
        Click(scene.Designer.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="编辑文字内容"));Pump(scene.Window);
        var textDialog=Assert.Single(scene.Designer.GetVisualDescendants().OfType<DesktopTextContentDialog>());
        Assert.Empty(scene.Window.OwnedWindows);
        var input=textDialog.Form.GetVisualDescendants().OfType<TextBox>().Single(t=>AutomationProperties.GetName(t)=="自定义文字");
        input.Focus();input.SelectAll();scene.Window.KeyTextInput("AFTER");Pump(scene.Window);Assert.True(input.IsFocused);
        Assert.Equal("AFTER",textDialog.Form.PreviewText);
        scene.Window.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Z,KeyModifiers=KeyModifiers.Control});Pump(scene.Window);
        Assert.Equal(original,Global.CanvasSerialize(scene.Editor.Draft));Assert.Equal(history,scene.Editor.HistoryCount);
        var visited = new HashSet<Control>();
        for(var i=0;i<20;i++){scene.Window.KeyPressQwerty(PhysicalKey.Tab,RawInputModifiers.None);scene.Window.KeyReleaseQwerty(PhysicalKey.Tab,RawInputModifiers.None);Pump(scene.Window);var focused=Assert.IsAssignableFrom<Control>(scene.Window.FocusManager!.GetFocusedElement());Assert.Contains(textDialog,focused.GetVisualAncestors());visited.Add(focused);}
        Assert.Contains(visited, control => control is Button && AutomationProperties.GetName(control) == "自定义文字");
        Assert.Contains(visited, control => control is TextBox && AutomationProperties.GetName(control) == "搜索照片信息");
        Assert.Equal(metrics,scene.Renderer.Metrics);
        scene.Root.Children.Remove(scene.Dialog);await scene.Dialog.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(await textDialog.Result);Assert.False(textDialog.IsOpen);Assert.Equal(original,Global.CanvasSerialize(scene.Editor.Draft));
        var disposedMetrics=scene.Renderer.Metrics!;Assert.Equal(metrics!.DecodeCount,disposedMetrics.DecodeCount);Assert.Equal(metrics.CompositeCount,disposedMetrics.CompositeCount);Assert.Equal(metrics.EncodeCount,disposedMetrics.EncodeCount);Assert.Equal(0,disposedMetrics.SurfaceCacheBytes);Assert.Equal(0,disposedMetrics.ResourceCacheBytes);
        Assert.True(scene.Background.IsHitTestVisible);Assert.True(scene.Prior.IsFocused);
    }

    private sealed class Scene : IAsyncDisposable
    {
        public Window Window { get; } public Grid Root { get; } public Grid Background { get; } public Button Prior { get; }
        public DesktopTemplateDesigner Designer { get; } public DesktopTemplateDesignerDialog Dialog { get; }
        public TemplateCanvas Canvas => Designer.GetVisualDescendants().OfType<TemplateCanvas>().Single();
        public WMTemplateEditorState Editor => (WMTemplateEditorState)NativeDesignerTestAccess.Field(Designer, "editor");
        public WMNativeDesignerSession Renderer => (WMNativeDesignerSession)NativeDesignerTestAccess.Field(Designer, "renderer");
        public int BackgroundKeys;
        public Scene(double width = 1100, double height = 850, Func<WMCanvas, string, Task>? save = null)
        {
            Prior = new Button { Content = "工作台原焦点" }; Background = new Grid { Background = Brushes.Coral, Children = { Prior } };
            Background.KeyDown += (_, _) => BackgroundKeys++;
            Root = new Grid { Children = { Background } }; Window = new Window { Width = width, Height = height, Content = Root };
            Window.Show(); Pump(Window); Prior.Focus();
            Designer = new DesktopTemplateDesigner(Document(), defaultTemplatesRoot: "unused-injected-save-root", saveTemplate: save);
            Dialog = new DesktopTemplateDesignerDialog(Window, Background, Designer); Root.Children.Add(Dialog); Pump(Window);
        }
        public async Task Settled()
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while ((Canvas.CurrentFrame is null || !((Task)NativeDesignerTestAccess.Field(Designer, "renderTask")).IsCompleted) && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.NotNull(Canvas.CurrentFrame); Assert.True(((Task)NativeDesignerTestAccess.Field(Designer, "renderTask")).IsCompleted); Pump(Window);
        }
        public async ValueTask DisposeAsync()
        {
            foreach (var window in Window.OwnedWindows.ToArray()) window.Close();
            Editor.MarkSaved(); await Dialog.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)); Root.Children.Remove(Dialog); Window.Close();
        }
    }
}
