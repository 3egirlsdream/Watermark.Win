using System.Text.Json;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using Watermark.Razor.Workspace;
using Watermark.Shared.Storage;

namespace Watermark.MobileUI.Gallery;

public sealed class MobileGalleryCatalog
{
    // Side effects such as releasing a folder grant must see the same reference counts as the commit.
    private static readonly SemaphoreSlim[] Writers = Enumerable.Range(0, 16).Select(_ => new SemaphoreSlim(1)).ToArray();
    private readonly SemaphoreSlim writer;
    private readonly string root;
    private readonly string imports;
    private readonly string legacyPath;
    private readonly WMSqliteDatabase database;
    private static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public MobileGalleryCatalog(string rootDir)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDir));
        imports = Path.Combine(root, "Imports");
        legacyPath = Path.Combine(root, "mobile-galleries.json");
        database = WMDatabaseRegistry.ForRoot(root);
        writer = Writers[(uint)Paths.GetHashCode(root) % Writers.Length];
    }

    private static MobileGalleryRecord DefaultGallery() => new("default", "我的图库", [], [], []);
    private static string Name(string value) => string.IsNullOrWhiteSpace(value)
        ? throw new ArgumentException("请输入图库名称。", nameof(value)) : value.Trim();

    internal Task EnsureMigratedAsync(CancellationToken ct = default) =>
        WMLegacyMigrationHelper.RunOnceAsync(
            database,
            "legacy:mobile-galleries:" + legacyPath,
            legacyPath,
            () => File.Exists(legacyPath),
            (conn, tx) =>
            {
                try
                {
                    var text = File.ReadAllText(legacyPath);
                    var items = JsonSerializer.Deserialize(text, MobileJsonContext.Default.MobileGalleryRecordArray);
                    if (items is null || items.Length == 0) return 0;
                    var existing = WMGalleryRepository.ReadAll(conn, tx, WMGalleryRepository.MobileScope);
                    var next = items.Select(ToAggregate).ToArray();
                    WMGalleryRepository.SyncScopeDiff(conn, tx, WMGalleryRepository.MobileScope, existing, next);
                    return next.Length;
                }
                catch
                {
                    return 0;
                }
            },
            () => WMLegacyMigrationHelper.TryDeleteWithCompanions(legacyPath),
            ct);

    public async Task<MobileGalleryRecord[]> ReadAsync(CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        var aggregates = await database.ReadAsync((conn, _) =>
            Task.FromResult(WMGalleryRepository.ReadAll(conn, null, WMGalleryRepository.MobileScope)), ct).ConfigureAwait(false);
        return aggregates.Count == 0 ? [DefaultGallery()] : aggregates.Select(FromAggregate).ToArray();
    }

    private async Task WriteGalleriesAsync(MobileGalleryRecord[] next, CancellationToken ct)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        await database.WriteAsync((conn, tx, _) =>
        {
            var before = WMGalleryRepository.ReadAll(conn, tx, WMGalleryRepository.MobileScope);
            var aggregates = next.Select(ToAggregate).ToArray();
            WMGalleryRepository.SyncScopeDiff(conn, tx, WMGalleryRepository.MobileScope, before, aggregates);
            return Task.CompletedTask;
        }, ct).ConfigureAwait(false);
    }

    private async Task<MobileGalleryRecord[]> UpdateGalleriesAsync(Func<MobileGalleryRecord[], MobileGalleryRecord[]> change, CancellationToken ct)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.WriteAsync((conn, tx, _) =>
        {
            var beforeAggregates = WMGalleryRepository.ReadAll(conn, tx, WMGalleryRepository.MobileScope);
            var current = beforeAggregates.Count == 0
                ? [DefaultGallery()]
                : beforeAggregates.Select(FromAggregate).ToArray();
            var after = change(current);
            var nextAggregates = after.Select(ToAggregate).ToArray();
            WMGalleryRepository.SyncScopeDiff(conn, tx, WMGalleryRepository.MobileScope, beforeAggregates, nextAggregates);
            return Task.FromResult(after);
        }, ct).ConfigureAwait(false);
    }

    public Task<MobileGalleryRecord> CreateGalleryAsync(string name, CancellationToken ct = default) => WriteAsync(async () =>
    {
        var gallery = new MobileGalleryRecord(Guid.NewGuid().ToString("N"), Name(name), [], [], []);
        await UpdateGalleriesAsync(items => [.. items, gallery], ct).ConfigureAwait(false);
        return gallery;
    }, ct);

    public Task<MobileGalleryRecord[]> RenameGalleryAsync(string galleryId, string newName, CancellationToken ct = default) =>
        ChangeAsync(galleryId, gallery => RequireLocal(gallery) with { Name = Name(newName) }, ct);

    public Task<MobileGalleryRecord[]> DeleteGalleryAsync(string galleryId, IMobileGalleryStorageService? storage, CancellationToken ct = default) =>
        WriteAsync(async () =>
        {
            var before = await ReadAsync(ct).ConfigureAwait(false);
            var removed = Find(before, galleryId);
            var after = before.Where(gallery => gallery.Id != galleryId).ToArray();
            if (!after.Any(gallery => gallery.ExternalVolume is null)) after = [DefaultGallery(), .. after];
            await WriteGalleriesAsync(after, ct).ConfigureAwait(false);
            foreach (var file in removed.ImportedFiles) CleanPrivateCopy(file, after);
            foreach (var folder in removed.Folders.Concat(removed.ExternalVolume is { } volume ? [volume] : []))
                await ReleaseIfUnusedAsync(folder.RootUriOrPath, after, storage).ConfigureAwait(false);
            return after;
        }, ct);

    public Task<MobileGalleryRecord[]> AddFolderAsync(string galleryId, MobileStorageVolume folder, CancellationToken ct = default) =>
        ChangeAsync(galleryId, gallery =>
        {
            RequireLocal(gallery);
            return gallery.Folders.Any(item => Paths.Equals(item.RootUriOrPath, folder.RootUriOrPath))
                ? gallery : gallery with { Folders = [.. gallery.Folders, Persist(folder)] };
        }, ct);

    public Task<MobileGalleryRecord[]> RemoveFolderAsync(string galleryId, string rootUriOrPath, IMobileGalleryStorageService? storage, CancellationToken ct = default) =>
        WriteAsync(async () =>
        {
            var before = await ReadAsync(ct).ConfigureAwait(false);
            var gallery = RequireLocal(Find(before, galleryId));
            if (!gallery.Folders.Any(folder => Paths.Equals(folder.RootUriOrPath, rootUriOrPath))) return before;
            var after = Replace(before, gallery with
            {
                Folders = gallery.Folders.Where(folder => !Paths.Equals(folder.RootUriOrPath, rootUriOrPath)).ToArray()
            });
            await WriteGalleriesAsync(after, ct).ConfigureAwait(false);
            await ReleaseIfUnusedAsync(rootUriOrPath, after, storage).ConfigureAwait(false);
            return after;
        }, ct);

    public Task<(MobileGalleryRecord[] Galleries, MobilePhotoEntry[] Imported)> ImportPhotosAsync(
        string galleryId, IReadOnlyList<IWMPhotoImportSource> sources, CancellationToken ct = default) =>
        WriteAsync(async () =>
        {
            var before = await ReadAsync(ct).ConfigureAwait(false);
            var gallery = RequireLocal(Find(before, galleryId));
            var created = new List<string>();
            var imported = new Dictionary<string, MobilePhotoEntry>(Paths);
            try
            {
                foreach (var source in sources)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!MobilePhotoExtensions.IsSupportedPhotoName(source.DisplayName)) continue;
                    var path = GetStableReadablePath(source.LocalPath);
                    if (path is null)
                    {
                        var directory = Path.Combine(imports, Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(directory);
                        created.Add(directory);
                        path = Path.Combine(directory, SafeName(source.DisplayName));
                        await using var input = await source.OpenReadAsync(ct).ConfigureAwait(false);
                        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                            128 * 1024, FileOptions.Asynchronous);
                        await input.CopyToAsync(output, ct).ConfigureAwait(false);
                        await output.FlushAsync(ct).ConfigureAwait(false);
                    }
                    imported[path] = FromLocalPath(path);
                }
                var after = AddImports(before, gallery, imported.Values);
                await WriteGalleriesAsync(after, ct).ConfigureAwait(false);
                return (after, imported.Values.ToArray());
            }
            catch
            {
                foreach (var directory in created) TryCleanup(() => Directory.Delete(directory, recursive: true));
                throw;
            }
        }, ct);

    internal Task<MobileGalleryRecord> RegisterLocalCopiesAsync(string? galleryId, string newGalleryName,
        IReadOnlyList<string> paths, CancellationToken ct) => WriteAsync(async () =>
    {
        var before = await ReadAsync(ct).ConfigureAwait(false);
        var gallery = galleryId is null
            ? new MobileGalleryRecord(Guid.NewGuid().ToString("N"), Name(newGalleryName), [], [], [])
            : RequireLocal(Find(before, galleryId));
        var after = AddImports(galleryId is null ? [.. before, gallery] : before, gallery, paths.Select(FromLocalPath));
        await WriteGalleriesAsync(after, ct).ConfigureAwait(false);
        return Find(after, gallery.Id);
    }, ct);

    public Task<MobileGalleryRecord[]> RemoveEntriesFromGalleryAsync(
        string galleryId, IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct = default,
        bool preserveOriginals = false) => WriteAsync(async () =>
    {
        var before = await ReadAsync(ct).ConfigureAwait(false);
        var gallery = RequireLocal(Find(before, galleryId));
        var removed = entries.Select(entry => entry.SourceUriOrPath).ToHashSet(Paths);
        var after = Replace(before, gallery with
        {
            ImportedFiles = gallery.ImportedFiles.Where(path => !removed.Contains(path)).ToArray(),
            ExcludedEntryIds = gallery.ExcludedEntryIds.Concat(entries.SelectMany(EntryKeys)).Distinct(StringComparer.Ordinal).ToArray()
        });
        await WriteGalleriesAsync(after, ct).ConfigureAwait(false);
        if (!preserveOriginals)
            foreach (var path in gallery.ImportedFiles.Where(removed.Contains)) CleanPrivateCopy(path, after);
        return after;
    }, ct);

    internal Task<MobileGalleryRecord[]> ForgetDeletedEntriesAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct) =>
        WriteAsync(async () =>
        {
            var removed = entries.Select(entry => entry.SourceUriOrPath).ToHashSet(Paths);
            var before = await ReadAsync(ct).ConfigureAwait(false);
            var after = before.Select(gallery => gallery.ImportedFiles.Any(removed.Contains)
                ? gallery with { ImportedFiles = gallery.ImportedFiles.Where(path => !removed.Contains(path)).ToArray() }
                : gallery).ToArray();
            await WriteGalleriesAsync(after, ct).ConfigureAwait(false);
            foreach (var path in removed) CleanPrivateCopy(path, after);
            return after;
        }, ct);

    public Task<MobileGalleryRecord> UpsertExternalGalleryAsync(MobileStorageVolume volume, CancellationToken ct = default) =>
        WriteAsync(async () =>
        {
            var before = await ReadAsync(ct).ConfigureAwait(false);
            var existing = before.FirstOrDefault(item => item.ExternalVolume?.Id == volume.Id);
            var persisted = Persist(volume with { IsReadOnly = true });
            var item = existing is null
                ? new MobileGalleryRecord("external:" + volume.Id, volume.DisplayName, [], [], [], persisted, [])
                : existing with { Name = volume.DisplayName, ExternalVolume = persisted };
            await WriteGalleriesAsync(existing is null ? [.. before, item] : Replace(before, item), ct).ConfigureAwait(false);
            return item;
        }, ct);

    public async Task UpdateExternalInventoryAsync(string galleryId, IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct = default) =>
        await ChangeAsync(galleryId, gallery => gallery.ExternalVolume is null
            ? throw new InvalidOperationException("请选择外置图库。")
            : gallery with
            {
                ExternalInventory = entries.Select(entry => new MobileExternalFileSnapshot(
                    NormalizeRelative(entry.RelativePath), entry.FileSize, entry.ModifiedUnixMs, entry.CreatedUnixMs)).ToArray()
            }, ct).ConfigureAwait(false);

    public static MobilePhotoEntry[] GetExternalOfflineEntries(MobileGalleryRecord gallery)
    {
        if (gallery.ExternalVolume is not { } volume) return [];
        return (gallery.ExternalInventory ?? []).Select(file =>
        {
            var name = Path.GetFileName(file.RelativePath);
            return new MobilePhotoEntry(ExternalEntryId(volume.Id, file.RelativePath), name, file.RelativePath, "",
                file.FileSize, file.ModifiedUnixMs, file.CreatedUnixMs, MobilePhotoExtensions.NormalizeExtension(name), true, volume.Id);
        }).ToArray();
    }

    private static WMGalleryAggregate ToAggregate(MobileGalleryRecord gallery, int index)
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var folders = (gallery.Folders ?? [])
            .Select((folder, i) => new WMGalleryFolderRow(
                folder.RootUriOrPath,
                JsonSerializer.Serialize(folder, MobileJsonContext.Default.MobilePersistedVolume),
                i))
            .ToArray();

        var files = (gallery.ImportedFiles ?? [])
            .Select((path, i) => new WMGalleryFileRow(path, i, nowMs))
            .ToArray();

        var excluded = gallery.ExcludedEntryIds ?? [];
        var extJson = gallery.ExternalVolume is null
            ? null
            : JsonSerializer.Serialize(gallery.ExternalVolume, MobileJsonContext.Default.MobilePersistedVolume);
        var inventory = (gallery.ExternalInventory ?? [])
            .Select(item => new WMGalleryExternalInventoryRow(item.RelativePath, item.FileSize, item.ModifiedUnixMs, item.CreatedUnixMs))
            .ToArray();

        return new WMGalleryAggregate(
            gallery.Id,
            WMGalleryRepository.MobileScope,
            gallery.Name,
            index,
            gallery.ExternalVolume is not null,
            gallery.ExternalVolume?.Id,
            extJson,
            folders,
            files,
            excluded,
            inventory);
    }

    private static MobileGalleryRecord FromAggregate(WMGalleryAggregate aggregate)
    {
        var folders = aggregate.Folders
            .Select(row => string.IsNullOrWhiteSpace(row.VolumeJson)
                ? new MobilePersistedVolume(row.FolderPath, Path.GetFileName(row.FolderPath), row.FolderPath, MobileStorageVolumeKind.Internal, false, false)
                : JsonSerializer.Deserialize(row.VolumeJson, MobileJsonContext.Default.MobilePersistedVolume)
                    ?? new MobilePersistedVolume(row.FolderPath, Path.GetFileName(row.FolderPath), row.FolderPath, MobileStorageVolumeKind.Internal, false, false))
            .ToArray();

        var files = aggregate.Files.Select(f => f.FilePath).ToArray();
        var excluded = aggregate.Excluded.ToArray();
        MobilePersistedVolume? extVolume = null;
        MobileExternalFileSnapshot[]? extInventory = null;
        if (aggregate.IsExternal && !string.IsNullOrWhiteSpace(aggregate.ExternalJson))
        {
            extVolume = JsonSerializer.Deserialize(aggregate.ExternalJson, MobileJsonContext.Default.MobilePersistedVolume);
            extInventory = aggregate.ExternalInventory
                .Select(item => new MobileExternalFileSnapshot(item.RelativePath, item.FileSize, item.ModifiedUnixMs, item.CreatedUnixMs))
                .ToArray();
        }
        return new MobileGalleryRecord(aggregate.Id, aggregate.Name, folders, files, excluded, extVolume, extInventory);
    }

    internal static string NormalizeRelative(string path) => path.Replace('\\', '/');
    internal static string ExternalEntryId(string volumeId, string path) => "external:" + volumeId + "/" + NormalizeRelative(path);
    internal static MobilePhotoEntry AsExternal(MobilePhotoEntry entry, string volumeId) => entry with
    {
        EntryId = ExternalEntryId(volumeId, entry.RelativePath), RelativePath = NormalizeRelative(entry.RelativePath),
        IsExternal = true, VolumeId = volumeId
    };

    internal static MobilePhotoEntry FromLocalPath(string path)
    {
        var file = new FileInfo(path);
        return new(LocalEntryId(file.FullName), file.Name, file.Name, file.FullName, file.Length,
            new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
            new DateTimeOffset(file.CreationTimeUtc).ToUnixTimeMilliseconds(), file.Extension.ToLowerInvariant(), false, null);
    }

    private static string LocalEntryId(string path) => "file:" + path;
    private static IEnumerable<string> EntryKeys(MobilePhotoEntry entry)
    {
        yield return entry.EntryId;
        if (Path.IsPathFullyQualified(entry.SourceUriOrPath)) yield return LocalEntryId(entry.SourceUriOrPath);
    }

    private static MobileGalleryRecord[] AddImports(MobileGalleryRecord[] before, MobileGalleryRecord gallery, IEnumerable<MobilePhotoEntry> entries)
    {
        var photos = entries.ToArray();
        var addedKeys = photos.SelectMany(EntryKeys).ToHashSet(StringComparer.Ordinal);
        return Replace(before, gallery with
        {
            ImportedFiles = gallery.ImportedFiles.Concat(photos.Select(entry => entry.SourceUriOrPath)).Distinct(Paths).ToArray(),
            ExcludedEntryIds = gallery.ExcludedEntryIds.Where(id => !addedKeys.Contains(id)).ToArray()
        });
    }

    private string? GetStableReadablePath(string? path)
    {
        if (path is null || !Path.IsPathFullyQualified(path)) return null;
        var full = Path.GetFullPath(path);
        var temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        if ((IsWithin(temp, full) && !IsWithin(root, full)) ||
            full.Split(Path.DirectorySeparatorChar).Contains("gallery-staging", StringComparer.OrdinalIgnoreCase)) return null;
        try { using var stream = File.OpenRead(full); return full; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static string SafeName(string name)
    {
        var leaf = NormalizeRelative(name).Split('/').Last();
        var safe = string.Concat(leaf.Select(character => char.IsControl(character) || "<>:\"/\\|?*".Contains(character) ? '_' : character)).Trim();
        return safe is "" or "." or ".." ? "photo" : safe;
    }

    private static bool IsWithin(string directory, string path)
    {
        var relative = Path.GetRelativePath(directory, path);
        return relative != "." && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
            !Path.IsPathRooted(relative);
    }

    private void CleanPrivateCopy(string file, MobileGalleryRecord[] after)
    {
        if (!IsWithin(imports, file) || after.Any(item => item.ImportedFiles.Contains(file, Paths) ||
            item.Folders.Any(folder => Path.IsPathFullyQualified(folder.RootUriOrPath) && IsWithin(folder.RootUriOrPath, file)))) return;
        var directory = Path.GetDirectoryName(file);
        // Only remove directories created by the import transaction.
        if (directory is null || !Paths.Equals(Path.GetDirectoryName(directory), imports) ||
            !Guid.TryParseExact(Path.GetFileName(directory), "N", out _)) return;
        TryCleanup(() =>
        {
            if (((File.GetAttributes(imports) | File.GetAttributes(directory)) & FileAttributes.ReparsePoint) != 0) return;
            File.Delete(file);
            Directory.Delete(directory, recursive: false);
        });
    }

    internal Task ReleaseUnusedFolderAsync(string rootUri, IMobileGalleryStorageService storage, CancellationToken ct) =>
        WriteAsync(async () =>
        {
            await ReleaseIfUnusedAsync(rootUri, await ReadAsync(ct).ConfigureAwait(false), storage).ConfigureAwait(false);
            return true;
        }, ct);

    private static async Task ReleaseIfUnusedAsync(string uri, MobileGalleryRecord[] after, IMobileGalleryStorageService? storage)
    {
        if (storage is null || after.Any(item => Paths.Equals(item.ExternalVolume?.RootUriOrPath, uri) ||
            item.Folders.Any(folder => Paths.Equals(folder.RootUriOrPath, uri)))) return;
        try { await storage.ReleaseFolderAccessAsync(uri).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        { Console.Error.WriteLine("图库文件夹权限清理失败 " + ex.GetType().Name); }
    }

    private static void TryCleanup(Action cleanup)
    {
        try { cleanup(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Console.Error.WriteLine("图库私有文件清理失败 " + ex.GetType().Name); }
    }

    private Task<MobileGalleryRecord[]> ChangeAsync(string id, Func<MobileGalleryRecord, MobileGalleryRecord> change, CancellationToken ct) =>
        WriteAsync(() => UpdateGalleriesAsync(items => Replace(items, change(Find(items, id))), ct), ct);

    private async Task<T> WriteAsync<T>(Func<Task<T>> change, CancellationToken ct)
    {
        await writer.WaitAsync(ct).ConfigureAwait(false);
        try { return await change().ConfigureAwait(false); }
        finally { writer.Release(); }
    }

    private static MobileGalleryRecord Find(MobileGalleryRecord[] items, string id) =>
        items.FirstOrDefault(item => item.Id == id) ?? throw new KeyNotFoundException("图库不存在。");
    private static MobileGalleryRecord RequireLocal(MobileGalleryRecord gallery) =>
        gallery.ExternalVolume is null ? gallery : throw new InvalidOperationException("外置图库为只读模式。");
    private static MobileGalleryRecord[] Replace(MobileGalleryRecord[] items, MobileGalleryRecord value) =>
        items.Select(item => item.Id == value.Id ? value : item).ToArray();
    private static MobilePersistedVolume Persist(MobileStorageVolume item) =>
        new(item.Id, item.DisplayName, item.RootUriOrPath, item.Kind, item.IsRemovable, item.IsReadOnly);
}
