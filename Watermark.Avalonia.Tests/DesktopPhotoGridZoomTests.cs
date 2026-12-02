using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Threading;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopPhotoGridZoomTests
{
    [AvaloniaFact]
    public void CompactRowsFollowAspectRatioAndKeepNamesAndBadgesAttachedToTheirPhotos()
    {
        var strip = new DesktopMediaStrip();
        strip.SetAppearance(new(120));
        var rows = Enumerable.Range(0, 1500).Select(i => new DesktopAssetRow($"photo-{i}", $"photo-{i}.jpg", false,
            Facts: new(Photo: new WMPhotoMetadata { Width = i % 3 == 0 ? 240 : 120, Height = 120 }))).ToArray();
        strip.PresentGallery(rows, null, (_, _) => Task.FromResult<NativePreviewBitmapCache.Lease?>(null), _ => false, new HashSet<string>());
        var window = new Window { Width = 830, Height = 520, Content = strip };
        window.Show();
        try
        {
            window.UpdateLayout();
            var tiles = Tiles();
            Assert.InRange(tiles.Length, 4, 60);
            Assert.Equal(tiles[0].Bounds.Height, tiles[1].Bounds.Height);
            Assert.Equal(2, tiles[0].Bounds.Width / tiles[1].Bounds.Width, 1);
            var row = tiles.TakeWhile(t => t.Bounds.Y == tiles[0].Bounds.Y).ToArray();
            Assert.InRange(Math.Abs(row[^1].Bounds.Right - ((Control)strip.Scroller.Content!).Bounds.Width), 0, 1);
            var caption = Text(tiles[0], "desktop-photo-name");
            var type = Text(tiles[0], "desktop-photo-type");
            var thumb = tiles[0].GetVisualDescendants().OfType<Border>().Single(t => AutomationProperties.GetAutomationId(t) == "desktop-media-thumb");
            Assert.Equal("JPG", type.Text);
            Assert.Equal(rows[0].DisplayName, caption.Text);
            Assert.InRange(type.TranslatePoint(default, thumb)!.Value.Y, 0, 12);
            Assert.InRange(caption.TranslatePoint(default, thumb)!.Value.Y, thumb.Bounds.Height / 2, thumb.Bounds.Height);
            strip.SetAppearance(strip.Appearance with { NameOutside = true });
            window.UpdateLayout();
            Assert.True(caption.TranslatePoint(default, thumb)!.Value.Y >= thumb.Bounds.Height - 1);
            strip.Scroller.Offset = new Vector(0, strip.Scroller.Extent.Height);
            window.UpdateLayout();
            var last = Tiles()[^1];
            Assert.Equal(rows[^1].DisplayName, Text(last, "desktop-photo-name").Text);
            string? selected = null;
            strip.Selected += id => selected = id;
            last.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == rows[^1].DisplayName)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(rows[^1].Id, selected);
            Control[] Tiles() => strip.GetVisualDescendants().OfType<Control>().Where(t => AutomationProperties.GetAutomationId(t) == "desktop-media-tile").ToArray();
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void SliderDragPreviewsFractionalSizesAndCommitsOnceOnRelease()
    {
        var strip = new DesktopMediaStrip();
        strip.SetAppearance(new(120));
        var window = new Window { Width = 760, Height = 530, Content = strip };
        var changes = new List<PhotoGridAppearance>();
        strip.AppearanceChanged += changes.Add;
        window.Show();
        try
        {
            var button = strip.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "缩略图显示设置");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var popup = strip.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen);
            var slider = popup.Child!.GetVisualDescendants().OfType<Slider>().Single();
            var thumb = slider.GetVisualDescendants().OfType<Thumb>().Single();
            var start = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), window)!.Value;
            window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
            window.MouseMove(start + new Vector(23, 0), RawInputModifiers.LeftMouseButton); Pump();
            var halfway = strip.Appearance.Size;
            Assert.InRange(halfway, 121, 200);
            var samples = new List<double> { halfway };
            for (var dx = 38; dx <= 46; dx++)
            {
                window.MouseMove(start + new Vector(dx, 0), RawInputModifiers.LeftMouseButton);
                Pump();
                samples.Add(strip.Appearance.Size);
            }
            Assert.True(strip.Appearance.Size > halfway);
            Assert.Empty(changes);
            window.MouseUp(start + new Vector(46, 0), MouseButton.Left);
            Assert.Equal(strip.Appearance, Assert.Single(changes));
            Assert.Contains(samples, value => Math.Abs(value - Math.Round(value)) > .001);
            slider.Focus(); window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.False(popup.IsOpen);
            strip.IsListView = true;
            Assert.False(button.IsEffectivelyVisible);
            strip.IsListView = false;
            Assert.True(button.IsEffectivelyVisible);

            void Pump()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(180)]
    [InlineData(960)]
    public void StatusBarSliderCanBeDraggedDirectlyAtEitherWidth(int width)
    {
        var strip = new DesktopMediaStrip();
        strip.SetAppearance(new(120));
        var window = new Window { Width = width, Height = 420, Content = strip };
        var changes = new List<PhotoGridAppearance>();
        strip.AppearanceChanged += changes.Add;
        window.Show();
        try
        {
            window.UpdateLayout();
            var slider = strip.GetVisualDescendants().OfType<Slider>().Single(s => AutomationProperties.GetAutomationId(s) == "desktop-media-zoom");
            var thumb = slider.GetVisualDescendants().OfType<Thumb>().Single();
            var start = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), window)!.Value;
            window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
            window.MouseMove(start + new Vector(8.5, 0), RawInputModifiers.LeftMouseButton);
            Assert.True(strip.Appearance.Size > 120);
            Assert.Empty(changes);
            window.MouseUp(start + new Vector(8.5, 0), MouseButton.Left);
            Assert.Equal(strip.Appearance, Assert.Single(changes));
            Assert.Equal(strip.Appearance.Size, slider.Value);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void LargerCachedThumbnailsServeSmallerSizesAndDetailsWithoutAnotherDecode()
    {
        using var cache = new NativePreviewBitmapCache();
        using var original = new SKBitmap(1100, 700);
        using var bytes = original.Encode(SKEncodedImageFormat.Png, 80);
        using var first = cache.AcquirePhotoThumbnail("photo", bytes.AsStream, 160);
        using var larger = cache.AcquirePhotoThumbnail("photo", bytes.AsStream, 640);
        using var smaller = cache.AcquirePhotoThumbnail("photo", bytes.AsStream, 320);
        Assert.NotNull(first); Assert.NotNull(larger); Assert.NotNull(smaller);
        Assert.Equal(640, larger.Bitmap.PixelSize.Width);
        Assert.Same(larger.Bitmap, smaller.Bitmap);
        Assert.Equal(2, cache.DecodeCount);
    }

    private static TextBlock Text(Control tile, string id) => tile.GetVisualDescendants().OfType<TextBlock>()
        .Single(t => AutomationProperties.GetAutomationId(t) == id);
}
