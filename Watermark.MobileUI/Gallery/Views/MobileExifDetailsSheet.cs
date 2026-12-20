using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.Shared.Models;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

public sealed class MobileExifDetailsSheet : UserControl, IDisposable
{
    private readonly MobilePhotoEntry entry;
    private readonly CancellationTokenSource lifetime;
    private readonly TextBox search = new() { PlaceholderText = "搜索参数（ISO、快门、相机、分辨率…）", MinHeight = 36 };
    private readonly Histogram histogram = new() { Height = 112 };
    private readonly TextBlock histStatus = MutedText("正在计算直方图…", 11.5);
    private readonly StackPanel contentHost = new() { Spacing = 12 };
    private readonly Border histogramCard;
    private WMPhotoMetadata photo = new();
    private double? exposureBias;
    private bool metadataLoaded;
    private bool metadataFailed;

    public Task PendingLoad { get; }

    public MobileExifDetailsSheet(MobilePhotoEntry entry, MobileThumbnailAndMetadataService imaging, CancellationToken ct = default)
    {
        this.entry = entry;
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        AutomationProperties.SetName(search, "搜索 EXIF 参数");
        AutomationProperties.SetName(histogram, "RGB 三通道直方图");
        search.TextChanged += (_, _) => RenderContent();

        histStatus.HorizontalAlignment = HorizontalAlignment.Center;
        histStatus.VerticalAlignment = VerticalAlignment.Center;
        histogramCard = BuildHistogramCard();

        var searchWrap = BuildCompactSearchBar(search);
        var body = Column(12, searchWrap, contentHost);
        body.Margin = new Thickness(16, 4, 16, 20);
        Content = body;

        RenderContent();
        PendingLoad = LoadAsync(imaging, lifetime.Token);
    }

    private Border BuildCompactSearchBar(TextBox input)
    {
        if (!input.Classes.Contains("mobile-search"))
            input.Classes.Add("mobile-search");
        input.BorderThickness = new(0);
        input.Background = Brushes.Transparent;
        input.Padding = new(0);
        input.Margin = new(0);
        input.MinHeight = 36;
        input.FontSize = 14;
        input.VerticalContentAlignment = VerticalAlignment.Center;

        var row = new Grid { ColumnDefinitions = new("18,*"), ColumnSpacing = 8 };
        var glyph = Icon("magnifying-glass", 15);
        Token(glyph, TextElement.ForegroundProperty, "TextMutedBrush");
        row.Children.Add(glyph);
        Grid.SetColumn(input, 1);
        row.Children.Add(input);

        var frame = new Border
        {
            Child = row,
            CornerRadius = new(12),
            Padding = new(12, 1),
            MinHeight = 38,
            BorderThickness = new(0)
        };
        Surface(frame, "SurfaceMutedBrush");
        return frame;
    }

    private Border BuildHistogramCard()
    {
        var icon = Icon("chart-bar", 15);
        Token(icon, TextElement.ForegroundProperty, "TextSecondaryBrush");
        var heading = Row(6, icon, Text("直方图", 13.5, true));
        heading.VerticalAlignment = VerticalAlignment.Center;

        var legend = Row(10,
            LegendDot("R", "#F05252"),
            LegendDot("G", "#34D399"),
            LegendDot("B", "#60A5FA"),
            LegendDot("亮度", "#D1D5DB"));
        legend.VerticalAlignment = VerticalAlignment.Center;
        legend.HorizontalAlignment = HorizontalAlignment.Right;

        var header = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        header.Children.Add(heading);
        Grid.SetColumn(legend, 1);
        header.Children.Add(legend);

        var plotHost = new Grid { Children = { histogram, histStatus } };
        var plotFrame = new Border
        {
            CornerRadius = new(12),
            ClipToBounds = true,
            Background = StudioTheme.Brush("#111318"),
            Padding = new Thickness(0, 8, 0, 0),
            Child = plotHost
        };

        var toneAxis = new Grid { ColumnDefinitions = new("*,*,*") };
        var shadows = MutedText("暗部", 10.5);
        shadows.HorizontalAlignment = HorizontalAlignment.Left;
        var midtones = MutedText("中间调", 10.5);
        midtones.HorizontalAlignment = HorizontalAlignment.Center;
        var highlights = MutedText("高光", 10.5);
        highlights.HorizontalAlignment = HorizontalAlignment.Right;
        toneAxis.Children.Add(shadows);
        Grid.SetColumn(midtones, 1);
        toneAxis.Children.Add(midtones);
        Grid.SetColumn(highlights, 2);
        toneAxis.Children.Add(highlights);

        return Card(Column(8, header, plotFrame, toneAxis), radius: 18, padding: new Thickness(14, 12));
    }

