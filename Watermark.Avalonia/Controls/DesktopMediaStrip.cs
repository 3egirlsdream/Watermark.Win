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
    WMWorkspaceMedia? WorkspaceMedia = null, string? SourceFolder = null, bool Imported = false, PhotoFileFacts? Facts = null, bool External = false, bool Offline = false)
{
    public string FileType => Path.GetExtension(DisplayName).TrimStart('.').ToUpperInvariant();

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

/// <summary>FKFinder-styled persistent file browser with Grid/List view toggle, adaptive status bar.</summary>
public sealed partial class DesktopMediaStrip : UserControl
{
    private readonly DesktopAssetFileList files = new();
    private readonly TextBlock count = Label("0 张", 11, StudioTheme.InkMuted);
    private readonly TextBlock emptyTitle = Label("暂无素材", 13, StudioTheme.InkSecondary, FontWeight.SemiBold);
    private readonly TextBlock emptyHint = Label("将图片拖到这里，或点击底部导入按钮。", 11, StudioTheme.InkMuted);
    private readonly StackPanel emptyState;
    private readonly DesktopPhotoListHeader listColumnHeader;
    private readonly Button gridModeButton;
    private readonly Button listModeButton;
    private readonly Button selectAll;
    private readonly Button clearSelection;
    private readonly Button removeSelected;
    private readonly Button sortBy = new() { Classes = { "secondary", "compact" }, Height = 28, MinHeight = 28, MinWidth = 0, Padding = new Thickness(8, 0) };
    private readonly TextBlock sortCaption = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl sortIcon = new() { Width = 14, Height = 14 };
    private readonly NativeSelect groupBy = new() { MinWidth = 0, Height = 28, MinHeight = 28, FitPopupToOptions = true };
    private readonly Button info;
    private bool infoVisible;
    private bool syncingOptions;
    public event Action<PhotoListOptions>? OptionsChanged;
    public event Action? InfoRequested;
    public Func<WMWorkspaceMedia, PhotoFileFacts>? WorkspaceFacts { get; set; }
    public PhotoListOptions Options => files.Options;
    private readonly Button importButton;
    private readonly Grid viewport;
    private readonly Button clearColumnFilters;
    public event Action<PhotoListColumnLayout>? ColumnLayoutChanged;
    public event Action<PhotoListColumnFilters>? ColumnFiltersChanged;

    public bool ShowGalleryColumns
    {
        get => files.ShowFileColumns;
        set
        {
            if (files.ShowFileColumns == value) return;
            listColumnHeader.ResetInteraction();
            files.SetFileColumns(value);
        }
    }

    public PhotoFilter Filter => files.Filter;
    public IReadOnlyList<DesktopAssetRow> VisibleRows => files.VisibleRows;
    public IEnumerable<DesktopAssetRow> SelectedVisibleRows => files.VisibleRows.Where(files.RowSelected);
    public bool HasActiveFilters => files.HasActiveFilters;
    public bool InFilter(string id) => !HasActiveFilters || files.ContainsVisibleId(id);
    public Func<IEnumerable<string>>? AvailableTags { get; set; }
    public event Action? FilterChanged;
    public event Action? FilterPanelOpened;

    public ScrollViewer Scroller { get; }
    public bool ExternalReadOnly
    {
        get => !importButton.IsEnabled;
        set { importButton.IsEnabled = !value; removeSelected.IsEnabled = !value && clearSelection.IsEnabled; }
    }
    public Button ImportButton => importButton;
    public void AddBrowserOverview(Control overview) => viewport.Children.Add(overview);
    public Control MediaViewport => viewport;
    public event Action? ImportRequested;
    public event Action<string>? Selected;
    public event Action<string>? Activated;
    public event Action<string>? Toggled;
    public event Action<string[]>? BoxSelected
    {
        add => files.BoxSelected += value;
        remove => files.BoxSelected -= value;
    }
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

        importButton = IconActionButton("导入图片", "plus", () =>
        {
            morePopup.IsOpen = false;
            ImportRequested?.Invoke();
        });
        AutomationProperties.SetAutomationId(importButton, "desktop-media-import");

        listColumnHeader = new DesktopPhotoListHeader(files) { IsVisible = false };
        listColumnHeader.SortRequested += sort =>
            ChooseOptions(Options with { Sort = sort, Descending = Options.Sort == sort && !Options.Descending });
        listColumnHeader.SelectionRequested += selected =>
        {
            if (selected) SelectAllRequested?.Invoke();
            else ClearSelectionRequested?.Invoke();
        };
        listColumnHeader.LayoutCommitted += layout => ColumnLayoutChanged?.Invoke(layout);
        listColumnHeader.FiltersChanged += filter =>
        {
            if (filter == files.ColumnFilters) return;
            files.SetColumnFilters(filter);
            ColumnFiltersChanged?.Invoke(filter);
            listColumnHeader.UpdateFilters();
            RefreshCounts();
            FilterChanged?.Invoke();
        };
        clearColumnFilters = listColumnHeader.ClearFiltersButton();

        // FKFinder empty state
        var emptyIcon = new PhosphorIcon("images", "light")
        {
            Width = 26, Height = 26,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        TextElement.SetForeground(emptyIcon, StudioTheme.InkMuted);
        var emptyMedallion = new Border
        {
            Width = 56, Height = 56,
            CornerRadius = new CornerRadius(14),
            Background = StudioTheme.SubtleSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 4),
            Child = emptyIcon
        };
        emptyTitle.FontSize = 14;
        emptyTitle.Foreground = StudioTheme.InkPrimary;
        emptyTitle.HorizontalAlignment = HorizontalAlignment.Center;
        emptyHint.FontSize = 12;
        emptyHint.LineHeight = 18;
        emptyHint.MaxWidth = 280;
        emptyHint.HorizontalAlignment = HorizontalAlignment.Center;
        emptyHint.TextAlignment = TextAlignment.Center;
        emptyHint.TextWrapping = TextWrapping.Wrap;
        emptyState = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(20),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { emptyMedallion, emptyTitle, emptyHint, clearColumnFilters }
        };

        Scroller = new ScrollViewer
        {
            Content = files,
            Padding = new Thickness(8, 8, 8, 8),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        if (OperatingSystem.IsWindows()) Scroller.Classes.Add("desktop-media-scroll");
        viewport = new Grid
        {
            Background = StudioTheme.CardSurface,
            Children = { Scroller, emptyState }
        };
        Grid.SetRow(viewport, 1);

        // FKFinder bottom status bar
        count.VerticalAlignment = VerticalAlignment.Center;
        count.TextTrimming = TextTrimming.CharacterEllipsis;

        selectAll = IconActionButton("全选素材", "check-square", () => SelectAllRequested?.Invoke());
        clearSelection = IconActionButton("取消勾选", "x", () => ClearSelectionRequested?.Invoke());
        removeSelected = IconActionButton("移除选中素材", "trash", () => RemoveSelectedRequested?.Invoke());
        ConfigureSortMenu();
        groupBy.ItemsSource = PhotoListOrdering.Groups.Select(o => o.Label).ToArray();
        AutomationProperties.SetName(groupBy, "分组依据");
        ToolTip.SetTip(groupBy, "分组依据");
        groupBy.SelectionChanged += (_, _) =>
        {
            if (!syncingOptions && groupBy.SelectedIndex >= 0) ChooseOptions(Options with { Group = PhotoListOrdering.Groups[groupBy.SelectedIndex].Key });
        };
        var footer = CreateStatusBar(viewModeTrack);
        Grid.SetRow(footer, 2);
        var body = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Children = { listColumnHeader, viewport, footer }
        };
        Content = new Border
        {
            Background = StudioTheme.CardSurface,
            ClipToBounds = true,
            Child = body
        };

        AutomationProperties.SetAutomationId(this, "desktop-media-strip");
        AutomationProperties.SetAutomationId(footer, "desktop-media-status");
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
        var changed = listView != files.IsListView;
        if (changed)
        {
            CommitAppearance();
            listColumnHeader.ResetInteraction();
        }
        if (listView) photoViewPopup.IsOpen = false;
        files.IsListView = listView;
        Scroller.HorizontalScrollBarVisibility = listView ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        var pad = Bounds.Width < 390 ? 12 : 16;
        UpdateStatusLayout(Bounds.Width - pad);
        UpdateThumbnailResolution();
        listColumnHeader.IsVisible = listView;
        UpdateViewModeVisuals();
        if (changed)
        {
            RefreshCounts();
            if (files.ColumnFilters.IsActive) FilterChanged?.Invoke();
        }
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
        var rows = WorkspaceRows(media);
        files.Present(rows, currentId, row => thumbnail(row.WorkspaceMedia!), hasWatermark,
            acquireThumbnail is null ? null : row => acquireThumbnail(row.WorkspaceMedia!));
        UpdateCounts(media.Count(m => m.IsSelected), media.Count);
        RefreshOpenFilterPanel();
    }

    public void PresentWorkspace(IReadOnlyList<WMWorkspaceMedia> media, string? currentId,
        IReadOnlyDictionary<string, string?> previewUrls, Func<string, bool> hasWatermark,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load,
        Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?> cached)
    {
        files.Present(WorkspaceRows(media, previewUrls), currentId, _ => null, hasWatermark, cached, load);
        UpdateCounts(media.Count(m => m.IsSelected), media.Count);
        RefreshOpenFilterPanel();
    }

    private DesktopAssetRow[] WorkspaceRows(IReadOnlyList<WMWorkspaceMedia> media,
        IReadOnlyDictionary<string, string?>? previewUrls = null)
    {
        var rows = media.Select(m => new DesktopAssetRow(m.Id, m.DisplayName, m.IsSelected,
            previewUrls?.GetValueOrDefault(m.Id), WorkspaceMedia: m,
            Facts: WorkspaceFacts?.Invoke(m) ?? new PhotoFileFacts(Photo: m.Artifact.Metadata))).ToArray();
        return rows;
    }

    public void PresentGallery(IReadOnlyList<DesktopAssetRow> rows, string? currentId,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load, Func<string, bool> hasWatermark, IReadOnlySet<string> selection) =>
        PresentGallery(rows, currentId, load, hasWatermark, selection, cached: null);

    public void PresentGallery(IReadOnlyList<DesktopAssetRow> rows, string? currentId,
        Func<DesktopAssetRow, CancellationToken, Task<NativePreviewBitmapCache.Lease?>> load, Func<string, bool> hasWatermark,
        IReadOnlySet<string> selection, Func<DesktopAssetRow, NativePreviewBitmapCache.Lease?>? cached)
    {
        files.Present(rows, currentId, _ => null, hasWatermark, cached, load, selection.Contains);
        UpdateCounts(selection.Count, rows.Count);
        RefreshOpenFilterPanel();
    }

    private string sourceEmptyTitle = "暂无素材";
    private string sourceEmptyHint = "将图片拖到这里，或点击底部导入按钮。";

    public void SetEmptyMessage(string title, string hint)
    {
        sourceEmptyTitle = title;
        sourceEmptyHint = hint;
    }

    private void RefreshCounts() => UpdateCounts(files.SourceRows.Count(files.RowSelected), files.SourceRows.Count);

    private void UpdateCounts(int selection, int total)
    {
        var filtered = HasActiveFilters;
        var visible = files.VisibleRows.Count;
        if (filtered) selection = files.VisibleRows.Count(files.RowSelected);
        var summary = filtered ? $"{visible} / {total} 张" : selection == 0 ? $"共 {total} 张" : $"{total} 张";
        count.Text = selection == 0 ? summary : $"{summary} · 已选 {selection}";
        ToolTip.SetTip(count, count.Text);
        selectAll.IsEnabled = selection < visible;
        listColumnHeader.UpdateSelection(selection, visible);
        listColumnHeader.RefreshFilterPopup();
        clearSelection.IsEnabled = selection > 0;
        removeSelected.IsEnabled = !ExternalReadOnly && selection > 0;
        var noMatches = filtered && total > 0 && visible == 0;
        emptyTitle.Text = noMatches ? "没有符合条件的图片" : sourceEmptyTitle;
        var columnFiltered = IsListView && files.ColumnFilters.IsActive;
        emptyHint.Text = noMatches ? columnFiltered ? "调整列头筛选条件，或清除列筛选。" : "打开底部筛选面板，调整或清除条件。" : sourceEmptyHint;
        clearColumnFilters.IsVisible = noMatches && columnFiltered;
        emptyState.IsVisible = visible == 0;
    }

    public void CloseMenus()
    {
        listColumnHeader.ResetInteraction();
        filterPopup.IsOpen = false;
        morePopup.IsOpen = false;
        sortBy.ContextMenu?.Close();
        groupBy.IsDropDownOpen = false;
        photoViewPopup.IsOpen = false;
        CommitAppearance();
        files.CloseMenus();
    }
    public void ClearThumbnails() => files.ClearThumbnails();

    private void ConfigureSortMenu()
    {
        var menu = new ContextMenu { Placement = PlacementMode.BottomEdgeAlignedLeft };
        ConfigureMenu(sortBy, menu, SortCommands);
        sortBy.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
            Children = { sortIcon, sortCaption, new PhosphorIcon("caret-down") { Width = 10, Height = 10 } } };
        AutomationProperties.SetName(sortBy, "排序依据");
        ToolTip.SetTip(sortBy, "排序依据和方向");
    }

    private static void ConfigureMenu(Button button, ContextMenu menu, Func<Control[]> commands)
    {
        menu.ItemsSource = commands();
        button.ContextMenu = menu;
        menu.Opening += (_, _) => menu.ItemsSource = commands();
        button.Click += (_, _) =>
        {
            if (menu.IsOpen) { menu.Close(); return; }
            menu.ItemsSource = commands();
            menu.Open(button);
        };
    }

    private Control[] SortCommands()
    {
        var commands = new List<Control>();
        foreach (var (key, label) in PhotoListOrdering.Sorts)
            commands.Add(Choice("sort", label, key == Options.Sort, () => ChooseOptions(Options with
            {
                Sort = key, Seed = key == PhotoSort.Random ? Random.Shared.Next() : Options.Seed
            })));
        commands.Add(new Separator());
        commands.Add(Choice("direction", "升序", !Options.Descending, () => ChooseOptions(Options with { Descending = false })));
        commands.Add(Choice("direction", "降序", Options.Descending, () => ChooseOptions(Options with { Descending = true })));
        return commands.ToArray();
    }

    private static MenuItem Choice(string group, string label, bool selected, Action action)
    {
        var item = new MenuItem { Header = label, ToggleType = MenuItemToggleType.Radio, GroupName = group, IsChecked = selected };
        item.Click += (_, _) => action();
        return item;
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
            sortCaption.Text = PhotoListOrdering.Sorts.First(o => o.Key == value.Sort).Label;
            sortIcon.Content = new PhosphorIcon(value.Descending ? "arrow-down" : "arrow-up") { Width = 14, Height = 14 };
            AutomationProperties.SetHelpText(sortBy, $"{sortCaption.Text} · {(value.Descending ? "降序" : "升序")}");
            groupBy.SelectedIndex = Array.FindIndex(PhotoListOrdering.Groups, o => o.Key == value.Group);
            listColumnHeader.UpdateSort();
        }
        finally { syncingOptions = false; }
    }

    public void SetColumnPreferences(PhotoListColumnPreferences preferences, PhotoListOptions defaultOrdering)
    {
        listColumnHeader.ResetInteraction();
        files.SetColumnLayout(preferences.Layout ?? new());
        files.SetColumnFilters(preferences.Filters ?? new());
        SetOptions(preferences.Ordering ?? defaultOrdering);
        listColumnHeader.UpdateFilters();
        RefreshCounts();
    }

    public void SetInfoVisible(bool visible)
    {
        infoVisible = visible;
        UpdateInfoButtonVisual();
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

    private static Button IconActionButton(string name, string iconName, Action? action = null)
    {
        var symbol = new PhosphorIcon(iconName) { Width = 15, Height = 15 };
        var button = new Button
        {
            Content = symbol,
            Classes = { "icon-action" }
        };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        if (action is not null) button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock Label(string value, double size, IBrush color, FontWeight weight = FontWeight.Normal) =>
        new() { Text = value, FontFamily = StudioTheme.UiFont, FontSize = size, FontWeight = weight, Foreground = color };
}
