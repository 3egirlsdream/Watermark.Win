using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>Original desktop media-strip chrome; bitmaps are borrowed from the workbench cache.</summary>
public sealed class DesktopMediaStrip : UserControl
{
    private readonly NativeCssTextBlock count = Text("0 张", 11, "#7B8492");
    private readonly NativeCssTextBlock selectedCount = Text("", 11, "#7B8492");
    private readonly Border selectedFrame;
    private readonly MediaWrapPanel tiles = new();
    private readonly Dictionary<string, (Grid Root, Button Image, CheckBox Selection, Border Star)> items = new(StringComparer.Ordinal);
    private readonly Border empty;
    private bool syncing;
    public ScrollViewer Scroller { get; }
    public event Action<string>? Selected;
    public event Action<string>? Toggled;

    public DesktopMediaStrip()
    {
        UseLayoutRounding = false; ClipToBounds = true;
        FontFamily = new FontFamily("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
        Background = Brush("#F7F8FA");
        var root = new Grid { RowDefinitions = new RowDefinitions("16,6,*"), Margin = new Thickness(10, 7, 10, 8) };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, ClipToBounds = true };
        header.Children.Add(Text("素材", 12, "#334155", 720)); header.Children.Add(count);
        selectedFrame = new Border { Child = selectedCount, Margin = new Thickness(2, 0, 0, 0), Padding = new Thickness(8, 0, 0, 0), BorderBrush = Brush("#3364748B"), BorderThickness = new Thickness(1, 0, 0, 0), IsVisible = false };
        header.Children.Add(selectedFrame); root.Children.Add(header);
        Scroller = new ScrollViewer
        {
            Content = tiles, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = default, AllowAutoHide = false,
            Classes = { "desktop-media-scroll" }
        };
        Grid.SetRow(Scroller, 2); root.Children.Add(Scroller); Content = root;
        var emptyContent = Text("导入图片后，素材会显示在这里", 11, "#8A94A3"); emptyContent.VerticalAlignment = VerticalAlignment.Center; emptyContent.TextAlignment = TextAlignment.Center;
        var emptyGrid = new Grid(); emptyGrid.Children.Add(new global::Avalonia.Controls.Shapes.Rectangle { Stroke = Brush("#3864748B"), StrokeThickness = 1, StrokeDashArray = new global::Avalonia.Collections.AvaloniaList<double> { 3, 3 }, RadiusX = 7, RadiusY = 7 }); emptyGrid.Children.Add(emptyContent);
        empty = new Border { Child = emptyGrid, Width = 210, Height = 54 };
        Id(this, "desktop-media-strip"); Id(header, "desktop-media-header"); Id(count, "desktop-media-count"); Id(selectedFrame, "desktop-media-selected-count"); Id(Scroller, "desktop-media-scroll"); Id(empty, "desktop-media-empty");
        Present([], null, new HashSet<string>(), _ => null);
    }
    public void Present(IReadOnlyList<WMWorkspaceMedia> media, string? currentId, IReadOnlySet<string> starIds, Func<WMWorkspaceMedia, IImage?> thumbnail)
    {
        syncing = true;
        try
        {
            count.Text = $"{media.Count} 张"; var selection = media.Count(item => item.IsSelected); selectedCount.Text = $"已勾选 {selection} 张"; selectedFrame.IsVisible = selection > 0;
            var ids = media.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var id in items.Keys.Where(id => !ids.Contains(id)).ToArray()) { tiles.Children.Remove(items[id].Root); items.Remove(id); }
            if (media.Count == 0) { if (!tiles.Children.Contains(empty)) tiles.Children.Add(empty); return; }
            tiles.Children.Remove(empty);
            for (var index = 0; index < media.Count; index++)
            {
                var item = media[index];
                if (!items.TryGetValue(item.Id, out var tile))
                {
                    tile = Create(item.Id, item.DisplayName); items.Add(item.Id, tile);
                }
                tile.Selection.IsChecked = item.IsSelected; tile.Star.IsVisible = starIds.Contains(item.Id);
                var active = item.Id == currentId; tile.Image.Classes.Set("active", active);
                tile.Image.BorderBrush = Brush(active ? "#2F81FF" : "#2E64748B");
                ((Border)tile.Root.Children[0]).BoxShadow = active ? new BoxShadows(new BoxShadow { Spread = 2, Color = Color.Parse("#592F81FF") }) : default;
                var content = (Grid)tile.Image.Content!; var image = thumbnail(item);
                if (image is not null && (content.Children.FirstOrDefault() as Image)?.Source != image)
                { content.Children.Clear(); content.Children.Add(new Image { Source = image, Stretch = Stretch.UniformToFill }); }
                else if (image is null && content.Children.FirstOrDefault() is not PhosphorIcon)
                { content.Children.Clear(); var missing = new PhosphorIcon("image") { Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; TextElement.SetForeground(missing, Brush("#8A94A3")); content.Children.Add(missing); }
                if (tiles.Children.IndexOf(tile.Root) != index) { tiles.Children.Remove(tile.Root); tiles.Children.Insert(index, tile.Root); }
            }
        }
        finally { syncing = false; }
    }
    private (Grid Root, Button Image, CheckBox Selection, Border Star) Create(string id, string name)
    {
        var root = new Grid { Width = 108, Height = 76 };
        var thumb = new Grid { Width = 106, Height = 74 };
        var button = new Button { Content = thumb, Padding = new Thickness(0), MinHeight = 0, MinWidth = 0, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, ClipToBounds = true, Classes = { "color-action" } };
        // Round clip includes the image, matching overflow:hidden on the original article.
        button.SizeChanged += (_, _) => button.Clip = new RectangleGeometry(new Rect(button.Bounds.Size), 8, 8);
        button.Click += (_, _) => { if (items.TryGetValue(id, out var current) && ReferenceEquals(current.Image, button)) Selected?.Invoke(id); }; AutomationProperties.SetName(button, name); ToolTip.SetTip(button, name);
        button.Styles.Add(new Style(selector => selector.OfType<Button>()) { Setters = { new Setter(BackgroundProperty, Brushes.White) } });
        button.Styles.Add(new Style(selector => selector.OfType<Button>().Class(":pointerover")) { Setters = { new Setter(BackgroundProperty, Brush("#F0F5FF")) } });
        var check = new CheckBox
        {
            Width = 22, Height = 22, MinWidth = 0, MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(7, 7, 0, 0), Padding = new Thickness(0),
            Template = SelectionTemplate(), FocusAdorner = null, Classes = { "desktop-media-selection" }
        };
        AutomationProperties.SetName(check, "选择 " + name); check.IsCheckedChanged += (_, _) => { if (!syncing && items.TryGetValue(id, out var current) && ReferenceEquals(current.Selection, check)) Toggled?.Invoke(id); };
        var starText = Text("星轨", 11, "#FFFFFF", 720); starText.LineHeight = 16.5;
        var star = new Border { Child = starText, Background = Brush("#E61677FF"), CornerRadius = new CornerRadius(999), Padding = new Thickness(7, 3), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 7, 7), IsHitTestVisible = false };
        root.Children.Add(new Border { Child = button, CornerRadius = new CornerRadius(8) }); root.Children.Add(check); root.Children.Add(star);
        Id(root, "desktop-media-tile"); Id(thumb, "desktop-media-thumb"); Id(check, "desktop-media-check"); Id(star, "desktop-media-star");
        return (root, button, check, star);
    }
    private static FuncControlTemplate<CheckBox> SelectionTemplate() => new((parent, _) =>
    {
        var square = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(2), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var mark = new PhosphorIcon("check") { Width = 12, Height = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; TextElement.SetForeground(mark, Brushes.White);
        var icon = new Grid { Width = 14, Height = 14 }; icon.Children.Add(square); icon.Children.Add(mark); Id(icon, "desktop-media-checkbox-square");
        square.Bind(Border.BackgroundProperty, new Binding(nameof(ToggleButton.IsChecked)) { Source = parent, Converter = new FuncValueConverter<bool?, IBrush>(selected => selected == true ? Brush("#2F81FF") : Brushes.White) });
        square.Bind(Border.BorderBrushProperty, new Binding(nameof(ToggleButton.IsChecked)) { Source = parent, Converter = new FuncValueConverter<bool?, IBrush>(selected => selected == true ? Brush("#2F81FF") : Brush("#767676")) });
        mark.Bind(IsVisibleProperty, new Binding(nameof(ToggleButton.IsChecked)) { Source = parent, Converter = new FuncValueConverter<bool?, bool>(selected => selected == true) });
        var frame = new Border
        {
            Child = icon, Background = Brush("#DBFFFFFF"), CornerRadius = new CornerRadius(6),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 1, Blur = 4, Color = Color.Parse("#291F2937") })
        };
        var outline = new DesktopAccountFocusOutline
        {
            TargetCornerRadius = new CornerRadius(3), SnapToDevicePixels = true, IsHitTestVisible = false
        };
        return new Grid { Children = { frame, outline } };
    });
    private static void Id(Control control, string id) => AutomationProperties.SetAutomationId(control, id);
    private static IBrush Brush(string value) => new SolidColorBrush(Color.Parse(value));
    private static NativeCssTextBlock Text(string value, double size, string color, int weight = 400) => new() { Text = value, FontSize = size, LineHeight = 16, FontWeight = (FontWeight)weight, Foreground = Brush(color) };
    private sealed class MediaWrapPanel : Panel
    {
        protected override Size MeasureOverride(Size available)
        {
            var width = Math.Max(0, available.Width - 2); double x = 0, y = 0, rowHeight = 0;
            foreach (var child in Children) { child.Measure(new Size(width, double.PositiveInfinity)); if (x > 0 && x + child.DesiredSize.Width > width) { x = 0; y += rowHeight + 8; rowHeight = 0; } x += child.DesiredSize.Width + 8; rowHeight = Math.Max(rowHeight, child.DesiredSize.Height); }
            return new Size(available.Width, y + rowHeight + 4);
        }
        protected override Size ArrangeOverride(Size final)
        {
            double x = 0, y = 0, rowHeight = 0; var width = Math.Max(0, final.Width - 2);
            foreach (var child in Children) { if (x > 0 && x + child.DesiredSize.Width > width) { x = 0; y += rowHeight + 8; rowHeight = 0; } child.Arrange(new Rect(x, y, child.DesiredSize.Width, child.DesiredSize.Height)); x += child.DesiredSize.Width + 8; rowHeight = Math.Max(rowHeight, child.DesiredSize.Height); }
            return final;
        }
    }
}
