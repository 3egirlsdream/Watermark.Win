using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.Shared.Models;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

public sealed class MobileActionDrawer : UserControl, IDisposable
{
    private readonly MobileThumbnailAndMetadataService imaging;
    private readonly IMobileStudioRouter router;
    private readonly Action close;
    private readonly Action<Func<Task>> run;
    private readonly CancellationToken actionToken;
    private readonly List<NativePreviewBitmapCache.Lease> leases = [];
    private CancellationTokenSource? preview;
    private MobileStudioLaunchContext? shown;
    private ScrollViewer? scroll;

    internal double ScrollOffsetY => scroll?.Offset.Y ?? 0;

    public MobileActionDrawer(MobileThumbnailAndMetadataService imaging, IMobileStudioRouter router,
        Action close, Action<Func<Task>> run, CancellationToken ct = default)
    {
        this.imaging = imaging;
        this.router = router;
        this.close = close;
        this.run = run;
        actionToken = ct;
        Focusable = true;
    }

    public void Present(MobileStudioLaunchContext context)
    {
        if (shown is { } previous && previous.ActiveGalleryId == context.ActiveGalleryId &&
            previous.IsExternalGallery == context.IsExternalGallery && previous.IsExternalOffline == context.IsExternalOffline &&
            previous.Entries.SequenceEqual(context.Entries)) return;

        Dispose();
        if (context.Entries.Count == 0) return;
        shown = context;
        var token = (preview = CancellationTokenSource.CreateLinkedTokenSource(actionToken)).Token;
        var entries = context.Entries;
        var count = entries.Count;
        var online = !context.IsExternalOffline;
        var first = entries[0];
        var summary = MutedText(Summary(entries), 12);
        var previews = new Grid { Width = 44 + (Math.Min(count, 3) - 1) * 11, Height = 48, Margin = new(0, 0, 8, 0) };
        for (var i = Math.Min(count, 3) - 1; i >= 0; i--)
        {
            var image = new Image { Stretch = Stretch.UniformToFill };
            var tile = new Border
            {
                Width = 40, Height = 40, CornerRadius = new(9), ClipToBounds = true,
                BorderBrush = Brushes.White, BorderThickness = new(1.5), Child = image,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new(i * 11, 2 + i * 3, 0, 0),
                BoxShadow = StudioTheme.ThumbnailShadow
            };
            Surface(tile, "SurfaceMutedBrush");
            previews.Children.Add(tile);
            var entry = entries[i];
            run(() => LoadThumbnailAsync(entry, image, token));
        }
        if (count == 1 && online) run(() => LoadMetadataAsync(first, summary, token));
        var closeButton = CloseCircleButton("关闭功能菜单", close);
        var headerCopy = Column(2, Text($"已选 {count} 张照片", 17, true), summary);
        headerCopy.Margin = new Thickness(0, 0, 8, 0);
        headerCopy.VerticalAlignment = VerticalAlignment.Center;
        var header = Bar(previews, headerCopy, closeButton, 56);

        var studioGrid = new UniformGrid { Columns = 2, ColumnSpacing = 10, RowSpacing = 10 };
        AddStudioCard(studioGrid, MobileStudioFeature.Watermark, "加水印", "frame-corners", "V2 模板与微调", AppleBlue);
        AddStudioCard(studioGrid, MobileStudioFeature.Collage, "拼图", "squares-four", "海报 / 长图拼接", AppleIndigo);
        AddStudioCard(studioGrid, MobileStudioFeature.ColorGrade, "调色", "sliders-horizontal", "LUT · 曲线 · HSL", AppleOrange);
        AddStudioCard(studioGrid, MobileStudioFeature.StarTrail, "星轨合成", "sparkle",
            count < 2 ? "至少选择 2 张照片" : "星轨 / 静态星空", ApplePurple, count >= 2);

        var export = MobileMotion.SurfaceButton(Button("直接导出", () => { close(); run(() => router.LaunchDirectExportAsync(context, actionToken)); },
            "export", $"直接导出 ({count}张)", primary: true));
        export.HorizontalAlignment = HorizontalAlignment.Stretch;
        export.MinHeight = 50;
        export.CornerRadius = new(14);
        export.IsEnabled = online;
        if (!online) export.Opacity = 0.45;

        var exportWrap = new Border
        {
            CornerRadius = new(14),
            BoxShadow = online ? ApplePrimaryShadow : default,
            Child = export
        };

        var content = Column(10, header, SectionLabel("影像创作", new Thickness(6, 4, 0, 2)), studioGrid, exportWrap);

        var quickRows = new List<Control>();
        if (count == 2 && online)
            quickRows.Add(GroupActionRow("双图拉幕对比", "columns", AppleBlue, () => router.LaunchCompareAsync(first, entries[1], actionToken)));
        if (context.IsExternalGallery)
            quickRows.Add(GroupActionRow("拷回本地图库", "download-simple", AppleGreen, () => router.LaunchExternalCopyAsync(context, actionToken), enabled: online));
        quickRows.Add(GroupActionRow("EXIF 与直方图", "info", AppleIndigo, () => router.LaunchExifDetailsAsync(first, actionToken)));
        quickRows.Add(GroupActionRow("评分与标签", "star", AppleOrange, () => router.LaunchRatingAndTagsAsync(entries, actionToken)));

        content.Children.Add(SectionLabel("信息与整理", new Thickness(6, 6, 0, 2)));
        content.Children.Add(InsetGroup(56, "SurfaceBrush", quickRows.ToArray()));

        if (!context.IsExternalGallery && !entries.Any(entry => entry.IsExternal))
        {
            var manageGroup = InsetGroup(56, "SurfaceBrush",
                GroupActionRow("移出图库（不删原片）", "x-circle", MobileVisuals.Secondary, () => router.RemoveFromGalleryAsync(entries, actionToken)),
                GroupActionRow("删除原片…", "trash", AppleRed, () => router.DeleteOriginalsAsync(entries, actionToken), ink: AppleRed));
            content.Children.Add(manageGroup);
        }

        content.Margin = new(16, 2, 16, 24);
        scroll = Scroll(content);
        Content = scroll;

        void AddStudioCard(UniformGrid target, MobileStudioFeature feature, string name, string icon, string detail,
            IBrush iconFill, bool hasRequiredCount = true)
        {
            var subtitle = !hasRequiredCount ? detail : online ? detail : "外置存储已离线";
            var enabled = online && hasRequiredCount;
            var badge = AppleIconTile(icon, iconFill, size: 34, iconSize: 18, radius: 9);
            badge.HorizontalAlignment = HorizontalAlignment.Left;
            var title = Text(name, 15, true);
            var sub = MutedText(subtitle, 11.5);
            var cardContent = Column(10, badge, Column(2, title, sub));
            var button = MobileMotion.SurfaceButton(Button(name, () => { close(); run(() => router.LaunchFeatureAsync(feature, context, actionToken)); }));
            button.Content = cardContent;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.VerticalContentAlignment = VerticalAlignment.Top;
            button.Padding = new Thickness(14, 12);
            button.MinHeight = 96;
            button.CornerRadius = new(16);
            button.BorderThickness = new(0);
            Token(button, TemplatedControl.BackgroundProperty, "SurfaceBrush");
            button.IsEnabled = enabled;
            if (!enabled) button.Opacity = 0.45;
            target.Children.Add(button);
        }
    }

