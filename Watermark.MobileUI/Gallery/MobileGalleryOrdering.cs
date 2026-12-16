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

internal static class MobileGalleryOrdering
{
    internal static (DesktopAssetRow[] Rows, Dictionary<string, MobilePhotoEntry> ById) BuildRows(IEnumerable<MobilePhotoEntry> entries,
        MobilePhotoBrowserStateRecord state, IReadOnlyDictionary<string, WMPhotoMetadata> metadata,
        MobileGalleryFilter filter, bool favorites, string? tag)
    {
        var desktopFilter = new PhotoFilter(Query: filter.Search, Favorite: filter.FavoriteOnly || favorites ? true : null,
            Tags: tag is null ? null : [tag], Cameras: filter.Camera is null ? null : [filter.Camera], Shape: filter.Shape);
        var byId = new Dictionary<string, MobilePhotoEntry>(StringComparer.Ordinal);
        var rows = new List<DesktopAssetRow>();
        var addedOrder = 0L;
        foreach (var entry in entries)
        {
            var note = MobilePhotoBrowserStateStore.GetNote(state, entry);
            if (note.Rating < filter.MinimumRating || !MatchesFormat(entry, filter.Format)) continue;
            var photo = ResolvePhotoMetadata(entry, metadata.GetValueOrDefault(entry.EntryId));
            var path = Path.IsPathFullyQualified(entry.SourceUriOrPath) ? entry.SourceUriOrPath : entry.RelativePath;
            var folder = Path.GetDirectoryName(path);
            var notes = new PhotoNotes(note.Favorite, note.Rating, Description: $"{photo?.Make} {photo?.Model} {photo?.LensMake} {photo?.LensModel}")
                { Tags = note.Tags };
            var thumbnailKey = FormattableString.Invariant($"{entry.EntryId}|{entry.FileSize}|{entry.ModifiedUnixMs}");
            var row = new DesktopAssetRow(entry.EntryId, entry.DisplayName, false,
                ThumbnailKey: thumbnailKey,
                Facts: new(
                    Bytes: entry.FileSize >= 0 ? entry.FileSize : null,
                    Created: entry.CreatedUnixMs > 0 ? entry.CreatedUnixMs : null,
                    Modified: entry.ModifiedUnixMs > 0 ? entry.ModifiedUnixMs : null,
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
        IReadOnlyDictionary<string, WMPhotoMetadata> metadata)
    {
        var byId = new Dictionary<string, MobilePhotoEntry>(StringComparer.Ordinal);
        var rows = new List<DesktopAssetRow>();
        var addedOrder = 0L;
        foreach (var entry in entries)
        {
            if (!byId.TryAdd(entry.EntryId, entry)) continue;
            var note = MobilePhotoBrowserStateStore.GetNote(state, entry);
            var photo = ResolvePhotoMetadata(entry, metadata.GetValueOrDefault(entry.EntryId));
            var path = Path.IsPathFullyQualified(entry.SourceUriOrPath) ? entry.SourceUriOrPath : entry.RelativePath;
            var folder = string.IsNullOrWhiteSpace(Path.GetDirectoryName(path)) ? albumName : Path.GetDirectoryName(path);
            var notes = new PhotoNotes(note.Favorite, note.Rating, Description: $"{photo?.Make} {photo?.Model} {photo?.LensMake} {photo?.LensModel}")
                { Tags = note.Tags };
            var thumbnailKey = FormattableString.Invariant($"{entry.EntryId}|{entry.FileSize}|{entry.ModifiedUnixMs}");
            rows.Add(new DesktopAssetRow(entry.EntryId, entry.DisplayName, false,
                ThumbnailKey: thumbnailKey,
                Facts: new(
                    Bytes: entry.FileSize >= 0 ? entry.FileSize : null,
                    Created: entry.CreatedUnixMs > 0 ? entry.CreatedUnixMs : null,
                    Modified: entry.ModifiedUnixMs > 0 ? entry.ModifiedUnixMs : null,
                    Added: addedOrder++,
                    Photo: photo, Notes: notes, Folder: folder,
                    Place: photo?.Latitude is { } latitude && photo.Longitude is { } longitude ? $"{latitude:0.###}, {longitude:0.###}" : null),
                External: entry.IsExternal,
                Offline: entry.IsExternal && string.IsNullOrEmpty(entry.SourceUriOrPath)));
        }
        return (rows.ToArray(), byId);
    }

    private static WMPhotoMetadata? ResolvePhotoMetadata(MobilePhotoEntry entry, WMPhotoMetadata? exif)
    {
        if (exif?.DateTimeOriginal is not null) return exif;
        var fallbackMs = MobilePhotoExtensions.IsValidPhotoTimestamp(entry.CreatedUnixMs)
            ? entry.CreatedUnixMs
            : (MobilePhotoExtensions.IsValidPhotoTimestamp(entry.ModifiedUnixMs) ? entry.ModifiedUnixMs : 0);
        if (fallbackMs <= 0) return exif;
        var taken = DateTimeOffset.FromUnixTimeMilliseconds(fallbackMs).LocalDateTime;
        return exif is null
            ? new WMPhotoMetadata { DateTimeOriginal = taken }
            : exif with { DateTimeOriginal = taken };
    }

    internal static (MobilePhotoEntry Entry, string? Group)[] Apply(IEnumerable<MobilePhotoEntry> entries,
        MobilePhotoBrowserStateRecord state, IReadOnlyDictionary<string, WMPhotoMetadata> metadata,
        MobileGalleryFilter filter, PhotoListOptions options, bool favorites, string? tag)
    {
        var (rows, byId) = BuildRows(entries, state, metadata, filter, favorites, tag);
        return PhotoListOrdering.Order(rows, options).Select(row =>
            (byId[row.Id], options.Group == PhotoGroup.None ? null : PhotoListOrdering.GroupKey(row, options.Group) ?? "未知")).ToArray();
    }

    internal static bool NeedsMetadata(PhotoListOptions options) => options.Sort is PhotoSort.Taken or PhotoSort.Dimensions ||
        options.Group is PhotoGroup.Day or PhotoGroup.Month or PhotoGroup.Year or PhotoGroup.Camera or PhotoGroup.Lens or PhotoGroup.Place;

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
