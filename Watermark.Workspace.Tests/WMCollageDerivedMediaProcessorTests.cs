using SkiaSharp;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMCollageDerivedMediaProcessorTests : IDisposable
{
    private readonly string root = Path.Combine(
        Path.GetTempPath(), "watermark-collage-tests", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(1, 4, 3)]
    [InlineData(6, 3, 4)]
    public async Task RawMaster_UsesFullResolutionLinearTilesOnceAndPreservesOrientation(int orientation, int width, int height)
    {
        Directory.CreateDirectory(root);
        var raw = Path.Combine(root, "camera.dng"); await File.WriteAllBytesAsync(raw, [0, 1, 2]);
        var master = Path.Combine(root, "camera.wm16");
        using (var writer = new WM16FileWriter(master, 4, 3, 4, 128, orientation: orientation))
        {
            var samples = new ushort[4 * 3 * 4];
            for (var index = 0; index < samples.Length; index += 4)
            { samples[index] = ushort.MaxValue; samples[index + 3] = ushort.MaxValue; }
            writer.WriteTile(new WMLinearTile(0, 3, 4, 4, samples)); writer.Complete();
        }
        var blue = CreateImage("blue.png", 2, 2, SKColors.Blue);
        var metrics = new WMWorkspacePerformanceCounters(); var processor = CreateProcessor(metrics);
        var inputs = new[] { Artifact("raw", raw) with { HighPrecision = new WMHighPrecisionArtifact { FilePath = master, Width = 4, Height = 3, Channels = 4 } }, Artifact("blue", blue) };
        var request = Request(WMCollageDirection.Horizontal);
        var result = await processor.ExecuteAsync(request, inputs, root);
        using var bitmap = SKBitmap.Decode(result.Artifact.FilePath);
        Assert.Equal(width + 2, bitmap.Width); Assert.Equal(height, bitmap.Height);
        Assert.InRange(bitmap.GetPixel(1, 1).Red, 254, 255);
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(width + 1, 1)); Assert.Equal(SKColors.White, bitmap.GetPixel(width + 1, height - 1));
        Assert.Equal(2, metrics.Snapshot().Calls[WMWorkspaceMetricStage.Decode]); Assert.Equal(1, metrics.Snapshot().Calls[WMWorkspaceMetricStage.Encode]);
        var snapshot = metrics.Snapshot();
        Assert.Equal(result.Artifact.FilePath, (await processor.ExecuteAsync(request, inputs, root)).Artifact.FilePath);
        Assert.Equal(snapshot.Calls, metrics.Snapshot().Calls); Assert.Equal(new byte[] { 0, 1, 2 }, await File.ReadAllBytesAsync(raw));
    }

    [Fact]
    public async Task HorizontalCollage_DecodesEachSourceOnceAndEncodesOnce()
    {
        var red = CreateImage("red.png", 10, 20, SKColors.Red);
        var blue = CreateImage("blue.png", 30, 10, SKColors.Blue);
        var metrics = new WMWorkspacePerformanceCounters();
        var processor = CreateProcessor(metrics);
        var request = Request(WMCollageDirection.Horizontal);

        var result = await processor.ExecuteAsync(
            request,
            [Artifact("red", red), Artifact("blue", blue)],
            root);

        Assert.Equal(40, result.Artifact.Width);
        Assert.Equal(20, result.Artifact.Height);
        using var output = SKBitmap.Decode(result.Artifact.FilePath);
        Assert.Equal(SKColors.Red, output.GetPixel(5, 5));
        Assert.Equal(SKColors.Blue, output.GetPixel(20, 5));
        Assert.Equal(SKColors.White, output.GetPixel(20, 15));
        var snapshot = metrics.Snapshot();
        Assert.Equal(2, snapshot.Calls[WMWorkspaceMetricStage.Decode]);
        Assert.Equal(1, snapshot.Calls[WMWorkspaceMetricStage.Encode]);
    }

    [Fact]
    public async Task SameFingerprint_ReusesStableFileWithoutDecodeOrEncode()
    {
        var firstPath = CreateImage("first.png", 10, 20, SKColors.Red);
        var secondPath = CreateImage("second.png", 30, 10, SKColors.Blue);
        var metrics = new WMWorkspacePerformanceCounters();
        var processor = CreateProcessor(metrics);
        var inputs = new[] { Artifact("first", firstPath), Artifact("second", secondPath) };
        var request = Request(WMCollageDirection.Vertical);

        var first = await processor.ExecuteAsync(request, inputs, root);
        var before = metrics.Snapshot();
        var second = await processor.ExecuteAsync(request, inputs, root);
        var after = metrics.Snapshot();

        Assert.Equal(first.Artifact.FilePath, second.Artifact.FilePath);
        Assert.Equal(before.Calls[WMWorkspaceMetricStage.Decode], after.Calls[WMWorkspaceMetricStage.Decode]);
        Assert.Equal(before.Calls[WMWorkspaceMetricStage.Encode], after.Calls[WMWorkspaceMetricStage.Encode]);
    }

    [Fact]
    public async Task PosterApplication_MapsOnlyDeclaredPhotoSlotAndInvokesSharedRendererOnce()
    {
        var sourcePath = CreateImage("slot.png", 12, 8, SKColors.Green);
        var canvas = new WMCanvas
        {
            ID = "poster-template",
            Name = "poster",
            CanvasSizing = new WMCanvasSizing
            {
                Mode = WMCanvasSizingMode.Fixed,
                ReferenceWidth = 30,
                ReferenceHeight = 20
            }
        };
        var replaceable = new WMContainer { ID = "replaceable", Path = "placeholder.jpg" };
        var fixedLayer = new WMContainer { ID = "fixed", Path = "fixed.jpg" };
        canvas.Children.Add(replaceable);
        canvas.Children.Add(fixedLayer);
        var slot = WMPosterAssetSlots.Ensure(canvas, replaceable);
        slot.Purpose = WMPosterAssetPurpose.Photo;
        var renderer = new RecordingTemplateRenderer(CreatePngBytes(30, 20));
        var metrics = new WMWorkspacePerformanceCounters();
        var processor = new WMPosterApplicationProcessor(
            renderer, new WMArtifactCache(), new TestProfiles(), metrics);
        var artifact = Artifact("slot", sourcePath);
        var plan = WMPosterApplicationPlanner.FromTemplateFirst(canvas, [artifact.Id]);

        var results = await processor.ExecuteAsync(
            plan,
            new Dictionary<string, WMImageArtifact> { [artifact.Id] = artifact },
            root);

        var result = Assert.Single(results);
        Assert.Equal(1, renderer.RenderCalls);
        Assert.Equal(sourcePath, Assert.IsType<WMContainer>(renderer.RenderedCanvas!.Children[0]).Path);
        Assert.Equal("fixed.jpg", Assert.IsType<WMContainer>(renderer.RenderedCanvas.Children[1]).Path);
        Assert.Equal(30, result.Artifact.Width);
        Assert.Equal(20, result.Artifact.Height);
        var snapshot = metrics.Snapshot();
        Assert.Equal(1, snapshot.Calls[WMWorkspaceMetricStage.Replay]);
        Assert.Equal(1, snapshot.Calls[WMWorkspaceMetricStage.Encode]);
    }

    [Fact]
    public async Task PosterApplication_SameInstanceAndAssetsReuseRenderedArtifact()
    {
        var sourcePath = CreateImage("poster-cache.png", 12, 8, SKColors.Green);
        var canvas = new WMCanvas
        {
            ID = "poster-cache-template",
            Name = "poster cache",
            CanvasSizing = new WMCanvasSizing
            {
                Mode = WMCanvasSizingMode.Fixed,
                ReferenceWidth = 30,
                ReferenceHeight = 20
            }
        };
        var owner = new WMContainer { ID = "photo" };
        canvas.Children.Add(owner);
        WMPosterAssetSlots.Ensure(canvas, owner).Purpose = WMPosterAssetPurpose.Photo;
        var renderer = new RecordingTemplateRenderer(CreatePngBytes(30, 20));
        var metrics = new WMWorkspacePerformanceCounters();
        var processor = new WMPosterApplicationProcessor(
            renderer, new WMArtifactCache(), new TestProfiles(), metrics);
        var artifact = Artifact("photo", sourcePath);
        var plan = WMPosterApplicationPlanner.FromTemplateFirst(canvas, [artifact.Id]);
        var inputs = new Dictionary<string, WMImageArtifact> { [artifact.Id] = artifact };

        var first = Assert.Single(await processor.ExecuteAsync(plan, inputs, root));
        var before = metrics.Snapshot();
        var second = Assert.Single(await processor.ExecuteAsync(plan, inputs, root));
        var after = metrics.Snapshot();

        Assert.Equal(first.Artifact.FilePath, second.Artifact.FilePath);
        Assert.Equal(1, renderer.RenderCalls);
        Assert.Equal(
            before.Calls[WMWorkspaceMetricStage.Replay],
            after.Calls[WMWorkspaceMetricStage.Replay]);
        Assert.Equal(
            before.Calls[WMWorkspaceMetricStage.Encode],
            after.Calls[WMWorkspaceMetricStage.Encode]);
    }

    private WMCollageDerivedMediaProcessor CreateProcessor(IWMWorkspacePerformanceCounters metrics) =>
        new(new WMArtifactCache(), new TestProfiles(), metrics);

    [Fact]
    public async Task PosterApplication_SamePathReplacementRefreshesFixedDecorationAndKeepsPriorPixels()
    {
        var decoration = CreateImage("decoration.png", 24, 24, SKColors.Red);
        var timestamp = File.GetLastWriteTimeUtc(decoration);
        var canvas = FixedPoster();
        canvas.Children.Add(new WMLogo
        {
            ID = "decoration", Path = decoration,
            Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(0), Top = WMStyleLength.Percent(0),
                Width = WMStyleLength.Percent(100), Height = WMStyleLength.Percent(100) }
        });
        var metrics = new WMWorkspacePerformanceCounters();
        var processor = new WMPosterApplicationProcessor(new WMTemplateRenderer(new WatermarkHelper()),
            new WMArtifactCache(), new TestProfiles(), metrics);
        var plan = WMPosterApplicationPlanner.FromTemplateFirst(canvas, []);

        var original = Assert.Single(await processor.ExecuteAsync(plan, new Dictionary<string, WMImageArtifact>(), root));
        Assert.Equal(SKColors.Red, Center(original.Artifact));
        CreateImage("decoration.png", 24, 24, SKColors.Blue);
        File.SetLastWriteTimeUtc(decoration, timestamp);

        var updated = Assert.Single(await processor.ExecuteAsync(plan, new Dictionary<string, WMImageArtifact>(), root));
        var repeated = Assert.Single(await processor.ExecuteAsync(plan, new Dictionary<string, WMImageArtifact>(), root));
        Assert.NotEqual(original.Artifact.FilePath, updated.Artifact.FilePath);
        Assert.Equal(SKColors.Blue, Center(updated.Artifact));
        Assert.Equal(SKColors.Red, Center(original.Artifact));
        Assert.Equal(updated.Artifact.FilePath, repeated.Artifact.FilePath);
        Assert.Equal(2, metrics.Snapshot().Calls[WMWorkspaceMetricStage.Replay]);
        Assert.Equal(2, metrics.Snapshot().Calls[WMWorkspaceMetricStage.Encode]);
    }

    [Fact]
    public async Task PosterApplication_EquivalentStagedPhotosReusePixelsButChangedMetadataDoesNot()
    {
        var canvas = FixedPoster();
        var owner = new WMContainer { ID = "photo", Style = new() { Position = WMPosition.Absolute,
            Width = WMStyleLength.Percent(100), Height = WMStyleLength.Percent(100) } };
        canvas.Children.Add(owner);
        WMPosterAssetSlots.Ensure(canvas, owner).Purpose = WMPosterAssetPurpose.Photo;
        var path = CreateImage("picked.png", 24, 24, SKColors.Red);
        var restaged = Path.Combine(root, "restaged.png");
        File.Copy(path, restaged);
        File.SetLastWriteTimeUtc(restaged, File.GetLastWriteTimeUtc(path).AddSeconds(10));
        var first = Artifact("first", path) with { Exif = new Dictionary<string, string> { ["Model"] = "Example", ["Make"] = "Sample" } };
        var second = Artifact("second", restaged) with { Exif = new Dictionary<string, string> { ["Make"] = "Sample", ["Model"] = "Example" } };
        var renderer = new RecordingTemplateRenderer(CreatePngBytes(24, 24));
        var processor = new WMPosterApplicationProcessor(renderer, new WMArtifactCache(), new TestProfiles(), new WMWorkspacePerformanceCounters());

        var initial = await Render(first);
        Assert.Equal(initial, await Render(second));
        Assert.Equal(1, renderer.RenderCalls);
        var updated = second with { Exif = new Dictionary<string, string>(second.Exif) { ["Model"] = "Example 2" } };
        Assert.NotEqual(initial, await Render(updated));
        Assert.Equal(2, renderer.RenderCalls);

        async Task<string> Render(WMImageArtifact source)
        {
            var plan = WMPosterApplicationPlanner.FromTemplateFirst(canvas, [source.Id]);
            var rendered = Assert.Single(await processor.ExecuteAsync(plan, new Dictionary<string, WMImageArtifact> { [source.Id] = source }, root));
            return rendered.Artifact.FilePath;
        }
    }

    [Fact]
    public async Task PosterApplication_UsesExplicitDefaultPrimaryAndCanClearTheLegacyFallback()
    {
        var canvas = FixedPoster();
        canvas.ImageProperties.Show = true;
        WMPosterAssetSlots.EnsurePrimary(canvas);
        // An older or differently located library may still own this legacy path.
        var templateDirectory = Path.Combine(Global.AppPath.TemplatesFolder, canvas.ID);
        Directory.CreateDirectory(templateDirectory);
        try
        {
            File.Copy(CreateImage("legacy.png", 24, 24, SKColors.Lime), Path.Combine(templateDirectory, "default.jpg"));
            var primary = CreateImage("picked.png", 24, 24, SKColors.Red);
            var timestamp = File.GetLastWriteTimeUtc(primary);
            await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "workspaces"));
            await host.CreateAsync();
            var edit = WMWorkspaceTemplateEdit.FromCanvas(canvas, primary);

            var red = await Apply(edit);
            Assert.Equal(SKColors.Red, Center(red));
            CreateImage("picked.png", 24, 24, SKColors.Blue);
            File.SetLastWriteTimeUtc(primary, timestamp);
            var blue = await Apply(edit);
            Assert.Equal(SKColors.Blue, Center(blue));
            Assert.Equal(SKColors.Red, Center(red));
            Assert.Equal(SKColors.White, Center(await Apply(edit with { DefaultPrimaryPath = "" })));
            Assert.Equal(SKColors.Lime, Center(await Apply(edit with { DefaultPrimaryPath = null })));
            Assert.Equal(4, host.Metrics.Snapshot().Calls[WMWorkspaceMetricStage.Replay]);

            async Task<WMImageArtifact> Apply(WMWorkspaceTemplateEdit request)
            {
                var id = Assert.Single(await host.Controller.ApplyPosterAsync(request, [], imagesFirst: false));
                return host.Controller.State.Media.Single(item => item.Id == id).Artifact;
            }
        }
        finally { Directory.Delete(templateDirectory, recursive: true); }
    }

    private static WMCanvas FixedPoster() => new()
    {
        ID = Guid.NewGuid().ToString("N").ToUpperInvariant(), Name = "固定海报", LayoutSchemaVersion = 2,
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 24, ReferenceHeight = 24 },
        ImageProperties = new() { Show = false }, BackgroundColor = "#FFFFFFFF"
    };

    private static SKColor Center(WMImageArtifact artifact)
    {
        using var bitmap = SKBitmap.Decode(artifact.FilePath);
        return bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
    }

    private static WMDerivedMediaRequest Request(WMCollageDirection direction) => new(
        WMDerivedMediaKind.Collage,
        ["media-first", "media-second"],
        "创建拼图",
        new WMCollageSettings(["media-first", "media-second"], direction));

    private static WMImageArtifact Artifact(string id, string path) => new()
    {
        Id = id,
        FilePath = path,
        PreviewPath = path,
        ContentHash = id,
        Width = 1,
        Height = 1
    };

    private string CreateImage(string name, int width, int height, SKColor color)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, name);
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
        return path;
    }

    private static byte[] CreatePngBytes(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public void Dispose()
    {
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
    }

    private sealed class TestProfiles : IWMExecutionProfileProvider
    {
        public WMOperationExecutionOptions GetInteractiveProfile() => new()
        {
            MaxConcurrentImages = 1,
            PreviewMaxEdge = 1600,
            PreviewDecodeConcurrency = 1,
            MemoryBudgetBytes = 256L * 1024 * 1024,
            PreviewCacheBudgetBytes = 128L * 1024 * 1024
        };

        public WMImagingCapabilities GetImagingCapabilities() => WMImagingCapabilities.MobileDisabled;
    }

    private sealed class RecordingTemplateRenderer(byte[] output) : IWMTemplateRenderer
    {
        public int RenderCalls { get; private set; }
        public WMCanvas? RenderedCanvas { get; private set; }

        public Task<byte[]> RenderAsync(
            WMTemplateRenderRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RenderCalls++;
            RenderedCanvas = Global.ReadConfig(Global.CanvasSerialize(request.Canvas));
            return Task.FromResult(output);
        }

        public SKBitmap RenderBitmap(
            WMCanvas canvas,
            SKBitmap source,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
