#nullable enable

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SkiaSharp;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

/// <summary>
/// Thread-safe, zero-copy reference-counted handle to an immutable pre-template proxy
/// <see cref="SKBitmap"/> (after Crop / pre-template ColorGrade, before Template) and its EXIF.
/// </summary>
public sealed class WMPreTemplateProxy : IDisposable
{
    private readonly SharedEntry entry;
    private int disposed;

    internal WMPreTemplateProxy(SharedEntry entry)
    {
        this.entry = entry;
    }

    public string Fingerprint => entry.Fingerprint;
    public SKBitmap Bitmap => entry.Bitmap;
    public IReadOnlyDictionary<string, string> Exif => entry.Exif;
    public int SourceWidth => entry.SourceWidth;
    public int SourceHeight => entry.SourceHeight;

    public WMPreTemplateProxy Retain()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        entry.AddRef();
        return new WMPreTemplateProxy(entry);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        entry.Release();
    }

    internal sealed class SharedEntry
    {
        private int refCount = 1;
        public string Fingerprint { get; }
        public SKBitmap Bitmap { get; }
        public IReadOnlyDictionary<string, string> Exif { get; }
        public int SourceWidth { get; }
        public int SourceHeight { get; }

        public SharedEntry(
            string fingerprint,
            SKBitmap bitmap,
            IReadOnlyDictionary<string, string> exif,
            int sourceWidth,
            int sourceHeight)
        {
            bitmap.SetImmutable();
            Fingerprint = fingerprint;
            Bitmap = bitmap;
            Exif = exif;
            SourceWidth = sourceWidth;
            SourceHeight = sourceHeight;
        }

        public void AddRef()
        {
            if (Interlocked.Increment(ref refCount) <= 1)
                throw new ObjectDisposedException(nameof(WMPreTemplateProxy));
        }

        public void Release()
        {
            if (Interlocked.Decrement(ref refCount) == 0)
                Bitmap.Dispose();
        }
    }
}

