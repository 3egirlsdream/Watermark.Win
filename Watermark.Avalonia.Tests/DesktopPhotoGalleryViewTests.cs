using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopPhotoGalleryViewTests
{
    [AvaloniaFact]
    public void MediaStripSwitchesAcrossGridListAndGalleryWhilePreservingIsListViewCompatibility()
    {
        var strip = new DesktopMediaStrip { Width = 960, Height = 640 };
        var window = new Window { Width = 960, Height = 640, Content = strip };
        window.Show();
        try
        {
            var changedModes = new List<PhotoBrowserViewMode>();
            strip.ViewModeChanged += changedModes.Add;

            Assert.Equal(PhotoBrowserViewMode.Grid, strip.ViewMode);
            Assert.False(strip.IsListView);
            Assert.False(strip.IsGalleryView);

            strip.SetViewMode(PhotoBrowserViewMode.Gallery, notify: true);
            Assert.Equal(PhotoBrowserViewMode.Gallery, strip.ViewMode);
            Assert.True(strip.IsGalleryView);
            Assert.False(strip.IsListView);
            Assert.Equal([PhotoBrowserViewMode.Gallery], changedModes);

            // Entering narrow editor sidebar disables gallery view temporarily and falls back to last non-gallery mode.
            strip.AllowGalleryView = false;
            Assert.False(strip.IsGalleryView);
            Assert.False(strip.IsListView);

            // Returning to full-width gallery restores gallery view.
            strip.AllowGalleryView = true;
            Assert.True(strip.IsGalleryView);

            // Legacy IsListView API remains compatible.
            strip.IsListView = true;
            Assert.Equal(PhotoBrowserViewMode.List, strip.ViewMode);
            Assert.True(strip.IsListView);
            Assert.False(strip.IsGalleryView);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void PhotoBrowserStateNormalizesViewModeAndGalleryStripHeight()
    {
        var invalid = PhotoBrowserState.Empty() with
        {
            ViewMode = (PhotoBrowserViewMode)99,
            GalleryStripHeight = 999
        };
        var normalized = invalid.Normalize();
        Assert.Equal(PhotoBrowserViewMode.Grid, normalized.ViewMode);
        Assert.Equal(DesktopPhotoGalleryView.MaxStripHeight, normalized.GalleryStripHeight);

        var small = PhotoBrowserState.Empty() with
        {
            ViewMode = PhotoBrowserViewMode.Gallery,
            GalleryStripHeight = 12
        };
        var normalizedSmall = small.Normalize();
        Assert.Equal(PhotoBrowserViewMode.Gallery, normalizedSmall.ViewMode);
        Assert.Equal(DesktopPhotoGalleryView.MinStripHeight, normalizedSmall.GalleryStripHeight);
    }

    [AvaloniaFact]
    public async Task GalleryViewNavigatesRotatesZoomsCheckerboardsAndExitsCleanly()
    {
        var root = Directory.CreateTempSubdirectory();
        Window? window = null;
        using var cache = new NativePreviewBitmapCache(64L * 1024 * 1024, 32);
        try
        {
            var jpgPath = CreateSampleImage(root.FullName, "alpha.jpg", SKEncodedImageFormat.Jpeg, SKColors.CornflowerBlue, 320, 200);
            var pngPath = CreateSampleImage(root.FullName, "beta.png", SKEncodedImageFormat.Png, SKColors.MediumSeaGreen, 240, 240);
            var thirdPath = CreateSampleImage(root.FullName, "gamma.jpg", SKEncodedImageFormat.Jpeg, SKColors.Coral, 200, 300);

            DesktopAssetRow[] rows =
            [
                new(jpgPath, "alpha.jpg", false, jpgPath),
                new(pngPath, "beta.png", false, pngPath),
                new(thirdPath, "gamma.jpg", false, thirdPath)
            ];

            var gallery = new DesktopPhotoGalleryView { Width = 960, Height = 640 };
            gallery.ConfigureImagePipeline(
                row => cache.TryAcquireCachedPhoto(row.ThumbnailKey!, PhotoPreviewStage.StagePreviewEdge),
                (row, edge, token) => cache.AcquirePhotoThumbnailAsync(row.ThumbnailKey!, () => File.OpenRead(row.Id), edge, token),
                null,
                null);

            var selectedIds = new List<string>();
            var exited = false;
            var committedHeight = 0d;
            gallery.PhotoSelected += selectedIds.Add;
            gallery.ExitGalleryRequested += () => exited = true;
            gallery.StripHeightCommitted += h => committedHeight = h;

            window = new Window { Width = 960, Height = 640, Content = gallery };
            window.Show();

            gallery.Present(
                rows,
                jpgPath,
                row => cache.TryAcquireCachedPhoto(row.ThumbnailKey!, 160),
                (row, token) => cache.AcquirePhotoThumbnailAsync(row.ThumbnailKey!, () => File.OpenRead(row.Id), 160, token),
                null);

            await Until(() => gallery.Stage.HasImage && gallery.CurrentPhotoId == jpgPath);
            Assert.False(gallery.Stage.ShowCheckerboard);

            // Right arrow steps to PNG, which auto-enables checkerboard.
            var right = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right };
            Assert.True(gallery.TryHandleKeyDown(right));
            await Until(() => gallery.CurrentPhotoId == pngPath && gallery.Stage.HasImage);
            Assert.Contains(pngPath, selectedIds);
            Assert.True(gallery.Stage.ShowCheckerboard);

            // R rotates +90, Shift+R rotates -90 back to 0.
            Assert.True(gallery.TryHandleKeyDown(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.R }));
            Assert.Equal(90, gallery.Stage.RotationDegrees);
            Assert.True(gallery.TryHandleKeyDown(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.R, KeyModifiers = KeyModifiers.Shift }));
            Assert.Equal(0, gallery.Stage.RotationDegrees);

            // Z zooms, first Esc resets zoom, second Esc exits gallery.
            Assert.True(gallery.TryHandleKeyDown(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Z }));
            Assert.True(gallery.Stage.IsZoomed);
            Assert.True(gallery.TryHandleKeyDown(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape }));
            Assert.False(gallery.Stage.IsZoomed);
            Assert.False(exited);
            Assert.True(gallery.TryHandleKeyDown(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape }));
            Assert.True(exited);

            // Strip height clamps & notifies.
            gallery.SetStripHeight(140, notify: true);
            Assert.Equal(140, gallery.StripHeight);
            Assert.Equal(140, committedHeight);

            // Releasing gallery content returns bitmap leases cleanly.
            gallery.ReleaseStageContent();
            cache.ClearUnused();
            Assert.Equal(0, cache.Count);
        }
        finally
        {
            window?.Close();
            root.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task DoubleClickOpensBuiltInViewerAndSpaceTogglesQuickLookInPhotoWorkspaceWindow()
    {
        var root = Directory.CreateTempSubdirectory();
        PhotoWorkspaceWindow? window = null;
        try
        {
            var folder = root.CreateSubdirectory("photos").FullName;
            var first = CreateSampleImage(folder, "01-first.jpg", SKEncodedImageFormat.Jpeg, SKColors.SteelBlue, 300, 200);
            var second = CreateSampleImage(folder, "02-second.png", SKEncodedImageFormat.Png, SKColors.MediumPurple, 260, 260);
            var settings = Path.Combine(root.FullName, "Galleries");
            var gallery = PhotoGallery.Create("看图测试") with { Folders = [folder] };
            await new PhotoGalleryCatalog(settings).UpdateAsync(_ => [gallery]);

            window = new PhotoWorkspaceWindow(workingRoot: root.FullName);
            window.Show();

            var tabs = window.GetVisualDescendants().OfType<TabStrip>().Single(t => AutomationProperties.GetName(t) == "图库");
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var viewer = Field<DesktopPhotoViewerOverlay>(window, "photoViewerOverlay");
            var quickLook = Field<DesktopQuickLookOverlay>(window, "quickLookOverlay");
            var loadField = typeof(PhotoWorkspaceWindow).GetField("galleryLoad", BindingFlags.NonPublic | BindingFlags.Instance)!;

            await Until(() => tabs.Items.OfType<GalleryTab>().Any(t => t.Id == gallery.Id));
            tabs.SelectedItem = tabs.Items.OfType<GalleryTab>().Single(t => t.Id == gallery.Id);
            await Until(() => strip.VisibleRows.Count == 2 && loadField.GetValue(window) is null);

            var expectedFirst = strip.VisibleRows[0].Id;
            var expectedSecond = strip.VisibleRows[1].Id;

            // 1. Space opens QuickLook overlay, Right steps to second photo, Space closes it.
            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Space,
                Source = strip
            });
            await Until(() => quickLook.IsVisible && quickLook.Stage.HasImage);
            Assert.Equal(expectedFirst, quickLook.CurrentPhotoId);
            Assert.False(viewer.IsVisible);

            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Right,
                Source = quickLook
            });
            await Until(() => quickLook.CurrentPhotoId == expectedSecond && quickLook.Stage.HasImage);

            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Space,
                Source = quickLook
            });
            Assert.False(quickLook.IsVisible);

            // 2. Space inside a TextBox attached to the visual tree must NOT open QuickLook.
            var textBox = window.GetVisualDescendants().OfType<TextBox>().First();
            textBox.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Space,
                Source = textBox
            });
            Assert.False(quickLook.IsVisible);

            // 3. Double-clicking (Activated) opens Built-in Image Viewer with unified top-left titlebar back button and does NOT jump into Watermark Editor.
            var titleBarBackStrip = window.GetVisualDescendants().OfType<Control>()
                .Single(c => AutomationProperties.GetAutomationId(c) == "desktop-titlebar-back-strip");
            var titleBarBackButton = window.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "desktop-titlebar-back");
            var titleBarPageTitle = window.GetVisualDescendants().OfType<TextBlock>()
                .Single(t => AutomationProperties.GetAutomationId(t) == "desktop-titlebar-page-title");
            var fileMenuButton = window.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "desktop-titlebar-menu-file");

            var files = Field<FastFileList>(strip, "files");
            var activatedField = typeof(FastFileList).GetField("Activated", BindingFlags.NonPublic | BindingFlags.Instance)!;
            ((Action<string>?)activatedField.GetValue(files))?.Invoke(expectedFirst);

            await Until(() => viewer.IsVisible && viewer.Stage.HasImage);
            window.UpdateLayout();
            Assert.Equal(expectedFirst, viewer.CurrentPhotoId);
            Assert.True(Field<bool>(window, "galleryMode"));
            Assert.True(titleBarBackStrip.IsVisible);
            Assert.True(titleBarBackButton.IsEffectivelyVisible);
            Assert.Equal("退出看图", AutomationProperties.GetName(titleBarBackButton));
            Assert.Equal("图片预览", titleBarPageTitle.Text);
            Assert.False(fileMenuButton.IsEffectivelyVisible);
            var embeddedViewerBack = viewer.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "photo-viewer-back");
            Assert.False(embeddedViewerBack.IsVisible);

            // Stepping inside Built-in Viewer works and toggles Info panel into DetailsHost.
            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.I,
                Source = viewer
            });
            Assert.True(viewer.DetailsHost.IsVisible);

            // Clicking unified top-left titlebar back button closes Built-in Viewer and restores titlebar menus.
            titleBarBackButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.False(viewer.IsVisible);
            Assert.False(titleBarBackStrip.IsVisible);
            Assert.True(fileMenuButton.IsEffectivelyVisible);
            Assert.Equal("返回主界面", AutomationProperties.GetName(titleBarBackButton));

            // Re-opening via double-click and pressing Esc also closes Built-in Viewer and restores titlebar menus.
            ((Action<string>?)activatedField.GetValue(files))?.Invoke(expectedFirst);
            await Until(() => viewer.IsVisible && viewer.Stage.HasImage);
            Assert.True(titleBarBackStrip.IsVisible);
            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Escape,
                Source = viewer
            });
            window.UpdateLayout();
            Assert.False(viewer.IsVisible);
            Assert.False(titleBarBackStrip.IsVisible);
            Assert.True(fileMenuButton.IsEffectivelyVisible);

            // 4. Switching to Gallery View persists in PhotoBrowserState.
            strip.SetViewMode(PhotoBrowserViewMode.Gallery, notify: true);
            await Until(() => strip.GalleryView.IsVisible && strip.GalleryView.Stage.HasImage);
            var browser = Field<PhotoBrowserState>(window, "browser");
            Assert.Equal(PhotoBrowserViewMode.Gallery, browser.ViewMode);

            // 5. Clicking Edit Watermark inside Built-in Viewer closes viewer and enters Watermark Editor.
            window.OpenPhotoViewer(expectedFirst);
            await Until(() => viewer.IsVisible);
            var editButton = viewer.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "photo-viewer-edit-watermark");
            editButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => !viewer.IsVisible && !Field<bool>(window, "galleryMode"));
            Assert.False(strip.IsGalleryView);
        }
        finally
        {
            window?.Close();
            root.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task SharedPreviewStageReusesCachedBitmapWithoutDuplicateDecoding()
    {
        var root = Directory.CreateTempSubdirectory();
        Window? window = null;
        using var cache = new NativePreviewBitmapCache(64L * 1024 * 1024, 32);
        try
        {
            var path = CreateSampleImage(root.FullName, "cached.jpg", SKEncodedImageFormat.Jpeg, SKColors.DarkSlateBlue, 400, 300);
            var row = new DesktopAssetRow(path, "cached.jpg", false, path);
            var stage = new PhotoPreviewStage
            {
                Width = 640,
                Height = 480,
                TryAcquireInstant = r => cache.TryAcquireCachedPhoto(r.ThumbnailKey!, PhotoPreviewStage.StagePreviewEdge),
                LoadStageAsync = (r, edge, token) => cache.AcquirePhotoThumbnailAsync(r.ThumbnailKey!, () => File.OpenRead(r.Id), edge, token)
            };
            window = new Window { Width = 640, Height = 480, Content = stage };
            window.Show();

            Assert.True(await stage.ShowAsync(row));
            var decodesAfterFirst = cache.DecodeCount;
            Assert.Equal(1, decodesAfterFirst);

            // Showing the same photo again hits the warm cache without another decode.
            Assert.True(await stage.ShowAsync(row));
            Assert.Equal(decodesAfterFirst, cache.DecodeCount);

            stage.Clear();
            cache.ClearUnused();
            Assert.Equal(0, cache.Count);
        }
        finally
        {
            window?.Close();
            root.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task GalleryViewDisplaysImmediatelyWhileLoadingAndAvoidsFilmstripResetOnMetadataRefresh()
    {
        var root = Directory.CreateTempSubdirectory();
        Window? window = null;
        using var cache = new NativePreviewBitmapCache(64L * 1024 * 1024, 32);
        try
        {
            var p1 = CreateSampleImage(root.FullName, "one.jpg", SKEncodedImageFormat.Jpeg, SKColors.Navy, 240, 180);
            var p2 = CreateSampleImage(root.FullName, "two.jpg", SKEncodedImageFormat.Jpeg, SKColors.ForestGreen, 240, 180);
            var strip = new DesktopMediaStrip { Width = 960, Height = 640 };
            strip.SetViewMode(PhotoBrowserViewMode.Gallery, notify: false);
            strip.GalleryView.ConfigureImagePipeline(
                r => cache.TryAcquireCachedPhoto(r.ThumbnailKey!, PhotoPreviewStage.StagePreviewEdge),
                (r, edge, token) => cache.AcquirePhotoThumbnailAsync(r.ThumbnailKey!, () => File.OpenRead(r.Id), edge, token),
                null,
                null);
            window = new Window { Width = 960, Height = 640, Content = strip };
            window.Show();

            // While loading with 0 rows, skeleton screen is visible instead of blank white and shimmers smoothly.
            strip.SetGalleryLoading(true);
            var loadingState = Field<GallerySkeletonView>(strip, "galleryLoadingState");
            Assert.True(loadingState.IsVisible);
            Assert.False(strip.GalleryView.IsVisible);
            await Task.Delay(35);
            global::Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(35);
            global::Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
            Assert.True(loadingState.ShimmerPhase > 0, "Gallery skeleton should advance its shimmer phase while visible.");

            // As soon as first batch arrives (even while loadingGallery is still true), GalleryView displays immediately.
            DesktopAssetRow[] batch1 =
            [
                new(p1, "one.jpg", false, p1),
                new(p2, "two.jpg", false, p2)
            ];
            strip.PresentGallery(
                batch1,
                p1,
                (r, token) => cache.AcquirePhotoThumbnailAsync(r.ThumbnailKey!, () => File.OpenRead(r.Id), 160, token),
                _ => false,
                new HashSet<string>(),
                r => cache.TryAcquireCachedPhoto(r.ThumbnailKey!, 160));

            Assert.True(strip.GalleryView.IsVisible);
            Assert.False(loadingState.IsVisible);
            await Until(() => strip.GalleryView.Stage.HasImage);
            var initialSource = strip.GalleryView.Filmstrip.ItemsSource;
            var decodesAfterFirst = cache.DecodeCount;

            // Metadata enrichment publishes a new row array with identical IDs/keys: ItemsSource must NOT reset and stage must NOT re-decode.
            DesktopAssetRow[] enriched =
            [
                new(p1, "one.jpg", false, p1, Facts: new PhotoFileFacts(Bytes: 12345)),
                new(p2, "two.jpg", false, p2, Facts: new PhotoFileFacts(Bytes: 23456))
            ];
            strip.PresentGallery(
                enriched,
                p1,
                (r, token) => cache.AcquirePhotoThumbnailAsync(r.ThumbnailKey!, () => File.OpenRead(r.Id), 160, token),
                _ => false,
                new HashSet<string>(),
                r => cache.TryAcquireCachedPhoto(r.ThumbnailKey!, 160));

            Assert.Same(initialSource, strip.GalleryView.Filmstrip.ItemsSource);
            Assert.Equal(decodesAfterFirst, cache.DecodeCount);
        }
        finally
        {
            window?.Close();
            root.Delete(recursive: true);
        }
    }

    private static string CreateSampleImage(string dir, string name, SKEncodedImageFormat format, SKColor color, int width, int height)
    {
        var path = Path.Combine(dir, name);
        using var bmp = new SKBitmap(width, height);
        bmp.Erase(color);
        using var data = bmp.Encode(format, 90);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private static T Field<T>(object target, string name) =>
        (T)target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!;

    private static async Task Until(Func<bool> condition, int timeoutMs = 6000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            Dispatcher.UIThread.RunJobs();
            if (Environment.TickCount64 > deadline)
                throw new TimeoutException("Condition was not met within timeout.");
            await Task.Delay(15);
        }
        Dispatcher.UIThread.RunJobs();
    }
}
