using System.Text.Json;
using System.Text.Json.Serialization;
using Watermark.Razor.Workspace;
using Watermark.Shared.Storage;

namespace Watermark.Avalonia.Galleries;

internal sealed record PhotoGallery(string Id, string Name, string[] Folders, string[] Files, string[] Excluded, string[]? AddedOrder = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExternalGallery? External { get; init; }
    public static PhotoGallery Create(string name) => new(Guid.NewGuid().ToString("N"), name, [], [], []);
    public override string ToString() => Name;
}

internal sealed record ExternalGalleryHeader(ExternalStorageVolume Volume, string Subfolder, string[]? Subfolders = null);

[JsonSerializable(typeof(PhotoGallery[]))]
[JsonSerializable(typeof(ExternalGalleryHeader))]
internal partial class GalleryJsonContext : JsonSerializerContext;

internal sealed class PhotoGalleryCatalog
{
    internal static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly string directory;
    private readonly string legacyPath;
    private readonly WMSqliteDatabase database;

    public PhotoGalleryCatalog(string directory)
    {
        this.directory = Path.GetFullPath(directory);
        legacyPath = Path.Combine(this.directory, "galleries.json");
        database = WMDatabaseRegistry.ForRoot(this.directory);
    }

    private static PhotoGallery[] DefaultGalleries() => [new("default", "我的图库", [], [], [])];

    private const string SettingsNs = "desktop_galleries";
    private const string InitializedKey = "initialized";

    private Task EnsureMigratedAsync(CancellationToken ct = default) =>
        WMLegacyMigrationHelper.RunOnceAsync(
            database,
            "legacy:desktop-galleries:" + legacyPath,
            legacyPath,
            () => File.Exists(legacyPath),
            (conn, tx) =>
            {
                try
                {
                    var text = File.ReadAllText(legacyPath);
                    var items = JsonSerializer.Deserialize(text, GalleryJsonContext.Default.PhotoGalleryArray);
                    if (items is null) return 0;
                    var existing = WMGalleryRepository.ReadAll(conn, tx, WMGalleryRepository.DesktopScope);
                    var aggregates = items.Select(ToAggregate).ToArray();
                    WMGalleryRepository.SyncScopeDiff(conn, tx, WMGalleryRepository.DesktopScope, existing, aggregates);
                    WMSettingsStore.SetString(conn, tx, SettingsNs, InitializedKey, "1");
                    return aggregates.Length;
                }
                catch
                {
                    return 0;
                }
            },
            () => WMLegacyMigrationHelper.TryDeleteWithCompanions(legacyPath),
            ct);

    public async Task<PhotoGallery[]> ReadAsync()
    {
        await EnsureMigratedAsync().ConfigureAwait(false);
        return await database.ReadAsync((conn, _) =>
        {
            var aggregates = WMGalleryRepository.ReadAll(conn, null, WMGalleryRepository.DesktopScope);
            if (aggregates.Count > 0) return Task.FromResult(aggregates.Select(FromAggregate).ToArray());
            var initialized = WMSettingsStore.GetString(conn, null, SettingsNs, InitializedKey) == "1";
            return Task.FromResult(initialized ? Array.Empty<PhotoGallery>() : DefaultGalleries());
        }).ConfigureAwait(false);
    }

    public async Task<PhotoGallery[]> UpdateAsync(Func<PhotoGallery[], PhotoGallery[]> update, Action? beforeReplace = null,
        Action? rollback = null)
    {
        await EnsureMigratedAsync().ConfigureAwait(false);
        PhotoGallery[] result = [];
        var beforeInvoked = false;
        try
        {
            await database.WriteAsync((conn, tx, _) =>
            {
                var existingAggregates = WMGalleryRepository.ReadAll(conn, tx, WMGalleryRepository.DesktopScope);
                var initialized = WMSettingsStore.GetString(conn, tx, SettingsNs, InitializedKey) == "1";
                var current = existingAggregates.Count > 0
                    ? existingAggregates.Select(FromAggregate).ToArray()
                    : initialized ? [] : DefaultGalleries();
                result = update(current);
                var nextAggregates = result.Select(ToAggregate).ToArray();
                WMGalleryRepository.SyncScopeDiff(conn, tx, WMGalleryRepository.DesktopScope, existingAggregates, nextAggregates);
                WMSettingsStore.SetString(conn, tx, SettingsNs, InitializedKey, "1");
                beforeReplace?.Invoke();
                beforeInvoked = true;
                return Task.CompletedTask;
            }).ConfigureAwait(false);
            return result;
        }
        catch
        {
            if (beforeInvoked) rollback?.Invoke();
            throw;
        }
    }

