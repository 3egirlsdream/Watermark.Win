using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopMediaStripOverflowTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void WindowsMediaScrollbarKeepsAFullThumbInsideTheResizeEdge(bool dragFromRight)
    {
        var view = new DesktopMediaStrip();
        if (!OperatingSystem.IsWindows()) view.Scroller.Classes.Add("desktop-media-scroll");
        var photos = Enumerable.Range(0, 200).Select(i => new DesktopAssetRow($"id-{i}", $"{i}.jpg", false)).ToArray();
        view.PresentGallery(photos, null, (_, _) => Task.FromResult<NativePreviewBitmapCache.Lease?>(null), _ => false, new HashSet<string>());
        var window = new Window { Width = 620, Height = 430, Content = view };
        window.Show();
        try
        {
            window.UpdateLayout();
            var bar = view.Scroller.GetVisualDescendants().OfType<ScrollBar>().Single(c => c.Name == "PART_VerticalScrollBar");
            var track = bar.GetVisualDescendants().OfType<Track>().Single();
            var thumb = track.Thumb!;
            Assert.False(view.Scroller.AllowAutoHide);
            Assert.Equal(bar.Bounds.Width, thumb.Bounds.Width);
            var right = bar.TranslatePoint(new Point(bar.Bounds.Width, 0), window)!.Value.X;
            Assert.Equal(2, window.ClientSize.Width - right);
            var page = track.TranslatePoint(new Point(track.Bounds.Width / 2, track.Bounds.Height * .75), window)!.Value;
            window.MouseDown(page, MouseButton.Left);
            window.MouseUp(page, MouseButton.Left);
            Assert.True(view.Scroller.Offset.Y > 0);

            view.Scroller.Offset = default;
            window.UpdateLayout();
            var x = dragFromRight ? thumb.Bounds.Width - 1 : 1;
            var start = thumb.TranslatePoint(new Point(x, thumb.Bounds.Height / 2), window)!.Value;
            var end = start + new Vector(0, 100);
            window.MouseMove(start);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end);
            window.MouseUp(end, MouseButton.Left);
            Assert.True(view.Scroller.Offset.Y > view.Scroller.Viewport.Height);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(180, 220)]
    [InlineData(204, 360)]
    [InlineData(180, 600)]
    [InlineData(204, 740)]
    public void VerticalOverflowKeepsTheLastPhotoReachable(int width, int height)
    {
        var media = Enumerable.Range(0, 49).Select(index => new WMWorkspaceMedia
        {
            Id = $"photo-{index}", DisplayName = $"测试照片-{index + 1:00}.png", OriginalReference = "demo.png",
            Artifact = new WMImageArtifact { Id = $"fixture-{index}", FilePath = "demo.png" }, IsSelected = index % 2 == 0
        }).ToArray();
        var selected = new List<string>();
        var toggled = new List<string>();
        var view = new DesktopMediaStrip();
        view.Selected += selected.Add;
        view.Toggled += toggled.Add;
        view.Present(media, media[0].Id, _ => null);
        var window = new Window { Width = width, Height = height, Content = view };
        window.Show();
        try
        {
            window.UpdateLayout();
            var tiles = RealizedTiles();
            Assert.True(tiles.Length >= 3);
            var fileList = Assert.IsAssignableFrom<Control>(view.Scroller.Content);
            const int tileSize = 90, gap = 8;
            var columns = Math.Max(1, (int)((fileList.Bounds.Width + gap) / (tileSize + gap)));
            var rowStride = Position(tiles[columns]).Y - Position(tiles[0]).Y;
            Assert.Equal(tileSize + gap, rowStride);
            if (columns > 1) Assert.True(Position(tiles[0]).X + tiles[0].Bounds.Width < Position(tiles[1]).X);
            Assert.InRange(tiles.Length, 3, columns * ((int)Math.Ceiling(view.Scroller.Viewport.Height / rowStride) + 5));
            var more = view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-media-more");
            var gridMode = view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-media-view-grid");
            var listMode = view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-media-view-list");
            var countLabel = view.GetVisualDescendants().OfType<TextBlock>().Single(t => AutomationProperties.GetAutomationId(t) == "desktop-media-count");
            Assert.True(countLabel.IsEffectivelyVisible);
            Assert.True(gridMode.IsEffectivelyVisible && listMode.IsEffectivelyVisible);
            Assert.True(more.IsEffectivelyVisible);
            Assert.Null(more.ContextMenu);
            Assert.InRange(Position(more).X + more.Bounds.Width, 0, width);
            Assert.True(Position(more).Y >= Position(view.Scroller).Y + view.Scroller.Bounds.Height);
            var filter = view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-media-filter");
            Assert.True(filter.IsEffectivelyVisible);
            Assert.InRange(Position(filter).X + filter.Bounds.Width, 1, width);
            Click(Center(filter));
            window.UpdateLayout();
            var filters = view.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen);
            Assert.Equal("筛选面板", AutomationProperties.GetName(filters.Child!));
            filters.IsOpen = false;
            window.UpdateLayout();
            Assert.False(view.GetVisualDescendants().OfType<Slider>().Single(c => AutomationProperties.GetAutomationId(c) == "desktop-media-zoom").IsEffectivelyVisible);
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "导入图片");

            Click(Center(more));
            window.UpdateLayout();
            var morePopup = view.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen);
            Assert.Equal("desktop-media-more-panel", AutomationProperties.GetAutomationId(morePopup.Child!));
            var panelSlider = morePopup.Child!.GetVisualDescendants().OfType<Slider>().Single(s => AutomationProperties.GetName(s) == "缩略图大小");
            Assert.True(panelSlider.IsEffectivelyVisible);
            var groupSelect = morePopup.Child!.GetVisualDescendants().OfType<NativeSelect>().Single(s => AutomationProperties.GetName(s) == "分组依据");
            Assert.Equal(Enum.GetValues<PhotoGroup>().Length, groupSelect.ItemCount);
            Assert.Contains(morePopup.Child!.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "导入图片" && b.IsEffectivelyVisible);
            Assert.Contains(morePopup.Child!.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "全选素材" && b.IsEffectivelyVisible);
            morePopup.IsOpen = false;
            window.UpdateLayout();
            for (var index = 0; index < tiles.Length; index++)
            {
                Assert.Equal(Position(tiles[index % columns]).X, Position(tiles[index]).X);
                Assert.Equal(Position(tiles[index / columns * columns]).Y, Position(tiles[index]).Y);
            }
            var bottom = view.Scroller.Extent.Height - view.Scroller.Viewport.Height;
            Assert.True(bottom > 0);
            var scrollDown = view.Scroller.GetVisualDescendants().OfType<RepeatButton>()
                .Single(button => button.IsEffectivelyVisible && button.Name == "PART_LineDownButton");
            Click(Center(scrollDown));
            var scrollBar = scrollDown.GetVisualAncestors().OfType<ScrollBar>().Single();
            Assert.Equal(Math.Min(scrollBar.SmallChange, bottom), view.Scroller.Offset.Y);
            view.Scroller.Offset = new Vector(0, bottom);
            window.UpdateLayout();
            var lastTile = RealizedTiles()[^1];
            var position = Position(lastTile);
            Assert.Equal(Position(RealizedTiles()[0]).X, position.X);
            var viewportTop = Position(fileList).Y;
            Assert.InRange(position.Y, viewportTop, viewportTop + view.Scroller.Viewport.Height);
            Assert.InRange(position.Y + lastTile.Bounds.Height, viewportTop, viewportTop + view.Scroller.Viewport.Height + 1);

            Click(Center(lastTile.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "desktop-media-open")));
            Click(Center(lastTile.GetVisualDescendants().OfType<CheckBox>().Single()));
            Assert.Equal([media[^1].Id], selected);
            Assert.Equal([media[^1].Id], toggled);
            view.Present(media, media[^1].Id, _ => null);
            window.UpdateLayout();
            Assert.Equal(bottom, view.Scroller.Offset.Y);
            Assert.Equal(position, Position(lastTile));
        }
        finally { window.Close(); }

        Point Position(Control control) => control.TranslatePoint(default, view)!.Value;
        Point Center(Control control) => Position(control) + new Vector(control.Bounds.Width / 2, control.Bounds.Height / 2);
        Control[] RealizedTiles() => view.GetVisualDescendants().OfType<Control>()
            .Where(item => AutomationProperties.GetAutomationId(item) == "desktop-media-tile").ToArray();

        void Click(Point point)
        {
            var target = view.TranslatePoint(point, window)!.Value;
            window.MouseDown(target, MouseButton.Left);
            window.MouseUp(target, MouseButton.Left);
        }
    }
}
