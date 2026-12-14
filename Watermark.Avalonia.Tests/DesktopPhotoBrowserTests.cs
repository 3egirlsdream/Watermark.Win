using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopPhotoBrowserTests
{
    [Fact]
    public async Task GalleryMetadataSurvivesReopeningAndRejectsAnUpdatedFileVersion()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "photo.jpg");
            using var bitmap = new SKBitmap(48, 32);
            using var jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
            File.WriteAllBytes(path, jpeg.ToArray());
            DesktopDesignerMouseCreationTests.EmbedRealCameraExif(path);
            var info = new FileInfo(path);
            var file = new GalleryFile(path, info.Length, info.LastWriteTimeUtc.Ticks, null, false);
            var cacheFile = Path.Combine(root.FullName, "metadata.json");
            var first = new GalleryMetadataIndex(cacheFile);
            var original = first.Read(file, CancellationToken.None);
            await first.PersistAsync(CancellationToken.None);

            var reopened = new GalleryMetadataIndex(cacheFile);
            await reopened.RestoreAsync();
            var summary = Assert.IsType<GalleryPhotoMetadata>(reopened.Cached(file));
            Assert.Equal("LEICA M11", summary.Photo.Model);
            Assert.Equal(original.Photo.DateTimeOriginal, summary.Photo.DateTimeOriginal);
            Assert.Empty(summary.Exif);
            Assert.Null(reopened.Cached(new GalleryFile(path, file.Length, file.Modified + 1, null, false)));
        }
        finally { root.Delete(recursive: true); }
    }

    [AvaloniaTheory]
    [InlineData(PhotoGroup.Type, "JPG")]
    [InlineData(PhotoGroup.Camera, "LEICA M11")]
    public async Task OpeningSavedGroupedGalleryPublishesTheCompleteGroupsOnTheFirstFrame(PhotoGroup group, string firstHeader)
    {
        var root = Directory.CreateTempSubdirectory();
        PhotoWorkspaceWindow? window = null;
        try
        {
            var folder = root.CreateSubdirectory("photos").FullName;
            using var bitmap = new SKBitmap(48, 32);
            bitmap.Erase(SKColors.Teal);
            using var jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 90);
            var seed = Path.Combine(root.FullName, "camera.jpg");
            File.WriteAllBytes(seed, jpeg.ToArray());
            DesktopDesignerMouseCreationTests.EmbedRealCameraExif(seed);
            var cameraPhoto = File.ReadAllBytes(seed);
            var otherPhoto = png.ToArray();
            for (var i = 0; i < 270; i++)
                File.WriteAllBytes(Path.Combine(folder, i % 2 == 0 ? $"{i:000}.png" : $"{i:000}.jpg"),
                    i % 2 == 0 ? otherPhoto : cameraPhoto);
            var settings = Path.Combine(root.FullName, "Galleries");
            var gallery = PhotoGallery.Create("分组图库") with { Folders = [folder] };
            var other = PhotoGallery.Create("其他图库") with { Files = [seed] };
            await new PhotoGalleryCatalog(settings).UpdateAsync(_ => [gallery, other]);
            await new DesktopPhotoBrowserStore(settings).UpdateAsync(state => state.WithListPreferences($"Gallery:{gallery.Id}",
                    _ => new(Ordering: new(PhotoSort.Name, Group: group))));

            window = new PhotoWorkspaceWindow(workingRoot: root.FullName);
            window.Show();
            var tabs = Named<TabStrip>(window, "图库");
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var panel = (Panel)strip.Scroller.Content!;
            var scroll = (ILogicalScrollable)panel;
            var published = new List<(IReadOnlyList<DesktopAssetRow> Rows, string? Header)>();
            scroll.ScrollInvalidated += (_, _) =>
            {
                var rows = strip.VisibleRows;
                if (tabs.SelectedItem is not GalleryTab selected || selected.Id != gallery.Id ||
                    rows.Count == 0 || ReferenceEquals(rows, published.LastOrDefault().Rows)) return;
                var header = panel.GetVisualDescendants().FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == "desktop-media-group");
                published.Add((rows, header is null ? null : AutomationProperties.GetName(header)));
            };
            var load = typeof(PhotoWorkspaceWindow).GetField("galleryLoad", BindingFlags.NonPublic | BindingFlags.Instance)!;
            await Until(() => tabs.Items.OfType<GalleryTab>().Any(t => t.Id == gallery.Id));
            tabs.SelectedItem = tabs.Items.OfType<GalleryTab>().Single(t => t.Id == gallery.Id);
            await Until(() => strip.VisibleRows.Count == 270 && load.GetValue(window) is null);

            var first = Assert.Single(published);
            Assert.Equal(270, first.Rows.Count);
            Assert.Equal(firstHeader, first.Header);
            Assert.Equal(Enumerable.Range(0, 270).Where(i => i % 2 != 0).Select(i => $"{i:000}.jpg"),
                first.Rows.Take(135).Select(row => row.DisplayName));
            if (group == PhotoGroup.Camera)
                Assert.All(first.Rows.Take(135), row => Assert.Equal("LEICA M11", row.Facts?.Photo?.Model));

            tabs.SelectedItem = tabs.Items.OfType<GalleryTab>().Single(t => t.Id == other.Id);
            await Until(() => strip.VisibleRows.Count == 1 && load.GetValue(window) is null);
            published.Clear();
            tabs.SelectedItem = tabs.Items.OfType<GalleryTab>().Single(t => t.Id == gallery.Id);
            await Until(() => strip.VisibleRows.Count == 270 && load.GetValue(window) is null);
            var reopened = Assert.Single(published);
            Assert.Equal(firstHeader, reopened.Header);
            if (group == PhotoGroup.Camera)
                Assert.Same(first.Rows[0].Facts!.Photo, reopened.Rows[0].Facts!.Photo);
        }
        finally
        {
            if (window is not null) { window.Close(); await Until(() => !window.IsVisible); }
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void GridAndListApplyEverySortAndGroupToTheOriginalFileIds()
    {
        var strip = new DesktopMediaStrip();
        var window = new Window { Width = 860, Height = 780, Content = strip };
        DesktopAssetRow Row(string name, int n)
        {
            var path = Path.Combine(Path.GetTempPath(), name, name + ".jpg");
            return new(path, Path.GetFileName(path), false, Facts: new(n, n, n, n,
                new WMPhotoMetadata
                {
                    Model = $"Camera{n}",
                    LensModel = $"Lens{n}",
                    Width = n,
                    Height = n,
                    DateTimeOriginal = new DateTimeOffset(2020 + n, 1, 1, 0, 0, 0, TimeSpan.Zero)
                },
                DurationMs: n, Place: "杭州", Notes: new(Rating: n, Pick: PhotoPick.Rejected)));
        }
        var rows = new[] { Row("b", 2), Row("a", 1), Row("c", 3) };
        window.Show();
        try
        {
            strip.PresentGallery(rows, null, (_, _) => Task.FromResult<NativePreviewBitmapCache.Lease?>(null), _ => false, new HashSet<string>());
            foreach (var sort in Enum.GetValues<PhotoSort>().Where(s => s != PhotoSort.Random))
            {
                strip.SetOptions(new(sort));
                Assert.Equal(new[] { "a.jpg", "b.jpg", "c.jpg" }, Names());
                strip.SetOptions(new(sort, true));
                Assert.Equal(new[] { "c.jpg", "b.jpg", "a.jpg" }, Names());
            }
            strip.SetOptions(new(PhotoSort.Random, Seed: 123)); var random = Names();
            strip.SetOptions(new(PhotoSort.Added)); strip.SetOptions(new(PhotoSort.Random, Seed: 123));
            Assert.Equal(random, Names());
            foreach (var list in new[] { false, true })
            {
                strip.IsListView = list;
                foreach (var (group, label) in new (PhotoGroup, string)[] { (PhotoGroup.Folder, Path.Combine(Path.GetTempPath(),"a")),
                    (PhotoGroup.Type,"JPG"), (PhotoGroup.Day,"2021-01-01"), (PhotoGroup.Month,"2021-01"), (PhotoGroup.Year,"2021"),
                    (PhotoGroup.Rating,"1 星"), (PhotoGroup.Pick,"已排除"), (PhotoGroup.Place,"杭州"), (PhotoGroup.Camera,"Camera1"), (PhotoGroup.Lens,"Lens1") })
                {
                    strip.SetOptions(new(PhotoSort.Name, Group: group));
                    window.UpdateLayout();
                    Assert.Contains(strip.GetVisualDescendants().OfType<TextBlock>(), t =>
                        AutomationProperties.GetAutomationId(t) == "desktop-media-group" && AutomationProperties.GetName(t) == label);
                    Assert.Equal(3, Names().Length);
                }
            }
            string[] Names()
            {
                window.UpdateLayout();
                return strip.GetVisualDescendants().OfType<Button>().Where(b => AutomationProperties.GetAutomationId(b) == "desktop-media-open")
                    .Select(b => AutomationProperties.GetName(b)!).ToArray();
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void GroupHeadersAndTilesRemainVirtualizedAcrossScrollAndResize()
    {
        var strip = new DesktopMediaStrip();
        var window = new Window { Content = strip, Width = 580, Height = 400 }; window.Show();
        try
        {
            var rows = Enumerable.Range(0, 1800).Select(i => new DesktopAssetRow(i.ToString(), $"{i:0000}.jpg", false,
                Facts: new(Photo: new WMPhotoMetadata { Model = $"相机{i / 3:000}" }))).ToArray();
            strip.SetOptions(new(PhotoSort.Name, Group: PhotoGroup.Camera));
            strip.PresentGallery(rows, null, (_, _) => Task.FromResult<NativePreviewBitmapCache.Lease?>(null), _ => false, new HashSet<string>());
            foreach (var list in new[] { false, true })
            {
                strip.IsListView = list; window.Width = list ? 310 : 580;
                window.UpdateLayout();
                strip.Scroller.Offset = new Vector(0, strip.Scroller.Extent.Height); window.UpdateLayout();
                var shown = strip.GetVisualDescendants().OfType<Button>().Where(b => AutomationProperties.GetAutomationId(b) == "desktop-media-open").ToArray();
                Assert.InRange(shown.Length, 1, 55);
                Assert.Contains(shown, b => AutomationProperties.GetName(b) == "1799.jpg");
                var headers = strip.GetVisualDescendants().OfType<TextBlock>().Where(t => AutomationProperties.GetAutomationId(t) == "desktop-media-group").ToArray();
                Assert.InRange(headers.Length, 1, 8);
                Assert.Contains(headers, t => AutomationProperties.GetName(t) == "相机599");
            }
        }
        finally { window.Close(); }
    }

    [Fact]
    public void AnimationDurationComesFromFramesAndStaticImagesHaveNoDuration()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var webp = Path.Combine(root.FullName, "animated.webp");
            File.WriteAllBytes(webp, Convert.FromBase64String("UklGRoQAAABXRUJQVlA4WAoAAAACAAAACwAACQAAQU5JTQYAAAAAAAAAAABBTk1GKAAAAAAAAAAAAAsAAAkAALQAAAJWUDhMDwAAAC8LQAIABxD9j/4HIqL/AQBBTk1GKAAAAAAAAAAAAAsAAAkAAEABAABWUDhMDwAAAC8LQAIABxDR//4HIqL/AQA="));
            var metadata = GalleryMetadataIndex.ReadFile(webp);
            Assert.Equal(500, metadata.DurationMs);
            Assert.Equal(12, metadata.Photo.Width);
            var animatedPng = Path.Combine(root.FullName, "animated.png");
            File.WriteAllBytes(animatedPng, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAwAAAAKCAIAAAAPTiitAAAACGFjVEwAAAACAAAAAPONk3AAAAAaZmNUTAAAAAAAAAAMAAAACgAAAAAAAAAAAAkAMgAAqaj5+AAAABdJREFUeJxjZGD4z0AIMBFUMaqI6CAAAH2GARN6xDWQAAAAGmZjVEwAAAABAAAADAAAAAoAAAAAAAAAAAAIABkAADujk50AAAAbZmRBVAAAAAJ4nGP8z0AYMBGhhmFUEQNRQQAAf4QBEyAbPEAAAAAASUVORK5CYII="));
            Assert.Equal(500, GalleryMetadataIndex.ReadFile(animatedPng).DurationMs);
            var png = Path.Combine(root.FullName, "static.png");
            using var image = new SKBitmap(16, 20); using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(png, data.ToArray());
            Assert.Null(GalleryMetadataIndex.ReadFile(png).DurationMs);
        }
        finally { root.Delete(true); }
    }

    [AvaloniaFact]
    public void FileColumnsAlignWithHeadersAndSourceAndWatermarkStayNextToTheName()
    {
        var modified = new DateTime(2025, 2, 7, 14, 5, 0, DateTimeKind.Utc);
        var strip = new DesktopMediaStrip { ShowGalleryColumns = true, IsListView = true };
        var rows = Enumerable.Range(0, 90).Select(i => new DesktopAssetRow($"id-{i}", $"Lake-{i}.jpg", false,
            SourceFolder: "Camera", Imported: i == 1, Facts: new(Bytes: 2560, Modified: modified.Ticks))).ToArray();
        strip.PresentGallery(rows, null, (_, _) => Task.FromResult<NativePreviewBitmapCache.Lease?>(null), id => id is "id-0" or "id-1", new HashSet<string>());
        var window = new Window { Width = 960, Height = 400, Content = strip };
        window.Show();
        try
        {
            window.UpdateLayout();
            var fileList = (FastFileList)strip.Scroller.Content!;
            var row = RealizedRow(rows[0]);
            var caption = fileList.LayoutListCaption(row, rows[0], Bounds(row));
            Assert.Equal("文件夹", row.SourceText);
            Assert.True(row.HasWatermark);
            Assert.InRange(caption.Source.Left - caption.NameBounds.Right, 0, 16);
            Assert.InRange(caption.Watermark.Left - caption.Source.Right, 0, 18);
            var columns = fileList.FileMetadataBounds(Bounds(row));
            var widths = fileList.EffectiveColumns;
            foreach (var (header, left) in new[]
                     {
                         ("修改时间", columns.X), ("大小", columns.X + widths.Modified),
                         ("文件类型", columns.X + widths.Modified + widths.Size)
                     })
            {
                var heading = Label(strip, header);
                Assert.InRange(Math.Abs(left + 8 - X(heading)), 0, 1);
                Assert.True(caption.Watermark.Right < left + 8);
            }
            Assert.Equal(modified.ToLocalTime().ToString("yyyy/MM/dd HH:mm"), row.ModifiedText);
            Assert.Equal("2.5 KB", row.SizeText);
            Assert.Equal("JPG", row.TypeText);
            strip.ShowGalleryColumns = false;
            window.Width = 180;
            window.UpdateLayout();
            Assert.Equal(0, fileList.FileMetadataBounds(Bounds(row)).Width);
            caption = fileList.LayoutListCaption(row, rows[0], Bounds(row));
            Assert.True(caption.Source.Width > 0 && caption.Watermark.Width > 0);
            Assert.True(caption.Watermark.Right <= strip.Bounds.Width);
            Assert.True(caption.NameBounds.Width >= 45);
            var combined = RealizedRow(rows[1]);
            var narrow = fileList.LayoutListCaption(combined, rows[1], Bounds(combined));
            Assert.True(narrow.Source.Width > 0 && narrow.Watermark.Width > 0 && narrow.Watermark.Right <= Bounds(combined).Right);

            double X(Control c) => c.TranslatePoint(default, strip)!.Value.X;
            Rect Bounds(Control c) => new(c.TranslatePoint(default, strip)!.Value, c.Bounds.Size);
            FastFileList.Tile RealizedRow(DesktopAssetRow asset) =>
                strip.GetVisualDescendants().OfType<FastFileList.Tile>().Single(t => t.MediaId == asset.Id);
            static TextBlock Label(Control root, string text) => root.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == text);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DetailsFollowSelectionShareThumbnailAndRestoreOrganizationAfterRestart()
    {
        var root = Directory.CreateTempSubdirectory();
        PhotoWorkspaceWindow? window = null;
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root.FullName, "photos")).FullName;
            var a = Path.Combine(folder, "a.png"); var b = Path.Combine(folder, "b.jpg");
            using (var bmp = new SKBitmap(60, 40))
            {
                bmp.Erase(SKColors.Coral);
                using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(a, data.ToArray());
                using var jpeg = bmp.Encode(SKEncodedImageFormat.Jpeg, 92);
                File.WriteAllBytes(b, jpeg.ToArray());
                DesktopDesignerMouseCreationTests.EmbedRealCameraExif(b);
            }
            var catalog = new PhotoGalleryCatalog(Path.Combine(root.FullName, "Galleries"));
            await catalog.UpdateAsync(_ => [PhotoGallery.Create("旅行") with { Folders = [folder] }]);
            window = new PhotoWorkspaceWindow(workingRoot: root.FullName); window.Show();
            var select = Named<TabStrip>(window, "图库");
            await Until(() => select.Items.Count == 2); select.SelectedIndex = 0;
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var cache = (NativePreviewBitmapCache)typeof(PhotoWorkspaceWindow).GetField("galleryThumbnails", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            await Until(() => cache.DecodeCount == 2);
            Named<Button>(strip, "全选素材").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            strip.CreateMediaCommands!(b).OfType<MenuItem>().Single(i => Equals(i.Header, "详细信息")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var panel = window.GetVisualDescendants().OfType<PhotoDetailsPanel>().Single();
            await Until(() => InfoShows("b.jpg"));
            await Until(() => panel.GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null));
            var labels = panel.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Contains("SUMMILUX-M 1:1.4/35 ASPH.", labels);
            Assert.Contains("2026/11/29 20:15:00", labels);
            Assert.Contains(labels, text => text != null && text.Contains("1/500 s") && text.Contains("ISO 100"));
            Assert.True(Named<Button>(panel, "在地图中打开").IsEnabled);
            Named<NativeSelect>(panel, "预览方式").SelectedIndex = 1;
            Named<ToggleButton>(panel, "4 星").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Named<ToggleButton>(panel, "已选").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Named<TextBox>(panel, "标题").Text = "海边";
            Named<Button>(strip, "a.png").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => InfoShows("a.png"));
            Assert.False(Named<ToggleButton>(panel, "1 星").IsChecked);
            Named<Button>(strip, "更多功能").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            var morePanel = strip.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen);
            Named<NativeSelect>(morePanel.Child!, "分组依据").SelectedIndex = (int)PhotoGroup.Rating;
            var sort = Named<Button>(morePanel.Child!, "排序依据");
            sort.ContextMenu!.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "尺寸")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            morePanel.IsOpen = false;
            window.UpdateLayout();
            await Until(() => strip.GetVisualDescendants().OfType<TextBlock>().Any(t => AutomationProperties.GetName(t) == "4 星"));
            Assert.Equal(2, cache.DecodeCount);
            Named<Button>(strip, "紧凑网格").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Named<Button>(strip, "舒适").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Named<ToggleButton>(strip, "毛玻璃条").IsChecked = false;
            Named<Button>(strip, "缩略图显示设置").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            var settings = strip.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen);
            Assert.False(strip.Appearance.Compact);
            Named<Slider>(settings.Child!, "缩略图大小").Value = 183.75;
            Named<CheckBox>(settings.Child!, "文件名显示在图片下方").IsChecked = true;
            settings.IsOpen = false;
            window.Close(); await Until(() => !window.IsVisible);
            window = new PhotoWorkspaceWindow(workingRoot: root.FullName); window.Show();
            select = Named<TabStrip>(window, "图库"); await Until(() => select.Items.Count == 2);
            strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            await Until(() => strip.Options.Sort == PhotoSort.Dimensions && strip.Options.Group == PhotoGroup.Rating);
            panel = window.GetVisualDescendants().OfType<PhotoDetailsPanel>().Single();
            Assert.True(strip.OverviewActive);
            Assert.False(panel.IsEffectivelyVisible);
            Assert.Equal(new PhotoGridAppearance(183.75, false, true, PhotoGridDensity.Comfortable, false), strip.Appearance);
            Assert.Equal(PhotoSort.Dimensions, strip.Options.Sort); Assert.Equal(PhotoGroup.Rating, strip.Options.Group);
            select.SelectedIndex = 0;
            await Until(() => strip.GetVisualDescendants().OfType<Button>().Any(x => AutomationProperties.GetName(x) == "b.jpg"));
            Assert.True(panel.IsEffectivelyVisible);
            Named<Button>(strip, "b.jpg").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => InfoShows("b.jpg"));
            Assert.Equal(1, Named<NativeSelect>(panel, "预览方式").SelectedIndex);
            Assert.Equal("海边", Named<TextBox>(panel, "标题").Text);
            Assert.True(Named<ToggleButton>(panel, "4 星").IsChecked);
            Assert.False(Named<ToggleButton>(panel, "5 星").IsChecked);
            Assert.True(Named<ToggleButton>(panel, "已选").IsChecked);
            var homeButton = window.GetVisualDescendants().OfType<Button>()
                .Single(btn => AutomationProperties.GetAutomationId(btn) == "desktop-titlebar-nav-back");
            homeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => strip.OverviewActive);
            Assert.False(panel.IsEffectivelyVisible);
            bool InfoShows(string name) => panel.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == name && t.IsEffectivelyVisible);
        }
        finally
        {
            if (window is not null) { window.Close(); await Until(() => !window.IsVisible); }
            root.Delete(true);
        }
    }
    private static T Named<T>(Control view, string name) where T : Control => view.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetName(c) == name);
    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        while (!condition()) await Task.Delay(15, timeout.Token);
    }
}
