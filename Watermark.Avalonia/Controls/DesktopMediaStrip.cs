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

/// <summary>The desktop workspace's persistent source photo list.</summary>
public sealed class DesktopMediaStrip : UserControl
{
    private readonly DesktopAssetFileList files = new();
    private readonly TextBlock count = Label("0 张", 11, StudioTheme.InkSecondary);
    private readonly TextBlock empty = Label("将图片拖到这里，或点击导入。", 12, StudioTheme.InkSecondary);
    private readonly Button selectAll;
    private readonly Button clearSelection;
    private readonly Button removeSelected;
    private readonly Button sortName = new();
    private readonly StackPanel sortContent = new() { Orientation = Orientation.Horizontal, Spacing = 5 };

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
        var heading = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Children = { title, count } };
        var add = ActionButton("导入图片", "plus", () => ImportRequested?.Invoke(), "导入");
        Grid.SetColumn(add, 1);
        var header = new Grid
        {
            ColumnDefinitions = new("*,Auto"), Margin = new Thickness(12, 12, 12, 10),
            Children = { heading, add }
        };

        var columns = CreateColumnHeader();
        Grid.SetRow(columns, 1);

        empty.Margin = new Thickness(14, 18, 14, 0);
        empty.TextWrapping = TextWrapping.Wrap;
        empty.IsHitTestVisible = false;
        Scroller = new ScrollViewer
        {
            Content = files, Margin = new Thickness(6, 0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Classes = { "desktop-media-scroll" }
        };
        var viewport = new Grid { Background = StudioTheme.CardSurface, Children = { Scroller, empty } };
        Grid.SetRow(viewport, 2);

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
        Grid.SetRow(footer, 3);

        var body = new Grid { RowDefinitions = new("Auto,28,*,Auto"), Children = { header, columns, viewport, footer } };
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

    private Border CreateColumnHeader()
    {
        sortContent.Children.Add(Label("名称", 12, StudioTheme.InkSecondary, FontWeight.Medium));
        sortName.Content = sortContent;
        sortName.Background = Brushes.Transparent;
        sortName.BorderThickness = default;
        sortName.Padding = new Thickness(4, 0);
        sortName.Margin = new Thickness(DesktopAssetFileList.NameInset + 2, 2, 0, 2);
        sortName.MinHeight = sortName.MinWidth = 0;
        sortName.HorizontalAlignment = HorizontalAlignment.Left;
        sortName.Click += (_, _) =>
        {
            files.SortByName();
            RefreshNameSort();
        };
        AutomationProperties.SetAutomationId(sortName, "desktop-media-name-sort");
        AutomationProperties.SetName(sortName, "按文件名排序");
        RefreshNameSort();

        var batch = Label("批量", 11, StudioTheme.InkSecondary);
        batch.VerticalAlignment = VerticalAlignment.Center;
        batch.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetColumn(batch, 1);
        return new Border
        {
            Background = StudioTheme.CardSurface, BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 1, 0, 1),
            Child = new Grid { ColumnDefinitions = new("*,42"), Children = { sortName, batch } }
        };
    }

    private void RefreshNameSort()
    {
        if (sortContent.Children.Count > 1) sortContent.Children.RemoveAt(1);
        var icon = new PhosphorIcon(files.SortAscending switch
        {
            true => "caret-up",
            false => "caret-down",
            null => "caret-up-down"
        }) { Width = 10, Height = 10 };
        TextElement.SetForeground(icon, StudioTheme.InkSecondary);
        sortContent.Children.Add(icon);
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
