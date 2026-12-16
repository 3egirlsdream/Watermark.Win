using System.Globalization;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public enum PhotoSort { Added, Taken, Created, Modified, Name, Size, Dimensions, Duration, Random, Type }
public enum PhotoGroup { None, Folder, Type, Day, Month, Year, Rating, Pick, ColorLabel, Place, Camera, Lens }
public enum PhotoPick { None, Accepted, Rejected }

public sealed record PhotoNotes(bool Favorite = false, int Rating = 0, PhotoPick Pick = PhotoPick.None, string Title = "", string Description = "")
{
    private readonly string[] tags = [];
    public WMPhotoColorLabel ColorLabel { get; init; } = WMPhotoColorLabel.None;
    public string[] Tags { get => tags; init => tags = value ?? []; }

    public bool HasTag(string tag) => Tags.Contains(tag, StringComparer.OrdinalIgnoreCase);

    public PhotoNotes SetTag(string tag, bool present)
    {
        tag = tag.Trim();
        if (tag.Length == 0 || HasTag(tag) == present) return this;
        return this with { Tags = present ? [.. Tags, tag] : Tags.Where(t => !StringComparer.OrdinalIgnoreCase.Equals(t, tag)).ToArray() };
    }
}
public sealed record PhotoListOptions(PhotoSort Sort = PhotoSort.Added, bool Descending = false, PhotoGroup Group = PhotoGroup.None, int Seed = 1, bool IgnoreFileFormat = false);

public sealed class PhotoListSnapshot
{
    public IReadOnlyList<DesktopAssetRow> Rows { get; }
    internal PhotoListOptions Options { get; }
    internal PhotoFilter Filter { get; }
    internal bool MergePhotos { get; }
    internal int FilteredSourceCount { get; }
    internal IReadOnlyList<DesktopAssetRow> VisibleRows { get; }
    internal IReadOnlyList<(int Start, int Count, string Label)> Sections { get; }

    public PhotoListSnapshot(IReadOnlyList<DesktopAssetRow> rows, PhotoListOptions options, PhotoFilter filter, bool mergePhotos = false)
    {
        Rows = rows;
        Options = options;
        Filter = filter;
        MergePhotos = mergePhotos;
        var matches = filter == PhotoFilter.All ? rows : rows.Where(filter.Matches).ToArray();
        FilteredSourceCount = matches.Count;
        var projected = mergePhotos ? PhotoMergeGrouper.Group(matches) : matches;
        VisibleRows = PhotoListOrdering.Order(projected, options);
        Sections = PhotoGroupLayout.BuildSections(VisibleRows, options);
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
        (PhotoGroup.Pick,"选片"), (PhotoGroup.ColorLabel,"颜色标签"), (PhotoGroup.Place,"地点"), (PhotoGroup.Camera,"相机"), (PhotoGroup.Lens,"镜头")];

    private static readonly long MinValidYearTicks = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
    private static readonly string[] CachedYears = Enumerable.Range(1970, 131).Select(y => y.ToString(CultureInfo.InvariantCulture)).ToArray();

    internal static StringComparer GroupComparer(PhotoGroup group) => group == PhotoGroup.Folder && OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static string? TryFormatTicksYear(long? ticks)
    {
        if (ticks is not { } value || value < MinValidYearTicks || value > DateTime.MaxValue.Ticks) return null;
        var year = new DateTime(value, DateTimeKind.Utc).ToLocalTime().Year;
        return year is >= 1970 and <= 2100 ? CachedYears[year - 1970] : year.ToString(CultureInfo.InvariantCulture);
    }

    private static bool IsUnknownGroupKey(PhotoGroup group, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return true;
        return group switch
        {
            PhotoGroup.Rating => key == "未评分",
            PhotoGroup.Pick => key == PhotoPickOptions.Label(PhotoPick.None),
            PhotoGroup.ColorLabel => key == PhotoColorLabelOptions.Label(WMPhotoColorLabel.None),
            _ => false
        };
    }

    private static IEnumerable<IGrouping<string?, T>> OrderGroups<T>(
        IEnumerable<IGrouping<string?, T>> grouped, PhotoGroup group, bool descending)
    {
        var ordered = grouped.OrderBy(g => IsUnknownGroupKey(group, g.Key));
        return descending
            ? ordered.ThenByDescending(g => g.Key, NaturalNameComparer.Instance)
            : ordered.ThenBy(g => g.Key, NaturalNameComparer.Instance);
    }

