using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using SkiaSharp;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Directory = System.IO.Directory;

var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
string Option(string name, string fallback) { var index = Array.IndexOf(args, name); return index >= 0 && index + 1 < args.Length ? args[index + 1] : fallback; }
var samples = Path.GetFullPath(Option("--samples", "artifacts/test-results/raw-samples"));
var output = Path.GetFullPath(Option("--output", "artifacts/test-results/native-raw-checks.json"));
const string fullWorkflowSample = "Olympus-XZ10.ORF";
var manifest = JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "raw-fixtures.json")), json)!;
var work = Path.Combine(Path.GetDirectoryName(output)!, "raw-acceptance", Guid.NewGuid().ToString("N"), "中文路径_" + new string('p', 80));
Directory.CreateDirectory(work); var report = new Report { WorkDirectory = work }; var clock = Stopwatch.StartNew();
try
{
    Require(manifest.Fixtures.Count(f => f.File == fullWorkflowSample) == 1, "Expected exactly one full-workflow RAW sample in the manifest.");
    foreach (var fixture in manifest.Fixtures)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var source = Path.Combine(samples, fixture.File); Require(File.Exists(source), "Missing RAW fixture: " + source);
        await using (var stream = File.OpenRead(source)) Require(Convert.ToHexString(await SHA256.HashDataAsync(stream, timeout.Token)).Equals(fixture.Sha256, StringComparison.OrdinalIgnoreCase), "RAW fixture checksum mismatch: " + fixture.File);
        if (!report.CancelledMasterCleaned)
        {
            var directory = Path.Combine(work, "cancel"); Directory.CreateDirectory(directory); var cancelledOutput = Path.Combine(directory, "cancelled.wm16");
            using var cancel = new CancellationTokenSource(); var decoding = new WMNativePhotoDecoder().DecodeAsync(source, cancelledOutput, new(), cancel.Token);
            while (!decoding.IsCompleted && !Directory.EnumerateFiles(directory, "*.tmp").Any()) await Task.Delay(5, timeout.Token);
            Require(!decoding.IsCompleted, "RAW cancellation did not observe an active master writer."); cancel.Cancel();
            var cancelled = false; try { await decoding.WaitAsync(TimeSpan.FromSeconds(30)); } catch (OperationCanceledException) { cancelled = true; }
            Require(cancelled && !Directory.EnumerateFiles(directory).Any(), "Cancelled RAW decoding left a master or temporary file."); report.CancelledMasterCleaned = true;
        }
        var result = new CameraResult { File = fixture.File, FullWorkflow = fixture.File == fullWorkflowSample }; report.Cameras.Add(result);
        await CheckAsync(fixture, source, Path.Combine(work, fixture.File), result, timeout.Token);
        var checks = result.FullWorkflow ? "decode, preview, edits, three export formats and recovery" : "decode, metadata and preview";
        Console.WriteLine($"PASS {fixture.File} ({result.Width}x{result.Height}) {checks}");
    }
    report.Success = true;
}
catch (Exception ex) { report.Error = ex.ToString(); Console.Error.WriteLine(report.Error); }
report.DurationMilliseconds = clock.Elapsed.TotalMilliseconds;
await File.WriteAllTextAsync(output, JsonSerializer.Serialize(report, json));
return report.Success ? 0 : 1;