    private static StackPanel LegendDot(string name, string hex) =>
        Row(4,
            new Border
            {
                Width = 7, Height = 7, CornerRadius = new(3.5),
                Background = StudioTheme.Brush(hex),
                VerticalAlignment = VerticalAlignment.Center
            },
            MutedText(name, 11, bold: false));

    private Task LoadAsync(MobileThumbnailAndMetadataService imaging, CancellationToken ct)
    {
        // Let I/O start immediately on background threads, but defer UI tree rebuilds until after the
        // 210ms bottom-sheet enter slide completes so frame 0..25 stay locked at 120Hz with zero height jump.
        var enterSettle = MobileMotion.ShouldAnimatePages
            ? Task.Delay(MobileMotion.SheetEnter + TimeSpan.FromMilliseconds(25), ct)
            : Task.CompletedTask;
        return Task.WhenAll(LoadDetailsAsync(imaging, enterSettle, ct), LoadHistogramAsync(imaging, enterSettle, ct));
    }

    private async Task LoadDetailsAsync(MobileThumbnailAndMetadataService imaging, Task enterSettle, CancellationToken ct)
    {
        try
        {
            var detailsTask = imaging.GetDetailsAsync(entry, ct);
            await Task.WhenAll(detailsTask, enterSettle);
            var details = await detailsTask;
            ct.ThrowIfCancellationRequested();
            photo = details.Metadata ?? new();
            exposureBias = details.ExposureBias;
            metadataLoaded = true;
            metadataFailed = false;
            RenderContent();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Console.Error.WriteLine("照片信息读取失败 " + ex.GetType().Name);
            if (!ct.IsCancellationRequested)
            {
                metadataLoaded = true;
                metadataFailed = true;
                RenderContent();
            }
        }
    }

    private async Task LoadHistogramAsync(MobileThumbnailAndMetadataService imaging, Task enterSettle, CancellationToken ct)
    {
        histStatus.Text = "正在计算直方图…";
        histStatus.IsVisible = true;
        try
        {
            var histTask = imaging.ComputeHistogramAsync(entry, ct);
            await Task.WhenAll(histTask, enterSettle);
            var data = await histTask;
            ct.ThrowIfCancellationRequested();
            histogram.Data = data;
            histStatus.Text = histogram.Data is null ? "预览不可用，无法计算直方图" : null;
            histStatus.IsVisible = histogram.Data is null;
            histogram.InvalidateVisual();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Console.Error.WriteLine("照片直方图计算失败 " + ex.GetType().Name);
            if (!ct.IsCancellationRequested)
            {
                histStatus.Text = "无法计算直方图";
                histStatus.IsVisible = true;
            }
        }
    }

