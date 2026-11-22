using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using SkiaSharp;
using Watermark.Avalonia.Controls;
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
}
