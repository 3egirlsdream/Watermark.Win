using System.Text.Json;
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
    [InlineData(274, 126)]
    [InlineData(368, 126)]
    [InlineData(369, 126)]
    [InlineData(371, 126)]
    [InlineData(372, 126)]
    [InlineData(414, 126)]
    [InlineData(580, 220)]
    [InlineData(369, 600)]
    public void OverflowUsesTheOriginalColumnsAndKeepsTheLastPhotoReachable(int width, int height)
    {
        using var stream = GetType().Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopMediaStripOverflowBrowserBaseline.json");
        using var baseline = JsonDocument.Parse(stream!);
        var sample = baseline.RootElement.GetProperty("cases").EnumerateArray().Single(item =>
            item.GetProperty("width").GetInt32() == width && item.GetProperty("height").GetInt32() == height);
        var media = Enumerable.Range(0, 12).Select(index => new WMWorkspaceMedia
        {
            Id = $"photo-{index}", DisplayName = $"测试照片-{index + 1:00}.png", OriginalReference = "demo.png",
            Artifact = new WMImageArtifact { Id = $"fixture-{index}", FilePath = "demo.png" }, IsSelected = index % 2 == 0
        }).ToArray();
        var selected = new List<string>();
        var toggled = new List<string>();
        var view = new DesktopMediaStrip();
        view.Selected += selected.Add;
        view.Toggled += toggled.Add;
        view.Present(media, media[0].Id, new HashSet<string>(), _ => null);
        var window = new Window { Width = width, Height = height, Content = view };
        window.Show();
        try
        {
            window.UpdateLayout();
            var tiles = view.GetVisualDescendants().OfType<Control>()
                .Where(item => AutomationProperties.GetAutomationId(item) == "desktop-media-tile").ToArray();
            var firstRow = Position(tiles[0]).Y;
            Assert.Equal(sample.GetProperty("columns").GetInt32(), tiles.Count(tile => Position(tile).Y == firstRow));
            Assert.Equal(sample.GetProperty("gutter").GetDouble(), view.Scroller.Bounds.Width - view.Scroller.Viewport.Width);
            var bottom = view.Scroller.Extent.Height - view.Scroller.Viewport.Height;
            Assert.Equal(sample.GetProperty("maximumOffset").GetDouble(), Math.Max(0, bottom));
            if (bottom > 0)
            {
                var scrollDown = view.Scroller.GetVisualDescendants().OfType<RepeatButton>()
                    .Single(button => button.IsEffectivelyVisible && button.Name == "PART_LineDownButton");
                var center = Position(scrollDown) + new Vector(scrollDown.Bounds.Width / 2, scrollDown.Bounds.Height / 2);
                Click(center);
                Assert.Equal(Math.Min(40, bottom), view.Scroller.Offset.Y);
            }
            view.Scroller.Offset = new Vector(0, Math.Max(0, bottom));
            window.UpdateLayout();
            var lastTile = tiles[^1];
            var position = Position(lastTile);
            var expected = sample.GetProperty("lastTile");
            Assert.Equal(new Rect(expected[0].GetDouble(), expected[1].GetDouble(), expected[2].GetDouble(), expected[3].GetDouble()),
                new Rect(position, lastTile.Bounds.Size));

            Click(position + new Vector(74, 42));
            Click(position + new Vector(18, 18));
            Assert.Equal([media[^1].Id], selected);
            Assert.Equal([media[^1].Id], toggled);
            view.Present(media, media[^1].Id, new HashSet<string>(), _ => null);
            window.UpdateLayout();
            Assert.Equal(Math.Max(0, bottom), view.Scroller.Offset.Y);
            Assert.Equal(position, Position(lastTile));
        }
        finally { window.Close(); }

        Point Position(Control control) => control.TranslatePoint(default, view)!.Value;

        void Click(Point point)
        {
            var target = view.TranslatePoint(point, window)!.Value;
            window.MouseDown(target, MouseButton.Left);
            window.MouseUp(target, MouseButton.Left);
        }
    }
}