    private void RenderContent()
    {
        contentHost.Children.Clear();
        var query = search.Text?.Trim() ?? "";
        var exifDict = photo.ToExifDictionary();

        var camera = Join(photo.Make, photo.Model);
        var lens = Join(photo.LensMake, photo.LensModel);
        var focal = FormatFocal(photo.FocalLengthMm);
        var focal35 = photo.FocalLength35Mm is { } f35 and > 0 ? $"等效 {f35:0.#}mm" : null;
        var aperture = photo.FNumber is { } f and > 0 ? $"ƒ/{f:0.##}" : null;
        var shutter = FormatShutter(exifDict.GetValueOrDefault("ExposureTime"));
        var iso = photo.Iso is { } isoVal and > 0 ? isoVal.ToString(CultureInfo.InvariantCulture) : null;
        var ev = exposureBias is { } bias ? (bias > 0 ? $"+{bias:0.##} EV" : $"{bias:0.##} EV") : null;
        var resolution = photo.Width is { } w and > 0 && photo.Height is { } h and > 0 ? $"{w} × {h}" : null;
        var megapixels = photo.Width is { } mw and > 0 && photo.Height is { } mh and > 0
            ? $"{(mw * (double)mh / 1_000_000d):0.#} MP"
            : null;
        var sizeText = new PhotoFileFacts(Bytes: entry.FileSize).SizeText;
        var format = MobilePhotoExtensions.GetFormatBadge(entry.DisplayName);
        var isRaw = MobilePhotoExtensions.IsRawExtension(entry.DisplayName);
        var takenAt = photo.DateTimeOriginal?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var modifiedAt = MobilePhotoExtensions.IsValidPhotoTimestamp(entry.ModifiedUnixMs)
            ? DateTimeOffset.FromUnixTimeMilliseconds(entry.ModifiedUnixMs).LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : null;
        var colorSpace = FormatColorSpace(photo.ColorSpace);
        var whiteBalance = FormatTag(photo.WhiteBalance);
        var filmSim = FormatTag(photo.FilmSimulation);
        var gps = photo.Latitude is { } lat && photo.Longitude is { } lon &&
            (Math.Abs(lat) > 0.0001 || Math.Abs(lon) > 0.0001)
            ? FormattableString.Invariant($"{lat:0.######}, {lon:0.######}")
            : null;
        var pathDisplay = !string.IsNullOrWhiteSpace(entry.RelativePath)
            ? entry.RelativePath
            : entry.SourceUriOrPath;

        var dateFromXmp = takenAt is not null && photo.HasAnyXmpKey("DateTimeOriginal");
        var cameraFromXmp = camera is not null && photo.HasAnyXmpKey("Make", "Model");
        var lensFromXmp = lens is not null && photo.HasAnyXmpKey("LensMake", "LensModel");
        var focalFromXmp = focal is not null && photo.HasAnyXmpKey("FocalLength", "FocalLength35", "FocalLengthIn35mmFilm");
        var apertureFromXmp = aperture is not null && photo.HasAnyXmpKey("FNumber", "ApertureValue");
        var shutterFromXmp = shutter is not null && photo.HasAnyXmpKey("ExposureTime", "ShutterSpeedValue");
        var isoFromXmp = iso is not null && photo.HasAnyXmpKey("ISOSpeedRatings", "PhotographicSensitivity");
        var evFromXmp = ev is not null && photo.HasXmpKey("ExposureBiasValue");
        var resolutionFromXmp = resolution is not null && photo.HasAnyXmpKey("ExifImageWidth", "ExifImageHeight", "ImageWidth", "ImageHeight");
        var colorSpaceFromXmp = colorSpace is not null && photo.HasXmpKey("ColorSpace");
        var whiteBalanceFromXmp = whiteBalance is not null && photo.HasXmpKey("WhiteBalance");
        var filmSimFromXmp = filmSim is not null && photo.HasAnyXmpKey("FilmMode", "FilmSimulation");
        var gpsFromXmp = gps is not null && photo.HasAnyXmpKey("GPSLatitude", "GPSLongitude");

        if (query.Length > 0)
        {
            RenderSearchResults(query, camera, lens, focal, focal35, aperture, shutter, iso, ev,
                resolution, megapixels, sizeText, format, isRaw, colorSpace, whiteBalance, filmSim, takenAt, modifiedAt, gps, pathDisplay,
                cameraFromXmp, lensFromXmp, focalFromXmp, apertureFromXmp, shutterFromXmp, isoFromXmp, evFromXmp,
                resolutionFromXmp, colorSpaceFromXmp, whiteBalanceFromXmp, filmSimFromXmp, dateFromXmp, gpsFromXmp);
            return;
        }

        // 1. Photo Identity + Camera/Lens Hero Card
        contentHost.Children.Add(BuildHeroCard(camera, lens, resolution, megapixels, sizeText, format, takenAt ?? modifiedAt,
            cameraFromXmp, lensFromXmp, dateFromXmp));

        // 2. Exposure Triangle Viewfinder Card (4 equal columns + optional technical badges)
        contentHost.Children.Add(BuildExposureCard(focal, focal35, aperture, shutter, iso, ev, colorSpace, whiteBalance, filmSim,
            focalFromXmp, apertureFromXmp, shutterFromXmp, isoFromXmp, evFromXmp, colorSpaceFromXmp, whiteBalanceFromXmp, filmSimFromXmp));

        // 3. RGB + Luminance Histogram Card
        contentHost.Children.Add(histogramCard);

        // 4. Structured Technical Specifications & Location List
        var specRows = new List<Control>
        {
            KeyValueRow(isRaw ? "EXIF 记录尺寸" : "分辨率", resolution ?? "—", resolutionFromXmp),
            KeyValueRow("文件大小", sizeText ?? "—"),
            KeyValueRow("文件格式", string.IsNullOrEmpty(format) ? "—" : format)
        };
        if (colorSpace is not null)
            specRows.Add(KeyValueRow("色彩空间", colorSpace, colorSpaceFromXmp));
        if (whiteBalance is not null)
            specRows.Add(KeyValueRow("白平衡", whiteBalance, whiteBalanceFromXmp));
        if (filmSim is not null)
            specRows.Add(KeyValueRow("色彩配置 / 胶片模拟", filmSim, filmSimFromXmp));
        if (takenAt is not null)
            specRows.Add(KeyValueRow("拍摄时间", takenAt, dateFromXmp));
        else if (modifiedAt is not null)
            specRows.Add(KeyValueRow("修改时间", modifiedAt));
        if (gps is not null)
            specRows.Add(KeyValueRow("位置坐标", gps, gpsFromXmp));
        if (!string.IsNullOrWhiteSpace(pathDisplay))
            specRows.Add(PathRow("文件位置", pathDisplay));

        contentHost.Children.Add(SectionCaption("图像规格与文件"));
        contentHost.Children.Add(InsetGroup(14, "SurfaceBrush", specRows.ToArray()));

        if (metadataFailed)
        {
            var err = MutedText("部分 EXIF 参数无法读取，已显示文件基础信息。", 12);
            err.HorizontalAlignment = HorizontalAlignment.Center;
            contentHost.Children.Add(err);
        }
    }

