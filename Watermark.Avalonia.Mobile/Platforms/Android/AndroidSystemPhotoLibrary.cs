using Android;
using Android.Content;
using Android.Content.PM;
using Android.Database;
using Android.OS;
using Android.Provider;
using Watermark.MobileUI.Platform;

namespace Watermark.Avalonia.Mobile;

/// <summary>
/// Reads MediaStore image buckets. Album enumeration only stores bucket metadata and the three
/// newest image rows per album, so the tab never decodes or opens complete albums.
/// </summary>
internal sealed class AndroidSystemPhotoLibrary : IMobileSystemPhotoLibrary
{
    private const long MinUnixMs = 946684800000L;      // 2000-01-01, before any phone photo
    private const long MaxUnixMs = 253402300799999L;   // 9999-12-31, the DateTimeOffset limit

    private static readonly string[] Columns =
    [
        "_id",
        MediaStore.Images.IImageColumns.BucketId,
        MediaStore.Images.IImageColumns.BucketDisplayName,
        MediaStore.IMediaColumns.DisplayName,
        MediaStore.IMediaColumns.Size,
        MediaStore.IMediaColumns.DateModified,
        MediaStore.Images.IImageColumns.DateTaken,
        MediaStore.IMediaColumns.MimeType,
        MediaStore.IMediaColumns.DateAdded
    ];

    private static Context Context => global::Android.App.Application.Context;
    private static ContentResolver Resolver => Context.ContentResolver!;

