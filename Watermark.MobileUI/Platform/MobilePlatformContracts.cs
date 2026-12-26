using Watermark.Razor.Workspace;

namespace Watermark.MobileUI.Platform;

public enum MobileStorageVolumeKind { Internal, SdCard, UsbExternal, DocumentTree }

public sealed record MobileStorageVolume(
    string Id, string DisplayName, string RootUriOrPath, MobileStorageVolumeKind Kind,
    bool IsRemovable, bool IsReadOnly, bool IsOnline)
{
    public bool IsAuthorized { get; init; } = true;
}

public sealed record MobilePhotoEntry(
    string EntryId, string DisplayName, string RelativePath, string SourceUriOrPath,
    long FileSize, long ModifiedUnixMs, long CreatedUnixMs, string Extension, bool IsExternal, string? VolumeId);

public interface IMobileGalleryStorageService
{
    event Action? VolumesChanged;
    Task<IReadOnlyList<MobileStorageVolume>> GetExternalVolumesAsync(CancellationToken ct = default);
    Task<MobileStorageVolume?> PickFolderAsync(bool preferExternal, CancellationToken ct = default);
    Task<MobileStorageVolume?> PickExternalFolderAsync(MobileStorageVolume volume, CancellationToken ct = default) =>
        PickFolderAsync(preferExternal: true, ct);
    Task<IReadOnlyList<IWMPhotoImportSource>> PickPhotosAsync(bool allowMultiple, bool includeRawFiles, CancellationToken ct = default);
    IAsyncEnumerable<IReadOnlyList<MobilePhotoEntry>> ScanFolderAsync(MobileStorageVolume folder, CancellationToken ct = default);
    Task<Stream> OpenReadAsync(MobilePhotoEntry entry, CancellationToken ct = default);
    Task<string> MaterializeLocalReadOnlyPathAsync(MobilePhotoEntry entry, CancellationToken ct = default);
    async Task<MobileLocalPhotoLease> AcquireLocalReadOnlyPathAsync(MobilePhotoEntry entry, CancellationToken ct = default) =>
        new(await MaterializeLocalReadOnlyPathAsync(entry, ct).ConfigureAwait(false));
    Task<string> CopyToLocalDirectoryAsync(MobilePhotoEntry entry, string localTargetDir, string fileName, CancellationToken ct = default);
    Task<string> CopyToLocalDirectoryAsync(MobilePhotoEntry entry, string localTargetDir, string fileName,
        IProgress<long> progress, CancellationToken ct = default) => CopyToLocalDirectoryAsync(entry, localTargetDir, fileName, ct);
    Task<bool> DeleteOriginalAsync(MobilePhotoEntry entry, CancellationToken ct = default);
    async Task<IReadOnlyList<MobilePhotoEntry>> DeleteOriginalsAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct = default)
    {
        var deleted = new List<MobilePhotoEntry>(entries.Count);
        foreach (var entry in entries)
        {
            try
            {
                if (await DeleteOriginalAsync(entry, ct).ConfigureAwait(false))
                    deleted.Add(entry);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.Error.WriteLine($"删除原片失败 {ex.GetType().Name}");
            }
        }
        return deleted;
    }
    Task ReleaseFolderAccessAsync(string rootUriOrPath, CancellationToken ct = default);
}

/// <summary>Retains a private staged copy until the consumer has finished reading it.</summary>
public sealed class MobileLocalPhotoLease(string path, Action? release = null) : IDisposable
{
    private Action? release = release;
    public string Path { get; } = path;
    public void Dispose() => Interlocked.Exchange(ref release, null)?.Invoke();
}

internal static class MobileGalleryImportSources
{
    public static async Task<IWMPhotoImportSource> AcquireAsync(IMobileGalleryStorageService storage,
        MobilePhotoEntry entry, CancellationToken ct)
    {
        var lease = await storage.AcquireLocalReadOnlyPathAsync(entry, ct).ConfigureAwait(false);
        try
        {
            return new WMPhotoImportSource(entry.DisplayName, token =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult<Stream>(File.OpenRead(lease.Path));
            }, localPath: lease.Path, disposeAsync: () => { lease.Dispose(); return ValueTask.CompletedTask; });
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }
}

public interface IMobileShareService
{
    Task<bool> ShareFilesAsync(IReadOnlyList<string> filePaths, CancellationToken ct = default);
}

public enum MobileMemoryPressureLevel { Moderate, Critical }

public interface IMobileMemoryPressureService
{
    event Action<MobileMemoryPressureLevel>? PressureChanged;
}

public interface IMobileBatchExportSink : IWMExportSink
{
    string? ActiveBatchDirectoryDisplayName { get; }
    Task<bool> PickBatchDirectoryAsync(CancellationToken ct = default);
    void ClearBatchDirectory();
}

public static class MobilePhotoExtensions
{
    private static readonly HashSet<string> Photos = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".tif", ".tiff", ".heic", ".heif"
    };

    private static readonly HashSet<string> Raw = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dng", ".cr2", ".cr3", ".nef", ".nrw", ".arw", ".raf", ".orf", ".rw2", ".pef", ".srw", ".x3f", ".iiq", ".3fr", ".raw", ".sr2", ".rwl"
    };

    public static bool IsSupportedPhotoName(string? fileName)
    {
        var extension = NormalizeExtension(fileName);
        return Photos.Contains(extension) || Raw.Contains(extension);
    }

    public static bool IsRawExtension(string? ext) => Raw.Contains(NormalizeExtension(ext));

    /// <summary>
    /// True for timestamps a media provider can realistically mean. Bounds match DateTimeOffset so a
    /// malformed DATE_TAKEN (for example seconds accidentally treated as milliseconds) cannot throw.
    /// </summary>
    public static bool IsValidPhotoTimestamp(long unixMs) =>
        unixMs is >= 946684800000L and <= 253402300799999L;

    /// <summary>
    /// Normalizes a provider timestamp that may be reported in either Unix seconds or Unix milliseconds
    /// into validated Unix milliseconds, returning 0 if invalid.
    /// </summary>
    public static long NormalizePhotoTimestampMs(long raw)
    {
        if (raw <= 0) return 0;
        var unixMs = raw < 10_000_000_000L ? raw * 1000L : raw;
        return IsValidPhotoTimestamp(unixMs) ? unixMs : 0;
    }

    public static string NormalizeExtension(string? fileName) =>
        fileName?.Trim() is { } name
            ? (name.StartsWith('.') && name.IndexOf('.', 1) < 0 && name.IndexOfAny(['/', '\\']) < 0
                ? name : Path.GetExtension(name)).ToLowerInvariant() : "";

    public static string GetFormatBadge(string? fileName) => NormalizeExtension(fileName) switch
    {
        ".jpeg" or ".jpg" => "JPG",
        ".tif" or ".tiff" => "TIFF",
        ".heif" or ".heic" => "HEIC",
        ".png" => "PNG",
        ".webp" => "WEBP",
        ".dng" => "DNG",
        ".cr2" => "CR2",
        ".cr3" => "CR3",
        ".nef" => "NEF",
        ".arw" => "ARW",
        ".raf" => "RAF",
        ".orf" => "ORF",
        var extension when Raw.Contains(extension) || extension == ".raw" => "RAW",
        _ => ""
    };
}
