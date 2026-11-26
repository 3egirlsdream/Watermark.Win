using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Xunit.Abstractions;

namespace Watermark.Avalonia.Tests;

public sealed class NativeMultiFrameTests(ITestOutputHelper output) : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-native-stacks", Guid.NewGuid().ToString("N"));

    [AvaloniaFact]
    public void Inspector_ClonesRolesAndAdvancedSettings_AndKeepsActionsExplicit()
    {
        var source = new WMMultiFrameDraft(WMStackMode.StarTrail,
            new Dictionary<string, WMFrameRole?> { ["one"] = WMFrameRole.Light, ["two"] = WMFrameRole.Light }, false, true, false);
        var state = new WMWorkspaceState { Media = [Media("one", "first.png"), Media("two", "second.png")],
            MultiFrameTool = new(source, new(WMImagingFeature.StarTrail, true, true, true, long.MaxValue, long.MaxValue, null), false) };
        var controls = new MultiFrameControls(); var changes = new List<WMMultiFrameDraft>(); controls.DraftChanged += changes.Add;
        var previews = 0; var applies = 0; controls.PreviewRequested += () => previews++; controls.ApplyRequested += () => applies++;
        controls.Present(state);
        var window = new Window { Width = 320, Height = 1000, Content = controls }; window.Show();
        try
        {
            Button Button(string name) => Assert.Single(controls.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == name);
            MenuItem Menu(string name) => Assert.Single(controls.GetVisualDescendants().OfType<Control>().Prepend(controls).Where(c=>c.ContextMenu is not null).SelectMany(c=>c.ContextMenu!.Items.OfType<MenuItem>()),m=>AutomationProperties.GetName(m)==name);
            void Click(string name) { var button=controls.GetVisualDescendants().OfType<Button>().SingleOrDefault(b=>AutomationProperties.GetName(b)==name);if(button is not null)button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));else Menu(name).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); }
            Assert.Empty(changes); Assert.True(Button("应用合成").IsEnabled);
            Click("second.png Dark"); Assert.Equal(WMFrameRole.Dark, changes[^1].Roles["two"]); Assert.Equal(WMFrameRole.Light, source.Roles["two"]);
            Click("first.png 参考"); Assert.Equal("one", changes[^1].Advanced!.ReferenceMediaId);
            Click("second.png 排除"); Assert.Null(changes[^1].Roles["two"]);
            Click("银河堆栈"); Assert.True(changes[^1].NormalizeExposure); Assert.True(changes[^1].AutoCrop); Assert.Equal(WMAlignmentMode.Stars, changes[^1].Advanced!.Alignment);
            Click("高级设置"); window.UpdateLayout();
            var low = Assert.Single(controls.GetVisualDescendants().OfType<NumericUpDown>(), n => AutomationProperties.GetName(n) == "Sigma Low"); low.Value = 2.4m;
            Assert.Equal(2.4, changes[^1].Advanced!.SigmaLow); Assert.Equal(3, source.Advanced?.SigmaLow ?? 3);
            var reduction = Assert.Single(controls.GetVisualDescendants().OfType<ComboBox>(), c => AutomationProperties.GetName(c) == "多帧合成算法"); reduction.SelectedIndex = (int)WMReductionMode.Lighten;
            Assert.False(changes[^1].Advanced!.AutomaticReduction); Assert.Equal(WMReductionMode.Lighten, changes[^1].Advanced!.Reduction);
            Assert.Equal(0, previews); Assert.Equal(0, applies);
            controls.Present(state); Click("预览合成"); Click("应用合成"); Assert.Equal(1, previews); Assert.Equal(1, applies);
            controls.Present(state with { MultiFrameTool = state.MultiFrameTool with { IsBusy = true } });
            Assert.False(Button("应用合成").IsEnabled); Assert.False(Menu("保存素材角色与参数").IsEnabled); Assert.True(Menu("取消合成").IsEnabled);
        }
        finally { window.Close(); }
    }

    [Fact]
    public async Task StarTrail_PreviewCacheAndFullResolutionMaster_PreserveConfigurationHistoryAndExport()
    {
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"));
        if (!Available(host, WMImagingFeature.StarTrail)) return;
        var session = await host.CreateAsync();
        await host.Controller.ImportMediaAsync([Source(Photo("red.png", new(180, 30, 20))), Source(Photo("blue.png", new(20, 50, 200))),
            Source(Photo("dark.png", SKColors.Black)), Source(Photo("exclude.png", SKColors.Lime))]);
        await host.Controller.SetModeAsync(WMWorkspaceMode.MultiFrame);
        var ids = host.Controller.State.Media.Select(item => item.Id).ToArray();
        var draft = host.Controller.State.MultiFrameTool.Draft with
        {
            Roles = new Dictionary<string, WMFrameRole?> { [ids[0]] = WMFrameRole.Light, [ids[1]] = WMFrameRole.Light, [ids[2]] = WMFrameRole.Dark, [ids[3]] = null },
            RepairHotPixels = false,
            Advanced = WMMultiFrameAdvancedDraft.CreateDefault(WMStackMode.StarTrail) with { ReferenceMediaId = ids[1] }
        };
        await host.Controller.UpdateMultiFrameDraftAsync(draft);
        var history = host.Controller.State.History.Count; var before = host.Metrics.Snapshot();
        await host.Controller.PreviewMultiFrameAsync();
        Assert.Equal(history, host.Controller.State.History.Count); Assert.True(host.Controller.State.HasTransientEdits);
        Assert.True(host.Surfaces.TryGet(host.Controller.State.PreviewUrl!, out var preview));
        using (var bitmap = SKBitmap.Decode(preview.ToArray()))
        { var color = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2); Assert.InRange(color.Red, 178, 182); Assert.InRange(color.Green, 48, 52); Assert.InRange(color.Blue, 198, 202); }
        var previewRoot = Path.Combine(host.Sessions.GetSessionDirectory(session), "preview", "multi-frame");
        var cacheFiles = Directory.GetFiles(previewRoot, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.GetLastWriteTimeUtc);
        Assert.NotEmpty(cacheFiles);
        var url = host.Controller.State.PreviewUrl;
        var published = Count(host.Metrics.Snapshot(), WMWorkspaceMetricStage.BlobCreate);
        await host.Controller.PreviewMultiFrameAsync();
        Assert.Equal(url, host.Controller.State.PreviewUrl);
        Assert.Equal(published, Count(host.Metrics.Snapshot(), WMWorkspaceMetricStage.BlobCreate));
        foreach (var pair in cacheFiles) Assert.Equal(pair.Value, File.GetLastWriteTimeUtc(pair.Key));
        Assert.Equal(cacheFiles.Count, Directory.GetFiles(previewRoot, "*", SearchOption.AllDirectories).Length);
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
            Assert.Equal(Count(before, stage), Count(host.Metrics.Snapshot(), stage));
        await host.Controller.CommitMultiFrameDraftAsync(); await host.Controller.ExecuteMultiFrameAsync();
        var state = host.Controller.State; Assert.False(state.HasTransientEdits); Assert.Equal(history + 1, state.History.Count);
        var artifact = state.Media.Single(item => item.Id == ids[0]).Artifact;
        Assert.NotNull(artifact.HighPrecision); Assert.True(File.Exists(artifact.HighPrecision.FilePath));
        var manifest = JsonSerializer.Deserialize<WMMultiFrameManifest>(await File.ReadAllTextAsync(artifact.ProcessingManifestPath!))!;
        Assert.Equal(3, manifest.Frames.Count); Assert.Single(manifest.Frames, frame => frame.Role == WMFrameRole.Dark);
        Assert.Equal(state.Media.Single(item => item.Id == ids[1]).Artifact.Id, manifest.ReferenceArtifactId);
        Assert.True(manifest.StageDurationsMs["Decode"] > 0); Assert.True(manifest.StageDurationsMs["Stack"] > 0);
        output.WriteLine(JsonSerializer.Serialize(manifest.StageDurationsMs));
        var exportBefore = host.Metrics.Snapshot();
        var request = new WMExportRequest([ids[0]], WMExportFormat.Png16, null, 100, WMExportDestinationKind.SystemPicker) { DestinationDirectory = Path.Combine(root, "export") };
        var exported = await host.Controller.ExportAsync(request); Assert.True(exported.IsSuccess);
        var bytes = await File.ReadAllBytesAsync(Assert.Single(exported.Items).DestinationHandle!); Assert.Equal(16, bytes[24]);
        using (var bitmap = SKBitmap.Decode(bytes))
        { Assert.Equal(420, bitmap.Width); Assert.Equal(280, bitmap.Height); Assert.InRange(bitmap.GetPixel(210, 140).Red, 178, 182); }
        var after = host.Metrics.Snapshot();
        Assert.Equal(Count(exportBefore, WMWorkspaceMetricStage.Decode), Count(after, WMWorkspaceMetricStage.Decode));
        Assert.Equal(Count(exportBefore, WMWorkspaceMetricStage.Replay), Count(after, WMWorkspaceMetricStage.Replay));
        Assert.Equal(1, Count(after, WMWorkspaceMetricStage.Encode) - Count(exportBefore, WMWorkspaceMetricStage.Encode));
        Assert.True((await host.Controller.ExportAsync(request)).IsSuccess);
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
            Assert.Equal(Count(after, stage), Count(host.Metrics.Snapshot(), stage));
        await host.Controller.UndoAsync(); Assert.Null(host.Controller.State.Media.Single(item => item.Id == ids[0]).Artifact.HighPrecision);
        await host.Controller.RedoAsync(); Assert.Equal(artifact.Id, host.Controller.State.Media.Single(item => item.Id == ids[0]).Artifact.Id);
        await host.CreateAsync(); Assert.True(await host.OpenAsync(session));
        Assert.Equal(artifact.Id, host.Controller.State.Media.Single(item => item.Id == ids[0]).Artifact.Id);
        Assert.Equal(WMFrameRole.Dark, host.Controller.State.MultiFrameTool.Draft.Roles[ids[2]]); Assert.Null(host.Controller.State.MultiFrameTool.Draft.Roles[ids[3]]);
        Assert.Equal(ids[1], host.Controller.State.MultiFrameTool.Draft.Advanced!.ReferenceMediaId);
    }

    [Fact]
    public async Task StaticSky_UsesNativeStarAlignmentAndFullResolutionWarping()
    {
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"));
        if (!Available(host, WMImagingFeature.MultiFrame)) return;
        await host.CreateAsync();
        await host.Controller.ImportMediaAsync([Source(StarField("one.png", 0, 0)), Source(StarField("two.png", -3, 2)), Source(StarField("three.png", 2, -2))]);
        await host.Controller.SetModeAsync(WMWorkspaceMode.MultiFrame);
        var draft = host.Controller.State.MultiFrameTool.Draft with { Mode = WMStackMode.StaticSky, NormalizeExposure = true, RepairHotPixels = false, AutoCrop = true,
            Advanced = WMMultiFrameAdvancedDraft.CreateDefault(WMStackMode.StaticSky) with { ReferenceMediaId = host.Controller.State.Media[0].Id } };
        await host.Controller.UpdateMultiFrameDraftAsync(draft); await host.Controller.CommitMultiFrameDraftAsync();
        await host.Controller.PreviewMultiFrameAsync(); Assert.Equal(WMWorkspaceActivity.PreviewReady, host.Controller.State.Activity);
        await host.Controller.ExecuteMultiFrameAsync(); Assert.Null(host.Controller.State.ErrorMessage);
        var artifact = host.Controller.State.CurrentMedia!.Artifact;
        Assert.NotNull(artifact.HighPrecision);
        var manifest = JsonSerializer.Deserialize<WMMultiFrameManifest>(await File.ReadAllTextAsync(artifact.ProcessingManifestPath!))!;
        Assert.Equal(WMAlignmentMode.Stars, manifest.Settings.Alignment); Assert.Equal(WMReductionMode.WinsorizedMean, manifest.Settings.Reduction);
        Assert.Equal(3, manifest.Frames.Count); Assert.All(manifest.Frames, frame => Assert.False(frame.Rejected, frame.RejectionReason));
        var translated = manifest.Frames[1].Transform;
        Assert.InRange(translated.Tx, 2.6, 3.4); Assert.InRange(translated.Ty, -2.4, -1.6);
        Assert.NotNull(manifest.OutputCrop); Assert.InRange(artifact.Width, 400, 419); Assert.InRange(artifact.Height, 260, 279);
        output.WriteLine(JsonSerializer.Serialize(manifest.StageDurationsMs));
    }

    [Fact]
    public async Task CancelPreview_CancelsEngineAndRejectsLateProgressWithoutPublishing()
    {
        var engine = new BlockingEngine();
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"), imageStackEngine: engine);
        if (!Available(host, WMImagingFeature.StarTrail)) return;
        await host.CreateAsync(); await host.Controller.ImportMediaAsync([Source(Photo("one.png", SKColors.Red)), Source(Photo("two.png", SKColors.Blue))]);
        await host.Controller.SetModeAsync(WMWorkspaceMode.MultiFrame);
        var before = host.Controller.State;
        var preview = host.Controller.PreviewMultiFrameAsync(); await engine.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await host.Controller.CancelActiveJobAsync(); await preview.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(engine.Canceled); Assert.False(host.Controller.State.MultiFrameTool.IsBusy);
        Assert.Equal(before.PreviewUrl, host.Controller.State.PreviewUrl); Assert.Equal(before.History.Count, host.Controller.State.History.Count);
        Assert.Equal(WMWorkspaceActivity.Idle, host.Controller.State.Activity); Assert.Equal("已取消", host.Controller.State.Message);
    }

    [Fact]
    public async Task CancelingPreviewToken_ReleasesTheBusyStateWithoutChangingThePublishedFrame()
    {
        var engine = new BlockingEngine();
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "token-sessions"), imageStackEngine: engine);
        if (!Available(host, WMImagingFeature.StarTrail)) return;
        await host.CreateAsync();
        await host.Controller.ImportMediaAsync([Source(Photo("one.png", SKColors.Red)), Source(Photo("two.png", SKColors.Blue))]);
        await host.Controller.SetModeAsync(WMWorkspaceMode.MultiFrame);
        var before = host.Controller.State;
        using var token = new CancellationTokenSource();
        var preview = host.Controller.PreviewMultiFrameAsync(token.Token);
        await engine.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(host.Controller.State.CanCancel);
        token.Cancel();
        await preview.WaitAsync(TimeSpan.FromSeconds(10));
        var settled = host.Controller.State;
        Assert.False(settled.MultiFrameTool.IsBusy);
        Assert.False(settled.CanCancel);
        Assert.Equal("多帧预览已取消", settled.Message);
        Assert.Equal(before.PreviewUrl, settled.PreviewUrl);
        Assert.Equal(before.HistoryCursor, settled.HistoryCursor);
    }

    [Fact]
    public async Task ReplacingSession_WaitsForAnInFlightMultiFramePreviewToReleaseItsSources()
    {
        var engine = new BlockingEngine(holdAfterCancellation: true);
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "switch-sessions"), imageStackEngine: engine);
        if (!Available(host, WMImagingFeature.StarTrail)) return;
        var oldId = await host.CreateAsync();
        await host.Controller.ImportMediaAsync([Source(Photo("one.png", SKColors.Red)), Source(Photo("two.png", SKColors.Blue))]);
        await host.Controller.SetModeAsync(WMWorkspaceMode.MultiFrame);
        var preview = host.Controller.PreviewMultiFrameAsync();
        await engine.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Task<string>? replacement = null;
        try
        {
            replacement = host.CreateAsync();
            await engine.CancellationSeen.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(replacement.IsCompleted);
            engine.Release.SetResult();
            var currentId = await replacement.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.NotEqual(oldId, currentId);
            Assert.Equal(currentId, host.Controller.State.SessionId);
            Assert.Null(host.Controller.State.PreviewUrl);
            Assert.Empty(host.Controller.State.History);
        }
        finally
        {
            engine.Release.TrySetResult();
            await preview.WaitAsync(TimeSpan.FromSeconds(10));
            if (replacement is not null) await replacement.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task CancelAfterStackPublication_StillPersistsTheCompletedMasterAndHistory()
    {
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "published-stack"));
        if (!Available(host, WMImagingFeature.StarTrail)) return;
        var sessionId = await host.CreateAsync();
        var controller = host.Controller;
        await controller.ImportMediaAsync([Source(Photo("published-red.png", SKColors.Red)), Source(Photo("published-blue.png", SKColors.Blue))]);
        await controller.SetModeAsync(WMWorkspaceMode.MultiFrame);
        var initial = controller.State;
        using var cancellation = new CancellationTokenSource();
        void CancelWhenPublished(WMWorkspaceState state)
        {
            if (state.ActiveJob.Kind == WMWorkspaceJobKind.MultiFrame && state.ActiveJob.Status == WMWorkspaceJobStatus.Completed)
                cancellation.Cancel();
        }
        controller.Changed += CancelWhenPublished;
        try { await controller.ExecuteMultiFrameAsync(cancellation.Token); }
        finally { controller.Changed -= CancelWhenPublished; }

        Assert.True(cancellation.IsCancellationRequested);
        var master = controller.State.CurrentMedia!.Artifact;
        Assert.NotEqual(initial.CurrentMedia!.Artifact.Id, master.Id);
        Assert.NotNull(master.HighPrecision);
        Assert.True(File.Exists(master.HighPrecision!.FilePath));
        await host.CreateAsync();
        Assert.True(await host.OpenAsync(sessionId));
        Assert.Equal(initial.HistoryCursor + 1, controller.State.HistoryCursor);
        Assert.Equal(master.Id, controller.State.CurrentMedia!.Artifact.Id);
        Assert.Equal(master.HighPrecision.FilePath, controller.State.CurrentMedia.Artifact.HighPrecision!.FilePath);
        var reopened = await host.Sessions.OpenAsync(sessionId);
        var checkpoint = Assert.IsType<WMWorkspaceJobCheckpoint>(reopened.Session!.ActiveJobCheckpoint);
        Assert.Equal(WMWorkspaceJobStatus.Completed, checkpoint.Status);
        Assert.Equal(new[] { master.Id }, checkpoint.StableArtifactIds);
    }

    [AvaloniaFact]
    public async Task LateToolbarCancel_LeavesTheCompletedStackAndItsPreviewDisplayed()
    {
        var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "late-toolbar-cancel"));
        window.Show();
        var field = typeof(PhotoWorkspaceWindow).GetField("host", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var host = (WMNativeWorkspaceHost)field.GetValue(window)!;
        try
        {
            if (!Available(host, WMImagingFeature.StarTrail)) return;
            var controller = host.Controller;
            await Until(() => controller.State.SessionId is not null && controller.State.Activity != WMWorkspaceActivity.Loading);
            await controller.ImportMediaAsync([Source(Photo("toolbar-red.png", SKColors.Red)), Source(Photo("toolbar-blue.png", SKColors.Blue))]);
            await controller.SetModeAsync(WMWorkspaceMode.MultiFrame);
            await controller.ExecuteMultiFrameAsync();
            var completed = controller.State;
            Assert.Equal(WMWorkspaceJobStatus.Completed, completed.ActiveJob.Status);
            Assert.False(completed.CanCancel);
            Assert.NotNull(completed.PreviewUrl);

            var cancel = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "取消任务");
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(completed.ActiveJob, controller.State.ActiveJob);
            Assert.Equal(completed.PreviewUrl, controller.State.PreviewUrl);
            Assert.Equal(completed.CurrentMedia!.Artifact.Id, controller.State.CurrentMedia!.Artifact.Id);
            Assert.Equal(completed.HistoryCursor, controller.State.HistoryCursor);
        }
        finally
        {
            window.Close();
            await Until(() => !window.IsVisible);
        }

        static async Task Until(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.True(condition());
        }
    }

    private bool Available(WMNativeWorkspaceHost host, WMImagingFeature feature)
    {
        var capability = host.Capabilities.Probe(feature); output.WriteLine($"{feature}: {capability.IsAvailable} {capability.UnavailableReason}");
        if (OperatingSystem.IsWindows()) Assert.True(capability.IsAvailable, capability.UnavailableReason);
        if (!capability.IsAvailable) Assert.False(string.IsNullOrWhiteSpace(capability.UnavailableReason));
        return capability.IsAvailable;
    }
    private string Photo(string name, SKColor color)
    { Directory.CreateDirectory(root); var path = Path.Combine(root, name); using var bitmap = new SKBitmap(420, 280); bitmap.Erase(color); Write(bitmap, path); return path; }
    private string StarField(string name, int tx, int ty)
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, name); using var bitmap = new SKBitmap(420, 280); bitmap.Erase(new SKColor(20, 20, 20));
        (double X, double Y)[] stars = [(31.4,28.7),(74.8,45.3),(119.1,33.9),(166.5,61.2),(213.6,39.5),(267.2,70.8),(321.7,44.1),(378.3,83.4),(52.6,104.7),(101.2,127.3),(151.8,98.4),(198.4,139.8),(246.9,112.2),(296.3,146.7),(352.1,119.6),(40.5,190.1),(87.9,164.6),(139.3,211.8),(188.7,181.5),(235.1,224.4),(284.8,194.2),(337.6,231.3),(385.2,177.9),(112.4,252.1),(259.5,257.2)];
        foreach (var (x, y) in stars)
        for (var iy = (int)y - 4; iy <= (int)y + 4; iy++) for (var ix = (int)x - 4; ix <= (int)x + 4; ix++)
        { var value = (byte)Math.Clamp(20 + 210 * Math.Exp(-((ix - x) * (ix - x) + (iy - y) * (iy - y)) / 1.5), 0, 255); bitmap.SetPixel(ix + tx, iy + ty, new(value, value, value)); }
        Write(bitmap, path); return path;
    }
    private static void Write(SKBitmap bitmap, string path) { using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, data.ToArray()); }
    private static IWMPhotoImportSource Source(string path) => new WMPhotoImportSource(Path.GetFileName(path), _ => Task.FromResult<Stream>(File.OpenRead(path)));
    private static WMWorkspaceMedia Media(string id, string name) => new() { Id = id, DisplayName = name, OriginalReference = name, Artifact = new() { Id = id, FilePath = name } };
    private static int Count(WMWorkspaceMetricSnapshot snapshot, WMWorkspaceMetricStage stage) => snapshot.Calls.GetValueOrDefault(stage);
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
    private sealed class BlockingEngine(bool holdAfterCancellation = false) : IWMImageStackEngine
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CancellationSeen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Canceled { get; private set; }
        public async Task<WMOperationResult> ExecuteAsync(WMOperationRequest request, WMMultiFrameStackSettings settings, CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, cancellationToken); throw new InvalidOperationException("Preview was not canceled"); }
            catch (OperationCanceledException)
            {
                Canceled = true;
                CancellationSeen.TrySetResult();
                if (holdAfterCancellation) await Release.Task;
                request.Progress?.Report(new(1, 1, "不应显示的过期进度", WMOperationStage.Completed));
                throw;
            }
        }
    }
}
