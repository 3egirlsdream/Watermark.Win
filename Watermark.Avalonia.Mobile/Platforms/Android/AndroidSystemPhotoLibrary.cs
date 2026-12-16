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

    private static readonly string[] PhotoColumns =
    [
        "_id",
        MediaStore.Images.IImageColumns.BucketDisplayName,
        MediaStore.IMediaColumns.DisplayName,
        MediaStore.IMediaColumns.Size,
        MediaStore.IMediaColumns.DateModified,
        MediaStore.Images.IImageColumns.DateTaken,
        MediaStore.IMediaColumns.MimeType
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
        var baseUri = uri.ToString() ?? throw new IOException("系统相册地址不可用。");
        var albums = new Dictionary<long, AlbumBuilder>();
        var order = new List<long>();
        using var cursor = Resolver.Query(uri, Columns, null, null,
            MediaStore.IMediaColumns.DateModified + " DESC") ?? throw new IOException("无法读取系统相册。");
        var scanned = 0;
        while (cursor.MoveToNext())
        {
            ct.ThrowIfCancellationRequested();
            scanned++;
            if ((scanned & 255) == 0) progress?.Report(new(scanned, 0));
            if (cursor.IsNull(1)) continue;
            var bucketKey = cursor.GetLong(1);
            if (albums.TryGetValue(bucketKey, out var existing) && existing.HasFullPreviews)
            {
                // Bucket already has its 3 cover previews: validate only display name & mime to avoid 10+ JNI calls and entry allocation.
                var fastName = cursor.GetString(3);
                if (string.IsNullOrWhiteSpace(fastName) || !MobilePhotoExtensions.IsSupportedPhotoName(fastName)) continue;
                var fastMime = cursor.GetString(7);
                if (fastMime is not null && !fastMime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) continue;
                existing.IncrementCount();
                continue;
            }
            if (ReadEntry(cursor, baseUri, bucketKey) is not { } row) continue;
            if (existing is null)
            {
                existing = new(row.AlbumId, row.AlbumName);
                albums.Add(bucketKey, existing);
                order.Add(bucketKey);
            }
            existing.Add(row.Entry);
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
        var baseUri = uri.ToString() ?? throw new IOException("系统相册地址不可用。");
        using var cursor = Resolver.Query(uri, PhotoColumns, MediaStore.Images.IImageColumns.BucketId + "=?",
            [albumId], MediaStore.IMediaColumns.DateModified + " DESC") ?? throw new IOException("无法读取相册照片。");
        var result = new List<MobilePhotoEntry>(Math.Max(16, cursor.Count));
        var scanned = 0;
        string? cachedAlbum = null;
        while (cursor.MoveToNext())
        {
            ct.ThrowIfCancellationRequested();
            scanned++;
            if ((scanned & 255) == 0) progress?.Report(new(scanned, cursor.Count));
            var name = cursor.GetString(2);
            if (string.IsNullOrWhiteSpace(name) || !MobilePhotoExtensions.IsSupportedPhotoName(name)) continue;
            var mime = cursor.GetString(6);
            if (mime is not null && !mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) continue;
            var id = cursor.GetLong(0);
            var idStr = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            cachedAlbum ??= NormalizeAlbumName(cursor.GetString(1));
            var size = cursor.IsNull(3) ? 0 : cursor.GetLong(3);
            var modified = cursor.IsNull(4) ? 0 : cursor.GetLong(4);
            var taken = cursor.IsNull(5) ? 0 : cursor.GetLong(5);
            var displayName = Path.GetFileName(name)!;
            result.Add(new MobilePhotoEntry(
                EntryId: "mediastore:" + idStr,
                DisplayName: displayName,
                RelativePath: cachedAlbum + "/" + displayName,
                SourceUriOrPath: baseUri + "/" + idStr,
                FileSize: size,
                ModifiedUnixMs: ValidUnixMs(modified > 0 ? modified * 1000 : 0),
                CreatedUnixMs: ValidUnixMs(taken),
                Extension: MobilePhotoExtensions.NormalizeExtension(displayName),
                IsExternal: false,
                VolumeId: null));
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
        var baseUri = uri.ToString() ?? throw new IOException("系统相册地址不可用。");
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
        ICursor cursor, string baseUri, long? knownBucketId = null)
    {
        if (knownBucketId is null && cursor.IsNull(1)) return null;
        var bucketId = (knownBucketId ?? cursor.GetLong(1)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var name = cursor.GetString(3);
        if (string.IsNullOrWhiteSpace(name) || !MobilePhotoExtensions.IsSupportedPhotoName(name)) return null;
        var mime = cursor.GetString(7);
        if (mime is not null && !mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return null;
        var bucketName = cursor.GetString(2);
        var id = cursor.GetLong(0);
        var idStr = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var size = cursor.IsNull(4) ? 0 : cursor.GetLong(4);
        var modified = cursor.IsNull(5) ? 0 : cursor.GetLong(5);
        // DATE_TAKEN is already milliseconds since the epoch; DATE_MODIFIED and DATE_ADDED are seconds.
        var taken = cursor.IsNull(6) ? 0 : cursor.GetLong(6);
        var added = cursor.IsNull(8) ? 0 : cursor.GetLong(8);
        // Building the content URI as text avoids one Java object per scanned row.
        var displayName = Path.GetFileName(name)!;
        var album = NormalizeAlbumName(bucketName);
        var entry = new MobilePhotoEntry(
            EntryId: "mediastore:" + idStr,
            DisplayName: displayName,
            RelativePath: album + "/" + displayName,
            SourceUriOrPath: baseUri + "/" + idStr,
            FileSize: size,
            ModifiedUnixMs: ValidUnixMs(modified > 0 ? modified * 1000 : 0),
            CreatedUnixMs: ValidUnixMs(taken),
            Extension: MobilePhotoExtensions.NormalizeExtension(displayName),
            IsExternal: false,
            VolumeId: null);
        return (bucketId, album, entry, added);
    }

    private static string NormalizeAlbumName(string? bucketName) =>
        string.IsNullOrWhiteSpace(bucketName) ? "未命名相册" : bucketName.Trim();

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

        public bool HasFullPreviews => previews.Count >= 3;
        public void IncrementCount() => count++;

        public void Add(MobilePhotoEntry entry)
        {
            count++;
            if (previews.Count < 3) previews.Add(entry);
        }

        public MobileSystemAlbum Build() => new(id, name, count, previews.Take(3).ToArray());
    }
}
