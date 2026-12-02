using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

public sealed partial class DesktopMediaStrip
{
    private readonly Button filterButton = new() { Classes = { "secondary", "compact" }, Height = 28, MinHeight = 28, MinWidth = 28 };
    private readonly TextBlock filterLabel = new() { Text = "筛选", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly Popup filterPopup = new();
    private readonly Panel filterHost = new();

    private void CreateFilterButton()
    {
        filterButton.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children =
        {
            new PhosphorIcon("funnel") { Width = 15, Height = 15 }, filterLabel
        } };
        AutomationProperties.SetName(filterButton, "筛选");
        AutomationProperties.SetAutomationId(filterButton, "desktop-media-filter");
        filterPopup.PlacementTarget = filterButton;
        filterPopup.Placement = PlacementMode.TopEdgeAlignedLeft;
        filterPopup.IsLightDismissEnabled = true;
        filterPopup.ShouldUseOverlayLayer = true;
        filterPopup.OverlayDismissEventPassThrough = true;
        filterPopup.OverlayInputPassThroughElement = filterButton;
        filterPopup.Closed += (_, _) => { filterPopup.Child = null; UpdateFilterButton(); };
        filterButton.Click += (_, _) => ToggleFilter();
        var panelAction = IconActionButton("筛选", "funnel", ToggleFilter);
        StyleActionButton(panelAction, "funnel", "筛选", inPanel: true);
        moreFilterSlot.Child = panelAction;
        filterHost.Children.Add(filterButton);
        UpdateFilterButton();

        void ToggleFilter()
        {
            if (filterPopup.IsOpen) { filterPopup.IsOpen = false; return; }
            CloseMenus();
            filterPopup.Child = CreateFilterPanel();
            filterPopup.IsOpen = true;
            UpdateFilterButton();
        }
    }

    private void UpdateFilterButton()
    {
        var active = Filter != PhotoFilter.All;
        filterLabel.Text = active ? "已筛选" : "筛选";
        ToolTip.SetTip(filterButton, active ? "调整或清除筛选条件" : "筛选图片");
        filterButton.Foreground = active || filterPopup.IsOpen ? StudioTheme.Accent : StudioTheme.InkPrimary;
        if (active || filterPopup.IsOpen) filterButton.Background = StudioTheme.AccentSoft;
        else filterButton.ClearValue(BackgroundProperty);
        UpdateMoreButtonVisual();
    }

    private Control CreateFilterPanel()
    {
        var filter = Filter;
        var query = new TextBox { Text = filter.Query, Watermark = "文件名、标题或描述" };
        var camera = new TextBox { Text = filter.Camera, Watermark = "相机品牌或型号" };
        var favorite = Select(["全部", "已收藏", "未收藏"], filter.Favorite switch { true => 1, false => 2, _ => 0 });
        var rating = Select(["全部", "未评分", "1 星", "2 星", "3 星", "4 星", "5 星"], (filter.Rating ?? -1) + 1);
        var picks = PhotoPickOptions.Choices;
        var pick = Select(["全部", .. picks.Select(p => p.Label)], Array.FindIndex(picks, p => p.Value == filter.Pick) + 1);
        var shape = Select(["全部", "横幅", "竖幅", "方形"], filter.Shape.HasValue ? (int)filter.Shape + 1 : 0);
        var tag = Options(AvailableTags?.Invoke() ?? [], filter.Tag);
        var format = Options(files.SourceRows.Select(row => row.FileType), filter.FileType);
        var fields = new Grid { ColumnDefinitions = new("*,*"), RowDefinitions = new("Auto,Auto,Auto,Auto"), RowSpacing = 8, ColumnSpacing = 8 };
        Field("关键词", query, 0, 0);
        Field("相机", camera, 0, 1);
        Field("收藏", favorite, 1, 0);
        Field("评分", rating, 1, 1);
        Field("选片", pick, 2, 0);
        Field("标签", tag, 2, 1);
        Field("文件格式", format, 3, 0);
        Field("画幅", shape, 3, 1);
        var apply = new Button { Classes = { "primary", "compact" }, Content = "应用筛选" };
        var reset = new Button { Classes = { "ghost", "compact" }, Content = "清除筛选" };
        var footer = new Grid { ColumnDefinitions = new("*,Auto") };
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(apply, 1);
        footer.Children.Add(reset);
        footer.Children.Add(apply);
        void Apply(PhotoFilter next)
        {
            filterPopup.IsOpen = false;
            filterButton.Focus();
            if (Filter == next) return;
            files.SetFilter(next);
            UpdateCounts(files.SourceRows.Count(files.RowSelected), files.SourceRows.Count);
            UpdateFilterButton();
            FilterChanged?.Invoke();
        }
        void ApplyFields() => Apply(new((query.Text ?? "").Trim(), favorite.SelectedIndex switch { 1 => true, 2 => false, _ => null },
            rating.SelectedIndex > 0 ? rating.SelectedIndex - 1 : null, pick.SelectedIndex > 0 ? picks[pick.SelectedIndex - 1].Value : null,
            Value(tag), Value(format), (camera.Text ?? "").Trim(), shape.SelectedIndex > 0 ? (PhotoShape)(shape.SelectedIndex - 1) : null));
        apply.Click += (_, _) => ApplyFields();
        reset.Click += (_, _) => Apply(PhotoFilter.All);
        var panel = new Border
        {
            Classes = { "context-submenu-surface" }, Width = Math.Min(310, TopLevel.GetTopLevel(this)?.ClientSize.Width ?? 310), Padding = new Thickness(12),
            Child = new ScrollViewer { MaxHeight = Math.Max(100, (TopLevel.GetTopLevel(this)?.ClientSize.Height ?? 500) - 60),
                Content = new StackPanel { Spacing = 10, Children =
                {
                    new TextBlock { Text = "筛选图片", FontWeight = FontWeight.SemiBold }, fields, footer
                } } }
        };
        AutomationProperties.SetName(panel, "筛选面板");
        panel.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { filterPopup.IsOpen = false; filterButton.Focus(); e.Handled = true; }
            else if (e.Key == Key.Enter && e.Source is TextBox) { ApplyFields(); e.Handled = true; }
        };
        filterPopup.Opened += FocusQuery;
        return panel;

        void FocusQuery(object? sender, EventArgs e) { filterPopup.Opened -= FocusQuery; query.Focus(); }
        void Field(string label, Control control, int row, int column)
        {
            AutomationProperties.SetName(control, label);
            var field = new StackPanel { Spacing = 3, Children = { PopupSectionLabel(label), control } };
            Grid.SetRow(field, row);
            Grid.SetColumn(field, column);
            fields.Children.Add(field);
        }
        static string? Value(NativeSelect select) => select.SelectedIndex > 0 ? select.SelectedItem as string : null;
        static NativeSelect Select(string[] labels, int index) => new() { ItemsSource = labels, SelectedIndex = index, Height = 28 };
        static NativeSelect Options(IEnumerable<string> choices, string? value)
        {
            var options = choices.Append(value).OfType<string>().Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
            return Select(["全部", .. options], Array.FindIndex(options, s => StringComparer.OrdinalIgnoreCase.Equals(s, value)) + 1);
        }
    }
}
