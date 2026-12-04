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
    private readonly StackPanel cameras = Row(4);
    private readonly TextBlock reading = Text("", 12);
    private readonly NativeSelect sort;
    private readonly NativeSelect group;
    private readonly Button direction;
    private readonly StackPanel formats = Row(4), ratings = Row(4), shapes = Row(4);
    private readonly ToggleSwitch favorite = new() { Content = "仅收藏", MinWidth = 44, MinHeight = 44 };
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
        camera = filter.Camera;
        format = (int)filter.Format;
        rating = Math.Clamp(filter.MinimumRating, 0, 5);
        shape = filter.Shape is { } value ? (int)value + 1 : 0;
        descending = options.Descending;
        AutomationProperties.SetName(search, "搜索文件名、相机、镜头");
        AutomationProperties.SetName(favorite, "仅收藏");
        sort = Select("排序字段", PhotoListOrdering.Sorts.Select(item => item.Label),
            Array.FindIndex(PhotoListOrdering.Sorts, item => item.Key == options.Sort));
        group = Select("分组字段", PhotoListOrdering.Groups.Select(item => item.Label),
            Array.FindIndex(PhotoListOrdering.Groups, item => item.Key == options.Group));
        direction = Button("升序或降序", () => { descending = !descending; RenderDirection(); });
        RenderDirection();
        var close = Button("关闭筛选", () => Cancelled?.Invoke(), "x");
        var body = Sheet("筛选与排序", search, Field("文件格式", Chips(formats)), favorite,
            Field("星级", Chips(ratings)), Field("画幅", Chips(shapes)), Field("相机品牌", Chips(cameras)), reading,
            Field("排序", new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { sort, direction } }),
            Field("分组", group));
        Grid.SetColumn(direction, 1);
        var header = Bar(new Border(), Text("筛选与排序", 19, true), close, 44);
        body.Children[0] = header;
        var apply = Button("应用", () => Applied?.Invoke(new(new(search.Text ?? "", (MobileGalleryFileFilter)format,
            favorite.IsChecked == true, rating, shape == 0 ? null : (PhotoShape)(shape - 1), camera),
            new(PhotoListOrdering.Sorts[Math.Max(0, sort.SelectedIndex)].Key, descending,
                PhotoListOrdering.Groups[Math.Max(0, group.SelectedIndex)].Key, seed))), primary: true);
        var footer = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8 };
        footer.Children.Add(Button("重置筛选", Reset));
        Grid.SetColumn(apply, 1); footer.Children.Add(apply);
        body.Children.Add(footer);
        Content = body;
        RenderChips();
        SetCameraBrands(brands, finished: false);
    }

    private static StackPanel Field(string label, Control control) => Column(3, Text(label, 12, true), control);
    private static ScrollViewer Chips(Control child) => new() { Content = child, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };

    public void SetCameraBrands(string[] values, bool finished)
    {
        reading.Text = finished ? null : "正在读取相机信息…";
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
        var chip = Button(label, change, primary: active);
        if (!active) Token(chip, TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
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
        camera = null;
        format = rating = shape = 0;
        sort.SelectedIndex = Array.FindIndex(PhotoListOrdering.Sorts, item => item.Key == PhotoSort.Added);
        group.SelectedIndex = 0;
        descending = false;
        RenderDirection(); RenderChips();
    }
}
