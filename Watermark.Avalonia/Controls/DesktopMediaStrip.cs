using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

public sealed record DesktopAssetRow(string Id, string DisplayName, bool IsSelected, string? ThumbnailKey = null,
    WMWorkspaceMedia? WorkspaceMedia = null, string? SourceFolder = null, bool Imported = false, PhotoFileFacts? Facts = null)
{
    public string? SourceLabel => (SourceFolder, Imported) switch
    {
        (not null, true) => "文件夹 + 导入",
        (not null, false) => "文件夹",
        (null, true) => "单独导入",
        _ => null
    };

    public string? SourceDetails => (SourceFolder, Imported) switch
    {
        (not null, true) => $"来源文件夹：{SourceFolder}\n导入图片：{Id}",
        (not null, false) => $"来源文件夹：{SourceFolder}\n图片：{Id}",
        (null, true) => $"导入图片：{Id}",
        _ => null
    };
}

/// <summary>FKFinder-styled persistent file browser with Grid/List view toggle, header sort bar and status bar.</summary>
public sealed partial class DesktopMediaStrip : UserControl
{
    private readonly DesktopAssetFileList files = new();
    private readonly TextBlock count = Label("0 张", 11, StudioTheme.InkMuted);
    private readonly TextBlock emptyTitle = Label("暂无素材", 13, StudioTheme.InkSecondary, FontWeight.SemiBold);
    private readonly TextBlock emptyHint = Label("将图片拖到这里，或点击上方导入按钮。", 11, StudioTheme.InkMuted);
    private readonly StackPanel emptyState;
    private readonly Border listColumnHeader;
    private readonly Button gridModeButton;
    private readonly Button listModeButton;
    private readonly Button selectAll;
    private readonly Button clearSelection;
    private readonly Button removeSelected;
    private readonly Button sortBy = new() { Classes = { "secondary", "compact" }, Height = 32, MinWidth = 0, Padding = new Thickness(7,0) };
    private readonly TextBlock sortCaption = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl sortIcon = new() { Width = 14, Height = 14 };
    private readonly Dictionary<PhotoSort,MenuItem> sortItems = [];
    private readonly MenuItem ascending = new() { Header = "升序", ToggleType = MenuItemToggleType.Radio, GroupName = "direction" };
    private readonly MenuItem descending = new() { Header = "降序", ToggleType = MenuItemToggleType.Radio, GroupName = "direction" };
    private readonly NativeSelect groupBy = new() { MinWidth = 0 };
    private readonly Button info;
    private bool syncingOptions;
    public event Action<PhotoListOptions>? OptionsChanged;
    public event Action? InfoRequested;
    public Func<WMWorkspaceMedia, PhotoFileFacts>? WorkspaceFacts { get; set; }
    public PhotoListOptions Options => files.Options;
    private readonly Button importButton;
    private readonly Grid viewport;
    private readonly TextBlock listHeaderSortCaption;

    public ScrollViewer Scroller { get; }
    public Button ImportButton => importButton;
    public void AddBrowserOverview(Control overview) => viewport.Children.Add(overview);
    public Control MediaViewport => viewport;
    public event Action? ImportRequested;
    public event Action<string>? Selected;
    public event Action<string>? Activated;
    public event Action<string>? Toggled;
    public event Action? SelectAllRequested;
    public event Action? ClearSelectionRequested;
    public event Action? RemoveSelectedRequested;
    public event Action<string, Control>? Hovered;
    public event Action? HoverEnded;
    public event Action? MenuClosed;

    public Func<string, IReadOnlyList<Control>>? CreateMediaCommands
    {
        get => files.CreateMediaCommands;
        set => files.CreateMediaCommands = value;
    }

