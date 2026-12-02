using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

public sealed record DesktopAssetRow(string Id, string DisplayName, bool IsSelected, string? ThumbnailKey = null,
    WMWorkspaceMedia? WorkspaceMedia = null, string? SourceFolder = null, bool Imported = false)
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
public sealed class DesktopMediaStrip : UserControl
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
    private readonly Button sortName;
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

        sortName = IconActionButton("按文件名排序", "caret-up-down", () =>
        {
            files.SortByName();
            RefreshNameSort();
        });
        AutomationProperties.SetAutomationId(sortName, "desktop-media-name-sort");

        var add = importButton = IconActionButton("导入图片", "plus", () => ImportRequested?.Invoke());
        AutomationProperties.SetAutomationId(add, "desktop-media-import");

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { viewModeTrack, sortName, add }
        };
        Grid.SetColumn(actions, 1);

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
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
            files.SortByName();
            RefreshNameSort();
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
            Children = { selectAll, clearSelection, removeSelected }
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

        RefreshNameSort();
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
        files.IsListView = listView;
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
        var rows = media.Select(m => new DesktopAssetRow(m.Id, m.DisplayName, m.IsSelected, WorkspaceMedia: m)).ToArray();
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
        sortName.IsEnabled = total > 1;
        emptyState.IsVisible = total == 0;

    }

    public void CloseMenus() => files.CloseMenus();
    public void ClearThumbnails() => files.ClearThumbnails();

    private void RefreshNameSort()
    {
        var icon = new PhosphorIcon(files.SortAscending switch
        {
            true => "caret-up",
            false => "caret-down",
            null => "caret-up-down"
        }) { Width = 14, Height = 14 };
        TextElement.SetForeground(icon, files.SortAscending.HasValue ? StudioTheme.Accent : StudioTheme.InkMuted);
        sortName.Content = icon;
        listHeaderSortCaption.Text = files.SortAscending switch
        {
            true => "名称 ↑",
            false => "名称 ↓",
            null => "名称"
        };
        AutomationProperties.SetHelpText(sortName, files.SortAscending switch
        {
            true => "名称升序",
            false => "名称降序",
            null => "导入顺序"
        });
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
