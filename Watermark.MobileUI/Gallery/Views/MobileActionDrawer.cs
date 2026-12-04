using Avalonia;
using Avalonia.Controls;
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
        var summary = Text(Summary(entries), 11);
        Token(summary, TextBlock.ForegroundProperty, "TextMutedBrush");
        var previews = new Grid { Width = 42 + (Math.Min(count, 3) - 1) * 11, Height = 48 };
        for (var i = Math.Min(count, 3) - 1; i >= 0; i--)
        {
            var image = new Image { Stretch = Stretch.UniformToFill };
            var tile = new Border
            {
                Width = 36, Height = 36, CornerRadius = new(6), ClipToBounds = true,
                BorderBrush = Brushes.White, BorderThickness = new(1), Child = image,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new(1 + i * 11, 3 + i * 4, 0, 0)
            };
            Surface(tile, "SurfaceMutedBrush");
            previews.Children.Add(tile);
            var entry = entries[i];
            run(() => LoadThumbnailAsync(entry, image, token));
        }
        if (count == 1 && online) run(() => LoadMetadataAsync(first, summary, token));
        var closeButton = Button("关闭功能菜单", close, "x");
        closeButton.Width = closeButton.Height = 44;
        var header = Bar(previews, Column(3, Text($"已选 {count} 张照片", 15, true), summary), closeButton, 64);

        var content = Column(5, header, Heading("影像处理"));
        AddFeature(MobileStudioFeature.Watermark, "加水印", "frame-corners", "套用 V2 模板与触摸微调");
        AddFeature(MobileStudioFeature.Collage, "拼图", "squares-four", "海报拼图 / 线性长图拼接");
        AddFeature(MobileStudioFeature.ColorGrade, "调色", "sliders-horizontal", "胶片 LUT · 曲线 · HSL · 参考图");
        AddFeature(MobileStudioFeature.StarTrail, "星轨合成", "sparkle", count < 2 ? "至少选择 2 张照片" : "多帧星轨 / 静态星空堆栈", count >= 2);

        content.Children.Add(Heading("快捷与导出"));
        var export = ActionButton("直接导出", "export", () => router.LaunchDirectExportAsync(context, actionToken), 50,
            label: $"直接导出 ({count}张)", enabled: online, ink: StudioTheme.Accent);
        export.Background = StudioTheme.AccentSoft;
        export.BorderBrush = StudioTheme.AccentBorder;
        export.BorderThickness = new(1);
        content.Children.Add(export);
        if (count == 2 && online)
            content.Children.Add(ActionButton("双图拉幕对比", "columns", () => router.LaunchCompareAsync(first, entries[1], actionToken), 44));
        if (context.IsExternalGallery)
            content.Children.Add(ActionButton("拷回本地图库", "download-simple", () => router.LaunchExternalCopyAsync(context, actionToken), 44, enabled: online));

        content.Children.Add(Heading("照片管理"));
        var info = ActionButton("EXIF 与直方图", "info", () => router.LaunchExifDetailsAsync(first, actionToken), 44);
        var notes = ActionButton("评分与标签", "star", () => router.LaunchRatingAndTagsAsync(entries, actionToken), 44);
        var pair = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 5, Children = { info, notes } };
        Grid.SetColumn(notes, 1);
        content.Children.Add(pair);
        if (!context.IsExternalGallery && !entries.Any(entry => entry.IsExternal))
        {
            content.Children.Add(ActionButton("移出图库（不删原片）", "x-circle", () => router.RemoveFromGalleryAsync(entries, actionToken), 44));
            content.Children.Add(ActionButton("删除原片…", "trash", () => router.DeleteOriginalsAsync(entries, actionToken), 44, ink: StudioTheme.Danger));
        }
        content.Margin = new(10, 0, 10, 10);
        Content = Scroll(content);

        void AddFeature(MobileStudioFeature feature, string name, string icon, string detail, bool hasRequiredCount = true)
        {
            var subtitle = !hasRequiredCount ? detail : online ? detail : "外置存储已离线";
            var button = ActionButton(name, icon, () => router.LaunchFeatureAsync(feature, context, actionToken), 58,
                subtitle, enabled: online && hasRequiredCount);
            Token(button, TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
            content.Children.Add(button);
        }
    }

    private Button ActionButton(string name, string icon, Func<Task> action, int height,
        string? detail = null, string? label = null, bool enabled = true, IBrush? ink = null)
    {
        var title = Text(label ?? name, 13, detail is not null || height == 50, ink);
        Control copy = title;
        if (detail is not null)
        {
            var subtitle = Text(detail, 11);
            Token(subtitle, TextBlock.ForegroundProperty, "TextMutedBrush");
            copy = Column(3, title, subtitle);
        }
        var row = new Grid { ColumnDefinitions = new("18,*"), ColumnSpacing = 6, Children = { Icon(icon, 17, ink), copy } };
        Grid.SetColumn(copy, 1);
        var button = Button(name, () => { close(); run(action); });
        button.Content = row;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.CornerRadius = new(10);
        button.Padding = new(6, 0);
        button.MinHeight = height;
        button.IsEnabled = enabled;
        if (!enabled) button.Opacity = 0.45;
        return button;
    }

    private static TextBlock Heading(string value)
    {
        var label = Text(value, 11, true);
        label.Margin = new(6, 7, 0, 2);
        Token(label, TextBlock.ForegroundProperty, "TextMutedBrush");
        return label;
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
        Content = null;
        foreach (var lease in leases) lease.Dispose();
        leases.Clear();
    }
}
