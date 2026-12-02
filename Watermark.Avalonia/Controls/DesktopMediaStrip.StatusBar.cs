using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace Watermark.Avalonia.Controls;

public sealed partial class DesktopMediaStrip
{
    private readonly Grid status = new() { ColumnSpacing = 4, RowDefinitions = new("Auto,Auto") };
    private readonly Grid ordering = new() { ColumnDefinitions = new("Auto,Auto"), ColumnSpacing = 3 };
    private readonly Grid zoom = new() { ColumnDefinitions = new("*,Auto"), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel selectionActions = new() { Orientation = Orientation.Horizontal };
    private Border viewModes = null!;
    private StackPanel fileActions = null!;
    private Button more = null!;
    private (bool Overflow, bool TwoRows, bool List)? statusLayout;

    private Border CreateStatusBar(Border modes)
    {
        viewModes = modes;
        ordering.Children.Add(sortBy);
        Grid.SetColumn(groupBy, 1);
        ordering.Children.Add(groupBy);
        var picker = CreatePhotoViewPicker();
        Grid.SetColumn(picker, 1);
        zoom.Children.Add(inlineSize);
        zoom.Children.Add(picker);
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

        foreach (var control in new Control[] { count, ordering, viewModes, zoom, fileActions, selectionActions, more })
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            status.Children.Add(control);
        }
        var bar = new Border { Classes = { "status-bar" }, Height = double.NaN, Padding = new Thickness(6, 3), Child = status };
        status.SizeChanged += (_, _) => UpdateStatusLayout();
        UpdateStatusLayout();
        return bar;

        static MenuItem Command(string label, Button button, Action action)
        {
            var item = new MenuItem { Header = label, IsEnabled = button.IsEnabled };
            item.Click += (_, _) => action();
            return item;
        }
    }

    private void UpdateStatusLayout()
    {
        var width = status.Bounds.Width;
        var overflow = width < 690;
        var twoRows = width < 360;
        if (statusLayout == (overflow, twoRows, IsListView)) return;
        statusLayout = (overflow, twoRows, IsListView);
        ordering.IsVisible = !overflow;
        more.IsVisible = overflow;
        zoom.IsVisible = !IsListView;
        selectionActions.IsVisible = !overflow || (twoRows && IsListView);
        if (!overflow) more.ContextMenu?.Close();
        status.ColumnDefinitions = twoRows ? new("Auto,*,Auto,Auto") : new("*,Auto,Auto,Auto,Auto,Auto,Auto");
        if (twoRows)
        {
            Place(count, 0, 0, 2);
            Place(fileActions, 2);
            Place(more, 3);
            Place(viewModes, 0, 1);
            Place(zoom, 1, 1, 3);
            Place(selectionActions, 1, 1, 3);
        }
        else
        {
            Place(count, 0);
            Place(ordering, 1);
            Place(viewModes, 2);
            Place(zoom, 3);
            Place(fileActions, 4);
            Place(selectionActions, 5);
            Place(more, 6);
        }
        zoom.Width = twoRows ? double.NaN : 136;

        static void Place(Control control, int column, int row = 0, int span = 1)
        {
            Grid.SetColumn(control, column);
            Grid.SetRow(control, row);
            Grid.SetColumnSpan(control, span);
        }
    }
}
