using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Watermark.MobileUI.Platform;

namespace Watermark.Avalonia.Mobile;

internal static class MobileFileTransfers
{
    public static async Task<string> CopyAtomicallyAsync(Func<CancellationToken, Task<Stream>> openSource,
        string directory, string fileName, long expectedBytes, CancellationToken ct, IProgress<long>? progress = null)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(fileName) || fileName is "." or ".." || fileName != Path.GetFileName(fileName))
            throw new ArgumentException("文件名无效。", nameof(fileName));

        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, fileName);
        var temp = Path.Combine(directory, $".wm-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var input = await openSource(ct).ConfigureAwait(false))
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                128 * 1024, FileOptions.Asynchronous))
            {
                if (progress is null) await input.CopyToAsync(output, ct).ConfigureAwait(false);
                else await CopyWithProgressAsync(input, output, progress, ct).ConfigureAwait(false);
                if (expectedBytes > 0 && output.Length != expectedBytes)
                    throw new IOException("复制后的文件大小与原片不一致。");
                await output.FlushAsync(ct).ConfigureAwait(false);
                output.Flush(flushToDisk: true);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temp, target);
            return target;
        }
        finally { File.Delete(temp); }
    }

    private static async Task CopyWithProgressAsync(Stream input, Stream output, IProgress<long> progress, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        long total = 0;
        var lastReport = Environment.TickCount64;
        try
        {
            int count;
            while ((count = await input.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
                total += count;
                var now = Environment.TickCount64;
                if (now - lastReport < 100) continue;
                lastReport = now;
                progress.Report(total);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    public static Task<string> CopyFileAtomicallyAsync(string source, string directory, string fileName, CancellationToken ct) =>
        CopyAtomicallyAsync(_ => Task.FromResult<Stream>(File.OpenRead(source)), directory, fileName, new FileInfo(source).Length, ct);

    public static IEnumerable<MobilePhotoEntry> ScanLocal(string root, MobileStorageVolume folder, CancellationToken ct,
        Func<FileInfo, string>? sourceLocator = null)
    {
        var directories = new Stack<DirectoryInfo>();
        directories.Push(new DirectoryInfo(root));
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        while (directories.TryPop(out var directory))
        {
            ct.ThrowIfCancellationRequested();
            if (File.Exists(Path.Combine(directory.FullName, ".nomedia"))) continue;
            foreach (var item in directory.EnumerateFileSystemInfos("*", options))
            {
                ct.ThrowIfCancellationRequested();
                if (item.Name.StartsWith('.')) continue;
                if (item is DirectoryInfo child)
                {
                    directories.Push(child);
                    continue;
                }

                if (item is not FileInfo file || !MobilePhotoExtensions.IsSupportedPhotoName(file.Name)) continue;
                var relative = Path.GetRelativePath(root, file.FullName);
                yield return new MobilePhotoEntry($"{folder.Id}:{relative}", file.Name, relative,
                    sourceLocator?.Invoke(file) ?? file.FullName, file.Length,
                    new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
                    new DateTimeOffset(file.CreationTimeUtc).ToUnixTimeMilliseconds(),
                    MobilePhotoExtensions.NormalizeExtension(file.Name), folder.IsRemovable || folder.IsReadOnly, folder.Id);
            }
        }
    }

    public static async IAsyncEnumerable<IReadOnlyList<MobilePhotoEntry>> BatchAsync(Func<CancellationToken, IEnumerable<MobilePhotoEntry>> entries,
        [EnumeratorCancellation] CancellationToken ct)
    {
        using var iterator = entries(ct).GetEnumerator();
        var finished = false;
        while (!finished)
        {
            var batch = await Task.Run(() =>
            {
                var result = new List<MobilePhotoEntry>(128);
                var elapsed = Stopwatch.StartNew();
                while (result.Count < 128)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!iterator.MoveNext())
                    {
                        finished = true;
                        break;
                    }
                    result.Add(iterator.Current);
                    if (elapsed.ElapsedMilliseconds >= 100) break;
                }
                return result;
            }, ct).ConfigureAwait(false);
            if (batch.Count > 0) yield return batch;
        }
    }
}
