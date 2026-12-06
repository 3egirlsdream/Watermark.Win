using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.Shared.Models;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

public sealed class MobileExifDetailsSheet : UserControl, IDisposable
{
    private readonly MobilePhotoEntry entry;
    private readonly CancellationTokenSource lifetime;
    private readonly TextBox search = new() { Watermark = "搜索参数，如 ISO、快门、相机", MinHeight = 44 };
    private readonly Histogram histogram = new() { Height = 120 };
    private readonly Grid cards = new() { ColumnDefinitions = new("*,*"), ColumnSpacing = 8, RowSpacing = 8 };
    private readonly TextBlock status = Text("正在读取照片信息…", 12);
    private WMPhotoMetadata photo = new();
    private double? exposureBias;
    public Task PendingLoad { get; }

    public MobileExifDetailsSheet(MobilePhotoEntry entry, MobileThumbnailAndMetadataService imaging, CancellationToken ct = default)
    {
        this.entry = entry;
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        AutomationProperties.SetName(search, "搜索 EXIF 参数");
        AutomationProperties.SetName(histogram, "RGB 三通道直方图");
        search.TextChanged += (_, _) => RenderCards();
        var histCard = new Border
        {
            CornerRadius = new(16), Padding = new(10), Background = Immersive,
            Child = Column(6, histogram, Row(12,
                Legend("R", "#E5484D"), Legend("G", "#30A46C"), Legend("B", "#3B82F6")))
        };
        var body = Column(12, SearchBar(search), histCard, status, cards);
        body.Margin = new Thickness(18, 6, 18, 18);
        Content = body;
        RenderCards();
        PendingLoad = LoadAsync(imaging, lifetime.Token);
    }

    private static StackPanel Legend(string name, string hex) =>
        Row(4, new Border { Width = 8, Height = 8, CornerRadius = new(4), Background = StudioTheme.Brush(hex), VerticalAlignment = VerticalAlignment.Center },
            Text(name, 10, true, Brushes.White));

    private Task LoadAsync(MobileThumbnailAndMetadataService imaging, CancellationToken ct) =>
        Task.WhenAll(LoadDetailsAsync(imaging, ct), LoadHistogramAsync(imaging, ct));

    private async Task LoadDetailsAsync(MobileThumbnailAndMetadataService imaging, CancellationToken ct)
    {
        try
        {
            var details = await imaging.GetDetailsAsync(entry, ct);
            ct.ThrowIfCancellationRequested();
            photo = details.Metadata ?? new();
            exposureBias = details.ExposureBias;
            RenderCards();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Console.Error.WriteLine("照片信息读取失败 " + ex.GetType().Name);
            if (!ct.IsCancellationRequested) cards.Children.Add(Text("无法读取照片参数。", 12));
        }
    }

    private async Task LoadHistogramAsync(MobileThumbnailAndMetadataService imaging, CancellationToken ct)
    {
        status.Text = "正在计算直方图…";
        try
        {
            var data = await imaging.ComputeHistogramAsync(entry, ct);
            ct.ThrowIfCancellationRequested();
            histogram.Data = data;
            status.Text = histogram.Data is null ? "预览不可用，无法计算直方图。" : null;
            status.IsVisible = histogram.Data is null;
            histogram.InvalidateVisual();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Console.Error.WriteLine("照片直方图计算失败 " + ex.GetType().Name);
            if (!ct.IsCancellationRequested) status.Text = "无法计算直方图。";
        }
    }

