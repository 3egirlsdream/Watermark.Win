using System.Text.Json.Serialization;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Galleries;

internal sealed record PhotoGallery(string Id, string Name, string[] Folders, string[] Files, string[] Excluded, string[]? AddedOrder = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExternalGallery? External { get; init; }
    public static PhotoGallery Create(string name) => new(Guid.NewGuid().ToString("N"), name, [], [], []);
    public override string ToString() => Name;
}

[JsonSerializable(typeof(PhotoGallery[]))]
internal partial class GalleryJsonContext : JsonSerializerContext;

internal sealed class PhotoGalleryCatalog(string directory)
{
    internal static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly AtomicGalleryJson<PhotoGallery[]> config = new(Path.Combine(directory, "galleries.json"),
        GalleryJsonContext.Default.PhotoGalleryArray, () => [new("default", "我的图库", [], [], [])]);

    public Task<PhotoGallery[]> ReadAsync() => config.ReadAsync();
    public Task<PhotoGallery[]> UpdateAsync(Func<PhotoGallery[], PhotoGallery[]> update, Action? beforeReplace = null,
        Action? rollback = null) => config.UpdateAsync(update, beforeReplace, rollback);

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

    internal static bool ContainsFolder(PhotoGallery gallery, string? folder) => folder is not null &&
        gallery.Folders.Any(f => Paths.Equals(Path.TrimEndingDirectorySeparator(f), folder));

    internal static PhotoGallery AddFiles(PhotoGallery gallery, string[] files) => gallery with
    {
        Files = Include(gallery.Files, files),
        AddedOrder = Include(gallery.AddedOrder ?? gallery.Files, files),
        Excluded = gallery.Excluded.Except(files, Paths).ToArray()
    };

    internal static PhotoGallery RemoveFiles(PhotoGallery gallery, string[] paths) => gallery with
    {
        Files = gallery.Files.Except(paths, Paths).ToArray(),
        AddedOrder = gallery.AddedOrder?.Except(paths, Paths).ToArray(),
        Excluded = Include(gallery.Excluded, paths.Where(path => ContainsFolder(gallery, Path.GetDirectoryName(path))))
    };

    internal static PhotoGallery RenameFile(PhotoGallery gallery, string source, string target)
    {
        string[] Replace(string[] paths) => paths.Select(p => Paths.Equals(p, source) ? target : p).Distinct(Paths).ToArray();
        return gallery with { Files = Replace(gallery.Files), Excluded = Replace(gallery.Excluded), AddedOrder = gallery.AddedOrder is { } order ? Replace(order) : null };
    }
}
