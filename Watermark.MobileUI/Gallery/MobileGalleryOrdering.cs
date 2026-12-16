using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Gallery;

public enum MobileGalleryFileFilter { All, Raw, Jpeg, Other }

public sealed record MobileGalleryFilter(string Search = "", MobileGalleryFileFilter Format = MobileGalleryFileFilter.All,
    bool FavoriteOnly = false, int MinimumRating = 0, PhotoShape? Shape = null, string? Camera = null)
{
    public bool NeedsMetadata => Search.Length > 0 || Shape.HasValue || Camera is not null;
}

public sealed record MobilePhotoListResult(
    DesktopAssetRow[] Rows,
    Dictionary<string, MobilePhotoEntry> ById,
    PhotoListSnapshot Snapshot,
    MobilePhotoEntry[] VisibleEntries);

public static class MobileGalleryOrdering
{
    private static readonly long UnixEpochTicks = DateTimeOffset.UnixEpoch.Ticks;

    public static readonly PhotoListOptions DefaultOptions = new(PhotoSort.Modified, Descending: true, PhotoGroup.None, IgnoreFileFormat: false);

    public static readonly (PhotoSort Key, string Label)[] Sorts =
    [
        (PhotoSort.Modified, "修改日期"),
        (PhotoSort.Name, "名称"),
        (PhotoSort.Size, "大小"),
        (PhotoSort.Type, "文件类型"),
        (PhotoSort.Added, "添加顺序")
    ];

    public static readonly (PhotoGroup Key, string Label)[] GalleryGroups =
    [
        (PhotoGroup.None, "不分组"),
        (PhotoGroup.Year, "年"),
        (PhotoGroup.Type, "文件类型"),
        (PhotoGroup.Folder, "文件夹"),
        (PhotoGroup.Rating, "评分")
    ];

    public static readonly (PhotoGroup Key, string Label)[] AlbumGroups =
    [
        (PhotoGroup.None, "不分组"),
        (PhotoGroup.Year, "年"),
        (PhotoGroup.Type, "文件类型"),
        (PhotoGroup.Rating, "评分")
    ];

    public static (PhotoGroup Key, string Label)[] GroupsFor(bool allowFolderGroup) =>
        allowFolderGroup ? GalleryGroups : AlbumGroups;

    public static PhotoListOptions NormalizeMobileOptions(PhotoListOptions options, bool allowFolderGroup = true)
    {
        var sort = options.Sort switch
        {
            PhotoSort.Taken or PhotoSort.Created => PhotoSort.Modified,
            PhotoSort.Modified or PhotoSort.Name or PhotoSort.Size or PhotoSort.Type or PhotoSort.Added => options.Sort,
            _ => PhotoSort.Modified
        };
        var group = options.Group switch
        {
            PhotoGroup.Day or PhotoGroup.Month or PhotoGroup.Year => PhotoGroup.Year,
            PhotoGroup.Folder => allowFolderGroup ? PhotoGroup.Folder : PhotoGroup.None,
            PhotoGroup.None or PhotoGroup.Type or PhotoGroup.Rating => options.Group,
            _ => PhotoGroup.None
        };
        return options.Sort == sort && options.Group == group
            ? options
            : options with { Sort = sort, Group = group };
    }

    public static MobilePhotoListResult BuildSnapshot(
        IEnumerable<MobilePhotoEntry> entries,
        MobilePhotoBrowserStateRecord state,
        IReadOnlyDictionary<string, WMPhotoMetadata>? metadata,
        MobileGalleryFilter filter,
        PhotoListOptions options,
        bool favorites,
        string? tag)
    {
        var (rows, byId) = BuildRows(entries, state, metadata, filter, favorites, tag);
        var snapshot = new PhotoListSnapshot(rows, options, PhotoFilter.All);
        var visible = new MobilePhotoEntry[snapshot.VisibleRows.Count];
        for (var i = 0; i < visible.Length; i++)
            visible[i] = byId[snapshot.VisibleRows[i].Id];
        return new(rows, byId, snapshot, visible);
    }

