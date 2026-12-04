using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileCropTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-mobile-crop-" + Guid.NewGuid().ToString("N"));

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void PinchZoomAndPan_PreserveSelection_AndRebaseSurvivingFingerWithoutAnotherDecode(int turns)
    {
        using var canvas = new CropCanvas(); using var source = new MemoryStream(Photo());
        canvas.SetSource("original", source, 600, 400);
        var settings = WMCropPlanner.Normalize(new WMCropSettings { QuarterTurns = turns, FlipHorizontal = true,
            FlipVertical = true, StraightenDegrees = 17, VisibleWidth = .45, VisibleHeight = .45, AspectPreset = WMCropAspectPreset.Free }, 600, 400);
        canvas.SetSettings(settings); canvas.SettingsChanged += next => { settings = next; canvas.SetSettings(next); };
        var window = new Window { Width = 430, Height = 600, Content = canvas }; window.Show(); window.UpdateLayout();
        using var first = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
        using var second = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, false);
        try
        {
            var before = canvas.SelectionBounds; var initialWidth = settings.VisibleWidth; var initialCenter = settings.CenterX;
            var center = canvas.TranslatePoint(before.Center, window)!.Value; var a = center - new Vector(35, 0); var b = center + new Vector(35, 0);
            Touch(canvas, first, window, a, InputElement.PointerPressedEvent); Touch(canvas, second, window, b, InputElement.PointerPressedEvent);
            Touch(canvas, second, window, b + new Vector(35, 0), InputElement.PointerMovedEvent);
            Assert.Equal(initialWidth / 1.5, settings.VisibleWidth, 8); AssertRect(before, canvas.SelectionBounds);
            var shift = new Vector(12, 8);
            Touch(canvas, first, window, a + shift, InputElement.PointerMovedEvent);
            Touch(canvas, second, window, b + new Vector(35, 0) + shift, InputElement.PointerMovedEvent);
            Assert.Equal(initialWidth / 1.5, settings.VisibleWidth, 8); AssertRect(before, canvas.SelectionBounds);
            Assert.NotEqual(initialCenter, settings.CenterX);
            var beforeLift = settings; Touch(canvas, first, window, a + shift, InputElement.PointerReleasedEvent);
            Assert.Equal(beforeLift, settings); Assert.Null(first.Captured); Assert.Same(canvas, second.Captured);
            Touch(canvas, second, window, b + new Vector(35, 0) + shift + new Vector(10, 0), InputElement.PointerMovedEvent);
            AssertRect(before, canvas.SelectionBounds); Assert.NotEqual(beforeLift.CenterX, settings.CenterX);
            Touch(canvas, second, window, b, InputElement.PointerReleasedEvent);
            Assert.Null(second.Captured); Assert.Equal(1, canvas.SourceDecodeCount);
        }
        finally { first.Capture(null); second.Capture(null); window.Close(); }
    }

    [AvaloniaFact]
    public void TouchOwnership_RejectsThirdFinger_AndExternalSettingsDetachAndDisposeReleaseCapture()
    {
        using var canvas = new CropCanvas(); using var source = new MemoryStream(Photo()); canvas.SetSource("original", source, 600, 400);
        canvas.SetSettings(new WMCropSettings { VisibleWidth = .5, VisibleHeight = .5, AspectPreset = WMCropAspectPreset.Free });
        var window = new Window { Width = 430, Height = 600, Content = canvas }; window.Show(); window.UpdateLayout();
        using var first = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
        using var second = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, false);
        using var third = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, false);
        var updates = 0; canvas.SettingsChanged += _ => updates++;
        try
        {
            var center = canvas.TranslatePoint(canvas.SelectionBounds.Center, window)!.Value;
            Touch(canvas, first, window, center - new Vector(35, 0), InputElement.PointerPressedEvent);
            Touch(canvas, second, window, center + new Vector(35, 0), InputElement.PointerPressedEvent);
            Touch(canvas, third, window, center, InputElement.PointerPressedEvent);
            Touch(canvas, third, window, center + new Vector(0, 100), InputElement.PointerMovedEvent);
            Assert.Null(third.Captured); Assert.Equal(0, updates);
            canvas.SetSettings(WMCropSettings.Identity); Assert.Null(first.Captured); Assert.Null(second.Captured);
            Touch(canvas, first, window, center, InputElement.PointerMovedEvent); Assert.Equal(0, updates);
            Touch(canvas, first, window, center, InputElement.PointerPressedEvent); window.Content = null; Assert.Null(first.Captured);
            window.Content = canvas; window.UpdateLayout(); Touch(canvas, first, window, center, InputElement.PointerPressedEvent);
            first.Capture(window); Assert.Same(window, first.Captured); first.Capture(null);
            Touch(canvas, first, window, center, InputElement.PointerPressedEvent); canvas.Dispose(); Assert.Null(first.Captured);
            Touch(canvas, first, window, center + new Vector(10, 0), InputElement.PointerMovedEvent); Assert.Equal(0, updates);
        }
        finally { first.Capture(null); second.Capture(null); third.Capture(null); window.Close(); }
    }

    [AvaloniaFact]
    public void CropPanel_UsesOriginalGeometryAspectToggleAndUnifiedNumericField()
    {
        var haptic = new Haptic(); using var tools = new MobileCropControls(haptic);
        var settings = new WMCropSettings { VisibleWidth = .6, VisibleHeight = .6, AspectPreset = WMCropAspectPreset.Free };
        tools.Present(settings, 600, 400); tools.SettingsChanged += next => settings = next;
        var window = new Window { Width = 320, Height = 240, Content = tools }; window.Show(); window.UpdateLayout();
        try
        {
            var expected = WMCropPlanner.RotateClockwise(settings, 600, 400); Click(ByName(tools, "顺时针旋转 90 度")); Assert.Equal(expected, settings);
            Click(ByName(tools, "水平翻转")); Click(ByName(tools, "垂直翻转")); Assert.True(settings.FlipHorizontal); Assert.True(settings.FlipVertical);
            Click(ByName(tools, "3:2")); Click(ByName(tools, "3:2")); Assert.True(settings.AspectPortrait);
            Click(ByName(tools, "拉直")); Assert.True(tools.IsStraightenOpen); window.UpdateLayout();
            tools.Straighten.Trigger.Focus();
            window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None); window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
            Assert.Equal(.2, settings.StraightenDegrees, 8); Assert.Equal(2, haptic.Calls);
            tools.Present(settings with { StraightenDegrees = 12.3 }, 600, 400); Assert.Equal(2, haptic.Calls);
            Assert.Empty(tools.GetVisualDescendants().OfType<Slider>()); Assert.Empty(tools.GetVisualDescendants().OfType<NumericUpDown>());
            Assert.Equal(4, tools.GetVisualDescendants().OfType<PhosphorIcon>().Count());
            Assert.All(tools.GetVisualDescendants().OfType<PhosphorIcon>(), icon => Assert.Equal(27, icon.Bounds.Height));
            Click(ByName(tools, "拉直")); Assert.False(tools.IsStraightenOpen);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(320, 700, false)]
    [InlineData(430, 932, false)]
    [InlineData(800, 900, true)]
    [InlineData(900, 420, false)]
    public async Task MobileEditor_PreservesToolbarCenterSafeAreasAndResponsiveCropPanel(int width, int height, bool sidebar)
    {
        await using var host = await HostAsync(); using var editor = new MobileCropEditor(host, _ => Task.CompletedTask);
        var window = new Window { Width = width, Height = height, Content = editor }; window.Show();
        try
        {
            Assert.True(await editor.BeginAsync()); editor.ApplySafeArea(new Thickness(0, 24, 0, 34)); window.UpdateLayout();
            var apply = ByName(editor, "应用裁切"); var toolbar = apply.GetVisualAncestors().OfType<Border>().First(border => border.Child is Grid);
            Assert.Equal(68, toolbar.Bounds.Height); Assert.Equal(24, toolbar.Padding.Top);
            var title = Assert.Single(editor.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "裁切");
            var titleCenter = title.TranslatePoint(new Point(title.Bounds.Width / 2, title.Bounds.Height / 2), editor)!.Value;
            Assert.InRange(Math.Abs(width / 2d - titleCenter.X), 0, 1);
            Assert.Equal(64, apply.Bounds.Width); Assert.Equal(34, apply.Bounds.Height);
            Assert.Equal(VerticalAlignment.Center, apply.VerticalContentAlignment); Assert.Equal(HorizontalAlignment.Center, apply.HorizontalContentAlignment);
            Assert.All(new[] { "取消裁切", "重置裁切" }, name => Assert.Equal(40, ByName(editor, name).Bounds.Height));
            var panel = editor.Tools.GetVisualAncestors().OfType<Border>().First();
            var angleReadout = Assert.Single(editor.Tools.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "0.0°");
            var angleParent = Assert.IsType<Grid>(angleReadout.Parent);
            Assert.True(angleReadout.Bounds.Top >= 0); Assert.True(angleReadout.Bounds.Bottom <= angleParent.Bounds.Height);
            Assert.True(angleReadout.Margin.Top >= 0);
            if (sidebar) { Assert.Equal(320, panel.Bounds.Width); Assert.Equal(width - 320, editor.Canvas.Bounds.Width); }
            else
            {
                Assert.Equal(Math.Clamp(height * .22, 168, 184) + 34, panel.Bounds.Height);
                var before = panel.Bounds.Height; Click(ByName(editor.Tools, "拉直")); window.UpdateLayout(); Assert.Equal(before + 44, panel.Bounds.Height);
                Assert.True(editor.Canvas.Bounds.Height > 100);
            }
            Assert.Equal(1, editor.Canvas.SourceDecodeCount);
            Assert.True(await editor.CancelAsync());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task MobileCropDraft_DoesNotRenderUntilApply_AndExportUndoRedoReuseCanonicalState()
    {
        await using var host = await HostAsync(); var outcomes = new List<MobileCropOutcome>();
        using var editor = new MobileCropEditor(host, outcome => { outcomes.Add(outcome); return Task.CompletedTask; });
        var window = new Window { Width = 390, Height = 844, Content = editor }; window.Show();
        try
        {
            var history = host.Controller.State.History.Count; var before = host.Metrics.Snapshot(); var preview = host.Controller.State.PreviewUrl;
            Assert.True(await editor.BeginAsync()); Assert.False(await editor.BeginAsync()); window.UpdateLayout();
            Click(ByName(editor.Tools, "3:2")); Click(ByName(editor.Tools, "水平翻转"));
            var from = editor.Canvas.TranslatePoint(editor.Canvas.SelectionBounds.TopLeft, window)!.Value;
            window.MouseDown(from, MouseButton.Left);
            for (var index = 1; index <= 40; index++) window.MouseMove(from + new Vector(index, index * .5));
            window.MouseUp(from + new Vector(40, 20), MouseButton.Left);
            using var first = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
            using var second = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, false);
            var center = editor.Canvas.TranslatePoint(editor.Canvas.SelectionBounds.Center, window)!.Value;
            Touch(editor.Canvas, first, window, center - new Vector(35, 0), InputElement.PointerPressedEvent);
            Touch(editor.Canvas, second, window, center + new Vector(35, 0), InputElement.PointerPressedEvent);
            Touch(editor.Canvas, second, window, center + new Vector(60, 0), InputElement.PointerMovedEvent);
            Touch(editor.Canvas, first, window, center, InputElement.PointerReleasedEvent);
            Touch(editor.Canvas, second, window, center, InputElement.PointerReleasedEvent);
            var crop = host.Controller.State.CropTool.Draft; Assert.NotEqual(WMCropSettings.Identity, crop);
            Assert.Equal(preview, host.Controller.State.PreviewUrl); Assert.Equal(history, host.Controller.State.History.Count);
            AssertStages(before, host.Metrics.Snapshot(), 0); Assert.Equal(1, editor.Canvas.SourceDecodeCount);
            Assert.True(await editor.ApplyAsync()); Assert.Equal(new[] { MobileCropOutcome.Applied }, outcomes);
            AssertStages(before, host.Metrics.Snapshot(), 1);
            Assert.False(await editor.ApplyAsync()); Assert.Equal(history + 1, host.Controller.State.History.Count); Assert.False(host.Controller.State.HasTransientEdits);
            var request = new WMExportRequest([host.Controller.State.CurrentMediaId!], WMExportFormat.Jpeg8, null, 100, WMExportDestinationKind.SystemPicker)
            { DestinationDirectory = Path.Combine(root, "export") };
            var beforeExport = host.Metrics.Snapshot(); var exported = await host.Controller.ExportAsync(request); Assert.True(exported.IsSuccess);
            using var original = SKBitmap.Decode(Photo()); using var expected = WMCropProcessor.Apply(original, crop);
            using var actual = SKBitmap.Decode(Assert.Single(exported.Items).DestinationHandle!);
            Assert.Equal(expected.Width, actual.Width); Assert.Equal(expected.Height, actual.Height);
            foreach (var x in new[] { actual.Width / 4, actual.Width * 3 / 4 })
            foreach (var y in new[] { actual.Height / 4, actual.Height * 3 / 4 })
            {
                var a = actual.GetPixel(x, y); var b = expected.GetPixel(x, y);
                Assert.InRange(Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue), 0, 12);
            }
            var afterExport = host.Metrics.Snapshot(); AssertStages(beforeExport, afterExport, 1);
            Assert.True((await host.Controller.ExportAsync(request)).IsSuccess); AssertStages(afterExport, host.Metrics.Snapshot(), 0);
            await host.Controller.UndoAsync(); Assert.Equal(WMCropSettings.Identity, host.Controller.State.CropTool.Committed);
            await host.Controller.RedoAsync(); Assert.Equal(crop, host.Controller.State.CropTool.Committed);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ShellBack_DismissesNumericFirst_ThenDiscardsOnlyCropAndReturnsToRetainedWorkspace()
    {
        await using var host = await HostAsync(); var back = new WMSystemBackDispatcher(); var originalPage = new Border();
        using var shell = new MobilePageNavigator(originalPage, back); var window = new Window { Width = 390, Height = 844, Content = shell }; window.Show();
        MobileCropEditor? editor = null;
        try
        {
            var before = host.Metrics.Snapshot(); var history = host.Controller.State.History.Count;
            editor = new MobileCropEditor(host, async _ => await shell.BackAsync(), systemBack: back);
            Assert.True(shell.Push(editor, handlesBottomSafeArea: true)); Assert.True(await editor.BeginAsync()); window.UpdateLayout();
            Click(ByName(editor.Tools, "水平翻转")); Click(ByName(editor.Tools, "拉直")); window.UpdateLayout(); editor.Tools.Straighten.OpenPicker();
            Assert.True(back.TryDispatch()); Assert.False(editor.Tools.Straighten.IsPickerOpen); Assert.Equal(1, shell.NavigationDepth); Assert.True(host.Controller.State.HasTransientEdits);
            Assert.True(back.TryDispatch()); await Until(() => shell.NavigationDepth == 0);
            Assert.Same(originalPage, shell.CurrentPage); Assert.False(host.Controller.State.HasTransientEdits);
            Assert.Equal(history, host.Controller.State.History.Count); AssertStages(before, host.Metrics.Snapshot(), 0); Assert.Equal(WMWorkspaceMode.Template, host.Controller.State.Mode);
        }
        finally { editor?.Dispose(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task ExternalSessionSwitch_PreventsOldCropCommandsFromChangingNewDocument()
    {
        await using var host = await HostAsync(); var callbacks = 0;
        using var editor = new MobileCropEditor(host, _ => { callbacks++; return Task.CompletedTask; });
        var window = new Window { Width = 390, Height = 844, Content = editor }; window.Show();
        try
        {
            Assert.True(await editor.BeginAsync()); Click(ByName(editor.Tools, "水平翻转"));
            var newSession = await host.CreateAsync(); Assert.False(await editor.ApplyAsync()); Assert.Equal(0, callbacks);
            Assert.Equal(newSession, host.Controller.State.SessionId); Assert.False(host.Controller.State.HasTransientEdits); Assert.Empty(host.Controller.State.History);
            Assert.True(await editor.CanLeaveAsync()); Assert.True(await editor.CancelAsync()); Assert.Equal(1, callbacks);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task BusyApply_RejectsDuplicateCommandsAndNavigation_AndDisposalRejectsLateCompletion()
    {
        var renderer = new GateRenderer(); await using var host = await HostAsync(renderer);
        var template = new WMCanvas { ID = "CROP-GATE", LayoutSchemaVersion = 2, CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.FollowPrimary }, ImageProperties = new WMImage { Show = true } };
        WMPosterAssetSlots.EnsurePrimary(template); template.Children.Add(new WMLine { ID = "CROP-LINE", Thickness = 1,
            Style = new WMStyle { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(10), Top = WMStyleLength.Percent(10), Width = WMStyleLength.Percent(80) } });
        await host.Controller.CommitTemplateAsync(new(template.ID, Global.CanvasSerialize(template)), WMApplyScope.Current);
        var callbacks = 0; using var editor = new MobileCropEditor(host, _ => { callbacks++; return Task.CompletedTask; });
        var window = new Window { Width = 390, Height = 844, Content = editor }; window.Show();
        try
        {
            Assert.True(await editor.BeginAsync()); Click(ByName(editor.Tools, "水平翻转")); renderer.Block = true;
            var pending = editor.ApplyAsync(); await renderer.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(editor.IsBusy); Assert.False(await editor.ApplyAsync()); Assert.False(await editor.CancelAsync()); Assert.False(await editor.CanLeaveAsync());
            editor.Dispose(); renderer.Release.TrySetResult(); Assert.False(await pending); Assert.Equal(0, callbacks);
            Assert.False(await editor.ApplyAsync()); Assert.False(editor.Canvas.IsEnabled);
        }
        finally { renderer.Release.TrySetResult(); window.Close(); }
    }

    private async Task<WMNativeWorkspaceHost> HostAsync(IWMTemplateRenderer? renderer = null)
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, "source.png"); await File.WriteAllBytesAsync(path, Photo());
        var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"), templateRenderer: renderer);
        await host.CreateAsync(); await host.Controller.ImportMediaAsync([new WMPhotoImportSource("source.png", _ => Task.FromResult<Stream>(File.OpenRead(path)))]); return host;
    }
    private static byte[] Photo()
    {
        using var bitmap = new SKBitmap(600, 400); using var canvas = new SKCanvas(bitmap); canvas.Clear(SKColors.Coral);
        using var paint = new SKPaint { Color = SKColors.RoyalBlue }; canvas.DrawRect(300, 0, 300, 400, paint);
        using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); return data.ToArray();
    }
    private static Button ByName(Control owner, string name) => Assert.Single(owner.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name);
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Until(Func<bool> ready) { var end = DateTime.UtcNow.AddSeconds(10); while (!ready() && DateTime.UtcNow < end) await Task.Delay(10); Assert.True(ready()); }
    private static void AssertRect(Rect expected, Rect actual) { Assert.Equal(expected.X, actual.X, 5); Assert.Equal(expected.Y, actual.Y, 5); Assert.Equal(expected.Width, actual.Width, 5); Assert.Equal(expected.Height, actual.Height, 5); }
    private static void AssertStages(WMWorkspaceMetricSnapshot before, WMWorkspaceMetricSnapshot after, int delta)
    {
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode }) Assert.Equal(delta, after.Calls.GetValueOrDefault(stage) - before.Calls.GetValueOrDefault(stage));
        if (delta == 0) foreach (var stage in new[] { WMWorkspaceMetricStage.Scale, WMWorkspaceMetricStage.Crop }) Assert.Equal(before.Calls.GetValueOrDefault(stage), after.Calls.GetValueOrDefault(stage));
    }
    private static void Touch(Control control, IPointer pointer, Window window, Point point, RoutedEvent routedEvent)
    {
        var properties = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        control.RaiseEvent(routedEvent == InputElement.PointerPressedEvent
            ? new PointerPressedEventArgs(control, pointer, window, point, 0, properties, KeyModifiers.None)
            : routedEvent == InputElement.PointerReleasedEvent
                ? new PointerReleasedEventArgs(control, pointer, window, point, 1, new PointerPointProperties(), KeyModifiers.None, MouseButton.Left)
                : new PointerEventArgs(routedEvent, control, pointer, window, point, 1, properties, KeyModifiers.None));
    }
    private sealed class Haptic : IWMHapticFeedback { public int Calls; public void Perform() => Calls++; }
    private sealed class GateRenderer : IWMTemplateRenderer
    {
        private readonly WMTemplateRenderer inner = new(new WatermarkHelper());
        public bool Block;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private void Wait(CancellationToken token) { if (Block) { Entered.TrySetResult(); Release.Task.WaitAsync(token).GetAwaiter().GetResult(); } }
        public async Task<byte[]> RenderAsync(WMTemplateRenderRequest request, CancellationToken token = default) { if (Block) { Entered.TrySetResult(); await Release.Task.WaitAsync(token); } return await inner.RenderAsync(request, token); }
        public SKBitmap RenderBitmap(WMCanvas canvas, SKBitmap source, CancellationToken token = default) { Wait(token); return inner.RenderBitmap(canvas, source, token); }
        public WMTemplateBitmapRenderResult RenderBitmapWithLayout(WMCanvas canvas, SKBitmap source, CancellationToken token = default) { Wait(token); return inner.RenderBitmapWithLayout(canvas, source, token); }
    }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
