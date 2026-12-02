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
            var more = view.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "更多素材操作");
            var slider = view.GetVisualDescendants().OfType<Slider>().Single(c => AutomationProperties.GetAutomationId(c) == "desktop-media-zoom");
            Assert.InRange(Position(more).X + more.Bounds.Width, 0, width);
            Assert.InRange(Position(slider).X + slider.Bounds.Width, 0, width);
            Assert.True(slider.Bounds.Width >= 52);
            Assert.True(Position(slider).Y >= Position(view.Scroller).Y + view.Scroller.Bounds.Height);
            Click(Center(more));
            Assert.True(more.ContextMenu!.IsOpen);
            var groupMenu = more.ContextMenu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "分组依据"));
            Assert.Equal(Enum.GetValues<PhotoGroup>().Length, groupMenu.ItemCount);
            more.ContextMenu.Close();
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
