using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace Watermark.Avalonia.Controls;

public sealed partial class DesktopMediaStrip
{
    private readonly Grid status = new() { ColumnSpacing = 4, RowDefinitions = new("Auto,Auto") };
    private readonly Grid ordering = new() { ColumnDefinitions = new("Auto,Auto"), ColumnSpacing = 3 };
    private readonly Grid previewTools = new() { ColumnDefinitions = new("Auto,Auto,*,Auto"), VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid zoom = new() { ColumnDefinitions = new("Auto,*,Auto,Auto"), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel selectionActions = new() { Orientation = Orientation.Horizontal };
    private Button zoomOut = null!;
    private Button zoomIn = null!;
    private Border viewModes = null!;
    private StackPanel fileActions = null!;
    private Button more = null!;
    private (bool Layout, bool FullPreview, bool Overflow, bool TwoRows, bool Steps, bool List)? statusLayout;

    private Border CreateStatusBar(Border modes)
    {
        viewModes = modes;
        ordering.Children.Add(sortBy);
        Grid.SetColumn(groupBy, 1);
        ordering.Children.Add(groupBy);
        var picker = CreatePhotoViewPicker();
        zoomOut = ZoomStep(-1);
        zoomIn = ZoomStep(1);
        Grid.SetColumn(inlineSize, 1);
        Grid.SetColumn(zoomIn, 2);
        Grid.SetColumn(picker, 3);
        zoom.Children.Add(zoomOut);
        zoom.Children.Add(inlineSize);
        zoom.Children.Add(zoomIn);
        zoom.Children.Add(picker);
        Grid.SetColumn(zoom, 2);
        previewTools.Children.Add(zoom);
        SetAppearance(savedAppearance);
        fileActions = new StackPanel { Orientation = Orientation.Horizontal, Children = { info, importButton } };
        selectionActions.Children.Add(selectAll);
        selectionActions.Children.Add(clearSelection);
        selectionActions.Children.Add(removeSelected);

        var menu = new ContextMenu { Placement = PlacementMode.TopEdgeAlignedRight };
        more = IconActionButton("更多素材操作", "dots-three");
        ConfigureMenu(more, menu, OverflowCommands);

        Control[] OverflowCommands()
        {
            var groups = PhotoListOrdering.Groups.Select(g => Choice("group", g.Label, g.Key == Options.Group,
                () => ChooseOptions(Options with { Group = g.Key }))).ToArray();
            return
            [
                new MenuItem { Header = "排序依据", ItemsSource = SortCommands() },
                new MenuItem { Header = "分组依据", ItemsSource = groups },
                new Separator(),
                Command("全选素材", selectAll, () => SelectAllRequested?.Invoke()),
                Command("取消勾选", clearSelection, () => ClearSelectionRequested?.Invoke()),
                Command("移除选中素材", removeSelected, () => RemoveSelectedRequested?.Invoke())
            ];
        }

        foreach (var control in new Control[] { count, ordering, viewModes, previewTools, fileActions, selectionActions, more })
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            status.Children.Add(control);
        }
        var bar = new Border { Classes = { "status-bar" }, Height = double.NaN, Padding = new Thickness(6, 3), Child = status };
        UpdateStatusLayout(0);
        return bar;

        static MenuItem Command(string label, Button button, Action action)
        {
            var item = new MenuItem { Header = label, IsEnabled = button.IsEnabled };
            item.Click += (_, _) => action();
            return item;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        UpdateStatusLayout(availableSize.Width - 12); // Exclude the status bar's horizontal padding.
        return base.MeasureOverride(availableSize);
    }

    private void UpdateStatusLayout(double width)
    {
        var inlineLayout = !IsListView && width >= 590;
        var fullPreview = !IsListView && width >= 805;
        var overflow = width < (IsListView ? 600 : 1100);
        var twoRows = width < 390;
        var steps = width >= 280;
        if (statusLayout == (inlineLayout, fullPreview, overflow, twoRows, steps, IsListView)) return;
        statusLayout = (inlineLayout, fullPreview, overflow, twoRows, steps, IsListView);
        if (photoViewPopup.IsOpen) photoViewPopup.IsOpen = false;
        // Move the same choices into the settings popup when the gallery becomes a sidebar.
        MoveChoice(layoutChoices, inlineLayout, 0);
        MoveChoice(densityChoices, fullPreview, 1);
        MoveChoice(glassOption, fullPreview, 3);
        popupChoices.IsVisible = !fullPreview;
        previewTools.ColumnSpacing = inlineLayout ? 5 : 0;
        photoViewButton.Width = steps ? 68 : 46;
        UpdateSizeLabel(steps);
        zoomIn.IsVisible = zoomOut.IsVisible = steps;
        ordering.IsVisible = !overflow;
        more.IsVisible = overflow;
        previewTools.IsVisible = !IsListView;
        selectionActions.IsVisible = !overflow || (twoRows && IsListView);
        if (!overflow) more.ContextMenu?.Close();
        status.ColumnDefinitions = twoRows ? new("Auto,*,Auto,Auto") : new("*,Auto,Auto,Auto,Auto,Auto,Auto");
        if (twoRows)
        {
            Place(count, 0, 0, 2);
            Place(fileActions, 2);
            Place(more, 3);
            Place(viewModes, 0, 1);
            Place(previewTools, 1, 1, 3);
            Place(selectionActions, 1, 1, 3);
        }
        else
        {
            Place(count, 0);
            Place(ordering, 1);
            Place(viewModes, 2);
            Place(previewTools, 3);
            Place(fileActions, 4);
            Place(selectionActions, 5);
            Place(more, 6);
        }
        zoom.Width = twoRows ? double.NaN : fullPreview ? 202 : 174;

        void MoveChoice(Control control, bool inline, int column)
        {
            Panel target = inline ? previewTools : popupChoices;
            if (ReferenceEquals(control.Parent, target)) return;
            (control.Parent as Panel)?.Children.Remove(control);
            Grid.SetColumn(control, column);
            if (!inline && control == layoutChoices) target.Children.Insert(0, control);
            else target.Children.Add(control);
        }

        static void Place(Control control, int column, int row = 0, int span = 1)
        {
            Grid.SetColumn(control, column);
            Grid.SetRow(control, row);
            Grid.SetColumnSpan(control, span);
        }
    }
}