    public DesktopMediaStrip()
    {
        FontFamily = StudioTheme.UiFont;
        files.Selected += id => Selected?.Invoke(id);
        files.Activated += id => Activated?.Invoke(id);
        files.Toggled += id => Toggled?.Invoke(id);
        files.Hovered += (id, anchor) => Hovered?.Invoke(id, anchor);
        files.HoverEnded += () => HoverEnded?.Invoke();
        files.MenuClosed += () => MenuClosed?.Invoke();

        // Top FKFinder file-list header bar
        var title = Label("素材", 13, StudioTheme.InkPrimary, FontWeight.SemiBold);
        title.VerticalAlignment = VerticalAlignment.Center;

        // FKFinder segmented Grid / List view mode toggle
        gridModeButton = CreateViewModeButton("网格视图", "squares-four", () => SetListView(false));
        listModeButton = CreateViewModeButton("列表视图", "list", () => SetListView(true));
        AutomationProperties.SetAutomationId(gridModeButton, "desktop-media-view-grid");
        AutomationProperties.SetAutomationId(listModeButton, "desktop-media-view-list");
        var viewModeTrack = new Border
        {
            Classes = { "fk-segmented-track" },
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                Children = { gridModeButton, listModeButton }
            }
        };

        info = IconActionButton("展开详情面板", "info", () => InfoRequested?.Invoke());
        AutomationProperties.SetAutomationId(info, "desktop-media-details-toggle");

