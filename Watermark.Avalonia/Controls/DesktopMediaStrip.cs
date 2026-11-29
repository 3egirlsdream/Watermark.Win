using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>Compact horizontal filmstrip media tray; bitmaps remain borrowed from the workbench cache.</summary>
public sealed class DesktopMediaStrip : UserControl
{
    private readonly NativeCssTextBlock count = Text("0 张", 11, "#64748B");
    private readonly NativeCssTextBlock selectedCount = Text("", 11, "#2563EB", 600);
    private readonly Border selectedFrame;
    private readonly Button selectAllButton, clearSelectionButton, removeSelectedButton, collapseButton;
    private readonly PhosphorIcon collapseIcon;
    private readonly StackPanel tiles = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
    private readonly Dictionary<string, (Grid Root, Button Image, CheckBox Selection, Border Star)> items = new(StringComparer.Ordinal);
    private readonly Border empty;
    private bool syncing;
    private bool collapsed;
    public ScrollViewer Scroller { get; }
    public bool IsCollapsed => collapsed;
    public event Action<string>? Selected;
    public event Action<string>? Toggled;
    public event Action? SelectAllRequested;
    public event Action? ClearSelectionRequested;
    public event Action? RemoveSelectedRequested;
    public event Action<bool>? CollapseToggled;

