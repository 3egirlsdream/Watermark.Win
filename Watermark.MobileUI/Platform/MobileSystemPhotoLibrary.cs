namespace Watermark.MobileUI.Platform;

public enum MobilePhotoLibraryAccess
{
    Denied,
    Limited,
    Full
}

/// <summary>A system album with metadata and only the leading photos needed for its preview collage.</summary>
public sealed record MobileSystemAlbum(string Id, string Name, int PhotoCount, IReadOnlyList<MobilePhotoEntry> PreviewEntries);

/// <summary>Rows processed so far. A non-positive total means the platform cannot predict the final count.</summary>
public readonly record struct MobilePhotoLibraryProgress(int Completed, int Total)
{
    public double Fraction => Total > 0 ? Math.Clamp(Completed / (double)Total, 0, 1) : 0;
}

/// <summary>A row added or edited since the persisted album snapshot.</summary>
public readonly record struct MobileSystemAlbumChange(string AlbumId, string AlbumName, MobilePhotoEntry Entry, bool IsNew);

/// <summary>Reads the device photo library. Enumeration never materialises full album contents.</summary>
public interface IMobileSystemPhotoLibrary
{
    Task<MobilePhotoLibraryAccess> GetAccessAsync(CancellationToken ct = default);
    Task<MobilePhotoLibraryAccess> RequestAccessAsync(CancellationToken ct = default);

    Task<IReadOnlyList<MobileSystemAlbum>> GetAlbumsAsync(IProgress<MobilePhotoLibraryProgress>? progress = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<MobilePhotoEntry>> GetPhotosAsync(string albumId, IProgress<MobilePhotoLibraryProgress>? progress = null,
        CancellationToken ct = default);

    /// <summary>Rows added or edited after <paramref name="sinceUnixMs"/>. Null when the platform cannot report deltas.</summary>
    Task<IReadOnlyList<MobileSystemAlbumChange>?> GetAlbumChangesAsync(long sinceUnixMs, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MobileSystemAlbumChange>?>(null);
}
