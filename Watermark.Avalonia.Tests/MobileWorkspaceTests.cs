using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Directory = System.IO.Directory;

namespace Watermark.Avalonia.Tests;

public sealed class MobileWorkspaceTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-mobile-workspace-" + Guid.NewGuid().ToString("N"));

    [AvaloniaTheory]
    [InlineData(320, 700, false)]
    [InlineData(430, 932, false)]
    [InlineData(800, 900, true)]
    [InlineData(900, 500, false)]
    [InlineData(1100, 800, true)]
    public async Task OriginalChrome_UsesSafeAreaCenteredIconsMediaOverlayAndResponsivePanel(int width, int height, bool sidebar)
    {
        await using var host = await HostAsync(); using var shell = new MobileShell(_ => new Border()); var tools = new Tools();
        using var workspace = new MobileWorkspacePage(host, shell, tools); shell.Push(workspace, handlesBottomSafeArea: true);
        var window = Show(shell, width, height);
        try
        {
            shell.ApplySafeArea(new Thickness(8, 59, 12, 34)); window.UpdateLayout();
            Assert.False(TopLevel.GetAutoSafeAreaPadding(workspace)); Assert.Equal(sidebar, tools.Sidebar); Assert.Equal(34, tools.SafeArea.Bottom);
            var back = ByName(workspace, "返回上一页"); var toolbar = back.GetVisualAncestors().OfType<Border>().First(border => border.Height == 103);
            Assert.Equal(103, toolbar.Bounds.Height); Assert.Equal(59, toolbar.Padding.Top); Assert.Equal(8, toolbar.Padding.Left); Assert.Equal(12, toolbar.Padding.Right);
            Assert.True(back.IsEffectivelyVisible); Assert.Equal(VerticalAlignment.Center, back.VerticalContentAlignment);
            var action = ByName(workspace, "导出作品"); Assert.Equal(32, action.Bounds.Height); Assert.Equal(HorizontalAlignment.Center, action.HorizontalContentAlignment);
            Assert.True(action.TranslatePoint(new Point(action.Bounds.Width, 0), workspace)!.Value.X <= width - 12);
            if (width > 370)
            {
                var name = Assert.Single(workspace.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "source-0.png");
                Assert.Equal(toolbar.Padding.Left + 32 + 8, name.TranslatePoint(new Point(), workspace)!.Value.X, 4);
            }
            var panel = tools.View.GetVisualAncestors().OfType<Border>().First(border => ReferenceEquals(border.Child, tools.View));
            if (sidebar) { Assert.Equal(width >= 1024 ? 360 : 320, panel.Bounds.Width); Assert.Equal(0, panel.CornerRadius.TopLeft); }
            else { Assert.Equal(height <= 560 && width > height ? 14 : 18, panel.CornerRadius.TopLeft); Assert.Equal(height <= 560 ? 298 : Math.Min(340, height * .44) + 34, panel.Bounds.Height, 4); }
            var photo = ByName(workspace, "查看 source-0.png"); Assert.Equal(52, photo.Bounds.Width); Assert.Equal(52, photo.Bounds.Height);
            var check = ByName(workspace, "取消选择 source-0.png"); Assert.Equal(32, check.Bounds.Width); Assert.Same(photo.Parent, check.Parent);
            Assert.Equal(56, Assert.IsType<Grid>(photo.Parent).Bounds.Height); Assert.Equal(2, workspace.ThumbnailDecodeCount);
            Assert.Equal(1, workspace.Preview.DecodeCount); Assert.True(workspace.Preview.HasImage);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ToolPresentationAndPassiveSelection_ResizeWithoutDecodingOrReplayingAgain()
    {
        await using var host = await HostAsync(); using var shell = new MobileShell(_ => new Border()); var tools = new Tools();
        using var workspace = new MobileWorkspacePage(host, shell, tools); shell.Push(workspace); var window = Show(shell);
        try
        {
            shell.ApplySafeArea(new Thickness(0, 24, 0, 20)); window.UpdateLayout(); var metrics = host.Metrics.Snapshot();
            var panel = Assert.Single(tools.View.GetVisualAncestors().OfType<Border>(), border => ReferenceEquals(border.Child, tools.View));
            tools.SetSpace(WMMobileEditorSpace.Small); window.UpdateLayout(); Assert.Equal(Math.Min(232, 844 * .30) + 20, panel.Bounds.Height, 4);
            tools.SetSpace(WMMobileEditorSpace.Large); window.UpdateLayout(); Assert.Equal(500, panel.Bounds.Height);
            Click(ByName(workspace, "取消选择 source-1.png")); await Until(() => !host.Controller.State.Media[1].IsSelected && Find(workspace, "选择 source-1.png") is not null);
            Click(ByName(workspace, "选择 source-1.png")); await Until(() => host.Controller.State.Media[1].IsSelected);
            for (var index = 0; index < 20; index++) host.Controller.SetPanelSize(index % 2 == 0 ? WMWorkspacePanelSize.Half : WMWorkspacePanelSize.Expanded);
            await Until(() => tools.PresentCount > 3); Assert.Equal(2, workspace.ThumbnailDecodeCount); Assert.Equal(1, workspace.Preview.DecodeCount); AssertStages(metrics, host.Metrics.Snapshot(), 0);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task CompareButton_ReusesBothDisplayBitmapsAndOneSourcePublication()
    {
        await using var host = await HostAsync(); using var shell = new MobileShell(_ => new Border());
        using var workspace = new MobileWorkspacePage(host, shell, new Tools()); shell.Push(workspace); var window = Show(shell);
        try
        {
            var metrics = host.Metrics.Snapshot();
            for (var index = 0; index < 15; index++)
            {
                Click(ByName(workspace, "查看原图")); await Until(() => host.Controller.State.IsComparingOriginal && Find(workspace, "返回编辑预览") is not null);
                Click(ByName(workspace, "返回编辑预览")); await Until(() => !host.Controller.State.IsComparingOriginal && Find(workspace, "查看原图") is not null);
            }
            Assert.Equal(2, workspace.Preview.DecodeCount); Assert.Equal(2, workspace.Preview.CachedBitmapCount); Assert.Equal(2, workspace.ThumbnailDecodeCount);
            Assert.Equal(1, host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.BlobCreate) - metrics.Calls.GetValueOrDefault(WMWorkspaceMetricStage.BlobCreate));
            AssertStages(metrics, host.Metrics.Snapshot(), 0);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task LongPress_OwnsOneTouchAndRestoresOnReleaseMoveSecondTouchDetachAndDispose()
    {
        await using var host = await HostAsync(); using var shell = new MobileShell(_ => new Border());
        using var workspace = new MobileWorkspacePage(host, shell, new Tools()); shell.Push(workspace); var window = Show(shell);
        using var first = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true); using var second = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, false);
        try
        {
            window.UpdateLayout(); var stage = workspace.Preview; var center = stage.TranslatePoint(stage.Bounds.Center, window)!.Value; var metrics = host.Metrics.Snapshot();
            Touch(stage, first, window, center, InputElement.PointerPressedEvent); Assert.Same(stage, first.Captured);
            await Until(() => host.Controller.State.IsComparingOriginal);
            Touch(stage, first, window, center, InputElement.PointerReleasedEvent); await Until(() => !host.Controller.State.IsComparingOriginal); Assert.Null(first.Captured);
            Touch(stage, first, window, center, InputElement.PointerPressedEvent); Touch(stage, first, window, center + new Vector(9, 0), InputElement.PointerMovedEvent);
            await Task.Delay(230); Assert.False(host.Controller.State.IsComparingOriginal); Assert.Null(first.Captured);
            Touch(stage, first, window, center, InputElement.PointerPressedEvent); await Until(() => host.Controller.State.IsComparingOriginal);
            Touch(stage, second, window, center, InputElement.PointerPressedEvent); await Until(() => !host.Controller.State.IsComparingOriginal);
            Assert.Null(first.Captured); Assert.Null(second.Captured);
            Touch(stage, first, window, center, InputElement.PointerPressedEvent); await Until(() => host.Controller.State.IsComparingOriginal);
            window.Content = null; await Until(() => !host.Controller.State.IsComparingOriginal); Assert.Null(first.Captured);
            window.Content = shell; window.UpdateLayout(); center = stage.TranslatePoint(stage.Bounds.Center, window)!.Value;
            Touch(stage, first, window, center, InputElement.PointerPressedEvent); await Until(() => host.Controller.State.IsComparingOriginal);
            workspace.Dispose(); await Until(() => !host.Controller.State.IsComparingOriginal); Assert.Null(first.Captured);
            Assert.Equal(0, stage.CachedBitmapCount); AssertStages(metrics, host.Metrics.Snapshot(), 0);
        }
        finally { first.Capture(null); second.Capture(null); window.Close(); }
    }

    [AvaloniaFact]
    public async Task PhotoSelection_UpdatesRealPreviewWhileCheckboxDoesNotNavigateOrRender()
    {
        await using var host = await HostAsync(); using var shell = new MobileShell(_ => new Border());
        using var workspace = new MobileWorkspacePage(host, shell, new Tools()); shell.Push(workspace); var window = Show(shell);
        try
        {
            var first = host.Controller.State.CurrentMediaId; var second = host.Controller.State.Media[1].Id; var metrics = host.Metrics.Snapshot();
            Click(ByName(workspace, "取消选择 source-1.png")); await Until(() => !host.Controller.State.Media[1].IsSelected);
            Assert.Equal(first, host.Controller.State.CurrentMediaId); AssertStages(metrics, host.Metrics.Snapshot(), 0);
            Click(ByName(workspace, "查看 source-1.png")); await Until(() => host.Controller.State.CurrentMediaId == second && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
            await Until(() => workspace.Preview.DecodeCount == 2); Assert.Equal(2, workspace.ThumbnailDecodeCount);
            Assert.True(host.Surfaces.TryGet(host.Controller.State.PreviewUrl!, out var bytes)); using var image = SKBitmap.Decode(bytes.ToArray());
            Assert.Equal(SKColors.SeaGreen, image.GetPixel(20, 20)); Assert.False(host.Controller.State.Media[1].IsSelected);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task CropApplyCancelUndoRedoAndReturn_KeepOneWorkspaceAndDurableHistory()
    {
        await using var host = await HostAsync(); var id = host.Controller.State.SessionId!; using var shell = new MobileShell(_ => new Border()); var tools = new Tools(); var haptic = new Haptic();
        using var workspace = new MobileWorkspacePage(host, shell, tools, haptic); shell.Push(workspace); var window = Show(shell); var initial = host.Controller.State.HistoryCursor;
        try
        {
            Assert.True(await workspace.OpenCropAsync()); var crop = Assert.IsType<MobileCropEditor>(workspace.Crop); Assert.True(crop.IsActive);
            await host.Controller.UpdateCropDraftAsync(new WMCropSettings { VisibleWidth = .5, VisibleHeight = 1, CenterX = .25, AspectPreset = WMCropAspectPreset.Free });
            Assert.True(await crop.ApplyAsync()); Assert.Null(workspace.Crop); Assert.Equal(initial + 1, host.Controller.State.HistoryCursor); Assert.True(workspace.Preview.IsEffectivelyVisible);
            Assert.Same(tools.View, tools.View.GetVisualAncestors().OfType<Border>().First(border => ReferenceEquals(border.Child, tools.View)).Child);
            Click(ByName(workspace, "撤销")); await Until(() => host.Controller.State.HistoryCursor == initial && ByName(workspace, "重做").IsEnabled);
            Click(ByName(workspace, "重做")); await Until(() => host.Controller.State.HistoryCursor == initial + 1 && ByName(workspace, "撤销").IsEnabled);
            Assert.True(await workspace.OpenCropAsync()); Assert.False(await shell.BackAsync()); Assert.Null(workspace.Crop); Assert.Equal(1, shell.NavigationDepth);
            Assert.Equal(initial + 1, host.Controller.State.HistoryCursor); Assert.True(await shell.BackAsync()); Assert.Equal(0, shell.NavigationDepth); Assert.Equal(0, host.Surfaces.Count);
            Assert.True(await host.OpenAsync(id)); Assert.Equal(initial + 1, host.Controller.State.HistoryCursor); Assert.Equal(1, tools.Disposals);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DraftApplyCancelAndBack_AreCanonicalAndDoNotSilentlyLeaveThePage()
    {
        await using var host = await HostAsync(); var back = new WMSystemBackDispatcher(); using var shell = new MobileShell(_ => new Border(), back); var haptic = new Haptic();
        using var workspace = new MobileWorkspacePage(host, shell, new Tools(), haptic, back); shell.Push(workspace); var window = Show(shell);
        try
        {
            await host.Controller.SetModeAsync(WMWorkspaceMode.Collage);
            var draft = new WMCollageDraft(host.Controller.State.Media.Select(item => item.Id).Reverse().ToArray(), WMCollageDirection.Horizontal);
            await host.Controller.UpdateCollageDraftAsync(draft); await Until(() => ByName(workspace, "应用当前分类设置").IsVisible);
            var export = ByName(workspace, "导出作品"); Assert.False(export.IsEnabled); Assert.Equal(1, export.Opacity);
            Assert.Equal("#ffdfe8f5", Assert.IsType<global::Avalonia.Media.SolidColorBrush>(export.Background).Color.ToString());
            var label = Assert.Single(((StackPanel)export.Content!).Children.OfType<TextBlock>());
            Assert.Equal("#ff9bb9df", Assert.IsType<global::Avalonia.Media.SolidColorBrush>(label.Foreground).Color.ToString());
            Assert.True(await workspace.ApplyCurrentEditAsync()); Assert.False(host.Controller.State.HasTransientEdits);
            var saved = await host.Sessions.OpenAsync(host.Controller.State.SessionId!); Assert.Equal(WMCollageDirection.Horizontal, Assert.IsType<WMCollageDraft>(saved.Session!.CollageConfiguration).Direction);
            await host.Controller.UpdateCollageDraftAsync(draft with { Direction = WMCollageDirection.Vertical }); Assert.True(back.TryDispatch());
            await Until(() => !host.Controller.State.HasTransientEdits); Assert.Equal(1, shell.NavigationDepth); Assert.Equal(WMCollageDirection.Horizontal, host.Controller.State.CollageTool.Draft.Direction);
            await host.Controller.SetCompareOriginalAsync(true); Assert.True(back.TryDispatch()); await Until(() => !host.Controller.State.IsComparingOriginal);
            Assert.Equal(1, shell.NavigationDepth); Assert.True(back.TryDispatch()); await Until(() => shell.NavigationDepth == 0); Assert.Equal(0, host.Surfaces.Count); Assert.Equal(2, haptic.Calls);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ExportDrawerAndCompletion_UseSameJobAndDismissObsoleteCompletionAfterSessionSwitch()
    {
        var sink = new Sink(root); await using var host = await HostAsync(sink); using var shell = new MobileShell(_ => new Border());
        using var workspace = new MobileWorkspacePage(host, shell, new Tools()); shell.Push(workspace); var window = Show(shell);
        try
        {
            var showing = workspace.OpenExportAsync(); var run = workspace.Export.RunOrCancelAsync();
            await Until(() => Find(shell.Dialogs, "继续编辑") is not null); Assert.Equal(2, sink.Saved.Count); Assert.Equal(1, shell.Dialogs.Count);
            var second = await host.CreateAsync(); await Until(() => shell.Dialogs.Count == 0); Assert.True(await run); Assert.False(await showing);
            Assert.Equal(second, host.Controller.State.SessionId); Assert.False(await workspace.OpenCropAsync()); Assert.False(await workspace.ApplyCurrentEditAsync());
            await Until(() => workspace.Preview.CachedBitmapCount == 0 && workspace.CachedThumbnailCount == 0);
            Click(ByName(workspace, "返回上一页")); await Until(() => shell.NavigationDepth == 0); Assert.Equal(second, host.Controller.State.SessionId);
            Assert.All(sink.Saved, path => Assert.True(File.Exists(path)));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ActiveExport_ProtectsPageNavigationAndCanBeCanceledFromTheDrawer()
    {
        var sink = new Sink(root) { Block = true }; await using var host = await HostAsync(sink); using var shell = new MobileShell(_ => new Border());
        var tools = new Tools(); using var workspace = new MobileWorkspacePage(host, shell, tools); shell.Push(workspace); var window = Show(shell);
        try
        {
            var job = host.Controller.StartExportAsync(); await sink.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(workspace.IsBusy); Assert.False(await shell.BackAsync()); Assert.False(await workspace.OpenCropAsync());
            await Until(() => !ByName(workspace, "撤销").IsEnabled); Assert.True(tools.View.IsEffectivelyEnabled);
            var showing = workspace.OpenExportAsync(); Assert.Equal(1, shell.Dialogs.Count); Assert.False(await workspace.Export.RunOrCancelAsync());
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job); Assert.True(shell.Dialogs.TryHandleBack()); Assert.False(await showing);
            Assert.False(workspace.IsBusy); Assert.Equal(1, shell.NavigationDepth);
        }
        finally { sink.Release.TrySetResult(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task CroppedPhoto_ExportsExactTransformAndReusesCompletedArtifactsWhenDrawerReopens()
    {
        var sink = new Sink(root); await using var host = await HostAsync(sink); using var shell = new MobileShell(_ => new Border());
        using var workspace = new MobileWorkspacePage(host, shell, new Tools()); shell.Push(workspace); var window = Show(shell);
        try
        {
            Assert.True(await workspace.OpenCropAsync());
            await host.Controller.UpdateCropDraftAsync(new WMCropSettings { VisibleWidth = .5, VisibleHeight = 1, CenterX = .25, AspectPreset = WMCropAspectPreset.Free });
            Assert.True(await workspace.Crop!.ApplyAsync());
            var before = host.Metrics.Snapshot(); var showing = workspace.OpenExportAsync(); var run = workspace.Export.RunOrCancelAsync();
            await Until(() => Find(shell.Dialogs, "继续编辑") is not null); Click(ByName(shell.Dialogs, "继续编辑")); Assert.True(await run); Assert.False(await showing);
            using var first = SKBitmap.Decode(sink.Saved[0]); using var second = SKBitmap.Decode(sink.Saved[1]);
            Assert.Equal(120, first.Width); Assert.Equal(160, first.Height); Assert.Equal(240, second.Width); Assert.Equal(160, second.Height);
            var after = host.Metrics.Snapshot();
            // Two JPEG outputs each decode/encode once; only the cropped photo needs an operation replay.
            Assert.Equal(new[] { 2, 1, 2 }, new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode }
                .Select(stage => after.Calls.GetValueOrDefault(stage) - before.Calls.GetValueOrDefault(stage)).ToArray());
            showing = workspace.OpenExportAsync(); run = workspace.Export.RunOrCancelAsync();
            await Until(() => Find(shell.Dialogs, "继续编辑") is not null); Click(ByName(shell.Dialogs, "继续编辑")); Assert.True(await run); Assert.False(await showing);
            Assert.Equal(4, sink.Saved.Count); AssertStages(after, host.Metrics.Snapshot(), 0);
            Assert.Equal(File.ReadAllBytes(sink.Saved[0]), File.ReadAllBytes(sink.Saved[2])); Assert.Equal(1, shell.NavigationDepth);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ForeignPageTouchAndLateRelease_CannotChangeTheNewSessionsComparison()
    {
        await using var host = await HostAsync(); using var shell = new MobileShell(_ => new Border());
        using var workspace = new MobileWorkspacePage(host, shell, new Tools()); shell.Push(workspace); var window = Show(shell);
        using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Touch, true);
        try
        {
            var stage = workspace.Preview; var center = stage.TranslatePoint(stage.Bounds.Center, window)!.Value;
            Touch(stage, pointer, window, center, InputElement.PointerPressedEvent); await Until(() => host.Controller.State.IsComparingOriginal);
            var next = await host.CreateAsync(); var path = Path.Combine(root, "source-1.png");
            await host.Controller.ImportMediaAsync([new WMPhotoImportSource("new.png", _ => Task.FromResult<Stream>(File.OpenRead(path)))]);
            await host.Controller.SetCompareOriginalAsync(true); var original = host.Controller.State.PreviewUrl;
            await Until(() => stage.CachedBitmapCount == 0 && workspace.CachedThumbnailCount == 0);
            Assert.Null(pointer.Captured); Touch(stage, pointer, window, center, InputElement.PointerReleasedEvent);
            Touch(stage, pointer, window, center, InputElement.PointerPressedEvent); await Task.Delay(230); Assert.Null(pointer.Captured);
            workspace.Dispose(); Assert.Equal(next, host.Controller.State.SessionId); Assert.True(host.Controller.State.IsComparingOriginal); Assert.Equal(original, host.Controller.State.PreviewUrl);
            Assert.True(host.Surfaces.TryGet(original!, out _));
        }
        finally { pointer.Capture(null); window.Close(); }
    }

    private async Task<WMNativeWorkspaceHost> HostAsync(IWMExportSink? sink = null)
    {
        Directory.CreateDirectory(root); var sources = new List<IWMPhotoImportSource>();
        for (var index = 0; index < 2; index++)
        {
            var path = Path.Combine(root, $"source-{index}.png"); using var bitmap = new SKBitmap(240, 160); bitmap.Erase(index == 0 ? SKColors.Coral : SKColors.SeaGreen);
            using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); await File.WriteAllBytesAsync(path, data.ToArray());
            sources.Add(new WMPhotoImportSource(Path.GetFileName(path), _ => Task.FromResult<Stream>(File.OpenRead(path))));
        }
        var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"), exportSink: sink); await host.CreateAsync(); await host.Controller.ImportMediaAsync(sources); return host;
    }
    private static Window Show(Control content, int width = 390, int height = 844) { var window = new Window { Width = width, Height = height, Content = content }; window.Show(); window.UpdateLayout(); return window; }
    private static Button? Find(Control owner, string name) { owner.UpdateLayout(); return owner.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => AutomationProperties.GetName(button) == name); }
    private static Button ByName(Control owner, string name) => Assert.IsType<Button>(Find(owner, name));
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Until(Func<bool> ready) { var end = DateTime.UtcNow.AddSeconds(15); while (!ready() && DateTime.UtcNow < end) await Task.Delay(10); Assert.True(ready()); }
    private static void AssertStages(WMWorkspaceMetricSnapshot before, WMWorkspaceMetricSnapshot after, int delta)
    { foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Scale, WMWorkspaceMetricStage.Crop, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode }) Assert.Equal(delta, after.Calls.GetValueOrDefault(stage) - before.Calls.GetValueOrDefault(stage)); }
    private static void Touch(Control control, IPointer pointer, Window window, Point point, RoutedEvent routedEvent)
    {
        var properties = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        control.RaiseEvent(routedEvent == InputElement.PointerPressedEvent ? new PointerPressedEventArgs(control, pointer, window, point, 0, properties, KeyModifiers.None)
            : routedEvent == InputElement.PointerReleasedEvent ? new PointerReleasedEventArgs(control, pointer, window, point, 1, new PointerPointProperties(), KeyModifiers.None, MouseButton.Left)
            : new PointerEventArgs(routedEvent, control, pointer, window, point, 1, properties, KeyModifiers.None));
    }
    private sealed class Tools : IMobileWorkspaceTools
    {
        public Control View { get; } = new Border();
        public bool IsBusy => false;
        public WMMobileToolPresentation Presentation { get; private set; } = new(WMWorkspaceMode.Template, WMMobileEditorTool.TemplatePicker, WMMobileEditorSpace.Medium);
        public bool Sidebar; public Thickness SafeArea; public int PresentCount, Disposals;
        public event Action? PresentationChanged;
        public event Action? CropRequested { add { } remove { } }
        public event Action<string, bool>? Notice { add { } remove { } }
        public void Present(WMWorkspaceState state) => PresentCount++;
        public void SetLayout(bool sidebar, Thickness safeArea) { Sidebar = sidebar; SafeArea = safeArea; }
        public bool TryHandleBack() => false;
        public void SetSpace(WMMobileEditorSpace space) { Presentation = Presentation with { Space = space }; PresentationChanged?.Invoke(); }
        public void Dispose() => Disposals++;
    }
    private sealed class Haptic : IWMHapticFeedback { public int Calls; public void Perform() => Calls++; }
    private sealed class Sink(string root) : IWMExportSink
    {
        public List<string> Saved { get; } = []; public bool Block;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<string> SaveAsync(string renderedPath, string name, WMExportFormat format, WMExportDestinationKind destination, CancellationToken token = default)
        {
            if (Block) { Entered.TrySetResult(); await Release.Task.WaitAsync(token); } token.ThrowIfCancellationRequested();
            var path = Path.Combine(root, "export-" + Saved.Count + Path.GetExtension(name)); File.Copy(renderedPath, path); Saved.Add(path); return path;
        }
    }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
