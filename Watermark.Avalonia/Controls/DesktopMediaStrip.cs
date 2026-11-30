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

/// <summary>The desktop workspace's persistent source photo list.</summary>
public sealed class DesktopMediaStrip : UserControl
{
    private readonly TextBlock count = Label("0 张", 11, StudioTheme.InkMuted);
    private readonly StackPanel tiles = new() { Spacing = 4 };
    private readonly Dictionary<string, MediaRow> rows = new(StringComparer.Ordinal);
    private readonly TextBlock empty = Label("导入图片，开始添加水印", 12, StudioTheme.InkMuted);
    private readonly Button selectAll;
    private readonly Button clearSelection;
    private readonly Button removeSelected;
    private bool syncing;

    public ScrollViewer Scroller { get; }
    public event Action? ImportRequested;
    public event Action<string>? Selected;
    public event Action<string>? Toggled;
    public event Action? SelectAllRequested;
    public event Action? ClearSelectionRequested;
    public event Action? RemoveSelectedRequested;
    public event Action<string>? Hovered;
    public event Action? HoverEnded;
    public Func<string, IReadOnlyList<MenuItem>>? CreateMediaCommands { get; set; }

    public DesktopMediaStrip()
    {
        FontFamily = StudioTheme.UiFont;
        var title = Label("素材", 14, StudioTheme.InkPrimary, FontWeight.SemiBold);
        var heading = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Children = { title, count } };
        var add = ActionButton("导入图片", "plus", () => ImportRequested?.Invoke());
        Grid.SetColumn(add, 1);
        var header = new Grid
        {
            ColumnDefinitions = new("*,Auto"), Margin = new Thickness(12, 12, 12, 10),
            Children = { heading, add }
        };

