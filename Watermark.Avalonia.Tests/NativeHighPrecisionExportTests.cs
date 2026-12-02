using SkiaSharp;
using System.Buffers.Binary;
using System.IO.Compression;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Directory = System.IO.Directory;

namespace Watermark.Avalonia.Tests;

public sealed class NativeHighPrecisionExportTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-native-hp-export", Guid.NewGuid().ToString("N"));
    [Fact]
    public async Task NativeTiff_EncodesSrgbSamplesAndPreservesAlphaCameraMetadataAndSingleRead()
    {
        Directory.CreateDirectory(root); var source = new OneTile(); var output = Path.Combine(root, "color.tiff");
        var encoder = new WMNativeTiff16Encoder(); Assert.True(encoder.IsAvailable);
        await encoder.EncodeAsync(source, output, new() { Make = "Nikon", Model = "Linear Camera", Iso = 400, FNumber = 2.8, ExposureSeconds = .01 });
        Assert.Equal(1, source.Reads); var metadata = new WMMetadataExtractorReader().Read(output).Metadata; Assert.Equal("Linear Camera", metadata.Model); Assert.Equal(400, metadata.Iso); Assert.Equal(1, metadata.Orientation);
        var bytes = await File.ReadAllBytesAsync(output); var rootOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)); var count = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(rootOffset));
        var tags = new Dictionary<ushort, uint>(); for (var i = 0; i < count; i++) { var entry = rootOffset + 2 + i * 12; tags[BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(entry))] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(entry + 8)); }
        using var input = new MemoryStream(bytes, (int)tags[273], (int)tags[279]); using var zlib = new ZLibStream(input, CompressionMode.Decompress); var row = new byte[source.Width * 4 * 2]; zlib.ReadExactly(row);
        var values = new ushort[row.Length / 2]; for (var i = 0; i < values.Length; i++) values[i] = BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(i * 2));
        for (var i = 4; i < values.Length; i++) values[i] = unchecked((ushort)(values[i] + values[i - 4]));
        for (var i = 0; i < values.Length; i++) Assert.Equal(i % 4 == 3 ? source.Samples[i] : WMHighPrecisionImage.ToUInt16(WMHighPrecisionImage.LinearToSrgb(source.Samples[i] / 65535f)), values[i]);
    }
    [Fact]
    public async Task SameSizedFormats_ReplayOnceAndProtectTheSharedProductUntilEncodingEnds()
    {
        var decoder = new LinearDecoder(); var encoder = new LeaseCheckingTiffEncoder();
        await using var host = new WMNativeWorkspaceHost(root, photoDecoder: decoder, tiff16Encoder: encoder);
        await Prepare(host); var media = host.Controller.State.Media.Single();
        var sessionDirectory = Path.Combine(root, host.Controller.State.SessionId!);
        encoder.SessionDirectory = sessionDirectory;
        var replayed = false;
        foreach (var format in new[] { WMExportFormat.Jpeg8, WMExportFormat.Png16, WMExportFormat.Tiff16 })
        {
            var before = host.Metrics.Snapshot(); var request = Request(media.Id, format); var exported = await host.Controller.ExportAsync(request);
            Assert.True(exported.IsSuccess, string.Join(";", exported.Items.Select(item => item.ErrorMessage)));
            var after = host.Metrics.Snapshot(); Assert.Equal(1, decoder.Calls);
            Assert.Equal(0, Delta(before, after, WMWorkspaceMetricStage.Decode));
            Assert.Equal(replayed ? 0 : 1, Delta(before, after, WMWorkspaceMetricStage.Replay)); Assert.Equal(1, Delta(before, after, WMWorkspaceMetricStage.Encode)); replayed = true;
            Assert.True((await host.Controller.ExportAsync(request)).IsSuccess);
            foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode, WMWorkspaceMetricStage.Scale }) Assert.Equal(0, Delta(after, host.Metrics.Snapshot(), stage));
        }
        Assert.True(encoder.ProtectedWhileEncoding);
        var product = Assert.Single(Directory.GetFiles(Path.Combine(sessionDirectory, "artifacts", "render-products"), "*.wm16"));
        await new WMArtifactCache().TrimAsync(sessionDirectory, 1); Assert.False(File.Exists(product)); Assert.True(File.Exists(media.Artifact.HighPrecision!.FilePath));
    }
    [Fact]
    public async Task ANewColorVersion_InvalidatesTheProductWithoutDecodingRawAgain()
    {
        var decoder = new LinearDecoder(); await using var host = new WMNativeWorkspaceHost(root, photoDecoder: decoder); await Prepare(host);
        var media = host.Controller.State.Media.Single(); var request = Request(media.Id, WMExportFormat.Png16);
        var first = await host.Controller.ExportAsync(request); Assert.True(first.IsSuccess); var firstBytes = await File.ReadAllBytesAsync(first.Items.Single().DestinationHandle!);
        await host.Controller.UpdateColorDraftAsync(new() { Grade = new() { Exposure = .75f } }); await host.Controller.CommitColorDraftAsync(WMApplyScope.Current);
        var before = host.Metrics.Snapshot(); var second = await host.Controller.ExportAsync(request); Assert.True(second.IsSuccess);
        Assert.Equal(1, Delta(before, host.Metrics.Snapshot(), WMWorkspaceMetricStage.Replay)); Assert.Equal(0, Delta(before, host.Metrics.Snapshot(), WMWorkspaceMetricStage.Decode)); Assert.Equal(1, decoder.Calls);
        using var a = SKBitmap.Decode(firstBytes); using var b = SKBitmap.Decode(second.Items.Single().DestinationHandle!); Assert.NotEqual(a.GetPixel(a.Width / 2, a.Height / 2), b.GetPixel(b.Width / 2, b.Height / 2));
    }
    private static async Task Prepare(WMNativeWorkspaceHost host)
    {
        await host.CreateAsync(); await host.Controller.ImportMediaAsync([new WMPhotoImportSource("linear.dng", _ => Task.FromResult<Stream>(new MemoryStream([1, 2, 3, 4])))]);
        await host.Controller.BeginCropEditAsync(); await host.Controller.UpdateCropDraftAsync(new() { VisibleWidth = .8, VisibleHeight = .8, QuarterTurns = 1 }); await host.Controller.CommitCropDraftAsync();
        await host.Controller.SetModeAsync(WMWorkspaceMode.ColorGrade); await host.Controller.UpdateColorDraftAsync(new() { Grade = new() { Exposure = .25f } }); await host.Controller.CommitColorDraftAsync(WMApplyScope.Current);
    }
    private WMExportRequest Request(string id, WMExportFormat format) => new([id], format, null, 100, WMExportDestinationKind.SystemPicker) { DestinationDirectory = Path.Combine(root, "exports") };
    private static int Delta(WMWorkspaceMetricSnapshot before, WMWorkspaceMetricSnapshot after, WMWorkspaceMetricStage stage) => after.Calls.GetValueOrDefault(stage) - before.Calls.GetValueOrDefault(stage);
    private sealed class LinearDecoder : IWMPhotoDecoder
    {
        public int Calls;
        public bool CanDecode(string path) => true;
        public Task<WMPhotoDecodeResult> DecodeAsync(string source, string output, WMPhotoDecodeOptions options, CancellationToken token = default)
        {
            Calls++; using var writer = new WM16FileWriter(output, 240, 160);
            for (var row = 0; row < 160; row += writer.TileHeight)
            {
                var count = Math.Min(writer.TileHeight, 160 - row); var samples = new ushort[240 * count * 4];
                for (var i = 0; i < samples.Length; i += 4) { samples[i] = 12001; samples[i + 1] = 22002; samples[i + 2] = 32003; samples[i + 3] = 65535; }
                writer.WriteTile(new(row, count, 240, 4, samples), token);
            }
            writer.Complete(); return Task.FromResult(new WMPhotoDecodeResult(WMImagingResultStatus.Success, output, 240, 160, "test linear source", "1"));
        }
    }
    private sealed class OneTile : IWMLinearTileSource
    {
        public readonly ushort[] Samples = [0, 4096, 32768, 65535, 1000, 2000, 3000, 32768, 32000, 50000, 65535, 10000]; public int Reads;
        public int Width => 3; public int Height => 1; public int Channels => 4; public int PipelineVersion => WMColorPipelineVersion.Current;
        public IEnumerable<WMLinearTile> ReadTiles(CancellationToken token = default) { Reads++; return [new(0, 1, Width, Channels, Samples)]; } public void Dispose() { }
    }
    private sealed class LeaseCheckingTiffEncoder : IWMTiff16Encoder
    {
        private readonly WMNativeTiff16Encoder native = new();
        public string SessionDirectory = ""; public bool ProtectedWhileEncoding;
        public bool IsAvailable => native.IsAvailable;
        public async Task EncodeAsync(IWMLinearTileSource source, string output, WMPhotoMetadata? metadata, CancellationToken token = default)
        {
            var product = Assert.Single(Directory.GetFiles(Path.Combine(SessionDirectory, "artifacts", "render-products"), "*.wm16"));
            await new WMArtifactCache().TrimAsync(SessionDirectory, 1, token); ProtectedWhileEncoding = File.Exists(product); Assert.True(ProtectedWhileEncoding);
            await native.EncodeAsync(source, output, metadata, token);
        }
    }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
