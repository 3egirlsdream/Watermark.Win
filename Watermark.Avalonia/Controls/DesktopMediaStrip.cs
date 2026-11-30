using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>The desktop workspace's persistent thumbnail browser.</summary>
public sealed class DesktopMediaStrip : UserControl
{
    private readonly DesktopAssetFileList files = new();
    private readonly TextBlock count = Label("0 张", 11, StudioTheme.InkSecondary);
    private readonly TextBlock empty = Label("将图片拖到这里，或点击导入。", 12, StudioTheme.InkSecondary);
    private readonly Button selectAll;
    private readonly Button clearSelection;
    private readonly Button removeSelected;
    private readonly Button sortName;

    public ScrollViewer Scroller { get; }
    public event Action? ImportRequested;
    public event Action<string>? Selected;
    public event Action<string>? Toggled;
    public event Action? SelectAllRequested;
    public event Action? ClearSelectionRequested;
    public event Action? RemoveSelectedRequested;
    public event Action<string, Control>? Hovered;
    public event Action? HoverEnded;

    public Func<string, IReadOnlyList<MenuItem>>? CreateMediaCommands
    {
        get => files.CreateMediaCommands;
        set => files.CreateMediaCommands = value;
    }

    public DesktopMediaStrip()
    {
        FontFamily = StudioTheme.UiFont;
        files.Selected += id => Selected?.Invoke(id);
        files.Toggled += id => Toggled?.Invoke(id);
        files.Hovered += (id, anchor) => Hovered?.Invoke(id, anchor);
        files.HoverEnded += () => HoverEnded?.Invoke();

        var title = Label("素材", 14, StudioTheme.InkPrimary, FontWeight.SemiBold);
        count.TextTrimming = TextTrimming.CharacterEllipsis;
        var heading = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Children = { title, count } };
        var add = ActionButton("导入图片", "plus", () => ImportRequested?.Invoke(), "导入");
        sortName = ActionButton("按文件名排序", "caret-up-down", () =>
        {
            files.SortByName();
            RefreshNameSort();
        });
        sortName.Width = sortName.MinWidth = 25;
        AutomationProperties.SetAutomationId(sortName, "desktop-media-name-sort");
        RefreshNameSort();
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(4, 0, 0, 0), Children = { sortName, add }
        };
        Grid.SetColumn(actions, 1);
        var header = new Grid
        {
            ColumnDefinitions = new("*,Auto"), Margin = new Thickness(10, 11, 10, 9),
            Children = { heading, actions }
        };
        var borderedHeader = new Border { BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(0, 0, 0, 1), Child = header };

        empty.Margin = new Thickness(14, 18, 14, 0);
        empty.TextWrapping = TextWrapping.Wrap;
        empty.IsHitTestVisible = false;
        Scroller = new ScrollViewer
        {
            Content = files, Margin = new Thickness(8),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Classes = { "desktop-media-scroll" }
        };
        var viewport = new Grid { Background = StudioTheme.CardSurface, Children = { Scroller, empty } };
        Grid.SetRow(viewport, 1);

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

        var body = new Grid { RowDefinitions = new("Auto,*,Auto"), Children = { borderedHeader, viewport, footer } };
        Content = new Border
        {
            Background = StudioTheme.PanelSurface, BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 0, 1, 0), Child = body
        };
        AutomationProperties.SetAutomationId(this, "desktop-media-strip");
        AutomationProperties.SetAutomationId(header, "desktop-media-header");
        AutomationProperties.SetAutomationId(count, "desktop-media-count");
        AutomationProperties.SetAutomationId(Scroller, "desktop-media-scroll");
        AutomationProperties.SetAutomationId(empty, "desktop-media-empty");
        AutomationProperties.SetName(files, "素材列表");
        Present([], null, _ => null);
    }

    public void Present(IReadOnlyList<WMWorkspaceMedia> media, string? currentId, Func<WMWorkspaceMedia, IImage?> thumbnail,
        Func<string, bool>? hasWatermark = null)
    {
        var selection = media.Count(item => item.IsSelected);
        count.Text = selection == 0 ? $"{media.Count} 张" : $"{media.Count} 张 · 已选 {selection} 张";
        selectAll.IsEnabled = selection < media.Count;
        clearSelection.IsEnabled = removeSelected.IsEnabled = selection > 0;
        sortName.IsEnabled = media.Count > 1;
        empty.IsVisible = media.Count == 0;
        files.Present(media, currentId, thumbnail, hasWatermark);
    }

    public void CloseMenus() => files.CloseMenus();

    private void RefreshNameSort()
    {
        var icon = new PhosphorIcon(files.SortAscending switch
        {
            true => "caret-up",
            false => "caret-down",
            null => "caret-up-down"
        }) { Width = 14, Height = 14 };
        TextElement.SetForeground(icon, StudioTheme.InkSecondary);
        sortName.Content = icon;
        AutomationProperties.SetHelpText(sortName, files.SortAscending switch
        {
            true => "名称升序",
            false => "名称降序",
            null => "导入顺序"
        });
    }

    private static Button ActionButton(string name, string icon, Action action, string? label = null)
    {
        var symbol = new PhosphorIcon(icon) { Width = 16, Height = 16 };
        TextElement.SetForeground(symbol, StudioTheme.InkSecondary);
        var button = new DesktopRippleButton
        {
            Height = 30, MinWidth = 30, MinHeight = 0, Padding = default,
            CornerRadius = new CornerRadius(6), Background = StudioTheme.SubtleSurface, BorderThickness = default,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        if (label is null) button.Content = symbol;
        else
        {
            button.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 4,
                Children = { symbol, Label(label, 12, StudioTheme.InkPrimary, FontWeight.Medium) }
            };
            button.Padding = new Thickness(8, 0);
        }
        button.Styles.Add(new Style(s => s.OfType<Button>().Class(":pointerover"))
        {
            Setters = { new Setter(BackgroundProperty, StudioTheme.HoverSurface) }
        });
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock Label(string value, double size, IBrush color, FontWeight weight = FontWeight.Normal) =>
        new() { Text = value, FontSize = size, FontWeight = weight, Foreground = color };
}