    private static WMGalleryAggregate ToAggregate(PhotoGallery gallery, int index)
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var folders = (gallery.Folders ?? [])
            .Select((folder, i) => new WMGalleryFolderRow(folder, null, i))
            .ToArray();

        // Preserve explicit AddedOrder when present; otherwise use Files order.
        var orderMap = new Dictionary<string, int>(Paths);
        var orderedList = gallery.AddedOrder ?? gallery.Files ?? [];
        for (var i = 0; i < orderedList.Length; i++)
            orderMap.TryAdd(orderedList[i], i);

        var files = (gallery.Files ?? [])
            .Select((file, i) => new WMGalleryFileRow(file, orderMap.TryGetValue(file, out var ord) ? ord : orderedList.Length + i, nowMs))
            .ToArray();

        var excluded = gallery.Excluded ?? [];
        string? externalJson = null;
        string? externalVolumeId = null;
        WMGalleryExternalInventoryRow[] inventory = [];
        if (gallery.External is { } ext)
        {
            externalVolumeId = ext.Volume.Id;
            externalJson = JsonSerializer.Serialize(
                new ExternalGalleryHeader(ext.Volume, ext.Subfolder, ext.Subfolders),
                GalleryJsonContext.Default.ExternalGalleryHeader);
            inventory = (ext.Inventory ?? [])
                .Select(item => new WMGalleryExternalInventoryRow(item.RelativePath, item.Length, item.Modified, item.Created))
                .ToArray();
        }

