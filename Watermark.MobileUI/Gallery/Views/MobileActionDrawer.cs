using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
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
    private readonly ScrollViewer scroll;
    private readonly Grid previews = new() { Height = 54, Margin = new(0, 0, 8, 0), ClipToBounds = false };
    private readonly Border[] tiles = new Border[3];
    private readonly Image[] images = new Image[3];
    private readonly TextBlock selectionTitle = Text("", 17, true);
    private readonly TextBlock summary = MutedText("", 12);
    private readonly TextBlock exportLabel;
    private readonly Button export;
    private readonly Border exportWrap;
    private readonly Button compare;
    private readonly Button copy;
    private readonly Control compareDivider;
    private readonly Control copyDivider;
    private readonly Button removeFromGallery;
    private readonly Control manageDivider;
    private readonly Border manageGroup;
    private readonly List<StudioCard> studioCards = [];

    internal Action<Control?, MobileStudioLaunchContext>? CaptureLaunchOrigin { get; set; }
    internal double ScrollOffsetY => scroll.Offset.Y;

    public MobileActionDrawer(MobileThumbnailAndMetadataService imaging, IMobileStudioRouter router,
        Action close, Action<Func<Task>> run, CancellationToken ct = default)
    {
        this.imaging = imaging;
        this.router = router;
        this.close = close;
        this.run = run;
        actionToken = ct;
        Focusable = true;

        for (var i = tiles.Length - 1; i >= 0; i--)
        {
            var image = images[i] = new Image { Stretch = Stretch.UniformToFill };
            var tile = tiles[i] = new Border
            {
                Width = 40, Height = 40, CornerRadius = new(9), ClipToBounds = true,
                BorderThickness = new(0), Child = image,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new(i * 11, 2 + i * 3, 0, 0),
                BoxShadow = AppleCardShadow
            };
            Surface(tile, "SurfaceMutedBrush");
            previews.Children.Add(tile);
        }
        var headerCopy = Column(2, selectionTitle, summary);
        headerCopy.VerticalAlignment = VerticalAlignment.Center;
        var header = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, MinHeight = 44 };
        header.Children.Add(previews);
        Grid.SetColumn(headerCopy, 1);
        header.Children.Add(headerCopy);

        var studioGrid = new UniformGrid { Columns = 2, ColumnSpacing = 10, RowSpacing = 10 };
        AddStudioCard(studioGrid, MobileStudioFeature.Watermark, "加水印", "frame-corners", "V2 模板与微调", AmberSoft, AmberText);
        AddStudioCard(studioGrid, MobileStudioFeature.Collage, "拼图", "squares-four", "海报 / 长图拼接", AppleIndigoSoft, AppleIndigo);
        AddStudioCard(studioGrid, MobileStudioFeature.ColorGrade, "调色", "sliders-horizontal", "LUT · 曲线 · HSL", AppleOrangeSoft, AmberText);
        AddStudioCard(studioGrid, MobileStudioFeature.StarTrail, "星轨合成", "sparkle", "星轨 / 静态星空", ApplePurpleSoft, ApplePurple);

        export = MobileMotion.SurfaceButton(Button("直接导出",
            () => Launch(context => router.LaunchDirectExportAsync(context, actionToken)), "export", "直接导出", primary: true));
        exportLabel = (TextBlock)((StackPanel)export.Content!).Children[1];
        export.HorizontalAlignment = HorizontalAlignment.Stretch;
        export.MinHeight = 50;
        export.CornerRadius = new(25);
        exportWrap = new Border { CornerRadius = new(25), Margin = new Thickness(0, 2, 0, 6), Child = export };

        compare = GroupActionRow("双图拉幕对比", "columns", AmberSoft, AmberText,
            context => router.LaunchCompareAsync(context.Entries[0], context.Entries[1], actionToken));
        copy = GroupActionRow("拷回本地图库", "download-simple", AppleGreenSoft, AppleGreen,
            context => router.LaunchExternalCopyAsync(context, actionToken));
        var quickGroup = InsetGroup(58, "SurfaceBrush", compare, copy,
            GroupActionRow("EXIF 与直方图", "info", AppleIndigoSoft, AppleIndigo,
                context => router.LaunchExifDetailsAsync(context.Entries[0], actionToken)),
            GroupActionRow("评分与标签", "star", AmberSoft, AmberText,
                context => router.LaunchRatingAndTagsAsync(context.Entries, actionToken)));
        var quickStack = (StackPanel)quickGroup.Child!;
        compareDivider = quickStack.Children[1];
        copyDivider = quickStack.Children[3];

        removeFromGallery = GroupActionRow("移出图库（不删原片）", "x-circle", MobileVisuals.Brush("#14000000"), MobileVisuals.Secondary,
            context => router.RemoveFromGalleryAsync(context.Entries, actionToken));
        manageGroup = InsetGroup(58, "SurfaceBrush",
            removeFromGallery,
            GroupActionRow("删除原片…", "trash", AppleRedSoft, AppleRed,
                context => router.DeleteOriginalsAsync(context.Entries, actionToken), ink: AppleRed));
        manageDivider = ((StackPanel)manageGroup.Child!).Children[1];

        var content = Column(10, header, SectionLabel("影像创作", new Thickness(6, 4, 0, 2)), studioGrid, exportWrap,
            SectionLabel("信息与整理", new Thickness(6, 6, 0, 2)), quickGroup, manageGroup);
        content.Margin = new(16, 2, 16, 24);
        scroll = Scroll(content);
        Content = scroll;
    }

    public void Present(MobileStudioLaunchContext context)
    {
        if (shown is { } previous && previous.ActiveGalleryId == context.ActiveGalleryId &&
            previous.IsExternalGallery == context.IsExternalGallery && previous.IsExternalOffline == context.IsExternalOffline &&
            previous.IsSystemAlbum == context.IsSystemAlbum &&
            previous.Entries.SequenceEqual(context.Entries)) return;

        Dismiss();
        if (context.Entries.Count == 0) return;
        shown = context;
        var token = (preview = CancellationTokenSource.CreateLinkedTokenSource(actionToken)).Token;
        var entries = context.Entries;
        var count = entries.Count;
        var online = !context.IsExternalOffline;
        var previewCount = Math.Min(count, tiles.Length);

        selectionTitle.Text = $"已选 {count} 张照片";
        summary.Text = Summary(entries);
        ToolTip.SetTip(summary, null);
        previews.Width = 48 + (previewCount - 1) * 11;
        for (var i = 0; i < tiles.Length; i++) tiles[i].IsVisible = i < previewCount;
        exportLabel.Text = $"直接导出 ({count}张)";
        export.IsEnabled = online;
        export.Opacity = online ? 1 : 0.45;
        exportWrap.BoxShadow = online ? ApplePrimaryShadow : default;
        compare.IsVisible = compareDivider.IsVisible = count == 2 && online;
        copy.IsVisible = copyDivider.IsVisible = context.IsExternalGallery;
        copy.IsEnabled = online;
        copy.Opacity = online ? 1 : 0.42;
        removeFromGallery.IsVisible = manageDivider.IsVisible = !context.IsSystemAlbum;
        manageGroup.IsVisible = !context.IsExternalGallery && !entries.Any(entry => entry.IsExternal);
        foreach (var card in studioCards)
        {
            var hasRequiredCount = card.Feature != MobileStudioFeature.StarTrail || count >= 2;
            card.Subtitle.Text = !hasRequiredCount ? "至少选择 2 张照片" : online ? card.Detail : "外置存储已离线";
            card.Button.IsEnabled = online && hasRequiredCount;
            card.Button.Opacity = card.Button.IsEnabled ? 1 : 0.45;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (token.IsCancellationRequested) return;
            for (var i = 0; i < previewCount; i++)
            {
                var entry = entries[i];
                var image = images[i];
                run(() => LoadThumbnailAsync(entry, image, token));
            }
            if (count == 1 && online) run(() => LoadMetadataAsync(entries[0], summary, token));
        }, DispatcherPriority.Background);
    }

    private void AddStudioCard(UniformGrid target, MobileStudioFeature feature, string name, string icon, string detail,
        IBrush iconBg, IBrush iconFg)
    {
        var badge = IconBadge(icon, iconBg, iconFg, size: 36, iconSize: 19, radius: 11);
        badge.HorizontalAlignment = HorizontalAlignment.Left;
        var title = Text(name, 15, true);
        var subtitle = MutedText(detail, 11.5);
        var card = FrostedSurface(
            Column(10, badge, Column(2, title, subtitle)),
            new CornerRadius(16),
            tone: FrostedGlassTone.Button,
            shadow: FrostedShadowLevel.Card,
            liveBlur: false,
            padding: new Thickness(14, 13));
        card.MinHeight = 98;
        card.HorizontalAlignment = HorizontalAlignment.Stretch;
        Button? button = null;
        button = MobileMotion.CapsuleButton(Button(name, () => Launch(context => router.LaunchFeatureAsync(feature, context, actionToken), button)));
        button.Content = card;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.VerticalContentAlignment = VerticalAlignment.Stretch;
        button.Padding = new(0);
        button.MinHeight = 98;
        button.ClipToBounds = false;
        studioCards.Add(new(feature, button, subtitle, detail));
        target.Children.Add(button);
    }

    private void Launch(Func<MobileStudioLaunchContext, Task> action, Control? source = null)
    {
        if (shown is not { } context) return;
        CaptureLaunchOrigin?.Invoke(source, context);
        close();
        run(() => action(context));
    }

    private sealed record StudioCard(MobileStudioFeature Feature, Button Button, TextBlock Subtitle, string Detail);

    private Button GroupActionRow(string name, string icon, IBrush iconBg, IBrush iconFg, Func<MobileStudioLaunchContext, Task> action, IBrush? ink = null)
    {
        var title = Text(name, 15, ink is not null, ink);
        var leading = IconBadge(icon, iconBg, iconFg, size: 32, iconSize: 17, radius: 9);
        var chevron = Icon("caret-right", 14);
        Token(chevron, TextElement.ForegroundProperty, "TextMutedBrush");
        var row = new Grid
        {
            ColumnDefinitions = new("32,*,16"),
            ColumnSpacing = 12,
            Children = { leading }
        };
        Grid.SetColumn(title, 1); row.Children.Add(title);
        Grid.SetColumn(chevron, 2); row.Children.Add(chevron);
        var button = MobileMotion.RowButton(Button(name, () => Launch(action)));
        button.Content = row;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.CornerRadius = new(0);
        button.Padding = new(14, 0);
        button.MinHeight = 52;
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

    internal void Dismiss()
    {
        preview?.Cancel();
        preview?.Dispose();
        preview = null;
        shown = null;
        scroll.Offset = default;
        foreach (var image in images) image.Source = null;
        foreach (var lease in leases) lease.Dispose();
        leases.Clear();
    }

    public void Dispose()
    {
        Dismiss();
        Content = null;
    }
}
