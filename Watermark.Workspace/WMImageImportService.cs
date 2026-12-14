#nullable enable

using System.Security.Cryptography;
using System.Runtime.InteropServices;
using SkiaSharp;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public readonly record struct WMImageImportProgress(
    int CompletedCount,
    int TotalCount,
    double Percentage,
    WMOperationStage Stage,
    string Message);

/// <summary>
/// Stages every source once, decodes the staged source once and creates the
/// reusable workspace proxy consumed by preview processors and color analysis.
/// </summary>
public sealed class WMImageImportService
{
    private const int ItemProgressUnits = 1000;
    private static readonly HashSet<string> RawExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dng", ".cr2", ".cr3", ".nef", ".nrw", ".arw", ".sr2", ".raf",
        ".orf", ".rw2", ".rwl", ".pef", ".3fr", ".iiq", ".srw"
    };
    private readonly IWMSourceStager sourceStager;
    private readonly IWMPhotoMetadataReader metadataReader;
    private readonly IWMWorkspacePerformanceCounters metrics;
    private readonly IWMPhotoDecoder? photoDecoder;

    public WMImageImportService(
        IWMSourceStager sourceStager,
        IWMPhotoMetadataReader metadataReader,
        IWMWorkspacePerformanceCounters metrics,
        IWMPhotoDecoder? photoDecoder = null)
    {
        this.sourceStager = sourceStager;
        this.metadataReader = metadataReader;
        this.metrics = metrics;
        this.photoDecoder = photoDecoder;
    }

    public Task<IReadOnlyList<WMWorkspaceMedia>> ImportAsync(
        IReadOnlyList<string> sources,
        string sessionDirectory,
        WMOperationExecutionOptions execution,
        IProgress<WMOperationProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        ImportBatchAsync(sources, sessionDirectory, execution, progress, detailedProgress: null, cancellationToken,
            Path.GetFileName, (source, dir, _, token) => sourceStager.StageAsync(source, dir, token));

    public Task<IReadOnlyList<WMWorkspaceMedia>> ImportAsync(
        IReadOnlyList<IWMPhotoImportSource> sources,
        string sessionDirectory,
        WMOperationExecutionOptions execution,
        IProgress<WMOperationProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        ImportBatchAsync(sources, sessionDirectory, execution, progress, detailedProgress: null, cancellationToken,
            static source => source.DisplayName, StageStorageSourceAsync);

    public Task<IReadOnlyList<WMWorkspaceMedia>> ImportAsync(
        IReadOnlyList<IWMPhotoImportSource> sources,
        string sessionDirectory,
        WMOperationExecutionOptions execution,
        Action<WMImageImportProgress>? detailedProgress,
        CancellationToken cancellationToken = default) =>
        ImportBatchAsync(sources, sessionDirectory, execution, progress: null, detailedProgress, cancellationToken,
            static source => source.DisplayName, StageStorageSourceAsync);

    private async Task<IReadOnlyList<WMWorkspaceMedia>> ImportBatchAsync<T>(
        IReadOnlyList<T> sources,
        string sessionDirectory,
        WMOperationExecutionOptions execution,
        IProgress<WMOperationProgress>? progress,
        Action<WMImageImportProgress>? detailedProgress,
        CancellationToken cancellationToken,
        Func<T, string?> displayName,
        Func<T, string, Action<double>?, CancellationToken, Task<WMStagedSource>> stage)
    {
        if (sources.Count == 0) return [];
        var sourceDirectory = Path.Combine(sessionDirectory, "sources");
        var previewDirectory = Path.Combine(sessionDirectory, "previews");
        Directory.CreateDirectory(sourceDirectory);
        Directory.CreateDirectory(previewDirectory);
        var stagedSources = new WMStagedSource?[sources.Count];
        var output = new WMWorkspaceMedia[sources.Count];
        var itemUnits = new int[sources.Count];
        long totalUnits = 0;
        var completed = 0;
        var totalPossibleUnits = (double)(sources.Count * ItemProgressUnits);
        var trackProgress = progress is not null || detailedProgress is not null;

        void ReportItem(int index, int targetUnits, WMOperationStage stageKind, string message, int? completedOverride = null)
        {
            if (!trackProgress) return;
            var clamped = Math.Clamp(targetUnits, 0, ItemProgressUnits);
            var previous = Volatile.Read(ref itemUnits[index]);
            while (clamped > previous)
            {
                var observed = Interlocked.CompareExchange(ref itemUnits[index], clamped, previous);
                if (observed == previous)
                {
                    Interlocked.Add(ref totalUnits, clamped - previous);
                    break;
                }
                previous = observed;
            }

            var aggregate = Volatile.Read(ref totalUnits);
            var done = completedOverride ?? Volatile.Read(ref completed);
            var percentage = Math.Clamp(aggregate * 100d / totalPossibleUnits, 0, 100);
            detailedProgress?.Invoke(new WMImageImportProgress(done, sources.Count, percentage, stageKind, message));
            if (progress is not null)
            {
                var whole = Math.Min(sources.Count, (int)(aggregate / ItemProgressUnits));
                var remainder = whole >= sources.Count
                    ? 0d
                    : (aggregate % ItemProgressUnits) * 100d / ItemProgressUnits;
                progress.Report(new WMOperationProgress(
                    whole,
                    sources.Count,
                    message,
                    stageKind,
                    ItemPercentage: remainder));
            }
        }

        using var semaphore = new SemaphoreSlim(execution.MaxConcurrentImages, execution.MaxConcurrentImages);
        var tasks = sources.Select((source, index) => Task.Run(async () =>
        {
            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = displayName(source) ?? $"图片 {index + 1}";
                if (source is WMGalleryPhotoPreview.PreparedSource cached && cached.Take(sessionDirectory) is { } ready)
                {
                    stagedSources[index] = new WMStagedSource(ready.OriginalReference, ready.Artifact.FilePath, true);
                    output[index] = ready;
                }
                else
                {
                    ReportItem(index, 50, WMOperationStage.Staging, $"正在导入 {name}");
                    Action<double>? stageProgress = trackProgress
                        ? fraction => ReportItem(index, 50 + (int)Math.Round(Math.Clamp(fraction, 0, 1) * 170),
                            WMOperationStage.Staging, $"正在读取 {name}")
                        : null;
                    var staged = await stage(source, sourceDirectory, stageProgress, cancellationToken).ConfigureAwait(false);
                    stagedSources[index] = staged;
                    ReportItem(index, 220, WMOperationStage.Decoding, $"正在解码 {name}");
                    Action<int, WMOperationStage, string>? itemReporter = trackProgress
                        ? (units, stageKind, message) => ReportItem(index, units, stageKind, message)
                        : null;
                    output[index] = await ImportOneAsync(
                        staged, previewDirectory, execution.PreviewMaxEdge, name, itemReporter, cancellationToken).ConfigureAwait(false);
                }
                var done = Interlocked.Increment(ref completed);
                ReportItem(index, ItemProgressUnits,
                    done == sources.Count ? WMOperationStage.Completed : WMOperationStage.Processing,
                    $"已导入 {done}/{sources.Count}",
                    done);
            }
            finally
            {
                semaphore.Release();
            }
        })).ToArray();
        try
        {
            // Join every worker before removing the files it owns.
            await Task.WhenAll(tasks).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return output;
        }
        catch
        {
            foreach (var item in output.OfType<WMWorkspaceMedia>()) DeleteImportProducts(item.Artifact);
            foreach (var staged in stagedSources)
                if (staged is { OwnsLocalCopy: true }) TryDelete(staged.LocalPath);
            throw;
        }
    }

    internal static void DeleteUnpublishedStorageImports(IEnumerable<WMWorkspaceMedia> media)
    {
        foreach (var item in media)
        {
            DeleteImportProducts(item.Artifact);
            TryDelete(item.Artifact.FilePath);
        }
    }

    private static void DeleteImportProducts(WMImageArtifact artifact)
    {
        if (artifact.PreviewPath is { } preview) TryDelete(preview);
        if (artifact.LinearPreviewPath is { } linearPreview) TryDelete(linearPreview);
        if (artifact.HighPrecision is { } precision) TryDelete(precision.FilePath);
    }

    private static async Task<WMStagedSource> StageStorageSourceAsync(
        IWMPhotoImportSource source,
        string sourceDirectory,
        Action<double>? reportProgress,
        CancellationToken cancellationToken)
    {
        var extension = SafeExtension(source.DisplayName);
        var stagedPath = Path.Combine(sourceDirectory, $"{Guid.NewGuid():N}{extension}");
        var ownsCopy = false;
        try
        {
            // Close the exclusive writer before readers open the staged source.
            await using var input = await source.OpenReadAsync(cancellationToken).ConfigureAwait(false);
            await using var staged = new FileStream(stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            ownsCopy = true;
            if (reportProgress is not null && input.CanSeek && input.Length > 0)
            {
                var totalLength = input.Length;
                var buffer = new byte[Math.Min(256 * 1024, (int)Math.Max(16 * 1024, totalLength))];
                long copied = 0;
                var lastReported = 0d;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0) break;
                    await staged.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    copied += read;
                    var fraction = Math.Clamp((double)copied / totalLength, 0, 1);
                    if (fraction - lastReported >= 0.1 || fraction >= 1)
                    {
                        lastReported = fraction;
                        reportProgress(fraction);
                    }
                }
            }
            else
            {
                await input.CopyToAsync(staged, cancellationToken).ConfigureAwait(false);
                reportProgress?.Invoke(1);
            }
            await staged.FlushAsync(cancellationToken).ConfigureAwait(false);
            return new WMStagedSource(source.LocalPath ?? source.DisplayName, stagedPath, true);
        }
        catch
        {
            if (ownsCopy) TryDelete(stagedPath);
            throw;
        }
    }

    /// <summary>
    /// Stages poster inputs without creating preview proxies. The
    /// shared template renderer is the sole pixel decoder for these hidden
    /// sources, so importing a collage cannot add an extra decode/scale/encode
    /// pass before the final template render.
    /// </summary>
    public async Task<IReadOnlyList<WMWorkspaceMedia>> ImportPosterSourcesAsync(
        IReadOnlyList<IWMPhotoImportSource> sources,
        string sessionDirectory,
        WMOperationExecutionOptions execution,
        CancellationToken cancellationToken = default)
    {
        if (sources.Count == 0) return [];
        var sourceDirectory = Path.Combine(sessionDirectory, "sources");
        Directory.CreateDirectory(sourceDirectory);
        var output = new WMWorkspaceMedia[sources.Count];
        using var semaphore = new SemaphoreSlim(execution.MaxConcurrentImages, execution.MaxConcurrentImages);
        var tasks = sources.Select(async (source, index) =>
        {
            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                output[index] = await StagePosterSourceAsync(
                    source, sourceDirectory, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                semaphore.Release();
            }
        }).ToArray();
        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
            return output;
        }
        catch
        {
            DeleteStagedPosterSources(output.OfType<WMWorkspaceMedia>());
            throw;
        }
    }

    internal static void DeleteStagedPosterSources(IEnumerable<WMWorkspaceMedia> sources)
    {
        foreach (var source in sources) TryDelete(source.Artifact.FilePath);
    }

    private async Task<WMWorkspaceMedia> StagePosterSourceAsync(
        IWMPhotoImportSource source,
        string sourceDirectory,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var extension = SafeExtension(source.DisplayName);
        if (RawExtensions.Contains(extension))
            throw new NotSupportedException("海报素材暂不支持 RAW 输入，请先转换为 JPEG、PNG 或 WebP。");
        var staged = await StageStorageSourceAsync(source, sourceDirectory, reportProgress: null, cancellationToken).ConfigureAwait(false);
        var stagedPath = staged.LocalPath;
        try
        {
            string contentHash;
            await using (var stream = new FileStream(
                             stagedPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                             1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                contentHash = Convert.ToHexString(
                    await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
            }

            int width;
            int height;
            using (var codec = WMImageBitmap.OpenCodec(stagedPath)
                               ?? throw new InvalidDataException($"无法读取海报素材：{source.DisplayName}"))
            {
                var swap = codec.EncodedOrigin is SKEncodedOrigin.LeftTop
                    or SKEncodedOrigin.RightTop
                    or SKEncodedOrigin.LeftBottom
                    or SKEncodedOrigin.RightBottom;
                width = swap ? codec.Info.Height : codec.Info.Width;
                height = swap ? codec.Info.Width : codec.Info.Height;
            }

            var metadataResult = await metadataReader.ReadAsync(stagedPath, cancellationToken).ConfigureAwait(false);
            var info = new FileInfo(stagedPath);
            var orientation = metadataResult.Metadata.Orientation ?? 1;
            var colorSpace = metadataResult.Metadata.ColorSpace ?? "sRGB";
            var fingerprintMaterial = $"{contentHash}|{orientation}|{colorSpace}|{WMColorPipelineVersion.Current}";
            var fingerprint = new WMSourceFingerprint
            {
                StableId = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(fingerprintMaterial))),
                FileIdentity = Path.GetFullPath(stagedPath),
                ContentHash = contentHash,
                Length = info.Length,
                LastWriteTimeUtcTicks = info.LastWriteTimeUtc.Ticks,
                Orientation = orientation,
                IccHash = colorSpace,
                PipelineVersion = WMColorPipelineVersion.Current
            };
            var artifact = new WMImageArtifact
            {
                Id = Guid.NewGuid().ToString("N"),
                FilePath = stagedPath,
                PreviewPath = stagedPath,
                SourceOperation = WMImageOperationKind.Source,
                Width = width,
                Height = height,
                Exif = metadataResult.ToCompatibilityExifDictionary(),
                Metadata = metadataResult.Metadata,
                ContentHash = contentHash,
                SourceFingerprint = fingerprint
            };
            return new WMWorkspaceMedia
            {
                Id = Guid.NewGuid().ToString("N"),
                DisplayName = source.DisplayName,
                OriginalReference = source.DisplayName,
                Artifact = artifact,
                IsSelected = false
            };
        }
        catch
        {
            TryDelete(stagedPath);
            throw;
        }
    }

    private async Task<WMWorkspaceMedia> ImportOneAsync(
        WMStagedSource staged,
        string previewDirectory,
        int previewMaxEdge,
        string displayName,
        Action<int, WMOperationStage, string>? reportItem,
        CancellationToken cancellationToken)
    {
        var mediaId = Guid.NewGuid().ToString("N");
        var previewPath = Path.Combine(previewDirectory, $"{mediaId}.png");
        string? linearPreviewPath = null;
        WMRawColorMetadata? rawColorMetadata = null;
        var highPrecisionDirectory = Path.Combine(
            Directory.GetParent(previewDirectory)?.FullName ?? previewDirectory,
            "artifacts",
            "source");
        var highPrecisionPath = Path.Combine(highPrecisionDirectory, $"{mediaId}.wm16");
        WMHighPrecisionArtifact? highPrecision = null;
        var metadataTask = metadataReader.ReadAsync(staged.LocalPath, cancellationToken);
        try
        {
            string contentHash;
            await using (var stream = new FileStream(
                             staged.LocalPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                             1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                contentHash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
            }
            reportItem?.Invoke(340, WMOperationStage.Decoding, $"正在解码 {displayName}");

            int width;
            int height;
            if (IsRaw(staged.LocalPath))
            {
                if (photoDecoder is null)
                    throw new PlatformNotSupportedException("当前宿主未注册 RAW 解码能力。");
                Directory.CreateDirectory(highPrecisionDirectory);
                WMPhotoDecodeResult decoded;
                using (metrics.Measure(WMWorkspaceMetricStage.Decode))
                {
                    decoded = await photoDecoder.DecodeAsync(
                        staged.LocalPath,
                        highPrecisionPath,
                        new WMPhotoDecodeOptions(TileHeight: 128, CameraLinear: true),
                        cancellationToken).ConfigureAwait(false);
                }
                if (decoded.Status != WMImagingResultStatus.Success
                    || string.IsNullOrWhiteSpace(decoded.LinearArtifactPath)
                    || !File.Exists(decoded.LinearArtifactPath))
                    throw new PlatformNotSupportedException(decoded.Error ?? "当前设备无法解码这张 RAW 图片。");
                reportItem?.Invoke(660, WMOperationStage.Processing, $"正在生成预览 {displayName}");
                width = decoded.Width;
                height = decoded.Height;
                highPrecisionPath = decoded.LinearArtifactPath;
                using var reader = new WM16FileReader(highPrecisionPath);
                rawColorMetadata = reader.RawColorMetadata ?? decoded.RawColorMetadata;
                if (reader.ColorSpace == WMWorkingColorSpace.CameraLinear)
                {
                    linearPreviewPath = Path.Combine(previewDirectory, $"{mediaId}.wm16");
                    using (metrics.Measure(WMWorkspaceMetricStage.Scale))
                        WMHighPrecisionImage.DownsampleToWm16(reader, linearPreviewPath, previewMaxEdge, cancellationToken);
                    reportItem?.Invoke(780, WMOperationStage.Encoding, $"正在应用默认相机配置生成预览 {displayName}");
                    using var profiled = WMHighPrecisionColorPipeline.RenderCameraLinearWm16ToSrgb(
                        linearPreviewPath, WMCameraProfiles.DefaultRawProfileId, null, null, null, cancellationToken);
                    using (metrics.Measure(WMWorkspaceMetricStage.Encode))
                    using (var image = SKImage.FromBitmap(profiled))
                    using (var data = image.Encode(SKEncodedImageFormat.Png, 100)
                                      ?? throw new InvalidOperationException("无法编码 RAW 工作台预览代理。"))
                    using (var stream = new FileStream(previewPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        data.SaveTo(stream);
                        stream.Flush(true);
                    }
                }
                else
                {
                    Action<double>? linearProgress = reportItem is null
                        ? null
                        : fraction => reportItem(660 + (int)Math.Round(Math.Clamp(fraction, 0, 1) * 180),
                            WMOperationStage.Encoding, $"正在生成预览 {displayName}");
                    WriteLinearPreview(reader, previewPath, previewMaxEdge, metrics, linearProgress, cancellationToken);
                }
                reportItem?.Invoke(920, WMOperationStage.Processing, $"正在读取元数据 {displayName}");
                highPrecision = new WMHighPrecisionArtifact
                {
                    FilePath = highPrecisionPath,
                    Width = reader.Width,
                    Height = reader.Height,
                    Channels = reader.Channels,
                    ColorSpace = reader.ColorSpace,
                    ContentHash = contentHash
                };
            }
            else
            {
                using (metrics.Measure(WMWorkspaceMetricStage.Decode))
                using (var codec = WMImageBitmap.OpenCodec(staged.LocalPath)
                                   ?? throw new InvalidOperationException($"无法读取图片：{Path.GetFileName(staged.OriginalReference)}"))
                using (var decoded = SKBitmap.Decode(codec)
                                   ?? throw new InvalidOperationException($"无法解码图片：{Path.GetFileName(staged.OriginalReference)}"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    reportItem?.Invoke(580, WMOperationStage.Processing, $"正在校正色彩 {displayName}");
                    var oriented = WatermarkHelper.AutoOrient(codec, decoded);
                    using var orientedOwner = ReferenceEquals(oriented, decoded) ? null : oriented;
                    using var normalized = WMImageBitmap.NormalizeToSrgb(oriented);
                    width = normalized.Width;
                    height = normalized.Height;
                    reportItem?.Invoke(680, WMOperationStage.Processing, $"正在生成预览 {displayName}");
                    var maximumEdge = Math.Clamp(previewMaxEdge, 320, 4096);
                    var scale = Math.Min(1f, maximumEdge / (float)Math.Max(width, height));
                    using var resized = scale < .9999f
                        ? ResizePreview(normalized, width, height, scale)
                        : normalized.Copy();
                    reportItem?.Invoke(800, WMOperationStage.Encoding, $"正在编码预览 {displayName}");

                    using (metrics.Measure(WMWorkspaceMetricStage.Encode))
                    using (var image = SKImage.FromBitmap(resized))
                    using (var data = image.Encode(SKEncodedImageFormat.Png, 100)
                                      ?? throw new InvalidOperationException("无法编码工作台预览代理。"))
                    await using (var file = new FileStream(
                                     previewPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                                     256 * 1024, FileOptions.Asynchronous))
                    {
                        data.SaveTo(file);
                        await file.FlushAsync(cancellationToken).ConfigureAwait(false);
                    }
                    reportItem?.Invoke(920, WMOperationStage.Processing, $"正在读取元数据 {displayName}");
                }
            }

            var metadataResult = await metadataTask.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var info = new FileInfo(staged.LocalPath);
            var orientation = metadataResult.Metadata.Orientation ?? 1;
            var colorSpace = metadataResult.Metadata.ColorSpace ?? "sRGB";
            var fingerprintMaterial = $"{contentHash}|{orientation}|{colorSpace}|{WMColorPipelineVersion.Current}";
            var fingerprint = new WMSourceFingerprint
            {
                StableId = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(fingerprintMaterial))),
                FileIdentity = Path.GetFullPath(staged.LocalPath),
                ContentHash = contentHash,
                Length = info.Length,
                LastWriteTimeUtcTicks = info.LastWriteTimeUtc.Ticks,
                Orientation = orientation,
                IccHash = colorSpace,
                PipelineVersion = WMColorPipelineVersion.Current
            };
            var artifact = new WMImageArtifact
            {
                Id = Guid.NewGuid().ToString("N"),
                FilePath = staged.LocalPath,
                PreviewPath = previewPath,
                LinearPreviewPath = linearPreviewPath,
                SourceOperation = WMImageOperationKind.Source,
                Width = width,
                Height = height,
                Exif = metadataResult.ToCompatibilityExifDictionary(),
                Metadata = metadataResult.Metadata,
                HighPrecision = highPrecision,
                RawColorMetadata = rawColorMetadata,
                ContentHash = contentHash,
                SourceFingerprint = fingerprint
            };
            return new WMWorkspaceMedia
            {
                Id = mediaId,
                DisplayName = Path.GetFileName(staged.OriginalReference),
                OriginalReference = staged.OriginalReference,
                Artifact = artifact
            };
        }
        catch
        {
            // The reader can still hold the staged file after a decode or copy error.
            try { await metadataTask.ConfigureAwait(false); } catch { }
            TryDelete(previewPath);
            if (linearPreviewPath is not null) TryDelete(linearPreviewPath);
            TryDelete(highPrecisionPath);
            throw;
        }
    }

    private static string SafeExtension(string displayName)
    {
        var extension = Path.GetExtension(displayName).ToLowerInvariant();
        if (extension.Length is < 2 or > 10
            || extension.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '.'))
            return ".img";
        return extension;
    }

    private SKBitmap ResizePreview(SKBitmap source, int width, int height, float scale)
    {
        using (metrics.Measure(WMWorkspaceMetricStage.Scale))
        {
            return source.Resize(
                       new SKImageInfo(
                           Math.Max(1, (int)Math.Round(width * scale)),
                           Math.Max(1, (int)Math.Round(height * scale)),
                           SKColorType.Bgra8888,
                           SKAlphaType.Premul,
                           SKColorSpace.CreateSrgb()),
                       SKFilterQuality.High)
                   ?? throw new InvalidOperationException("无法生成工作台预览代理。");
        }
    }

    private static void WriteLinearPreview(
        WM16FileReader source,
        string path,
        int previewMaxEdge,
        IWMWorkspacePerformanceCounters metrics,
        Action<double>? reportProgress,
        CancellationToken cancellationToken)
    {
        var maximumEdge = Math.Clamp(previewMaxEdge, 320, 4096);
        var scale = Math.Min(1d, maximumEdge / (double)Math.Max(source.Width, source.Height));
        var width = Math.Max(1, (int)Math.Round(source.Width * scale));
        var height = Math.Max(1, (int)Math.Round(source.Height * scale));
        var pixels = new byte[checked(width * height * 4)];
        using (metrics.Measure(WMWorkspaceMetricStage.Scale))
        {
            var cachedTileIndex = -1;
            WMLinearTile? tile = null;
            var lastReported = 0d;
            for (var y = 0; y < height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sourceY = Math.Min(source.Height - 1, (int)(y / scale));
                var tileIndex = Math.Min(source.TileCount - 1, sourceY / source.TileHeight);
                if (tileIndex != cachedTileIndex)
                {
                    tile = source.ReadTile(tileIndex, cancellationToken);
                    cachedTileIndex = tileIndex;
                }
                var localY = sourceY - tile!.RowStart;
                for (var x = 0; x < width; x++)
                {
                    var sourceX = Math.Min(source.Width - 1, (int)(x / scale));
                    var sample = (localY * source.Width + sourceX) * source.Channels;
                    var pixel = (y * width + x) * 4;
                    pixels[pixel] = ToSrgbByte(tile.Samples[sample + 2]);
                    pixels[pixel + 1] = ToSrgbByte(tile.Samples[sample + 1]);
                    pixels[pixel + 2] = ToSrgbByte(tile.Samples[sample]);
                    pixels[pixel + 3] = source.Channels == 4
                        ? (byte)(tile.Samples[sample + 3] >> 8)
                        : (byte)255;
                }
                if (reportProgress is not null)
                {
                    var fraction = (y + 1d) / height;
                    if (fraction - lastReported >= 0.1 || y + 1 == height)
                    {
                        lastReported = fraction;
                        reportProgress(fraction);
                    }
                }
            }
        }

        using var bitmap = new SKBitmap(new SKImageInfo(
            width,
            height,
            SKColorType.Bgra8888,
            SKAlphaType.Unpremul,
            SKColorSpace.CreateSrgb()));
        Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        using (metrics.Measure(WMWorkspaceMetricStage.Encode))
        using (var image = SKImage.FromBitmap(bitmap))
        using (var data = image.Encode(SKEncodedImageFormat.Png, 100)
                          ?? throw new InvalidOperationException("无法编码 RAW 工作台预览代理。"))
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            data.SaveTo(stream);
            stream.Flush(true);
        }
    }

    private static byte ToSrgbByte(ushort sample) => (byte)Math.Clamp(
        (int)Math.Round(WMHighPrecisionImage.LinearToSrgb(sample / 65535f) * 255f),
        0,
        255);

    public static bool IsRaw(string path) => RawExtensions.Contains(Path.GetExtension(path));

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
