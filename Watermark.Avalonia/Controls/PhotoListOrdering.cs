using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public enum PhotoSort { Added, Taken, Created, Modified, Name, Size, Dimensions, Duration, Random, Type }
public enum PhotoGroup { None, Folder, Type, Day, Month, Year, Rating, Pick, Place, Camera, Lens }
public enum PhotoPick { None, Accepted, Rejected }

public sealed record PhotoNotes(bool Favorite = false, int Rating = 0, PhotoPick Pick = PhotoPick.None, string Title = "", string Description = "")
{
    private readonly string[] tags = [];
    public string[] Tags { get => tags; init => tags = value ?? []; }

    public bool HasTag(string tag) => Tags.Contains(tag, StringComparer.OrdinalIgnoreCase);

    public PhotoNotes SetTag(string tag, bool present)
    {
        tag = tag.Trim();
        if (tag.Length == 0 || HasTag(tag) == present) return this;
        return this with { Tags = present ? [.. Tags, tag] : Tags.Where(t => !StringComparer.OrdinalIgnoreCase.Equals(t, tag)).ToArray() };
    }
}
public sealed record PhotoListOptions(PhotoSort Sort = PhotoSort.Added, bool Descending = false, PhotoGroup Group = PhotoGroup.None, int Seed = 1);

public sealed class PhotoListSnapshot
{
    public IReadOnlyList<DesktopAssetRow> Rows { get; }
    internal PhotoListOptions Options { get; }
    internal PhotoFilter Filter { get; }
    internal IReadOnlyList<DesktopAssetRow> VisibleRows { get; }
    internal IReadOnlyList<(int Start, int Count, string Label)> Sections { get; }

    public PhotoListSnapshot(IReadOnlyList<DesktopAssetRow> rows, PhotoListOptions options, PhotoFilter filter)
    {
        Rows = rows;
        Options = options;
        Filter = filter;
        var matches = filter == PhotoFilter.All ? rows : rows.Where(filter.Matches).ToArray();
        VisibleRows = PhotoListOrdering.Order(matches, options);
        Sections = PhotoGroupLayout.BuildSections(VisibleRows, options.Group);
    }
}

public sealed record PhotoFileFacts(long? Bytes = null, long? Created = null, long? Modified = null, long? Added = null,
    WMPhotoMetadata? Photo = null, long? DurationMs = null, string? Place = null, PhotoNotes? Notes = null, string? Folder = null)
{
    public string? SizeText => Bytes switch
    {
        null or < 0 => null,
        < 1024 => $"{Bytes} B",
        < 1048576 => $"{Bytes / 1024d:0.#} KB",
        < 1073741824 => $"{Bytes / 1048576d:0.##} MB",
        _ => $"{Bytes / 1073741824d:0.##} GB"
    };
}

internal static class PhotoListOrdering
{
    internal static readonly (PhotoSort Key, string Label)[] Sorts = [(PhotoSort.Taken,"拍摄日期"), (PhotoSort.Created,"创建日期"),
        (PhotoSort.Modified,"修改日期"), (PhotoSort.Name,"名称"), (PhotoSort.Size,"大小"), (PhotoSort.Dimensions,"尺寸"),
        (PhotoSort.Type,"文件类型"), (PhotoSort.Duration,"时长"), (PhotoSort.Random,"随机"), (PhotoSort.Added,"添加顺序")];
    internal static readonly (PhotoGroup Key, string Label)[] Groups = [(PhotoGroup.None,"不分组"), (PhotoGroup.Folder,"文件夹"),
        (PhotoGroup.Type,"文件类型"), (PhotoGroup.Day,"日"), (PhotoGroup.Month,"月"), (PhotoGroup.Year,"年"), (PhotoGroup.Rating,"评分"),
        (PhotoGroup.Pick,"选片"), (PhotoGroup.Place,"地点"), (PhotoGroup.Camera,"相机"), (PhotoGroup.Lens,"镜头")];

