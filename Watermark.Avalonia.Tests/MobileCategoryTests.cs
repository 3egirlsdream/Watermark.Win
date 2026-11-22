using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Directory = System.IO.Directory;

namespace Watermark.Avalonia.Tests;

public sealed class MobileCategoryTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-mobile-category-" + Guid.NewGuid().ToString("N"));

    [AvaloniaTheory]
    [InlineData(320, 700, false)]
    [InlineData(430, 932, false)]
    [InlineData(1000, 900, true)]
    public async Task Dock_UsesOriginalToolRailModeBarSafeAreaAndCenteredCards(int width, int height, bool sidebar)
    {
        await using var host = await HostAsync(WMWorkspaceMode.MultiFrame); using var shell = new MobileShell(_ => new Border()); var cache = new MobileWorkspaceThumbnailCache(host);
        using var dock = Dock(host, cache); using var workspace = new MobileWorkspacePage(host, shell, dock, thumbnailCache: cache); shell.Push(workspace);
        var window = Show(shell, width, height);
        try
        {
            shell.ApplySafeArea(new Thickness(0, 24, 0, 20)); window.UpdateLayout();
            Assert.Equal(WMMobileEditorTool.MultiFrameMaterial, dock.Presentation.Tool); Assert.Equal(WMMobileEditorSpace.Medium, dock.Presentation.Space);
            Assert.Equal(4, dock.CurrentCategory.Tools.Count); Assert.Equal(2, cache.DecodeCount); Assert.Equal(2, workspace.ThumbnailDecodeCount);
            var role = ByName(dock, "red.png 亮场"); Assert.Equal(28, role.Bounds.Height); Assert.Equal(HorizontalAlignment.Center, role.HorizontalContentAlignment);
            var mode = ByName(dock, "多帧"); Assert.Equal(sidebar ? 52 : 40, mode.Bounds.Height);
            if (sidebar) Assert.Equal(VerticalAlignment.Center, ByName(dock, "生成多帧结果").VerticalContentAlignment);
            else
            {
                var rail = ByName(dock, "模式工具"); Assert.Equal(70, rail.Bounds.Height); Assert.True(rail.Bounds.Width >= 48);
                var frame = rail.GetVisualAncestors().OfType<Border>().First(border => border.Child is ScrollViewer && border.BorderThickness.Top == 1);
                Assert.Equal(78, frame.Bounds.Height);
                var navigation = mode.GetVisualAncestors().OfType<Border>().First(border => border.Height == 72); Assert.Equal(20, navigation.Padding.Bottom);
                var category = Assert.IsType<MobileMultiFrameCategory>(dock.CurrentCategory); Assert.True(category.SelectTool(WMMobileEditorTool.MultiFrameMode)); window.UpdateLayout();
                var star = ByName(dock, "星轨"); Assert.Equal(88, star.Bounds.Width); Assert.Equal(70, star.Bounds.Height); Assert.Equal(13, star.CornerRadius.TopLeft);
                Assert.Equal(WMMobileEditorSpace.Small, dock.Presentation.Space);
            }
            Assert.NotEmpty(dock.GetVisualDescendants().OfType<PhosphorIcon>());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task CategorySwitch_RetainsToolSelectionsSharesThumbnailsAndProtectsExplicitDrafts()
    {
        await using var host = await HostAsync(WMWorkspaceMode.MultiFrame); using var shell = new MobileShell(_ => new Border()); var cache = new MobileWorkspaceThumbnailCache(host); var haptic = new Haptic();
        using var dock = Dock(host, cache, haptic); using var workspace = new MobileWorkspacePage(host, shell, dock, haptic, thumbnailCache: cache); shell.Push(workspace); var window = Show(shell);
        try
        {
            var before = host.Metrics.Snapshot(); var stack = Assert.IsType<MobileMultiFrameCategory>(dock.CurrentCategory);
            Assert.True(stack.SelectTool(WMMobileEditorTool.MultiFrameParameters)); Assert.False(stack.SelectTool(WMMobileEditorTool.MultiFrameParameters));
            Assert.True(await dock.SwitchModeAsync(WMWorkspaceMode.Collage)); Assert.Equal(2, cache.DecodeCount);
            var collage = Assert.IsType<MobileCollageCategory>(dock.CurrentCategory); var id = host.Controller.State.Media[0].Id;
            Assert.True(await collage.ToggleAsync(id)); Assert.True(host.Controller.State.HasTransientEdits); Assert.False(await dock.SwitchModeAsync(WMWorkspaceMode.MultiFrame));
            await Until(() => !ByName(dock, "多帧").IsEnabled); Assert.True(await workspace.CancelCurrentEditAsync());
            Assert.True(await dock.SwitchModeAsync(WMWorkspaceMode.MultiFrame)); Assert.Same(stack, dock.CurrentCategory);
            Assert.Equal(WMMobileEditorTool.MultiFrameParameters, dock.Presentation.Tool); Assert.Equal(2, cache.DecodeCount); AssertStages(before, host.Metrics.Snapshot(), 0, 0, 0);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task CollageMaterial_UsesImmutableDraftOrderBoundaryFeedbackAndNoImageWork()
    {
        await using var host = await HostAsync(WMWorkspaceMode.Collage); using var cache = new MobileWorkspaceThumbnailCache(host); var haptic = new Haptic();
        using var category = new MobileCollageCategory(host, cache, haptic); var window = Show(category); var ids = host.Controller.State.Media.Select(item => item.Id).ToArray();
        try
        {
            var before = host.Metrics.Snapshot(); var original = host.Controller.State.CollageTool.Draft.OrderedMediaIds.ToArray();
            Assert.True(await category.ToggleAsync(ids[0])); window.UpdateLayout();
            var pictures = category.GetVisualDescendants().OfType<Image>().ToArray(); Assert.Equal(2, pictures.Length);
            Assert.Equal(pictures[0].TranslatePoint(new Point(), category)!.Value.Y, pictures[1].TranslatePoint(new Point(), category)!.Value.Y, 4);
            Assert.True(await category.ToggleAsync(ids[1])); Assert.Equal(2, haptic.Calls);
            Assert.False(await category.MoveAsync(ids[0], -1)); Assert.Equal(2, haptic.Calls);
            Click(ByName(category, "前移 blue.png")); Assert.Equal(ids.Reverse(), host.Controller.State.CollageTool.Draft.OrderedMediaIds);
            Assert.Equal(3, haptic.Calls); Assert.Empty(original);
            Click(ByName(category, "移除 red.png")); Assert.Single(host.Controller.State.CollageTool.Draft.OrderedMediaIds);
            category.SelectTool(WMMobileEditorTool.CollageGenerate); Assert.False(ByName(category, "生成拼图").IsEnabled);
            category.SelectTool(WMMobileEditorTool.CollageMaterial); Click(ByName(category, "加入 red.png"));
            category.SelectTool(WMMobileEditorTool.CollageLayout); Click(ByName(category, "纵向")); Assert.Equal(WMCollageDirection.Vertical, host.Controller.State.CollageTool.Draft.Direction);
            Assert.Equal(2, cache.DecodeCount); AssertStages(before, host.Metrics.Snapshot(), 0, 0, 0);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(WMCollageDirection.Horizontal, 140, 60)]
    [InlineData(WMCollageDirection.Vertical, 100, 90)]
    public async Task CollageGenerate_ProducesExactPixelsOneHistoryEntryAndDurableCachedConfiguration(WMCollageDirection direction, int width, int height)
    {
        await using var host = await HostAsync(WMWorkspaceMode.Collage); var session = host.Controller.State.SessionId!;
        using var shell = new MobileShell(_ => new Border()); var cache = new MobileWorkspaceThumbnailCache(host); using var dock = Dock(host, cache);
        using var workspace = new MobileWorkspacePage(host, shell, dock, thumbnailCache: cache); shell.Push(workspace); var window = Show(shell);
        try
        {
            var category = Assert.IsType<MobileCollageCategory>(dock.CurrentCategory); var ids = host.Controller.State.Media.Select(item => item.Id).Reverse().ToArray();
            foreach (var id in ids) await category.ToggleAsync(id); await category.SetDirectionAsync(direction);
            category.SelectTool(WMMobileEditorTool.CollageGenerate); var before = host.Metrics.Snapshot(); var history = host.Controller.State.HistoryCursor;
            Click(ByName(dock, "生成拼图")); Assert.True(await category.PendingOperation); Assert.False(category.IsBusy);
            var output = host.Controller.State.CurrentMedia!; using var image = SKBitmap.Decode(output.Artifact.FilePath);
            Assert.Equal(width, image.Width); Assert.Equal(height, image.Height); Assert.Equal(SKColors.Blue, image.GetPixel(10, 10));
            Assert.Equal(SKColors.Red, image.GetPixel(direction == WMCollageDirection.Horizontal ? 50 : 10, direction == WMCollageDirection.Vertical ? 40 : 10));
            Assert.Equal(history + 1, host.Controller.State.HistoryCursor); Assert.False(host.Controller.State.HasTransientEdits);
            AssertStages(before, host.Metrics.Snapshot(), 2, 0, 1); var completed = host.Metrics.Snapshot();
            var saved = await host.Sessions.OpenAsync(session); Assert.Equal(ids, saved.Session!.CollageConfiguration!.OrderedMediaIds); Assert.Equal(direction, saved.Session.CollageConfiguration.Direction);
            await host.Controller.UndoAsync(); await host.Controller.RedoAsync(); Assert.Contains(host.Controller.State.Media, item => item.Id == output.Id && item.Artifact.Id == output.Artifact.Id);
            Assert.True(await shell.BackAsync()); Assert.True(await host.OpenAsync(session)); await host.Controller.ExecuteCollageAsync();
            Assert.Equal(output.Artifact.FilePath, host.Controller.State.CurrentMedia!.Artifact.FilePath);
            Assert.Equal(completed.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode), host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
            Assert.Equal(completed.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode), host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task MultiFrameRolesModesAndParameters_AreClonedSilentOnNoOpAndRequireEnoughLights()
    {
        await using var host = await HostAsync(WMWorkspaceMode.MultiFrame); using var cache = new MobileWorkspaceThumbnailCache(host); var haptic = new Haptic();
        using var category = new MobileMultiFrameCategory(host, cache, haptic); var window = Show(category);
        try
        {
            var first = host.Controller.State.Media[0].Id; var roles = host.Controller.State.MultiFrameTool.Draft.Roles; var before = host.Metrics.Snapshot();
            Assert.True(await category.SetRoleAsync(first, WMFrameRole.Dark)); Assert.Equal(WMFrameRole.Light, roles[first]); Assert.False(await category.SetRoleAsync(first, WMFrameRole.Dark)); Assert.Equal(1, haptic.Calls);
            category.SelectTool(WMMobileEditorTool.MultiFrameGenerate); Assert.False(ByName(category, "生成多帧结果").IsEnabled);
            Assert.False(await category.SetParameterAsync("normalize", true));
            if (!Available(host, WMImagingFeature.MultiFrame)) { Assert.False(await category.SetModeAsync(WMStackMode.StaticSky)); return; }
            Assert.True(await category.SetModeAsync(WMStackMode.StaticSky));
            var draft = host.Controller.State.MultiFrameTool.Draft; Assert.True(draft.NormalizeExposure); Assert.True(draft.AutoCrop); Assert.Equal(WMAlignmentMode.Stars, draft.Advanced!.Alignment);
            Assert.True(await category.SetParameterAsync("repair", false)); Assert.False(host.Controller.State.MultiFrameTool.Draft.RepairHotPixels);
            Assert.True(await category.SetRoleAsync(first, WMFrameRole.Light)); Assert.False(ByName(category, "生成多帧结果").IsEnabled);
            if (!Available(host, WMImagingFeature.StarTrail)) { Assert.False(await category.SetModeAsync(WMStackMode.StarTrail)); return; }
            Assert.True(await category.SetModeAsync(WMStackMode.StarTrail)); Assert.Equal(WMAlignmentMode.None, host.Controller.State.MultiFrameTool.Draft.Advanced!.Alignment);
            Assert.True(ByName(category, "生成多帧结果").IsEnabled); AssertStages(before, host.Metrics.Snapshot(), 0, 0, 0); Assert.Equal(2, cache.DecodeCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task MultiFrameGenerate_UsesNativeMasterAndOneControllerInvocationThenExportsWithoutRedecoding()
    {
        await using var host = await HostAsync(WMWorkspaceMode.MultiFrame); if (!Available(host, WMImagingFeature.StarTrail)) return;
        using var cache = new MobileWorkspaceThumbnailCache(host); using var category = new MobileMultiFrameCategory(host, cache); var window = Show(category); var session = host.Controller.State.SessionId!;
        try
        {
            var history = host.Controller.State.HistoryCursor; category.SelectTool(WMMobileEditorTool.MultiFrameGenerate); Click(ByName(category, "生成多帧结果"));
            Assert.True(await category.PendingOperation); Assert.Equal(history + 1, host.Controller.State.HistoryCursor); Assert.False(host.Controller.State.HasTransientEdits);
            var output = host.Controller.State.CurrentMedia!.Artifact; Assert.NotNull(output.HighPrecision);
            var manifest = JsonSerializer.Deserialize<WMMultiFrameManifest>(await File.ReadAllTextAsync(output.ProcessingManifestPath!))!;
            Assert.Equal(2, manifest.Frames.Count); Assert.True(manifest.StageDurationsMs["Decode"] > 0); Assert.True(manifest.StageDurationsMs["Stack"] > 0);
            var saved = await host.Sessions.OpenAsync(session); Assert.NotNull(saved.Session!.MultiFrameConfiguration); Assert.Equal(2, saved.Session.MultiFrameConfiguration.Roles.Count);
            var before = host.Metrics.Snapshot(); var request = new WMExportRequest([host.Controller.State.CurrentMediaId!], WMExportFormat.Png16, null, 100, WMExportDestinationKind.SystemPicker) { DestinationDirectory = Path.Combine(root, "export") };
            var result = await host.Controller.ExportAsync(request); Assert.True(result.IsSuccess); var bytes = await File.ReadAllBytesAsync(Assert.Single(result.Items).DestinationHandle!); Assert.Equal(16, bytes[24]);
            using var image = SKBitmap.Decode(bytes); Assert.Equal(100, image.Width); Assert.Equal(60, image.Height); var center = image.GetPixel(20, 20); Assert.True(center.Red > 240); Assert.True(center.Blue > 240);
            AssertStages(before, host.Metrics.Snapshot(), 0, 0, 1);
            var after = host.Metrics.Snapshot(); Assert.True((await host.Controller.ExportAsync(request)).IsSuccess); AssertStages(after, host.Metrics.Snapshot(), 0, 0, 0);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task RunningStack_CanCancelWhileSettingsAndNavigationAreProtected_AndRejectsLateProgress()
    {
        var engine = new GateEngine(); await using var host = await HostAsync(WMWorkspaceMode.MultiFrame, engine); if (!Available(host, WMImagingFeature.StarTrail)) return;
        using var shell = new MobileShell(_ => new Border()); var cache = new MobileWorkspaceThumbnailCache(host);
        using var dock = Dock(host, cache); using var workspace = new MobileWorkspacePage(host, shell, dock, thumbnailCache: cache); shell.Push(workspace); var window = Show(shell);
        try
        {
            var category = Assert.IsType<MobileMultiFrameCategory>(dock.CurrentCategory); category.SelectTool(WMMobileEditorTool.MultiFrameGenerate);
            var before = host.Controller.State; var run = category.RunOrCancelAsync(); Assert.True(workspace.IsBusy); Assert.False(await shell.BackAsync());
            await engine.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10)); category.Present(host.Controller.State); Assert.True(ByName(dock, "取消合成").IsEffectivelyEnabled);
            await Until(() => !ByName(workspace, "导出作品").IsEnabled); Assert.False(await workspace.OpenExportAsync()); Assert.False(await workspace.Export.ShowAsync(new Size(390, 844)));
            Assert.False(await category.SetRoleAsync(before.Media[0].Id, WMFrameRole.Dark)); Assert.False(await dock.SwitchModeAsync(WMWorkspaceMode.Collage));
            Assert.False(await category.RunOrCancelAsync()); Assert.False(await run); Assert.True(engine.Canceled); Assert.Equal(1, engine.Calls);
            Assert.Equal(before.HistoryCursor, host.Controller.State.HistoryCursor); Assert.Equal(before.PreviewUrl, host.Controller.State.PreviewUrl);
            Assert.NotEqual("不应显示的过期进度", host.Controller.State.Message); Assert.Equal(1, shell.NavigationDepth); Assert.False(workspace.IsBusy);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ForeignCategoryAndDispose_DoNotMutateNewSessionOrKeepDecodedThumbnails()
    {
        await using var host = await HostAsync(WMWorkspaceMode.Collage); using var shell = new MobileShell(_ => new Border()); var cache = new MobileWorkspaceThumbnailCache(host); using var dock = Dock(host, cache);
        using var workspace = new MobileWorkspacePage(host, shell, dock, thumbnailCache: cache); shell.Push(workspace); var window = Show(shell);
        try
        {
            var category = Assert.IsType<MobileCollageCategory>(dock.CurrentCategory); var old = host.Controller.State.Media[0].Id; var next = await host.CreateAsync();
            await Until(() => cache.Count == 0); Assert.False(await category.ToggleAsync(old)); Assert.False(await category.RunOrCancelAsync()); Assert.False(await dock.SwitchModeAsync(WMWorkspaceMode.MultiFrame));
            workspace.Dispose(); Assert.Equal(next, host.Controller.State.SessionId); Assert.Empty(host.Controller.State.Media); Assert.Equal(0, cache.Count); Assert.False(category.SelectTool(WMMobileEditorTool.CollageLayout));
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExternalNavigation_CancelsCategoryPreparationBeforeItCanStartAnOldJob(bool newSession)
    {
        await using var host = await HostAsync(WMWorkspaceMode.MultiFrame); using var shell = new MobileShell(_ => new Border()); var cache = new MobileWorkspaceThumbnailCache(host);
        var pending = new PreparingCategory(host);
        using var dock = new MobileWorkspaceDock(host, new Dictionary<WMWorkspaceMode, Func<MobileWorkspaceCategory>>
        {
            [WMWorkspaceMode.Template] = () => new UnusedCategory(host, WMWorkspaceMode.Template), [WMWorkspaceMode.ColorGrade] = () => new UnusedCategory(host, WMWorkspaceMode.ColorGrade),
            [WMWorkspaceMode.MultiFrame] = () => pending, [WMWorkspaceMode.Collage] = () => new MobileCollageCategory(host, cache)
        });
        using var workspace = new MobileWorkspacePage(host, shell, dock, thumbnailCache: cache); shell.Push(workspace); var window = Show(shell);
        try
        {
            var run = pending.RunOrCancelAsync(); await pending.Entered.Task; Assert.True(workspace.IsBusy);
            if (newSession) await host.CreateAsync(); else await host.Controller.SetModeAsync(WMWorkspaceMode.Collage);
            await Until(() => run.IsCompleted); Assert.False(await run); Assert.Equal(0, pending.Executions);
            Assert.Equal(newSession ? WMWorkspaceMode.Template : WMWorkspaceMode.Collage, host.Controller.State.Mode); Assert.False(workspace.IsBusy);
            if (newSession) Assert.Equal(0, cache.Count); else Assert.IsType<MobileCollageCategory>(dock.CurrentCategory);
        }
        finally { window.Close(); }
    }

    private MobileWorkspaceDock Dock(WMNativeWorkspaceHost host, MobileWorkspaceThumbnailCache cache, IWMHapticFeedback? haptic = null) => new(host,
        new Dictionary<WMWorkspaceMode, Func<MobileWorkspaceCategory>>
        {
            [WMWorkspaceMode.Template] = () => new UnusedCategory(host, WMWorkspaceMode.Template),
            [WMWorkspaceMode.ColorGrade] = () => new UnusedCategory(host, WMWorkspaceMode.ColorGrade),
            [WMWorkspaceMode.MultiFrame] = () => new MobileMultiFrameCategory(host, cache, haptic),
            [WMWorkspaceMode.Collage] = () => new MobileCollageCategory(host, cache, haptic)
        }, haptic);
    private async Task<WMNativeWorkspaceHost> HostAsync(WMWorkspaceMode mode, IWMImageStackEngine? engine = null)
    {
        Directory.CreateDirectory(root); var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"), imageStackEngine: engine); await host.CreateAsync();
        // Equal dimensions are required by the stack; collage uses the original unequal-size fixtures.
        await host.Controller.ImportMediaAsync([Photo("red.png", 100, 60, SKColors.Red), Photo("blue.png", mode == WMWorkspaceMode.MultiFrame ? 100 : 40, mode == WMWorkspaceMode.MultiFrame ? 60 : 30, SKColors.Blue)]);
        await host.Controller.SetModeAsync(mode); return host;
    }
    private IWMPhotoImportSource Photo(string name, int width, int height, SKColor color)
    {
        var path = Path.Combine(root, name); using var bitmap = new SKBitmap(width, height); bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, data.ToArray());
        return new WMPhotoImportSource(name, _ => Task.FromResult<Stream>(File.OpenRead(path)));
    }
    private static Window Show(Control content, int width = 390, int height = 844) { var window = new Window { Width = width, Height = height, Content = content }; window.Show(); window.UpdateLayout(); return window; }
    private static bool Available(WMNativeWorkspaceHost host, WMImagingFeature feature)
    {
        var capability = host.Capabilities.Probe(feature);
        if (OperatingSystem.IsWindows()) Assert.True(capability.IsAvailable, capability.UnavailableReason);
        else if (!capability.IsAvailable) Assert.False(string.IsNullOrWhiteSpace(capability.UnavailableReason));
        return capability.IsAvailable;
    }
    private static Button ByName(Control owner, string name) { owner.UpdateLayout(); return Assert.Single(owner.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name); }
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Until(Func<bool> predicate) { var end = DateTime.UtcNow.AddSeconds(15); while (!predicate() && DateTime.UtcNow < end) await Task.Delay(10); Assert.True(predicate()); }
    private static void AssertStages(WMWorkspaceMetricSnapshot before, WMWorkspaceMetricSnapshot after, int decode, int replay, int encode)
    { Assert.Equal(decode, after.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode) - before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode)); Assert.Equal(replay, after.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay) - before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay)); Assert.Equal(encode, after.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode) - before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode)); }
    private sealed class Haptic : IWMHapticFeedback { public int Calls; public void Perform() => Calls++; }
    private sealed class GateEngine : IWMImageStackEngine
    {
        public int Calls; public bool Canceled;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<WMOperationResult> ExecuteAsync(WMOperationRequest request, WMMultiFrameStackSettings settings, CancellationToken token = default)
        {
            Calls++; Entered.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, token); throw new InvalidOperationException("未取消"); }
            catch (OperationCanceledException) { Canceled = true; request.Progress?.Report(new(1, 1, "不应显示的过期进度", WMOperationStage.Completed)); throw; }
        }
    }
    private sealed class PreparingCategory : MobileWorkspaceCategory
    {
        public PreparingCategory(WMNativeWorkspaceHost host) : base(host, null) { InitializeViews([(WMMobileEditorTool.MultiFrameGenerate, new Border())]); }
        public override WMWorkspaceMode Mode => WMWorkspaceMode.MultiFrame;
        public override IReadOnlyList<MobileWorkspaceTool> Tools { get; } = [new(WMMobileEditorTool.MultiFrameGenerate, "生成", "sparkle", WMMobileEditorSpace.Small)];
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Executions;
        protected override bool ControllerJobIsBusy => false;
        protected override WMWorkspaceJobKind JobKind => WMWorkspaceJobKind.MultiFrame;
        protected override bool CanGenerate => true;
        protected override async Task CommitAsync(CancellationToken token) { Entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); }
        protected override Task ExecuteAsync(CancellationToken token) { Executions++; return Task.CompletedTask; }
        protected override void PresentCore(WMWorkspaceState state) { }
    }
    // The test only exercises the real stack/collage factories; remaining category views arrive in their own migration slice.
    private sealed class UnusedCategory : MobileWorkspaceCategory
    {
        private readonly WMWorkspaceMode mode;
        public override WMWorkspaceMode Mode => mode;
        public override IReadOnlyList<MobileWorkspaceTool> Tools { get; } = [new(WMMobileEditorTool.TemplatePicker, "测试", "grid-four", WMMobileEditorSpace.Small)];
        public UnusedCategory(WMNativeWorkspaceHost host, WMWorkspaceMode mode) : base(host, null) { this.mode = mode; InitializeViews([(WMMobileEditorTool.TemplatePicker, new Border())]); }
        protected override bool ControllerJobIsBusy => false;
        protected override WMWorkspaceJobKind JobKind => WMWorkspaceJobKind.DerivedMedia;
        protected override bool CanGenerate => false;
        protected override Task CommitAsync(CancellationToken token) => Task.CompletedTask;
        protected override Task ExecuteAsync(CancellationToken token) => Task.CompletedTask;
        protected override void PresentCore(WMWorkspaceState state) { }
    }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
