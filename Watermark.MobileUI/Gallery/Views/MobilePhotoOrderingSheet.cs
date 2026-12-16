using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

/// <summary>
/// Flat tiled button-group selector for mobile sorting, direction, and grouping (no dropdowns).
/// Shared by both MobilePhotoOrderingSheet and MobileGalleryFilterSheet.
/// </summary>
internal sealed class MobilePhotoOrderingPicker : StackPanel
{
    private readonly bool allowFolderGroup;
    private readonly (PhotoSort Key, string Label)[] sortItems;
    private readonly (PhotoGroup Key, string Label)[] groupItems;
    private readonly List<(PhotoSort Key, Button Button, TextBlock Label)> sortButtons = [];
    private readonly List<(PhotoGroup Key, Button Button, TextBlock Label)> groupButtons = [];
    private readonly Button ascButton;
    private readonly Button descButton;
    private readonly PhosphorIcon ascIcon;
    private readonly PhosphorIcon descIcon;
    private readonly TextBlock ascLabel;
    private readonly TextBlock descLabel;
    private readonly int seed;

    private PhotoSort selectedSort;
    private PhotoGroup selectedGroup;
    private bool descending;

    public MobilePhotoOrderingPicker(PhotoListOptions options, bool allowFolderGroup = true)
    {
        this.allowFolderGroup = allowFolderGroup;
        var normalized = MobileGalleryOrdering.NormalizeMobileOptions(options, allowFolderGroup);
        seed = normalized.Seed;
        selectedSort = normalized.Sort;
        selectedGroup = normalized.Group;
        descending = normalized.Descending;

        sortItems = MobileGalleryOrdering.Sorts;
        groupItems = MobileGalleryOrdering.GroupsFor(allowFolderGroup);

        Spacing = 14;

        var sortTiles = new List<Control>(sortItems.Length);
        foreach (var (key, label) in sortItems)
        {
            var (btn, text) = CreateTileButton($"排序：{label}", $"mobile-sort-{key}", label, () =>
            {
                selectedSort = key;
                RenderSelection();
            });
            sortButtons.Add((key, btn, text));
            sortTiles.Add(btn);
        }

        (ascButton, ascIcon, ascLabel) = CreateDirectionSegment("升序", "mobile-sort-asc", "sort-ascending", "升序", () =>
        {
            descending = false;
            RenderSelection();
        });
        (descButton, descIcon, descLabel) = CreateDirectionSegment("降序", "mobile-sort-desc", "sort-descending", "降序", () =>
        {
            descending = true;
            RenderSelection();
        });
        var directionGrid = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 3 };
        directionGrid.Children.Add(ascButton);
        Grid.SetColumn(descButton, 1);
        directionGrid.Children.Add(descButton);
        var directionTrack = SegmentedTrack(directionGrid, radius: 12);

        var groupTiles = new List<Control>(groupItems.Length);
        foreach (var (key, label) in groupItems)
        {
            var (btn, text) = CreateTileButton($"分组：{label}", $"mobile-group-{key}", label, () =>
            {
                selectedGroup = key;
                RenderSelection();
            });
            groupButtons.Add((key, btn, text));
            groupTiles.Add(btn);
        }

