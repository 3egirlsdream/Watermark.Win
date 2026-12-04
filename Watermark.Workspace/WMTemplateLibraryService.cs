#nullable enable

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Watermark.Editor;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public enum WMTemplateLoadState
{
    PreviewPending,
    Ready,
    Error
}

public sealed class WMTemplateLibraryEntry
{
    public required string Key { get; init; }
    public required string TemplateId { get; init; }
    public required string FolderPath { get; init; }
    public required string ConfigPath { get; init; }
    public required string Fingerprint { get; init; }
    public required WMCanvas Canvas { get; init; }
    public string PreviewPath { get; set; } = string.Empty;
    public string PreviewSrc { get; set; } = string.Empty;
    public WMTemplateLoadState LoadState { get; set; } = WMTemplateLoadState.PreviewPending;
    public string ErrorMessage { get; set; } = string.Empty;
    internal long PreviewVersion { get; init; }
    internal WMObjectUrlLease? PreviewLease { get; set; }

    public WMTemplateList ToTemplateList() => new()
    {
        ID = TemplateId,
        Path = ConfigPath,
        Canvas = Canvas,
        Src = PreviewSrc
    };
}

/// <summary>
/// Incremental local template index. Configurations are published immediately;
/// one background worker fills fingerprinted disk previews and Blob leases.
/// </summary>
public class WMTemplateLibraryService : IAsyncDisposable
{
    private const int PreviewPipelineVersion = 7;
    private const string PreviewMimeType = "image/jpeg";
    private readonly IWMWatermarkHelper helper;
    private readonly IWMObjectUrlRegistry objectUrls;
    private readonly IWMWorkspacePerformanceCounters metrics;
    private readonly SemaphoreSlim refreshLock = new(1, 1);
    private readonly Dictionary<string, WMTemplateLibraryEntry> entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> invalidated = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> previewQueue = new();
    private readonly HashSet<string> queued = new(StringComparer.OrdinalIgnoreCase);
    private readonly object queueGate = new();
    private readonly string previewRoot;
    private readonly string templatesRoot;
    private readonly bool previewsOnDemand;
    private bool workerRunning;
    private bool workerPaused;
    private string? activePreviewKey;
    private CancellationTokenSource workerCancellation = new();
    private Task? workerTask;
    private long nextPreviewVersion;
    private bool disposed;

    public WMTemplateLibraryService(
        IWMWatermarkHelper helper,
        IWMObjectUrlRegistry objectUrls,
        IWMWorkspacePerformanceCounters metrics,
        string? templatesRoot = null,
        string? cacheRoot = null,
        bool previewsOnDemand = false)
    {
        this.helper = helper;
        this.objectUrls = objectUrls;
        this.metrics = metrics;
        this.previewsOnDemand = previewsOnDemand;
        this.templatesRoot = templatesRoot ?? Global.AppPath.TemplatesFolder;
        previewRoot = cacheRoot ?? Path.Combine(Global.AppPath.BasePath, "Cache", "template-previews");
    }

    public event Action Changed = delegate { };
    internal string TemplatesRoot => templatesRoot;
    internal string PreviewRoot => previewRoot;

    internal string? FolderNameForConfig(string configPath)
    {
        if (!string.Equals(Path.GetFileName(configPath), "config.json", StringComparison.OrdinalIgnoreCase)) return null;
        var directory = Path.GetDirectoryName(Path.GetFullPath(configPath))!;
        var relative = Path.GetRelativePath(templatesRoot, directory);
        return relative is not ("." or "..") && !Path.IsPathRooted(relative) && Path.GetFileName(relative) == relative
            ? relative : null;
    }

    internal async Task<string> ResolveCurrentPackageFolderAsync(string templateId, CancellationToken token)
    {
        var standard = Path.GetFullPath(Path.Combine(templatesRoot, templateId));
        string? matchingFolder = null;
        var standardContainsAnotherTemplate = false;
        await foreach (var (folder, id) in EnumerateCurrentPackageIdsAsync(token).ConfigureAwait(false))
        {
            if (string.Equals(id, templateId, StringComparison.OrdinalIgnoreCase))
            {
                if (matchingFolder is not null)
                    throw new IOException("本地存在多个相同标识的模板，无法确认覆盖位置。");
                matchingFolder = folder;
            }
            else if (Path.GetRelativePath(standard, folder) == ".")
                standardContainsAnotherTemplate = true;
        }

        if (matchingFolder is not null) return matchingFolder;
        if (standardContainsAnotherTemplate)
            throw new IOException("模板保存目录已被其他模板占用。");
        return standard;
    }