    public static MobilePhotoListResult BuildAlbumSnapshot(
        IEnumerable<MobilePhotoEntry> entries,
        string albumName,
        MobilePhotoBrowserStateRecord state,
        IReadOnlyDictionary<string, WMPhotoMetadata>? metadata,
        PhotoListOptions options)
    {
        var (rows, byId) = BuildAlbumRows(entries, albumName, state, metadata);
        var snapshot = new PhotoListSnapshot(rows, options, PhotoFilter.All);
        var visible = new MobilePhotoEntry[snapshot.VisibleRows.Count];
        for (var i = 0; i < visible.Length; i++)
            visible[i] = byId[snapshot.VisibleRows[i].Id];
        return new(rows, byId, snapshot, visible);
    }

    internal static (DesktopAssetRow[] Rows, Dictionary<string, MobilePhotoEntry> ById) BuildRows(
        IEnumerable<MobilePhotoEntry> entries,
        MobilePhotoBrowserStateRecord state,
        IReadOnlyDictionary<string, WMPhotoMetadata>? metadata,
        MobileGalleryFilter filter,
        bool favorites,
        string? tag)
    {
        var desktopFilter = new PhotoFilter(Query: filter.Search, Favorite: filter.FavoriteOnly || favorites ? true : null,
            Tags: tag is null ? null : [tag], Cameras: filter.Camera is null ? null : [filter.Camera], Shape: filter.Shape);
        var hasMetadata = metadata is { Count: > 0 };
        var countHint = entries is ICollection<MobilePhotoEntry> col ? col.Count : 0;
        var byId = new Dictionary<string, MobilePhotoEntry>(countHint, StringComparer.Ordinal);
        var rows = new List<DesktopAssetRow>(countHint);
        var addedOrder = 0L;
        foreach (var entry in entries)
        {
            var note = MobilePhotoBrowserStateStore.GetNote(state, entry);
            if (note.Rating < filter.MinimumRating || !MatchesFormat(entry, filter.Format)) continue;
            var rawExif = hasMetadata ? metadata!.GetValueOrDefault(entry.EntryId) : null;
            var photo = ResolveRowPhoto(rawExif);
            var path = Path.IsPathFullyQualified(entry.SourceUriOrPath) ? entry.SourceUriOrPath : entry.RelativePath;
            var folder = Path.GetDirectoryName(path);
            var notes = BuildNotes(note, photo);
            var thumbnailKey = FormattableString.Invariant($"{entry.EntryId}|{entry.FileSize}|{entry.ModifiedUnixMs}");
            var row = new DesktopAssetRow(entry.EntryId, entry.DisplayName, false,
                ThumbnailKey: thumbnailKey,
                Facts: new(
                    Bytes: entry.FileSize >= 0 ? entry.FileSize : null,
                    Created: ToUtcTicks(entry.CreatedUnixMs),
                    Modified: EffectiveModifiedTicks(entry),
                    Added: addedOrder++,
                    Photo: photo, Notes: notes, Folder: folder,
                    Place: photo?.Latitude is { } latitude && photo.Longitude is { } longitude ? $"{latitude:0.###}, {longitude:0.###}" : null),
                External: entry.IsExternal,
                Offline: entry.IsExternal && string.IsNullOrEmpty(entry.SourceUriOrPath));
            if (!desktopFilter.Matches(row) || !byId.TryAdd(entry.EntryId, entry)) continue;
            rows.Add(row);
        }
        return (rows.ToArray(), byId);
    }