        Children.Add(Field("排序方式", BuildTileGrid(sortTiles, columns: 3)));
        Children.Add(Field("排序方向", directionTrack));
        Children.Add(Field("分组方式", BuildTileGrid(groupTiles, columns: groupItems.Length <= 4 ? 2 : 3)));
        RenderSelection();
    }

    public PhotoListOptions BuildOptions(bool ignoreFileFormat) =>
        MobileGalleryOrdering.NormalizeMobileOptions(
            new PhotoListOptions(selectedSort, descending, selectedGroup, seed, ignoreFileFormat),
            allowFolderGroup);

    public void Apply(PhotoListOptions options)
    {
        var normalized = MobileGalleryOrdering.NormalizeMobileOptions(options, allowFolderGroup);
        selectedSort = normalized.Sort;
        selectedGroup = normalized.Group;
        descending = normalized.Descending;
        RenderSelection();
    }

    private void RenderSelection()
    {
        foreach (var (key, btn, label) in sortButtons)
            StyleTileButton(btn, label, key == selectedSort);
        foreach (var (key, btn, label) in groupButtons)
            StyleTileButton(btn, label, key == selectedGroup);
        StyleDirectionSegment(ascButton, ascIcon, ascLabel, !descending);
        StyleDirectionSegment(descButton, descIcon, descLabel, descending);
    }

    private static StackPanel Field(string label, Control control) => Column(8, MutedText(label, 12, true), control);

    private static Grid BuildTileGrid(IReadOnlyList<Control> items, int columns, double spacing = 8)
    {
        var rows = (items.Count + columns - 1) / columns;
        var grid = new Grid { ColumnSpacing = spacing, RowSpacing = spacing };
        for (var c = 0; c < columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        for (var r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            Grid.SetRow(item, i / columns);
            Grid.SetColumn(item, i % columns);
            grid.Children.Add(item);
        }
        return grid;
    }

    private static (Button Button, TextBlock Label) CreateTileButton(
        string automationName, string automationId, string text, Action click)
    {
        var label = Text(text, 13.5, bold: false);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.TextAlignment = TextAlignment.Center;

        var button = MobileMotion.SurfaceButton(Button(automationName, click));
        AutomationProperties.SetAutomationId(button, automationId);
        button.MinWidth = 0;
        button.MinHeight = 38;
        button.Height = 38;
        button.Padding = new Thickness(8, 0);
        button.CornerRadius = new(10);
        button.BorderThickness = new(0);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.Content = label;
        return (button, label);
    }

    private static void StyleTileButton(Button button, TextBlock label, bool selected)
    {
        if (selected)
        {
            Token(button, TemplatedControl.BackgroundProperty, "MobilePrimaryCtaBgBrush");
            Token(label, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
            label.FontWeight = FontWeight.SemiBold;
        }
        else
        {
            Token(button, TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
            Token(label, TextBlock.ForegroundProperty, "TextPrimaryBrush");
            label.FontWeight = FontWeight.Medium;
        }
    }

    private static (Button Button, PhosphorIcon Icon, TextBlock Label) CreateDirectionSegment(
        string automationName, string automationId, string iconName, string text, Action click)
    {
        var icon = Icon(iconName, 16);
        var label = Text(text, 13.5, bold: false);
        var row = Row(5, icon, label);
        row.HorizontalAlignment = HorizontalAlignment.Center;
        row.VerticalAlignment = VerticalAlignment.Center;

        var button = MobileMotion.SurfaceButton(Button(automationName, click));
        AutomationProperties.SetAutomationId(button, automationId);
        button.MinWidth = 0;
        button.MinHeight = 34;
        button.Height = 34;
        button.Padding = new Thickness(8, 0);
        button.CornerRadius = new(9.5);
        button.BorderThickness = new(0);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.Content = row;
        return (button, icon, label);
    }

    private static void StyleDirectionSegment(Button button, PhosphorIcon icon, TextBlock label, bool selected)
    {
        if (selected)
        {
            Token(button, TemplatedControl.BackgroundProperty, "MobileSegmentedThumbBrush");
            Token(icon, TextElement.ForegroundProperty, "TextPrimaryBrush");
            Token(label, TextBlock.ForegroundProperty, "TextPrimaryBrush");
            label.FontWeight = FontWeight.SemiBold;
        }
        else
        {
            button.ClearValue(TemplatedControl.BackgroundProperty);
            button.Background = Brushes.Transparent;
            Token(icon, TextElement.ForegroundProperty, "TextMutedBrush");
            Token(label, TextBlock.ForegroundProperty, "TextMutedBrush");
            label.FontWeight = FontWeight.Medium;
        }
    }
}

/// <summary>
/// Reusable mobile grouping & sorting sheet with flat tiled button groups (no dropdowns).
/// </summary>
public sealed class MobilePhotoOrderingSheet : UserControl
{
    private readonly PhotoListOptions defaultOptions;
    private readonly MobilePhotoOrderingPicker picker;
    private readonly ToggleSwitch ignoreFormat = new()
    {
        OnContent = null,
        OffContent = null,
        MinWidth = 44,
        MinHeight = 36,
        Padding = new(0),
        VerticalAlignment = VerticalAlignment.Center
    };

    public event Action<PhotoListOptions>? Applied;
    public event Action? Cancelled;

    public MobilePhotoOrderingSheet(PhotoListOptions options, PhotoListOptions? defaults = null, bool allowFolderGroup = true)
    {
        defaultOptions = MobileGalleryOrdering.NormalizeMobileOptions(defaults ?? MobileGalleryOrdering.DefaultOptions, allowFolderGroup);
        ignoreFormat.IsChecked = options.IgnoreFileFormat;
        AutomationProperties.SetName(ignoreFormat, "忽略文件格式");

        picker = new MobilePhotoOrderingPicker(options, allowFolderGroup);

        var close = CloseCircleButton("关闭分组与排序", () => Cancelled?.Invoke());
        var reset = MobileMotion.ChromeButton(Button("重置分组与排序", Reset, text: "重置", ink: AmberText));
        reset.Padding = new Thickness(8, 0);
        reset.CornerRadius = new(10);
        var title = Text("分组与排序", 17, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var header = Bar(reset, title, close, 46);

        var orderingWrap = new Border
        {
            Padding = new Thickness(14, 14),
            Child = picker
        };

        var ignoreRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12, Margin = new Thickness(14, 10) };
        var ignoreCopy = Column(2, Text("忽略文件格式", 15, true), MutedText("将同名 RAW 与 JPG 相邻排列", 12));
        ignoreCopy.VerticalAlignment = VerticalAlignment.Center;
        ignoreRow.Children.Add(ignoreCopy);
        Grid.SetColumn(ignoreFormat, 1);
        ignoreRow.Children.Add(ignoreFormat);

        var groupedCard = InsetGroup(14, "SurfaceBrush", orderingWrap, ignoreRow);
        groupedCard.Margin = new Thickness(0, 0, 0, 4);

        var apply = MobileMotion.SurfaceButton(Button("应用", () =>
        {
            Applied?.Invoke(picker.BuildOptions(ignoreFormat.IsChecked == true));
        }, primary: true));
        apply.HorizontalAlignment = HorizontalAlignment.Stretch;
        apply.MinHeight = 50;
        apply.CornerRadius = new(25);
        var footer = new Border { Child = apply, CornerRadius = new(25), BoxShadow = ApplePrimaryShadow, Margin = new Thickness(0, 6, 0, 0) };

        var layout = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 10, Margin = new Thickness(16, 2, 16, 16) };
        layout.Children.Add(header);
        var scroller = Scroll(groupedCard);
        Grid.SetRow(scroller, 1);
        layout.Children.Add(scroller);
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        Content = layout;
    }

    private void Reset()
    {
        picker.Apply(defaultOptions);
        ignoreFormat.IsChecked = defaultOptions.IgnoreFileFormat;
    }
}