/// <summary>
/// Executes the interactive operation graph in memory. A template followed by
/// color grading shares one decoded proxy and produces one encoded preview.
/// </summary>
public sealed class WMWorkspacePreviewService(
    IWMTemplateRenderer templateRenderer,
    WMColorGradeOperationProcessor? colorProcessor,
    IWMProcessingScheduler scheduler,
    IWMExecutionProfileProvider executionProfiles,
    IWMWorkspacePerformanceCounters metrics,
    IWMArtifactCache? persistentCache = null)
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> cacheLocks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> proxyLocks = new(StringComparer.Ordinal);
    private readonly IWMArtifactCache artifactCache = persistentCache ?? new WMArtifactCache();
    private readonly object sceneCacheGate = new();
    private readonly Dictionary<string, (WMRetainedSceneSnapshot Snapshot, long Sequence)> sceneSnapshots = new(StringComparer.Ordinal);
    private long sceneSnapshotSequence;
    private const int MaxRetainedSceneSnapshots = 6;
    private readonly object proxyCacheGate = new();
    private readonly Dictionary<string, (WMPreTemplateProxy.SharedEntry Entry, long Sequence)> preTemplateProxies = new(StringComparer.Ordinal);
    private long proxySequence;
    private const int MaxRetainedPreTemplateProxies = 4;

    public WMNativeScenePresentation? TryAcquireScenePresentation(string? fingerprint)
    {
        if (string.IsNullOrWhiteSpace(fingerprint)) return null;
        lock (sceneCacheGate)
        {
            if (!sceneSnapshots.TryGetValue(fingerprint, out var entry)) return null;
            sceneSnapshots[fingerprint] = (entry.Snapshot, ++sceneSnapshotSequence);
            return entry.Snapshot.TryCreatePresentation();
        }
    }

    private void StoreSceneSnapshot(string fingerprint, WMRetainedSceneSnapshot? snapshot)
    {
        if (snapshot is null) return;
        WMRetainedSceneSnapshot? replaced = null;
        WMRetainedSceneSnapshot? evicted = null;
        lock (sceneCacheGate)
        {
            if (sceneSnapshots.TryGetValue(fingerprint, out var existing))
                replaced = existing.Snapshot;
            sceneSnapshots[fingerprint] = (snapshot, ++sceneSnapshotSequence);
            while (sceneSnapshots.Count > MaxRetainedSceneSnapshots)
            {
                var oldest = sceneSnapshots.MinBy(pair => pair.Value.Sequence);
                if (oldest.Key is null) break;
                sceneSnapshots.Remove(oldest.Key);
                evicted = oldest.Value.Snapshot;
                evicted.Dispose();
                evicted = null;
            }
        }
        replaced?.Dispose();
    }

    public string CreatePreTemplateFingerprint(WMCompiledRenderPlan plan, int maximumEdge)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var sb = new StringBuilder(256);
        sb.Append("pre-template-v1|")
          .Append(plan.BaseArtifact.Id).Append('|')
          .Append(plan.BaseArtifact.PreviewPath ?? plan.BaseArtifact.FilePath).Append('|')
          .Append(plan.BaseArtifact.Width).Append('x').Append(plan.BaseArtifact.Height).Append('|')
          .Append(maximumEdge).Append('|')
          .Append(plan.PipelineVersion);
        foreach (var step in plan.Steps)
        {
            if (step.Operation.Kind == WMImageOperationKind.Template) break;
            sb.Append('|').Append((int)step.Operation.Kind).Append(':').Append(step.Operation.ParametersJson);
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    private WMPreTemplateProxy? TryAcquireCachedProxy(string fingerprint)
    {
        lock (proxyCacheGate)
        {
            if (!preTemplateProxies.TryGetValue(fingerprint, out var cached))
                return null;
            preTemplateProxies[fingerprint] = (cached.Entry, ++proxySequence);
            cached.Entry.AddRef();
            return new WMPreTemplateProxy(cached.Entry);
        }
    }

    private WMPreTemplateProxy StoreCachedProxy(WMPreTemplateProxy.SharedEntry entry)
    {
        WMPreTemplateProxy.SharedEntry? replaced = null;
        List<WMPreTemplateProxy.SharedEntry>? evicted = null;
        WMPreTemplateProxy handle;
        lock (proxyCacheGate)
        {
            if (preTemplateProxies.TryGetValue(entry.Fingerprint, out var existing))
                replaced = existing.Entry;
            preTemplateProxies[entry.Fingerprint] = (entry, ++proxySequence);
            entry.AddRef();
            handle = new WMPreTemplateProxy(entry);
            while (preTemplateProxies.Count > MaxRetainedPreTemplateProxies)
            {
                var oldest = preTemplateProxies.MinBy(pair => pair.Value.Sequence);
                if (oldest.Key is null) break;
                preTemplateProxies.Remove(oldest.Key);
                (evicted ??= []).Add(oldest.Value.Entry);
            }
        }
        replaced?.Release();
        if (evicted is not null)
        {
            foreach (var item in evicted) item.Release();
        }
        return handle;
    }

    /// <summary>
    /// Acquires an immutable in-memory proxy bitmap representing the photo immediately BEFORE
    /// any template operation (after Decode, Resize, Crop, and pre-template ColorGrade).
    /// Used by <see cref="WMComponentDesignEngine"/> so design-time editing always has live
    /// per-component layers even on disk-cache hits, reopened sessions, or V1 templates.
    /// </summary>
    public async Task<WMPreTemplateProxy> AcquirePreTemplateProxyAsync(
        WMCompiledRenderPlan plan,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var execution = executionProfiles.GetInteractiveProfile().Normalize();
        var maximumEdge = plan.Target.MaximumLongEdge ?? execution.PreviewMaxEdge;
        var fingerprint = CreatePreTemplateFingerprint(plan, maximumEdge);
        if (TryAcquireCachedProxy(fingerprint) is { } hit)
            return hit;

        var gateLock = proxyLocks.GetOrAdd(fingerprint, _ => new SemaphoreSlim(1, 1));
        await gateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (TryAcquireCachedProxy(fingerprint) is { } secondHit)
                return secondHit;

            var sourcePath = plan.BaseArtifact.PreviewPath is { Length: > 0 } proxyPath && File.Exists(proxyPath)
                ? proxyPath
                : plan.BaseArtifact.FilePath;
            var estimatedMemory = Math.Max(
                32L * 1024 * 1024,
                (long)Math.Max(1, maximumEdge) * Math.Max(1, maximumEdge) * 16L);

            var entry = await scheduler.RunAsync(
                parallelOptions => RenderPreTemplateProxy(
                    sourcePath, plan, fingerprint, maximumEdge, parallelOptions, cancellationToken),
                execution,
                estimatedMemory,
                cancellationToken).ConfigureAwait(false);

            return StoreCachedProxy(entry);
        }
        finally
        {
            gateLock.Release();
        }
    }

    private WMPreTemplateProxy.SharedEntry RenderPreTemplateProxy(
        string sourcePath,
        WMCompiledRenderPlan plan,
        string fingerprint,
        int maximumEdge,
        ParallelOptions parallelOptions,
        CancellationToken cancellationToken)
    {
        SKBitmap current;
        using (metrics.Measure(WMWorkspaceMetricStage.Decode))
        using (var codec = WMImageBitmap.OpenCodec(sourcePath)
                           ?? throw new InvalidOperationException($"无法读取图片：{Path.GetFileName(sourcePath)}"))
        using (var decoded = SKBitmap.Decode(codec)
                             ?? throw new InvalidOperationException($"无法解码图片：{Path.GetFileName(sourcePath)}"))
        {
            var oriented = WatermarkHelper.AutoOrient(codec, decoded);
            using var orientedOwner = ReferenceEquals(oriented, decoded) ? null : oriented;
            current = WMImageBitmap.NormalizeToSrgb(oriented);
        }

        var hasCrop = plan.Steps.FirstOrDefault()?.Operation.Kind == WMImageOperationKind.Crop;
        var prepared = hasCrop ? current : ResizeIfNeeded(current, maximumEdge);
        if (!ReferenceEquals(prepared, current))
        {
            current.Dispose();
            current = prepared;
        }

        var transferred = false;
        try
        {
            using (metrics.Measure(WMWorkspaceMetricStage.Replay))
            {
                foreach (var step in plan.Steps)
                {
                    if (step.Operation.Kind == WMImageOperationKind.Template) break;
                    cancellationToken.ThrowIfCancellationRequested();
                    parallelOptions.CancellationToken.ThrowIfCancellationRequested();
                    SKBitmap next;
                    if (step.Operation.Kind == WMImageOperationKind.Crop)
                    {
                        var settings = (WMCropSettings)WMFullResolutionRenderPipeline.DeserializeSettings(
                            step.Operation, plan.BaseArtifact);
                        using (metrics.Measure(WMWorkspaceMetricStage.Crop))
                            next = WMCropProcessor.Apply(current, settings, maximumEdge);
                    }
                    else if (step.Operation.Kind == WMImageOperationKind.ColorGrade)
                    {
                        var recipe = JsonSerializer.Deserialize(step.Operation.ParametersJson, WMImageJsonContext.Default.WMColorRecipe)
                                     ?? throw new InvalidOperationException("无法恢复调色参数。");
                        next = (colorProcessor ?? throw new InvalidOperationException("当前工作台未启用调色。")).ApplyToBitmap(
                            current, plan.ColorInputArtifact, recipe, parallelOptions);
                    }
                    else
                    {
                        throw new InvalidOperationException($"稳定预览不支持操作 {step.Operation.Kind}。");
                    }
                    current.Dispose();
                    current = next;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            var exif = ReadArtifactExif(plan.BaseArtifact);
            var entry = new WMPreTemplateProxy.SharedEntry(
                fingerprint,
                current,
                exif,
                current.Width,
                current.Height);
            transferred = true;
            return entry;
        }
        finally
        {
            if (!transferred) current.Dispose();
        }
    }

    private static IReadOnlyDictionary<string, string> ReadArtifactExif(WMImageArtifact artifact)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(artifact.FilePath) && File.Exists(artifact.FilePath))
                return ExifHelper.ReadImage(artifact.FilePath);
        }
        catch { }
        return new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public Task<string> CreateFingerprintAsync(
        WMCompiledRenderPlan plan,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        cancellationToken.ThrowIfCancellationRequested();
        var material = $"workspace-preview-v5|{plan.GraphFingerprint}|{plan.Target.MaximumLongEdge}|"
                       + $"{plan.PipelineVersion}|png|100";
        return Task.FromResult(Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(material))));
    }

    public async Task<WMWorkspacePreview> RenderAsync(
        WMCompiledRenderPlan plan,
        long version,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var fingerprint = await CreateFingerprintAsync(plan, cancellationToken).ConfigureAwait(false);
        if (plan.Steps.Count == 0)
        {
            var preview = plan.BaseArtifact.PreviewPath ?? plan.BaseArtifact.FilePath;
            return new WMWorkspacePreview(
                version, fingerprint, preview, MimeFromPath(preview),
                plan.BaseArtifact.Width, plan.BaseArtifact.Height, CacheHit: true);
        }

        var sessionDirectory = ResolveSessionDirectory(plan.BaseArtifact);
        var execution = executionProfiles.GetInteractiveProfile().Normalize();
        var maximumEdge = plan.Target.MaximumLongEdge ?? execution.PreviewMaxEdge;
        var outputDirectory = Path.Combine(sessionDirectory, "operations", "compiled-preview");
        Directory.CreateDirectory(outputDirectory);
        var outputPath = Path.Combine(outputDirectory, $"{fingerprint}.png");
        var cacheLock = cacheLocks.GetOrAdd(outputPath, _ => new SemaphoreSlim(1, 1));
        await cacheLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var cached = await artifactCache.TryGetAsync(
                sessionDirectory, fingerprint, cancellationToken).ConfigureAwait(false);
            if (cached is not null && TryReadCachedSize(cached.FilePath, out var width, out var height))
            {
                var expectsLayout = plan.Steps.Any(step => step.Operation.Kind == WMImageOperationKind.Template);
                var cachedLayout = ReadLayout(cached.FilePath);
                if (!expectsLayout || cachedLayout is not null)
                    return new WMWorkspacePreview(
                        version, fingerprint, cached.FilePath, "image/png", width, height,
                        CacheHit: true, TemplateLayout: cachedLayout);
                TryDelete(cached.FilePath);
                TryDelete(LayoutPath(cached.FilePath));
            }

            var sourcePath = plan.BaseArtifact.PreviewPath is { Length: > 0 } proxy && File.Exists(proxy)
                ? proxy
                : plan.BaseArtifact.FilePath;
            var estimatedMemory = Math.Max(
                64L * 1024 * 1024,
                (long)Math.Max(1, maximumEdge) * Math.Max(1, maximumEdge) * 32L);
            var rendered = await scheduler.RunAsync(
                parallelOptions => RenderCompiledGraph(
                    sourcePath, plan, maximumEdge, parallelOptions, cancellationToken),
                execution,
                estimatedMemory,
                cancellationToken).ConfigureAwait(false);
            var temporary = outputPath + $".{Guid.NewGuid():N}.tmp";
            try
            {
                await using (var stream = new FileStream(
                                 temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                                 256 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await stream.WriteAsync(rendered.Bytes, cancellationToken).ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
                File.Move(temporary, outputPath, true);
            }
            finally
            {
                TryDelete(temporary);
            }
            if (rendered.TemplateLayout is not null)
                await WriteLayoutAsync(outputPath, rendered.TemplateLayout, cancellationToken).ConfigureAwait(false);
            StoreSceneSnapshot(fingerprint, rendered.SceneSnapshot);
            await artifactCache.CommitAsync(
                sessionDirectory,
                fingerprint,
                outputPath,
                execution.PreviewCacheBudgetBytes,
                cancellationToken).ConfigureAwait(false);
            return new WMWorkspacePreview(
                version, fingerprint, outputPath, "image/png", rendered.Width, rendered.Height,
                TemplateLayout: rendered.TemplateLayout);
        }
        catch
        {
            TryDelete(outputPath);
            TryDelete(LayoutPath(outputPath));
            throw;
        }
        finally
        {
            cacheLock.Release();
        }
    }

    private RenderedPreview RenderCompiledGraph(
        string sourcePath,
        WMCompiledRenderPlan plan,
        int maximumEdge,
        ParallelOptions parallelOptions,
        CancellationToken cancellationToken)
    {
        SKBitmap current;
        using (metrics.Measure(WMWorkspaceMetricStage.Decode))
        using (var codec = WMImageBitmap.OpenCodec(sourcePath)
                           ?? throw new InvalidOperationException($"无法读取图片：{Path.GetFileName(sourcePath)}"))
        using (var decoded = SKBitmap.Decode(codec)
                             ?? throw new InvalidOperationException($"无法解码图片：{Path.GetFileName(sourcePath)}"))
        {
            var oriented = WatermarkHelper.AutoOrient(codec, decoded);
            using var orientedOwner = ReferenceEquals(oriented, decoded) ? null : oriented;
            current = WMImageBitmap.NormalizeToSrgb(oriented);
        }
        var hasCrop = plan.Steps.FirstOrDefault()?.Operation.Kind == WMImageOperationKind.Crop;
        var prepared = hasCrop ? current : ResizeIfNeeded(current, maximumEdge);
        if (!ReferenceEquals(prepared, current))
        {
            current.Dispose();
            current = prepared;
        }
        WMTemplateLayoutSnapshot? templateLayout = null;
        WMRetainedSceneSnapshot? sceneSnapshot = null;
        var transferredSnapshot = false;
        try
        {
            using (metrics.Measure(WMWorkspaceMetricStage.Replay))
            {
                for (var stepIndex = 0; stepIndex < plan.Steps.Count; stepIndex++)
                {
                    var step = plan.Steps[stepIndex];
                    cancellationToken.ThrowIfCancellationRequested();
                    parallelOptions.CancellationToken.ThrowIfCancellationRequested();
                    SKBitmap next;
                    if (step.Operation.Kind == WMImageOperationKind.Crop)
                    {
                        var settings = (WMCropSettings)WMFullResolutionRenderPipeline.DeserializeSettings(
                            step.Operation, plan.BaseArtifact);
                        using (metrics.Measure(WMWorkspaceMetricStage.Crop))
                            next = WMCropProcessor.Apply(current, settings, maximumEdge);
                    }
                    else if (step.Operation.Kind == WMImageOperationKind.Template)
                    {
                        var preKey = CreatePreTemplateFingerprint(plan, maximumEdge);
                        if (TryAcquireCachedProxy(preKey) is { } existingProxy)
                        {
                            existingProxy.Dispose();
                        }
                        else if (current.Copy() is { } proxyCopy)
                        {
                            var proxyEntry = new WMPreTemplateProxy.SharedEntry(
                                preKey,
                                proxyCopy,
                                ReadArtifactExif(plan.BaseArtifact),
                                proxyCopy.Width,
                                proxyCopy.Height);
                            using var seeded = StoreCachedProxy(proxyEntry);
                        }
                        var settings = (WMTemplateOperationSettings)
                            WMFullResolutionRenderPipeline.DeserializeSettings(
                                step.Operation, plan.BaseArtifact);
                        var isFinalStep = stepIndex == plan.Steps.Count - 1;
                        var templateResult = templateRenderer.RenderBitmapWithLayout(
                            settings.Canvas, current, captureScenePresentation: isFinalStep, cancellationToken);
                        next = templateResult.Bitmap;
                        sceneSnapshot?.Dispose();
                        sceneSnapshot = templateResult.SceneSnapshot;
                        templateLayout = new WMTemplateLayoutSnapshot(
                            templateResult.CanvasWidth,
                            templateResult.CanvasHeight,
                            templateResult.ContentViewport,
                            templateResult.Bounds);
                    }
                    else if (step.Operation.Kind == WMImageOperationKind.ColorGrade)
                    {
                        var recipe = JsonSerializer.Deserialize(step.Operation.ParametersJson, WMImageJsonContext.Default.WMColorRecipe)
                                     ?? throw new InvalidOperationException("无法恢复调色参数。");
                        next = (colorProcessor ?? throw new InvalidOperationException("当前工作台未启用调色。")).ApplyToBitmap(
                            current, plan.ColorInputArtifact, recipe, parallelOptions);
                    }
                    else
                    {
                        throw new InvalidOperationException($"稳定预览不支持操作 {step.Operation.Kind}。");
                    }
                    current.Dispose();
                    current = next;
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            using (metrics.Measure(WMWorkspaceMetricStage.Encode))
            using (var image = SKImage.FromBitmap(current))
            using (var data = image.Encode(SKEncodedImageFormat.Png, 100)
                              ?? throw new InvalidOperationException("无法编码工作台预览。"))
            {
                var rendered = new RenderedPreview(data.ToArray(), current.Width, current.Height, templateLayout, sceneSnapshot);
                transferredSnapshot = true;
                return rendered;
            }
        }
        finally
        {
            if (!transferredSnapshot) sceneSnapshot?.Dispose();
            current.Dispose();
        }
    }

    private SKBitmap ResizeIfNeeded(SKBitmap source, int maximumEdge)
    {
        var edge = Math.Max(source.Width, source.Height);
        if (edge <= maximumEdge) return source;
        var scale = maximumEdge / (float)edge;
        using (metrics.Measure(WMWorkspaceMetricStage.Scale))
        {
            return source.Resize(
                       new SKImageInfo(
                           Math.Max(1, (int)Math.Round(source.Width * scale)),
                           Math.Max(1, (int)Math.Round(source.Height * scale)),
                           SKColorType.Bgra8888,
                           SKAlphaType.Premul,
                           SKColorSpace.CreateSrgb()),
                       SKFilterQuality.Medium)
                   ?? throw new InvalidOperationException("无法缩放工作台预览。");
        }
    }

    private static string ResolveSessionDirectory(WMImageArtifact artifact)
    {
        var path = artifact.PreviewPath ?? artifact.FilePath;
        var containingDirectory = Directory.GetParent(path)
                                  ?? throw new InvalidOperationException("素材路径没有有效目录。");
        return containingDirectory.Parent?.FullName ?? containingDirectory.FullName;
    }

    private static bool TryReadCachedSize(string path, out int width, out int height)
    {
        width = height = 0;
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length == 0) return false;
            using var codec = WMImageBitmap.OpenCodec(path);
            if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0) return false;
            width = codec.Info.Width;
            height = codec.Info.Height;
            return true;
        }
        catch
        {
            TryDelete(path);
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static string LayoutPath(string imagePath) => imagePath + ".layout.json";

    private static WMTemplateLayoutSnapshot? ReadLayout(string imagePath)
    {
        try
        {
            var path = LayoutPath(imagePath);
            return File.Exists(path)
                ? JsonSerializer.Deserialize(File.ReadAllText(path), WMWorkspaceOperationJsonContext.Default.WMTemplateLayoutSnapshot)
                : null;
        }
        catch { return null; }
    }

    private static async Task WriteLayoutAsync(
        string imagePath,
        WMTemplateLayoutSnapshot layout,
        CancellationToken cancellationToken)
    {
        var path = LayoutPath(imagePath);
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(
                temporary,
                JsonSerializer.Serialize(layout, WMWorkspaceOperationJsonContext.Default.WMTemplateLayoutSnapshot),
                cancellationToken).ConfigureAwait(false);
            File.Move(temporary, path, true);
        }
        finally { TryDelete(temporary); }
    }

    private static string MimeFromPath(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg"
    };

    private sealed record RenderedPreview(
        byte[] Bytes,
        int Width,
        int Height,
        WMTemplateLayoutSnapshot? TemplateLayout,
        WMRetainedSceneSnapshot? SceneSnapshot = null);
}
