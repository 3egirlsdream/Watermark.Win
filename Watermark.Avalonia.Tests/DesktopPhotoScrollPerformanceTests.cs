using System.Collections.Specialized;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopPhotoScrollPerformanceTests
{
    [AvaloniaFact]
    public void FractionalWaterfallSizeKeepsTheMatchingThumbnailBucket()
    {
        var strip = new DesktopMediaStrip();
        strip.SetAppearance(new(177.8529411764706, Compact: true));
        Assert.Equal(320, strip.ThumbnailPixels);
    }

    [AvaloniaFact]
    public void LoadingAnUnpublishedGalleryDrawsPlaceholdersWithoutTiles()
    {
        var strip = new DesktopMediaStrip();
        strip.SetGalleryLoading(true);
        var window = new Window { Width = 720, Height = 480, Content = strip };
        window.Show();
        try
        {
            window.UpdateLayout();
            var panel = (Panel)strip.Scroller.Content!;
            Assert.Empty(panel.GetVisualDescendants().OfType<FastFileList.Tile>());
            var position = panel.TranslatePoint(new Point(24, 24), window)!.Value;
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            using var frame = window.CaptureRenderedFrame()!;
            using var stream = new MemoryStream();
            frame.Save(stream);
            using var pixels = SKBitmap.Decode(stream.ToArray());
            Assert.Equal(new SKColor(243, 244, 246), pixels.GetPixel((int)position.X, (int)position.Y));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void RestoringGalleryPositionLoadsOnlyTheDestinationViewport()
    {
        var requested = new List<string>();
        var rows = Enumerable.Range(0, 1000).Select(i => new DesktopAssetRow($"photo-{i}", $"{i}.jpg", false)).ToArray();
        var strip = new DesktopMediaStrip();
        strip.PresentGallery(rows, null, (row, _) =>
        {
            requested.Add(row.Id);
            return Task.FromResult<NativePreviewBitmapCache.Lease?>(null);
        }, _ => false, new HashSet<string>());
        var window = new Window { Width = 720, Height = 430, Content = strip };
        window.Show();
        try
        {
            var scroller = strip.Scroller;
            window.UpdateLayout();
            scroller.Offset = new Vector(0, (scroller.Extent.Height - scroller.Viewport.Height) * .75);
            window.UpdateLayout();
            var saved = strip.CaptureScrollPosition(null);

            scroller.Offset = default;
            requested.Clear();
            strip.RestoreScrollPosition(saved);
            window.UpdateLayout();

            Assert.Equal(saved.Offset, scroller.Offset.Y, 2);
            Assert.DoesNotContain(rows.Take(100), row => requested.Contains(row.Id));
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScrollingReusesTilesAndDiscardsLateImages(bool list)
    {
        using var cache = new NativePreviewBitmapCache(0);
        using var source = new SKBitmap(32, 48);
        using var bytes = source.Encode(SKEncodedImageFormat.Png, 90);
        var slowPhoto = new TaskCompletionSource<NativePreviewBitmapCache.Lease?>();
        var firstRequest = CancellationToken.None;
        var requests = new List<string>();
        var rows = Enumerable.Range(0, 5000).Select(i => new DesktopAssetRow($"id-{i}", $"{i}.jpg", false)).ToArray();
        var strip = new DesktopMediaStrip { IsListView = list };
        strip.PresentGallery(rows, null, (row, token) =>
        {
            requests.Add(row.Id);
            if (row != rows[0]) return Task.FromResult<NativePreviewBitmapCache.Lease?>(null);
            firstRequest = token;
            return slowPhoto.Task;
        }, _ => false, new HashSet<string>());
        var window = new Window { Width = 620, Height = 430, Content = strip };
        window.Show();
        try
        {
            window.UpdateLayout();
            var panel = (Panel)strip.Scroller.Content!;
            var scroll = (ILogicalScrollable)panel;
            FastFileList.Tile[] Tiles() => panel.GetVisualDescendants().OfType<FastFileList.Tile>().ToArray();
            var seen = Tiles().ToHashSet();
            var largestViewport = seen.Count;
            var firstTile = Tiles()[0];
            var bounds = firstTile.Bounds;
            var point = firstTile.TranslatePoint(default, panel)!.Value;
            scroll.Offset = new Vector(0, 1);
            window.UpdateLayout();
            Assert.Same(firstTile, Tiles()[0]);
            Assert.Equal(bounds, firstTile.Bounds);
            Assert.Equal(point.Y - 1, firstTile.TranslatePoint(default, panel)!.Value.Y, 0.001);
            Assert.Empty(firstTile.GetVisualDescendants());
            Assert.Empty(firstTile.Check.GetVisualDescendants());
            Assert.Same(firstTile.Parent, firstTile.Check.Parent);
            requests.Clear();
            // Multiple offsets before a layout pass should only request the final viewport.
            for (var jump = 1; jump <= 8; jump++) scroll.Offset = new Vector(0, jump * 1200);
            Assert.Empty(requests);
            window.UpdateLayout();
            Assert.True(firstRequest.IsCancellationRequested);
            var tiles = Tiles();
            Assert.Equal(tiles.Length, requests.Count);
            Assert.InRange(tiles.Count(seen.Contains), largestViewport - 1, largestViewport);
            slowPhoto.SetResult(cache.AcquirePhotoThumbnail("late", bytes.AsStream, 160));
            await Task.Yield();
            Assert.Equal(0, cache.Count);
            Assert.All(tiles, t => Assert.Null(t.Pixels));

            var attachedOrRemoved = 0;
            var interactions = (Panel)tiles[0].Parent!;
            interactions.Children.CollectionChanged += (_, args) =>
            {
                if (args.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Remove) attachedOrRemoved++;
            };
            for (var i = 0; i < 30; i++)
            {
                scroll.Offset += new Vector(0, 83);
                window.UpdateLayout();
                tiles = Tiles();
                largestViewport = Math.Max(largestViewport, tiles.Length);
                seen.UnionWith(tiles);
            }
            Assert.InRange(seen.Count, largestViewport, largestViewport + 2);
            Assert.Equal(0, attachedOrRemoved);
            var open = tiles[^1];
            var name = AutomationProperties.GetName(open);
            var expected = rows.Single(r => r.DisplayName == name).Id;
            string? clicked = null;
            strip.Selected += id => clicked = id;
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(expected, clicked);

            var visible = tiles.First(t => t.Check.TranslatePoint(new Point(11, 11), panel) is { } center
                && new Rect(panel.Bounds.Size).Contains(center));
            string? menuId = null;
            strip.CreateMediaCommands = id => { menuId = id; return [new MenuItem { Header = "测试" }]; };
            var checkPoint = visible.Check.TranslatePoint(new Point(11, 11), window)!.Value;
            window.MouseDown(checkPoint, MouseButton.Right);
            window.MouseUp(checkPoint, MouseButton.Right);
            Assert.Equal(visible.MediaId, menuId);
            Assert.True(visible.ContextMenu!.IsOpen);
            Assert.Equal(expected, clicked);
            visible.ContextMenu.Close();
        }
        finally { slowPhoto.TrySetResult(null); window.Close(); strip.ClearThumbnails(); }
    }

    [AvaloniaFact]
    public void ZoomKeepsDisplayedPixelsUntilTheFinalResolutionIsCommitted()
    {
        using var cache = new NativePreviewBitmapCache();
        using var image = new SKBitmap(900, 600);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 85);
        var strip = new DesktopMediaStrip();
        strip.SetAppearance(new(100, false));
        var loads = new List<int>();
        strip.PresentGallery([new("id", "test.jpg", false, "revision")], null, (_, _) =>
        {
            loads.Add(strip.ThumbnailPixels);
            return Task.FromResult(cache.AcquirePhotoThumbnail("revision", data.AsStream, strip.ThumbnailPixels));
        }, _ => false, new HashSet<string>());
        var window = new Window { Width = 860, Height = 450, Content = strip };
        window.Show();
        try
        {
            window.UpdateLayout();
            var initial = Assert.Single(loads);
            var displayed = strip.GetVisualDescendants().OfType<FastFileList.Tile>().Single();
            var original = displayed.Pixels;
            var frost = ((Panel)strip.Scroller.Content!).GetVisualDescendants().OfType<Control>()
                .Single(c => c.Effect is global::Avalonia.Media.BlurEffect);
            Assert.True(frost.IsEffectivelyVisible);
            var slider = strip.GetVisualDescendants().OfType<Slider>().Single(c => AutomationProperties.GetAutomationId(c) == "desktop-media-zoom");
            for (var i = 101; i <= 290; i++) slider.Value = i;
            window.UpdateLayout();
            Assert.Equal(290, strip.Appearance.Size);
            Assert.Same(original, displayed.Pixels);
            Assert.False(frost.IsEffectivelyVisible);
            Assert.Single(loads);
            strip.CloseMenus();
            window.UpdateLayout();
            Assert.Equal(new[] { initial, strip.ThumbnailPixels }, loads);
            Assert.True(strip.ThumbnailPixels > initial);
            Assert.NotSame(original, displayed.Pixels);
            Assert.True(frost.IsEffectivelyVisible);
            Assert.Equal(2, cache.DecodeCount);
        }
        finally { window.Close(); strip.ClearThumbnails(); }
    }

    [AvaloniaFact]
    public void ZoomingOutFetchesNewlyVisibleColdPhotosOnlyOnRelease()
    {
        var strip = new DesktopMediaStrip();
        strip.SetAppearance(new(280, false));
        var loads = new List<string>();
        var rows = Enumerable.Range(0, 1000).Select(i => new DesktopAssetRow($"id-{i}", $"{i}.jpg", false)).ToArray();
        strip.PresentGallery(rows, null, (row, _) =>
        {
            loads.Add(row.Id);
            return Task.FromResult<NativePreviewBitmapCache.Lease?>(null);
        }, _ => false, new HashSet<string>(), cached: _ => null);
        var window = new Window { Width = 620, Height = 430, Content = strip };
        window.Show();
        try
        {
            window.UpdateLayout();
            var initiallyRequested = loads.ToHashSet();
            var slider = strip.GetVisualDescendants().OfType<Slider>().Single(c => AutomationProperties.GetAutomationId(c) == "desktop-media-zoom");
            loads.Clear();
            foreach (var value in new[] { 180, 96, 72 })
            {
                slider.Value = value;
                window.UpdateLayout();
            }
            Assert.Empty(loads);
            strip.CloseMenus();
            window.UpdateLayout();
            Assert.NotEmpty(loads);
            Assert.Equal(loads.Count, loads.Distinct().Count());
            Assert.DoesNotContain(loads, initiallyRequested.Contains);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ColdPhotoReadDoesNotBlockLeaseReleaseAndConcurrentConsumersDecodeOnce()
    {
        using var image = new SKBitmap(48, 32);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        using var cache = new NativePreviewBitmapCache(0);
        using var warm = cache.AcquirePhotoThumbnail("warm", data.AsStream, 160)!;
        using var cancelled = new CancellationTokenSource();
        var discardedOpens = 0;
        var discarded = cache.AcquirePhotoThumbnailAsync("scrolled-away", () =>
        {
            Interlocked.Increment(ref discardedOpens);
            return data.AsStream();
        }, 160, cancelled.Token, deferColdRead: true);
        cancelled.Cancel();
        Assert.Null(await discarded);
        Assert.Equal(0, discardedOpens);

        using var releaseRead = new ManualResetEventSlim();
        var enteredRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var opens = 0;
        Stream Open()
        {
            Interlocked.Increment(ref opens);
            enteredRead.TrySetResult();
            if (!releaseRead.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            return data.AsStream();
        }
        var first = cache.AcquirePhotoThumbnailAsync("cold", Open, 320, CancellationToken.None);
        await enteredRead.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            await Task.Run(warm.Dispose).WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(0, cache.Count);
            var second = cache.AcquirePhotoThumbnailAsync("cold", Open, 160, CancellationToken.None);
            using var skipped = new CancellationTokenSource();
            var queued = Enumerable.Range(0, 3).Select(_ =>
                cache.AcquirePhotoThumbnailAsync("cold", Open, 320, skipped.Token)).ToArray();
            var unrelated = Enumerable.Range(0, 16).Select(i => $"other-{i}")
                .First(key => ((uint)key.GetHashCode(StringComparison.Ordinal) % 16) !=
                    ((uint)"cold".GetHashCode(StringComparison.Ordinal) % 16));
            using (var other = await cache.AcquirePhotoThumbnailAsync(unrelated, data.AsStream, 160, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(3)))
                Assert.NotNull(other);
            var cancellationExceptions = 0;
            var skippedToken = skipped.Token;
            void CountCancellation(object? sender, FirstChanceExceptionEventArgs args)
            {
                if (args.Exception is OperationCanceledException error && error.CancellationToken == skippedToken)
                    Interlocked.Increment(ref cancellationExceptions);
            }
            AppDomain.CurrentDomain.FirstChanceException += CountCancellation;
            try
            {
                skipped.Cancel();
                Assert.All(await Task.WhenAll(queued).WaitAsync(TimeSpan.FromSeconds(3)), lease => Assert.Null(lease));
                Assert.Equal(0, cancellationExceptions);
            }
            finally { AppDomain.CurrentDomain.FirstChanceException -= CountCancellation; }
            releaseRead.Set();
            using var larger = await first;
            using var smaller = await second;
            Assert.NotNull(larger);
            Assert.NotNull(smaller);
            Assert.Same(larger.Bitmap, smaller.Bitmap);
            Assert.Equal(1, opens);
            Assert.Equal(3, cache.DecodeCount);
        }
        finally { releaseRead.Set(); }
    }
}
