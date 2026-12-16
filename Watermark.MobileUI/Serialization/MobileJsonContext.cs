using System.Text.Json.Serialization;
using Watermark.MobileUI.Platform;

namespace Watermark.MobileUI.Serialization;

public sealed record MobileExternalFileSnapshot(string RelativePath, long FileSize, long ModifiedUnixMs, long CreatedUnixMs);
public sealed record MobilePersistedVolume(
    string Id, string DisplayName, string RootUriOrPath, MobileStorageVolumeKind Kind, bool IsRemovable, bool IsReadOnly);
public sealed record MobileGalleryRecord(
    string Id, string Name, MobilePersistedVolume[] Folders, string[] ImportedFiles, string[] ExcludedEntryIds,
    MobilePersistedVolume? ExternalVolume = null, MobileExternalFileSnapshot[]? ExternalInventory = null);
public sealed record MobilePhotoNoteRecord(bool Favorite, int Rating, string[] Tags, string? ColorRecipeJson = null);
public sealed record MobilePhotoBrowserStateRecord(
    string? ActiveGalleryId, int GridColumns, string SortField, bool SortDescending, string GroupField,
    Dictionary<string, MobilePhotoNoteRecord> Notes, Dictionary<string, string[]> ExternalCheckedByVolume,
    bool IgnoreFileFormat = false);
public sealed record MobileExportPreferencesRecord(
    string Format, int JpegQuality, string SizePreset, int CustomLongEdge, string DestinationKind);
public sealed record MobileSystemAlbumSettingsRecord(string[] HiddenAlbumIds);
public sealed record MobileSystemAlbumCacheRecord(long ScannedAtUnixMs, MobileSystemAlbumCacheAlbum[] Albums);
public sealed record MobileSystemAlbumCacheAlbum(string Id, string Name, int PhotoCount, MobilePhotoEntry[] PreviewEntries);

[JsonSourceGenerationOptions(WriteIndented = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(MobileGalleryRecord[]))]
[JsonSerializable(typeof(MobilePhotoBrowserStateRecord))]
[JsonSerializable(typeof(MobileExportPreferencesRecord))]
[JsonSerializable(typeof(MobilePersistedVolume))]
[JsonSerializable(typeof(MobilePersistedVolume[]))]
[JsonSerializable(typeof(MobilePhotoEntry[]))]
[JsonSerializable(typeof(MobileSystemAlbumSettingsRecord))]
[JsonSerializable(typeof(MobileSystemAlbumCacheRecord))]
public partial class MobileJsonContext : JsonSerializerContext;
