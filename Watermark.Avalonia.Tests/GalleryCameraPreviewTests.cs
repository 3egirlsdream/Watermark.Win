using System.Buffers.Binary;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Headless.XUnit;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class GalleryCameraPreviewTests
{
    [AvaloniaFact]
    public void MissingSmallBrokenAndGainMapPreviewsUsePrimaryAndDiskCacheTracksVersion()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var store = new GalleryThumbnailStore(Path.Combine(root.FullName, "cache"));
            var path = Path.Combine(root.FullName, "camera.jpg");
            var primary = Jpeg(SKColors.Red, 512, 384);
            var preview = Jpeg(SKColors.Blue, 320, 240);
            var sources = new[]
            {
                (primary, false),
                (WithMpf(primary, preview, 0x010002), true),
                (WithMpf(primary, Jpeg(SKColors.Blue, 80, 60), 0x010002), false),
                (WithMpf(primary, preview[..40], 0x010002), false),
                (WithMpf(primary, preview, 0x050000), false)
            };
            for (var i = 0; i < sources.Length; i++)
            {
                var (source, blue) = sources[i];
                File.WriteAllBytes(path, source);
                using var loaded = store.Load(path, $"version-{i}", 160, default);
                CheckColor(loaded, blue);
                File.Delete(path);
                using var warm = new GalleryThumbnailStore(Path.Combine(root.FullName, "cache"))
                    .Load(path, $"version-{i}", 160, default);
                CheckColor(warm, blue);
            }

            File.WriteAllBytes(path, primary);
            var cached = Directory.GetFiles(Path.Combine(root.FullName, "cache"));
            foreach (var png in cached) File.WriteAllBytes(png, [0x01, 0x02]);
            using var repaired = store.Load(path, "version-0", 160, default);
            CheckColor(repaired, blue: false);

            // If even the primary image is unreadable, keep the small, usable embedded image.
            File.WriteAllBytes(path, WithMpf([0xff, 0xd8, 0xff, 0xd9], Jpeg(SKColors.Blue, 80, 60), 0x010002));
            using var lastResort = store.Load(path, "broken-primary", 160, default);
            Assert.Equal(new PixelSize(80, 60), lastResort?.PixelSize);
        }
        finally { root.Delete(true); }
    }

    [AvaloniaFact]
    public void AllEightExifOrientationsPreserveCornerOrderAtTheRequestedSize()
    {
        using var bitmap = new SKBitmap(8, 4);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint())
        {
            SKColor[] colors = [SKColors.Red, SKColors.Green, SKColors.Blue, SKColors.White];
            for (var i = 0; i < colors.Length; i++)
            {
                paint.Color = colors[i];
                canvas.DrawRect(i % 2 * 4, i / 2 * 2, 4, 2, paint);
            }
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        string[] expected = ["RGBW", "GRWB", "WBGR", "BWRG", "RBGW", "BRWG", "WGBR", "GWRB"];
        for (var i = 0; i < expected.Length; i++)
        {
            using var stream = data.AsStream();
            using var actual = NativePreviewBitmapCache.DecodeThumbnail(stream, 8, (SKEncodedOrigin)(i + 1));
            Assert.NotNull(actual);
            Assert.Equal(i < 4 ? new PixelSize(8, 4) : new PixelSize(4, 8), actual.PixelSize);
            using var png = new MemoryStream();
            actual.Save(png);
            using var pixels = SKBitmap.Decode(png.ToArray());
            var corners = new[] { pixels.GetPixel(0,0), pixels.GetPixel(pixels.Width-1,0),
                pixels.GetPixel(0,pixels.Height-1), pixels.GetPixel(pixels.Width-1,pixels.Height-1) };
            Assert.Equal(expected[i], string.Concat(corners.Select(c => c == SKColors.Red ? "R" : c == SKColors.Green ? "G"
                : c == SKColors.Blue ? "B" : c == SKColors.White ? "W" : "?")));
        }
    }

    [AvaloniaFact]
    public void IndexedRawPreviewsCanBeReadWithoutInvokingTheRawDecoder()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var store = new GalleryThumbnailStore(Path.Combine(root.FullName, "cache"));
            var jpeg = Jpeg(SKColors.Blue, 320, 240);
            // TIFF IFD with JPEGInterchangeFormat and JPEGInterchangeFormatLength.
            byte[] tiff = [0x49,0x49,42,0,8,0,0,0,2,0,1,2,4,0,1,0,0,0,38,0,0,0,
                2,2,4,0,1,0,0,0,0,0,0,0,0,0,0,0, ..jpeg];
            BinaryPrimitives.WriteInt32LittleEndian(tiff.AsSpan(30), jpeg.Length);
            var raf = new byte[92 + jpeg.Length];
            "FUJIFILMCCD-RAW "u8.CopyTo(raf);
            BinaryPrimitives.WriteUInt32BigEndian(raf.AsSpan(84), 92);
            BinaryPrimitives.WriteInt32BigEndian(raf.AsSpan(88), jpeg.Length);
            jpeg.CopyTo(raf, 92);
            var cr3 = new byte[16 + 56 + jpeg.Length];
            BinaryPrimitives.WriteUInt32BigEndian(cr3, 16);
            "ftypcrx "u8.CopyTo(cr3.AsSpan(4));
            BinaryPrimitives.WriteInt32BigEndian(cr3.AsSpan(16), 56 + jpeg.Length);
            "uuid"u8.CopyTo(cr3.AsSpan(20));
            Convert.FromHexString("EAF42B5E1C984B88B9FBB7DC406E4D16").CopyTo(cr3, 24);
            BinaryPrimitives.WriteInt32BigEndian(cr3.AsSpan(48), 24 + jpeg.Length);
            "PRVW"u8.CopyTo(cr3.AsSpan(52));
            BinaryPrimitives.WriteInt32BigEndian(cr3.AsSpan(68), jpeg.Length);
            jpeg.CopyTo(cr3, 72);
            foreach (var (name, bytes) in new[] { ("sample.ARW", tiff), ("sample.RAF", raf), ("sample.CR3", cr3) })
            {
                var file = Path.Combine(root.FullName, name);
                File.WriteAllBytes(file, bytes);
                using var actual = store.Load(file, name, 160, default, embeddedOnly: true);
                CheckColor(actual, blue: true);
            }
        }
        finally { root.Delete(true); }
    }

    [AvaloniaFact]
    public async Task ScrollingStartsColdReadsOnlyForTheSettledViewport()
    {
        var strip = new DesktopMediaStrip();
        var rows = Enumerable.Range(0, 2000).Select(i => new DesktopAssetRow($"id-{i}", $"{i}.jpg", false)).ToArray();
        var opened = new List<string>();
        var movingLookups = new List<string>();
        strip.AcquireMovingThumbnail = row =>
        {
            movingLookups.Add(row.Id);
            return null;
        };
        var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watching = false;
        strip.PresentGallery(rows, null, (row, _) =>
        {
            opened.Add(row.Id);
            if (watching) settled.TrySetResult();
            return Task.FromResult<NativePreviewBitmapCache.Lease?>(null);
        }, _ => false, new HashSet<string>(), cached: _ => null);
        var window = new Window { Width = 620, Height = 430, Content = strip };
        window.Show();
        try
        {
            window.UpdateLayout();
            Assert.NotEmpty(opened);
            opened.Clear();
            var scroll = (ILogicalScrollable)strip.Scroller.Content!;
            for (var jump = 1; jump <= 5; jump++)
            {
                scroll.Offset = new Vector(0, jump * 1200);
                window.UpdateLayout();
                Assert.Empty(opened);
            }
            watching = true;
            await settled.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.NotEmpty(opened);
            Assert.Equal(opened.Count, opened.Distinct().Count());
            Assert.Equal(movingLookups.Count, movingLookups.Distinct().Count());
            var visibleNames = ((Panel)scroll).Children
                .Where(tile => AutomationProperties.GetAutomationId(tile) == "desktop-media-tile")
                .Select(tile => tile.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetAutomationId(button) == "desktop-media-open"))
                .Select(AutomationProperties.GetName).Order().ToArray();
            Assert.Equal(visibleNames, rows.Where(row => opened.Contains(row.Id)).Select(row => row.DisplayName).Order());
        }
        finally { window.Close(); }
    }

    [Fact]
    public void InvalidOffsetsAndCyclicDirectoriesDoNotScanImageData()
    {
        // One little-endian IFD at 8, pointing its SubIFD back to itself and its successor outside the file.
        byte[] cycle = [0x49,0x49,42,0,8,0,0,0,1,0,0x4a,1,4,0,1,0,0,0,8,0,0,0,255,255,255,255];
        Assert.Empty(CameraPreviewIndex.Read(new MemoryStream(cycle), raw: true).Images);
        byte[] badSegment = [0xff,0xd8,0xff,0xe1,0xff,0xff,69,120,105,102,0,0,0,0,0,0];
        Assert.Empty(CameraPreviewIndex.Read(new MemoryStream(badSegment), raw: false).Images);
    }

    private static void CheckColor(Bitmap? actual, bool blue)
    {
        Assert.NotNull(actual);
        Assert.Equal(new PixelSize(160, 120), actual.PixelSize);
        using var png = new MemoryStream();
        actual.Save(png);
        using var decoded = SKBitmap.Decode(png.ToArray());
        var color = decoded.GetPixel(80, 60);
        Assert.True(blue ? color.Blue > 240 && color.Red < 15 : color.Red > 240 && color.Blue < 15);
    }

    private static byte[] Jpeg(SKColor color, int width, int height)
    {
        using var image = new SKBitmap(width, height);
        image.Erase(color);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        return jpeg.ToArray();
    }

    private static byte[] WithMpf(byte[] primary, byte[] preview, int imageType)
    {
        // APP2 with a little-endian MP Index and two 16-byte MP Entries.
        byte[] index = new byte[58];
        "II"u8.CopyTo(index);
        index[2] = 42;
        index[4] = 8;
        index[8] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(index.AsSpan(10), 0xb002);
        index[12] = 7;
        index[14] = 32;
        index[18] = 26;
        var entry = index.AsSpan(42);
        BinaryPrimitives.WriteInt32LittleEndian(entry, imageType);
        BinaryPrimitives.WriteInt32LittleEndian(entry[4..], preview.Length);
        BinaryPrimitives.WriteInt32LittleEndian(entry[8..], index.Length + primary.Length - 2);
        byte[] segment = [0xff, 0xe2, 0, (byte)(index.Length + 6), 77, 80, 70, 0, ..index];
        return [..primary[..2], ..segment, ..primary[2..], ..preview];
    }
}
