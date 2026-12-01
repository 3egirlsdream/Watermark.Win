using SkiaSharp;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMImageImportServiceTests : IDisposable
{
    private readonly string root = Path.Combine(
        Path.GetTempPath(), "watermark-raw-import-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task PosterImport_FailureRemovesEarlierStagedPhotos()
    {
        using var bitmap = new SKBitmap(4, 4);
        bitmap.Erase(SKColors.Blue);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var sources = new[]
        {
            new WMPhotoImportSource("ready.png", _ => Task.FromResult<Stream>(new MemoryStream(png.ToArray()))),
            new WMPhotoImportSource("invalid.png", _ => Task.FromResult<Stream>(new MemoryStream([1, 2, 3])))
        };
        var importer = new WMImageImportService(new WMLocalSourceStager(), new WMMetadataExtractorReader(), new WMWorkspacePerformanceCounters());
        await Assert.ThrowsAsync<InvalidDataException>(() => importer.ImportPosterSourcesAsync(sources, root,
            new WMOperationExecutionOptions { MaxConcurrentImages = 1 }));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(root, "sources")));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task ImportFailureRemovesOnlyFilesCreatedByTheFailedBatch(bool storageSources, bool copyLocalSources)
    {
        Directory.CreateDirectory(root);
        var bytes = PhotoBytes(SKColors.Green);
        var ready = Path.Combine(root, "new-photo.png");
        var invalid = Path.Combine(root, "invalid.png");
        await File.WriteAllBytesAsync(ready, bytes);
        await File.WriteAllBytesAsync(invalid, [1, 2, 3]);
        var session = Path.Combine(root, "session");
        var importer = new WMImageImportService(new WMLocalSourceStager(copyLocalSources), new WMMetadataExtractorReader(), new WMWorkspacePerformanceCounters());
        var options = new WMOperationExecutionOptions { MaxConcurrentImages = 1 };
        var previous = Assert.Single(await importer.ImportAsync([ready], session, options));
        var existing = Directory.GetFiles(session, "*", SearchOption.AllDirectories).Order().ToArray();

        var failure = storageSources
            ? importer.ImportAsync([PhotoSource(ready, bytes), PhotoSource(invalid, [1, 2, 3])], session, options)
            : importer.ImportAsync([ready, invalid], session, options);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => failure);

        Assert.Contains("invalid.png", error.Message);
        Assert.Equal(existing, Directory.GetFiles(session, "*", SearchOption.AllDirectories).Order());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(ready));
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(invalid));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(previous.Artifact.FilePath));
        Assert.True(File.Exists(previous.Artifact.PreviewPath));
    }

    [Fact]
    public async Task FailedMetadataRemovesRawProxyAndHighPrecisionArtifact()
    {
        var metrics = new WMWorkspacePerformanceCounters();
        var decoder = new FakeRawDecoder();
        var metadata = new PendingMetadata();
        var importer = new WMImageImportService(new WMLocalSourceStager(), metadata, metrics, decoder);
        var operation = importer.ImportAsync([PhotoSource("raw.dng", [1, 2, 3])], root,
            new WMOperationExecutionOptions { MaxConcurrentImages = 1 });
        var previewRoot = Path.Combine(root, "previews");
        try
        {
            await metadata.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!Directory.EnumerateFiles(previewRoot).Any()) await Task.Delay(10, timeout.Token);
            metadata.Result.SetException(new IOException("metadata reader failed"));
            await Assert.ThrowsAsync<IOException>(() => operation);

            Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
            Assert.Equal(1, decoder.DecodeCalls);
            Assert.Equal(1, metrics.Snapshot().Calls[WMWorkspaceMetricStage.Encode]);
        }
        finally { metadata.Result.TrySetCanceled(); }
    }

    private static byte[] PhotoBytes(SKColor color)
    {
        using var bitmap = new SKBitmap(4, 4);
        bitmap.Erase(color);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static WMPhotoImportSource PhotoSource(string path, byte[] bytes) =>
        new(Path.GetFileName(path), _ => Task.FromResult<Stream>(new MemoryStream(bytes, writable: false)));

    private sealed class PendingMetadata : IWMPhotoMetadataReader
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<WMMetadataReadResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public WMMetadataReadResult Read(string path) => throw new NotSupportedException();
        public WMMetadataReadResult Read(Stream stream) => throw new NotSupportedException();
        public Task<WMMetadataReadResult> ReadAsync(string path, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            return Result.Task;
        }
    }

    [Fact]
    public async Task RawImport_DecodesOnce_AndBuildsProxyFromSameHighPrecisionArtifact()
    {
        Directory.CreateDirectory(root);
        var source = Path.Combine(root, "source.dng");
        await File.WriteAllBytesAsync(source, [1, 2, 3, 4, 5]);
        var metrics = new WMWorkspacePerformanceCounters();
        var decoder = new FakeRawDecoder();
        var importer = new WMImageImportService(
            new WMLocalSourceStager(copyLocalSources: true),
            new WMMetadataExtractorReader(),
            metrics,
            decoder);

        var imported = await importer.ImportAsync(
            [source],
            Path.Combine(root, "session"),
            new WMOperationExecutionOptions
            {
                MaxConcurrentImages = 1,
                PreviewMaxEdge = 1600
            });

        var media = Assert.Single(imported);
        Assert.Equal(1, decoder.DecodeCalls);
        Assert.NotNull(media.Artifact.HighPrecision);
        Assert.True(File.Exists(media.Artifact.HighPrecision!.FilePath));
        Assert.True(File.Exists(media.Artifact.PreviewPath));
        using var codec = SKCodec.Create(media.Artifact.PreviewPath);
        Assert.NotNull(codec);
        Assert.Equal(8, codec!.Info.Width);
        Assert.Equal(4, codec.Info.Height);
        var snapshot = metrics.Snapshot();
        Assert.Equal(1, snapshot.Calls[WMWorkspaceMetricStage.Decode]);
        Assert.Equal(1, snapshot.Calls[WMWorkspaceMetricStage.Scale]);
        Assert.Equal(1, snapshot.Calls[WMWorkspaceMetricStage.Encode]);
    }

    [Fact]
    public async Task ImportAsync_ReportsMonotonicSubStageProgressAndNeverRepeatsDecodeOrEncode()
    {
        var bytes = PhotoBytes(SKColors.OrangeRed);
        var reports = new System.Collections.Concurrent.ConcurrentQueue<WMImageImportProgress>();
        var metrics = new WMWorkspacePerformanceCounters();
        var importer = new WMImageImportService(
            new WMLocalSourceStager(),
            new WMMetadataExtractorReader(),
            metrics);

        var single = await importer.ImportAsync(
            [PhotoSource("single.png", bytes)],
            Path.Combine(root, "single"),
            new WMOperationExecutionOptions { MaxConcurrentImages = 1 },
            detailedProgress: reports.Enqueue);

        Assert.Single(single);
        var singleList = reports.ToArray();
        Assert.True(singleList.Length >= 5, $"Expected granular sub-stage progress reports, got {singleList.Length}.");
        Assert.Contains(singleList, report => report.Percentage > 0 && report.Percentage < 100);
        Assert.Equal(100, singleList[^1].Percentage, 3);
        Assert.Equal(1, singleList[^1].CompletedCount);
        Assert.Equal(WMOperationStage.Completed, singleList[^1].Stage);
        for (var i = 1; i < singleList.Length; i++)
            Assert.True(singleList[i].Percentage >= singleList[i - 1].Percentage - 0.0001,
                $"Progress regressed from {singleList[i - 1].Percentage} to {singleList[i].Percentage}");

        var batchReports = new System.Collections.Concurrent.ConcurrentQueue<WMImageImportProgress>();
        var batch = await importer.ImportAsync(
            [
                PhotoSource("a.png", bytes),
                PhotoSource("b.png", bytes),
                PhotoSource("c.png", bytes)
            ],
            Path.Combine(root, "batch"),
            new WMOperationExecutionOptions { MaxConcurrentImages = 2 },
            detailedProgress: batchReports.Enqueue);

        Assert.Equal(3, batch.Count);
        var batchList = batchReports.ToArray();
        Assert.Equal(100, batchList[^1].Percentage, 3);
        Assert.Equal(3, batchList[^1].CompletedCount);
        Assert.Equal(WMOperationStage.Completed, batchList[^1].Stage);
        var snapshot = metrics.Snapshot();
        Assert.Equal(4, snapshot.Calls[WMWorkspaceMetricStage.Decode]);
        Assert.Equal(4, snapshot.Calls[WMWorkspaceMetricStage.Encode]);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
    }

    private sealed class FakeRawDecoder : IWMPhotoDecoder
    {
        public int DecodeCalls { get; private set; }

        public bool CanDecode(string path) =>
            string.Equals(Path.GetExtension(path), ".dng", StringComparison.OrdinalIgnoreCase);

        public Task<WMPhotoDecodeResult> DecodeAsync(
            string sourcePath,
            string outputPath,
            WMPhotoDecodeOptions decodeOptions,
            CancellationToken cancellationToken = default)
        {
            DecodeCalls++;
            const int width = 8;
            const int height = 4;
            var samples = new ushort[width * height * 4];
            for (var index = 0; index < samples.Length; index += 4)
            {
                samples[index] = 16_384;
                samples[index + 1] = 32_768;
                samples[index + 2] = 49_152;
                samples[index + 3] = ushort.MaxValue;
            }
            using (var writer = new WM16FileWriter(outputPath, width, height, 4, 16))
            {
                writer.WriteTile(new WMLinearTile(0, height, width, 4, samples), cancellationToken);
                writer.Complete();
            }
            return Task.FromResult(new WMPhotoDecodeResult(
                WMImagingResultStatus.Success,
                outputPath,
                width,
                height,
                "test-raw",
                "1"));
        }
    }
}