async Task CheckAsync(Fixture fixture, string source, string root, CameraResult result, CancellationToken token)
{
    var decoder = new CountedDecoder(); var opens = 0; string sessionId; string mediaId; var expectedHistory = 0;
    await using (var host = new WMNativeWorkspaceHost(root, photoDecoder: decoder))
    {
        Require(host.Capabilities.Probe(WMImagingFeature.Raw).IsAvailable, "Native RAW capability is missing.");
        sessionId = await host.CreateAsync(token); await host.Controller.ImportMediaAsync([new WMPhotoImportSource(fixture.File, _ => { opens++; return Task.FromResult<Stream>(File.OpenRead(source)); })], token);
        var media = host.Controller.State.Media.Single(); mediaId = media.Id; var artifact = media.Artifact;
        Require(artifact.Width == fixture.Width && artifact.Height == fixture.Height, "RAW dimensions or camera rotation changed.");
        Require(artifact.Metadata?.Orientation == fixture.Orientation && artifact.Metadata.Model == fixture.Model, "Imported camera metadata is incorrect.");
        Require(artifact.Metadata?.ExposureSeconds is > 0, "RAW exposure metadata is missing.");
        Require(decoder.Calls == 1 && opens == 1, "RAW source was opened/decoded repeatedly during import.");
        result.Width = artifact.Width; result.Height = artifact.Height; result.SourceOrientation = artifact.Metadata!.Orientation;
        using (var master = new WM16FileReader(artifact.HighPrecision!.FilePath))
        {
            Require(master.Orientation == 1 && master.Width == artifact.Width && master.Height == artifact.Height, "WM16 is not oriented Top-Left.");
            Require(master.ColorSpace == WMWorkingColorSpace.CameraLinear && master.RawColorMetadata is not null, "RAW master is not CameraLinear with calibration metadata.");
            Require(!string.IsNullOrWhiteSpace(artifact.LinearPreviewPath) && File.Exists(artifact.LinearPreviewPath), "RAW linear preview WM16 is missing.");
            var tile = master.ReadTile(master.TileCount / 2, token); Require(tile.Samples.Where((_, i) => i % 4 != 3).Any(value => value % 257 != 0), "RAW master appears quantized to 8 bits.");
            Require(tile.Samples.Where((_, i) => i % 4 == 3).All(value => value == 65535), "RAW master lost alpha.");
            using var proxy = WMImageBitmap.DecodeFile(artifact.PreviewPath!)!;
            using var expectedProxy = WMHighPrecisionColorPipeline.RenderCameraLinearWm16ToSrgb(
                artifact.LinearPreviewPath!, WMCameraProfiles.DefaultRawProfileId, null, null, null, token);
            Require(proxy.Width == expectedProxy.Width && proxy.Height == expectedProxy.Height, "RAW preview dimensions disagree with OCIO CameraLinear preview.");
            var error = 0;
            for (var y = 1; y < 8; y++)
            {
                var py = proxy.Height * y / 8;
                for (var x = 1; x < 8; x++)
                {
                    var px = proxy.Width * x / 8;
                    var color = proxy.GetPixel(px, py);
                    var expected = expectedProxy.GetPixel(px, py);
                    error = Math.Max(error, Math.Abs(color.Red - expected.Red));
                    error = Math.Max(error, Math.Abs(color.Green - expected.Green));
                    error = Math.Max(error, Math.Abs(color.Blue - expected.Blue));
                }
            }
            Require(error <= 1, "RAW preview has incorrect orientation, channels or OCIO camera profile output."); result.MaximumProxyChannelError = error;
        }
        if (!result.FullWorkflow)
        {
            result.RawDecodes = decoder.Calls;
            result.SourceOpens = opens;
            result.Metrics = host.Metrics.Snapshot();
            return;
        }

        Require(host.ColorEngine.Capability.IsAvailable, "Native OCIO capability is missing.");
        Require(new WMNativeTiff16Encoder().IsAvailable, "Native TIFF capability is missing.");
        expectedHistory = host.Controller.State.History.Count + 3;
        await host.Controller.BeginCropEditAsync(token); await host.Controller.UpdateCropDraftAsync(new() { QuarterTurns = 1, FlipHorizontal = true, VisibleWidth = .75, VisibleHeight = .7 }, token); await host.Controller.CommitCropDraftAsync(token);
        var template = new WMCanvas { ID = "RAW-CHECK", LayoutSchemaVersion = 2, Name = "RAW acceptance", CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary }, BorderThickness = new() { Bottom = 10 }, BackgroundColor = "#FFFFFFFF", ImageProperties = new() { Show = true } };
        WMPosterAssetSlots.EnsurePrimary(template); template.Children.Add(new WMLine { ID = "LINE", Color = "#222222FF", Thickness = 2, Style = new() { Position = WMPosition.Absolute, Bottom = WMStyleLength.Percent(2), Left = WMStyleLength.Percent(10), Width = WMStyleLength.Percent(80) } });
        await host.Controller.CommitTemplateAsync(new(template.ID, Global.CanvasSerialize(template)), WMApplyScope.Current, token);
        await host.Controller.SetModeAsync(WMWorkspaceMode.ColorGrade, token); await host.Controller.UpdateColorDraftAsync(new() { CameraProfileId = WMCameraProfiles.BuiltinAgxId, Grade = new() { Exposure = .25f, Contrast = 8, Temperature = 5 } }, token); await host.Controller.CommitColorDraftAsync(WMApplyScope.Current, token);
        Require(host.Controller.State.History.Count == expectedHistory, "Crop/template/color did not produce exactly three transactions.");
        byte[] latest; using (var stream = host.Surfaces.OpenRead(host.Controller.State.PreviewUrl!)) latest = await SHA256.HashDataAsync(stream!, token);
        await host.Controller.UndoAsync(token); await host.Controller.RedoAsync(token);
        using (var stream = host.Surfaces.OpenRead(host.Controller.State.PreviewUrl!)) { var restored = await SHA256.HashDataAsync(stream!, token); Require(latest.SequenceEqual(restored), "Undo/redo changed the settled preview pixels."); }
        var replayed = false; (int Width, int Height)? dimensions = null;
        foreach (var format in new[] { WMExportFormat.Jpeg8, WMExportFormat.Png16, WMExportFormat.Tiff16 })
        {
            var request = new WMExportRequest([mediaId], format, null, 100, WMExportDestinationKind.SystemPicker) { DestinationDirectory = Path.Combine(root, "exports") };
            var before = host.Metrics.Snapshot(); var exported = await host.Controller.ExportAsync(request, token); Require(exported.IsSuccess, string.Join("; ", exported.Items.Select(item => item.ErrorMessage)));
            var path = exported.Items.Single().DestinationHandle!; var after = host.Metrics.Snapshot(); var metadata = new WMMetadataExtractorReader().Read(path).Metadata;
            CheckMetadata(artifact.Metadata, metadata); dimensions ??= (metadata.Width!.Value, metadata.Height!.Value); Require(dimensions.Value == (metadata.Width!.Value, metadata.Height!.Value), "Formats disagree on output dimensions.");
            if (format == WMExportFormat.Png16) Require(WMPng16Encoder.IsPng16(path), "PNG output is not 16-bit.");
            if (format == WMExportFormat.Tiff16)
            {
                var directories = MetadataExtractor.ImageMetadataReader.ReadMetadata(path); var ifd = directories.OfType<ExifIfd0Directory>().Single(); Require(ifd.GetInt32Array(ExifDirectoryBase.TagBitsPerSample) is { } depths && depths.All(value => value == 16), "TIFF output is not 16-bit."); Require(directories.OfType<MetadataExtractor.Formats.Icc.IccDirectory>().Any(), "TIFF ICC profile is missing.");
            }
            Require(decoder.Calls == 1 && Count(after, WMWorkspaceMetricStage.Decode) == Count(before, WMWorkspaceMetricStage.Decode), "Export decoded the RAW source again.");
            result.Exports.Add(new(format, Path.GetFileName(path), Count(after, WMWorkspaceMetricStage.Replay) - Count(before, WMWorkspaceMetricStage.Replay), Count(after, WMWorkspaceMetricStage.Encode) - Count(before, WMWorkspaceMetricStage.Encode)));
            Require(Count(after, WMWorkspaceMetricStage.Encode) - Count(before, WMWorkspaceMetricStage.Encode) == 1, "Export encoded the final file repeatedly.");
            Require(Count(after, WMWorkspaceMetricStage.Replay) - Count(before, WMWorkspaceMetricStage.Replay) == (replayed ? 0 : 1), "Same-sized formats replayed the same high-precision operation graph again."); replayed = true;
            var duplicate = await host.Controller.ExportAsync(request, token); Require(duplicate.IsSuccess, "Repeated export failed.");
            foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode, WMWorkspaceMetricStage.Scale }) Require(Count(host.Metrics.Snapshot(), stage) == Count(after, stage), "Repeated export repeated " + stage);
        }
        result.RawDecodes = decoder.Calls;
        result.SourceOpens = opens;
        Require(result.RawDecodes == 1 && result.SourceOpens == 1, "Editing or exporting reopened or decoded the RAW source again.");
        result.Metrics = host.Metrics.Snapshot();
    }
    var reopenedDecoder = new CountedDecoder(); await using var reopened = new WMNativeWorkspaceHost(root, photoDecoder: reopenedDecoder); Require(await reopened.OpenAsync(sessionId, token), "Saved RAW workspace failed to reopen.");
    Require(reopened.Controller.State.History.Count == expectedHistory && reopenedDecoder.Calls == 0, "Reopening lost history or decoded RAW again.");
    var repeat = await reopened.Controller.ExportAsync(new([mediaId], WMExportFormat.Jpeg8, null, 100, WMExportDestinationKind.SystemPicker) { DestinationDirectory = Path.Combine(root, "exports") }, token); Require(repeat.IsSuccess, "Reopened RAW export failed.");
    Require(Count(reopened.Metrics.Snapshot(), WMWorkspaceMetricStage.Replay) == 0 && Count(reopened.Metrics.Snapshot(), WMWorkspaceMetricStage.Encode) == 0, "Reopening lost completed export products."); result.Recovered = true;
}
static void CheckMetadata(WMPhotoMetadata source, WMPhotoMetadata output)
{
    Require(output.Model == source.Model && output.Make == source.Make && output.LensModel == source.LensModel, "Camera/lens metadata was lost.");
    Require(output.Iso == source.Iso && output.FNumber == source.FNumber && Math.Abs((output.ExposureSeconds ?? -1) - (source.ExposureSeconds ?? -2)) < 1e-6, "Exposure metadata was lost.");
    Require(output.Orientation == 1 && output.DateTimeOriginal?.DateTime == source.DateTimeOriginal?.DateTime, "Output orientation/date is incorrect.");
}
static int Count(WMWorkspaceMetricSnapshot snapshot, WMWorkspaceMetricStage stage) => snapshot.Calls.GetValueOrDefault(stage);
static void Require(bool value, string message) { if (!value) throw new InvalidDataException(message); }
sealed class CountedDecoder : IWMPhotoDecoder
{
    private readonly WMNativePhotoDecoder decoder = new(); public int Calls;
    public bool CanDecode(string path) => decoder.CanDecode(path);
    public Task<WMPhotoDecodeResult> DecodeAsync(string source, string output, WMPhotoDecodeOptions options, CancellationToken token = default) { Interlocked.Increment(ref Calls); return decoder.DecodeAsync(source, output, options, token); }
}
sealed record Manifest(Fixture[] Fixtures);
sealed record Fixture(string File, int RepositoryId, string Url, string Sha256, string Model, int Width, int Height, int Orientation);
sealed record ExportResult(WMExportFormat Format, string File, int Replays, int Encodes);
sealed class CameraResult { public bool FullWorkflow { get; init; } public string File { get; init; } = ""; public int Width { get; set; } public int Height { get; set; } public int RawDecodes { get; set; } public int SourceOpens { get; set; } public int? SourceOrientation { get; set; } public int MaximumProxyChannelError { get; set; } public List<ExportResult> Exports { get; } = []; public WMWorkspaceMetricSnapshot? Metrics { get; set; } public bool Recovered { get; set; } }
sealed class Report { public bool Success { get; set; } public string? Error { get; set; } public string WorkDirectory { get; init; } = ""; public double DurationMilliseconds { get; set; } public bool CancelledMasterCleaned { get; set; } public List<CameraResult> Cameras { get; } = []; }