    internal static (DesktopAssetRow[] Rows, Dictionary<string, MobilePhotoEntry> ById) BuildAlbumRows(
        IEnumerable<MobilePhotoEntry> entries,
        string albumName,
        MobilePhotoBrowserStateRecord state,
        IReadOnlyDictionary<string, WMPhotoMetadata>? metadata)
    {
        var hasMetadata = metadata is { Count: > 0 };
        var countHint = entries is ICollection<MobilePhotoEntry> col ? col.Count : 0;
        var byId = new Dictionary<string, MobilePhotoEntry>(countHint, StringComparer.Ordinal);
        var rows = new List<DesktopAssetRow>(countHint);
        var addedOrder = 0L;
        foreach (var entry in entries)
        {
            if (!byId.TryAdd(entry.EntryId, entry)) continue;
            var note = MobilePhotoBrowserStateStore.GetNote(state, entry);
            var rawExif = hasMetadata ? metadata!.GetValueOrDefault(entry.EntryId) : null;
            var photo = ResolveRowPhoto(rawExif);
            var path = Path.IsPathFullyQualified(entry.SourceUriOrPath) ? entry.SourceUriOrPath : entry.RelativePath;
            var dir = Path.GetDirectoryName(path);
            var folder = string.IsNullOrWhiteSpace(dir) ? albumName : dir;
            var notes = BuildNotes(note, photo);
            var thumbnailKey = FormattableString.Invariant($"{entry.EntryId}|{entry.FileSize}|{entry.ModifiedUnixMs}");
            rows.Add(new DesktopAssetRow(entry.EntryId, entry.DisplayName, false,
                ThumbnailKey: thumbnailKey,
                Facts: new(
                    Bytes: entry.FileSize >= 0 ? entry.FileSize : null,
                    Created: ToUtcTicks(entry.CreatedUnixMs),
                    Modified: EffectiveModifiedTicks(entry),
                    Added: addedOrder++,
                    Photo: photo, Notes: notes, Folder: folder,
                    Place: photo?.Latitude is { } latitude && photo.Longitude is { } longitude ? $"{latitude:0.###}, {longitude:0.###}" : null),
                External: entry.IsExternal,
                Offline: entry.IsExternal && string.IsNullOrEmpty(entry.SourceUriOrPath)));
        }
        return (rows.ToArray(), byId);
    }

    private static long? ToUtcTicks(long unixMs) =>
        MobilePhotoExtensions.IsValidPhotoTimestamp(unixMs)
            ? unixMs * TimeSpan.TicksPerMillisecond + UnixEpochTicks
            : null;

    private static long? EffectiveModifiedTicks(MobilePhotoEntry entry) =>
        ToUtcTicks(entry.ModifiedUnixMs) ?? ToUtcTicks(entry.CreatedUnixMs);

    private static WMPhotoMetadata? ResolveRowPhoto(WMPhotoMetadata? exif) =>
        exif is null ? null : (exif.DateTimeOriginal is null ? exif : exif with { DateTimeOriginal = null });

    private static PhotoNotes BuildNotes(MobilePhotoNoteRecord note, WMPhotoMetadata? photo)
    {
        var description = photo is null ||
            (string.IsNullOrEmpty(photo.Make) && string.IsNullOrEmpty(photo.Model) &&
             string.IsNullOrEmpty(photo.LensMake) && string.IsNullOrEmpty(photo.LensModel))
            ? ""
            : $"{photo.Make} {photo.Model} {photo.LensMake} {photo.LensModel}";
        return new PhotoNotes(note.Favorite, note.Rating, Description: description) { Tags = note.Tags };
    }

    internal static (MobilePhotoEntry Entry, string? Group)[] Apply(IEnumerable<MobilePhotoEntry> entries,
        MobilePhotoBrowserStateRecord state, IReadOnlyDictionary<string, WMPhotoMetadata> metadata,
        MobileGalleryFilter filter, PhotoListOptions options, bool favorites, string? tag)
    {
        var (rows, byId) = BuildRows(entries, state, metadata, filter, favorites, tag);
        return PhotoListOrdering.Order(rows, options).Select(row =>
            (byId[row.Id], options.Group == PhotoGroup.None ? null : PhotoListOrdering.GroupKey(row, options.Group) ?? "未知")).ToArray();
    }

    public static bool NeedsMetadata(PhotoListOptions options) =>
        options.Sort is PhotoSort.Taken or PhotoSort.Dimensions ||
        options.Group is PhotoGroup.Day or PhotoGroup.Month or PhotoGroup.Camera or PhotoGroup.Lens or PhotoGroup.Place;

    private static bool MatchesFormat(MobilePhotoEntry entry, MobileGalleryFileFilter format)
    {
        var raw = MobilePhotoExtensions.IsRawExtension(entry.Extension);
        var jpeg = MobilePhotoExtensions.NormalizeExtension(entry.Extension) is ".jpg" or ".jpeg";
        return format switch
        {
            MobileGalleryFileFilter.Raw => raw,
            MobileGalleryFileFilter.Jpeg => jpeg,
            MobileGalleryFileFilter.Other => !raw && !jpeg,
            _ => true
        };
    }
}
