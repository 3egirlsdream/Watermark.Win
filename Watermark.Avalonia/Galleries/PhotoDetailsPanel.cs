using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal sealed partial class PhotoDetailsPanel : Border
{
    private readonly StackPanel sections = new() { Spacing = 8, Margin = new Thickness(12, 8, 12, 16) };
    private readonly TextBlock empty = new()
    {
        Text = "选择图片以查看详细信息",
        FontSize = 12.5,
        Foreground = StudioTheme.InkMuted,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        MaxWidth = 220
    };
    private readonly StackPanel emptyContainer;
    private readonly Image preview = new() { Stretch = Stretch.Uniform };
    private readonly PhotoHistogram histogram = new();
    private Bitmap? histogramSource;
    private readonly StackPanel noPreview;
    private readonly NativeSelect previewMode = new()
    {
        ItemsSource = new[] { "缩略图", "直方图" },
        SelectedIndex = 0,
        Height = 26,
        MinHeight = 26,
        MinWidth = 84
    };
    private readonly TextBox title = new() { Watermark = "添加标题…" };
    private readonly TextBox description = new()
    {
        Watermark = "添加描述或备注…",
        AcceptsReturn = true,
        MinHeight = 64,
        MaxHeight = 104,
        Padding = new Thickness(10, 7),
        VerticalContentAlignment = VerticalAlignment.Top,
        TextWrapping = TextWrapping.Wrap
    };
    private readonly Dictionary<string, TextBlock> values = [];
    private readonly Button map;
    private readonly TextBox search = new() { Watermark = "搜索 EXIF 字段或数值" };
    private readonly ContentControl exifTable = new();
    private readonly Border exifTableFrame;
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

        var headerGrid = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 2 };
        headerGrid.Children.Add(new TextBlock
        {
            Text = "详细信息",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkPrimary,
            VerticalAlignment = VerticalAlignment.Center
        });
        void HeaderAction(string label, string icon, Action action, int column)
        {
            var button = Icon(label, icon, action);
            Grid.SetColumn(button, column);
            headerGrid.Children.Add(button);
        }
        HeaderAction("刷新详细信息", "arrows-clockwise", () => RefreshRequested?.Invoke(), 1);
        HeaderAction("收起详细信息", "x", () => CloseRequested?.Invoke(), 2);
        var header = new Border
        {
            Height = 40,
            Padding = new Thickness(14, 0, 8, 0),
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = headerGrid
        };

        var noPreviewIcon = new PhosphorIcon("image", "light") { Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Center };
        TextElement.SetForeground(noPreviewIcon, StudioTheme.InkSubtle);
        noPreview = new StackPanel
        {
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                noPreviewIcon,
                new TextBlock { Text = "暂无可用预览", FontSize = 11.5, Foreground = StudioTheme.InkSubtle, HorizontalAlignment = HorizontalAlignment.Center }
            }
        };

        AutomationProperties.SetName(previewMode, "预览方式");
        var previewStage = new Border
        {
            Height = 148,
            CornerRadius = StudioTheme.RadiusMd,
            Background = StudioTheme.SubtleSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6),
            ClipToBounds = true,
            Child = new Grid { Children = { preview, histogram, noPreview } }
        };
        previewMode.SelectionChanged += (_, _) =>
        {
            PresentPreviewMode();
            if (!updating) PreviewModeChanged?.Invoke(previewMode.SelectedIndex == 1);
        };
        var tones = new Grid { ColumnDefinitions = new("*,*,*"), Margin = new Thickness(2, 0) };
        var dark = ToneLabel("阴影");
        var mid = ToneLabel("中间调");
        var light = ToneLabel("高光");
        mid.HorizontalAlignment = HorizontalAlignment.Center;
        light.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(mid, 1);
        Grid.SetColumn(light, 2);
        tones.Children.Add(dark);
        tones.Children.Add(mid);
        tones.Children.Add(light);
        tones[!IsVisibleProperty] = histogram[!IsVisibleProperty];
        Section("预览", new StackPanel { Spacing = 5, Children = { previewStage, tones } }, action: previewMode);

        AutomationProperties.SetName(title, "标题");
        AutomationProperties.SetName(description, "描述");
        Section("整理", new StackPanel { Spacing = 8, Children = { CreateMarksBar(), CreateTagsEditor(), title, description } });

        title.LostFocus += (_, _) => CommitNotes();
        description.LostFocus += (_, _) => CommitNotes();
        title.KeyDown += (_, e) => { if (e.Key == global::Avalonia.Input.Key.Enter) { CommitNotes(); e.Handled = true; } };

        var (fileCard, firstFileRow) = FieldsCard("文件名", "文件夹", "来源", "大小", "尺寸", "时长", "创建日期", "修改日期");
        var copy = Icon("复制文件名", "copy", () => { if (displayName is not null) CopyRequested?.Invoke(displayName); });
        copy.Width = copy.Height = copy.MinWidth = copy.MinHeight = 22;
        copy.Padding = new Thickness(3);
        copy.VerticalAlignment = VerticalAlignment.Top;
        firstFileRow.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        Grid.SetColumn(copy, 2);
        firstFileRow.Children.Add(copy);
        Section("文件", fileCard);

        Section("拍摄信息", FieldsCard("拍摄时间", "相机", "镜头", "曝光参数").Card);

        var (locationCard, _) = FieldsCard("地点", "GPS");
        var mapIcon = new PhosphorIcon("globe") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        map = new Button
        {
            Classes = { "secondary", "compact" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { mapIcon, new TextBlock { Text = "在地图中打开", FontSize = 12, VerticalAlignment = VerticalAlignment.Center } }
            }
        };
        AutomationProperties.SetName(map, "在地图中打开");
        map.Click += (_, _) => { if (mapUrl is not null) MapRequested?.Invoke(mapUrl); };
        Section("地点", new StackPanel { Spacing = 8, Children = { locationCard, map } });

        AutomationProperties.SetName(search, "搜索 EXIF 字段");
        exifTableFrame = new Border
        {
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusMd,
            ClipToBounds = true,
            MaxHeight = 320,
            IsVisible = false,
            Child = exifTable
        };
        exifSection = Section("全部 EXIF", new StackPanel { Spacing = 8, Children = { search, exifTableFrame } }, expanded: false, showDivider: false);
        exifSection.IsCheckedChanged += (_, _) => ShowTags();
        search.TextChanged += (_, _) => ShowTags();

        var emptyIcon = new PhosphorIcon("info", "light") { Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(emptyIcon, StudioTheme.InkMuted);
        var emptyMedallion = new Border
        {
            Width = 46, Height = 46,
            CornerRadius = new CornerRadius(12),
            Background = StudioTheme.SubtleSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = emptyIcon
        };
        emptyContainer = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(20),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { emptyMedallion, empty }
        };

        scroll = new ScrollViewer { Content = sections, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var content = new Grid { RowDefinitions = new("Auto,*") };
        content.Children.Add(header);
        var body = new Grid { Children = { scroll, emptyContainer } };
        Grid.SetRow(body, 1);
        content.Children.Add(body);
        Child = content;
        Clear();
    }

    private static Button Icon(string label, string icon, Action action)
    {
        var button = new Button { Content = new PhosphorIcon(icon) { Width = 15, Height = 15 }, Classes = { "icon-action" } };
        ToolTip.SetTip(button, label);
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock ToneLabel(string text) => new()
    {
        Text = text,
        FontSize = 10.5,
        Foreground = StudioTheme.InkSubtle
    };

    private static TextBlock Text(string label) => new()
    {
        Text = label,
        FontSize = 12,
        Foreground = StudioTheme.InkSecondary,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap
    };

    private ToggleButton Section(string caption, Control body, bool expanded = true, Control? action = null, bool showDivider = true)
    {
        var rotation = new RotateTransform(expanded ? 90 : 0);
        var chevron = new PhosphorIcon("caret-right") { Width = 11, Height = 11, RenderTransform = rotation, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(chevron, StudioTheme.InkMuted);
        var sectionTitle = new TextBlock
        {
            Text = caption,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkPrimary,
            VerticalAlignment = VerticalAlignment.Center
        };
        var toggle = new ToggleButton
        {
            IsChecked = expanded,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Height = 30,
            MinHeight = 0,
            Padding = new Thickness(4, 0, 6, 0),
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { chevron, sectionTitle } }
        };
        toggle.Resources["ToggleButtonBackgroundChecked"] = Brushes.Transparent;
        toggle.Resources["ToggleButtonForegroundChecked"] = StudioTheme.InkPrimary;
        toggle.Resources["ToggleButtonBackgroundCheckedPointerOver"] = StudioTheme.HoverSurface;
        toggle.Resources["ToggleButtonBackgroundCheckedPressed"] = StudioTheme.HoverSurface;
        AutomationProperties.SetName(toggle, caption);
        sectionToggles.Add(caption, toggle);
        var heading = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { toggle } };
        if (action is not null)
        {
            action.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(action, 1);
            heading.Children.Add(action);
        }
        body.IsVisible = expanded;
        body.Margin = new Thickness(2, 4, 2, 10);
        toggle.IsCheckedChanged += (_, _) =>
        {
            body.IsVisible = toggle.IsChecked == true;
            rotation.Angle = body.IsVisible ? 90 : 0;
            if (!updating) SectionsChanged?.Invoke(sectionToggles.Where(p => p.Value.IsChecked != true).Select(p => p.Key).ToArray());
        };
        sections.Children.Add(new Border
        {
            BorderBrush = StudioTheme.DialogDivider,
            BorderThickness = new Thickness(0, 0, 0, showDivider ? 1 : 0),
            Padding = new Thickness(0, 0, 0, showDivider ? 4 : 0),
            Child = new StackPanel { Spacing = 2, Children = { heading, body } }
        });
        return toggle;
    }

    private (Border Card, Grid FirstRow) FieldsCard(params string[] labels)
    {
        var list = new StackPanel();
        Grid? firstRow = null;
        for (var i = 0; i < labels.Length; i++)
        {
            var label = labels[i];
            var key = new TextBlock
            {
                Text = label,
                FontSize = 11.5,
                Foreground = StudioTheme.InkMuted,
                VerticalAlignment = VerticalAlignment.Top,
                LineHeight = 17
            };
            var value = values[label] = new TextBlock
            {
                Text = "—",
                FontSize = 12,
                Foreground = StudioTheme.InkPrimary,
                VerticalAlignment = VerticalAlignment.Top,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17
            };
            var row = new Grid { ColumnDefinitions = new("64,*"), ColumnSpacing = 8 };
            row.Children.Add(key);
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            firstRow ??= row;
            list.Children.Add(new Border
            {
                Padding = new Thickness(10, 6.5),
                BorderBrush = StudioTheme.DialogDivider,
                BorderThickness = new Thickness(0, 0, 0, i + 1 < labels.Length ? 1 : 0),
                Child = row
            });
        }
        var card = new Border
        {
            Background = StudioTheme.DialogGroupSurface,
            CornerRadius = StudioTheme.RadiusMd,
            ClipToBounds = true,
            Child = list
        };
        return (card, firstRow!);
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

    internal void CommitNotes() => CommitNotes(notes);

    private void CommitNotes(PhotoNotes change)
    {
        if (updating || path is null) return;
        var changed = change with { Title = title.Text ?? "", Description = description.Text ?? "" };
        if (notes == changed) return;
        SetMarks(changed);
        NotesChanged?.Invoke(path, changed);
    }

    internal void Clear(string message = "选择图片以查看详细信息")
    {
        CommitNotes();
        path = null;
        focusTagWhenReady = false;
        tagInput.Text = "";
        SetPreview(null);
        empty.Text = message;
        emptyContainer.IsVisible = true;
        scroll.IsVisible = false;
        exifTable.Content = null;
        exifTableFrame.IsVisible = false;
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
        emptyContainer.IsVisible = false;
        scroll.IsVisible = true;
        updating = true;
        try
        {
            SetMarks(saved);
            title.Text = saved.Title;
            description.Text = saved.Description;
        }
        finally { updating = false; }
        if (focusTagWhenReady) FocusTagEditorWhenReady();
        var photo = data.Photo;
        void Set(string field, string? value) => values[field].Text = string.IsNullOrWhiteSpace(value) ? "—" : value;
        Set("文件名", displayName);
        var folder = Path.GetDirectoryName(path);
        Set("文件夹", folder is null ? null : Path.GetFileName(folder) is { Length: > 0 } leaf ? leaf : folder);
        ToolTip.SetTip(values["文件夹"], folder);
        Set("来源", file.Row.SourceLabel);
        Set("大小", file.Row.Facts?.SizeText);
        var w = photo.Width;
        var h = photo.Height;
        if (photo.Orientation is >= 5 and <= 8) (w, h) = (h, w);
        if (w is > 0 && h is > 0)
        {
            int a = w.Value, b = h.Value;
            while (b != 0) (a, b) = (b, a % b);
            Set("尺寸", $"{w} × {h} · {w / a}:{h / a}（{w * (double)h / 1000000:0.##} MP）");
        }
        else Set("尺寸", null);
        Set("时长", data.DurationMs is { } ms ? $"{ms / 1000d:0.###} 秒" : null);
        Set("创建日期", LocalDate(file.Created));
        Set("修改日期", LocalDate(file.Modified));
        Set("拍摄时间", photo.DateTimeOriginal?.ToString("yyyy/MM/dd HH:mm:ss"));
        Set("相机", photo.Model is { } model && photo.Make is { } make && !model.StartsWith(make, StringComparison.OrdinalIgnoreCase)
            ? $"{make} {model}" : photo.Model ?? photo.Make);
        Set("镜头", photo.LensModel ?? photo.LensMake);
        var exif = data.Exif;
        Set("曝光参数", string.Join("，", new[]
        {
            photo.FocalLengthMm is { } mm ? $"{mm:0.##} mm" : null,
            exif.TryGetValue("ExposureTime", out var time) ? $"{time.TrimEnd('s').Trim()} s" : null,
            photo.FNumber is { } f ? $"f/{f:0.##}" : null,
            photo.Iso is { } iso ? $"ISO {iso}" : null,
            exif.GetValueOrDefault("ExposureBiasValue") ?? exif.GetValueOrDefault("ExposureCompensation")
        }.Where(s => !string.IsNullOrWhiteSpace(s))));
        Set("地点", data.Place);
        var coords = photo.Latitude is { } lat && photo.Longitude is { } lon ? FormattableString.Invariant($"{lat:0.######}, {lon:0.######}") : null;
        Set("GPS", coords);
        mapUrl = coords is null ? null : "https://maps.google.com/?q=" + Uri.EscapeDataString(coords);
        map.IsEnabled = mapUrl is not null;
        tags = exif;
        ShowTags();
    }

    private static string? LocalDate(long ticks) => ticks > 0 ? new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss") : null;

    private void ShowTags()
    {
        if (exifSection.IsChecked != true)
        {
            exifTable.Content = null;
            exifTableFrame.IsVisible = false;
            return;
        }
        var query = search.Text?.Trim() ?? "";
        exifTable.Content = new DesktopPhotoExifTable(tags.Where(p => p.Key.Contains(query, StringComparison.OrdinalIgnoreCase)
            || p.Value.Contains(query, StringComparison.OrdinalIgnoreCase)).ToDictionary());
        exifTableFrame.IsVisible = true;
    }
}

