using System.Security.Cryptography;
using System.Text.Json;
using SkiaSharp;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Razor.Tests;

public sealed class WMStackPreviewCacheTests
{
    [Fact]
    public async Task Preview_ReusesImportedLinearArtifacts_WithoutAnotherImageDecode()
    {
        var directory = CreateDirectory();
        try
        {
            var inputs = new List<WMImageArtifact>();
            for (var i = 0; i < 2; i++)
            {
                var path = Path.Combine(directory, $"{i}.png");
                WritePng(path, SKColors.Red, 320, 200);
                var wm16 = Path.Combine(directory, $"{i}.wm16");
                using (var writer = new WM16FileWriter(wm16, 320, 200))
                {
                    for (var row = 0; row < 200; row += writer.TileHeight)
                    {
                        var rows = Math.Min(writer.TileHeight, 200 - row);
                        var pixels = new ushort[320 * rows * 4];
                        for (var p = 0; p < pixels.Length; p += 4) { pixels[p] = (ushort)(12000 + i * 1000); pixels[p + 3] = 65535; }
                        writer.WriteTile(new WMLinearTile(row, rows, 320, 4, pixels));
                    }
                    writer.Complete();
                }
                inputs.Add(Artifact(i.ToString(), path) with { HighPrecision = new WMHighPrecisionArtifact
                    { FilePath = wm16, Width = 320, Height = 200, Channels = 4 } });
            }
            var decoder = new CountingDecoder();
            var engine = new WMMultiFramePreviewEngine(decoder: decoder);
            var settings = WMMultiFrameStackSettings.CreateDefault(WMStackMode.StarTrail);
            var result = await engine.ExecuteAsync(new WMOperationRequest(inputs, settings, true,
                Path.Combine(directory, "work"), Execution: new WMOperationExecutionOptions { PreviewRenderMaxEdge = 320 }), settings);
            Assert.True(File.Exists(Assert.Single(result.Outputs).FilePath));
            Assert.Equal(0, decoder.DecodeCalls);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void Wmpv1_RoundTripsRowsMaskFingerprintAndCrc()
    {
        var directory = CreateDirectory();
        var path = Path.Combine(directory, "frame.wmpv");
        try
        {
            var samples = Enumerable.Range(0, 5 * 3 * 4).Select(value => (ushort)(value * 31)).ToArray();
            var mask = Enumerable.Range(0, 15).Select(value => value == 4 ? (byte)0 : (byte)255).ToArray();
            using (var writer = new WMPV1Writer(path, 5, 3, 4, 16, "source-fingerprint"))
            {
                writer.WriteTile(new WMLinearTile(0, 3, 5, 4, samples, mask));
                writer.Complete();
            }
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
            using var reader = new WMPV1Reader(path);
            Assert.Equal("source-fingerprint", reader.Fingerprint);
            Assert.Equal(samples, reader.ReadRows(0, 3).Samples);
            Assert.Equal(mask, reader.ReadRows(0, 3).ValidityMask);
            var directSamples = new ushort[samples.Length + 4];
            var directMask = new byte[mask.Length + 2];
            reader.ReadRowsInto(0, 3, directSamples, 2, directMask, 1);
            Assert.Equal(samples, directSamples.AsSpan(2, samples.Length).ToArray());
            Assert.Equal(mask, directMask.AsSpan(1, mask.Length).ToArray());
            Assert.True(reader.ValidateCrc());
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task Preview_ReusesDecodeCacheWithoutRehashingSources()
    {
        var directory = CreateDirectory();
        try
        {
            var first = Path.Combine(directory, "first.png");
            var second = Path.Combine(directory, "second.png");
            WritePng(first, new SKColor(16, 24, 48), 640, 400);
            WritePng(second, new SKColor(32, 48, 80), 640, 400);
            var inputs = new[] { Artifact("first", first), Artifact("second", second) };
            var settings = WMMultiFrameStackSettings.CreateDefault(WMStackMode.StarTrail);
            var work = Path.Combine(directory, "work");
            var decoder = new CountingDecoder();
            var engine = new WMMultiFramePreviewEngine(decoder: decoder);
            var execution = new WMOperationExecutionOptions
            {
                PreviewRenderMaxEdge = 320,
                PreviewAnalysisMaxEdge = 320,
                PreviewDecodeConcurrency = 2,
                MaxPixelWorkers = 1
            };

            var firstResult = await engine.ExecuteAsync(new WMOperationRequest(inputs, settings, true, work,
                Execution: execution), settings);
            Assert.True(File.Exists(Assert.Single(firstResult.Outputs).FilePath));

            var changed = settings with { Reduction = WMReductionMode.Lighten, AutomaticReduction = false };
            var changedResult = await engine.ExecuteAsync(new WMOperationRequest(inputs, changed, true, work,
                Execution: execution), changed);

            Assert.Equal(2, Directory.GetFiles(Path.Combine(work, "wmpv-v1", "decoded"), "*.wmpv").Length);
            var metricsPath = Directory.GetFiles(Path.Combine(work, "wmpv-v1", "final"), "*.metrics.json")
                .OrderBy(File.GetLastWriteTimeUtc).Last();
            var metrics = JsonSerializer.Deserialize<WMStackPerformanceMetrics>(await File.ReadAllTextAsync(metricsPath));
            Assert.NotNull(metrics);
            Assert.Equal(2, metrics.DecodeCacheHits);
            Assert.Equal(0, metrics.SourceBytesRead);
            var cachedResult = await engine.ExecuteAsync(new WMOperationRequest(inputs, changed, true, work,
                Execution: execution), changed);
            Assert.Equal(Assert.Single(changedResult.Outputs).FilePath, Assert.Single(cachedResult.Outputs).FilePath);
            Assert.Equal(2, decoder.DecodeCalls);
            Assert.Empty(Directory.GetFiles(work, "*.tmp", SearchOption.AllDirectories));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task StaticSky_PublishesAndReusesAnalysisAlignmentAndPreviewFiles()
    {
        var directory = CreateDirectory();
        try
        {
            var inputs = Enumerable.Range(0, 3).Select(index =>
            {
                var path = Path.Combine(directory, $"{index}.png");
                WritePng(path, new SKColor((byte)(16 + index * 8), 24, 48), 640, 400);
                return Artifact(index.ToString(), path);
            }).ToArray();
            var decoder = new CountingDecoder();
            var analyzer = new CountingAnalyzer();
            var engine = new WMMultiFramePreviewEngine(decoder: decoder, analyzer: analyzer);
            var work = Path.Combine(directory, "work");
            var settings = WMMultiFrameStackSettings.CreateDefault(WMStackMode.StaticSky) with { AutoCrop = false };
            var execution = new WMOperationExecutionOptions
            {
                PreviewRenderMaxEdge = 320, PreviewAnalysisMaxEdge = 320,
                PreviewDecodeConcurrency = 1, MaxPixelWorkers = 1
            };

            var result = await engine.ExecuteAsync(new WMOperationRequest(inputs, settings, true, work,
                Execution: execution), settings);
            Assert.True(File.Exists(Assert.Single(result.Outputs).FilePath));
            var changed = settings with { Reduction = WMReductionMode.Lighten, AutomaticReduction = false };
            await engine.ExecuteAsync(new WMOperationRequest(inputs, changed, true, work,
                Execution: execution), changed);

            Assert.Equal(3, decoder.DecodeCalls);
            Assert.Equal(3, analyzer.AnalyzeCalls);
            Assert.Equal(2, analyzer.AlignCalls);
            Assert.Equal(3, Directory.GetFiles(Path.Combine(work, "wmpv-v1", "analysis"), "*.json").Length);
            Assert.Equal(2, Directory.GetFiles(Path.Combine(work, "wmpv-v1", "alignment"), "*.json").Length);
            Assert.Empty(Directory.GetFiles(work, "*.tmp", SearchOption.AllDirectories));
        }
        finally { Directory.Delete(directory, true); }
    }

    private sealed class CountingDecoder : IWMPreviewFrameDecoder
    {
        private readonly WMCompositePreviewFrameDecoder inner = new();
        private int calls;
        public int DecodeCalls => calls;
        public bool CanDecode(string path) => inner.CanDecode(path);
        public Task<WMPreviewFrameResult> DecodePreviewAsync(string sourcePath, string outputPath,
            WMPreviewDecodeOptions options, WMSourceFingerprint fingerprint, CancellationToken token = default)
        {
            Interlocked.Increment(ref calls);
            return inner.DecodePreviewAsync(sourcePath, outputPath, options, fingerprint, token);
        }
    }

    private sealed class CountingAnalyzer : IWMStarFeatureAnalyzer
    {
        public int AnalyzeCalls { get; private set; }
        public int AlignCalls { get; private set; }
        public Task<WMStarAnalysis> AnalyzeAsync(string path, int maxEdge, CancellationToken token = default)
        {
            AnalyzeCalls++;
            return Task.FromResult(new WMStarAnalysis(320, 200, [], .1, 1));
        }
        public Task<WMFrameAlignmentResult> AlignAsync(WMStarAnalysis reference, WMStarAnalysis candidate,
            CancellationToken token = default)
        {
            AlignCalls++;
            return Task.FromResult(new WMFrameAlignmentResult(
                WMImagingResultStatus.Success, WMMultiFrameTransform.Identity, 1, 16, 0));
        }
    }

    private static WMImageArtifact Artifact(string id, string path)
    {
        using var stream = File.OpenRead(path);
        return new WMImageArtifact
        {
            Id = id,
            FilePath = path,
            Width = 640,
            Height = 400,
            ContentHash = Convert.ToHexString(SHA256.HashData(stream))
        };
    }

    private static void WritePng(string path, SKColor color, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    private static string CreateDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"wmpv-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
