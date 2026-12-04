using System.Globalization;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Gallery;

public enum MobileExternalCopyScope { Selected, Favorites, Rated, All }
public enum MobileExternalCopyLayout { Flat, TakenDate, PreserveFolders }
public enum MobileExternalCopyConflict { Smart, Rename, Skip }

public sealed record MobileExternalCopyOptions(MobileExternalCopyScope Scope, MobileExternalCopyLayout Layout,
    MobileExternalCopyConflict Conflict, string? TargetGalleryId, string NewGalleryName);
public sealed record MobileExternalCopyProgress(int Completed, int Total, string? CurrentFile, int Copied, int Skipped,
    long CurrentBytes = 0, long CurrentFileSize = 0);
public sealed record MobileExternalCopyResult(MobileGalleryRecord? Gallery, int Copied, int Skipped);

public sealed class MobileExternalCopyService(string localRoot, MobileGalleryCatalog catalog,
    IMobileGalleryStorageService storage, Func<MobilePhotoEntry, CancellationToken, Task<WMPhotoMetadata?>>? readMetadata = null)
{
    private static readonly SemaphoreSlim CopyWorker = new(1);

    public async Task<MobileExternalCopyResult> CopyAsync(IReadOnlyList<MobilePhotoEntry> entries, IReadOnlyList<MobilePhotoEntry> selected,
        MobilePhotoBrowserStateRecord state, MobileExternalCopyOptions options, IProgress<MobileExternalCopyProgress>? progress = null,
        CancellationToken ct = default)
    {
        var requested = options.Scope switch
        {
            MobileExternalCopyScope.Selected => selected,
            MobileExternalCopyScope.Favorites => entries.Where(entry => MobilePhotoBrowserStateStore.GetNote(state, entry).Favorite).ToArray(),
            MobileExternalCopyScope.Rated => entries.Where(entry => MobilePhotoBrowserStateStore.GetNote(state, entry).Rating > 0).ToArray(),
            _ => entries
        };
        var source = requested.Where(entry => entry.IsExternal).DistinctBy(MobilePhotoBrowserStateStore.GetNoteKey).ToArray();
        if (source.Length == 0) return new(null, 0, 0);
        if (source.Any(entry => string.IsNullOrWhiteSpace(entry.SourceUriOrPath)))
            throw new IOException("外置存储已离线，请重新连接后拷回。");

        await CopyWorker.WaitAsync(ct).ConfigureAwait(false);
        var created = new List<string>();
        var imports = new List<string>();
        var skipped = 0;
        var committed = false;
        try
        {
            var name = options.TargetGalleryId is { } id
                ? (await catalog.ReadAsync(ct).ConfigureAwait(false)).FirstOrDefault(gallery => gallery.Id == id && gallery.ExternalVolume is null)?.Name
                    ?? throw new InvalidOperationException("请选择本地图库。")
                : options.NewGalleryName.Trim();
            if (name.Length == 0) throw new ArgumentException("请输入新图库名称。");
            var root = Path.Combine(Path.GetFullPath(localRoot), "ImportedFromExternal", MobileGalleryCatalog.SafeName(name));
            for (var i = 0; i < source.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var entry = source[i];
                var completed = i;
                var copiedBefore = created.Count;
                var skippedBefore = skipped;
                progress?.Report(new(completed, source.Length, entry.DisplayName, copiedBefore, skippedBefore, CurrentFileSize: entry.FileSize));
                var bytes = progress is null ? null : new FileProgress(count =>
                    progress.Report(new(completed, source.Length, entry.DisplayName, copiedBefore, skippedBefore, count, entry.FileSize)));
                var directory = await ResolveDirectoryAsync(root, entry, options.Layout, ct).ConfigureAwait(false);
                EnsureNoLinks(directory, Path.GetFullPath(localRoot));
                var fileName = MobileGalleryCatalog.SafeName(entry.DisplayName);
                for (var suffix = 1; ; suffix++)
                {
                    ct.ThrowIfCancellationRequested();
                    var candidate = suffix == 1 ? fileName : $"{Path.GetFileNameWithoutExtension(fileName)} ({suffix}){Path.GetExtension(fileName)}";
                    var target = Path.Combine(directory, candidate);
                    var existing = new FileInfo(target);
                    if (existing.Exists)
                    {
                        if (options.Conflict == MobileExternalCopyConflict.Skip) { skipped++; break; }
                        if (options.Conflict == MobileExternalCopyConflict.Smart && entry.FileSize > 0 && existing.Length == entry.FileSize &&
                            (existing.Attributes & FileAttributes.ReparsePoint) == 0)
                        {
                            imports.Add(target);
                            skipped++;
                            break;
                        }
                        continue;
                    }
                    if (Directory.Exists(target)) continue;
                    try
                    {
                        var copied = await (bytes is null ? storage.CopyToLocalDirectoryAsync(entry, directory, candidate, ct)
                            : storage.CopyToLocalDirectoryAsync(entry, directory, candidate, bytes, ct)).ConfigureAwait(false);
                        created.Add(copied);
                        imports.Add(copied);
                        break;
                    }
                    catch (IOException) when (File.Exists(target)) { /* Re-evaluate the race against the requested conflict policy. */ suffix--; }
                }
            }
            var gallery = imports.Count == 0 ? null : await catalog.RegisterLocalCopiesAsync(
                options.TargetGalleryId, name, imports, ct).ConfigureAwait(false);
            committed = true;
            progress?.Report(new(source.Length, source.Length, null, created.Count, skipped));
            return new(gallery, created.Count, skipped);
        }
        catch when (!committed)
        {
            foreach (var file in created)
            {
                try { File.Delete(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Console.Error.WriteLine("外置照片拷回回滚失败 " + ex.GetType().Name); }
            }
            throw;
        }
        finally { CopyWorker.Release(); }
    }

    private sealed class FileProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }

    private async Task<string> ResolveDirectoryAsync(string root, MobilePhotoEntry entry, MobileExternalCopyLayout layout, CancellationToken ct)
    {
        if (layout == MobileExternalCopyLayout.TakenDate)
        {
            var taken = readMetadata is null ? null : (await readMetadata(entry, ct).ConfigureAwait(false))?.DateTimeOriginal;
            var fallback = entry.CreatedUnixMs > 0 ? entry.CreatedUnixMs : entry.ModifiedUnixMs;
            if (taken is null && fallback is > 0 and <= 253402300799999) taken = DateTimeOffset.FromUnixTimeMilliseconds(fallback);
            return Path.Combine(root, taken?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "未知日期");
        }
        if (layout != MobileExternalCopyLayout.PreserveFolders) return root;
        var parts = MobileGalleryCatalog.NormalizeRelative(entry.RelativePath).Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts.SkipLast(1)) root = Path.Combine(root, MobileGalleryCatalog.SafeName(part));
        return root;
    }

    private static void EnsureNoLinks(string destination, string root)
    {
        var current = root;
        foreach (var component in Path.GetRelativePath(root, destination).Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, component);
            if (new DirectoryInfo(current).LinkTarget is not null) throw new IOException("拷回目录不能指向其他位置。");
        }
    }
}