        var add = importButton = IconActionButton("导入图片", "plus", () => ImportRequested?.Invoke());
        AutomationProperties.SetAutomationId(add, "desktop-media-import");

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { viewModeTrack, info, add }
        };
        Grid.SetColumn(actions, 2);

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new("Auto,Auto"),
            VerticalAlignment = VerticalAlignment.Center,
            Children = { title, actions }
        };
        var borderedHeader = new Border
        {
            Classes = { "file-list-header" },
            Child = header
        };

        // FKFinder list-mode column header (visible when List view is active)
        listHeaderSortCaption = new TextBlock
        {
            Text = "名称",
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkMuted,
            VerticalAlignment = VerticalAlignment.Center
        };
        var columnSortBtn = new Button
        {
            Classes = { "ghost", "small" },
            Padding = new Thickness(6, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = listHeaderSortCaption
        };
        columnSortBtn.Click += (_, _) =>
        {
            ChooseOptions(Options with { Sort = PhotoSort.Name, Descending = Options.Sort == PhotoSort.Name && !Options.Descending });
        };
        listColumnHeader = new Border
        {
            Height = 30,
            Padding = new Thickness(32, 0, 10, 0),
            Background = StudioTheme.CardSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            IsVisible = false,
            Child = columnSortBtn
        };
        Grid.SetRow(listColumnHeader, 1);

        // FKFinder empty state
        var emptyIcon = new PhosphorIcon("images")
        {
            Width = 36, Height = 36,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        TextElement.SetForeground(emptyIcon, StudioTheme.InkSubtle);
        emptyTitle.HorizontalAlignment = HorizontalAlignment.Center;
        emptyHint.HorizontalAlignment = HorizontalAlignment.Center;
        emptyHint.TextAlignment = TextAlignment.Center;
        emptyHint.TextWrapping = TextWrapping.Wrap;
        emptyState = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(16),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Children = { emptyIcon, emptyTitle, emptyHint }
        };

        Scroller = new ScrollViewer
        {
            Content = files,
            Padding = new Thickness(8, 8, 8, 8),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        viewport = new Grid
        {
            Background = StudioTheme.CardSurface,
            Children = { Scroller, emptyState }
        };
        Grid.SetRow(viewport, 2);

        // FKFinder bottom status bar
        count.VerticalAlignment = VerticalAlignment.Center;
        count.TextTrimming = TextTrimming.CharacterEllipsis;

        selectAll = IconActionButton("全选素材", "check-square", () => SelectAllRequested?.Invoke());
        clearSelection = IconActionButton("取消勾选", "x", () => ClearSelectionRequested?.Invoke());
        removeSelected = IconActionButton("移除选中素材", "trash", () => RemoveSelectedRequested?.Invoke());
        var footerActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { CreatePhotoViewPicker(), selectAll, clearSelection, removeSelected }
        };
        Grid.SetColumn(footerActions, 1);

        var footerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 6,
            Children = { count, footerActions }
        };
        var footer = new Border
        {
            Classes = { "status-bar" },
            Child = footerGrid
        };
        Grid.SetRow(footer, 3);

        var ordering = new Grid { ColumnDefinitions = new("1.2*,*"), ColumnSpacing = 4, MaxWidth = 235,
            Margin = new Thickness(6, 2), HorizontalAlignment = HorizontalAlignment.Stretch };
        ConfigureSortMenu();
        groupBy.ItemsSource = PhotoListOrdering.Groups.Select(o => o.Label).ToArray();
        AutomationProperties.SetName(groupBy, "分组依据");
        ToolTip.SetTip(groupBy, "分组依据");
        Grid.SetColumn(groupBy,1);
        ordering.Children.Add(sortBy); ordering.Children.Add(groupBy);
        groupBy.SelectionChanged += (_, _) =>
        {
            if (!syncingOptions && groupBy.SelectedIndex >= 0) ChooseOptions(Options with { Group = PhotoListOrdering.Groups[groupBy.SelectedIndex].Key });
        };
        Grid.SetColumn(ordering,1);
        header.Children.Add(ordering);
        header.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 450;
            borderedHeader.Height = narrow ? 72 : 38;
            Grid.SetRow(ordering,narrow ? 1 : 0);
            Grid.SetColumn(ordering,narrow ? 0 : 1);
            Grid.SetColumnSpan(ordering,narrow ? 3 : 1);
            ordering.HorizontalAlignment = narrow ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        };
        var body = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Children = { borderedHeader, listColumnHeader, viewport, footer }
        };
        Content = new Border
        {
            Background = StudioTheme.CardSurface,
            ClipToBounds = true,
            Child = body
        };

        AutomationProperties.SetAutomationId(this, "desktop-media-strip");
        AutomationProperties.SetAutomationId(header, "desktop-media-header");
        AutomationProperties.SetAutomationId(count, "desktop-media-count");
        AutomationProperties.SetAutomationId(Scroller, "desktop-media-scroll");
        AutomationProperties.SetAutomationId(emptyState, "desktop-media-empty");
        AutomationProperties.SetName(files, "素材列表");

        SetOptions(Options);
        UpdateViewModeVisuals();
        Present([], null, _ => null);
    }

    public bool IsListView
    {
        get => files.IsListView;
        set => SetListView(value);
    }

    private void SetListView(bool listView)
    {
        if (listView) photoViewPopup.IsOpen = false;
        files.IsListView = listView;
        photoViewButton.IsVisible = !listView;
        UpdateThumbnailResolution();
        listColumnHeader.IsVisible = listView;
        UpdateViewModeVisuals();
    }

    private void UpdateViewModeVisuals()
    {
        gridModeButton.Classes.Set("active", !files.IsListView);
        listModeButton.Classes.Set("active", files.IsListView);
    }

    public void Present(IReadOnlyList<WMWorkspaceMedia> media, string? currentId, Func<WMWorkspaceMedia, IImage?> thumbnail,
        Func<string, bool>? hasWatermark = null,
        Func<WMWorkspaceMedia, NativePreviewBitmapCache.Lease?>? acquireThumbnail = null)
    {
        var rows = media.Select(m => new DesktopAssetRow(m.Id, m.DisplayName, m.IsSelected, WorkspaceMedia: m, Facts: WorkspaceFacts?.Invoke(m) ?? new PhotoFileFacts(Photo: m.Artifact.Metadata))).ToArray();
        UpdateCounts(rows.Count(r => r.IsSelected), rows.Length);
        files.Present(rows, currentId, row => thumbnail(row.WorkspaceMedia!), hasWatermark,
            acquireThumbnail is null ? null : row => acquireThumbnail(row.WorkspaceMedia!));
    }

    public void PresentGallery(IReadOnlyList<DesktopAssetRow> rows, string? currentId,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load, Func<string, bool> hasWatermark, IReadOnlySet<string> selection)
    {
        UpdateCounts(selection.Count, rows.Count);
        files.Present(rows, currentId, _ => null, hasWatermark, load: load, selection: selection.Contains);
    }

    public void SetEmptyMessage(string title, string hint)
    {
        emptyTitle.Text = title;
        emptyHint.Text = hint;
    }

    private void UpdateCounts(int selection, int total)
    {
        count.Text = selection == 0 ? $"共 {total} 张" : $"{total} 张 · 已选 {selection}";
        selectAll.IsEnabled = selection < total;
        clearSelection.IsEnabled = removeSelected.IsEnabled = selection > 0;

        emptyState.IsVisible = total == 0;

    }

    public void CloseMenus()
    {
        photoViewPopup.IsOpen = false;
        CommitAppearance();
        files.CloseMenus();
    }
    public void ClearThumbnails() => files.ClearThumbnails();

    private void ConfigureSortMenu()
    {
        var menu = new ContextMenu { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var (key,label) in PhotoListOrdering.Sorts)
        {
            var item = new MenuItem { Header = label, ToggleType = MenuItemToggleType.Radio, GroupName = "sort" };
            item.Click += (_, _) => ChooseOptions(Options with { Sort = key, Seed = key == PhotoSort.Random ? Random.Shared.Next() : Options.Seed });
            sortItems.Add(key,item); menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        ascending.Click += (_, _) => ChooseOptions(Options with { Descending = false });
        descending.Click += (_, _) => ChooseOptions(Options with { Descending = true });
        menu.Items.Add(ascending); menu.Items.Add(descending);
        sortBy.ContextMenu = menu;
        sortBy.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
            Children = { sortIcon, sortCaption, new PhosphorIcon("caret-down") { Width = 10, Height = 10 } } };
        sortBy.Click += (_, _) => { if (menu.IsOpen) menu.Close(); else menu.Open(sortBy); };
        AutomationProperties.SetName(sortBy, "排序依据");
        ToolTip.SetTip(sortBy, "排序依据和方向");
    }

    private void ChooseOptions(PhotoListOptions value)
    {
        SetOptions(value);
        OptionsChanged?.Invoke(value);
    }

    public void SetOptions(PhotoListOptions value)
    {
        files.SetOptions(value);
        syncingOptions = true;
        try
        {
            foreach (var (key, item) in sortItems) item.IsChecked = key == value.Sort;
            ascending.IsChecked = !value.Descending; descending.IsChecked = value.Descending;
            sortCaption.Text = PhotoListOrdering.Sorts.First(o => o.Key == value.Sort).Label;
            sortIcon.Content = new PhosphorIcon(value.Descending ? "arrow-down" : "arrow-up") { Width = 14, Height = 14 };
            AutomationProperties.SetHelpText(sortBy, $"{sortCaption.Text} · {(value.Descending ? "降序" : "升序")}");
            groupBy.SelectedIndex = Array.FindIndex(PhotoListOrdering.Groups, o => o.Key == value.Group);
            listHeaderSortCaption.Text = value.Sort == PhotoSort.Name ? value.Descending ? "名称 ↓" : "名称 ↑" : "名称";
        }
        finally { syncingOptions = false; }
    }

    public void SetInfoVisible(bool visible)
    {
        var label = visible ? "收起详情面板" : "展开详情面板";
        AutomationProperties.SetName(info, label);
        ToolTip.SetTip(info, label);
        info.Foreground = visible ? StudioTheme.Accent : StudioTheme.InkSecondary;
        info.Background = visible ? StudioTheme.AccentSoft : Brushes.Transparent;
    }

    private static Button CreateViewModeButton(string name, string iconName, Action action)
    {
        var icon = new PhosphorIcon(iconName) { Width = 14, Height = 14 };
        var button = new Button
        {
            Content = icon,
            Classes = { "segment-btn" }
        };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    private static Button IconActionButton(string name, string iconName, Action action)
    {
        var symbol = new PhosphorIcon(iconName) { Width = 15, Height = 15 };
        var button = new Button
        {
            Content = symbol,
            Classes = { "icon-action" }
        };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock Label(string value, double size, IBrush color, FontWeight weight = FontWeight.Normal) =>
        new() { Text = value, FontFamily = StudioTheme.UiFont, FontSize = size, FontWeight = weight, Foreground = color };
}