    internal async Task<bool> HasCurrentPackageAsync(string templateId, CancellationToken token)
    {
        await foreach (var (_, id) in EnumerateCurrentPackageIdsAsync(token).ConfigureAwait(false))
            if (string.Equals(id, templateId, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private async IAsyncEnumerable<(string Folder, string Id)> EnumerateCurrentPackageIdsAsync(
        [EnumeratorCancellation] CancellationToken token)
    {
        var root = Path.GetFullPath(templatesRoot);
        if (!Directory.Exists(root)) yield break;

        // The preview index may predate a package copied or renamed in Explorer.
        foreach (var folder in EnumeratePackageFolders(root))
        {
            token.ThrowIfCancellationRequested();
            var id = await ReadPackageIdAsync(Path.Combine(folder.FullName, "config.json"), token).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(id)) yield return (folder.FullName, id);
        }
    }

    private static async Task<string?> ReadPackageIdAsync(string config, CancellationToken token)
    {
        try
        {
            await using var stream = new FileStream(config, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var package = await WMTemplateJson.ParseDocumentAsync(stream, token).ConfigureAwait(false);
            return WMTemplateJson.ReadId(package.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    public IReadOnlyList<WMTemplateList> Templates
    {
        get
        {
            lock (entries)
            {
                return entries.Values
                    .OrderBy(item => item.Canvas.CanvasSizing.Mode)
                    .ThenBy(item => WMPosterAssetSlots.OrderedPhotoSlots(item.Canvas).Count)
                    .ThenBy(item => item.Canvas.Name)
                    .Select(item => item.ToTemplateList())
                    .ToArray();
            }
        }
    }

    public WMTemplateList? FindPackage(string? templateId, string? libraryFolder)
    {
        if (templateId is null) return null;
        lock (entries)
        {
            if (libraryFolder is not null)
                return entries.TryGetValue(libraryFolder, out var entry) && entry.TemplateId == templateId
                    ? entry.ToTemplateList() : null;

            // Older workspaces stored the ID alone. It identifies a package only when unique.
            WMTemplateLibraryEntry? match = null;
            foreach (var candidate in entries.Values)
            {
                if (candidate.TemplateId != templateId) continue;
                if (match is not null) return null;
                match = candidate;
            }
            return match?.ToTemplateList();
        }
    }

    public async Task<IReadOnlyList<WMTemplateList>> GetOrRefreshAsync(
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        if (force) await ForceReloadAsync(cancellationToken).ConfigureAwait(false);
        else await RefreshChangedAsync(cancellationToken).ConfigureAwait(false);
        return Templates;
    }

    public async Task ForceReloadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        await refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            await PauseWorkerAsync().ConfigureAwait(false);
            ClearQueue();
            WMTemplateLibraryEntry[] previous;
            lock (entries)
            {
                previous = entries.Values.ToArray();
                entries.Clear();
            }
            foreach (var entry in previous)
                await ReleaseEntryLeaseAsync(entry).ConfigureAwait(false);
            invalidated.Clear();
            await RefreshCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (queueGate) workerPaused = false;
            refreshLock.Release();
            StartWorker();
        }
    }

    /// <summary>Drain preview readers before an atomic template directory update, then refresh the same index.</summary>
    public async Task UpdateFilesAsync(Func<CancellationToken, Task> update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        ObjectDisposedException.ThrowIf(disposed, this);
        await refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            await PauseWorkerAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await update(cancellationToken).ConfigureAwait(false);
            await RefreshCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (queueGate) workerPaused = false;
            refreshLock.Release();
            StartWorker();
        }
    }

    private async Task PauseWorkerAsync()
    {
        lock (queueGate)
        {
            workerPaused = true;
            // The worker already dequeued this key. Resume its demand if the update fails,
            // is canceled, or changes another template; a ready/new entry is skipped normally.
            if (activePreviewKey is { } key && queued.Add(key)) previewQueue.Enqueue(key);
        }
        await StopWorkerAsync().ConfigureAwait(false);
    }

    public async Task RefreshChangedAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        await refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await RefreshCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            refreshLock.Release();
        }
        StartWorker();
    }

    public async Task<WMTemplateList?> RefreshTemplateAsync(string configPath, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var key = FolderNameForConfig(configPath) ?? throw new ArgumentException("配置文件不在模板库中。", nameof(configPath));
        await refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (File.Exists(configPath))
                return (await RefreshEntryAsync(key, Path.GetDirectoryName(configPath)!, cancellationToken).ConfigureAwait(false))?.ToTemplateList();
            await RemoveEntryAsync(key).ConfigureAwait(false);
            Changed.Invoke();
            return null;
        }
        finally
        {
            refreshLock.Release();
            StartWorker();
        }
    }

