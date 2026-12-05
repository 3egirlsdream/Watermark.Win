using System.Buffers.Binary;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Headless;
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
    public void CachedLargerThumbnailSuppliesTheCorrectedGallerySize()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var store = new GalleryThumbnailStore(Path.Combine(root.FullName, "cache"));
            var path = Path.Combine(root.FullName, "photo.jpg");
            File.WriteAllBytes(path, Jpeg(SKColors.Coral, 1200, 900));
            using (var larger = store.Load(path, "same-photo", 960, CancellationToken.None))
                Assert.Equal(new PixelSize(960, 720), larger?.PixelSize);
            File.Delete(path);

            using var scaled = store.Load(path, "same-photo", 640, CancellationToken.None, cacheOnly: true);
            Assert.Equal(new PixelSize(640, 480), scaled?.PixelSize);
        }
        finally { root.Delete(recursive: true); }
    }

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
                Assert.Null(store.Load(path, $"version-{i}", 160, default, cacheOnly: true));
                using var loaded = store.Load(path, $"version-{i}", 160, default);
                CheckColor(loaded, blue);
                File.Delete(path);
                using var warm = new GalleryThumbnailStore(Path.Combine(root.FullName, "cache"))
                    .Load(path, $"version-{i}", 160, default, cacheOnly: true);
                CheckColor(warm, blue);
            }

            File.WriteAllBytes(path, primary);
            var cached = Directory.GetFiles(Path.Combine(root.FullName, "cache"));
            foreach (var png in cached) File.WriteAllBytes(png, [0x01, 0x02]);
            Assert.Null(store.Load(path, "version-0", 160, default, cacheOnly: true));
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
    public async Task WaterfallShowsOrientedWidthsBeforeThumbnailsAndReusesTheVersionedDiskCache()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var store = new GalleryThumbnailStore(Path.Combine(root.FullName, "cache"));
            var wide = Path.Combine(root.FullName, "wide.jpg");
            var portrait = Path.Combine(root.FullName, "rotated.jpg");
            File.WriteAllBytes(wide, Jpeg(SKColors.Blue, 240, 120));
            var landscape = Jpeg(SKColors.Red, 180, 120);
            // JPEG APP1 containing EXIF orientation 6 (90 degrees clockwise).
            byte[] exif = [0xff, 0xe1, 0, 34, 69, 120, 105, 102, 0, 0,
                73, 73, 42, 0, 8, 0, 0, 0, 1, 0, 0x12, 1, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0, 0];
            File.WriteAllBytes(portrait, [.. landscape[..2], .. exif, .. landscape[2..]]);
            DesktopAssetRow[] rows = [new(wide, "wide.jpg", false, wide), new(portrait, "rotated.jpg", false, portrait)];

            foreach (var warm in new[] { false, true })
            {
                using var cache = new NativePreviewBitmapCache();
                var strip = new DesktopMediaStrip();
                strip.SetAppearance(new(120));
                var headers = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var pixels = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                strip.ReadGalleryRatio = async (row, _, token) =>
                {
                    await headers.Task.WaitAsync(token);
                    return store.ReadDisplayRatio(row.Id, row.ThumbnailKey!, 320);
                };
                strip.PresentGallery(rows, null, async (row, token) =>
                {
                    await pixels.Task.WaitAsync(token);
                    return await cache.AcquireDecodedPhotoAsync(row.Id, () => store.Load(row.Id, row.Id, 320, token), 320, token);
                }, _ => false, new HashSet<string>());

                var window = new Window { Width = 920, Height = 440, Content = strip };
                window.Show();
                try
                {
                    window.UpdateLayout();
                    Assert.Empty(Tiles());
                    headers.SetResult();
                    await Until(() => Tiles().Length == 2);
                    Assert.Equal(0, cache.DecodeCount);
                    Assert.Equal(new double[] { 240, 80 }, Widths());

                    pixels.SetResult();
                    await Until(() => Tiles().All(t => t.Pixels is not null));
                    Assert.Equal(new double[] { 240, 80 }, Widths());
                    Assert.Equal(2, cache.DecodeCount);

                    FastFileList.Tile[] Tiles() => strip.GetVisualDescendants().OfType<FastFileList.Tile>()
                        .Where(t => t.Opacity > 0).ToArray();
                    double[] Widths() => Tiles().Select(t => t.Bounds.Width).ToArray();
                    async Task Until(Func<bool> condition)
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                        do { await Task.Delay(10, timeout.Token); window.UpdateLayout(); } while (!condition());
                    }
                }
                finally { window.Close(); }

                if (!warm)
                {
                    File.Delete(wide);
                    File.Delete(portrait);
                    Assert.Null(store.ReadDisplayRatio(portrait, "replacement version", 320));
                }
            }
        }
        finally { root.Delete(true); }
    }

    [AvaloniaFact]
    public async Task FirstWaterfallScrollShowsPlaceholdersAndMeasuresHeadersWhileMoving()
    {
        var strip = new DesktopMediaStrip();
        strip.SetAppearance(new(140, Density: PhotoGridDensity.Comfortable));
        strip.AcquireMovingThumbnail = _ => null;
        var rows = Enumerable.Range(0, 122).Select(i => new DesktopAssetRow($"{i:000}", $"{i:000}.png", false)).ToArray();
        var allowHeaders = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var measurements = new List<(string Id, bool Decode)>();
        var loadPhotos = new List<string>();
        strip.ReadGalleryRatio = async (row, allowDecode, token) =>
        {
            measurements.Add((row.Id, allowDecode));
            if (!allowDecode)
            {
                await allowHeaders.Task.WaitAsync(token);
                if (string.CompareOrdinal(row.Id, "100") >= 0) return null;
            }
            return 1.5;
        };
        strip.PresentGallery(rows, null, (row, _) =>
        {
            loadPhotos.Add(row.Id);
            return Task.FromResult<NativePreviewBitmapCache.Lease?>(null);
        }, _ => false, new HashSet<string>());
        var window = new Window { Width = 920, Height = 530, Content = strip };
        try
        {
            window.Show();
            window.UpdateLayout();
            var panel = (Panel)strip.Scroller.Content!;
            var scroll = (ILogicalScrollable)panel;
            FastFileList.Tile[] Visible() => panel.GetVisualDescendants().OfType<FastFileList.Tile>().Where(tile =>
                tile.TranslatePoint(default, panel) is { } top && top.Y + tile.Bounds.Height > 0 && top.Y < scroll.Viewport.Height).ToArray();
            bool CardsAreReady() => Visible() is { Length: > 0 } tiles && tiles.All(t => t.Opacity > 0);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await UntilAsync(CardsAreReady);
            measurements.Clear();
            loadPhotos.Clear();

            scroll.Offset = new Vector(0, 1800);
            window.UpdateLayout();
            Assert.NotEmpty(Visible());
            Assert.All(Visible(), tile => Assert.Equal(0, tile.Opacity));
            var placeholder = Visible().First(tile => tile.TranslatePoint(default, panel)!.Value.Y >= 0);
            var point = placeholder.TranslatePoint(new Point(20, 20), window)!.Value;
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            using (var frame = window.CaptureRenderedFrame()!)
            using (var stream = new MemoryStream())
            {
                frame.Save(stream);
                using var pixels = SKBitmap.Decode(stream.ToArray());
                Assert.Equal(new SKColor(243, 244, 246),
                    pixels.GetPixel((int)(point.X * window.RenderScaling), (int)(point.Y * window.RenderScaling)));
            }

            await UntilAsync(() => measurements.Count > 0, keepScrolling: true);
            Assert.All(measurements, measurement => Assert.False(measurement.Decode));
            allowHeaders.SetResult();
            await UntilAsync(CardsAreReady, keepScrolling: true);
            Assert.True(strip.IsThumbnailViewportMoving);
            Assert.All(measurements, measurement => Assert.False(measurement.Decode));
            Assert.Empty(loadPhotos);

            measurements.Clear();
            scroll.Offset = new Vector(0, scroll.Extent.Height);
            window.UpdateLayout();
            await UntilAsync(() => measurements.Any(m => !m.Decode), keepScrolling: true);
            Assert.All(measurements, measurement => Assert.False(measurement.Decode));
            await UntilAsync(CardsAreReady);
            Assert.Contains(measurements, measurement => measurement.Decode);

            async Task UntilAsync(Func<bool> ready, bool keepScrolling = false)
            {
                for (var step = 0; !ready(); step++)
                {
                    if (keepScrolling) scroll.Offset += new Vector(0, step % 2 == 0 ? -1 : 1);
                    await Task.Delay(10, timeout.Token);
                    window.UpdateLayout();
                }
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task WaterfallCancelsStaleMeasurementsAndOnlyReadsNearTheViewport()
    {
        var strip = new DesktopMediaStrip();
        strip.SetAppearance(new(120, Compact: false));
        var firstRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishOld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var measured = new HashSet<string>();
        CancellationToken oldToken = default;
        strip.ReadGalleryRatio = async (row, _, token) =>
        {
            if (row.ThumbnailKey == "old")
            {
                oldToken = token;
                firstRead.TrySetResult();
                await finishOld.Task;
                return 2;
            }
            measured.Add(row.Id);
            if (row.Id == "2") throw new IOException("Image is unavailable");
            return 0.75;
        };
        var selection = new HashSet<string>();
        void Show(DesktopAssetRow[] rows) => strip.PresentGallery(rows, null,
            (_, _) => Task.FromResult<NativePreviewBitmapCache.Lease?>(null), _ => false, selection);
        Show([new("same", "old.jpg", false, "old")]);
        var window = new Window { Width = 640, Height = 400, Content = strip };
        window.Show();
        try
        {
            window.UpdateLayout();
            Assert.False(firstRead.Task.IsCompleted);
            strip.SetAppearance(strip.Appearance with { Compact = true });
            window.UpdateLayout();
            await firstRead.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Show(Enumerable.Range(0, 3000).Select(i => new DesktopAssetRow(i == 0 ? "same" : i.ToString(), $"{i}.jpg", false, $"new-{i}")).ToArray());
            Assert.True(oldToken.IsCancellationRequested);
            finishOld.SetResult();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            Control[] tiles;
            do
            {
                await Task.Delay(10, timeout.Token);
                window.UpdateLayout();
                tiles = strip.GetVisualDescendants().OfType<Control>()
                    .Where(t => AutomationProperties.GetAutomationId(t) == "desktop-media-open" && t.Opacity > 0).ToArray();
            } while (tiles.Length < 8);
            Assert.Equal(tiles[0].Bounds.Width, tiles[1].Bounds.Width, 0);
            Assert.Equal(1.8, tiles[2].Bounds.Width / tiles[1].Bounds.Width, 1);
            Assert.InRange(measured.Count, tiles.Length, 70);
        }
        finally { finishOld.TrySetResult(); window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScrollingBackUsesDiskThumbnailsBeforeTheViewportSettles(bool list)
    {
        var root = Directory.CreateTempSubdirectory();
        using var cache = new NativePreviewBitmapCache(0);
        using var photo = new SKBitmap(640, 480);
        photo.Erase(SKColors.Blue);
        using var png = photo.Encode(SKEncodedImageFormat.Png, 100);
        var bytes = png.ToArray();
        var rows = Enumerable.Range(0, 122).Select(i =>
        {
            var path = Path.Combine(root.FullName, $"photo-{i:000}.png");
            File.WriteAllBytes(path, bytes);
            return new DesktopAssetRow(path, Path.GetFileName(path), false, path);
        }).ToArray();
        var store = new GalleryThumbnailStore(Path.Combine(root.FullName, "cache"));
        var strip = new DesktopMediaStrip { IsListView = list };
        strip.SetAppearance(new(212.3, false));
        var normalReads = new List<string>();
        var skipped = new List<CancellationToken>();
        var holdSkipped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var awayFromCache = false;
        strip.AcquireMovingThumbnail = row => cache.TryAcquireCachedPhoto(row.Id, 160);
        strip.PresentGallery(rows, null, (row, token) =>
        {
            normalReads.Add(row.Id);
            return Read(row, strip.ThumbnailPixels, token, cacheOnly: false);
        }, _ => false, new HashSet<string>(), cached: row => cache.TryAcquireCachedPhoto(row.Id, strip.ThumbnailPixels),
            loadCached: async (row, edge, token) =>
            {
                if (awayFromCache)
                {
                    skipped.Add(token);
                    await holdSkipped.Task.WaitAsync(token);
                }
                return await Read(row, edge, token, cacheOnly: true);
            });

        Task<NativePreviewBitmapCache.Lease?> Read(DesktopAssetRow row, int edge, CancellationToken token, bool cacheOnly) =>
            cache.AcquireDecodedPhotoAsync(row.Id, () => store.Load(row.Id, row.Id, edge, token, cacheOnly: cacheOnly), edge, token);

        var window = new Window { Width = 1200, Height = 680, Content = strip };
        try
        {
            window.Show();
            window.UpdateLayout();
            var panel = (Panel)strip.Scroller.Content!;
            var scroll = (ILogicalScrollable)panel;
            FastFileList.Tile[] Visible() => panel.GetVisualDescendants().OfType<FastFileList.Tile>().Where(tile =>
                tile.TranslatePoint(default, panel) is { } top && top.Y + tile.Bounds.Height > 0 && top.Y < scroll.Viewport.Height).ToArray();
            bool AllVisibleHavePixels() => Visible() is { Length: > 0 } tiles
                && tiles.All(tile => tile.Pixels is not null);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!AllVisibleHavePixels()) await Task.Delay(10, timeout.Token);

            var firstViewport = Visible().Length;
            normalReads.Clear();
            awayFromCache = true;
            scroll.Offset = new Vector(0, scroll.Extent.Height);
            window.UpdateLayout();
            Assert.Equal(Visible().Length, skipped.Count);
            Assert.All(skipped, token => Assert.False(token.IsCancellationRequested));
            using (var previous = cache.TryAcquireCachedPhoto(rows[0].Id, strip.ThumbnailPixels))
                Assert.Null(previous);
            awayFromCache = false;
            scroll.Offset = new Vector(0, 0);
            window.UpdateLayout();
            Assert.All(skipped, token => Assert.True(token.IsCancellationRequested));

            for (var step = 0; !AllVisibleHavePixels(); step++)
            {
                scroll.Offset = new Vector(0, step % 2 == 0 ? 1 : 0);
                window.UpdateLayout();
                await Task.Delay(10, timeout.Token);
            }

            Assert.Equal(firstViewport, Visible().Length);
            Assert.True(strip.IsThumbnailViewportMoving);
            Assert.Empty(normalReads);
        }
        finally
        {
            window.Close();
            strip.ClearThumbnails();
            holdSkipped.TrySetResult();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task ScrollingStartsColdReadsOnlyForTheSettledViewport()
    {
        var strip = new DesktopMediaStrip();
        var rows = Enumerable.Range(0, 2000).Select(i => new DesktopAssetRow($"id-{i}", $"{i}.jpg", false)).ToArray();
        var opened = new List<string>();
        var movingLookups = new List<string>();
        var diskLookups = new List<string>();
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
        }, _ => false, new HashSet<string>(), cached: _ => null, loadCached: (row, _, _) =>
        {
            diskLookups.Add(row.Id);
            return Task.FromResult<NativePreviewBitmapCache.Lease?>(null);
        });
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
            Assert.NotEmpty(diskLookups);
            Assert.Equal(diskLookups.Count, diskLookups.Distinct().Count());
            var visibleNames = ((Panel)scroll).GetVisualDescendants().OfType<FastFileList.Tile>()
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