        selectAll = ActionButton("全选素材", "check-square", () => SelectAllRequested?.Invoke());
        clearSelection = ActionButton("取消勾选", "x", () => ClearSelectionRequested?.Invoke());
        removeSelected = ActionButton("移除选中素材", "trash", () => RemoveSelectedRequested?.Invoke());
        var footerActions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4,
            Children = { selectAll, clearSelection, removeSelected }
        };
        var footer = new Border
        {
            BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(8, 6), Child = footerActions
        };
        Grid.SetRow(footer, 2);

        empty.Margin = new Thickness(8, 18);
        empty.TextWrapping = TextWrapping.Wrap;
        Scroller = new ScrollViewer
        {
            Content = tiles, Margin = new Thickness(7, 0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Classes = { "desktop-media-scroll" }
        };
        Scroller.ScrollChanged += (_, args) => { if (args.OffsetDelta != default) HoverEnded?.Invoke(); };
        Grid.SetRow(Scroller, 1);
        var body = new Grid { RowDefinitions = new("Auto,*,Auto"), Children = { header, Scroller, footer } };
        Content = new Border
        {
            Background = StudioTheme.PanelSurface, BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 0, 1, 0), Child = body
        };
        Id(this, "desktop-media-strip");
        Id(header, "desktop-media-header");
        Id(count, "desktop-media-count");
        Id(Scroller, "desktop-media-scroll");
        Id(empty, "desktop-media-empty");
        Present([], null, _ => null);
    }

    public void Present(IReadOnlyList<WMWorkspaceMedia> media, string? currentId, Func<WMWorkspaceMedia, IImage?> thumbnail)
    {
        syncing = true;
        try
        {
            var selection = media.Count(item => item.IsSelected);
            count.Text = selection == 0 ? $"{media.Count} 张" : $"{media.Count} 张 · 已选 {selection} 张";
            selectAll.IsEnabled = selection < media.Count;
            clearSelection.IsEnabled = removeSelected.IsEnabled = selection > 0;

            var ids = media.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var id in rows.Keys.Where(id => !ids.Contains(id)).ToArray())
            {
                var row = rows[id];
                row.Menu.Close();
                row.Thumb.Source = null;
                tiles.Children.Remove(row.Root);
                rows.Remove(id);
            }
            if (media.Count == 0)
            {
                if (!tiles.Children.Contains(empty)) tiles.Children.Add(empty);
                return;
            }

            tiles.Children.Remove(empty);
            for (var index = 0; index < media.Count; index++)
            {
                var item = media[index];
                if (!rows.TryGetValue(item.Id, out var row))
                {
                    row = CreateRow(item);
                    rows.Add(item.Id, row);
                }
                row.Check.IsChecked = item.IsSelected;
                row.Button.BorderBrush = item.Id == currentId ? StudioTheme.AccentBorder : Brushes.Transparent;
                row.Button.Classes.Set("current", item.Id == currentId);
                row.Thumb.Source = thumbnail(item);
                if (tiles.Children.IndexOf(row.Root) == index) continue;
                tiles.Children.Remove(row.Root);
                tiles.Children.Insert(index, row.Root);
            }
        }
        finally { syncing = false; }
    }

    public void CloseMenus()
    {
        foreach (var row in rows.Values) row.Menu.Close();
    }

    private MediaRow CreateRow(WMWorkspaceMedia item)
    {
        var thumb = new Image { Stretch = Stretch.UniformToFill };
        var imageFrame = new Border
        {
            Width = 58, Height = 45, CornerRadius = new CornerRadius(5), ClipToBounds = true,
            Background = StudioTheme.SubtleSurface, Child = thumb
        };
        var name = Label(item.DisplayName, 12, StudioTheme.InkPrimary, FontWeight.Medium);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(name, 1);
        var photo = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8, Children = { imageFrame, name } };
        var button = new DesktopRippleButton
        {
            Content = photo, Padding = new Thickness(5, 4, 32, 4), MinWidth = 0, MinHeight = 0,
            Background = Brushes.Transparent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        button.Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover"))
        {
            Setters = { new Setter(BackgroundProperty, StudioTheme.HoverSurface) }
        });
        button.Styles.Add(new Style(s => s.OfType<Button>().Class("current"))
        {
            Setters = { new Setter(BackgroundProperty, StudioTheme.AccentSoft) }
        });
        AutomationProperties.SetName(button, item.DisplayName);
        button.Click += (_, _) =>
        {
            if (rows.TryGetValue(item.Id, out var row) && ReferenceEquals(row.Button, button)) Selected?.Invoke(item.Id);
        };
        var check = new CheckBox
        {
            Width = 22, Height = 22, MinWidth = 0, MinHeight = 0, Padding = default, FocusAdorner = null,
            Template = SelectionTemplate(), Classes = { "desktop-media-selection" },
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        };
        AutomationProperties.SetName(check, "选择 " + item.DisplayName);
        check.IsCheckedChanged += (_, _) =>
        {
            if (!syncing && rows.TryGetValue(item.Id, out var row) && ReferenceEquals(row.Check, check)) Toggled?.Invoke(item.Id);
        };
        var menu = new ContextMenu();
        menu.Opening += (_, args) =>
        {
            HoverEnded?.Invoke();
            var commands = CreateMediaCommands?.Invoke(item.Id);
            args.Cancel = commands is null || commands.Count == 0;
            if (!args.Cancel) menu.ItemsSource = commands;
        };
        menu.Closed += (_, _) => menu.ItemsSource = null;
        var root = new Grid { ContextMenu = menu, Children = { button, check } };
        root.PointerEntered += (_, args) => { if (args.Pointer.Type == PointerType.Mouse && !menu.IsOpen) Hovered?.Invoke(item.Id); };
        root.PointerExited += (_, _) => HoverEnded?.Invoke();
        root.AddHandler(PointerPressedEvent, (_, _) => HoverEnded?.Invoke(), global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Id(root, "desktop-media-tile");
        Id(button, "desktop-media-open");
        Id(imageFrame, "desktop-media-thumb");
        Id(check, "desktop-media-check");
        Id(menu, "desktop-media-context-menu");
        return new(root, button, thumb, check, menu);
    }

    private static FuncControlTemplate<CheckBox> SelectionTemplate() => new((parent, _) =>
    {
        var square = new Border
        {
            Width = 14, Height = 14, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var mark = new PhosphorIcon("check") { Width = 11, Height = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(mark, Brushes.White);
        var icon = new Grid { Width = 14, Height = 14, Children = { square, mark } };
        Id(icon, "desktop-media-checkbox-square");
        square.Bind(Border.BackgroundProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected => selected == true ? StudioTheme.Accent : Brushes.White));
        square.Bind(Border.BorderBrushProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected => selected == true ? StudioTheme.Accent : StudioTheme.BorderStrong));
        mark.Bind(IsVisibleProperty, parent.GetObservable(ToggleButton.IsCheckedProperty, selected => selected == true));
        var frame = new Border { Child = icon, Background = Brushes.Transparent };
        var outline = new DesktopAccountFocusOutline { TargetCornerRadius = new CornerRadius(3), SnapToDevicePixels = true, IsHitTestVisible = false };
        return new Grid { Children = { frame, outline } };
    });

    private static Button ActionButton(string name, string icon, Action action)
    {
        var symbol = new PhosphorIcon(icon) { Width = 16, Height = 16 };
        TextElement.SetForeground(symbol, StudioTheme.InkSecondary);
        var button = new DesktopRippleButton
        {
            Content = symbol, Width = 30, Height = 30, MinWidth = 0, MinHeight = 0, Padding = default,
            CornerRadius = new CornerRadius(6), Background = StudioTheme.SubtleSurface, BorderThickness = default,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        button.Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover"))
        {
            Setters = { new Setter(BackgroundProperty, StudioTheme.HoverSurface) }
        });
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    private static void Id(Control control, string id) => AutomationProperties.SetAutomationId(control, id);

    private static TextBlock Label(string value, double size, IBrush color, FontWeight weight = FontWeight.Normal) =>
        new() { Text = value, FontSize = size, FontWeight = weight, Foreground = color };

    private sealed record MediaRow(Grid Root, Button Button, Image Thumb, CheckBox Check, ContextMenu Menu);
}
