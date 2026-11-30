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
    [InlineData(210, 220)]
    [InlineData(236, 360)]
    [InlineData(210, 600)]
    [InlineData(236, 740)]
    public void VerticalOverflowKeepsTheLastPhotoReachable(int width, int height)
    {
        var media = Enumerable.Range(0, 48).Select(index => new WMWorkspaceMedia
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
            var tiles = RealizedRows();
            Assert.InRange(tiles.Length, 1, (int)Math.Ceiling(view.Scroller.Viewport.Height / 30) + 5);
            Assert.All(tiles, tile => Assert.Equal(30, tile.Bounds.Height));
            Assert.All(tiles, tile => Assert.Equal(Position(tiles[0]).X, Position(tile).X));
            Assert.True(tiles.Zip(tiles.Skip(1)).All(pair => Position(pair.First).Y < Position(pair.Second).Y));
            var bottom = view.Scroller.Extent.Height - view.Scroller.Viewport.Height;
            Assert.True(bottom > 0);
            var scrollDown = view.Scroller.GetVisualDescendants().OfType<RepeatButton>()
                .Single(button => button.IsEffectivelyVisible && button.Name == "PART_LineDownButton");
            Click(Center(scrollDown));
            var scrollBar = scrollDown.GetVisualAncestors().OfType<ScrollBar>().Single();
            Assert.Equal(Math.Min(scrollBar.SmallChange, bottom), view.Scroller.Offset.Y);
            view.Scroller.Offset = new Vector(0, bottom);
            window.UpdateLayout();
            var lastTile = RealizedRows()[^1];
            var position = Position(lastTile);
            var viewportTop = Position(view.Scroller).Y;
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
        Control[] RealizedRows() => view.GetVisualDescendants().OfType<Control>()
            .Where(item => AutomationProperties.GetAutomationId(item) == "desktop-media-tile").ToArray();

        void Click(Point point)
        {
            var target = view.TranslatePoint(point, window)!.Value;
            window.MouseDown(target, MouseButton.Left);
            window.MouseUp(target, MouseButton.Left);
        }
    }
}
