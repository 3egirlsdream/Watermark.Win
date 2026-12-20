using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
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

        var xmpKeys = media.Artifact.Metadata?.XmpKeys ?? [];
        var xmpSet = xmpKeys.Count > 0
            ? new HashSet<string>(xmpKeys, StringComparer.OrdinalIgnoreCase)
            : null;
        var summaryItems = new (string Label, string? Value, bool FromXmp)[]
        {
            CreateSummaryItem("相机", snapshot, xmpSet, "Model", "CameraModelName", "Make"),
            CreateSummaryItem("镜头", snapshot, xmpSet, "LensModel", "Lens", "LensID"),
            CreateSummaryItem("焦距", snapshot, xmpSet, "FocalLength"),
            CreateSummaryItem("光圈", snapshot, xmpSet, FormatPrefix, "FNumber", "ApertureValue"),
            CreateSummaryItem("快门", snapshot, xmpSet, FormatSuffix, "ExposureTime", "ShutterSpeedValue"),
            CreateSummaryItem("ISO", snapshot, xmpSet, FormatPrefixIso, "ISO", "ISOSpeedRatings", "PhotographicSensitivity"),
            CreateSummaryItem("拍摄时间", snapshot, xmpSet, "DateTimeOriginal", "CreateDate", "DateTime"),
            CreateSummaryItem("作者", snapshot, xmpSet, "Artist", "Author", "Creator")
        }.Where(x => !string.IsNullOrWhiteSpace(x.Value)).ToArray();

        if (summaryItems.Length > 0)
        {
            var summaryGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8, RowSpacing = 8 };
            var rows = (summaryItems.Length + 1) / 2;
            summaryGrid.RowDefinitions = new RowDefinitions(string.Join(',', Enumerable.Repeat("Auto", rows)));
            for (var i = 0; i < summaryItems.Length; i++)
            {
                var cellStack = new StackPanel { Spacing = 2 };
                Control labelControl = new TextBlock { Text = summaryItems[i].Label, FontSize = 11, Foreground = StudioTheme.InkMuted, VerticalAlignment = VerticalAlignment.Center };
                if (summaryItems[i].FromXmp)
                {
                    labelControl = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 5,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children = { labelControl, PhotoDetailsPanel.CreateXmpBadge() }
                    };
                }
                cellStack.Children.Add(labelControl);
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
            Watermark = "搜索 EXIF 字段名或数值（如 ISO、Lens、Aperture、XMP）...",
            FontSize = 12, Height = 32, MinHeight = 32, Padding = new Thickness(10, 0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(searchBox, "搜索 EXIF 字段");
        var searchWrap = new Border { Child = searchBox, Padding = new Thickness(16, 10) };
        Grid.SetRow(searchWrap, 2);
        root.Children.Add(searchWrap);

        var tableHost = new Grid();
        tableHost.Children.Add(new DesktopPhotoExifTable(snapshot, xmpKeys));
        searchBox.TextChanged += (_, _) =>
        {
            var q = (searchBox.Text ?? "").Trim();
            var filtered = string.IsNullOrEmpty(q)
                ? snapshot
                : snapshot.Where(kv =>
                    (xmpSet?.Contains(kv.Key) == true && q.Equals("xmp", StringComparison.OrdinalIgnoreCase)) ||
                    kv.Key.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    (kv.Value?.Contains(q, StringComparison.OrdinalIgnoreCase) == true))
                    .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            tableHost.Children.Clear();
            tableHost.Children.Add(new DesktopPhotoExifTable(filtered, xmpKeys));
        };
        Grid.SetRow(tableHost, 3);
        root.Children.Add(tableHost);

        return root;
    }

    private static (string Label, string? Value, bool FromXmp) CreateSummaryItem(
        string label,
        IReadOnlyDictionary<string, string> map,
        HashSet<string>? xmpSet,
        params string[] keys) =>
        CreateSummaryItem(label, map, xmpSet, static v => v, keys);

    private static (string Label, string? Value, bool FromXmp) CreateSummaryItem(
        string label,
        IReadOnlyDictionary<string, string> map,
        HashSet<string>? xmpSet,
        Func<string?, string?> format,
        params string[] keys)
    {
        var (matchedKey, rawValue) = PickWithKey(map, keys);
        return (label, format(rawValue), matchedKey is not null && xmpSet?.Contains(matchedKey) == true);
    }

    private static (string? Key, string? Value) PickWithKey(IReadOnlyDictionary<string, string> map, params string[] keys)
    {
        foreach (var key in keys)
            foreach (var pair in map)
                if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(pair.Value))
                    return (pair.Key, pair.Value.Trim());
        return (null, null);
    }

    private static string? FormatPrefix(string? v) => FormatPrefix(v, "f/");
    private static string? FormatPrefixIso(string? v) => FormatPrefix(v, "ISO ");
    private static string? FormatSuffix(string? v) => FormatSuffix(v, "s");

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