    private Border BuildHeroCard(
        string? camera, string? lens, string? resolution, string? megapixels,
        string? sizeText, string format, string? dateText,
        bool cameraFromXmp, bool lensFromXmp, bool dateFromXmp)
    {
        var nameBlock = Text(entry.DisplayName, 16, bold: true);
        nameBlock.TextTrimming = TextTrimming.CharacterEllipsis;

        var formatBadge = new Border
        {
            CornerRadius = new(7),
            Padding = new Thickness(8, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Text(string.IsNullOrEmpty(format) ? "PHOTO" : format, 11, bold: true, ink: AmberText)
        };
        formatBadge.Background = AmberSoft;

        var topRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10 };
        topRow.Children.Add(nameBlock);
        Grid.SetColumn(formatBadge, 1);
        topRow.Children.Add(formatBadge);

        var metricParts = new List<string>(3);
        if (resolution is not null) metricParts.Add(resolution);
        if (megapixels is not null) metricParts.Add(megapixels);
        if (sizeText is not null) metricParts.Add(sizeText);
        var metricLine = MutedText(metricParts.Count > 0 ? string.Join(" · ", metricParts) : (metadataLoaded ? "基础文件信息" : "正在读取照片信息…"), 12);

        var headerSection = Column(3, topRow, metricLine);
        if (dateText is not null)
        {
            Control dateLine = MutedText(dateText, 11.5);
            if (dateFromXmp)
                dateLine = Row(5, dateLine, XmpBadge());
            headerSection.Children.Add(dateLine);
        }

        var deviceIcon = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new(10),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Icon("aperture", 18, AmberText)
        };
        deviceIcon.Background = AmberSoft;

        Control deviceTag = MutedText("拍摄设备", 11, bold: true);
        if (cameraFromXmp)
            deviceTag = Row(5, deviceTag, XmpBadge());
        var cameraName = Text(camera ?? (metadataLoaded ? "未记录相机型号" : "正在读取…"), 14.5, bold: camera is not null);
        if (camera is null) Token(cameraName, TextBlock.ForegroundProperty, "TextSecondaryBrush");
        cameraName.TextWrapping = TextWrapping.Wrap;

