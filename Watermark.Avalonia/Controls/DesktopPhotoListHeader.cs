using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>FKFinder-style file column controls sharing the virtual list's measured widths.</summary>
internal sealed class DesktopPhotoListHeader : Border
{
    private const double HeaderHeight = 34;
    private readonly DesktopAssetFileList files;
    private readonly Grid cells = new() { Height = HeaderHeight - 1 };
    private readonly CheckBox selectAll = new()
    {
        Width = 22, Height = 22, MinWidth = 0, MinHeight = 0, Padding = default, FocusAdorner = null, IsThreeState = true,
        Template = DesktopAssetFileList.SelectionTemplate(), Classes = { "desktop-media-selection" },
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Grid[] columnCells = new Grid[4];
    private readonly Border[] resizeHandles = new Border[3];
    private readonly Button[] sortButtons = new Button[4];
    private readonly ContentControl[] sortIcons = new ContentControl[4];
    private bool? selectionState;
    private bool syncingSelection;
    private PhotoListWidths appliedWidths;
    private ResizeGesture? resizing;

    private sealed record ResizeGesture(PhotoListColumn Column, Border Handle, IPointer Pointer,
        double StartX, PhotoListWidths StartWidths, PhotoListColumnLayout Original);

    internal event Action<PhotoSort>? SortRequested;
    internal event Action<bool>? SelectionRequested;
    internal event Action<PhotoListColumnLayout>? LayoutCommitted;

    public DesktopPhotoListHeader(DesktopAssetFileList files)
    {
        this.files = files;
        Height = HeaderHeight;
        Background = StudioTheme.CardSurface;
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
            var sortIcon = sortIcons[index] = new ContentControl
            {
                Width = 12, Height = 12, Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
                Classes = { "photo-list-sort-icon" }
            };
            var sortGrid = new Grid
            {
                ColumnDefinitions = new("*,Auto"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Children = { Caption(Label(column)), sortIcon }
            };
            Grid.SetColumn(sortIcon, 1);
            var sort = sortButtons[index] = new Button
            {
                Content = sortGrid, Height = 26, MinWidth = 0, MinHeight = 0, Classes = { "photo-list-header-sort" },
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(column == PhotoListColumn.Name ? PhotoListColumnLayout.NameInset : 8, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch
            };
            sort.Click += (_, _) => SortRequested?.Invoke(Sort(column));
            AutomationProperties.SetAutomationId(sort, $"desktop-media-column-sort-{column}");

            var cell = columnCells[index] = new Grid
            {
                ColumnDefinitions = new("*,0"), ClipToBounds = true,
                Children = { sort }
            };
            if (column != PhotoListColumn.Type)
            {
                var handle = resizeHandles[index] = CreateResizeHandle(column);
                Grid.SetColumn(handle, 1);
                cell.Children.Add(handle);
            }
            Grid.SetColumn(cell, index + 1);
            cells.Children.Add(cell);
        }

        cells.HorizontalAlignment = HorizontalAlignment.Left;
        cells.Margin = new Thickness(8, 0, 0, 0);
        Child = cells;
        files.ScrollInvalidated += (_, _) => SyncGeometry();
        SyncGeometry();
        UpdateSort();
        UpdateSelection(0, 0);
    }

    internal void ResetInteraction()
    {
        CancelResize();
        SyncGeometry();
    }

    private void SyncGeometry()
    {
        cells.Width = files.Viewport.Width;
        var widths = files.EffectiveColumns;
        if (appliedWidths == widths) return;
        appliedWidths = widths;
        foreach (var column in PhotoListColumnLayout.Columns)
        {
            var index = (int)column;
            cells.ColumnDefinitions[index + 1].Width = new GridLength(widths[column]);
            var cell = columnCells[index];
            cell.IsVisible = widths[column] > 0;
            if (column != PhotoListColumn.Type)
            {
                var adjustable = widths.Type > 0 && widths[column] >= 8;
                resizeHandles[index].IsVisible = adjustable;
                cell.ColumnDefinitions[1].Width = new GridLength(adjustable ? 8 : 0);
            }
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
            sortButtons[index].Classes.Set("active", active);
            sortIcons[index].Content = Icon(active ? files.Options.Descending ? "caret-down" : "caret-up" : "caret-up-down",
                12, active ? StudioTheme.Accent : StudioTheme.InkSubtle);
            SetTip(sortButtons[index], active
                ? $"{Label(column)} · {(files.Options.Descending ? "降序" : "升序")}，点击切换"
                : $"按{Label(column)}升序排列");
        }
    }

    private Border CreateResizeHandle(PhotoListColumn column)
    {
        var handle = new Border
        {
            Classes = { "photo-list-column-resize" },
            Child = new Border
            {
                Classes = { "photo-list-column-divider" },
                IsHitTestVisible = false,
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
                resizing = new(column, handle, e.Pointer, e.GetPosition(this).X, files.EffectiveColumns, files.ColumnLayout);
                handle.Classes.Set("dragging", true);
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
            drag.Handle.Classes.Set("dragging", false);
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
        var startWidth = drag.StartWidths[drag.Column];
        var width = PhotoListColumnLayout.ClampDragWidth(drag.Column, drag.StartWidths, startWidth + delta);
        files.SetColumnLayout(Math.Abs(width - startWidth) < 1 ? drag.Original : drag.Original.Resize(drag.Column, width));
    }

    private void CancelResize()
    {
        if (resizing is not { } drag) return;
        drag.Handle.Classes.Set("dragging", false);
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

    private static TextBlock Caption(string text) => new()
    {
        Text = text, FontFamily = StudioTheme.UiFont, FontSize = 12,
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
