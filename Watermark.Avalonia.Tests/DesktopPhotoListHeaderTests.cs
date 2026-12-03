using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopPhotoListHeaderTests
{
    private static readonly DesktopAssetRow[] Rows =
    [
        new("a", "Apple.PNG", false, Facts: new(Bytes: 24, Modified: DateTime.Today.ToUniversalTime().Ticks)),
        new("b", "Beta.JPG", false, Facts: new(Bytes: 2100, Modified: DateTime.Today.AddDays(-1).ToUniversalTime().Ticks)),
        new("c", "Carrot.JPG", false, Facts: new(Bytes: 4000, Modified: DateTime.Today.AddDays(-7).ToUniversalTime().Ticks))
    ];

    [AvaloniaFact]
    public void SortingAndColumnFiltersComposeWithTheVisibleSelectionCheckbox()
    {
        var strip = new DesktopMediaStrip { ShowGalleryColumns = true, IsListView = true };
        var checks = new HashSet<string> { "a", "c" };
        void Present() => strip.PresentGallery(Rows, null, (_, _) => Task.FromResult<NativePreviewBitmapCache.Lease?>(null), _ => false, checks);
        strip.SelectAllRequested += () =>
        {
            checks.UnionWith(strip.VisibleRows.Select(row => row.Id));
            Present();
        };
        strip.ClearSelectionRequested += () =>
        {
            checks.ExceptWith(strip.VisibleRows.Select(row => row.Id));
            Present();
        };
        Present();
        var window = new Window { Width = 1100, Height = 460, Content = strip };
        window.Show();
        try
        {
            var box = Find<CheckBox>(strip, "desktop-media-column-select-all");
            Assert.Null(box.IsChecked);
            var size = Find<Button>(strip, "desktop-media-column-sort-Size");
            var bounds = size.Bounds;
            Click(window, size);
            Assert.Equal(PhotoSort.Size, strip.Options.Sort);
            Assert.Equal(["a", "b", "c"], strip.VisibleRows.Select(row => row.Id));
            Click(window, size);
            Assert.Equal(["c", "b", "a"], strip.VisibleRows.Select(row => row.Id));
            Assert.Equal(bounds, size.Bounds);

            Click(window, Find<Button>(strip, "desktop-media-column-sort-Type"));
            Assert.Equal(PhotoSort.Type, strip.Options.Sort);
            Assert.Equal(["b", "c", "a"], strip.VisibleRows.Select(row => row.Id));
            Click(window, Find<Button>(strip, "desktop-media-column-filter-Type"));
            var jpg = window.GetVisualDescendants().OfType<CheckBox>()
                .Single(check => check.Content is string label && label.StartsWith("JPG", StringComparison.Ordinal));
            Click(window, jpg);
            Assert.Equal(["b", "c"], strip.VisibleRows.Select(row => row.Id));
            Assert.Null(box.IsChecked);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Click(window, box);
            Assert.True(box.IsChecked);
            Assert.Equal(3, checks.Count);
            Click(window, box);
            Assert.False(box.IsChecked);
            Assert.Equal("a", Assert.Single(checks));
            Assert.Equal(36, Find<Control>(strip, "desktop-media-tile").Bounds.Height);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ResizingAndHorizontalScrollKeepHeaderAndRowsAligned()
    {
        var strip = new DesktopMediaStrip { ShowGalleryColumns = true, IsListView = true };
        strip.PresentGallery(Rows, null, (_, _) => Task.FromResult<NativePreviewBitmapCache.Lease?>(null), _ => false, new HashSet<string>());
        PhotoListColumnLayout? committed = null;
        strip.ColumnLayoutChanged += layout => committed = layout;
        var window = new Window { Width = 900, Height = 460, Content = strip };
        window.Show();
        try
        {
            var grip = Find<Border>(strip, "desktop-media-column-resize-Name");
            var modified = Find<Button>(strip, "desktop-media-column-sort-Modified");
            var rowColumns = Find<Control>(strip, "desktop-media-file-metadata");
            double Left(Control control) => control.TranslatePoint(default, window)!.Value.X;
            var x = Left(modified);
            var headerCheck = Find<CheckBox>(strip, "desktop-media-column-select-all");
            var rowCheck = Find<CheckBox>(strip, "desktop-media-check");
            Assert.Equal(Left(rowCheck), Left(headerCheck), 0.5);
            Assert.Equal(x, Left(rowColumns), 0.5);
            var start = Center(grip, window);
            window.MouseDown(start, MouseButton.Left);
            var end = start + new Vector(105, 0);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.UpdateLayout();
            Assert.Null(committed);
            Assert.Equal(x + 105, Left(modified), 0.5);
            window.MouseUp(end, MouseButton.Left);
            window.UpdateLayout();
            Assert.NotNull(committed?.Name);
            Assert.Equal(Left(modified), Left(rowColumns), 0.5);

            strip.Scroller.Offset = new Vector(72, 0);
            window.UpdateLayout();
            Assert.Equal(x + 33, Left(modified), 0.5);
            Assert.Equal(Left(modified), Left(rowColumns), 0.5);

            strip.Scroller.Offset = default;
            window.UpdateLayout();
            await Task.Delay(600);
            Click(window, grip);
            Click(window, grip);
            Assert.Null(committed?.Name);

            Click(window, Find<Button>(strip, "desktop-media-column-menu"));
            var modifiedVisibility = Find<CheckBox>(window, "desktop-media-column-visible-Modified");
            Click(window, modifiedVisibility);
            Assert.False(committed!.IsVisible(PhotoListColumn.Modified));
            Assert.False(modified.IsEffectivelyVisible);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void ColumnSettingsRoundTripPerGalleryAndFacetsRetainOtherChoices()
    {
        const string scope = "Gallery:one";
        var filters = new PhotoListColumnFilters().Set(PhotoListColumn.Name, "A–D", true)
            .Set(PhotoListColumn.Type, "JPG", true);
        var settings = new PhotoListColumnPreferences(
            new PhotoListColumnLayout(Size: 125).SetVisible(PhotoListColumn.Modified, false), filters, new(PhotoSort.Type, true));
        var state = PhotoBrowserState.Empty().WithListPreferences(scope, _ => settings);
        var json = JsonSerializer.Serialize(state, PhotoBrowserJson.Default.PhotoBrowserState);
        var restored = JsonSerializer.Deserialize(json, PhotoBrowserJson.Default.PhotoBrowserState)!.Normalize();
        var gallery = restored.ListPreferences(scope);
        Assert.Equal(settings.Layout, gallery.Layout);
        Assert.Equal(settings.Ordering, gallery.Ordering);
        Assert.Equal(new PhotoListColumnPreferences(), restored.ListPreferences("Gallery:two"));
        Assert.Equal(["JPG"], gallery.Filters!.Selection(PhotoListColumn.Type));
        Assert.Equal([("JPG", 2), ("PNG", 1)], gallery.Filters.Options(Rows, PhotoFilter.All, PhotoListColumn.Type));
        Assert.Equal(["b", "c"], Rows.Where(row => gallery.Filters.Matches(row, DateTime.Today)).Select(row => row.Id));
    }

    private static T Find<T>(Control root, string id) where T : Control => root.GetVisualDescendants()
        .OfType<T>().First(control => AutomationProperties.GetAutomationId(control) == id);

    private static Point Center(Control control, Window window) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static void Click(Window window, Control control)
    {
        var point = Center(control, window);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.UpdateLayout();
    }
}
