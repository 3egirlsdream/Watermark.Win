using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Platform;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileSystemAlbumTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "litograph-system-albums-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task HiddenAlbumsPersistAndCanBeRestored()
    {
        var store = new MobileSystemAlbumStore(root);
        Assert.Empty(await store.ReadHiddenAsync());
        Assert.Equal(["camera"], await store.SetHiddenAsync("camera", true));
        Assert.Equal(["camera", "wechat"], await store.SetHiddenAsync("wechat", true));
        Assert.Equal(["camera"], await store.SetHiddenAsync("wechat", false));

        var reopened = new MobileSystemAlbumStore(root);
        Assert.Equal(["camera"], await reopened.ReadHiddenAsync());
    }

    [Fact]
    public async Task SnapshotCache_RestoresAlbumsAndWatermarkWithoutRescanning()
    {
        var cache = new MobileSystemAlbumCache(root);
        var albums = new[]
        {
            new MobileSystemAlbum("camera", "相机", 12, [Photo("1", 10), Photo("2", 9)]),
            new MobileSystemAlbum("screenshots", "截屏", 3, [Photo("3", 8)])
        };
        await cache.WriteAsync(albums, scannedAtUnixMs: 1_700_000_000_000);

        var reopened = new MobileSystemAlbumCache(root);
        var record = await reopened.ReadAsync();
        Assert.Equal(1_700_000_000_000, record.ScannedAtUnixMs);
        var restored = MobileSystemAlbumCache.ToAlbums(record);
        Assert.Equal(2, restored.Count);
        Assert.Equal("相机", restored[0].Name);
        Assert.Equal(12, restored[0].PhotoCount);
        Assert.Equal(["mediastore:1", "mediastore:2"], restored[0].PreviewEntries.Select(entry => entry.EntryId));
        Assert.Equal("截屏", restored[1].Name);
    }

    [Fact]
    public void DeltaMerge_CountsNewRowsAndKeepsThreeNewestPreviews()
    {
        var albums = new[]
        {
            new MobileSystemAlbum("camera", "相机", 12, [Photo("1", 10), Photo("2", 9), Photo("3", 8)])
        };
        var merged = MobileSystemAlbumCache.Apply(albums, [
            new("camera", "相机", Photo("4", 11), IsNew: true),
            new("camera", "相机", Photo("3", 12), IsNew: false)
        ]);

        Assert.NotNull(merged);
        var album = Assert.Single(merged);
        Assert.Equal(13, album.PhotoCount);
        Assert.Equal(["mediastore:3", "mediastore:4", "mediastore:1"], album.PreviewEntries.Select(entry => entry.EntryId));
    }

    [Fact]
    public void DeltaMerge_FallsBackToFullScanWhenNewAlbumAppears()
    {
        var albums = new[] { new MobileSystemAlbum("camera", "相机", 1, [Photo("1", 10)]) };
        Assert.Null(MobileSystemAlbumCache.Apply(albums, [new("new-album", "新相册", Photo("2", 11), IsNew: true)]));
    }

    [Fact]
    public void PhotoTimestamps_RejectProviderValuesOutsideDateTimeOffset()
    {
        Assert.True(MobilePhotoExtensions.IsValidPhotoTimestamp(1_763_000_000_000));
        // DATE_TAKEN is already milliseconds; multiplying it by 1000 used to crash the viewer.
        Assert.False(MobilePhotoExtensions.IsValidPhotoTimestamp(1_763_000_000_000_000));
        Assert.False(MobilePhotoExtensions.IsValidPhotoTimestamp(0));
        Assert.False(MobilePhotoExtensions.IsValidPhotoTimestamp(-1));
    }

    private static MobilePhotoEntry Photo(string id, long modifiedUnixMs) =>
        new($"mediastore:{id}", id + ".jpg", "相机/" + id + ".jpg", "content://media/external/images/media/" + id,
            1024, modifiedUnixMs, 0, ".jpg", false, null);

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
