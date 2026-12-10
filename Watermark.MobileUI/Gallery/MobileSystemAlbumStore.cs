using Watermark.MobileUI.Serialization;

namespace Watermark.MobileUI.Gallery;

/// <summary>Persists which system albums the user chose not to show in the album tab.</summary>
public sealed class MobileSystemAlbumStore
{
    private readonly MobileAtomicJsonStore<MobileSystemAlbumSettingsRecord> store;

    public MobileSystemAlbumStore(string rootDir) =>
        store = new(Path.Combine(rootDir, "mobile-system-albums.json"),
            MobileJsonContext.Default.MobileSystemAlbumSettingsRecord, () => new([]));

    public async Task<string[]> ReadHiddenAsync(CancellationToken ct = default) =>
        (await store.ReadAsync(ct).ConfigureAwait(false)).HiddenAlbumIds;

    public async Task<string[]> SetHiddenAsync(string albumId, bool hidden, CancellationToken ct = default)
    {
        var settings = await store.UpdateAsync(value =>
        {
            var ids = value.HiddenAlbumIds.ToHashSet(StringComparer.Ordinal);
            if (hidden) ids.Add(albumId);
            else ids.Remove(albumId);
            return new([.. ids.Order(StringComparer.Ordinal)]);
        }, ct).ConfigureAwait(false);
        return settings.HiddenAlbumIds;
    }
}