        return new WMGalleryAggregate(
            gallery.Id,
            WMGalleryRepository.DesktopScope,
            gallery.Name,
            index,
            gallery.External is not null,
            externalVolumeId,
            externalJson,
            folders,
            files,
            excluded,
            inventory);
    }

    private static PhotoGallery FromAggregate(WMGalleryAggregate aggregate)
    {
        var folders = aggregate.Folders.Select(f => f.FolderPath).ToArray();
        var files = aggregate.Files.Select(f => f.FilePath).ToArray();
        var excluded = aggregate.Excluded.ToArray();
        ExternalGallery? external = null;
        if (aggregate.IsExternal && !string.IsNullOrWhiteSpace(aggregate.ExternalJson))
        {
            var header = JsonSerializer.Deserialize(aggregate.ExternalJson, GalleryJsonContext.Default.ExternalGalleryHeader);
            if (header is not null)
            {
                var inv = aggregate.ExternalInventory
                    .Select(item => new ExternalFile(item.RelativePath, item.FileSize, item.ModifiedUnixMs, item.CreatedUnixMs))
                    .ToArray();
                external = new ExternalGallery(header.Volume, header.Subfolder, inv, header.Subfolders);
            }
        }
        return new PhotoGallery(aggregate.Id, aggregate.Name, folders, files, excluded, files.Length > 0 ? files : null)
        {
            External = external
        };
    }

    public async Task<(PhotoGallery[] Galleries, string[] Paths)> ImportAsync(string galleryId, IReadOnlyList<IWMPhotoImportSource> sources)
    {
        var paths = new List<string>();
        var managed = new List<string>();
        try
        {
            foreach (var source in sources)
            {
                var name = Path.GetFileName(source.DisplayName);
                if (!GalleryFileLoader.IsPhoto(name)) continue;
                if (source.LocalPath is { } local)
                {
                    Platforms.MacOS.StoreMembership.RetainGalleryPath(local, directory: false);
                    paths.Add(Path.GetFullPath(local));
                    continue;
                }
                // Virtual picker items have no durable local URL. Keep their stream once.
                var folder = Directory.CreateDirectory(Path.Combine(directory, "Imports", Guid.NewGuid().ToString("N"))).FullName;
                managed.Add(folder);
                var target = Path.Combine(folder, name);
                await using var input = await source.OpenReadAsync(CancellationToken.None);
                await using var output = File.Create(target);
                await input.CopyToAsync(output);
                paths.Add(target);
            }
            if (paths.Count == 0) throw new IOException("请选择照片或 RAW 文件。");
            var importedPaths = paths.ToArray();
            var galleries = await UpdateAsync(all =>
            {
                if (all.FirstOrDefault(g => g.Id == galleryId) is not { } target) throw new IOException("图库已被移除。");
                if (target.External is not null) throw new IOException("外置存储图库只读。");
                return all.Select(g => g.Id == galleryId ? AddFiles(g, importedPaths) : g).ToArray();
            });
            return (galleries, importedPaths);
        }
        catch
        {
            foreach (var folder in managed) Directory.Delete(folder, recursive: true);
            throw;
        }
    }

    public void DeleteManagedImports(IEnumerable<string> paths)
    {
        var importsRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(directory, "Imports")))
            + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var path in paths.Distinct(Paths))
        {
            try
            {
                var full = Path.GetFullPath(path);
                if (!full.StartsWith(importsRoot, comparison)) continue;
                if (File.Exists(full)) File.Delete(full);
                var parent = Path.GetDirectoryName(full);
                if (parent is not null && Directory.Exists(parent)
                    && parent.StartsWith(importsRoot, comparison)
                    && !Directory.EnumerateFileSystemEntries(parent).Any())
                    Directory.Delete(parent);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
    }

    internal static string[] Include(IEnumerable<string> existing, IEnumerable<string> additions) =>
        existing.Concat(additions.Select(Path.GetFullPath)).Distinct(Paths).ToArray();

    internal static string[] IncludeFolders(IEnumerable<string> existing, IEnumerable<string> additions) =>
        existing.Concat(additions).Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p))).Distinct(Paths).ToArray();

    internal static bool ContainsFolder(PhotoGallery gallery, string? folder) => !string.IsNullOrWhiteSpace(folder) &&
        gallery.Folders.Any(f => ExternalGallery.Contains(Path.TrimEndingDirectorySeparator(f), folder));

    internal static PhotoGallery AddFiles(PhotoGallery gallery, string[] files) => gallery with
    {
        Files = Include(gallery.Files, files),
        AddedOrder = Include(gallery.AddedOrder ?? gallery.Files, files),
        Excluded = gallery.Excluded.Except(files, Paths).ToArray()
    };

    internal static PhotoGallery RemoveFiles(PhotoGallery gallery, string[] paths)
    {
        if (gallery.External is { } external)
        {
            var additions = new List<string>(paths.Length);
            foreach (var path in paths)
            {
                if (!external.ContainsPath(path)) continue;
                try { additions.Add(ExternalGallery.Relative(external.Volume.Root, path)); }
                catch (IOException) { }
            }
            return gallery with
            {
                Excluded = gallery.Excluded.Concat(additions).Distinct(Paths).ToArray()
            };
        }
        return gallery with
        {
            Files = gallery.Files.Except(paths, Paths).ToArray(),
            AddedOrder = gallery.AddedOrder?.Except(paths, Paths).ToArray(),
            Excluded = Include(gallery.Excluded, paths.Where(path => ContainsFolder(gallery, Path.GetDirectoryName(path))))
        };
    }

    internal static PhotoGallery RenameFile(PhotoGallery gallery, string source, string target)
    {
        string[] Replace(string[] paths) => paths.Select(p => Paths.Equals(p, source) ? target : p).Distinct(Paths).ToArray();
        return gallery with { Files = Replace(gallery.Files), Excluded = Replace(gallery.Excluded), AddedOrder = gallery.AddedOrder is { } order ? Replace(order) : null };
    }
}
