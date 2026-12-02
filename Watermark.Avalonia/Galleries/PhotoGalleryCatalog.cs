using System.Text.Json;
using System.Text.Json.Serialization;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Galleries;

internal sealed record PhotoGallery(string Id, string Name, string[] Folders, string[] Files, string[] Excluded)
{
    public static PhotoGallery Create(string name) => new(Guid.NewGuid().ToString("N"), name, [], [], []);
    public override string ToString() => Name;
}

[JsonSerializable(typeof(PhotoGallery[]))]
internal partial class GalleryJsonContext : JsonSerializerContext;

internal sealed class PhotoGalleryCatalog(string directory)
{
    internal static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private string ConfigPath => Path.Combine(directory, "galleries.json");

    public async Task<PhotoGallery[]> ReadAsync()
    {
        try
        {
            using var stream = new FileStream(ConfigPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return await JsonSerializer.DeserializeAsync(stream, GalleryJsonContext.Default.PhotoGalleryArray)
                ?? throw new InvalidDataException("图库配置为空。");
        }
        catch (FileNotFoundException) { return DefaultCatalog(); }
        catch (DirectoryNotFoundException) { return DefaultCatalog(); }
    }

    private static PhotoGallery[] DefaultCatalog() => [new("default", "我的图库", [], [], [])];

    // Reload under the writer lock: different windows can edit different galleries concurrently.
    public async Task<PhotoGallery[]> UpdateAsync(Func<PhotoGallery[], PhotoGallery[]> update,
        Action? beforeReplace = null, Action? rollback = null)
    {
        Directory.CreateDirectory(directory);
        using var writer = await AcquireWriterAsync();
        var updated = update(await ReadAsync());
        var temp = ConfigPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = File.Create(temp))
                await JsonSerializer.SerializeAsync(stream, updated, GalleryJsonContext.Default.PhotoGalleryArray);
            beforeReplace?.Invoke();
            try { File.Move(temp, ConfigPath, overwrite: true); }
            catch { rollback?.Invoke(); throw; }
            return updated;
        }
        finally { File.Delete(temp); }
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
                if (!all.Any(g => g.Id == galleryId)) throw new IOException("图库已被移除。");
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

    private async Task<FileStream> AcquireWriterAsync()
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return new FileStream(ConfigPath + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None); }
            catch (IOException) when (attempt < 50) { await Task.Delay(40); }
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
        Excluded = gallery.Excluded.Except(files, Paths).ToArray()
    };

    internal static PhotoGallery RemoveFiles(PhotoGallery gallery, string[] paths) => gallery with
    {
        Files = gallery.Files.Except(paths, Paths).ToArray(),
        Excluded = Include(gallery.Excluded, paths.Where(path => ContainsFolder(gallery, Path.GetDirectoryName(path))))
    };

    internal static PhotoGallery RenameFile(PhotoGallery gallery, string source, string target)
    {
        string[] Replace(string[] paths) => paths.Select(p => Paths.Equals(p, source) ? target : p).Distinct(Paths).ToArray();
        return gallery with { Files = Replace(gallery.Files), Excluded = Replace(gallery.Excluded) };
    }
}