    public static string? GroupKey(DesktopAssetRow row, PhotoGroup group)
    {
        var facts = row.Facts;
        var photo = facts?.Photo;
        var path = row.WorkspaceMedia is { } m ? (Path.IsPathFullyQualified(m.OriginalReference) ? m.OriginalReference : m.Artifact.FilePath) : row.Id;
        return group switch
        {
            PhotoGroup.None => null,
            PhotoGroup.Folder => facts?.Folder ?? Path.GetDirectoryName(path),
            PhotoGroup.Type => row.MergeGroup switch
            {
                { Kind: PhotoMergeKind.RawJpgPair, BadgeTypes.Length: > 0 } pair => string.Join(" + ", pair.BadgeTypes),
                { Kind: PhotoMergeKind.SubAlbum } stack => stack.ReasonLabel,
                _ => row.FileType
            },
            PhotoGroup.Day => photo?.DateTimeOriginal?.ToString("yyyy-MM-dd"),
            PhotoGroup.Month => photo?.DateTimeOriginal?.ToString("yyyy-MM"),
            PhotoGroup.Year => photo?.DateTimeOriginal?.ToString("yyyy") ?? TryFormatTicksYear(facts?.Modified),
            PhotoGroup.Rating => facts?.Notes?.Rating is > 0 and var rating ? $"{rating} 星" : "未评分",
            PhotoGroup.Pick => PhotoPickOptions.Label(facts?.Notes?.Pick ?? PhotoPick.None),
            PhotoGroup.ColorLabel => PhotoColorLabelOptions.Label(facts?.Notes?.ColorLabel ?? WMPhotoColorLabel.None),
            PhotoGroup.Place => facts?.Place,
            PhotoGroup.Camera => photo?.Model ?? photo?.Make,
            PhotoGroup.Lens => photo?.LensModel ?? photo?.LensMake,
            _ => null
        };
    }

    public static IReadOnlyList<DesktopAssetRow> Order(IReadOnlyList<DesktopAssetRow> rows, PhotoListOptions options)
    {
        if (options.IgnoreFileFormat && rows.Count > 1)
            return OrderIgnoringFileFormat(rows, options);

        IEnumerable<DesktopAssetRow> Numeric(Func<DesktopAssetRow, long?> key)
        {
            var known = rows.OrderBy(r => !key(r).HasValue);
            var primary = options.Descending ? known.ThenByDescending(key) : known.ThenBy(key);
            return primary.ThenBy(r => r.DisplayName, NaturalNameComparer.Instance);
        }
        var sorted = options.Sort switch
        {
            PhotoSort.Name => options.Descending ? rows.OrderByDescending(r => r.DisplayName, NaturalNameComparer.Instance)
                : rows.OrderBy(r => r.DisplayName, NaturalNameComparer.Instance),
            PhotoSort.Type => options.Descending
                ? rows.OrderByDescending(r => r.FileType, StringComparer.CurrentCultureIgnoreCase).ThenByDescending(r => r.DisplayName, NaturalNameComparer.Instance)
                : rows.OrderBy(r => r.FileType, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.DisplayName, NaturalNameComparer.Instance),
            PhotoSort.Created => Numeric(r => r.Facts?.Created),
            PhotoSort.Modified => Numeric(r => r.Facts?.Modified),
            PhotoSort.Taken => Numeric(r => r.Facts?.Photo?.DateTimeOriginal?.UtcTicks),
            PhotoSort.Size => Numeric(r => r.Facts?.Bytes),
            PhotoSort.Dimensions => Numeric(r => (long?)r.Facts?.Photo?.Width * r.Facts?.Photo?.Height),
            PhotoSort.Duration => Numeric(r => r.Facts?.DurationMs),
            PhotoSort.Random => Numeric(r => RandomRank(r.Id, options.Seed)),
            _ => rows.Any(r => r.Facts?.Added is not null)
                ? Numeric(r => r.Facts?.Added)
                : (options.Descending ? rows.Reverse() : rows)
        };
        if (options.Group == PhotoGroup.None) return sorted.ToArray();
        return OrderGroups(sorted.GroupBy(r => GroupKey(r, options.Group), GroupComparer(options.Group)), options.Group, options.Descending)
            .SelectMany(g => g).ToArray();
    }

    internal static string StemKey(DesktopAssetRow row)
    {
        var stem = Path.GetFileNameWithoutExtension(row.DisplayName);
        return string.IsNullOrEmpty(stem) ? row.DisplayName : stem;
    }