internal sealed class PhotoHistogram : Control
{
    private readonly int[][] bins = [new int[64], new int[64], new int[64]];
    private static readonly IBrush[] FillBrushes =
    [
        new SolidColorBrush(Color.FromArgb(84, 219, 89, 84)),
        new SolidColorBrush(Color.FromArgb(84, 67, 177, 122)),
        new SolidColorBrush(Color.FromArgb(84, 93, 135, 226))
    ];
    private static readonly Pen[] StrokePens =
    [
        new(new SolidColorBrush(Color.FromArgb(190, 219, 89, 84)), 1.25),
        new(new SolidColorBrush(Color.FromArgb(190, 67, 177, 122)), 1.25),
        new(new SolidColorBrush(Color.FromArgb(190, 93, 135, 226)), 1.25)
    ];
    private static readonly Pen GuidePen = new(new SolidColorBrush(Color.FromArgb(28, 100, 116, 139)), 1);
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
        if (peak == 0 || Bounds.Width <= 0 || Bounds.Height <= 0) return;

        // Quarter-stop tone guides (shadows / midtones / highlights)
        for (var q = 1; q <= 3; q++)
        {
            var x = Bounds.Width * q / 4;
            context.DrawLine(GuidePen, new Point(x, 4), new Point(x, Bounds.Height));
        }

        var topPad = 6.0;
        var usableHeight = Math.Max(1, Bounds.Height - topPad);
        for (var c = 0; c < bins.Length; c++)
        {
            var fillGeometry = new StreamGeometry();
            var strokeGeometry = new StreamGeometry();
            using (var g = fillGeometry.Open())
            using (var s = strokeGeometry.Open())
            {
                g.BeginFigure(new Point(0, Bounds.Height), true);
                for (var i = 0; i < bins[c].Length; i++)
                {
                    var pt = new Point(i * Bounds.Width / 63, topPad + usableHeight * (1 - Math.Sqrt((double)bins[c][i] / peak)));
                    g.LineTo(pt);
                    if (i == 0) s.BeginFigure(pt, false);
                    else s.LineTo(pt);
                }
                g.LineTo(new Point(Bounds.Width, Bounds.Height));
                g.EndFigure(true);
                s.EndFigure(false);
            }
            context.DrawGeometry(FillBrushes[c], null, fillGeometry);
            context.DrawGeometry(null, StrokePens[c], strokeGeometry);
        }
    }
}
