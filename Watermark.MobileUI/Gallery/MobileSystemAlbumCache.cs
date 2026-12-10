using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;

namespace Watermark.MobileUI.Gallery;

/// <summary>Persists the last album snapshot so the album tab opens without rescanning MediaStore.</summary>
public sealed class MobileSystemAlbumCache
{
    private readonly MobileAtomicJsonStore<MobileSystemAlbumCacheRecord> store;

    public MobileSystemAlbumCache(string rootDir) => store = new(
        Path.Combine(rootDir, "mobile-system-albums-cache.json"),
        MobileJsonContext.Default.MobileSystemAlbumCacheRecord, () => new(0, []));

    public Task<MobileSystemAlbumCacheRecord> ReadAsync(CancellationToken ct = default) => store.ReadAsync(ct);

    public Task WriteAsync(IReadOnlyList<MobileSystemAlbum> albums, long scannedAtUnixMs, CancellationToken ct = default) =>
        store.WriteAsync(new(scannedAtUnixMs, albums.Select(album => new MobileSystemAlbumCacheAlbum(
            album.Id, album.Name, album.PhotoCount, [.. album.PreviewEntries])).ToArray()), ct);

    public static IReadOnlyList<MobileSystemAlbum> ToAlbums(MobileSystemAlbumCacheRecord record) =>
        record.Albums.Select(album => new MobileSystemAlbum(album.Id, album.Name, album.PhotoCount, album.PreviewEntries)).ToArray();

    /// <summary>
    /// Folds MediaStore deltas into a snapshot. Returns null when a change touches an album that was never
    /// scanned, because its real photo count cannot be derived from the delta alone.
    /// </summary>
    public static MobileSystemAlbum[]? Apply(IReadOnlyList<MobileSystemAlbum> albums,
        IReadOnlyList<MobileSystemAlbumChange> changes)
    {
        if (changes.Count == 0) return [.. albums];
        var byId = albums.ToDictionary(album => album.Id, StringComparer.Ordinal);
        if (changes.Any(change => !byId.ContainsKey(change.AlbumId))) return null;
        var names = byId.ToDictionary(pair => pair.Key, pair => pair.Value.Name, StringComparer.Ordinal);
        var counts = byId.ToDictionary(pair => pair.Key, pair => pair.Value.PhotoCount, StringComparer.Ordinal);
        var previews = byId.ToDictionary(pair => pair.Key, pair => pair.Value.PreviewEntries.ToList(), StringComparer.Ordinal);
        foreach (var change in changes)
        {
            names[change.AlbumId] = change.AlbumName;
            if (change.IsNew) counts[change.AlbumId]++;
            var list = previews[change.AlbumId];
            list.RemoveAll(entry => entry.EntryId == change.Entry.EntryId);
            list.Add(change.Entry);
            previews[change.AlbumId] = [.. list.OrderByDescending(entry => entry.ModifiedUnixMs).Take(3)];
        }
        return albums.Select(album =>
            new MobileSystemAlbum(album.Id, names[album.Id], counts[album.Id], previews[album.Id])).ToArray();
    }
}