    private static string BucketFolder(DesktopAssetRow row)
    {
        var folder = row.Facts?.Folder;
        if (!string.IsNullOrEmpty(folder)) return folder;
        var path = row.WorkspaceMedia is { } m ? (Path.IsPathFullyQualified(m.OriginalReference) ? m.OriginalReference : m.Artifact.FilePath) : row.Id;
        return Path.GetDirectoryName(path) ?? "";
    }

    internal static string? EffectiveGroupKeyForBucket(IReadOnlyList<DesktopAssetRow> bucket, PhotoGroup group)
    {
        if (group == PhotoGroup.None) return null;
        // Ignoring file format means different formats of the same name must not be split into separate Type groups.
        if (group == PhotoGroup.Type) return "全部格式";
        foreach (var row in bucket)
        {
            var key = GroupKey(row, group);
            if (!string.IsNullOrWhiteSpace(key)) return key;
        }
        return null;
    }

    internal static Dictionary<string, string?> BuildIgnoreFormatGroupLookup(IReadOnlyList<DesktopAssetRow> rows, PhotoGroup group)
    {
        var folderComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var buckets = new Dictionary<(string Folder, string Stem), List<DesktopAssetRow>>(new FolderStemComparer(folderComparer));
        foreach (var row in rows)
        {
            var key = (BucketFolder(row), StemKey(row));
            if (!buckets.TryGetValue(key, out var list))
            {
                list = [];
                buckets[key] = list;
            }
            list.Add(row);
        }

        var lookup = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var bucket in buckets.Values)
        {
            var groupKey = EffectiveGroupKeyForBucket(bucket, group);
            foreach (var row in bucket)
                lookup[row.Id] = groupKey;
        }
        return lookup;
    }

    private static IReadOnlyList<DesktopAssetRow> OrderIgnoringFileFormat(IReadOnlyList<DesktopAssetRow> rows, PhotoListOptions options)
    {
        var folderComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var map = new Dictionary<(string Folder, string Stem), List<DesktopAssetRow>>(new FolderStemComparer(folderComparer));
        var order = new List<(string Folder, string Stem)>();
        foreach (var row in rows)
        {
            var key = (BucketFolder(row), StemKey(row));
            if (!map.TryGetValue(key, out var list))
            {
                list = [];
                map[key] = list;
                order.Add(key);
            }
            list.Add(row);
        }

        var buckets = new List<(string Folder, string Stem, DesktopAssetRow[] Members, int OriginalIndex)>(order.Count);
        for (var i = 0; i < order.Count; i++)
        {
            var key = order[i];
            var members = map[key]
                .OrderBy(r => r.FileType, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(r => r.DisplayName, NaturalNameComparer.Instance)
                .ToArray();
            buckets.Add((key.Folder, key.Stem, members, i));
        }

        long? BucketNumeric(DesktopAssetRow[] members, Func<DesktopAssetRow, long?> selector)
        {
            long? best = null;
            foreach (var m in members)
            {
                if (selector(m) is not { } val) continue;
                if (best is null || (options.Descending ? val > best.Value : val < best.Value))
                    best = val;
            }
            return best;
        }

        IEnumerable<(string Folder, string Stem, DesktopAssetRow[] Members, int OriginalIndex)> SortNumeric(Func<DesktopAssetRow, long?> selector)
        {
            var withKey = buckets.Select(b => (Bucket: b, Value: BucketNumeric(b.Members, selector)));
            var known = withKey.OrderBy(x => !x.Value.HasValue);
            return (options.Descending
                ? known.ThenByDescending(x => x.Value).ThenBy(x => x.Bucket.Stem, NaturalNameComparer.Instance)
                : known.ThenBy(x => x.Value).ThenBy(x => x.Bucket.Stem, NaturalNameComparer.Instance))
                .Select(x => x.Bucket);
        }

        var sortedBuckets = options.Sort switch
        {
            PhotoSort.Name or PhotoSort.Type => options.Descending
                ? buckets.OrderByDescending(b => b.Stem, NaturalNameComparer.Instance).ThenByDescending(b => b.Folder, folderComparer)
                : buckets.OrderBy(b => b.Stem, NaturalNameComparer.Instance).ThenBy(b => b.Folder, folderComparer),
            PhotoSort.Created => SortNumeric(r => r.Facts?.Created),
            PhotoSort.Modified => SortNumeric(r => r.Facts?.Modified),
            PhotoSort.Taken => SortNumeric(r => r.Facts?.Photo?.DateTimeOriginal?.UtcTicks),
            PhotoSort.Size => SortNumeric(r => r.Facts?.Bytes),
            PhotoSort.Dimensions => SortNumeric(r => (long?)r.Facts?.Photo?.Width * r.Facts?.Photo?.Height),
            PhotoSort.Duration => SortNumeric(r => r.Facts?.DurationMs),
            PhotoSort.Random => options.Descending
                ? buckets.OrderByDescending(b => RandomRank($"{b.Folder}|{b.Stem.ToUpperInvariant()}", options.Seed))
                : buckets.OrderBy(b => RandomRank($"{b.Folder}|{b.Stem.ToUpperInvariant()}", options.Seed)),
            _ => options.Descending
                ? buckets.OrderByDescending(b => BucketNumeric(b.Members, r => r.Facts?.Added) ?? long.MaxValue).ThenByDescending(b => b.OriginalIndex)
                : buckets.OrderBy(b => BucketNumeric(b.Members, r => r.Facts?.Added) ?? long.MaxValue).ThenBy(b => b.OriginalIndex)
        };

        if (options.Group == PhotoGroup.None)
            return sortedBuckets.SelectMany(b => b.Members).ToArray();

        return OrderGroups(
                sortedBuckets.GroupBy(b => EffectiveGroupKeyForBucket(b.Members, options.Group), GroupComparer(options.Group)),
                options.Group,
                options.Descending)
            .SelectMany(g => g.SelectMany(b => b.Members))
            .ToArray();
    }

    private sealed class FolderStemComparer(StringComparer folderComparer) : IEqualityComparer<(string Folder, string Stem)>
    {
        public bool Equals((string Folder, string Stem) x, (string Folder, string Stem) y) =>
            folderComparer.Equals(x.Folder, y.Folder) && StringComparer.OrdinalIgnoreCase.Equals(x.Stem, y.Stem);

        public int GetHashCode((string Folder, string Stem) obj)
        {
            var hash = new HashCode();
            hash.Add(obj.Folder, folderComparer);
            hash.Add(obj.Stem, StringComparer.OrdinalIgnoreCase);
            return hash.ToHashCode();
        }
    }

    private static long RandomRank(string path, int seed)
    {
        ulong hash = 14695981039346656037UL ^ (uint)seed;
        foreach (var ch in path) hash = unchecked((hash ^ ch) * 1099511628211UL);
        return unchecked((long)(hash ^ (hash >> 33)) * -49064778989728563L);
    }

    private sealed class NaturalNameComparer : IComparer<string?>
    {
        public static readonly NaturalNameComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;

            var compareInfo = CultureInfo.CurrentCulture.CompareInfo;
            int ix = 0, iy = 0;
            int lx = x.Length, ly = y.Length;
            while (ix < lx && iy < ly)
            {
                var dx = IsAsciiDigit(x[ix]);
                var dy = IsAsciiDigit(y[iy]);
                if (dx && dy)
                {
                    var sx = ix;
                    while (ix < lx && IsAsciiDigit(x[ix])) ix++;
                    var sy = iy;
                    while (iy < ly && IsAsciiDigit(y[iy])) iy++;

                    var nzX = sx;
                    while (nzX < ix && x[nzX] == '0') nzX++;
                    var nzY = sy;
                    while (nzY < iy && y[nzY] == '0') nzY++;

                    var sigLenX = ix - nzX;
                    var sigLenY = iy - nzY;
                    if (sigLenX != sigLenY) return sigLenX.CompareTo(sigLenY);

                    for (var k = 0; k < sigLenX; k++)
                    {
                        var cmp = x[nzX + k].CompareTo(y[nzY + k]);
                        if (cmp != 0) return cmp;
                    }
                    continue;
                }

                var tx = ix;
                while (ix < lx && !IsAsciiDigit(x[ix])) ix++;
                var ty = iy;
                while (iy < ly && !IsAsciiDigit(y[iy])) iy++;

                if (tx == ix || ty == iy)
                {
                    var cmp = compareInfo.Compare(x.AsSpan(tx, lx - tx), y.AsSpan(ty, ly - ty), CompareOptions.IgnoreCase);
                    if (cmp != 0) return cmp;
                    return string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
                }

                var textCmp = compareInfo.Compare(x.AsSpan(tx, ix - tx), y.AsSpan(ty, iy - ty), CompareOptions.IgnoreCase);
                if (textCmp != 0) return textCmp;
            }

            if (ix < lx) return 1;
            if (iy < ly) return -1;
            return compareInfo.Compare(x, y, CompareOptions.IgnoreCase);
        }

        private static bool IsAsciiDigit(char c) => (uint)(c - '0') <= 9;
    }
}
