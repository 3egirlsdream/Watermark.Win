using System.Text.Json;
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
        const string json = """{"Notes":{"old":{"Favorite":true,"Rating":4,"Pick":1,"Title":"日落"}}}""";
        var state = JsonSerializer.Deserialize(json, PhotoBrowserJson.Default.PhotoBrowserState)!.Normalize();
        var note = state.Notes["old"];
        Assert.Empty(note.Tags);
        var tagged = note.SetTag("海边", true).SetTag("海边", true);
        Assert.Single(tagged.Tags);
        var row = new DesktopAssetRow("old", "DSC.jpg", false, Facts: new(Notes: tagged,
            Photo: new WMPhotoMetadata { Width = 600, Height = 400, Orientation = 6, Make = "Sony", Model = "A7" }));
        var filter = new PhotoFilter("日落", true, 4, PhotoPick.Accepted, "海边", "jpg", "sony", PhotoShape.Portrait);
        Assert.True(filter.Matches(row));
        Assert.False((filter with { Shape = PhotoShape.Landscape }).Matches(row));
        Assert.False((filter with { Rating = 0 }).Matches(row));
        var removed = state.WithNote("old", tagged).WithNote("old", tagged.SetTag("海边", false));
        Assert.Equal(["海边"], removed.TagLibrary);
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
            Assert.True(tagItem.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Path>().Single(p => p.Name == "TagPoint").IsVisible);
            Assert.False(favoriteItem.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Path>().Single(p => p.Name == "TagPoint").IsVisible);
            Assert.Null(tagItem.ContextMenu);
            Assert.Null(favoriteItem.ContextMenu);
            Menu(paths[0], "收藏");
            Menu(paths[0], "评分", "5 星");
            Menu(paths[0], "选片", "已选");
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
            Named<NativeSelect>(filters, "收藏").SelectedIndex = 1;
            Named<NativeSelect>(filters, "评分").SelectedIndex = 6;
            Named<NativeSelect>(filters, "选片").SelectedItem = "已选";
            Named<NativeSelect>(filters, "标签").SelectedItem = "旅行";
            Named<NativeSelect>(filters, "文件格式").SelectedItem = "PNG";
            Click(Caption(filters, "应用筛选"));
            await Until(() => strip.VisibleRows.Count == 1);
            Assert.Equal(paths[0], strip.VisibleRows.Single().Id);
            Click(Named<Button>(strip, "列表视图"));
            Assert.True(Named<Button>(strip, "筛选").IsEffectivelyVisible);
            Assert.Equal(paths[0], strip.VisibleRows.Single().Id);
            Menu(paths[0], "选片", "已排除");
            await Until(() => strip.VisibleRows.Count == 0);
            Assert.Contains(strip.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "没有符合条件的图片");
            filters = OpenFilter();
            Assert.Equal("5 星", Named<NativeSelect>(filters, "评分").SelectedItem);
            Click(Caption(filters, "清除筛选"));
            Assert.Equal(3, strip.VisibleRows.Count);
            var rows = strip.VisibleRows.ToDictionary(r => r.Id, r => r.Facts?.Notes);
            Assert.Equal(PhotoPick.Rejected, rows[paths[0]]?.Pick);
            Assert.True(rows[paths[1]]?.HasTag("旅行"));
            Assert.Equal(PhotoPick.None, rows[paths[1]]?.Pick);
            Assert.Null(rows[paths[2]]?.Tags.FirstOrDefault());

            tabs.SelectedIndex = 1;
            await Until(() => strip.VisibleRows.Any(r => r.Id == otherPhoto));
            Menu(otherPhoto, "收藏");
            await Until(() => strip.VisibleRows.Any(r => r.Id == otherPhoto && r.Facts?.Notes?.Favorite == true));
            Menu(otherPhoto, "标签", "旅行");
            await Until(() => strip.VisibleRows.Any(r => r.Id == otherPhoto && r.Facts?.Notes?.HasTag("旅行") == true));
            tabs.SelectedItem = GalleryTab.Favorites;
            await Until(() => strip.VisibleRows.Count == 2 && strip.VisibleRows.All(r => r.Facts?.Notes?.Favorite == true));
            Assert.Equal(new[] { paths[0], otherPhoto }.Order(), strip.VisibleRows.Select(r => r.Id).Order());
            Menu(otherPhoto, "取消收藏");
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
            Assert.True(Item(paths[0], "评分", "5 星").IsChecked);
            Assert.True(Item(paths[0], "选片", "已排除").IsChecked);
            Assert.True(Item(paths[1], "标签", "旅行").IsChecked);

            tabs.SelectedItem = tag;
            await Until(() => strip.VisibleRows.Count == 2);
            Click(Named<Button>(strip, "全选素材"));
            Click(Named<Button>(strip, "移除选中素材"));
            await Until(() => strip.VisibleRows.Count == 0);
            Assert.Equal(tag, tabs.SelectedItem);
            Assert.True(paths.All(File.Exists));
            tabs.SelectedItem = GalleryTab.Favorites;
            await Until(() => strip.VisibleRows.Count == 1);
            Assert.Equal(paths[0], strip.VisibleRows[0].Id);

            MenuItem Item(string path, string heading, string? child = null)
            {
                var parent = strip.CreateMediaCommands!(path).OfType<MenuItem>().Single(m => Equals(m.Header, heading));
                return child is null ? parent : parent.Items.OfType<MenuItem>().Single(m => Equals(m.Header, child));
            }
            void Menu(string path, string heading, string? child = null) =>
                Item(path, heading, child).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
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
