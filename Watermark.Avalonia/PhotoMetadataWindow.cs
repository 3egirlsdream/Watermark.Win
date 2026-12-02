using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia;

/// <summary>Displays a photographer-friendly EXIF summary and searchable raw EXIF table in an FKFinder modal.</summary>
public sealed class PhotoMetadataWindow : Window
{
    private readonly WMWorkspaceMedia media;
    private readonly IReadOnlyDictionary<string, string> snapshot;
    private readonly PhotoExifDialog overlay;

    public PhotoMetadataWindow(WMWorkspaceMedia media)
    {
        this.media = media;
        Title = "照片信息 · " + media.DisplayName;
        Width = 620;
        Height = 640;
        NativeDialogs.ConfigureClientOverlay(this);

        snapshot = media.Artifact.Exif.Count == 0 && media.Artifact.Metadata is { } metadata
            ? metadata.ToExifDictionary()
            : media.Artifact.Exif;

        var backdrop = new Grid();
        var content = BuildContent(media, snapshot);
        overlay = new PhotoExifDialog(this, backdrop, content, Title, () => Close());
        Content = new Grid { Children = { backdrop, overlay } };
        Opened += (_, _) => UpdateLayout();
    }

    internal Task ShowInWorkbenchAsync(Window owner)
    {
        if (owner is DesktopChromeWindow { WindowOverlayHost: { } host } && owner.Content is Control background)
            return NativeDialogs.ShowInHostAsync(owner, host, background,
                (o, bg) => new PhotoExifDialog(o, bg, BuildContent(media, snapshot), Title ?? "照片信息"));
        return NativeDialogs.ShowOverClientAsync(owner, this, overlay);
    }

    private static Control BuildContent(WMWorkspaceMedia media, IReadOnlyDictionary<string, string> snapshot)
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), Background = Brushes.Transparent };
        TextElement.SetFontFamily(root, StudioTheme.UiFont);

        var dims = media.Artifact.Width > 0 && media.Artifact.Height > 0
            ? $"{media.Artifact.Width} × {media.Artifact.Height} px · 共 {snapshot.Count} 项元数据"
            : $"共 {snapshot.Count} 项元数据";
        var metaBar = new Border
        {
            Padding = new Thickness(16, 10, 16, 0),
            Child = new TextBlock { Text = dims, Classes = { "settings-description" } }
        };
        root.Children.Add(metaBar);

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
                cellStack.Children.Add(new TextBlock { Text = summaryItems[i].Label, FontSize = 11, Foreground = StudioTheme.InkMuted });
                cellStack.Children.Add(new TextBlock
                {
                    Text = summaryItems[i].Value, FontSize = 12, FontWeight = FontWeight.SemiBold,
                    Foreground = StudioTheme.InkPrimary, TextTrimming = TextTrimming.CharacterEllipsis
                });
                var tile = new Border
                {
                    Child = cellStack, Classes = { "settings-group" }, Padding = new Thickness(10, 7)
                };
                Grid.SetColumn(tile, i % 2); Grid.SetRow(tile, i / 2);
                summaryGrid.Children.Add(tile);
            }
            var summaryWrap = new Border
            {
                Child = summaryGrid, Padding = new Thickness(16, 12, 16, 10),
                BorderBrush = StudioTheme.DialogDivider, BorderThickness = new Thickness(0, 0, 0, 1)
            };
            Grid.SetRow(summaryWrap, 1);
            root.Children.Add(summaryWrap);
        }

        var searchBox = new TextBox
        {
            Watermark = "搜索 EXIF 字段名或数值（如 ISO、Lens、Aperture）...",
            FontSize = 12, Height = 32, MinHeight = 32, Padding = new Thickness(10, 0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(searchBox, "搜索 EXIF 字段");
        var searchWrap = new Border { Child = searchBox, Padding = new Thickness(16, 10) };
        Grid.SetRow(searchWrap, 2);
        root.Children.Add(searchWrap);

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
        public PhotoExifDialog(Window owner, Control background, Control content, string title, Action? requestClose = null)
            : base(owner, background, content, 580, "desktop-photo-exif", title, false,
                () => { }, () => Task.CompletedTask, requestClose: requestClose)
        {
        }

        protected override Size? FrameSizeForViewport(Size viewport)
        {
            var height = Math.Min(640, Math.Max(360, viewport.Height - 72));
            var width = Math.Min(580, Math.Max(320, viewport.Width - 48));
            return new Size(width, height);
        }
    }
}
