using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

public sealed class MobileGalleryFilterSheet : UserControl
{
    public sealed record Result(MobileGalleryFilter Filter, PhotoListOptions Ordering);
    private readonly TextBox search = new() { Watermark = "搜索文件名、相机、镜头", MinHeight = 44 };
    private readonly StackPanel cameras = Row(8);
    private readonly TextBlock reading = MutedText("", 12);
    private readonly NativeSelect sort;
    private readonly NativeSelect group;
    private readonly Button direction;
    private readonly StackPanel formats = Row(8), ratings = Row(8), shapes = Row(8);
    private readonly ToggleSwitch favorite = new() { OnContent = null, OffContent = null, MinWidth = 44, MinHeight = 36, Padding = new(0), VerticalAlignment = VerticalAlignment.Center };
    private readonly ToggleSwitch ignoreFormat = new() { OnContent = null, OffContent = null, MinWidth = 44, MinHeight = 36, Padding = new(0), VerticalAlignment = VerticalAlignment.Center };
    private readonly int seed;
    private string[] brands;
    private string? camera;
    private bool descending;
    private int format, rating, shape;
    public event Action<Result>? Applied;
    public event Action? Cancelled;

    public MobileGalleryFilterSheet(MobileGalleryFilter filter, PhotoListOptions options, string[] brands)
    {
        this.brands = brands;
        seed = options.Seed;
        search.Text = filter.Search;
        favorite.IsChecked = filter.FavoriteOnly;
        ignoreFormat.IsChecked = options.IgnoreFileFormat;
        camera = filter.Camera;
        format = (int)filter.Format;
        rating = Math.Clamp(filter.MinimumRating, 0, 5);
        shape = filter.Shape is { } value ? (int)value + 1 : 0;
        descending = options.Descending;
        AutomationProperties.SetName(search, "搜索文件名、相机、镜头");
        AutomationProperties.SetName(favorite, "仅收藏");
        AutomationProperties.SetName(ignoreFormat, "忽略文件格式");
        sort = Select("排序字段", PhotoListOrdering.Sorts.Select(item => item.Label),
            Array.FindIndex(PhotoListOrdering.Sorts, item => item.Key == options.Sort));
        group = Select("分组字段", PhotoListOrdering.Groups.Select(item => item.Label),
            Array.FindIndex(PhotoListOrdering.Groups, item => item.Key == options.Group));
        direction = Button("升序或降序", () => { descending = !descending; RenderDirection(); });
        RenderDirection();
        var close = CloseCircleButton("关闭筛选", () => Cancelled?.Invoke());
        var reset = MobileMotion.ChromeButton(Button("重置筛选", Reset, text: "重置", ink: AmberText));
        reset.Padding = new Thickness(8, 0);
        reset.CornerRadius = new(10);
        var title = Text("筛选与排序", 17, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var header = Bar(reset, title, close, 46);

        var favRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12, Margin = new Thickness(14, 10) };
        var favCopy = Column(2, Text("仅收藏", 15, true), MutedText("只显示已标记收藏的照片", 12));
        favCopy.VerticalAlignment = VerticalAlignment.Center;
        favRow.Children.Add(favCopy);
        Grid.SetColumn(favorite, 1);
        favRow.Children.Add(favorite);

        var sortGrid = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Children = { sort, direction } };
        Grid.SetColumn(direction, 1);
        MobileMotion.SurfaceButton(direction);
        direction.Height = 42;
        direction.CornerRadius = new(10);
        direction.Padding = new(12, 0);
        direction.BorderThickness = new(0);
        Token(direction, TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");

        var sortWrap = new Border { Padding = new Thickness(14, 12), Child = Column(12, Field("排序", sortGrid), Field("分组", group)) };
        var ignoreRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12, Margin = new Thickness(14, 10) };
        var ignoreCopy = Column(2, Text("忽略文件格式", 15, true), MutedText("将同名不同格式（如 RAW 与 JPG）排列在一起", 12));
        ignoreCopy.VerticalAlignment = VerticalAlignment.Center;
        ignoreRow.Children.Add(ignoreCopy);
        Grid.SetColumn(ignoreFormat, 1);
        ignoreRow.Children.Add(ignoreFormat);
        var groupedOptions = InsetGroup(14, "SurfaceBrush", favRow, sortWrap, ignoreRow);