    public DesktopMediaStrip()
    {
        UseLayoutRounding = false; ClipToBounds = true;
        FontFamily = StudioTheme.UiFont;
        Background = StudioTheme.PanelSurface;
        var root = new Grid { RowDefinitions = new RowDefinitions("24,6,*"), Margin = new Thickness(12, 6, 12, 8) };

        var leftHeader = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
        leftHeader.Children.Add(Text("素材", 12, "#0F172A", 700));
        leftHeader.Children.Add(count);
        selectedFrame = new Border
        {
            Child = selectedCount, Margin = new Thickness(2, 0, 0, 0), Padding = new Thickness(8, 1, 8, 1),
            Background = StudioTheme.AccentSoft, BorderBrush = StudioTheme.AccentBorder, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(999), IsVisible = false, VerticalAlignment = VerticalAlignment.Center
        };
        leftHeader.Children.Add(selectedFrame);

        selectAllButton = MiniAction("全选", "check-square", () => SelectAllRequested?.Invoke());
        clearSelectionButton = MiniAction("取消勾选", "x", () => ClearSelectionRequested?.Invoke());
        removeSelectedButton = MiniAction("移除", "trash", () => RemoveSelectedRequested?.Invoke(), danger: true);
        collapseIcon = new PhosphorIcon("caret-down") { Width = 14, Height = 14 };
        TextElement.SetForeground(collapseIcon, StudioTheme.InkSecondary);
        collapseButton = new DesktopRippleButton
        {
            Content = collapseIcon, Width = 24, Height = 24, MinWidth = 0, MinHeight = 0, Padding = default,
            CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, BorderThickness = default,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        collapseButton.Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover")) { Setters = { new Setter(BackgroundProperty, StudioTheme.HoverSurface) } });
        AutomationProperties.SetName(collapseButton, "折叠素材栏");
        ToolTip.SetTip(collapseButton, "折叠 / 展开素材栏");
        collapseButton.Click += (_, _) => SetCollapsed(!collapsed);

        var rightHeader = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        rightHeader.Children.Add(selectAllButton);
        rightHeader.Children.Add(clearSelectionButton);
        rightHeader.Children.Add(removeSelectedButton);
        rightHeader.Children.Add(collapseButton);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ClipToBounds = true };
        header.Children.Add(leftHeader);
        Grid.SetColumn(rightHeader, 1);
        header.Children.Add(rightHeader);
        root.Children.Add(header);

        Scroller = new ScrollViewer
        {
            Content = tiles,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 0, 2),
            AllowAutoHide = true,
            Classes = { "desktop-media-scroll" }
        };
        Scroller.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (Math.Abs(e.Delta.Y) > 0.01 && Math.Abs(e.Delta.X) < 0.01)
            {
                var next = Math.Clamp(Scroller.Offset.X - e.Delta.Y * 56, 0, Math.Max(0, Scroller.Extent.Width - Scroller.Viewport.Width));
                Scroller.Offset = new Vector(next, Scroller.Offset.Y);
                e.Handled = true;
            }
        }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);

        Grid.SetRow(Scroller, 2); root.Children.Add(Scroller); Content = root;
        var emptyContent = Text("导入图片后，素材会显示在这里", 11, "#64748B"); emptyContent.VerticalAlignment = VerticalAlignment.Center; emptyContent.TextAlignment = TextAlignment.Center;
        var emptyGrid = new Grid(); emptyGrid.Children.Add(new global::Avalonia.Controls.Shapes.Rectangle { Stroke = Brush("#CBD5E1"), StrokeThickness = 1, StrokeDashArray = new global::Avalonia.Collections.AvaloniaList<double> { 3, 3 }, RadiusX = 7, RadiusY = 7 }); emptyGrid.Children.Add(emptyContent);
        empty = new Border { Child = emptyGrid, Width = 220, Height = 56, VerticalAlignment = VerticalAlignment.Center };
        Id(this, "desktop-media-strip"); Id(header, "desktop-media-header"); Id(count, "desktop-media-count"); Id(selectedFrame, "desktop-media-selected-count"); Id(Scroller, "desktop-media-scroll"); Id(empty, "desktop-media-empty");
        Present([], null, new HashSet<string>(), _ => null);
    }

    public void SetCollapsed(bool value)
    {
        if (collapsed == value) return;
        collapsed = value;
        Scroller.IsVisible = !collapsed;
        collapseIcon.RenderTransform = new RotateTransform(collapsed ? 180 : 0);
        AutomationProperties.SetName(collapseButton, collapsed ? "展开素材栏" : "折叠素材栏");
        CollapseToggled?.Invoke(collapsed);
    }

    public void Present(IReadOnlyList<WMWorkspaceMedia> media, string? currentId, IReadOnlySet<string> starIds, Func<WMWorkspaceMedia, IImage?> thumbnail)
    {
        syncing = true;
        try
        {
            count.Text = $"{media.Count} 张";
            var selection = media.Count(item => item.IsSelected);
            selectedCount.Text = $"已选 {selection} 张";
            selectedFrame.IsVisible = selection > 0;
            selectAllButton.IsVisible = media.Count > 0 && selection < media.Count;
            clearSelectionButton.IsVisible = selection > 0;
            removeSelectedButton.IsVisible = selection > 0;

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
                tile.Selection.IsChecked = item.IsSelected;
                tile.Star.IsVisible = starIds.Contains(item.Id);
                var active = item.Id == currentId;
                tile.Image.Classes.Set("active", active);
                tile.Image.BorderBrush = active ? StudioTheme.Accent : StudioTheme.BorderStrong;
                tile.Image.BorderThickness = new Thickness(active ? 2 : 1);
                ((Border)tile.Root.Children[0]).BoxShadow = active ? new BoxShadows(new BoxShadow { Spread = 2, Color = Color.Parse("#332563EB") }) : default;
                var content = (Grid)tile.Image.Content!; var image = thumbnail(item);
                if (image is not null && (content.Children.FirstOrDefault() as Image)?.Source != image)
                { content.Children.Clear(); content.Children.Add(new Image { Source = image, Stretch = Stretch.UniformToFill }); }
                else if (image is null && content.Children.FirstOrDefault() is not PhosphorIcon)
                { content.Children.Clear(); var missing = new PhosphorIcon("image") { Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; TextElement.SetForeground(missing, StudioTheme.InkMuted); content.Children.Add(missing); }
                if (tiles.Children.IndexOf(tile.Root) != index) { tiles.Children.Remove(tile.Root); tiles.Children.Insert(index, tile.Root); }
            }
        }
        finally { syncing = false; }
    }

    private static Button MiniAction(string label, string iconName, Action onClick, bool danger = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var icon = new PhosphorIcon(iconName) { Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center };
        var fg = danger ? StudioTheme.Danger : StudioTheme.InkSecondary;
        TextElement.SetForeground(icon, fg);
        row.Children.Add(icon);
        row.Children.Add(new NativeCssTextBlock { Text = label, FontSize = 11, LineHeight = 14, FontWeight = FontWeight.Medium, Foreground = fg, VerticalAlignment = VerticalAlignment.Center });
        var btn = new DesktopRippleButton
        {
            Content = row, Height = 22, MinHeight = 0, MinWidth = 0, Padding = new Thickness(7, 0),
            CornerRadius = new CornerRadius(5), Background = Brushes.Transparent, BorderThickness = default,
            VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        btn.Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover")) { Setters = { new Setter(BackgroundProperty, danger ? StudioTheme.DangerSoft : StudioTheme.HoverSurface) } });
        AutomationProperties.SetName(btn, label);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private (Grid Root, Button Image, CheckBox Selection, Border Star) Create(string id, string name)
    {
        var root = new Grid { Width = 96, Height = 66, VerticalAlignment = VerticalAlignment.Center };
        var thumb = new Grid { Width = 94, Height = 64 };
        var button = new Button
        {
            Content = thumb, Padding = new Thickness(0), MinHeight = 0, MinWidth = 0,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            ClipToBounds = true, Classes = { "color-action" }
        };
        button.SizeChanged += (_, _) => button.Clip = new RectangleGeometry(new Rect(button.Bounds.Size), 8, 8);
        button.Click += (_, _) => { if (items.TryGetValue(id, out var current) && ReferenceEquals(current.Image, button)) Selected?.Invoke(id); };
        AutomationProperties.SetName(button, name); ToolTip.SetTip(button, name);
        button.Styles.Add(new Style(selector => selector.OfType<Button>()) { Setters = { new Setter(BackgroundProperty, Brushes.White) } });
        button.Styles.Add(new Style(selector => selector.OfType<Button>().Class(":pointerover")) { Setters = { new Setter(BackgroundProperty, Brush("#F0F5FF")) } });
        var check = new CheckBox
        {
            Width = 20, Height = 20, MinWidth = 0, MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(5, 5, 0, 0), Padding = new Thickness(0),
            Template = SelectionTemplate(), FocusAdorner = null, Classes = { "desktop-media-selection" }
        };
        AutomationProperties.SetName(check, "选择 " + name);
        check.IsCheckedChanged += (_, _) => { if (!syncing && items.TryGetValue(id, out var current) && ReferenceEquals(current.Selection, check)) Toggled?.Invoke(id); };
        var starText = Text("多帧", 10, "#FFFFFF", 700); starText.LineHeight = 14;
        var star = new Border
        {
            Child = starText, Background = Brush("#E62563EB"), CornerRadius = new CornerRadius(999),
            Padding = new Thickness(6, 2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 5, 5), IsHitTestVisible = false, IsVisible = false
        };
        root.Children.Add(new Border { Child = button, CornerRadius = new CornerRadius(8) }); root.Children.Add(check); root.Children.Add(star);
        Id(root, "desktop-media-tile"); Id(thumb, "desktop-media-thumb"); Id(check, "desktop-media-check"); Id(star, "desktop-media-star");
        return (root, button, check, star);
    }

    private static FuncControlTemplate<CheckBox> SelectionTemplate() => new((parent, _) =>
    {
        var square = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var mark = new PhosphorIcon("check") { Width = 11, Height = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; TextElement.SetForeground(mark, Brushes.White);
        var icon = new Grid { Width = 14, Height = 14 }; icon.Children.Add(square); icon.Children.Add(mark); Id(icon, "desktop-media-checkbox-square");
        square.Bind(Border.BackgroundProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected => selected == true ? StudioTheme.Accent : Brushes.White));
        square.Bind(Border.BorderBrushProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected => selected == true ? StudioTheme.Accent : Brush("#64748B")));
        mark.Bind(IsVisibleProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected => selected == true));
        var frame = new Border
        {
            Child = icon, Background = Brush("#E6FFFFFF"), CornerRadius = new CornerRadius(5),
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
}
