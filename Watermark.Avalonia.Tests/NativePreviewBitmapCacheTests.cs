using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;
public sealed class NativePreviewBitmapCacheTests
{
    [AvaloniaFact]
    public void CachePressure_RetainsEveryBorrowedBitmapAndEvictsOnlyReleasedEntries()
    {
        using var cache=new NativePreviewBitmapCache(0);var opens=0;
        Stream Open(){opens++;using var bitmap=new SKBitmap(32,24);bitmap.Erase(SKColors.Blue);using var data=bitmap.Encode(SKEncodedImageFormat.Png,100);return new MemoryStream(data.ToArray());}
        var first=cache.Acquire("first",Open)!;var same=cache.Acquire("first",Open)!;var second=cache.Acquire("second",Open)!;
        Assert.Same(first.Bitmap,same.Bitmap);Assert.Equal(2,opens);Assert.Equal(2,cache.Count);
        first.Dispose();Assert.Equal(2,cache.Count);using(var stream=new MemoryStream())same.Bitmap.Save(stream);
        same.Dispose();Assert.Equal(1,cache.Count);Assert.Equal(32*24*4,cache.ResidentBytes);
        second.Dispose();Assert.Equal(0,cache.Count);Assert.Equal(0,cache.ResidentBytes);
    }
    [AvaloniaFact]
    public void ClosingTheOwner_RejectsNewDecodesAndKeepsBorrowedPixelsAliveUntilTheirLastConsumerCloses()
    {
        var cache=new NativePreviewBitmapCache();using var bitmap=new SKBitmap(32,24);bitmap.Erase(SKColors.Red);using var data=bitmap.Encode(SKEncodedImageFormat.Png,100);
        var lease=cache.Acquire("photo",()=>new MemoryStream(data.ToArray()))!;var image=new Image{Source=lease.Bitmap};var window=new Window{Content=image};window.Show();window.UpdateLayout();
        try {cache.Dispose();Assert.Throws<ObjectDisposedException>(()=>cache.Acquire("later",()=>new MemoryStream(data.ToArray())));using var encoded=new MemoryStream();lease.Bitmap.Save(encoded);Assert.True(encoded.Length>0);Assert.Equal(1,cache.Count);image.Source=null;lease.Dispose();Assert.Equal(0,cache.Count);Assert.Equal(0,cache.ResidentBytes);}
        finally {window.Close();lease.Dispose();cache.Dispose();}
    }

    [AvaloniaFact]
    public void ThumbnailLongEdgeIsBoundedEvenWhenTheShortEdgeRoundsToZero()
    {
        using var source = new SKBitmap(1, 1200);
        source.Erase(SKColors.Coral);
        using var encoded = source.Encode(SKEncodedImageFormat.Png, 100);
        using var cache = new NativePreviewBitmapCache();

        using var thumbnail = Assert.IsType<NativePreviewBitmapCache.Lease>(
            cache.AcquireThumbnail("portrait", () => new MemoryStream(encoded.ToArray()), 160));
        Assert.Equal(1, thumbnail.Bitmap.PixelSize.Width);
        Assert.Equal(160, thumbnail.Bitmap.PixelSize.Height);
        Assert.Equal(1, cache.DecodeCount);
    }

    [AvaloniaFact]
    public async Task PhotoThumbnailsStreamTheJpegAndReuseTheSamePixelsOnReturn()
    {
        using var source = new SKBitmap(1200, 800);
        source.Erase(SKColors.Coral);
        using var encoded = source.Encode(SKEncodedImageFormat.Jpeg, 90);
        var bytes = new byte[checked((int)encoded.Size) + 2 * 1024 * 1024];
        encoded.AsSpan().CopyTo(bytes);
        var opens = 0;
        var totalRead = 0;
        Stream Open()
        {
            opens++;
            return new CountedPhotoStream(bytes, read => totalRead += read);
        }

        using var cache = new NativePreviewBitmapCache();
        var first = Assert.IsType<NativePreviewBitmapCache.Lease>(
            await cache.AcquirePhotoThumbnailAsync("photo", Open, 320, CancellationToken.None));
        var bitmap = first.Bitmap;
        first.Dispose();
        Assert.InRange(totalRead, 1, bytes.Length / 2);
        Assert.Equal(new global::Avalonia.PixelSize(320, 213), bitmap.PixelSize);
        using var returned = Assert.IsType<NativePreviewBitmapCache.Lease>(
            await cache.AcquirePhotoThumbnailAsync("photo", Open, 320, CancellationToken.None, deferColdRead: true));
        Assert.Same(bitmap, returned.Bitmap);
        Assert.Equal(1, opens);
        Assert.Equal(1, cache.DecodeCount);
    }

    private sealed class CountedPhotoStream(byte[] bytes, Action<int> onRead) : MemoryStream(bytes, writable: false)
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = base.Read(buffer, offset, count);
            onRead(read);
            return read;
        }
    }

    [AvaloniaFact]
    public async Task PreviewingStateCannotAssociateThePreviousBitmapWithANewlyPublishedPhoto()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-preview-cache", Guid.NewGuid().ToString("N"));
        try
        {
            await using var host = new WMNativeWorkspaceHost(root);
            await host.CreateAsync();
            await host.Controller.ImportMediaAsync([Photo("first.png", SKColors.Red), Photo("second.png", SKColors.Lime)]);
            var media = host.Controller.State.Media;
            await host.Controller.SelectMediaAsync(media[0].Id);
            using var cache = new NativePreviewBitmapCache();
            var initial = host.Controller.State;
            using var first = Assert.IsType<NativePreviewBitmapCache.Lease>(cache.AcquirePublished(host, initial));
            WMWorkspaceState? previewing = null;
            host.Controller.Changed += state =>
            {
                if (state.CurrentMediaId == media[1].Id && state.Activity == WMWorkspaceActivity.Previewing)
                    previewing = state;
            };
            await host.Controller.SelectMediaAsync(media[1].Id);
            var ready = host.Controller.State;
            Assert.NotNull(previewing);
            Assert.Equal(initial.PreviewUrl, previewing.PreviewUrl);
            Assert.Equal(previewing.PreviewVersion, ready.PreviewVersion);
            Assert.NotEqual(previewing.PreviewUrl, ready.PreviewUrl);

            cache.AssociatePublished(first, host, previewing);
            using var second = Assert.IsType<NativePreviewBitmapCache.Lease>(cache.AcquirePublished(host, ready));
            Assert.NotSame(first.Bitmap, second.Bitmap);
            using var encoded = new MemoryStream();
            second.Bitmap.Save(encoded);
            encoded.Position = 0;
            using var actual = SKBitmap.Decode(encoded);
            Assert.Equal(SKColors.Lime, actual.GetPixel(5, 5));
            using var again = Assert.IsType<NativePreviewBitmapCache.Lease>(cache.AcquirePublished(host, ready));
            Assert.Same(second.Bitmap, again.Bitmap);
            Assert.Equal(2, cache.DecodeCount);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        static IWMPhotoImportSource Photo(string name, SKColor color)
        {
            using var source = new SKBitmap(32, 24);
            source.Erase(color);
            using var png = source.Encode(SKEncodedImageFormat.Png, 100);
            var bytes = png.ToArray();
            return new WMPhotoImportSource(name, _ => Task.FromResult<Stream>(new MemoryStream(bytes)));
        }
    }
}