        var optionsList = Column(14, SearchBar(search),
            Field("文件格式", Chips(formats)),
            Field("星级", Chips(ratings)), Field("画幅", Chips(shapes)),
            Field("相机品牌", Chips(cameras)), reading, groupedOptions);
        optionsList.Margin = new Thickness(0, 2, 0, 8);

        var apply = MobileMotion.SurfaceButton(Button("应用", () =>
        {
            var nextSort = PhotoListOrdering.Sorts[Math.Max(0, sort.SelectedIndex)].Key;
            var nextSeed = nextSort == PhotoSort.Random ? Random.Shared.Next() : seed;
            Applied?.Invoke(new(new(search.Text ?? "", (MobileGalleryFileFilter)format,
                favorite.IsChecked == true, rating, shape == 0 ? null : (PhotoShape)(shape - 1), camera),
                new(nextSort, descending,
                    PhotoListOrdering.Groups[Math.Max(0, group.SelectedIndex)].Key, nextSeed,
                    ignoreFormat.IsChecked == true)));
        }, primary: true));
        apply.HorizontalAlignment = HorizontalAlignment.Stretch;
        apply.MinHeight = 50;
        apply.CornerRadius = new(25);
        var footer = new Border { Child = apply, CornerRadius = new(25), BoxShadow = ApplePrimaryShadow, Margin = new Thickness(0, 6, 0, 0) };

        var layout = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 10, Margin = new Thickness(16, 2, 16, 16) };
        layout.Children.Add(header);
        var scroller = Scroll(optionsList);
        Grid.SetRow(scroller, 1);
        layout.Children.Add(scroller);
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        Content = layout;
        RenderChips();
        SetCameraBrands(brands, finished: false);
    }

    private static StackPanel Field(string label, Control control) => Column(6, MutedText(label, 12, true), control);
    private static ScrollViewer Chips(Control child) => new() { Content = child, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };

    public void SetCameraBrands(string[] values, bool finished)
    {
        reading.Text = finished ? null : "正在读取相机信息…";
        reading.IsVisible = !finished;
        if (cameras.Children.Count > 0 && brands.SequenceEqual(values)) return;
        brands = values;
        RenderCameras();
    }

    private void RenderCameras()
    {
        cameras.Children.Clear();
        AddChip(cameras, "全部", camera is null, () => { camera = null; RenderCameras(); });
        foreach (var brand in brands.Concat(camera is null ? [] : [camera]).Distinct(StringComparer.OrdinalIgnoreCase))
            AddChip(cameras, brand, camera == brand, () => { camera = brand; RenderCameras(); });
    }

    private void RenderChips()
    {
        Update(formats, ["全部", "仅 RAW", "仅 JPEG", "其他"], format, value => format = value);
        Update(ratings, ["全部", "≥1 星", "≥2 星", "≥3 星", "≥4 星", "5 星"], rating, value => rating = value);
        Update(shapes, ["全部", "横屏", "竖屏", "方形"], shape, value => shape = value);
        RenderCameras();

        void Update(StackPanel row, string[] labels, int selected, Action<int> select)
        {
            row.Children.Clear();
            foreach (var (label, index) in labels.Select((label, index) => (label, index)))
                AddChip(row, label, selected == index, () => { select(index); RenderChips(); });
        }
    }

    private static void AddChip(StackPanel row, string label, bool active, Action change)
    {
        var chip = PillButton(label, change, text: label, primary: active,
            surfaceKey: active ? null : "SurfaceBrush", capsuleHeight: 34);
        row.Children.Add(chip);
    }

    private void RenderDirection()
    {
        direction.Content = Row(5, Icon(descending ? "sort-descending" : "sort-ascending", 17), Text(descending ? "降序" : "升序"));
    }

    private void Reset()
    {
        search.Text = "";
        favorite.IsChecked = false;
        ignoreFormat.IsChecked = false;
        camera = null;
        format = rating = shape = 0;
        sort.SelectedIndex = Array.FindIndex(PhotoListOrdering.Sorts, item => item.Key == PhotoSort.Added);
        group.SelectedIndex = 0;
        descending = false;
        RenderDirection(); RenderChips();
    }
}