    private Button GroupActionRow(string name, string icon, IBrush iconFill, Func<Task> action, bool enabled = true, IBrush? ink = null)
    {
        var title = Text(name, 15, ink is not null, ink);
        var leading = AppleIconTile(icon, iconFill, size: 30, iconSize: 16, radius: 7.5);
        var chevron = Icon("caret-right", 14);
        Token(chevron, TextElement.ForegroundProperty, "TextMutedBrush");
        var row = new Grid
        {
            ColumnDefinitions = new("30,*,16"),
            ColumnSpacing = 12,
            Children = { leading }
        };
        Grid.SetColumn(title, 1); row.Children.Add(title);
        Grid.SetColumn(chevron, 2); row.Children.Add(chevron);
        var button = MobileMotion.RowButton(Button(name, () => { close(); run(action); }));
        button.Content = row;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.CornerRadius = new(0);
        button.Padding = new(14, 0);
        button.MinHeight = 52;
        button.IsEnabled = enabled;
        if (!enabled) button.Opacity = 0.42;
        return button;
    }

    private static string Summary(IReadOnlyList<MobilePhotoEntry> entries, WMPhotoMetadata? photo = null)
    {
        if (entries.Count > 1)
            return string.Join(" · ", entries.GroupBy(entry => MobilePhotoExtensions.IsRawExtension(entry.Extension) ? "RAW" : Format(entry))
                .OrderByDescending(group => group.Count()).Select(group => $"{group.Key}×{group.Count()}"));
        var entry = entries[0];
        var lens = string.Join(" ", new[] { photo?.FocalLengthMm is { } mm ? $"{mm:0.#}mm" : null,
            photo?.FNumber is { } f ? $"f/{f:0.#}" : null }.OfType<string>());
        return string.Join(" · ", new[] { entry.DisplayName, Format(entry), lens, photo?.ToExifDictionary().GetValueOrDefault("ExposureTime") }
            .Where(value => !string.IsNullOrWhiteSpace(value)));

        static string Format(MobilePhotoEntry entry) => MobilePhotoExtensions.GetFormatBadge(entry.Extension) switch
        {
            "JPG" => "JPEG",
            "" => entry.Extension.TrimStart('.').ToUpperInvariant(),
            var value => value
        };
    }

    private async Task LoadThumbnailAsync(MobilePhotoEntry entry, Image image, CancellationToken ct)
    {
        var lease = await imaging.GetThumbnailAsync(entry, 160, ct);
        if (lease is null) return;
        if (ct.IsCancellationRequested) { lease.Dispose(); return; }
        leases.Add(lease);
        image.Source = lease.Bitmap;
    }

    private async Task LoadMetadataAsync(MobilePhotoEntry entry, TextBlock label, CancellationToken ct)
    {
        var metadata = await imaging.ReadMetadataAsync(entry, ct);
        if (!ct.IsCancellationRequested && shown is { } context)
        {
            label.Text = Summary(context.Entries, metadata);
            ToolTip.SetTip(label, label.Text);
        }
    }

    public void Dispose()
    {
        preview?.Cancel();
        preview?.Dispose();
        preview = null;
        shown = null;
        scroll = null;
        Content = null;
        foreach (var lease in leases) lease.Dispose();
        leases.Clear();
    }
}