        var deviceStack = Column(2, deviceTag, cameraName);
        if (!string.IsNullOrWhiteSpace(lens))
        {
            var lensText = MutedText(lens, 12);
            lensText.TextWrapping = TextWrapping.Wrap;
            if (lensFromXmp)
            {
                var lensWrap = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 5, LineSpacing = 2 };
                lensWrap.Children.Add(lensText);
                lensWrap.Children.Add(XmpBadge());
                deviceStack.Children.Add(lensWrap);
            }
            else
            {
                deviceStack.Children.Add(lensText);
            }
        }
        deviceStack.VerticalAlignment = VerticalAlignment.Center;

        var deviceRow = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12 };
        deviceRow.Children.Add(deviceIcon);
        Grid.SetColumn(deviceStack, 1);
        deviceRow.Children.Add(deviceStack);

        var cardBody = Column(12, headerSection, Hairline(), deviceRow);
        return Card(cardBody, radius: 18, padding: new Thickness(14, 13));
    }

    private Border BuildExposureCard(
        string? focal, string? focal35, string? aperture, string? shutter,
        string? iso, string? ev, string? colorSpace, string? whiteBalance, string? filmSim,
        bool focalFromXmp, bool apertureFromXmp, bool shutterFromXmp, bool isoFromXmp,
        bool evFromXmp, bool colorSpaceFromXmp, bool whiteBalanceFromXmp, bool filmSimFromXmp)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new("*,Auto,*,Auto,*,Auto,*")
        };

        var cells = new (string Value, string Label, bool FromXmp)[]
        {
            (focal ?? "—", focal35 ?? "焦距", focalFromXmp),
            (aperture ?? "—", "光圈", apertureFromXmp),
            (shutter ?? "—", "快门", shutterFromXmp),
            (iso ?? "—", "ISO", isoFromXmp)
        };

        for (var i = 0; i < cells.Length; i++)
        {
            var (val, lbl, fromXmp) = cells[i];
            var hasValue = val != "—";
            var valueText = Text(val, 15.5, bold: true);
            valueText.HorizontalAlignment = HorizontalAlignment.Center;
            valueText.TextAlignment = TextAlignment.Center;
            if (!hasValue) Token(valueText, TextBlock.ForegroundProperty, "TextMutedBrush");

            var labelText = MutedText(lbl, 11);
            labelText.HorizontalAlignment = HorizontalAlignment.Center;
            labelText.TextAlignment = TextAlignment.Center;
            Control labelHost = labelText;
            if (fromXmp)
            {
                if (lbl.Length <= 4)
                {
                    var labelRow = Row(3, labelText, XmpBadge());
                    labelRow.HorizontalAlignment = HorizontalAlignment.Center;
                    labelHost = labelRow;
                }
                else
                {
                    var badge = XmpBadge();
                    badge.HorizontalAlignment = HorizontalAlignment.Center;
                    var labelStack = Column(2, labelText, badge);
                    labelStack.HorizontalAlignment = HorizontalAlignment.Center;
                    labelHost = labelStack;
                }
            }

            var cell = Column(3, valueText, labelHost);
            cell.HorizontalAlignment = HorizontalAlignment.Center;
            cell.VerticalAlignment = VerticalAlignment.Center;
            cell.Margin = new Thickness(4, 2);
            Grid.SetColumn(cell, i * 2);
            grid.Children.Add(cell);

            if (i < cells.Length - 1)
            {
                var divider = new Border
                {
                    Width = 0.75,
                    Height = 28,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                };
                Token(divider, Border.BackgroundProperty, "WorkspaceDividerBrush");
                Grid.SetColumn(divider, i * 2 + 1);
                grid.Children.Add(divider);
            }
        }

        var pills = new List<Control>();
        if (!string.IsNullOrWhiteSpace(ev)) pills.Add(MetaPill("曝光补偿", ev, evFromXmp));
        if (!string.IsNullOrWhiteSpace(colorSpace)) pills.Add(MetaPill("色彩", colorSpace, colorSpaceFromXmp));
        if (!string.IsNullOrWhiteSpace(whiteBalance)) pills.Add(MetaPill("白平衡", whiteBalance, whiteBalanceFromXmp));
        if (!string.IsNullOrWhiteSpace(filmSim)) pills.Add(MetaPill("模拟", filmSim, filmSimFromXmp));

        if (pills.Count == 0)
            return Card(grid, radius: 18, padding: new Thickness(10, 14));

        var wrap = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6 };
        foreach (var pill in pills) wrap.Children.Add(pill);

        return Card(Column(12, grid, Hairline(), wrap), radius: 18, padding: new Thickness(12, 13));
    }

    private static Border MetaPill(string label, string value, bool fromXmp = false)
    {
        var row = Row(5, MutedText(label, 11), Text(value, 11.5, bold: true));
        if (fromXmp) row.Children.Add(XmpBadge());
        row.VerticalAlignment = VerticalAlignment.Center;
        var pill = new Border
        {
            CornerRadius = new(8),
            Padding = new Thickness(9, 4),
            Child = row
        };
        Surface(pill, "SurfaceMutedBrush");
        return pill;
    }

    private void RenderSearchResults(
        string query, string? camera, string? lens, string? focal, string? focal35,
        string? aperture, string? shutter, string? iso, string? ev,
        string? resolution, string? megapixels, string? sizeText, string format, bool isRaw,
        string? colorSpace, string? whiteBalance, string? filmSim,
        string? takenAt, string? modifiedAt, string? gps, string pathDisplay,
        bool cameraFromXmp, bool lensFromXmp, bool focalFromXmp, bool apertureFromXmp,
        bool shutterFromXmp, bool isoFromXmp, bool evFromXmp, bool resolutionFromXmp,
        bool colorSpaceFromXmp, bool whiteBalanceFromXmp, bool filmSimFromXmp,
        bool dateFromXmp, bool gpsFromXmp)
    {
        var allFields = new (string Group, string Label, string Keywords, string? Value, bool FromXmp)[]
        {
            ("拍摄设备", "相机", "camera make model device", camera, cameraFromXmp),
            ("拍摄设备", "镜头", "lens", lens, lensFromXmp),
            ("曝光参数", "焦距", "focal length mm", focal35 is not null && focal is not null ? $"{focal} ({focal35})" : focal, focalFromXmp),
            ("曝光参数", "光圈", "aperture fnumber", aperture, apertureFromXmp),
            ("曝光参数", "快门", "shutter exposure time", shutter, shutterFromXmp),
            ("曝光参数", "ISO", "iso sensitivity", iso, isoFromXmp),
            ("曝光参数", "曝光补偿", "exposure bias compensation ev", ev, evFromXmp),
            ("图像规格", isRaw ? "EXIF 记录尺寸" : "分辨率", "resolution dimensions width height",
                resolution is not null ? (megapixels is not null ? $"{resolution} ({megapixels})" : resolution) : null, resolutionFromXmp),
            ("图像规格", "文件大小", "size bytes", sizeText, false),
            ("图像规格", "文件格式", "format type", string.IsNullOrEmpty(format) ? null : format, false),
            ("图像规格", "色彩空间", "color colour space", colorSpace, colorSpaceFromXmp),
            ("图像规格", "白平衡", "white balance", whiteBalance, whiteBalanceFromXmp),
            ("图像规格", "胶片模拟", "film simulation profile", filmSim, filmSimFromXmp),
            ("图像规格", "拍摄时间", "date taken time", takenAt, dateFromXmp),
            ("图像规格", "修改时间", "date modified time", modifiedAt, false),
            ("位置与路径", "位置坐标", "location gps", gps, gpsFromXmp),
            ("位置与路径", "文件位置", "path file folder", pathDisplay, false)
        };

        var matched = allFields.Where(item =>
            (item.FromXmp && query.Equals("xmp", StringComparison.OrdinalIgnoreCase)) ||
            $"{item.Group} {item.Label} {item.Keywords} {item.Value}".Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();

        if (matched.Length == 0)
        {
            var empty = MutedText("没有匹配的 EXIF 参数", 13.5);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new Thickness(0, 24);
            contentHost.Children.Add(empty);
            return;
        }

        var rows = matched.Select(item => KeyValueRow(item.Label, item.Value ?? "—", item.FromXmp)).ToArray();
        contentHost.Children.Add(SectionCaption($"匹配结果（{matched.Length}）"));
        contentHost.Children.Add(InsetGroup(14, "SurfaceBrush", rows));
    }

    private static TextBlock SectionCaption(string title)
    {
        var label = MutedText(title, 12, bold: true);
        label.Margin = new Thickness(4, 2, 0, -4);
        return label;
    }

    private static Border XmpBadge()
    {
        var badge = new Border
        {
            Classes = { "exif-xmp-badge" },
            CornerRadius = new(4),
            Padding = new Thickness(4, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Background = AmberSoft,
            Child = Text("XMP", 9.5, bold: true, ink: AmberText)
        };
        AutomationProperties.SetName(badge, "XMP");
        return badge;
    }

    private static Control KeyValueRow(string label, string value, bool fromXmp = false)
    {
        Control key = MutedText(label, 13.5);
        key.VerticalAlignment = VerticalAlignment.Center;
        if (fromXmp)
        {
            var keyRow = Row(5, key, XmpBadge());
            keyRow.VerticalAlignment = VerticalAlignment.Center;
            key = keyRow;
        }
        var val = Text(value, 13.5, bold: true);
        val.HorizontalAlignment = HorizontalAlignment.Right;
        val.TextAlignment = TextAlignment.Right;
        val.TextWrapping = TextWrapping.Wrap;
        val.VerticalAlignment = VerticalAlignment.Center;

        var grid = new Grid
        {
            ColumnDefinitions = new("Auto,*"),
            ColumnSpacing = 14,
            Margin = new Thickness(14, 11)
        };
        grid.Children.Add(key);
        Grid.SetColumn(val, 1);
        grid.Children.Add(val);
        return grid;
    }

    private static Control PathRow(string label, string path)
    {
        var key = MutedText(label, 12);
        var val = Text(path, 12.5, bold: false);
        Token(val, TextBlock.ForegroundProperty, "TextSecondaryBrush");
        val.TextWrapping = TextWrapping.Wrap;
        var stack = Column(3, key, val);
        stack.Margin = new Thickness(14, 10);
        return stack;
    }

    private static string? Join(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first) && string.IsNullOrWhiteSpace(second)) return null;
        if (string.IsNullOrWhiteSpace(first)) return second!.Trim();
        if (string.IsNullOrWhiteSpace(second)) return first!.Trim();
        var a = first.Trim();
        var b = second.Trim();
        return b.StartsWith(a, StringComparison.OrdinalIgnoreCase) ? b : $"{a} {b}";
    }

    private static string? FormatFocal(double? value) =>
        value is { } mm and > 0 ? FormattableString.Invariant($"{mm:0.#}mm") : null;

    private static string? FormatShutter(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        return trimmed.EndsWith('s') ? trimmed : trimmed + "s";
    }

    private static string? FormatColorSpace(string? raw)
    {
        var clean = FormatTag(raw);
        if (clean is null) return null;
        return clean.Equals("Uncalibrated", StringComparison.OrdinalIgnoreCase) ? null : clean;
    }

    private static string? FormatTag(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        return trimmed.Equals("Undefined", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("None", StringComparison.OrdinalIgnoreCase)
            ? null
            : trimmed;
    }

    public void Dispose() { lifetime.Cancel(); lifetime.Dispose(); histogram.DisposeCache(); }

    private sealed class Histogram : Control
    {
        private static readonly SKColor CanvasBgColor = new(0x11, 0x13, 0x18, 0xFF);
        private static readonly SKColor GridLineColor = new(0xFF, 0xFF, 0xFF, 0x18);
        private readonly HistogramBakeCache bakeCache = new();
        private MobileRgbHistogram? data;

        public MobileRgbHistogram? Data
        {
            get => data;
            set
            {
                if (ReferenceEquals(data, value)) return;
                data = value;
                bakeCache.Invalidate();
            }
        }

        public void DisposeCache() => bakeCache.Dispose();

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            bakeCache.Dispose();
            base.OnDetachedFromVisualTree(e);
        }

        public override void Render(DrawingContext context)
        {
            var rect = new Rect(Bounds.Size);
            if (rect.Width <= 2 || rect.Height <= 2) return;
            context.Custom(new HistogramDrawOp(rect, data, bakeCache));
        }

        private sealed class HistogramBakeCache : IDisposable
        {
            private SKImage? image;
            private MobileRgbHistogram? cachedData;
            private int widthPx;
            private int heightPx;
            private IntPtr grHandle;

            public bool TryGet(MobileRgbHistogram? data, int wPx, int hPx, GRContext? gr, out SKImage? baked)
            {
                var handle = gr?.Handle ?? IntPtr.Zero;
                if (image is not null && ReferenceEquals(cachedData, data) && widthPx == wPx && heightPx == hPx && grHandle == handle)
                {
                    baked = image;
                    return true;
                }
                baked = null;
                return false;
            }

            public void Store(SKImage next, MobileRgbHistogram? data, int wPx, int hPx, GRContext? gr)
            {
                image?.Dispose();
                image = next;
                cachedData = data;
                widthPx = wPx;
                heightPx = hPx;
                grHandle = gr?.Handle ?? IntPtr.Zero;
            }

            public void Invalidate()
            {
                image?.Dispose();
                image = null;
                cachedData = null;
                widthPx = heightPx = 0;
                grHandle = IntPtr.Zero;
            }

            public void Dispose() => Invalidate();
        }

        private sealed class HistogramDrawOp(Rect rect, MobileRgbHistogram? data, HistogramBakeCache cache) : ICustomDrawOperation
        {
            public Rect Bounds => rect;
            public bool HitTest(Point p) => false;
            public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
            public void Dispose() { }

            public void Render(ImmediateDrawingContext context)
            {
                var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
                if (feature is null) return;
                using var lease = feature.Lease();
                var canvas = lease.SkCanvas;
                var matrix = canvas.TotalMatrix;
                var scaleX = Math.Max(1f, MathF.Abs(matrix.ScaleX));
                var scaleY = Math.Max(1f, MathF.Abs(matrix.ScaleY));
                var widthPx = Math.Clamp((int)Math.Ceiling(rect.Width * scaleX), 4, 2048);
                var heightPx = Math.Clamp((int)Math.Ceiling(rect.Height * scaleY), 4, 1024);

                if (!cache.TryGet(data, widthPx, heightPx, lease.GrContext, out var baked) || baked is null)
                {
                    baked = Bake(lease.GrContext, widthPx, heightPx, (float)rect.Width, (float)rect.Height, scaleX, scaleY, data);
                    if (baked is not null)
                        cache.Store(baked, data, widthPx, heightPx, lease.GrContext);
                }

                var dest = new SKRect(0, 0, (float)rect.Width, (float)rect.Height);
                if (baked is not null)
                {
                    canvas.DrawImage(baked, new SKRect(0, 0, baked.Width, baked.Height), dest,
                        new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
                }
                else
                {
                    DrawVector(canvas, (float)rect.Width, (float)rect.Height, data);
                }
            }

            private static SKImage? Bake(GRContext? gr, int widthPx, int heightPx, float logicalW, float logicalH,
                float scaleX, float scaleY, MobileRgbHistogram? data)
            {
                var info = new SKImageInfo(widthPx, heightPx, SKColorType.Rgba8888, SKAlphaType.Premul);
                using var surface = (gr is not null ? SKSurface.Create(gr, budgeted: true, info) : null)
                    ?? SKSurface.Create(new SKImageInfo(widthPx, heightPx, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
                if (surface is null) return null;
                var sc = surface.Canvas;
                sc.Clear(CanvasBgColor);
                sc.Scale(scaleX, scaleY);
                DrawVector(sc, logicalW, logicalH, data);
                return surface.Snapshot();
            }

            private static void DrawVector(SKCanvas canvas, float w, float h, MobileRgbHistogram? data)
            {
                using (var bg = new SKPaint { Color = CanvasBgColor, Style = SKPaintStyle.Fill })
                    canvas.DrawRect(0, 0, w, h, bg);

                using (var grid = new SKPaint { Color = GridLineColor, Style = SKPaintStyle.Stroke, StrokeWidth = 0.75f, IsAntialias = false })
                {
                    for (var q = 1; q <= 3; q++)
                    {
                        var x = w * q / 4f;
                        canvas.DrawLine(x, 0, x, h, grid);
                    }
                }

                if (data is null) return;
                DrawChannel(canvas, w, h, data.Luma, new SKColor(0xFF, 0xFF, 0xFF, 0x38), new SKColor(0xFF, 0xFF, 0xFF, 0x04), new SKColor(0xFF, 0xFF, 0xFF, 0x70), 1.0f);
                DrawChannel(canvas, w, h, data.Red, new SKColor(0xEF, 0x44, 0x44, 0x88), new SKColor(0xEF, 0x44, 0x44, 0x08), new SKColor(0xF8, 0x71, 0x71, 0xCC), 1.15f);
                DrawChannel(canvas, w, h, data.Green, new SKColor(0x22, 0xC5, 0x5E, 0x80), new SKColor(0x22, 0xC5, 0x5E, 0x08), new SKColor(0x4A, 0xDE, 0x80, 0xCC), 1.15f);
                DrawChannel(canvas, w, h, data.Blue, new SKColor(0x3B, 0x82, 0xF6, 0x88), new SKColor(0x3B, 0x82, 0xF6, 0x08), new SKColor(0x60, 0xA5, 0xFA, 0xCC), 1.15f);
            }

            private static void DrawChannel(SKCanvas canvas, float w, float h, float[] bins,
                SKColor topFill, SKColor bottomFill, SKColor strokeColor, float strokeWidth)
            {
                if (bins.Length < 2) return;
                using var fillPath = new SKPath();
                using var linePath = new SKPath();

                var firstX = 0f;
                var firstY = h * (1f - MathF.Sqrt(Math.Clamp(bins[0], 0f, 1f)) * 0.92f);
                fillPath.MoveTo(0f, h);
                fillPath.LineTo(firstX, firstY);
                linePath.MoveTo(firstX, firstY);

                var prevX = firstX;
                var prevY = firstY;
                var invCount = 1f / (bins.Length - 1);
                for (var i = 1; i < bins.Length; i++)
                {
                    var nextX = w * i * invCount;
                    var nextY = h * (1f - MathF.Sqrt(Math.Clamp(bins[i], 0f, 1f)) * 0.92f);
                    var midX = (prevX + nextX) * 0.5f;
                    fillPath.CubicTo(midX, prevY, midX, nextY, nextX, nextY);
                    linePath.CubicTo(midX, prevY, midX, nextY, nextX, nextY);
                    prevX = nextX;
                    prevY = nextY;
                }
                fillPath.LineTo(w, h);
                fillPath.Close();

                using var shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, 0), new SKPoint(0, h), [topFill, bottomFill], SKShaderTileMode.Clamp);
                using var fillPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Shader = shader };
                using var strokePaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = strokeWidth, Color = strokeColor };
                canvas.DrawPath(fillPath, fillPaint);
                canvas.DrawPath(linePath, strokePaint);
            }
        }
    }
}
