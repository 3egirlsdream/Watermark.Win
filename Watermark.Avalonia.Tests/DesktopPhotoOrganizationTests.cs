using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopPhotoOrganizationTests
{
    [Fact]
    public void LegacyNotesAndEmbeddedMetadataWorkWithCompoundFilters()
    {
        const string json = """{"Notes":{"old":{"Favorite":true,"Rating":4,"Pick":1,"Title":"日落"}},"TagLibrary":["孤立标签"]}""";
        var state = JsonSerializer.Deserialize(json, PhotoBrowserJson.Default.PhotoBrowserState)!.Normalize();
        Assert.Empty(state.TagLibrary);
        var note = state.Notes["old"];
        Assert.Empty(note.Tags);
        var tagged = note.SetTag("海边", true).SetTag("海边", true);
        Assert.Single(tagged.Tags);
        var row = new DesktopAssetRow("old", "DSC.jpg", false, Facts: new(Notes: tagged,
            Photo: new WMPhotoMetadata { Width = 600, Height = 400, Orientation = 6, Make = "SONY", Model = "ILCE-7M4" }));
        Assert.Equal("Sony", PhotoFilter.CameraBrand(row.Facts!.Photo));
        Assert.Equal("Nikon", PhotoFilter.CameraBrand(new WMPhotoMetadata { Make = "NIKON CORPORATION", Model = "NIKON Z 8" }));
        Assert.Equal("Leica", PhotoFilter.CameraBrand(new WMPhotoMetadata { Make = "Leica Camera AG", Model = "LEICA Q3" }));
        Assert.Equal("Apple", PhotoFilter.CameraBrand(new WMPhotoMetadata { Make = "", Model = "iPhone 16 Pro" }));
        var filter = new PhotoFilter("日落", true, 4, PhotoPick.Accepted, ["海边", "旅行"], ["jpg", "png"], ["Sony", "Leica"], PhotoShape.Portrait);
        Assert.Equal(filter, new PhotoFilter("日落", true, 4, PhotoPick.Accepted, ["旅行", "海边"], ["PNG", "JPG"], ["leica", "sony"], PhotoShape.Portrait));
        Assert.True(filter.Matches(row));
        Assert.False((filter with { Shape = PhotoShape.Landscape }).Matches(row));
        Assert.False((filter with { Rating = 0 }).Matches(row));
        Assert.False((filter with { Cameras = ["Canon", "Nikon"] }).Matches(row));
        Assert.False((filter with { FileTypes = ["PNG", "WEBP"] }).Matches(row));
        Assert.False((filter with { Tags = ["人像"] }).Matches(row));
        var bothTagged = state.WithNote("old", tagged).WithNote("other", new PhotoNotes().SetTag("海边", true));
        Assert.Equal(["海边"], bothTagged.TagLibrary);
        var oneLeft = bothTagged.WithNote("old", tagged.SetTag("海边", false));
        Assert.Equal(["海边"], oneLeft.TagLibrary);
        var removed = oneLeft.WithNote("other", new PhotoNotes());
        Assert.Empty(removed.TagLibrary);
        Assert.True(new PhotoFilter(Rating: 0, Pick: PhotoPick.None, Favorite: false).Matches(new("new", "new.jpg", false)));
    }

    [AvaloniaFact]
    public async Task GalleryMenuDetailsAndFilteredBatchActionsSharePersistentMarks()
    {
        var root = Directory.CreateTempSubdirectory("wm-organize-");
        PhotoWorkspaceWindow? window = null;
        try
        {
            var folder = root.CreateSubdirectory("photos").FullName;
            var paths = new[] { "a.png", "b.png", "c.png" }.Select(n => Path.Combine(folder, n)).ToArray();
            var otherPhoto = Path.Combine(root.FullName, "other.png");
            using (var bmp = new SKBitmap(20, 10))
            {
                bmp.Erase(SKColors.Teal);
                using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
                foreach (var path in paths.Append(otherPhoto)) File.WriteAllBytes(path, data.ToArray());
            }
            var catalog = new PhotoGalleryCatalog(Path.Combine(root.FullName, "Galleries"));
            await catalog.UpdateAsync(_ => [PhotoGallery.Create("整理") with { Folders = [folder] },
                PhotoGallery.Create("旅行") with { Files = [otherPhoto, paths[0]] }]);
            window = new PhotoWorkspaceWindow(workingRoot: root.FullName) { Width = 1680, Height = 850 };
            window.Show();
            var tabs = Named<TabStrip>(window, "图库");
            await Until(() => tabs.Items.Count == 3);
            tabs.SelectedIndex = 0;
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            await Until(() => strip.VisibleRows.Count == 3);

            Menu(paths[0], "标签", "添加标签…");
            var panel = window.GetVisualDescendants().OfType<PhotoDetailsPanel>().Single();
            await Until(() => panel.GetVisualDescendants().OfType<TextBox>()
                .Any(c => AutomationProperties.GetName(c) == "添加标签" && c.IsEffectivelyVisible));
            var input = Named<TextBox>(panel, "添加标签");
            input.Text = "  旅行  ";
            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal("", input.Text);
            Assert.True(Item(paths[0], "标签", "旅行").IsChecked);
            Assert.Equal("整理", tabs.SelectedItem?.ToString());
            var tag = Assert.Single(tabs.Items.OfType<GalleryTab>(), t => t.Kind == GalleryTabKind.Tag);
            Assert.Equal("旅行", tag.Name);
            window.UpdateLayout();
            var tagItem = Assert.IsType<TabStripItem>(tabs.ContainerFromItem(tag));
            var favoriteItem = Assert.IsType<TabStripItem>(tabs.ContainerFromItem(GalleryTab.Favorites));
            Assert.Equal("我的收藏", AutomationProperties.GetName(favoriteItem));
            Assert.Single(favoriteItem.GetVisualDescendants().OfType<PhosphorIcon>());
            Assert.Single(tagItem.GetVisualDescendants().OfType<PhosphorIcon>());
            Assert.True(favoriteItem.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "GroupDivider").IsVisible);
            Assert.False(tagItem.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "GroupDivider").IsVisible);
            Assert.Contains("photo-tag", tagItem.Classes);
            Assert.Contains("favorites", favoriteItem.Classes);
            Assert.Null(tagItem.ContextMenu);
            Assert.Null(favoriteItem.ContextMenu);
            ClickMark(paths[0], "收藏");
            ClickMark(paths[0], "5 星");
            ClickMark(paths[0], "已选");
            Assert.True(Named<ToggleButton>(panel, "收藏").IsChecked);
            Assert.True(Named<ToggleButton>(panel, "5 星").IsChecked);
            Assert.True(Named<ToggleButton>(panel, "已选").IsChecked);

            Menu(paths[1], "详细信息");
            await Until(() => panel.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "b.png"));
            Named<NativeSelect>(panel, "选择已有标签").SelectedItem = "旅行";
            Assert.True(Item(paths[1], "标签", "旅行").IsChecked);
            Menu(paths[1], "标签", "旅行");
            Assert.False(Item(paths[1], "标签", "旅行").IsChecked);
            Menu(paths[1], "标签", "旅行");

            Click(Named<Button>(strip, "全选素材"));
            var filters = OpenFilter();
            Click(Named<ToggleButton>(filters, "收藏：已收藏"));
            Click(Named<ToggleButton>(filters, "评分：5 星"));
            Click(Named<ToggleButton>(filters, "选片：已选"));
            Click(Named<ToggleButton>(filters, "标签：旅行"));
            Click(Named<ToggleButton>(filters, "图片类型：PNG"));
            Click(Caption(filters, "应用筛选"));
            await Until(() => strip.VisibleRows.Count == 1);
            Assert.Equal(paths[0], strip.VisibleRows.Single().Id);
            Click(Named<Button>(strip, "列表视图"));
            Assert.True(Named<Button>(strip, "筛选").IsEffectivelyVisible);
            Assert.Equal(paths[0], strip.VisibleRows.Single().Id);
            ClickMark(paths[0], "已排除");
            await Until(() => strip.VisibleRows.Count == 0);
            Assert.Contains(strip.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "没有符合条件的图片");
            filters = OpenFilter();
            Assert.True(Named<ToggleButton>(filters, "评分：5 星").IsChecked);
            Assert.True(Named<ToggleButton>(filters, "标签：旅行").IsChecked);
            Click(Caption(filters, "清除筛选"));
            Assert.Equal(3, strip.VisibleRows.Count);
            var rows = strip.VisibleRows.ToDictionary(r => r.Id, r => r.Facts?.Notes);
            Assert.Equal(PhotoPick.Rejected, rows[paths[0]]?.Pick);
            Assert.True(rows[paths[1]]?.HasTag("旅行"));
            Assert.Equal(PhotoPick.None, rows[paths[1]]?.Pick);
            Assert.Null(rows[paths[2]]?.Tags.FirstOrDefault());

            tabs.SelectedIndex = 1;
            await Until(() => strip.VisibleRows.Any(r => r.Id == otherPhoto));
            ClickMark(otherPhoto, "收藏");
            await Until(() => strip.VisibleRows.Any(r => r.Id == otherPhoto && r.Facts?.Notes?.Favorite == true));
            Menu(otherPhoto, "标签", "旅行");
            await Until(() => strip.VisibleRows.Any(r => r.Id == otherPhoto && r.Facts?.Notes?.HasTag("旅行") == true));
            tabs.SelectedItem = GalleryTab.Favorites;
            await Until(() => strip.VisibleRows.Count == 2 && strip.VisibleRows.All(r => r.Facts?.Notes?.Favorite == true));
            Assert.Equal(new[] { paths[0], otherPhoto }.Order(), strip.VisibleRows.Select(r => r.Id).Order());
            ClickMark(otherPhoto, "收藏");
            await Until(() => strip.VisibleRows.Count == 1);
            Assert.Equal(paths[0], strip.VisibleRows[0].Id);
            tabs.SelectedItem = tag;
            await Until(() => strip.VisibleRows.Count == 3 && strip.VisibleRows.All(r => r.Facts?.Notes?.HasTag("旅行") == true));
            Menu(otherPhoto, "标签", "旅行");
            await Until(() => strip.VisibleRows.Count == 2);
            Assert.Equal(tag, tabs.SelectedItem);
            Assert.True(File.Exists(otherPhoto));
            window.Close();
            await Until(() => !window.IsVisible);
            window = new PhotoWorkspaceWindow(workingRoot: root.FullName) { Width = 1680, Height = 850 };
            window.Show();
            tabs = Named<TabStrip>(window, "图库");
            await Until(() => tabs.Items.Count == 4);
            Assert.Contains(tag, tabs.Items.OfType<GalleryTab>());
            tabs.SelectedIndex = 0;
            strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            await Until(() => strip.VisibleRows.Count == 3);
            Assert.True(MarkToggle(paths[0], "5 星").IsChecked);
            Assert.True(MarkToggle(paths[0], "已排除").IsChecked);
            Assert.True(Item(paths[1], "标签", "旅行").IsChecked);

            tabs.SelectedItem = tag;
            await Until(() => strip.VisibleRows.Count == 2);
            Click(Named<Button>(strip, "全选素材"));
            Click(Named<Button>(strip, "移除选中素材"));
            await Until(() => !tabs.Items.OfType<GalleryTab>().Contains(tag));
            Assert.Null(tabs.SelectedItem);
            Assert.Equal(3, tabs.Items.Count);
            Assert.True(paths.All(File.Exists));
            tabs.SelectedItem = GalleryTab.Favorites;
            await Until(() => strip.VisibleRows.Count == 1);
            Assert.Equal(paths[0], strip.VisibleRows[0].Id);
            Assert.DoesNotContain(Item(paths[0], "标签").Items.OfType<MenuItem>(), m => Equals(m.Header, "旅行"));
            filters = OpenFilter();
            Assert.DoesNotContain(filters.GetVisualDescendants().OfType<ToggleButton>(), b => AutomationProperties.GetName(b) == "标签：旅行");
            Click(Named<Button>(filters, "关闭筛选面板"));
            Menu(paths[0], "详细信息");
            var reopenedDetails = window.GetVisualDescendants().OfType<PhotoDetailsPanel>().Single();
            await Until(() => reopenedDetails.GetVisualDescendants().OfType<NativeSelect>()
                .Any(c => AutomationProperties.GetName(c) == "选择已有标签" && c.IsEffectivelyVisible));
            Assert.DoesNotContain(Named<NativeSelect>(reopenedDetails, "选择已有标签").Items.Cast<object>(), item => Equals(item, "旅行"));

            MenuItem Item(string path, string heading, string? child = null)
            {
                var parent = strip.CreateMediaCommands!(path).OfType<MenuItem>().Single(m => Equals(m.Header, heading));
                return child is null ? parent : parent.Items.OfType<MenuItem>().Single(m => Equals(m.Header, child));
            }
            void Menu(string path, string heading, string? child = null) =>
                Item(path, heading, child).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            ToggleButton MarkToggle(string path, string name)
            {
                var bar = strip.CreateMediaCommands!(path).OfType<MenuItem>()
                    .Single(m => AutomationProperties.GetAutomationId(m) == "desktop-media-quick-marks");
                bar.ApplyTemplate();
                return bar.GetVisualDescendants().OfType<ToggleButton>().Single(b => AutomationProperties.GetName(b) == name);
            }
            void ClickMark(string path, string name) => Click(MarkToggle(path, name));
            Control OpenFilter()
            {
                Click(Named<Button>(strip, "筛选"));
                window.UpdateLayout();
                return strip.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen).Child!;
            }
        }
        finally
        {
            if (window is not null) { window.Close(); await Until(() => !window.IsVisible); }
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void RedesignedFilterAndOrganizationPanelsUpdateLiveStateAndMarks()
    {
        var strip = new DesktopMediaStrip();
        var details = new PhotoDetailsPanel { Width = 335 };
        var duskNote = new PhotoNotes(false, 2, PhotoPick.None, "", "") { Tags = ["人像"] };
        var lakeNote = new PhotoNotes(true, 4, PhotoPick.Accepted, "湖畔日落", "傍晚光线柔和，逆光拍摄。") { Tags = ["风景", "旅行"] };
        var nightNote = new PhotoNotes(false, 5, PhotoPick.Accepted, "", "") { Tags = ["建筑"] };
        var initialRows = new[]
        {
            new DesktopAssetRow("dusk", "Dusk.png", false, Facts: new(Notes: duskNote)),
            new DesktopAssetRow("lake", "Lake.jpg", true, Facts: new(Notes: lakeNote)),
            new DesktopAssetRow("night", "Night.webp", false, Facts: new(Notes: nightNote))
        };
        var enrichedRows = new[]
        {
            initialRows[0] with { Facts = initialRows[0].Facts! with { Photo = new WMPhotoMetadata { Width = 6000, Height = 4000, Make = "SONY", Model = "ILCE-7M4" } } },
            initialRows[1] with { Facts = initialRows[1].Facts! with { Photo = new WMPhotoMetadata { Width = 6000, Height = 4000, Make = "Leica Camera AG", Model = "Q3" } } },
            initialRows[2] with { Facts = initialRows[2].Facts! with { Photo = new WMPhotoMetadata { Width = 4000, Height = 6000, Make = "NIKON CORPORATION", Model = "Z 8" } } }
        };
        strip.AvailableTags = () => ["风景", "旅行", "人像", "建筑"];
        var enrichmentRequested = 0;
        strip.FilterPanelOpened += () => enrichmentRequested++;
        strip.PresentGallery(initialRows, "lake", (_, _) => Task.FromResult<NativePreviewBitmapCache.Lease?>(null), _ => false, new HashSet<string> { "lake" });
        strip.SetInfoVisible(true);

        var lakeFile = new GalleryFile("/photos/Lake.jpg", 2450000, DateTime.UtcNow.Ticks, null, false, DateTime.UtcNow.Ticks);
        var lakeMeta = GalleryPhotoMetadata.From(
            new WMPhotoMetadata { Width = 6000, Height = 4000, Make = "Leica Camera AG", Model = "Q3", LensModel = "Summilux 28 f/1.7" },
            new Dictionary<string, string>());
        details.SetKnownTags(["风景", "旅行", "人像", "建筑"]);
        details.Show(lakeFile, lakeMeta, lakeNote, "Lake.jpg");
        PhotoNotes? committed = null;
        details.NotesChanged += (_, next) => committed = next;

        var layout = new Grid { ColumnDefinitions = new("*,335"), Background = StudioTheme.WindowBackground };
        layout.Children.Add(strip);
        Grid.SetColumn(details, 1);
        layout.Children.Add(details);
        var window = new Window { Width = 1040, Height = 680, Content = layout };
        try
        {
            window.Show();
            window.UpdateLayout();

            // Verify tag add button works in the redesigned organize panel.
            var tagInput = Named<TextBox>(details, "添加标签");
            var addTag = Named<Button>(details, "确认添加标签");
            Assert.False(addTag.IsEnabled);
            tagInput.Text = "日落";
            Assert.True(addTag.IsEnabled);
            Click(addTag);
            Assert.Equal("", tagInput.Text);
            Assert.NotNull(committed);
            Assert.True(committed!.HasTag("日落"));

            // Open redesigned filter panel: triggers camera auto-detection and shows pending hint.
            Click(Named<Button>(strip, "筛选"));
            window.UpdateLayout();
            Assert.Equal(1, enrichmentRequested);
            var popup = strip.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen);
            var filters = popup.Child!;
            Assert.Contains(filters.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "正在识别图库相机…");

            // Simulate background metadata enrichment finishing while the popup stays open.
            strip.PresentGallery(enrichedRows, "lake", (_, _) => Task.FromResult<NativePreviewBitmapCache.Lease?>(null), _ => false, new HashSet<string> { "lake" });
            window.UpdateLayout();

            // Multi-select across Tags, FileTypes, and auto-detected Cameras.
            Click(Named<ToggleButton>(filters, "标签：风景"));
            Click(Named<ToggleButton>(filters, "标签：人像"));
            Click(Named<ToggleButton>(filters, "图片类型：JPG"));
            Click(Named<ToggleButton>(filters, "图片类型：PNG"));
            Click(Named<ToggleButton>(filters, "相机品牌：Leica"));
            Click(Named<ToggleButton>(filters, "相机品牌：Sony"));
            window.UpdateLayout();

            Assert.Contains(filters.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "3 项");
            Assert.Contains(filters.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "匹配 2 / 3");

            Click(Caption(filters, "应用筛选"));
            window.UpdateLayout();
            Assert.Equal(["dusk", "lake"], strip.VisibleRows.Select(r => r.Id).Order().ToArray());
            Assert.Contains(Named<Button>(strip, "筛选").GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "3");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void RedesignedAllExifPanelSupportsSearchCategoriesCopyAndProgressiveExpand()
    {
        var details = new PhotoDetailsPanel { Width = 335 };
        var copied = new List<string>();
        details.CopyRequested += copied.Add;

        var richExif = new Dictionary<string, string>
        {
            ["BitsPerSample"] = "8",
            ["ColorSpace"] = "sRGB",
            ["ColorType"] = "True Color",
            ["CompressionType"] = "Deflate",
            ["DetectedFileTypeLongName"] = "Portable Network Graphics",
            ["DetectedFileTypeName"] = "PNG",
            ["DetectedMIMEType"] = "image/png",
            ["ExifImageHeight"] = "1280 pixels",
            ["ExifImageWidth"] = "1920 pixels",
            ["Make"] = "Leica Camera AG",
            ["Model"] = "LEICA Q3",
            ["LensModel"] = "SUMMILUX 1:1.7/28 ASPH.",
            ["ExposureTime"] = "1/500 sec",
            ["FNumber"] = "f/2.0",
            ["ISO"] = "100",
            ["FocalLength"] = "28 mm",
            ["GPSLatitude"] = "30.274085",
            ["GPSLongitude"] = "120.155070"
        };
        for (var i = 1; i <= 12; i++)
            richExif[$"CustomTag{i:00}"] = $"ExtraValue-{i:00}";

        var file = new GalleryFile("/photos/sample.png", 1024000, DateTime.UtcNow.Ticks, null, false, DateTime.UtcNow.Ticks);
        var meta = GalleryPhotoMetadata.From(
            new WMPhotoMetadata { Width = 1920, Height = 1280, Make = "Leica Camera AG", Model = "LEICA Q3" },
            richExif);
        details.Show(file, meta, new PhotoNotes(), "sample.png");

        var window = new Window { Width = 360, Height = 780, Content = details };
        try
        {
            window.Show();
            window.UpdateLayout();

            // Collapsed header already shows tag count and copy-all action.
            Assert.Contains(details.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == $"{richExif.Count} 项");
            var copyAll = Named<Button>(details, "复制全部 EXIF");
            Assert.True(copyAll.IsEffectivelyVisible);
            Click(copyAll);
            Assert.Single(copied);
            Assert.Contains("DetectedFileTypeLongName: Portable Network Graphics", copied[0]);

            // Expand All EXIF section: no nested ScrollViewer inside the EXIF card.
            var exifToggle = Named<ToggleButton>(details, "全部 EXIF");
            exifToggle.IsChecked = true;
            window.UpdateLayout();
            Assert.Empty(details.GetVisualDescendants().OfType<DesktopPhotoExifTable>());
            var panelScroller = details.GetVisualDescendants().OfType<ScrollViewer>().First();
            var firstExifRow = details.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("exif-row"));
            Assert.Same(panelScroller, firstExifRow.GetVisualAncestors().OfType<ScrollViewer>().First());

            // Progressive disclosure caps initial rows at 24 and exposes expand footer.
            var expandBtn = Named<Button>(details, "展开全部 EXIF");
            Assert.True(expandBtn.IsEffectivelyVisible);
            Assert.Equal(24, details.GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("exif-row")));

            // Values stay cleanly inside the 335px details panel bounds without horizontal clipping.
            var pngLongName = Named<SelectableTextBlock>(details, "DetectedFileTypeLongName 数值");
            var origin = pngLongName.TranslatePoint(default, details)!.Value;
            Assert.True(origin.X >= 0 && origin.X + pngLongName.Bounds.Width <= details.Bounds.Width);

            // Expand remaining rows.
            Click(expandBtn);
            window.UpdateLayout();
            Assert.Equal(richExif.Count, details.GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("exif-row")));
            Assert.True(Named<Button>(details, "收起部分 EXIF").IsEffectivelyVisible);

            // Category filter pills narrow down to Location tags.
            Click(Named<ToggleButton>(details, "EXIF 分类：位置"));
            window.UpdateLayout();
            Assert.Equal(2, details.GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("exif-row")));
            Assert.Contains(details.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == $"匹配 2 / {richExif.Count} 项");

            // Reset restores all categories.
            Click(Named<Button>(details, "重置 EXIF 筛选"));
            window.UpdateLayout();
            Assert.Equal(24, details.GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("exif-row")));

            // Search supports Chinese alias matching ("色彩空间" -> ColorSpace) and single-row copy.
            var searchBox = Named<TextBox>(details, "搜索 EXIF 字段");
            searchBox.Text = "色彩空间";
            window.UpdateLayout();
            Assert.Single(details.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("exif-row"));
            Click(Named<Button>(details, "复制 ColorSpace"));
            Assert.Equal("sRGB", copied[^1]);

            // Unmatched search displays dedicated empty state with reset action.
            searchBox.Text = "NoSuchExifFieldXYZ";
            window.UpdateLayout();
            Assert.Contains(details.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "未找到匹配的 EXIF 字段");
            Click(Named<Button>(details, "清除 EXIF 筛选"));
            window.UpdateLayout();
            Assert.Equal("", searchBox.Text);

            // Escape key clears active search query.
            searchBox.Text = "image/png";
            window.UpdateLayout();
            Assert.Single(details.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("exif-row"));
            searchBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            window.UpdateLayout();
            Assert.Equal("", searchBox.Text);

            // Photo with no EXIF shows empty state and hides search bar & copy-all action.
            var emptyMeta = GalleryPhotoMetadata.From(new WMPhotoMetadata { Width = 100, Height = 100 }, new Dictionary<string, string>());
            details.Show(file, emptyMeta, new PhotoNotes(), "empty.png");
            window.UpdateLayout();
            Assert.Contains(details.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "暂无可用的 EXIF 信息");
            Assert.False(searchBox.IsEffectivelyVisible);
            Assert.False(copyAll.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task RatingAndColorLabelSyncBidirectionallyWithXmpForLightroomAndCaptureOne()
    {
        var root = Directory.CreateTempSubdirectory("wm-xmp-sync-");
        PhotoWorkspaceWindow? window = null;
        try
        {
            var folder = root.CreateSubdirectory("photos").FullName;
            var jpgPath = Path.Combine(folder, "imported.jpg");
            var sidecarPhotoPath = Path.Combine(folder, "from-lr.jpg");

            using (var bmp = new SKBitmap(24, 16))
            {
                bmp.Erase(SKColors.SteelBlue);
                using var data = bmp.Encode(SKEncodedImageFormat.Jpeg, 92);
                File.WriteAllBytes(jpgPath, data.ToArray());
                File.WriteAllBytes(sidecarPhotoPath, data.ToArray());
            }

            // Simulate a photo pre-tagged by Lightroom / Capture One via standard XMP sidecar.
            File.WriteAllText(WMXmpMetadata.GetPrimarySidecarPath(sidecarPhotoPath), """
                <?xpacket begin="﻿" id="W5M0MpCehiHzreSzNTczkc9d"?>
                <x:xmpmeta xmlns:x="adobe:ns:meta/">
                 <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                  <rdf:Description rdf:about=""
                    xmlns:xmp="http://ns.adobe.com/xap/1.0/"
                    xmlns:crs="http://ns.adobe.com/camera-raw-settings/1.0/"
                    xmp:Rating="4"
                    xmp:Label="Green"
                    crs:Exposure2012="+0.35"/>
                 </rdf:RDF>
                </x:xmpmeta>
                <?xpacket end="w"?>
                """);

            // Verify GalleryMetadataIndex picks up external XMP and reacts to subsequent sidecar updates.
            var metaIndex = new GalleryMetadataIndex();
            var sidecarInfo = new FileInfo(sidecarPhotoPath);
            var sidecarFile = new GalleryFile(sidecarPhotoPath, sidecarInfo.Length, sidecarInfo.LastWriteTimeUtc.Ticks, folder, false, sidecarInfo.CreationTimeUtc.Ticks);
            var initialMeta = metaIndex.Read(sidecarFile, default);
            Assert.Equal(4, initialMeta.EmbeddedNotes.Rating);
            Assert.Equal(WMPhotoColorLabel.Green, initialMeta.EmbeddedNotes.ColorLabel);

            var catalog = new PhotoGalleryCatalog(Path.Combine(root.FullName, "Galleries"));
            await catalog.UpdateAsync(_ => [PhotoGallery.Create("XMP 互通") with { Folders = [folder] }]);

            window = new PhotoWorkspaceWindow(workingRoot: root.FullName) { Width = 1480, Height = 820 };
            window.Show();
            var tabs = Named<TabStrip>(window, "图库");
            await Until(() => tabs.Items.Count == 2);
            tabs.SelectedIndex = 0;
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            await Until(() => strip.VisibleRows.Count == 2 && strip.CreateMediaCommands!(sidecarPhotoPath).Count > 0);

            // Inspect from-lr.jpg: details panel displays external XMP rating (4 stars) and color label (Green).
            MenuItem Item(string path, string heading) =>
                strip.CreateMediaCommands!(path).OfType<MenuItem>().Single(m => Equals(m.Header, heading));
            Item(sidecarPhotoPath, "详细信息").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var panel = window.GetVisualDescendants().OfType<PhotoDetailsPanel>().Single();
            await Until(() => panel.GetVisualDescendants().OfType<ToggleButton>().Any(b => AutomationProperties.GetName(b) == "4 星" && b.IsChecked == true)
                && panel.GetVisualDescendants().OfType<ToggleButton>().Any(b => AutomationProperties.GetName(b) == "颜色：绿色" && b.IsChecked == true));

            // Set imported.jpg to 5 stars + Red via quick marks menu.
            var quickMarksBar = strip.CreateMediaCommands!(jpgPath).OfType<MenuItem>()
                .Single(m => AutomationProperties.GetAutomationId(m) == "desktop-media-quick-marks");
            quickMarksBar.ApplyTemplate();
            ToggleButton MarkToggle(string name) =>
                quickMarksBar.GetVisualDescendants().OfType<ToggleButton>().Single(b => AutomationProperties.GetName(b) == name);
            Click(MarkToggle("5 星"));
            Click(MarkToggle("颜色：红色"));

            // Filter by Red color label: matches only imported.jpg with both 5 stars and Red label applied.
            Click(Named<Button>(strip, "筛选"));
            window.UpdateLayout();
            var filterPanel = strip.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen).Child!;
            Click(Named<ToggleButton>(filterPanel, "颜色：红色"));
            Click(Caption(filterPanel, "应用筛选"));
            await Until(() => strip.VisibleRows.Count == 1
                && strip.VisibleRows[0].Facts?.Notes is { Rating: 5, ColorLabel: WMPhotoColorLabel.Red });
            Assert.Equal(jpgPath, strip.VisibleRows.Single().Id);

            // Close window -> flushes background XMP sync queue to disk.
            window.Close();
            await Until(() => !window.IsVisible);
            window = null;

            // Verify embedded XMP in imported.jpg is readable by standard XMP readers.
            var writtenJpg = WMXmpMetadata.ReadEmbedded(jpgPath);
            Assert.Equal(5, writtenJpg.Rating);
            Assert.Equal(WMPhotoColorLabel.Red, writtenJpg.ColorLabel);
            Assert.Equal("Red", writtenJpg.RawLabel);
            var readerJpg = new WMMetadataExtractorReader().Read(jpgPath).Metadata;
            Assert.Equal(5, readerJpg.Rating);
            Assert.Equal(WMPhotoColorLabel.Red, readerJpg.ColorLabel);

            // Simulate external Lightroom edit to from-lr.xmp (change to 2 stars + Blue) and verify lightweight refresh.
            File.WriteAllText(WMXmpMetadata.GetPrimarySidecarPath(sidecarPhotoPath), WMXmpMetadata.UpdateXmpXml(
                File.ReadAllText(WMXmpMetadata.GetPrimarySidecarPath(sidecarPhotoPath)),
                2,
                WMPhotoColorLabel.Blue));
            File.SetLastWriteTimeUtc(WMXmpMetadata.GetPrimarySidecarPath(sidecarPhotoPath), DateTime.UtcNow.AddSeconds(5));

            var refreshedMeta = metaIndex.Read(sidecarFile, default);
            Assert.Equal(2, refreshedMeta.EmbeddedNotes.Rating);
            Assert.Equal(WMPhotoColorLabel.Blue, refreshedMeta.EmbeddedNotes.ColorLabel);
            Assert.Contains("crs:Exposure2012=\"+0.35\"", File.ReadAllText(WMXmpMetadata.GetPrimarySidecarPath(sidecarPhotoPath)));
        }
        finally
        {
            if (window is not null) { window.Close(); await Until(() => !window.IsVisible); }
            root.Delete(true);
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static Button Caption(Control parent, string text) => parent.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, text));
    private static T Named<T>(Control parent, string name) where T : Control =>
        parent.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetName(c) == name);
    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        while (!condition()) await Task.Delay(15, timeout.Token);
    }
}
