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
    public void SortingAndSelectAllRemainAvailableOnTheSimplifiedHeader()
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
            Assert.Contains("active", size.Classes);
            Assert.Equal(["a", "b", "c"], strip.VisibleRows.Select(row => row.Id));
            Click(window, size);
            Assert.Equal(["c", "b", "a"], strip.VisibleRows.Select(row => row.Id));
            Assert.Equal(bounds, size.Bounds);

            var typeButton = Find<Button>(strip, "desktop-media-column-sort-Type");
            Click(window, typeButton);
            Assert.Equal(PhotoSort.Type, strip.Options.Sort);
            Assert.Contains("active", typeButton.Classes);
            Assert.DoesNotContain("active", size.Classes);
            Assert.Equal(["b", "c", "a"], strip.VisibleRows.Select(row => row.Id));
            var header = Find<Border>(strip, "desktop-media-column-header");
            var controls = header.GetVisualDescendants().Select(AutomationProperties.GetAutomationId).ToArray();
            Assert.DoesNotContain(controls, id => id?.StartsWith("desktop-media-column-filter-", StringComparison.Ordinal) == true);
            Assert.DoesNotContain("desktop-media-column-menu", controls);
            Assert.DoesNotContain("desktop-media-column-resize-Type", controls);
            Assert.Null(box.IsChecked);
            Click(window, box);
            Assert.True(box.IsChecked);
            Assert.Equal(3, checks.Count);
            Click(window, box);
            Assert.False(box.IsChecked);
            Assert.Empty(checks);
            Assert.Equal(36, Find<Control>(strip, "desktop-media-open").Bounds.Height);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DraggingFitsTheLastColumnAndKeepsHeaderAndRowsAligned()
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
            var type = Find<Button>(strip, "desktop-media-column-sort-Type");
            var fileList = (FastFileList)strip.Scroller.Content!;
            var tile = Find<Control>(strip, "desktop-media-open");
            double Left(Control control) => control.TranslatePoint(default, window)!.Value.X;
            double Right(Control control) => Left(control) + control.Bounds.Width;
            void AssertFitsViewport()
            {
                var origin = tile.TranslatePoint(default, window)!.Value;
                var rowColumns = fileList.FileMetadataBounds(new Rect(origin, tile.Bounds.Size));
                Assert.Equal(Left(modified), rowColumns.Left, 0.5);
                Assert.Equal(Right(type), rowColumns.Right, 0.5);
                Assert.Equal(strip.Scroller.Viewport.Width, strip.Scroller.Extent.Width, 0.5);
                Assert.DoesNotContain(strip.Scroller.GetVisualDescendants().OfType<ScrollBar>(),
                    bar => bar.Orientation == global::Avalonia.Layout.Orientation.Horizontal && bar.IsEffectivelyVisible);
            }

            var x = Left(modified);
            var typeWidth = type.Bounds.Width;
            var headerCheck = Find<CheckBox>(strip, "desktop-media-column-select-all");
            var rowCheck = Find<CheckBox>(strip, "desktop-media-check");
            Assert.Equal(Left(rowCheck), Left(headerCheck), 0.5);
            AssertFitsViewport();

            var start = Center(grip, window);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Vector(105, 0), RawInputModifiers.LeftMouseButton);
            window.UpdateLayout();
            Assert.Contains("dragging", grip.Classes);
            Assert.Null(committed);
            Assert.Equal(x + 105, Left(modified), 0.5);
            Assert.Equal(typeWidth - 105, type.Bounds.Width, 0.5);
            AssertFitsViewport();

            var end = start + new Vector(320, 0);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            window.UpdateLayout();
            Assert.DoesNotContain("dragging", grip.Classes);
            Assert.NotNull(committed?.Name);
            Assert.InRange(Left(modified) - x, 105, 150);
            AssertFitsViewport();

            await Task.Delay(600);
            Click(window, grip);
            Click(window, grip);
            Assert.Null(committed?.Name);
            Assert.Equal(typeWidth, type.Bounds.Width, 0.5);

            window.Width = 390;
            window.UpdateLayout();
            await Task.Delay(20);
            window.UpdateLayout();
            Assert.True(type.IsEffectivelyVisible);
            AssertFitsViewport();
            strip.ShowGalleryColumns = false;
            window.UpdateLayout();
            Assert.False(grip.IsEffectivelyVisible);
            Assert.False(type.IsEffectivelyVisible);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void LegacyColumnSettingsRestoreWidthsAndSortWithoutRestoringHiddenColumnsOrFilters()
    {
        const string scope = "Gallery:one";
        const string legacy = """
            {
              "GalleryLists": {
                "Gallery:one": {
                  "Layout": { "Name": 500, "Size": 125, "Type": 300, "Hidden": 2 },
                  "Filters": { "FileName": "other", "Columns": { "Type": ["JPG"] } },
                  "Ordering": { "Sort": 9, "Descending": true, "Seed": 1 }
                }
              }
            }
            """;
        var restored = JsonSerializer.Deserialize(legacy, PhotoBrowserJson.Default.PhotoBrowserState)!.Normalize();
        var gallery = restored.ListPreferences(scope);
        Assert.Equal(new PhotoListColumnLayout(Name: 500, Size: 125), gallery.Layout);
        Assert.Equal(new PhotoListOptions(PhotoSort.Type, true), gallery.Ordering);
        Assert.Equal(new PhotoListColumnPreferences(), restored.ListPreferences("Gallery:two"));
        var json = JsonSerializer.Serialize(restored, PhotoBrowserJson.Default.PhotoBrowserState);
        Assert.DoesNotContain("\"Hidden\"", json);
        Assert.DoesNotContain("\"Filters\"", json);
        Assert.DoesNotContain("\"Type\"", json);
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
