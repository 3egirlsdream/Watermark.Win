using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>Displays a photographer-friendly EXIF summary and searchable raw EXIF table.</summary>
public sealed class PhotoMetadataWindow : Window
{
    private readonly PhotoExifDialog overlay;

    public PhotoMetadataWindow(WMWorkspaceMedia media)
    {
        Title = "照片信息 · " + media.DisplayName;
        Width = 620;
        Height = 640;
        NativeDialogs.ConfigureClientOverlay(this);

        var snapshot = media.Artifact.Exif.Count == 0 && media.Artifact.Metadata is { } metadata
            ? metadata.ToExifDictionary()
            : media.Artifact.Exif;

        var backdrop = new Grid { Background = new SolidColorBrush(Color.Parse("#660F172A")) };
        var content = BuildContent(media, snapshot, () => Close());
        overlay = new PhotoExifDialog(this, backdrop, content);
        Content = new Grid { Children = { backdrop, overlay } };
        Opened += (_, _) => UpdateLayout();
    }

    internal Task ShowInWorkbenchAsync(Window owner) => NativeDialogs.ShowOverClientAsync(owner, this, overlay);

    private static Control BuildContent(WMWorkspaceMedia media, IReadOnlyDictionary<string, string> snapshot, Action close)
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), Background = StudioTheme.ChromeSurface };
        TextElement.SetFontFamily(root, StudioTheme.UiFont);

        // Header
        var titleStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = media.DisplayName, FontSize = 15, FontWeight = FontWeight.Bold,
            Foreground = StudioTheme.InkPrimary, TextTrimming = TextTrimming.CharacterEllipsis
        });
        var dims = media.Artifact.Width > 0 && media.Artifact.Height > 0
            ? $"{media.Artifact.Width} × {media.Artifact.Height} px · 共 {snapshot.Count} 项元数据"
            : $"共 {snapshot.Count} 项元数据";
        titleStack.Children.Add(new TextBlock { Text = dims, FontSize = 11, Foreground = StudioTheme.InkMuted });

        var closeIcon = new PhosphorIcon("x") { Width = 16, Height = 16 };
        TextElement.SetForeground(closeIcon, StudioTheme.InkSecondary);
        var closeBtn = new Button
        {
            Content = closeIcon, Width = 30, Height = 30, MinWidth = 0, MinHeight = 0, Padding = default,
            CornerRadius = new CornerRadius(7), Background = Brushes.Transparent, BorderThickness = default,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(closeBtn, "关闭照片信息");
        closeBtn.Click += (_, _) => close();

        var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        headerGrid.Children.Add(titleStack);
        Grid.SetColumn(closeBtn, 1); headerGrid.Children.Add(closeBtn);
        var header = new Border
        {
            Child = headerGrid, Padding = new Thickness(18, 14),
            BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(0, 0, 0, 1)
        };
        root.Children.Add(header);

        // Quick photography summary card
        var summaryItems = new (string Label, string? Value)[]
        {
            ("相机", Pick(snapshot, "Model", "CameraModelName", "Make")),
            ("镜头", Pick(snapshot, "LensModel", "Lens", "LensID")),
            ("焦距", Pick(snapshot, "FocalLength")),
            ("光圈", FormatPrefix(Pick(snapshot, "FNumber", "ApertureValue"), "f/")),
            ("快门", FormatSuffix(Pick(snapshot, "ExposureTime", "ShutterSpeedValue"), "s")),
            ("ISO", FormatPrefix(Pick(snapshot, "ISO", "ISOSpeedRatings", "PhotographicSensitivity"), "ISO ")),
            ("拍摄时间", Pick(snapshot, "DateTimeOriginal", "CreateDate", "DateTime")),
            ("作者", Pick(snapshot, "Artist", "Author", "Creator"))
        }.Where(x => !string.IsNullOrWhiteSpace(x.Value)).ToArray();

        if (summaryItems.Length > 0)
        {
            var summaryGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8, RowSpacing = 8 };
            var rows = (summaryItems.Length + 1) / 2;
            summaryGrid.RowDefinitions = new RowDefinitions(string.Join(',', Enumerable.Repeat("Auto", rows)));
            for (var i = 0; i < summaryItems.Length; i++)
            {
                var cellStack = new StackPanel { Spacing = 2 };
                cellStack.Children.Add(new TextBlock { Text = summaryItems[i].Label, FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.InkMuted });
                cellStack.Children.Add(new TextBlock
                {
                    Text = summaryItems[i].Value, FontSize = 12, FontWeight = FontWeight.SemiBold,
                    Foreground = StudioTheme.InkPrimary, TextTrimming = TextTrimming.CharacterEllipsis
                });
                var tile = new Border
                {
                    Child = cellStack, Background = StudioTheme.PanelSurface, BorderBrush = StudioTheme.Border,
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7)
                };
                Grid.SetColumn(tile, i % 2); Grid.SetRow(tile, i / 2);
                summaryGrid.Children.Add(tile);
            }
            var summaryWrap = new Border
            {
                Child = summaryGrid, Padding = new Thickness(18, 12, 18, 10),
                BorderBrush = StudioTheme.Border, BorderThickness = new Thickness(0, 0, 0, 1)
            };
            Grid.SetRow(summaryWrap, 1);
            root.Children.Add(summaryWrap);
        }

        // Search box
        var searchBox = new TextBox
        {
            Watermark = "搜索 EXIF 字段名或数值（如 ISO、Lens、Aperture）...",
            FontSize = 12, Height = 34, MinHeight = 0, Padding = new Thickness(10, 0),
            CornerRadius = new CornerRadius(8), BorderBrush = StudioTheme.BorderStrong, BorderThickness = new Thickness(1),
            Background = StudioTheme.PanelSurface, VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(searchBox, "搜索 EXIF 字段");
        var searchWrap = new Border { Child = searchBox, Padding = new Thickness(18, 10) };
        Grid.SetRow(searchWrap, 2);
        root.Children.Add(searchWrap);

        // Filtered table host
        var tableHost = new Grid();
        tableHost.Children.Add(new DesktopPhotoExifTable(snapshot));
        searchBox.TextChanged += (_, _) =>
        {
            var q = (searchBox.Text ?? "").Trim();
            var filtered = string.IsNullOrEmpty(q)
                ? snapshot
                : snapshot.Where(kv =>
                    kv.Key.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    (kv.Value?.Contains(q, StringComparison.OrdinalIgnoreCase) == true))
                    .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            tableHost.Children.Clear();
            tableHost.Children.Add(new DesktopPhotoExifTable(filtered));
        };
        Grid.SetRow(tableHost, 3);
        root.Children.Add(tableHost);

        return root;
    }

    private static string? Pick(IReadOnlyDictionary<string, string> map, params string[] keys)
    {
        foreach (var key in keys)
            foreach (var pair in map)
                if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(pair.Value))
                    return pair.Value.Trim();
        return null;
    }

    private static string? FormatPrefix(string? v, string prefix) =>
        string.IsNullOrWhiteSpace(v) ? null : v.StartsWith(prefix.Trim(), StringComparison.OrdinalIgnoreCase) ? v : prefix + v;
    private static string? FormatSuffix(string? v, string suffix) =>
        string.IsNullOrWhiteSpace(v) ? null : v.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? v : v + suffix;

    private sealed class PhotoExifDialog : DesktopModalDialog<bool>
    {
        public PhotoExifDialog(Window owner, Control background, Control content)
            : base(owner, background, content, 580, "desktop-photo-exif", owner.Title!, false,
                () => { }, () => Task.CompletedTask, requestClose: owner.Close)
        {
            Frame.Background = StudioTheme.ChromeSurface;
            Frame.CornerRadius = new CornerRadius(12);
            Frame.ClipToBounds = true;
            Frame.BorderBrush = StudioTheme.Border;
            Frame.BorderThickness = new Thickness(1);
            Frame.BoxShadow = StudioTheme.FloatingShadow;
        }

        protected override Size? FrameSizeForViewport(Size viewport)
        {
            var height = Math.Min(640, Math.Max(360, viewport.Height * .86));
            var width = Math.Min(580, Math.Max(320, viewport.Width - 48));
            return new Size(width, height);
        }
    }
}