    private void RenderCards()
    {
        cards.Children.Clear(); cards.RowDefinitions.Clear();
        var query = search.Text?.Trim() ?? "";
        var groups = new[]
        {
            ("拍摄设备", new[] { ("相机", "camera make model", Join(photo.Make, photo.Model)),
                ("镜头", "lens", Join(photo.LensMake, photo.LensModel)) }),
            ("曝光参数", new[] { ("焦距", "focal length", Unit(photo.FocalLengthMm, "mm")),
                ("光圈", "aperture fnumber", photo.FNumber is { } f ? $"ƒ/{f:0.##}" : null),
                ("快门", "shutter exposure", photo.ToExifDictionary().GetValueOrDefault("ExposureTime")),
                ("ISO", "sensitivity", photo.Iso?.ToString()), ("曝光补偿", "exposure bias compensation", Unit(exposureBias, "EV")) }),
            ("图像规格", new[] { (MobilePhotoExtensions.IsRawExtension(entry.DisplayName) ? "EXIF 记录尺寸" : "分辨率",
                "resolution dimensions", photo.Width is { } w && photo.Height is { } h ? $"{w} × {h}" : null),
                ("大小", "size bytes", new PhotoFileFacts(Bytes: entry.FileSize).SizeText),
                ("格式", "format", MobilePhotoExtensions.GetFormatBadge(entry.DisplayName)),
                ("色彩空间", "color colour space", photo.ColorSpace),
                ("拍摄时间", "date taken time", photo.DateTimeOriginal?.ToString("yyyy-MM-dd HH:mm:ss")) }),
            ("位置与路径", new[] { ("位置", "location gps", photo.Latitude is { } lat && photo.Longitude is { } lon ? $"{lat:0.######}, {lon:0.######}" : null),
                ("路径", "path file", string.IsNullOrEmpty(entry.SourceUriOrPath) ? entry.RelativePath : entry.SourceUriOrPath) })
        };
        var index = 0;
        foreach (var (title, fields) in groups)
        {
            var matching = fields.Where(field => query.Length == 0 ||
                $"{title} {field.Item1} {field.Item2} {field.Item3}".Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matching.Length == 0) continue;
            var content = Column(8, Text(title, 12.5, true, AppleBlue));
            foreach (var (label, _, value) in matching)
            {
                var text = Text(value ?? "—", 13.5, bold: true);
                text.TextWrapping = TextWrapping.Wrap;
                content.Children.Add(Column(2, MutedText(label, 11), text));
            }
            var card = Card(content, radius: 14, padding: new Thickness(12, 11), surfaceKey: "SurfaceBrush");
            var row = index / 2;
            if (row == cards.RowDefinitions.Count) cards.RowDefinitions.Add(new(GridLength.Auto));
            Grid.SetRow(card, row); Grid.SetColumn(card, index % 2); cards.Children.Add(card);
            index++;
        }
        if (index == 0) cards.Children.Add(Text("没有匹配的参数", 12));
    }

    private static string? Join(string? first, string? second) =>
        first is null && second is null ? null : string.Join(" ", new[] { first, second }.OfType<string>());
    private static string? Unit(double? value, string unit) => value is null ? null : $"{value:0.##} {unit}";

    public void Dispose() { lifetime.Cancel(); lifetime.Dispose(); }

    private sealed class Histogram : Control
    {
        private static readonly IBrush Red = StudioTheme.Brush("#88E5484D");
        private static readonly IBrush Green = StudioTheme.Brush("#8830A46C");
        private static readonly IBrush Blue = StudioTheme.Brush("#883B82F6");
        public MobileRgbHistogram? Data { get; set; }

        public override void Render(DrawingContext context)
        {
            var rect = new Rect(Bounds.Size);
            context.FillRectangle(Immersive, rect, 8);
            if (Data is not { } data) return;
            Draw(data.Red, Red); Draw(data.Green, Green); Draw(data.Blue, Blue);

            void Draw(float[] bins, IBrush brush)
            {
                var geometry = new StreamGeometry();
                using (var path = geometry.Open())
                {
                    path.BeginFigure(rect.BottomLeft, true);
                    var prior = At(0);
                    path.LineTo(prior);
                    for (var i = 1; i < bins.Length; i++)
                    {
                        var next = At(i);
                        var mid = (prior.X + next.X) / 2;
                        path.CubicBezierTo(new(mid, prior.Y), new(mid, next.Y), next);
                        prior = next;
                    }
                    path.LineTo(rect.BottomRight);
                    path.EndFigure(true);
                }
                context.DrawGeometry(brush, null, geometry);
                Point At(int i) => new(rect.Width * i / (bins.Length - 1),
                    rect.Height * (1 - MathF.Sqrt(Math.Clamp(bins[i], 0, 1)) * 0.95));
            }
        }
    }
}