    public void Invalidate(string templateId)
    {
        if (!string.IsNullOrWhiteSpace(templateId)) invalidated.Add(templateId);
    }

    public Task EnsurePreviewAsync(string templateId)
    {
        string? key;
        lock (entries)
            key = entries.Values.FirstOrDefault(item => item.TemplateId == templateId)?.Key;
        if (key is not null)
        {
            QueuePreview(key);
            StartWorker();
        }
        return Task.CompletedTask;
    }

    /// <summary>Requests a visible native card by package path, including libraries with duplicate IDs.</summary>
    public void RequestPreview(string configPath)
    {
        if (disposed || FolderNameForConfig(configPath) is not { } key) return;
        lock (entries)
            if (!entries.TryGetValue(key, out var entry) || entry.LoadState != WMTemplateLoadState.PreviewPending) return;
        QueuePreview(key);
        StartWorker();
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        await refreshLock.WaitAsync().ConfigureAwait(false);
        try
        {
            ClearQueue();
            await StopWorkerAsync(recreate: false).ConfigureAwait(false);
            WMTemplateLibraryEntry[] snapshot;
            lock (entries) { snapshot = entries.Values.ToArray(); entries.Clear(); }
            foreach (var entry in snapshot) await ReleaseEntryLeaseAsync(entry).ConfigureAwait(false);
            workerCancellation.Dispose();
        }
        finally { refreshLock.Release(); }
    }

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(templatesRoot);
        Directory.CreateDirectory(previewRoot);
        var folders = EnumeratePackageFolders(templatesRoot)
            .ToDictionary(folder => folder.Name, StringComparer.OrdinalIgnoreCase);

        string[] removed;
        lock (entries) removed = entries.Keys.Except(folders.Keys, StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var key in removed)
            await RemoveEntryAsync(key).ConfigureAwait(false);