    internal static StringComparer GroupComparer(PhotoGroup group) => group == PhotoGroup.Folder && OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static string? GroupKey(DesktopAssetRow row, PhotoGroup group)
    {
        var facts = row.Facts;
        var photo = facts?.Photo;
        var path = row.WorkspaceMedia is { } m ? (Path.IsPathFullyQualified(m.OriginalReference) ? m.OriginalReference : m.Artifact.FilePath) : row.Id;
        return group switch
        {
            PhotoGroup.None => null,
            PhotoGroup.Folder => facts?.Folder ?? Path.GetDirectoryName(path),
            PhotoGroup.Type => row.FileType,
            PhotoGroup.Day => photo?.DateTimeOriginal?.ToString("yyyy-MM-dd"),
            PhotoGroup.Month => photo?.DateTimeOriginal?.ToString("yyyy-MM"),
            PhotoGroup.Year => photo?.DateTimeOriginal?.ToString("yyyy"),
            PhotoGroup.Rating => facts?.Notes?.Rating is > 0 and var rating ? $"{rating} 星" : "未评分",
            PhotoGroup.Pick => PhotoPickOptions.Label(facts?.Notes?.Pick ?? PhotoPick.None),
            PhotoGroup.Place => facts?.Place,
            PhotoGroup.Camera => photo?.Model ?? photo?.Make,
            PhotoGroup.Lens => photo?.LensModel ?? photo?.LensMake,
            _ => null
        };
    }

    public static IReadOnlyList<DesktopAssetRow> Order(IReadOnlyList<DesktopAssetRow> rows, PhotoListOptions options)
    {
        IEnumerable<DesktopAssetRow> Numeric(Func<DesktopAssetRow, long?> key)
        {
            var known = rows.OrderBy(r => !key(r).HasValue);
            return options.Descending ? known.ThenByDescending(key) : known.ThenBy(key);
        }
        var sorted = options.Sort switch
        {
            PhotoSort.Name => options.Descending ? rows.OrderByDescending(r => r.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                : rows.OrderBy(r => r.DisplayName, StringComparer.CurrentCultureIgnoreCase),
            PhotoSort.Type => options.Descending
                ? rows.OrderByDescending(r => r.FileType, StringComparer.CurrentCultureIgnoreCase).ThenByDescending(r => r.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                : rows.OrderBy(r => r.FileType, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.DisplayName, StringComparer.CurrentCultureIgnoreCase),
            PhotoSort.Created => Numeric(r => r.Facts?.Created),
            PhotoSort.Modified => Numeric(r => r.Facts?.Modified),
            PhotoSort.Taken => Numeric(r => r.Facts?.Photo?.DateTimeOriginal?.Ticks),
            PhotoSort.Size => Numeric(r => r.Facts?.Bytes),
            PhotoSort.Dimensions => Numeric(r => (long?)r.Facts?.Photo?.Width * r.Facts?.Photo?.Height),
            PhotoSort.Duration => Numeric(r => r.Facts?.DurationMs),
            PhotoSort.Random => Numeric(r => RandomRank(r.Id, options.Seed)),
            _ => options.Descending ? rows.Reverse().OrderByDescending(r => r.Facts?.Added) : rows.OrderBy(r => r.Facts?.Added)
        };
        if (options.Group == PhotoGroup.None) return sorted.ToArray();
        return sorted.GroupBy(r => GroupKey(r, options.Group), GroupComparer(options.Group)).OrderBy(g => string.IsNullOrEmpty(g.Key))
            .ThenBy(g => g.Key, StringComparer.CurrentCulture).SelectMany(g => g).ToArray();
    }

    private static long RandomRank(string path, int seed)
    {
        ulong hash = 14695981039346656037UL ^ (uint)seed;
        foreach (var ch in path) hash = unchecked((hash ^ ch) * 1099511628211UL);
        return unchecked((long)(hash ^ (hash >> 33)) * -49064778989728563L);
    }
}
