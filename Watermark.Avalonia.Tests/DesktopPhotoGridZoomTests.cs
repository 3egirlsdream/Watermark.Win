using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using System.Text.Json;
using Watermark.Avalonia.Galleries;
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
    public void StatusBarSliderCanBeDraggedInExpandedBarAndCollapsedFeaturePanel(int width)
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
            Slider slider;
            if (width < 540)
            {
                var more = strip.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-media-more");
                more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                var popup = strip.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen);
                slider = popup.Child!.GetVisualDescendants().OfType<Slider>().Single(s => AutomationProperties.GetName(s) == "缩略图大小");
            }
            else
            {
                slider = strip.GetVisualDescendants().OfType<Slider>().Single(s => AutomationProperties.GetAutomationId(s) == "desktop-media-zoom");
            }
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

    [Fact]
    public void ExistingAppearanceSettingsKeepTheirLayoutSizeAndFilenamePosition()
    {
        var old = JsonSerializer.Deserialize("""{"Grid":{"Size":108.5,"Compact":false,"NameOutside":true}}""",
            PhotoBrowserJson.Default.PhotoBrowserState)!.Normalize();
        Assert.Equal(new PhotoGridAppearance(108.5, false, true, PhotoGridDensity.UltraCompact, true), old.Grid);
    }

    [AvaloniaFact]
    public void FooterChoicesReflowAtSidebarWidthsAndRetainTheSelectedDensityAndLayout()
    {
        var strip = new DesktopMediaStrip { HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Left, Width = 920 };
        strip.SetAppearance(new(80));
        var window = new Window { Width = 1100, Height = 460, Content = strip };
        var rows = Enumerable.Range(0, 40).Select(i => new DesktopAssetRow(i.ToString(), $"Image {i}", false,
            Facts: new(Photo: new WMPhotoMetadata { Width = i % 2 == 0 ? 160 : 80, Height = 80 }))).ToArray();
        strip.PresentGallery(rows, null, (_, _) => Task.FromResult<NativePreviewBitmapCache.Lease?>(null), _ => false, new HashSet<string>());
        window.Show();
        try
        {
            window.UpdateLayout();
            var bar = strip.GetVisualDescendants().OfType<Border>().Single(c => AutomationProperties.GetAutomationId(c) == "desktop-media-status");
            var regular = ButtonNamed(bar, "紧凑网格");
            var waterfall = ButtonNamed(bar, "等高瀑布流");
            Assert.True(Tile(0).Bounds.Width > Tile(1).Bounds.Width * 1.8);
            Click(regular);
            Assert.Equal(Tile(0).Bounds.Size, Tile(1).Bounds.Size);
            Assert.Equal(Tile(0).Bounds.Width, Tile(0).Bounds.Height);
            var gap = Gap();
            Click(ButtonNamed(bar, "紧凑"));
            Assert.True(Gap() > gap);
            gap = Gap();
            Click(ButtonNamed(bar, "舒适"));
            Assert.True(Gap() > gap);
            Click(ButtonNamed(bar, "放大缩略图"));
            Assert.Equal(96, strip.Appearance.Size);
            Click(ButtonNamed(bar, "缩小缩略图"));
            Assert.Equal(80, strip.Appearance.Size);

            strip.Width = 780;
            window.UpdateLayout();
            var expandedSlider = bar.GetVisualDescendants().OfType<Slider>().Single(c => AutomationProperties.GetAutomationId(c) == "desktop-media-zoom");
            var expandedPicker = ButtonNamed(bar, "缩略图显示设置");
            Assert.True(expandedSlider.IsEffectivelyVisible && expandedSlider.Bounds.Width >= 52);
            Assert.InRange(expandedPicker.TranslatePoint(new Point(expandedPicker.Bounds.Width, 0), strip)!.Value.X, 1, 780);

            foreach (var width in new[] { 520, 260, 180 })
            {
                strip.Width = width;
                window.UpdateLayout();
                var more = bar.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-media-more");
                var visibleButtons = bar.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToArray();
                Assert.Equal(new[] { "筛选", "网格视图", "列表视图", "更多功能" }, visibleButtons.Select(AutomationProperties.GetName));
                Assert.InRange(more.TranslatePoint(new Point(more.Bounds.Width, 0), strip)!.Value.X, 1, width);
            }
            Click(bar.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-media-more"));
            var popup = bar.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen);
            Assert.Equal("desktop-media-more-panel", AutomationProperties.GetAutomationId(popup.Child!));
            Assert.Same(waterfall, ButtonNamed(popup.Child!, "等高瀑布流"));
            Assert.Contains("active", ButtonNamed(popup.Child!, "舒适").Classes);
            Assert.Contains(popup.Child!.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "导入图片" && b.IsEffectivelyVisible);
            Assert.Contains(popup.Child!.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "展开详情面板" && b.IsEffectivelyVisible);
            Click(waterfall);
            Assert.True(strip.Appearance.Compact);
            strip.Width = 920;
            window.UpdateLayout();
            Assert.False(popup.IsOpen);
            Assert.Contains("active", ButtonNamed(bar, "等高瀑布流").Classes);
            Assert.Contains("active", ButtonNamed(bar, "舒适").Classes);

            Control Tile(int i) => strip.GetVisualDescendants().OfType<Control>()
                .Where(c => AutomationProperties.GetAutomationId(c) == "desktop-media-tile").ElementAt(i);
            double Gap() => Tile(1).Bounds.Left - Tile(0).Bounds.Right;
            void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout(); }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void FrostedBandUsesTheVisibleThumbnailAndTogglingItDoesNotReloadOrDecode()
    {
        using var cache = new NativePreviewBitmapCache();
        using var bitmap = new SKBitmap(80, 80);
        // A high-frequency pattern makes it possible to distinguish blur from a plain translucent fill.
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = SKColors.White })
        {
            canvas.Clear(SKColors.Black);
            for (int x = 0; x < 80; x += 4) canvas.DrawRect(x, 0, 2, 80, paint);
        }
        using var bytes = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var strip = new DesktopMediaStrip();
        strip.SetAppearance(new(80, false, GlassCaption: false));
        var loads = 0;
        strip.PresentGallery([new("photo", "A", false, "photo")], null, (_, _) =>
        {
            loads++;
            return Task.FromResult(cache.AcquirePhotoThumbnail("photo", bytes.AsStream, strip.ThumbnailPixels));
        }, _ => false, new HashSet<string>());
        var window = new Window { Width = 960, Height = 400, Content = strip };
        window.Show();
        try
        {
            window.UpdateLayout();
            var tile = strip.GetVisualDescendants().OfType<Control>().Single(c => AutomationProperties.GetAutomationId(c) == "desktop-media-tile");
            var glass = strip.GetVisualDescendants().OfType<ToggleButton>().Single(c => AutomationProperties.GetName(c) == "毛玻璃条");
            using var before = Capture();
            glass.IsChecked = true;
            window.UpdateLayout();
            using var after = Capture();
            Assert.Equal(Contrast(before, 36), Contrast(after, 36));
            Assert.True(Contrast(after, 66) < Contrast(before, 66) / 2,
                $"Filename strip contrast {Contrast(before, 66)} → {Contrast(after, 66)}");
            Assert.Equal(1, loads);
            Assert.Equal(1, cache.DecodeCount);

            SKBitmap Capture()
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                using var target = window.CaptureRenderedFrame()!;
                using var stream = new MemoryStream();
                target.Save(stream);
                return SKBitmap.Decode(stream.ToArray());
            }
            int Contrast(SKBitmap pixels, int y)
            {
                var origin = tile.TranslatePoint(default, window)!.Value;
                var values = Enumerable.Range(25, 45).Select(x => (int)pixels.GetPixel((int)origin.X + x, (int)origin.Y + y).Red).ToArray();
                return values.Max() - values.Min();
            }
        }
        finally { window.Close(); strip.ClearThumbnails(); }
    }

    [AvaloniaFact]
    public void CollapsedStatusBarKeepsFilterAndViewModesAccessibleAlongsideTheFeaturePanel()
    {
        var strip = new DesktopMediaStrip();
        strip.SetAppearance(new(110));
        var rows = new[]
        {
            new DesktopAssetRow("a", "a.jpg", false),
            new DesktopAssetRow("b", "b.jpg", false)
        };
        strip.PresentGallery(rows, null, (_, _) => Task.FromResult<NativePreviewBitmapCache.Lease?>(null), _ => false, new HashSet<string>());
        var imports = 0;
        var infos = 0;
        var selectAlls = 0;
        PhotoListOptions? changedOptions = null;
        strip.ImportRequested += () => imports++;
        strip.InfoRequested += () => infos++;
        strip.SelectAllRequested += () => selectAlls++;
        strip.OptionsChanged += o => changedOptions = o;

        var window = new Window { Width = 260, Height = 460, Content = strip };
        window.Show();
        try
        {
            window.UpdateLayout();
            var bar = strip.GetVisualDescendants().OfType<Border>().Single(c => AutomationProperties.GetAutomationId(c) == "desktop-media-status");
            var more = bar.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-media-more");
            Assert.Null(more.ContextMenu);

            foreach (var listView in new[] { false, true })
            {
                strip.IsListView = listView;
                window.UpdateLayout();
                var visibleButtons = bar.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToArray();
                Assert.Equal(new[] { "筛选", "网格视图", "列表视图", "更多功能" }, visibleButtons.Select(AutomationProperties.GetName));
                Assert.True(bar.GetVisualDescendants().OfType<TextBlock>().Single(t => AutomationProperties.GetAutomationId(t) == "desktop-media-count").IsEffectivelyVisible);

                more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                var popup = bar.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen);
                Assert.Equal("desktop-media-more-panel", AutomationProperties.GetAutomationId(popup.Child!));
                var previewSlider = popup.Child!.GetVisualDescendants().OfType<Slider>().Single(s => AutomationProperties.GetName(s) == "缩略图大小");
                Assert.Equal(!listView, previewSlider.IsEffectivelyVisible);
                var groupSelect = popup.Child!.GetVisualDescendants().OfType<NativeSelect>().Single(s => AutomationProperties.GetName(s) == "分组依据");
                Assert.True(groupSelect.IsEffectivelyVisible);
                if (!listView)
                {
                    groupSelect.SelectedIndex = (int)PhotoGroup.Type;
                    Assert.Equal(PhotoGroup.Type, changedOptions?.Group);
                    ButtonNamed(popup.Child!, "展开详情面板").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    ButtonNamed(popup.Child!, "全选素材").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(1, infos);
                    Assert.Equal(1, selectAlls);
                    ButtonNamed(popup.Child!, "筛选").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    window.UpdateLayout();
                    Assert.False(popup.IsOpen);
                    var filterPopup = bar.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen);
                    Assert.Equal("筛选面板", AutomationProperties.GetName(filterPopup.Child!));
                    filterPopup.IsOpen = false;
                    window.UpdateLayout();

                    more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    window.UpdateLayout();
                    ButtonNamed(popup.Child!, "导入图片").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(1, imports);
                    Assert.False(popup.IsOpen);
                }
                else
                {
                    popup.IsOpen = false;
                }
            }
        }
        finally { window.Close(); }
    }

    private static Button ButtonNamed(Control root, string name) => root.GetVisualDescendants().OfType<Button>()
        .Single(c => AutomationProperties.GetName(c) == name);

    private static TextBlock Text(Control tile, string id) => tile.GetVisualDescendants().OfType<TextBlock>()
        .Single(t => AutomationProperties.GetAutomationId(t) == id);
}
