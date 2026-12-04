using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Watermark.MobileUI.Platform;

public sealed class MobileStagingCache : IDisposable
{
    private const long CriticalLimit = 128L * 1024 * 1024;
    private readonly string directory;
    private readonly long maxBytes;
    private readonly IMobileMemoryPressureService? memoryPressure;
    private readonly ConcurrentDictionary<string, Lazy<Task<string>>> pending = new(StringComparer.Ordinal);
    private readonly object files = new();
    private readonly Dictionary<string, int> readers = new(StringComparer.Ordinal);
    private bool overBudget;
    private int disposed;

    public MobileStagingCache(string directory, long maxBytes = 512L * 1024 * 1024, IMobileMemoryPressureService? memoryPressure = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        this.directory = Path.GetFullPath(directory);
        this.maxBytes = maxBytes;
        this.memoryPressure = memoryPressure;
        if (memoryPressure is not null) memoryPressure.PressureChanged += OnPressureChanged;
    }

    public Task<string> GetOrStageAsync(MobilePhotoEntry entry, Func<CancellationToken, Task<Stream>> openStream, CancellationToken ct = default)
    {
        var (path, staged) = ResolvePath(entry, ct);
        return staged ? StageSharedAsync(path, entry.FileSize, openStream, ct) : Task.FromResult(path);
    }

    public async Task<MobileLocalPhotoLease> AcquireReadOnlyPathAsync(MobilePhotoEntry entry,
        Func<CancellationToken, Task<Stream>> openStream, CancellationToken ct = default)
    {
        var (path, staged) = ResolvePath(entry, ct);
        if (!staged) return new(path);

        lock (files) readers[path] = readers.GetValueOrDefault(path) + 1;
        var lease = new MobileLocalPhotoLease(path, () => ReleaseReader(path));
        try
        {
            await StageSharedAsync(path, entry.FileSize, openStream, ct).ConfigureAwait(false);
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private (string Path, bool Staged) ResolvePath(MobilePhotoEntry entry, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        ct.ThrowIfCancellationRequested();
        if (!entry.SourceUriOrPath.StartsWith("content://", StringComparison.OrdinalIgnoreCase) && File.Exists(entry.SourceUriOrPath))
        {
            try
            {
                using var readable = File.OpenRead(entry.SourceUriOrPath);
                return (Path.GetFullPath(entry.SourceUriOrPath), false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        var fingerprint = string.Create(CultureInfo.InvariantCulture, $"{entry.EntryId}|{entry.FileSize}|{entry.ModifiedUnixMs}");
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)).AsSpan(0, 16));
        var extension = MobilePhotoExtensions.NormalizeExtension(entry.Extension);
        if (!MobilePhotoExtensions.IsSupportedPhotoName(extension))
            extension = MobilePhotoExtensions.NormalizeExtension(entry.DisplayName);
        if (!MobilePhotoExtensions.IsSupportedPhotoName(extension))
            extension = "";
        return (Path.Combine(directory, hash + extension), true);
    }

    private Task<string> StageSharedAsync(string target, long expectedSize, Func<CancellationToken, Task<Stream>> openStream, CancellationToken ct) =>
        pending.GetOrAdd(target, path => new Lazy<Task<string>>(
            () => Task.Run(() => StageAsync(path, expectedSize, openStream)),
            LazyThreadSafetyMode.ExecutionAndPublication)).Value.WaitAsync(ct);

    private async Task<string> StageAsync(string target, long expectedSize, Func<CancellationToken, Task<Stream>> openStream)
    {
        try
        {
            var root = Directory.CreateDirectory(directory);
            if (IsLink(root)) throw new IOException("暂存目录不可用。");
            lock (files)
            {
                var info = new FileInfo(target);
                if (IsLink(info)) throw new IOException("暂存文件不可用。");
                if (info.Exists && (expectedSize <= 0 || info.Length == expectedSize))
                {
                    info.LastWriteTimeUtc = DateTime.UtcNow;
                    return target;
                }
            }

            var temp = Path.Combine(directory, ".tmp-" + Guid.NewGuid().ToString("N"));
            try
            {
                // The transfer is shared. Cancellation stops the individual waiter.
                await using (var input = await openStream(CancellationToken.None).ConfigureAwait(false))
                await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, FileOptions.Asynchronous))
                {
                    await input.CopyToAsync(output).ConfigureAwait(false);
                    await output.FlushAsync().ConfigureAwait(false);
                    if (expectedSize > 0 && output.Length != expectedSize)
                        throw new IOException("暂存文件大小与原片不一致。");
                }

                lock (files)
                {
                    File.Move(temp, target, overwrite: true);
                    File.SetLastWriteTimeUtc(target, DateTime.UtcNow);
                    overBudget = TrimCore(maxBytes, CancellationToken.None) > maxBytes;
                }
                return target;
            }
            finally { File.Delete(temp); }
        }
        finally { pending.TryRemove(target, out _); }
    }

    public Task TrimAsync(long targetBytes, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(targetBytes);
        return Task.Run(() =>
        {
            lock (files) TrimCore(targetBytes, ct);
        }, ct);
    }

    public Task ClearAsync(CancellationToken ct = default) => TrimAsync(0, ct);

    public long GetCurrentSizeBytes()
    {
        lock (files) return ListFiles().Sum(file => file.Length);
    }

    private static bool IsLink(FileSystemInfo item) => item.LinkTarget is not null;

    private FileInfo[] ListFiles()
    {
        var root = new DirectoryInfo(directory);
        return root.Exists && !IsLink(root)
            ? root.EnumerateFiles().Where(IsStagedFile).ToArray()
            : [];
    }

    private static bool IsStagedFile(FileInfo file)
    {
        var hash = Path.GetFileNameWithoutExtension(file.Name);
        return hash.Length == 32 && hash.All(char.IsAsciiHexDigitLower) &&
            (file.Extension.Length == 0 || MobilePhotoExtensions.IsSupportedPhotoName(file.Extension)) && !IsLink(file);
    }

    private void ReleaseReader(string path)
    {
        lock (files)
        {
            if (readers[path] > 1) { readers[path]--; return; }
            readers.Remove(path);
            if (!overBudget) return;
            try { overBudget = TrimCore(maxBytes, CancellationToken.None) > maxBytes; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private long TrimCore(long targetBytes, CancellationToken ct)
    {
        var candidates = ListFiles();
        var total = candidates.Sum(file => file.Length);
        foreach (var file in candidates.OrderBy(file => file.LastWriteTimeUtc))
        {
            ct.ThrowIfCancellationRequested();
            if (targetBytes > 0 && total <= targetBytes) break;
            if (pending.ContainsKey(file.FullName) || readers.ContainsKey(file.FullName)) continue;
            try
            {
                var length = file.Length;
                file.Delete();
                total -= length;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return total;
    }

    private void OnPressureChanged(MobileMemoryPressureLevel level) => _ = TrimAfterPressureAsync(
        level == MobileMemoryPressureLevel.Critical ? Math.Min(CriticalLimit, maxBytes / 4) : maxBytes / 2);

    private async Task TrimAfterPressureAsync(long target)
    {
        try { await TrimAsync(target).ConfigureAwait(false); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0 && memoryPressure is not null)
            memoryPressure.PressureChanged -= OnPressureChanged;
    }
}
