using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

/// <summary>FKFinder-style file column controls sharing the virtual list's measured widths and scroll offset.</summary>
internal sealed class DesktopPhotoListHeader : Border
{
    private const double HeaderHeight = 30;
    private readonly DesktopAssetFileList files;
    private readonly Grid cells = new() { Height = HeaderHeight - 1 };
    private readonly Grid content;
    private readonly CheckBox selectAll = new()
    {
        Width = 22, Height = 22, MinWidth = 0, MinHeight = 0, Padding = default, FocusAdorner = null, IsThreeState = true,
        Template = DesktopAssetFileList.SelectionTemplate(), Classes = { "desktop-media-selection" },
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Button columnMenu;
    private readonly Grid[] columnCells = new Grid[4];
    private readonly Button[] sortButtons = new Button[4];
    private readonly Button[] filterButtons = new Button[4];
    private readonly ContentControl[] sortIcons = new ContentControl[4];
    private readonly ContentControl[] filterIcons = new ContentControl[4];
    private readonly Popup popup = new()
    {
        Placement = PlacementMode.BottomEdgeAlignedRight, IsLightDismissEnabled = true,
        ShouldUseOverlayLayer = true, OverlayDismissEventPassThrough = true,
        WindowManagerAddShadowHint = false
    };
    private readonly StackPanel popupBody = new() { Spacing = 4 };
    private readonly StackPanel filterChoices = new();
    private readonly StackPanel filterPanel = new() { Spacing = 4 };
    private readonly TextBlock filterCount = Caption("");
    private readonly Button clearFilter = HeaderButton(0, "清除");
    private readonly TextBox nameQuery = new() { Watermark = "查找文件名" };
    private PhotoListColumn? openFilter;
    private bool updatingPopup;
    private bool? selectionState;
    private bool syncingSelection;
    private PhotoListWidths appliedWidths;
    private ResizeGesture? resizing;

    private sealed record ResizeGesture(PhotoListColumn Column, Border Handle, IPointer Pointer,
        double StartX, double StartWidth, PhotoListColumnLayout Original);

    internal event Action<PhotoSort>? SortRequested;
    internal event Action<bool>? SelectionRequested;
    internal event Action<PhotoListColumnLayout>? LayoutCommitted;
    internal event Action<PhotoListColumnFilters>? FiltersChanged;

    public DesktopPhotoListHeader(DesktopAssetFileList files)
    {
        this.files = files;
        Height = HeaderHeight;
        Background = StudioTheme.PanelSurface;
        BorderBrush = StudioTheme.Border;
        BorderThickness = new Thickness(0, 0, 0, 1);
        ClipToBounds = true;
        AutomationProperties.SetAutomationId(this, "desktop-media-column-header");

        cells.ColumnDefinitions.Add(new ColumnDefinition(PhotoListColumnLayout.SelectionWidth, GridUnitType.Pixel));
        cells.Children.Add(selectAll);
        AutomationProperties.SetAutomationId(selectAll, "desktop-media-column-select-all");
        selectAll.IsCheckedChanged += (_, _) =>
        {
            if (syncingSelection) return;
            // The selection model remains authoritative while the existing command updates it.
            RestoreSelectionState();
            SelectionRequested?.Invoke(selectionState != true);
        };

        foreach (var column in PhotoListColumnLayout.Columns)
        {
            cells.ColumnDefinitions.Add(new ColumnDefinition(0, GridUnitType.Pixel));
            var index = (int)column;
            var sortIcon = sortIcons[index] = new ContentControl { Width = 12, Height = 12, VerticalAlignment = VerticalAlignment.Center };
            var sortGrid = new Grid
            {
                ColumnDefinitions = new("Auto,Auto"), Children = { Caption(Label(column)), sortIcon }
            };
            Grid.SetColumn(sortIcon, 1);
            sortIcon.Margin = new Thickness(4, 0, 0, 0);
            sortIcon.Width = 16;
            var sort = sortButtons[index] = HeaderButton(0, sortGrid);
            sort.HorizontalContentAlignment = HorizontalAlignment.Left;
            sort.Padding = new Thickness(column == PhotoListColumn.Name ? PhotoListColumnLayout.NameInset : 8, 0, 2, 0);
            sort.Click += (_, _) => SortRequested?.Invoke(Sort(column));
            AutomationProperties.SetAutomationId(sort, $"desktop-media-column-sort-{column}");

            var filterIcon = filterIcons[index] = new ContentControl { Width = 12, Height = 12 };
            var filter = filterButtons[index] = HeaderButton(20, filterIcon);
            filter.Click += (_, _) => ShowFilter(column, filter);
            AutomationProperties.SetAutomationId(filter, $"desktop-media-column-filter-{column}");
            Grid.SetColumn(filter, 1);

            var handle = CreateResizeHandle(column);
            Grid.SetColumn(handle, 2);
            var cell = columnCells[index] = new Grid
            {
                ColumnDefinitions = new("*,20,8"), ClipToBounds = true,
                Children = { sort, filter, handle }
            };
            Grid.SetColumn(cell, index + 1);
            cells.Children.Add(cell);
        }

        columnMenu = HeaderButton(PhotoListColumnLayout.MenuWidth, Icon("columns", 15, StudioTheme.InkMuted));
        SetTip(columnMenu, "显示或隐藏文件列");
        AutomationProperties.SetAutomationId(columnMenu, "desktop-media-column-menu");
        columnMenu.Click += (_, _) => ShowColumns();
        Grid.SetColumn(columnMenu, 1);
        var visibleCells = new Canvas { ClipToBounds = true, Children = { cells } };
        content = new Grid
        {
            ColumnDefinitions = new("*,28"), HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(8, 0, 0, 0), Children = { visibleCells, columnMenu, popup }
        };
        Child = content;
        files.ScrollInvalidated += (_, _) => SyncGeometry();
        SyncGeometry();
        UpdateSort();
        UpdateFilters();
        UpdateSelection(0, 0);
        nameQuery.TextChanged += (_, _) =>
        {
            if (!updatingPopup && openFilter == PhotoListColumn.Name)
                FiltersChanged?.Invoke(files.ColumnFilters with { FileName = nameQuery.Text ?? "" });
        };
        clearFilter.Click += (_, _) =>
        {
            if (openFilter is { } column) FiltersChanged?.Invoke(files.ColumnFilters.Clear(column));
        };
        var done = HeaderButton(48, "完成");
        done.Click += (_, _) => ClosePopup();
        clearFilter.Width = 48;
        var footer = new Grid { ColumnDefinitions = new("*,Auto,Auto"), Children = { filterCount, clearFilter, done } };
        Grid.SetColumn(clearFilter, 1);
        Grid.SetColumn(done, 2);
        filterPanel.Children.Add(nameQuery);
        filterPanel.Children.Add(new ScrollViewer
        {
            MaxHeight = 260, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = filterChoices
        });
        filterPanel.Children.Add(footer);
        popup.Closed += (_, _) => { if (!popup.IsOpen) openFilter = null; };
    }

    internal void ClosePopup() => popup.IsOpen = false;

    internal void ResetInteraction()
    {
        CancelResize();
        ClosePopup();
        SyncGeometry();
    }

    private void SyncGeometry()
    {
        content.Width = files.Viewport.Width;
        Canvas.SetLeft(cells, -files.Offset.X);
        var widths = files.EffectiveColumns;
        if (appliedWidths == widths) return;
        appliedWidths = widths;
        cells.Width = PhotoListColumnLayout.SelectionWidth + widths.Total;
        foreach (var column in PhotoListColumnLayout.Columns)
        {
            var index = (int)column;
            cells.ColumnDefinitions[index + 1].Width = new GridLength(widths[column]);
            columnCells[index].IsVisible = widths[column] > 0;
        }
    }

    internal void UpdateSelection(int selected, int total)
    {
        selectionState = total > 0 && selected == total ? true : selected > 0 ? null : false;
        RestoreSelectionState();
        selectAll.IsEnabled = total > 0;
        SetTip(selectAll, selectionState == true ? "取消全选" : "全选当前列表");
    }

    private void RestoreSelectionState()
    {
        syncingSelection = true;
        selectAll.IsChecked = selectionState;
        syncingSelection = false;
    }

    internal void UpdateSort()
    {
        foreach (var column in PhotoListColumnLayout.Columns)
        {
            var index = (int)column;
            var active = files.Options.Sort == Sort(column);
            sortIcons[index].Content = Icon(active ? files.Options.Descending ? "arrow-down" : "arrow-up" : "caret-up-down",
                12, active ? StudioTheme.Accent : StudioTheme.InkMuted);
            sortIcons[index].Opacity = active ? 1 : .55;
            SetTip(sortButtons[index], active
                ? $"{Label(column)} · {(files.Options.Descending ? "降序" : "升序")}，点击切换"
                : $"按{Label(column)}升序排列");
        }
    }

    internal void UpdateFilters()
    {
        foreach (var column in PhotoListColumnLayout.Columns)
        {
            var index = (int)column;
            var active = files.ColumnFilters.IsFiltered(column);
            filterIcons[index].Content = Icon(active ? "funnel" : "caret-down", 12, active ? StudioTheme.Accent : StudioTheme.InkMuted);
            SetTip(filterButtons[index], $"筛选{Label(column)}{(active ? " · 已启用" : "")}");
        }
    }

    internal void RefreshFilterPopup()
    {
        if (popup.IsOpen && openFilter is { } open) RefreshFilterOptions(open);
    }

    private Border CreateResizeHandle(PhotoListColumn column)
    {
        var handle = new Border
        {
            Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeWestEast),
            Child = new Border
            {
                Width = 1, Height = 15, Background = StudioTheme.BorderStrong, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        ToolTip.SetTip(handle, "拖动调整列宽，双击恢复默认");
        AutomationProperties.SetAutomationId(handle, $"desktop-media-column-resize-{column}");
        handle.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(handle).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;
            CancelResize();
            if (e.ClickCount == 2)
            {
                Commit(files.ColumnLayout.Resize(column, null));
            }
            else
            {
                resizing = new(column, handle, e.Pointer, e.GetPosition(this).X, files.EffectiveColumns[column], files.ColumnLayout);
                e.Pointer.Capture(handle);
            }
            e.Handled = true;
        };
        handle.PointerMoved += (_, e) =>
        {
            if (resizing is not { } drag || drag.Pointer != e.Pointer) return;
            if (!e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed) CancelResize();
            else PreviewResize(drag, e.GetPosition(this).X);
            e.Handled = true;
        };
        handle.PointerReleased += (_, e) =>
        {
            if (resizing is not { } drag || drag.Pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
            PreviewResize(drag, e.GetPosition(this).X);
            resizing = null;
            e.Pointer.Capture(null);
            if (files.ColumnLayout != drag.Original) LayoutCommitted?.Invoke(files.ColumnLayout);
            e.Handled = true;
        };
        handle.PointerCaptureLost += (_, _) => CancelResize();
        return handle;
    }

    private void PreviewResize(ResizeGesture drag, double x)
    {
        var delta = x - drag.StartX;
        files.SetColumnLayout(Math.Abs(delta) < 1 ? drag.Original :
            drag.Original.Resize(drag.Column, PhotoListColumnLayout.ClampWidth(drag.Column, drag.StartWidth + delta)));
    }

    private void CancelResize()
    {
        if (resizing is not { } drag) return;
        resizing = null;
        files.SetColumnLayout(drag.Original);
        if (drag.Pointer.Captured == drag.Handle) drag.Pointer.Capture(null);
    }

    private void Commit(PhotoListColumnLayout layout)
    {
        if (layout == files.ColumnLayout) return;
        files.SetColumnLayout(layout);
        LayoutCommitted?.Invoke(layout);
    }

    private void ShowColumns()
    {
        if (ToggleClosed(columnMenu)) return;
        PreparePopup("列表列");
        foreach (var column in PhotoListColumnLayout.Columns.Skip(1))
        {
            var check = new CheckBox { Content = Label(column), IsChecked = files.ColumnLayout.IsVisible(column, files.ShowFileColumns) };
            AutomationProperties.SetAutomationId(check, $"desktop-media-column-visible-{column}");
            check.IsCheckedChanged += (_, _) => Commit(files.ColumnLayout.SetVisible(column, check.IsChecked == true, files.ShowFileColumns));
            popupBody.Children.Add(check);
        }
        var reset = HeaderButton(0, "恢复默认列布局");
        reset.Click += (_, _) => { ClosePopup(); Commit(new()); };
        popupBody.Children.Add(reset);
        if (files.ColumnFilters.IsActive) popupBody.Children.Add(ClearFiltersButton());
        OpenPopup(columnMenu);
    }

    internal Button ClearFiltersButton()
    {
        var clear = HeaderButton(0, "清除列筛选");
        clear.Click += (_, _) => { ClosePopup(); FiltersChanged?.Invoke(new()); };
        return clear;
    }

    private void ShowFilter(PhotoListColumn column, Button anchor)
    {
        if (ToggleClosed(anchor)) return;
        PreparePopup($"筛选{Label(column)}");
        openFilter = column;
        nameQuery.IsVisible = column == PhotoListColumn.Name;
        popupBody.Children.Add(filterPanel);
        RefreshFilterOptions(column);
        OpenPopup(anchor);
    }

    private void RefreshFilterOptions(PhotoListColumn column)
    {
        var filters = files.ColumnFilters;
        var options = filters.Options(files.SourceRows, files.Filter, column);
        updatingPopup = true;
        try
        {
            if (column == PhotoListColumn.Name && nameQuery.Text != filters.FileName) nameQuery.Text = filters.FileName;
            if (!filterChoices.Children.OfType<CheckBox>().Select(check => (string)check.Tag!)
                .SequenceEqual(options.Select(option => option.Key)))
            {
                filterChoices.Children.Clear();
                foreach (var (key, _) in options)
                {
                    var check = new CheckBox { Tag = key, MinHeight = 25, Padding = new Thickness(4, 0) };
                    check.IsCheckedChanged += (_, _) =>
                    {
                        if (!updatingPopup) FiltersChanged?.Invoke(files.ColumnFilters.Set(column, key, check.IsChecked == true));
                    };
                    filterChoices.Children.Add(check);
                }
            }
            var selected = filters.Selection(column);
            for (var index = 0; index < options.Length; index++)
            {
                var (key, count) = options[index];
                var check = (CheckBox)filterChoices.Children[index];
                check.Content = $"{key}  ({count:N0})";
                check.IsChecked = selected.Contains(key);
            }
            clearFilter.IsEnabled = filters.IsFiltered(column);
            filterCount.Text = $"显示 {files.VisibleRows.Count:N0} 项";
        }
        finally { updatingPopup = false; }
    }

    private bool ToggleClosed(Button anchor)
    {
        var same = popup.IsOpen && popup.PlacementTarget == anchor;
        ClosePopup();
        return same;
    }

    private void PreparePopup(string title)
    {
        popupBody.Children.Clear();
        filterChoices.Children.Clear();
        popupBody.Children.Add(Caption(title));
    }

    private void OpenPopup(Button anchor)
    {
        if (popup.Child is null)
        {
            var surface = new Border { Classes = { "context-submenu-surface" }, Width = 244, Padding = new Thickness(8), Child = popupBody };
            surface.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                var target = popup.PlacementTarget;
                ClosePopup();
                target?.Focus();
                e.Handled = true;
            };
            popup.Child = surface;
        }
        popup.PlacementTarget = anchor;
        popup.OverlayInputPassThroughElement = anchor;
        popup.IsOpen = true;
        if (openFilter == PhotoListColumn.Name) nameQuery.Focus();
        else popupBody.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault()?.Focus();
    }

    private static Button HeaderButton(double width, object content) => new()
    {
        Content = content, Width = width > 0 ? width : double.NaN, Height = 26, MinWidth = 0, MinHeight = 0,
        Padding = default, Classes = { "ghost" },
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch
    };

    private static TextBlock Caption(string text) => new()
    {
        Text = text, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.InkMuted,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };

    private static PhosphorIcon Icon(string name, double size, IBrush foreground)
    {
        var icon = new PhosphorIcon(name) { Width = size, Height = size };
        TextElement.SetForeground(icon, foreground);
        return icon;
    }

    private static void SetTip(Control control, string description)
    {
        ToolTip.SetTip(control, description);
        AutomationProperties.SetName(control, description);
    }

    private static string Label(PhotoListColumn column) => column switch
    {
        PhotoListColumn.Name => "文件名", PhotoListColumn.Modified => "修改时间", PhotoListColumn.Size => "大小", _ => "文件类型"
    };

    private static PhotoSort Sort(PhotoListColumn column) => column switch
    {
        PhotoListColumn.Name => PhotoSort.Name, PhotoListColumn.Modified => PhotoSort.Modified, PhotoListColumn.Size => PhotoSort.Size, _ => PhotoSort.Type
    };
}
