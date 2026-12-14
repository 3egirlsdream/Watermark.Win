using System.Text.Json.Serialization;

namespace Watermark.Avalonia.Galleries;

public sealed record ExternalStorageVolume(string Id, string Name, string Root);
public interface IExternalStorageService
{
    IReadOnlyList<ExternalStorageVolume> GetVolumes();
}

internal sealed class ExternalStorageService : IExternalStorageService
{
    public IReadOnlyList<ExternalStorageVolume> GetVolumes()
    {
        var volumes = new List<ExternalStorageVolume>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                var volume = OperatingSystem.IsWindows() ? WindowsExternalStorage.Read(drive)
                    : OperatingSystem.IsMacOS() ? MacExternalStorage.Read(drive.Name) : null;
                if (volume is not null) volumes.Add(volume);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return volumes.OrderBy(v => v.Root, PhotoGalleryCatalog.Paths).ToArray();
    }
}

internal sealed record ExternalFile(string RelativePath, long Length, long Modified, long Created);

internal sealed record ExternalGallery(ExternalStorageVolume Volume, string Subfolder, ExternalFile[] Inventory, string[]? Subfolders = null)
{
    [JsonIgnore] public string[] EffectiveSubfolders => Subfolders is { Length: > 0 } list ? list : [Subfolder];
    [JsonIgnore] public string[] Roots => EffectiveSubfolders.Select(s => Resolve(Volume.Root, s)).ToArray();
    [JsonIgnore] public string Root => Roots[0];
    [JsonIgnore] public string RelativeBase => EffectiveSubfolders.Length == 1 ? Roots[0] : Volume.Root;

    internal bool ContainsPath(string path) => Roots.Any(root => Contains(root, path));

    internal bool SameScope(ExternalGallery other) =>
        string.Equals(Volume.Id, other.Volume.Id, StringComparison.OrdinalIgnoreCase)
        && EffectiveSubfolders.OrderBy(s => s, PhotoGalleryCatalog.Paths)
            .SequenceEqual(other.EffectiveSubfolders.OrderBy(s => s, PhotoGalleryCatalog.Paths), PhotoGalleryCatalog.Paths);

    internal static ExternalGallery Create(ExternalStorageVolume volume, string folder) => Create(volume, [folder]);

    internal static ExternalGallery Create(ExternalStorageVolume volume, IEnumerable<string> folders)
    {
        var normalized = new List<string>();
        var seen = new HashSet<string>(PhotoGalleryCatalog.Paths);
        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            var relative = Relative(volume.Root, folder);
            RequirePhysicalPath(folder, volume.Root);
            if (seen.Add(relative)) normalized.Add(relative);
        }
        if (normalized.Count == 0) throw new IOException("请至少选择一个外置存储目录。");
        if (normalized.Contains(".", PhotoGalleryCatalog.Paths))
            return new(volume, ".", [], null);
        return new(volume, normalized[0], [], normalized.Count > 1 ? normalized.ToArray() : null);
    }

    internal static bool Contains(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    internal static string Relative(string root, string path) => Contains(root, path)
        ? Path.GetRelativePath(root, path) : throw new IOException("所选目录或文件不在指定存储卷内。");

    internal static string Resolve(string root, string relative)
    {
        if (Path.IsPathRooted(relative)) throw new IOException("图库清单中包含无效的相对路径。");
        var full = Path.GetFullPath(relative, root);
        Relative(root, full);
        return full;
    }

    // Never follow a redirected component into another source or destination volume.
    internal static void RequirePhysicalPath(string path, string? boundary = null)
    {
        for (var info = new FileInfo(Path.GetFullPath(path)); info is not null;
             info = Path.GetDirectoryName(info.FullName) is { } parent ? new FileInfo(parent) : null)
        {
            if (info.LinkTarget is not null) throw new IOException("请选择真实目录，路径中包含链接或重解析点。");
            if ((File.Exists(info.FullName) || Directory.Exists(info.FullName)) &&
                (File.GetAttributes(info.FullName) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("路径中包含重解析点。");
            if (PhotoGalleryCatalog.Paths.Equals(info.FullName, boundary)) break;
        }
    }

    // Volume-relative identity is shared by overlapping galleries and survives drive-letter reuse.
    internal string NoteKey(string path) => NotePrefix + Relative(Volume.Root, path);
    internal string NotePrefix => "external:" + Volume.Id + "/";

    internal string[] ResolveExcludedPaths(string[]? excluded)
    {
        if (excluded is null or { Length: 0 }) return [];
        var resolved = new List<string>(excluded.Length);
        var seen = new HashSet<string>(PhotoGalleryCatalog.Paths);
        foreach (var entry in excluded)
        {
            if (string.IsNullOrWhiteSpace(entry)) continue;
            try
            {
                var full = Path.IsPathRooted(entry) ? Path.GetFullPath(entry) : Resolve(Volume.Root, entry);
                if (seen.Add(full)) resolved.Add(full);
            }
            catch (Exception e) when (e is IOException or ArgumentException) { }
        }
        return resolved.ToArray();
    }

    internal GalleryFile[] OfflineFiles(string[]? excluded = null)
    {
        var excludedSet = ResolveExcludedPaths(excluded).ToHashSet(PhotoGalleryCatalog.Paths);
        var roots = Roots;
        var baseRoot = RelativeBase;
        return Inventory.Select(f =>
        {
            var full = Resolve(baseRoot, f.RelativePath);
            var source = roots.FirstOrDefault(r => Contains(r, full)) ?? baseRoot;
            return new GalleryFile(full, f.Length, f.Modified, source, false, f.Created);
        }).Where(f => !excludedSet.Contains(f.Path)).ToArray();
    }
}