    public Task<MobilePhotoLibraryAccess> GetAccessAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(CurrentAccess());
    }

    public async Task<MobilePhotoLibraryAccess> RequestAccessAsync(CancellationToken ct = default)
    {
        var current = CurrentAccess();
        if (current != MobilePhotoLibraryAccess.Denied) return current;
        await MainActivity.Require().RequestMediaLibraryPermissionAsync(ct).ConfigureAwait(false);
        return CurrentAccess();
    }

    public Task<IReadOnlyList<MobileSystemAlbum>> GetAlbumsAsync(IProgress<MobilePhotoLibraryProgress>? progress = null,
        CancellationToken ct = default) => Task.Run<IReadOnlyList<MobileSystemAlbum>>(
        () => QueryAlbums(progress, ct), ct);

    public Task<IReadOnlyList<MobilePhotoEntry>> GetPhotosAsync(string albumId,
        IProgress<MobilePhotoLibraryProgress>? progress = null, CancellationToken ct = default) =>
        Task.Run<IReadOnlyList<MobilePhotoEntry>>(() => QueryPhotos(albumId, progress, ct), ct);

    public Task<IReadOnlyList<MobileSystemAlbumChange>?> GetAlbumChangesAsync(long sinceUnixMs,
        CancellationToken ct = default) => Task.Run<IReadOnlyList<MobileSystemAlbumChange>?>(
        () => QueryChanges(sinceUnixMs, ct), ct);

    /// <summary>MediaStore cannot aggregate buckets, so the tab scans rows once and reports how far it has come.</summary>
    private static IReadOnlyList<MobileSystemAlbum> QueryAlbums(IProgress<MobilePhotoLibraryProgress>? progress,
        CancellationToken ct)
    {
        if (CurrentAccess() == MobilePhotoLibraryAccess.Denied)
            throw new UnauthorizedAccessException("尚未获得系统相册读取权限。");
        var uri = ExternalUri();
        var baseUri = uri.ToString();
        var albums = new Dictionary<string, AlbumBuilder>(StringComparer.Ordinal);
        var order = new List<string>();
        using var cursor = Resolver.Query(uri, Columns, null, null,
            MediaStore.IMediaColumns.DateModified + " DESC") ?? throw new IOException("无法读取系统相册。");
        var scanned = 0;
        while (cursor.MoveToNext())
        {
            ct.ThrowIfCancellationRequested();
            scanned++;
            if ((scanned & 255) == 0) progress?.Report(new(scanned, 0));
            if (ReadEntry(cursor, baseUri) is not { } row) continue;
            if (!albums.TryGetValue(row.AlbumId, out var builder))
            {
                builder = new(row.AlbumId, row.AlbumName);
                albums.Add(row.AlbumId, builder);
                order.Add(row.AlbumId);
            }
            builder.Add(row.Entry);
        }
        progress?.Report(new(scanned, scanned));
        return order.Select(id => albums[id].Build()).ToArray();
    }

    private static IReadOnlyList<MobilePhotoEntry> QueryPhotos(string albumId,
        IProgress<MobilePhotoLibraryProgress>? progress, CancellationToken ct)
    {
        if (CurrentAccess() == MobilePhotoLibraryAccess.Denied)
            throw new UnauthorizedAccessException("尚未获得系统相册读取权限。");
        if (string.IsNullOrWhiteSpace(albumId)) return [];
        var uri = ExternalUri();
        var baseUri = uri.ToString();
        var result = new List<MobilePhotoEntry>();
        using var cursor = Resolver.Query(uri, Columns, MediaStore.Images.IImageColumns.BucketId + "=?",
            [albumId], MediaStore.IMediaColumns.DateModified + " DESC") ?? throw new IOException("无法读取相册照片。");
        var scanned = 0;
        while (cursor.MoveToNext())
        {
            ct.ThrowIfCancellationRequested();
            scanned++;
            if ((scanned & 255) == 0) progress?.Report(new(scanned, 0));
            if (ReadEntry(cursor, baseUri) is { } row) result.Add(row.Entry);
        }
        progress?.Report(new(scanned, scanned));
        return result;
    }

    /// <summary>Only rows added or edited since the persisted snapshot, so returning to the tab avoids a full scan.</summary>
    private static IReadOnlyList<MobileSystemAlbumChange>? QueryChanges(long sinceUnixMs, CancellationToken ct)
    {
        if (sinceUnixMs <= 0) return null;
        if (CurrentAccess() == MobilePhotoLibraryAccess.Denied)
            throw new UnauthorizedAccessException("尚未获得系统相册读取权限。");
        var uri = ExternalUri();
        var baseUri = uri.ToString();
        var sinceSeconds = sinceUnixMs / 1000;
        // A small overlap covers rows written while the previous scan was already running.
        var floor = Math.Max(0, sinceSeconds - 5).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var selection = $"({MediaStore.IMediaColumns.DateAdded}>? OR {MediaStore.IMediaColumns.DateModified}>?)";
        using var cursor = Resolver.Query(uri, Columns, selection, [floor, floor],
            MediaStore.IMediaColumns.DateModified + " DESC") ?? throw new IOException("无法读取系统相册更新。");
        var result = new List<MobileSystemAlbumChange>();
        while (cursor.MoveToNext())
        {
            ct.ThrowIfCancellationRequested();
            if (ReadEntry(cursor, baseUri) is not { } row) continue;
            result.Add(new(row.AlbumId, row.AlbumName, row.Entry, row.AddedSeconds > sinceSeconds));
        }
        return result;
    }

    private static Android.Net.Uri ExternalUri() =>
        MediaStore.Images.Media.ExternalContentUri ?? throw new IOException("系统相册不可用。");

    private static (string AlbumId, string AlbumName, MobilePhotoEntry Entry, long AddedSeconds)? ReadEntry(
        ICursor cursor, string baseUri)
    {
        if (cursor.IsNull(1)) return null;
        var bucketId = cursor.GetLong(1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var bucketName = cursor.GetString(2);
        var name = cursor.GetString(3);
        if (string.IsNullOrWhiteSpace(name) || !MobilePhotoExtensions.IsSupportedPhotoName(name)) return null;
        var id = cursor.GetLong(0);
        var size = cursor.IsNull(4) ? 0 : cursor.GetLong(4);
        var modified = cursor.IsNull(5) ? 0 : cursor.GetLong(5);
        // DATE_TAKEN is already milliseconds since the epoch; DATE_MODIFIED and DATE_ADDED are seconds.
        var taken = cursor.IsNull(6) ? 0 : cursor.GetLong(6);
        var mime = cursor.GetString(7);
        if (mime is not null && !mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return null;
        var added = cursor.IsNull(8) ? 0 : cursor.GetLong(8);
        // Building the content URI as text avoids one Java object per scanned row.
        var displayName = Path.GetFileName(name)!;
        var album = string.IsNullOrWhiteSpace(bucketName) ? "未命名相册" : bucketName.Trim();
        var entry = new MobilePhotoEntry(
            EntryId: "mediastore:" + id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            DisplayName: displayName,
            RelativePath: album + "/" + displayName,
            SourceUriOrPath: baseUri + "/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            FileSize: size,
            ModifiedUnixMs: ValidUnixMs(modified > 0 ? modified * 1000 : 0),
            CreatedUnixMs: ValidUnixMs(taken),
            Extension: MobilePhotoExtensions.NormalizeExtension(displayName),
            IsExternal: false,
            VolumeId: null);
        return (bucketId, album, entry, added);
    }

    /// <summary>Keeps malformed provider timestamps from overflowing DateTimeOffset in the viewer.</summary>
    private static long ValidUnixMs(long value) => value is >= MinUnixMs and <= MaxUnixMs ? value : 0;

    internal static MobilePhotoLibraryAccess CurrentAccess()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            if (Context.CheckSelfPermission(Manifest.Permission.ReadMediaImages) == Permission.Granted)
                return MobilePhotoLibraryAccess.Full;
            if (OperatingSystem.IsAndroidVersionAtLeast(34) &&
                Context.CheckSelfPermission(Manifest.Permission.ReadMediaVisualUserSelected) == Permission.Granted)
                return MobilePhotoLibraryAccess.Limited;
            return MobilePhotoLibraryAccess.Denied;
        }
        return Context.CheckSelfPermission(Manifest.Permission.ReadExternalStorage) == Permission.Granted
            ? MobilePhotoLibraryAccess.Full : MobilePhotoLibraryAccess.Denied;
    }

    private sealed class AlbumBuilder(string id, string name)
    {
        private readonly List<MobilePhotoEntry> previews = [];
        private int count;

        public void Add(MobilePhotoEntry entry)
        {
            count++;
            if (previews.Count < 3) previews.Add(entry);
        }

        public MobileSystemAlbum Build() => new(id, name, count, previews.Take(3).ToArray());
    }
}
