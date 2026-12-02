using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal sealed class PhotoDetailsPanel : Border
{
    private readonly StackPanel sections = new() { Spacing = 6, Margin = new Thickness(12, 6, 12, 14) };
    private readonly TextBlock empty = Text("选择图片以查看详细信息");
    private readonly Image preview = new() { Stretch = Stretch.Uniform, Height = 132 };
    private readonly PhotoHistogram histogram = new();
    private Bitmap? histogramSource;
    private readonly TextBlock noPreview = Text("暂无可用预览");
    private readonly NativeSelect previewMode = new() { ItemsSource = new[] { "缩略图", "直方图" }, SelectedIndex = 0 };
    private readonly CheckBox favorite = new() { Content = "收藏" };
    private readonly NativeSelect rating = new() { ItemsSource = new[] { "未评分", "1 星", "2 星", "3 星", "4 星", "5 星" } };
    private readonly NativeSelect pick = new() { ItemsSource = new[] { "未标记", "已选用", "已拒绝" } };
    private readonly TextBox title = new() { Watermark = "标题" };
    private readonly TextBox description = new() { Watermark = "描述", AcceptsReturn = true, MaxHeight = 90, TextWrapping = TextWrapping.Wrap };
    private readonly Dictionary<string, TextBlock> values = [];
    private readonly Button map;
    private readonly TextBox search = new() { Watermark = "搜索 EXIF 字段或数值" };
    private readonly ContentControl exifTable = new();
    private readonly ToggleButton exifSection;
    private readonly Dictionary<string, ToggleButton> sectionToggles = [];
    private IReadOnlyDictionary<string, string> tags = new Dictionary<string, string>();
    private string? path;
    private string? mapUrl;
    private string? displayName;
    internal event Action<string[]>? SectionsChanged;
    private PhotoNotes notes = new();
    private bool updating;
    private readonly ScrollViewer scroll;

    internal event Action? CloseRequested;
    internal event Action? RefreshRequested;
    internal event Action<bool>? PreviewModeChanged;
    internal event Action<string, PhotoNotes>? NotesChanged;
    internal event Action<string>? CopyRequested;
    internal event Action<string>? MapRequested;

    public PhotoDetailsPanel()
    {
        Background = StudioTheme.CardSurface;
        BorderBrush = StudioTheme.Border;
        BorderThickness = new Thickness(1, 0, 0, 0);
        ClipToBounds = true;
        AutomationProperties.SetAutomationId(this, "desktop-photo-details");
        var header = new Grid { ColumnDefinitions = new("*,Auto,Auto"), Margin = new Thickness(12, 6) };
        header.Children.Add(new TextBlock { Text = "详细信息", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        void HeaderAction(string label, string icon, Action action, int column)
        {
            var button = Icon(label, icon, action);
            Grid.SetColumn(button, column); header.Children.Add(button);
        }
        HeaderAction("刷新详细信息", "arrows-clockwise", () => RefreshRequested?.Invoke(), 1);
        HeaderAction("收起详细信息", "x", () => CloseRequested?.Invoke(), 2);
        AutomationProperties.SetName(previewMode, "预览方式");
        var previewBox = new Grid { Children = { preview, histogram, noPreview }, Height = 136 };
        previewMode.SelectionChanged += (_, _) =>
        {
            PresentPreviewMode();
            if (!updating) PreviewModeChanged?.Invoke(previewMode.SelectedIndex == 1);
        };
        var tones = new Grid { ColumnDefinitions = new("*,*,*") };
        var dark = Text("阴影"); var mid = Text("中间调"); var light = Text("高光");
        mid.HorizontalAlignment = HorizontalAlignment.Center; light.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(mid, 1); Grid.SetColumn(light, 2);
        tones.Children.Add(dark); tones.Children.Add(mid); tones.Children.Add(light);
        tones[!IsVisibleProperty] = histogram[!IsVisibleProperty];
        Section("预览", new StackPanel { Spacing = 4, Children = { previewBox, tones } }, action: previewMode);
        var marks = new Grid { ColumnDefinitions = new("Auto,*,*"), ColumnSpacing = 4 };
        marks.Children.Add(favorite);
        Grid.SetColumn(rating, 1); marks.Children.Add(rating);
        Grid.SetColumn(pick, 2); marks.Children.Add(pick);
        foreach (var (control, label) in new (Control, string)[] { (rating, "评分"), (pick, "选片"), (title, "标题"), (description, "描述") })
            AutomationProperties.SetName(control, label);
        var organize = new StackPanel { Spacing = 6, Children = { marks, title, description } };
        Section("整理", organize);
        favorite.IsCheckedChanged += (_, _) => CommitNotes();
        rating.SelectionChanged += (_, _) => CommitNotes();
        pick.SelectionChanged += (_, _) => CommitNotes();
        title.LostFocus += (_, _) => CommitNotes();
        description.LostFocus += (_, _) => CommitNotes();
        title.KeyDown += (_, e) => { if (e.Key == global::Avalonia.Input.Key.Enter) { CommitNotes(); e.Handled = true; } };
        var file = Fields("文件名", "文件夹", "来源", "大小", "尺寸", "时长", "创建日期", "修改日期");
        var copy = Icon("复制文件名", "copy", () => { if (displayName is not null) CopyRequested?.Invoke(displayName); });
        var first = (Grid)file.Children[0]; first.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        Grid.SetColumn(copy, 2); first.Children.Add(copy);
        Section("文件", file);
        Section("拍摄信息", Fields("拍摄时间", "相机", "镜头", "曝光参数"));
        var location = Fields("地点", "GPS");
        map = new Button { Content = "在地图中打开", Classes = { "ghost", "compact" } };
        AutomationProperties.SetName(map, "在地图中打开");
        map.Click += (_, _) => { if (mapUrl is not null) MapRequested?.Invoke(mapUrl); };
        location.Children.Add(map);
        Section("地点", location);
        AutomationProperties.SetName(search, "搜索 EXIF 字段");
        exifSection = Section("全部 EXIF", new StackPanel { Spacing = 6, Children = { search, exifTable } }, expanded: false);
        exifSection.IsCheckedChanged += (_, _) => ShowTags();
        search.TextChanged += (_, _) => ShowTags();

        scroll = new ScrollViewer { Content = sections, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var content = new Grid { RowDefinitions = new("Auto,*") };
        content.Children.Add(header);
        var body = new Grid { Children = { scroll, empty } }; Grid.SetRow(body, 1); content.Children.Add(body);
        empty.HorizontalAlignment = HorizontalAlignment.Center; empty.VerticalAlignment = VerticalAlignment.Center;
        Child = content;
        Clear();
    }

    private static Button Icon(string label, string icon, Action action)
    {
        var button = new Button { Content = new PhosphorIcon(icon) { Width = 15, Height = 15 }, Classes = { "icon-action" } };
        ToolTip.SetTip(button, label); AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }
    private static TextBlock Text(string label) => new()
    {
        Text = label,
        FontSize = 12,
        Foreground = StudioTheme.InkSecondary,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap
    };
    private ToggleButton Section(string caption, Control body, bool expanded = true, Control? action = null)
    {
        var rotation = new RotateTransform(expanded ? 90 : 0);
        var chevron = new PhosphorIcon("caret-right") { Width = 12, Height = 12, RenderTransform = rotation };
        var title = Text(caption);
        title.FontWeight = FontWeight.SemiBold;
        var toggle = new ToggleButton
        {
            IsChecked = expanded,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Height = 32,
            MinHeight = 0,
            Padding = new Thickness(0, 0, 5, 0),
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { chevron, title } }
        };
        toggle.Resources["ToggleButtonBackgroundChecked"] = Brushes.Transparent;
        toggle.Resources["ToggleButtonForegroundChecked"] = StudioTheme.InkSecondary;
        toggle.Resources["ToggleButtonBackgroundCheckedPointerOver"] = StudioTheme.HoverSurface;
        toggle.Resources["ToggleButtonBackgroundCheckedPressed"] = StudioTheme.HoverSurface;
        AutomationProperties.SetName(toggle, caption);
        sectionToggles.Add(caption, toggle);
        var heading = new Grid { ColumnDefinitions = new("*,Auto"), Children = { toggle } };
        if (action is not null)
        {
            Grid.SetColumn(action, 1);
            heading.Children.Add(action);
        }
        body.IsVisible = expanded;
        body.Margin = new Thickness(5, 3, 4, 9);
        toggle.IsCheckedChanged += (_, _) =>
        {
            body.IsVisible = toggle.IsChecked == true;
            rotation.Angle = body.IsVisible ? 90 : 0;
            if (!updating) SectionsChanged?.Invoke(sectionToggles.Where(p => p.Value.IsChecked != true).Select(p => p.Key).ToArray());
        };
        sections.Children.Add(new Border
        {
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new StackPanel { Spacing = 3, Children = { heading, body } }
        });
        return toggle;
    }
    private StackPanel Fields(params string[] labels)
    {
        var list = new StackPanel { Spacing = 7 };
        foreach (var label in labels)
        {
            var row = new Grid { ColumnDefinitions = new("62,*"), ColumnSpacing = 5 };
            row.Children.Add(Text(label));
            var value = values[label] = Text("—");
            value.Foreground = StudioTheme.InkPrimary;
            Grid.SetColumn(value, 1); row.Children.Add(value);
            list.Children.Add(row);
        }
        return list;
    }

    internal void SetSections(string[]? collapsed)
    {
        if (collapsed is null) return;
        updating = true;
        try
        {
            foreach (var (caption, toggle) in sectionToggles) toggle.IsChecked = !collapsed.Contains(caption);
        }
        finally { updating = false; }
    }

    internal void CommitNotes()
    {
        if (updating || path is null) return;
        var changed = new PhotoNotes(favorite.IsChecked == true, Math.Max(0, rating.SelectedIndex),
            (PhotoPick)Math.Max(0, pick.SelectedIndex), title.Text ?? "", description.Text ?? "");
        if (notes == changed) return;
        notes = changed;
        NotesChanged?.Invoke(path, notes);
    }
    internal void Clear(string message = "选择图片以查看详细信息")
    {
        CommitNotes();
        path = null;
        SetPreview(null);
        empty.Text = message; empty.IsVisible = true; scroll.IsVisible = false;
        exifTable.Content = null;
    }
    internal void SetMode(bool showHistogram)
    {
        updating = true;
        try { previewMode.SelectedIndex = showHistogram ? 1 : 0; }
        finally { updating = false; }
        PresentPreviewMode();
    }
    private void PresentPreviewMode()
    {
        if (previewMode.SelectedIndex == 1 && preview.Source is Bitmap image && !ReferenceEquals(histogramSource, image))
        {
            histogram.SetSource(image);
            histogramSource = image;
        }
        preview.IsVisible = preview.Source is not null && previewMode.SelectedIndex == 0;
        histogram.IsVisible = preview.Source is not null && previewMode.SelectedIndex == 1 && histogram.Available;
        noPreview.IsVisible = !preview.IsVisible && !histogram.IsVisible;
    }
    internal void SetPreview(Bitmap? image)
    {
        preview.Source = image;
        if (image is null) histogramSource = null;
        PresentPreviewMode();
    }
    internal void Show(GalleryFile file, GalleryPhotoMetadata data, PhotoNotes saved, string? name)
    {
        path = file.Path;
        displayName = name ?? Path.GetFileName(path);
        empty.IsVisible = false; scroll.IsVisible = true;
        updating = true;
        try
        {
            notes = saved; favorite.IsChecked = saved.Favorite; rating.SelectedIndex = saved.Rating;
            pick.SelectedIndex = (int)saved.Pick; title.Text = saved.Title; description.Text = saved.Description;
        }
        finally { updating = false; }
        var photo = data.Photo;
        void Set(string field, string? value) => values[field].Text = string.IsNullOrWhiteSpace(value) ? "—" : value;
        Set("文件名", displayName);
        var folder = Path.GetDirectoryName(path);
        Set("文件夹", folder is null ? null : Path.GetFileName(folder) is { Length: > 0 } leaf ? leaf : folder);
        ToolTip.SetTip(values["文件夹"], folder);
        Set("来源", file.Row.SourceLabel);
        Set("大小", file.Length < 0 ? null : file.Length < 1024 ? $"{file.Length} B" : file.Length < 1048576
            ? $"{file.Length / 1024d:0.#} KB" : $"{file.Length / 1048576d:0.##} MB");
        var w = photo.Width; var h = photo.Height;
        if (photo.Orientation is >= 5 and <= 8) (w, h) = (h, w);
        if (w is > 0 && h is > 0)
        {
            int a = w.Value, b = h.Value;
            while (b != 0) (a, b) = (b, a % b);
            Set("尺寸", $"{w} × {h} · {w / a}:{h / a}（{w * (double)h / 1000000:0.##} MP）");
        }
        else Set("尺寸", null);
        Set("时长", data.DurationMs is { } ms ? $"{ms / 1000d:0.###} 秒" : null);
        Set("创建日期", LocalDate(file.Created)); Set("修改日期", LocalDate(file.Modified));
        Set("拍摄时间", photo.DateTimeOriginal?.ToString("yyyy/MM/dd HH:mm:ss"));
        Set("相机", photo.Model is { } model && photo.Make is { } make && !model.StartsWith(make, StringComparison.OrdinalIgnoreCase)
            ? $"{make} {model}" : photo.Model ?? photo.Make);
        Set("镜头", photo.LensModel ?? photo.LensMake);
        var exif = data.Exif;
        Set("曝光参数", string.Join("，", new[] { photo.FocalLengthMm is { } mm ? $"{mm:0.##} mm" : null,
            exif.TryGetValue("ExposureTime",out var time) ? $"{time.TrimEnd('s').Trim()} s" : null,
            photo.FNumber is { } f ? $"f/{f:0.##}" : null, photo.Iso is { } iso ? $"ISO {iso}" : null,
            exif.GetValueOrDefault("ExposureBiasValue") ?? exif.GetValueOrDefault("ExposureCompensation") }.Where(s => !string.IsNullOrWhiteSpace(s))));
        Set("地点", data.Place);
        var coords = photo.Latitude is { } lat && photo.Longitude is { } lon ? FormattableString.Invariant($"{lat:0.######}, {lon:0.######}") : null;
        Set("GPS", coords); mapUrl = coords is null ? null : "https://maps.google.com/?q=" + Uri.EscapeDataString(coords);
        map.IsEnabled = mapUrl is not null;
        tags = exif; ShowTags();
    }
    private static string? LocalDate(long ticks) => ticks > 0 ? new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss") : null;
    private void ShowTags()
    {
        if (exifSection.IsChecked != true) { exifTable.Content = null; return; }
        var query = search.Text?.Trim() ?? "";
        exifTable.Content = new DesktopPhotoExifTable(tags.Where(p => p.Key.Contains(query, StringComparison.OrdinalIgnoreCase)
            || p.Value.Contains(query, StringComparison.OrdinalIgnoreCase)).ToDictionary());
    }
}

internal sealed class PhotoHistogram : Control
{
    private readonly int[][] bins = [new int[64], new int[64], new int[64]];
    private static readonly IBrush[] BrushesRgb = [new SolidColorBrush(Color.FromArgb(100,219,89,84)),
        new SolidColorBrush(Color.FromArgb(100,67,177,122)), new SolidColorBrush(Color.FromArgb(100,93,135,226))];
    private int peak;
    internal bool Available => peak > 0;
    internal void SetSource(Bitmap? source)
    {
        foreach (var channel in bins) Array.Clear(channel);
        peak = 0;
        if (source is not null)
        {
            try
            {
                using var target = new WriteableBitmap(source.PixelSize, source.Dpi, PixelFormat.Bgra8888, AlphaFormat.Unpremul);
                using var buffer = target.Lock();
                source.CopyPixels(buffer, AlphaFormat.Unpremul);
                var pixels = new byte[buffer.RowBytes * buffer.Size.Height];
                Marshal.Copy(buffer.Address, pixels, 0, pixels.Length);
                for (var y = 0; y < buffer.Size.Height; y++)
                    for (var x = 0; x < buffer.Size.Width; x++)
                    {
                        var i = y * buffer.RowBytes + 4 * x;
                        if (pixels[i + 3] == 0) continue;
                        for (var c = 0; c < 3; c++) peak = Math.Max(peak, ++bins[c][pixels[i + 2 - c] >> 2]);
                    }
            }
            catch (Exception e) when (e is NotSupportedException or InvalidOperationException) { }
        }
        InvalidateVisual();
    }
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (peak == 0) return;
        for (var c = 0; c < bins.Length; c++)
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(0, Bounds.Height), true);
                for (var i = 0; i < bins[c].Length; i++)
                    g.LineTo(new Point(i * Bounds.Width / 63, Bounds.Height * (1 - Math.Sqrt((double)bins[c][i] / peak))));
                g.LineTo(new Point(Bounds.Width, Bounds.Height)); g.EndFigure(true);
            }
            context.DrawGeometry(BrushesRgb[c], null, geometry);
        }
    }
}
