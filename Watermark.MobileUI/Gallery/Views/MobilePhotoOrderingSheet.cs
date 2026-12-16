using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Watermark.Avalonia.Controls;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

/// <summary>
/// Reusable mobile grouping & sorting sheet powered directly by desktop's PhotoListOrdering & PhotoListOptions.
/// </summary>
public sealed class MobilePhotoOrderingSheet : UserControl
{
    private readonly PhotoListOptions defaultOptions;
    private readonly NativeSelect sort;
    private readonly NativeSelect group;
    private readonly Button direction;
    private readonly ToggleSwitch ignoreFormat = new()
    {
        OnContent = null,
        OffContent = null,
        MinWidth = 44,
        MinHeight = 36,
        Padding = new(0),
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly int seed;
    private bool descending;

    public event Action<PhotoListOptions>? Applied;
    public event Action? Cancelled;

    public MobilePhotoOrderingSheet(PhotoListOptions options, PhotoListOptions? defaults = null)
    {
        defaultOptions = defaults ?? new PhotoListOptions();
        seed = options.Seed;
        descending = options.Descending;
        ignoreFormat.IsChecked = options.IgnoreFileFormat;
        AutomationProperties.SetName(ignoreFormat, "忽略文件格式");

        sort = Select("排序字段", PhotoListOrdering.Sorts.Select(item => item.Label),
            Math.Max(0, Array.FindIndex(PhotoListOrdering.Sorts, item => item.Key == options.Sort)));
        group = Select("分组字段", PhotoListOrdering.Groups.Select(item => item.Label),
            Math.Max(0, Array.FindIndex(PhotoListOrdering.Groups, item => item.Key == options.Group)));
        direction = Button("升序或降序", () => { descending = !descending; RenderDirection(); });
        RenderDirection();

        var close = CloseCircleButton("关闭分组与排序", () => Cancelled?.Invoke());
        var reset = MobileMotion.ChromeButton(Button("重置分组与排序", Reset, text: "重置", ink: AmberText));
        reset.Padding = new Thickness(8, 0);
        reset.CornerRadius = new(10);
        var title = Text("分组与排序", 17, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var header = Bar(reset, title, close, 46);

        var sortGrid = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Children = { sort, direction } };
        Grid.SetColumn(direction, 1);
        MobileMotion.SurfaceButton(direction);
        direction.Height = 42;
        direction.CornerRadius = new(10);
        direction.Padding = new(12, 0);
        direction.BorderThickness = new(0);
        Token(direction, TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");

        var orderingWrap = new Border
        {
            Padding = new Thickness(14, 12),
            Child = Column(12, Field("排序", sortGrid), Field("分组", group))
        };

        var ignoreRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12, Margin = new Thickness(14, 10) };
        var ignoreCopy = Column(2, Text("忽略文件格式", 15, true), MutedText("将同名不同格式（如 RAW 与 JPG）排列在一起", 12));
        ignoreCopy.VerticalAlignment = VerticalAlignment.Center;
        ignoreRow.Children.Add(ignoreCopy);
        Grid.SetColumn(ignoreFormat, 1);
        ignoreRow.Children.Add(ignoreFormat);

        var groupedCard = InsetGroup(14, "SurfaceBrush", orderingWrap, ignoreRow);

        var apply = MobileMotion.SurfaceButton(Button("应用", () =>
        {
            var nextSort = PhotoListOrdering.Sorts[Math.Max(0, sort.SelectedIndex)].Key;
            var nextGroup = PhotoListOrdering.Groups[Math.Max(0, group.SelectedIndex)].Key;
            var nextSeed = nextSort == PhotoSort.Random ? Random.Shared.Next() : seed;
            Applied?.Invoke(new PhotoListOptions(nextSort, descending, nextGroup, nextSeed, ignoreFormat.IsChecked == true));
        }, primary: true));
        apply.HorizontalAlignment = HorizontalAlignment.Stretch;
        apply.MinHeight = 50;
        apply.CornerRadius = new(25);
        var footer = new Border { Child = apply, CornerRadius = new(25), BoxShadow = ApplePrimaryShadow, Margin = new Thickness(0, 6, 0, 0) };

        var body = Column(12, header, groupedCard, footer);
        body.Margin = new Thickness(16, 2, 16, 16);
        Content = body;
    }

    private static StackPanel Field(string label, Control control) => Column(6, MutedText(label, 12, true), control);

    private void RenderDirection()
    {
        direction.Content = Row(5, Icon(descending ? "sort-descending" : "sort-ascending", 17), Text(descending ? "降序" : "升序"));
    }

    private void Reset()
    {
        sort.SelectedIndex = Math.Max(0, Array.FindIndex(PhotoListOrdering.Sorts, item => item.Key == defaultOptions.Sort));
        group.SelectedIndex = Math.Max(0, Array.FindIndex(PhotoListOrdering.Groups, item => item.Key == defaultOptions.Group));
        descending = defaultOptions.Descending;
        ignoreFormat.IsChecked = defaultOptions.IgnoreFileFormat;
        RenderDirection();
    }
}
