using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Reflection;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Rendering;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeGpuPreviewTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-native-gpu", Guid.NewGuid().ToString("N"));
    private static WMColorPreviewCapability Supported => new(true, PipelineVersion: WMColorPipelineVersion.Current, Validated: true, Backend: WMInteractivePreviewBackend.NativeOpenGl);

    [Fact]
    public async Task GpuDrafts_ReuseTheCanonicalBaseAndStaticProcessor_AndCommitAndExportsKeepCpuPixels()
    {
        var photo = Photo(); await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"));
        Assert.True(host.ColorEngine.Capability.IsAvailable, host.ColorEngine.Capability.Error);
        await host.CreateAsync(); await host.Controller.ImportMediaAsync([new WMPhotoImportSource("source.png", _ => Task.FromResult<Stream>(File.OpenRead(photo)))]);
        await host.Controller.SetModeAsync(WMWorkspaceMode.ColorGrade); await host.Controller.SetColorPreviewCapabilityAsync(Supported);
        var before = host.Metrics.Snapshot(); var oldUrl = host.Controller.State.PreviewUrl; var oldHistory = host.Controller.State.History.Count;
        var baseUrls = new HashSet<string?>(); WMColorRecipe? latest = null;
        for (var i = 0; i < 40; i++)
        {
            latest = new() { Grade = new() { Exposure = i / 40f, Contrast = 12 } };
            await host.Controller.UpdateColorDraftAsync(latest);
            await Until(() => host.Controller.State.PreviewPresentation.ColorProgram is not null);
            baseUrls.Add(host.Controller.State.PreviewPresentation.BaseUrl);
        }
        var gpu = host.Controller.State.PreviewPresentation; Assert.Equal(WMInteractivePreviewBackend.NativeOpenGl, gpu.Backend);
        Assert.Single(baseUrls); Assert.Equal(oldUrl, host.Controller.State.PreviewUrl); Assert.Equal(oldHistory, host.Controller.State.History.Count);
        Assert.False(gpu.IsSettled); Assert.Equal(.975f, host.Controller.State.ColorGradeTool.Draft.Grade.Exposure);
        var draft = host.Metrics.Snapshot(); foreach (var stage in Stages) Assert.Equal(before.Calls.GetValueOrDefault(stage), draft.Calls.GetValueOrDefault(stage));
        Assert.Equal(1, draft.Calls.GetValueOrDefault(WMWorkspaceMetricStage.ProcessorCompile));
        Assert.Equal(40, draft.Calls.GetValueOrDefault(WMWorkspaceMetricStage.DynamicUpdate));
        await host.Controller.CommitColorDraftAsync(WMApplyScope.Current); Assert.Equal(oldHistory + 1, host.Controller.State.History.Count);
        Assert.False(host.Controller.State.HasTransientEdits); Assert.True(host.Controller.State.PreviewPresentation.IsSettled);
        var settled = host.Metrics.Snapshot(); foreach (var stage in Stages) Assert.Equal(1, settled.Calls.GetValueOrDefault(stage) - draft.Calls.GetValueOrDefault(stage));
        using var source = SKBitmap.Decode(photo); using var srgb = WMImageBitmap.NormalizeToSrgb(source); using var expected = ColorGradeApplier.Apply(srgb, latest!);
        Assert.True(host.Surfaces.TryGet(host.Controller.State.PreviewUrl!, out var bytes)); using var actual = SKBitmap.Decode(bytes.ToArray());
        Assert.Equal(expected.GetPixel(80, 40), actual.GetPixel(80, 40));
        var request = new WMExportRequest([host.Controller.State.CurrentMediaId!], WMExportFormat.Jpeg8, null, 100, WMExportDestinationKind.SystemPicker) { DestinationDirectory = Path.Combine(root, "exports") };
        Assert.True((await host.Controller.ExportAsync(request)).IsSuccess); var exported = host.Metrics.Snapshot();
        foreach (var stage in Stages) Assert.Equal(1, exported.Calls.GetValueOrDefault(stage) - settled.Calls.GetValueOrDefault(stage));
        Assert.True((await host.Controller.ExportAsync(request)).IsSuccess);
        foreach (var stage in Stages) Assert.Equal(exported.Calls.GetValueOrDefault(stage), host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
        var logs = await host.Traces.ReadLatestLogsAsync();
        Assert.Contains(logs, log => log.EventName == "workspace-color-preview-backend" && log.Properties?.GetValueOrDefault("backend") == "NativeOpenGl");
    }

    [Fact]
    public async Task LostContext_FallsBackToLatestCpuDraft_AndRestoredContextRecompilesThatDraftWithoutHistory()
    {
        var photo = Photo(); await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions")); await host.CreateAsync();
        await host.Controller.ImportMediaAsync([new WMPhotoImportSource("source.png", _ => Task.FromResult<Stream>(File.OpenRead(photo)))]);
        await host.Controller.SetModeAsync(WMWorkspaceMode.ColorGrade); await host.Controller.SetColorPreviewCapabilityAsync(Supported);
        await host.Controller.UpdateColorDraftAsync(new() { Grade = new() { Exposure = 1.2f } });
        await Until(() => host.Controller.State.PreviewPresentation.ColorProgram is not null);
        var initial = host.Controller.State.PreviewPresentation.ColorProgram!.ProgramFingerprint; var history = host.Controller.State.History.Count;
        await host.Controller.SetColorPreviewCapabilityAsync(Supported with { Supported = false, Reason = "context-lost" });
        Assert.Equal(WMInteractivePreviewBackend.CpuSkia, host.Controller.State.PreviewPresentation.Backend); Assert.Null(host.Controller.State.PreviewPresentation.ColorProgram);
        var url = host.Controller.State.PreviewUrl;
        await host.Controller.UpdateColorDraftAsync(new() { Grade = new() { Exposure = -.75f } });
        await Until(() => host.Controller.State.PreviewUrl != url && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
        var cpu = host.Metrics.Snapshot();
        await host.Controller.SetColorPreviewCapabilityAsync(Supported);
        await Until(() => host.Controller.State.PreviewPresentation.ColorProgram is not null);
        Assert.Equal(WMInteractivePreviewBackend.NativeOpenGl, host.Controller.State.PreviewPresentation.Backend);
        Assert.NotEqual(initial, host.Controller.State.PreviewPresentation.ColorProgram!.ProgramFingerprint);
        Assert.Equal(-.75f, host.Controller.State.ColorGradeTool.Draft.Grade.Exposure); Assert.Equal(history, host.Controller.State.History.Count);
        foreach (var stage in Stages) Assert.Equal(cpu.Calls.GetValueOrDefault(stage), host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
    }

    [AvaloniaFact]
    public async Task ReopeningTheSameSession_ReappliesValidatedCapabilityEvenWhenLoadingUiUpdatesWereCoalesced()
    {
        var photo = Photo(); var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "workspaces")); window.Show();
        var host = (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        try
        {
            await Until(() => host.Controller.State.SessionId is not null && host.Controller.State.Activity != WMWorkspaceActivity.Loading);
            await host.Controller.ImportMediaAsync([new WMPhotoImportSource("source.png", _ => Task.FromResult<Stream>(File.OpenRead(photo)))]);
            var viewport = Assert.Single(window.GetVisualDescendants().OfType<NativeColorPreview>());
            // Supply the display client's validated capability; actual driver validation is a separate real-window gate.
            typeof(NativeColorPreview).GetProperty(nameof(NativeColorPreview.Capability))!.SetValue(viewport, Supported);
            await host.Controller.SetModeAsync(WMWorkspaceMode.ColorGrade); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            await host.Controller.UpdateColorDraftAsync(new() { Grade = new() { Exposure = .25f } });
            await Until(() => host.Controller.State.PreviewPresentation.ColorProgram is not null);
            await host.Controller.CommitColorDraftAsync(WMApplyScope.Current); Dispatcher.UIThread.RunJobs();
            var generation = host.Controller.State.SessionGeneration; var id = host.Controller.State.SessionId!;
            // Keep the UI thread occupied so its queued Loading refresh cannot run before the final state.
            Assert.True(host.OpenAsync(id).GetAwaiter().GetResult());
            Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            Assert.Equal(id, host.Controller.State.SessionId); Assert.True(host.Controller.State.SessionGeneration > generation);
            await host.Controller.UpdateColorDraftAsync(new() { Grade = new() { Exposure = 1.25f } });
            await Until(() => host.Controller.State.PreviewPresentation.ColorProgram is not null);
            Assert.Equal(WMInteractivePreviewBackend.NativeOpenGl, host.Controller.State.PreviewPresentation.Backend);
        }
        finally
        {
            window.Close(); await Until(() => !window.IsVisible);
        }
    }

    [AvaloniaFact]
    public void SourceCapture_UsesAlreadyDecodedPixelsAndPreservesOrientationColorAndUnpremultipliedAlpha()
    {
        using var source = new SKBitmap(new SKImageInfo(2, 2, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        source.SetPixel(0, 0, new SKColor(240, 40, 80, 128)); source.SetPixel(1, 0, SKColors.Blue); source.SetPixel(0, 1, SKColors.Lime); source.SetPixel(1, 1, SKColors.White);
        using var image = SKImage.FromBitmap(source); using var data = image.Encode(SKEncodedImageFormat.Png, 100); using var stream = new MemoryStream(data.ToArray());
        using var bitmap = new Bitmap(stream); var capture = NativeColorSource.Capture("preview", bitmap);
        Assert.Equal((2, 2), (capture.Width, capture.Height)); Assert.Equal("preview", capture.Key);
        Assert.InRange(capture.Rgba[0], 239, 241); Assert.InRange(capture.Rgba[1], 39, 41); Assert.InRange(capture.Rgba[2], 79, 81); Assert.Equal(128, capture.Rgba[3]);
        Assert.Equal(new byte[] { 0, 0, 255, 255, 0, 255, 0, 255, 255, 255, 255, 255 }, capture.Rgba.Skip(4).ToArray());
    }

    [Fact]
    public async Task SupersededLookAnalysis_DoesNotPoisonTheNewerDraftSharingItsCacheKey()
    {
        var analysis = new CancelledAnalysis(); var mapper = new Mapper(); var engine = new WMOcioColorEngine();
        using var compiler = new WMColorPipelineCompiler(mapper, analysis, engine);
        var target = new WMImageArtifact { Id = "target", ContentHash = "target", FilePath = "offline.png" };
        var recipe = new WMColorRecipe { ReferenceProfile = new() { SourceHash = "reference" }, ReferenceMapping = new() { Enabled = true, IsConfigured = true, Strength = 1 } };
        using var cancellation = new CancellationTokenSource(); var first = compiler.CompileAsync(target, recipe, cancellation.Token);
        await analysis.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var next = compiler.CompileAsync(target, recipe, CancellationToken.None); cancellation.Cancel(); analysis.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        var result = await next.WaitAsync(TimeSpan.FromSeconds(10)); Assert.NotEmpty(result.ProgramFingerprint); Assert.Equal(2, analysis.Count); Assert.Equal(1, mapper.Count);
        await compiler.CompileAsync(target, recipe, CancellationToken.None); Assert.Equal(2, analysis.Count); Assert.Equal(1, mapper.Count);
    }

    private string Photo()
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, "source.png"); using var bitmap = new SKBitmap(160, 80); bitmap.Erase(new SKColor(60, 90, 130));
        using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, data.ToArray()); return path;
    }
    private static readonly WMWorkspaceMetricStage[] Stages = [WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode];
    private static async Task Until(Func<bool> condition) { var end = DateTime.UtcNow.AddSeconds(10); while (!condition() && DateTime.UtcNow < end) await Task.Delay(10); Assert.True(condition()); }
    public void Dispose()
    {
        var absolute = Path.GetFullPath(root); Assert.StartsWith(Path.GetFullPath(Path.Combine(Path.GetTempPath(), "watermark-native-gpu")) + Path.DirectorySeparatorChar, absolute, StringComparison.OrdinalIgnoreCase);
        if (Directory.Exists(absolute)) Directory.Delete(absolute, true);
    }
    private sealed class CancelledAnalysis : IWMColorAnalysisService
    {
        public int Count; public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously), Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public WMColorReferenceProfile Analyze(string imagePath, CancellationToken token = default)
        {
            if (Interlocked.Increment(ref Count) == 1) { Started.TrySetResult(); Release.Task.GetAwaiter().GetResult(); token.ThrowIfCancellationRequested(); }
            return new() { SourceHash = "target" };
        }
        public WMColorReferenceProfile Analyze(SKBitmap bitmap, string? sourceHash = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
    private sealed class Mapper : IWMColorLookMapper
    {
        public int Count;
        public WMGeneratedColorLook Map(WMColorLookMappingRequest request, CancellationToken cancellationToken = default)
        { Count++; return new(new(), null!, "offline-look"); }
    }
}