        foreach (var pair in folders.OrderBy(item => item.Key))
            await RefreshEntryAsync(pair.Key, pair.Value.FullName, cancellationToken).ConfigureAwait(false);
        Changed.Invoke();
    }

    private static IEnumerable<DirectoryInfo> EnumeratePackageFolders(string root) => new DirectoryInfo(root)
        .EnumerateDirectories()
        .Where(folder => !folder.Name.StartsWith(".", StringComparison.Ordinal)
            || !folder.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) && !folder.Name.EndsWith(".backup", StringComparison.OrdinalIgnoreCase))
        .Where(folder => File.Exists(Path.Combine(folder.FullName, "config.json")));

    private async Task RemoveEntryAsync(string key)
    {
        WMTemplateLibraryEntry? entry;
        lock (entries) entries.Remove(key, out entry);
        if (entry is not null) await ReleaseEntryLeaseAsync(entry).ConfigureAwait(false);
    }

    private async Task<WMTemplateLibraryEntry?> RefreshEntryAsync(string key, string folder, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var configPath = Path.Combine(folder, "config.json");
        WMTemplateLibraryEntry? existing;
        lock (entries) entries.TryGetValue(key, out existing);
        WMTemplateLibraryEntry entry;
        try
        {
            var fingerprint = await CreateFingerprintAsync(folder, cancellationToken).ConfigureAwait(false);
            var reuseDocument = existing is not null && existing.Fingerprint == fingerprint
                && !invalidated.Contains(key) && !invalidated.Contains(existing.TemplateId);
            var canvas = reuseDocument ? existing!.Canvas
                : await WMTemplateDocument.LoadAsync(configPath, cancellationToken).ConfigureAwait(false);
            if (!reuseDocument) canvas.Exif.TryAdd(canvas.ID, ExifHelper.DefaultMeta);
            var previewPath = await CreatePreviewPathAsync(folder, fingerprint, canvas, cancellationToken).ConfigureAwait(false);
            if (reuseDocument && existing!.PreviewPath == previewPath)
            {
                // Preserve ready leases and let the worker retry a failed preview.
                if (existing.LoadState == WMTemplateLoadState.Error && !Global.IsMobile)
                {
                    if (previewsOnDemand) existing.LoadState = WMTemplateLoadState.PreviewPending;
                    else QueuePreview(key);
                }
                return existing;
            }

            if (!reuseDocument) await Global.InitFonts([canvas]).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            entry = new WMTemplateLibraryEntry
            {
                Key = key,
                TemplateId = canvas.ID,
                FolderPath = folder,
                ConfigPath = configPath,
                Fingerprint = fingerprint,
                Canvas = canvas,
                PreviewPath = previewPath,
                PreviewVersion = Interlocked.Increment(ref nextPreviewVersion)
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (existing is not null)
            {
                await ReleaseEntryLeaseAsync(existing).ConfigureAwait(false);
                existing.LoadState = WMTemplateLoadState.Error;
                existing.ErrorMessage = ex.Message;
                Changed.Invoke();
            }
            return null;
        }

        lock (entries) entries[key] = entry;
        if (existing is not null) await ReleaseEntryLeaseAsync(existing).ConfigureAwait(false);
        invalidated.Remove(key);
        invalidated.Remove(entry.TemplateId);
        // Interactive native libraries request previews when a card enters the viewport.
        if (!Global.IsMobile && !previewsOnDemand) QueuePreview(key);
        Changed.Invoke();
        return entry;
    }

    private void QueuePreview(string key)
    {
        lock (queueGate)
        {
            if (!queued.Add(key)) return;
            previewQueue.Enqueue(key);
        }
    }

    private void StartWorker()
    {
        lock (queueGate)
        {
            if (disposed || workerPaused || workerRunning || previewQueue.Count == 0) return;
            workerRunning = true;
            var token = workerCancellation.Token;
            workerTask = previewsOnDemand
                ? Task.Run(() => ProcessQueueAsync(token))
                : ProcessQueueAsync(token);
        }
    }

    private async Task ProcessQueueAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!disposed && !cancellationToken.IsCancellationRequested)
            {
                string key;
                lock (queueGate)
                {
                    if (previewQueue.Count == 0) return;
                    key = previewQueue.Dequeue();
                    queued.Remove(key);
                    activePreviewKey = key;
                }
                WMTemplateLibraryEntry? entry;
                lock (entries) entries.TryGetValue(key, out entry);
                if (entry is null || entry.LoadState == WMTemplateLoadState.Ready) continue;
                await GenerateOrLoadPreviewAsync(key, entry, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            lock (queueGate) { activePreviewKey = null; workerRunning = false; }
            StartWorker();
        }
    }

    private async Task GenerateOrLoadPreviewAsync(
        string key,
        WMTemplateLibraryEntry entry,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(entry.PreviewPath))
            {
                byte[] bytes;
                using (metrics.Measure(WMWorkspaceMetricStage.Replay))
                {
#pragma warning disable CS8625
                    // The shared helper cannot abort an in-flight render. Keep ownership until it
                    // completes, then reject canceled output instead of orphaning work on close/reload.
                    bytes = await helper.GenerationAsync(entry.Canvas, null, true, designMode: true).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
#pragma warning restore CS8625
                }
                if (bytes.Length == 0) throw new InvalidOperationException("模板预览结果为空。");
                // A resource-library operation can replace a shared icon while the preview is rendering.
                var currentPath = await CreatePreviewPathAsync(entry.FolderPath, entry.Fingerprint,
                    entry.Canvas, cancellationToken).ConfigureAwait(false);
                if (currentPath != entry.PreviewPath) return;
                lock (entries)
                    if (!entries.TryGetValue(key, out var current) || !ReferenceEquals(current, entry)) return;
                metrics.Increment(WMWorkspaceMetricStage.Encode);
                var temporary = entry.PreviewPath + $".{Guid.NewGuid():N}.tmp";
                try
                {
                    await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
                    File.Move(temporary, entry.PreviewPath, true);
                }
                finally
                {
                    try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
                }
            }
            var lease = await objectUrls.PublishFileAsync(
                Owner(key),
                entry.PreviewVersion,
                entry.PreviewPath,
                PreviewMimeType,
                cancellationToken).ConfigureAwait(false);
            if (lease is null) return;
            var accepted = false;
            lock (entries)
            {
                if (entries.TryGetValue(key, out var current) && ReferenceEquals(current, entry))
                {
                    accepted = true;
                    entry.PreviewLease = lease;
                    entry.PreviewSrc = lease.Url;
                    entry.LoadState = WMTemplateLoadState.Ready;
                    entry.ErrorMessage = string.Empty;
                }
            }
            if (!accepted) await objectUrls.ReleaseAsync(lease).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            entry.LoadState = WMTemplateLoadState.Error;
            entry.ErrorMessage = ex.Message;
        }
        Changed.Invoke();
    }

    private void ClearQueue()
    {
        lock (queueGate)
        {
            previewQueue.Clear();
            queued.Clear();
        }
    }

    private async Task StopWorkerAsync(bool recreate = true)
    {
        Task? current;
        CancellationTokenSource cancellation;
        lock (queueGate)
        {
            cancellation = workerCancellation;
            cancellation.Cancel();
            current = workerTask;
        }
        if (current is not null)
        {
            try { await current.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        lock (queueGate)
        {
            if (ReferenceEquals(workerCancellation, cancellation) && recreate)
            {
                workerCancellation.Dispose();
                workerCancellation = new CancellationTokenSource();
                workerTask = null;
                workerRunning = false;
            }
        }
    }

    private async ValueTask ReleaseEntryLeaseAsync(WMTemplateLibraryEntry entry)
    {
        var lease = entry.PreviewLease;
        entry.PreviewLease = null;
        entry.PreviewSrc = string.Empty;
        if (lease is not null) await objectUrls.ReleaseAsync(lease).ConfigureAwait(false);
    }

    internal static async Task<string> CreateFingerprintAsync(string folder, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder($"template-preview-v{PreviewPipelineVersion}|1600");
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                     .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ThenBy(path => path, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(folder, file);
            builder.Append('|').Append(relative.Length).Append(':').Append(relative).Append(':')
                .Append(await WMTemplateSnapshotService.HashResourceAsync(file, cancellationToken).ConfigureAwait(false));
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private async Task<string> CreatePreviewPathAsync(string folder, string packageFingerprint, WMCanvas canvas, CancellationToken token)
    {
        var cover = Path.Combine(folder, WMTemplateStore.CollagePreviewFile);
        if (canvas.PosterManifest.Kind == WMTemplateKind.Collage && File.Exists(cover))
        {
            // Keep the index lease keyed by content even when a local cover is replaced in place.
            var cached = Path.Combine(previewRoot, packageFingerprint + ".jpg");
            if (!File.Exists(cached))
            {
                var temporary = cached + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.Copy(cover, temporary);
                    File.Move(temporary, cached, overwrite: true);
                }
                finally { File.Delete(temporary); }
            }
            return cached;
        }
        var paths = WatermarkHelper.EnumerateLogoResources(canvas).Select(item => Path.GetFullPath(item.Path))
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        StringBuilder? external = null;
        foreach (var path in paths)
        {
            var relative = Path.GetRelativePath(folder, path);
            if (!Path.IsPathRooted(relative) && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                continue;

            external ??= new StringBuilder(packageFingerprint).Append("|external-logos");
            external.Append('|').Append(await WMTemplateSnapshotService.HashResourceAsync(path, token).ConfigureAwait(false));
        }
        var fingerprint = external is null ? packageFingerprint
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(external.ToString())));
        return Path.Combine(previewRoot, $"{fingerprint}.jpg");
    }

    private static string Owner(string key) => $"template-preview:{key}";
}
