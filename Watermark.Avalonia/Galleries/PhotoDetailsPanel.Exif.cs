using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal sealed partial class PhotoDetailsPanel
{
    private const int InitialVisibleExifCount = 24;

    private enum ExifCategory
    {
        All,
        Camera,
        Image,
        Location,
        Other
    }

    private static readonly (ExifCategory Category, string Label)[] CategoryDefinitions =
    [
        (ExifCategory.All, "全部"),
        (ExifCategory.Camera, "拍摄"),
        (ExifCategory.Image, "图像"),
        (ExifCategory.Location, "位置"),
        (ExifCategory.Other, "文件")
    ];

    private static readonly IReadOnlyDictionary<string, string> ExifChineseLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Make"] = "相机制造商",
        ["Model"] = "相机型号",
        ["CameraModelName"] = "相机型号",
        ["LensMake"] = "镜头厂商",
        ["LensModel"] = "镜头型号",
        ["Lens"] = "镜头",
        ["LensID"] = "镜头型号",
        ["LensSpecification"] = "镜头规格",
        ["ExposureTime"] = "快门速度",
        ["ShutterSpeedValue"] = "快门速度值",
        ["FNumber"] = "光圈",
        ["ApertureValue"] = "光圈值",
        ["MaxApertureValue"] = "最大光圈",
        ["ISO"] = "ISO 感光度",
        ["ISOSpeedRatings"] = "ISO 感光度",
        ["PhotographicSensitivity"] = "感光度",
        ["FocalLength"] = "焦距",
        ["FocalLengthIn35mmFormat"] = "等效 35mm 焦距",
        ["FocalLength35"] = "等效 35mm 焦距",
        ["ExposureBiasValue"] = "曝光补偿",
        ["ExposureCompensation"] = "曝光补偿",
        ["ExposureProgram"] = "曝光程序",
        ["ExposureMode"] = "曝光模式",
        ["MeteringMode"] = "测光模式",
        ["WhiteBalance"] = "白平衡",
        ["WhiteBalanceMode"] = "白平衡模式",
        ["Flash"] = "闪光灯",
        ["DateTimeOriginal"] = "拍摄时间",
        ["DateTimeDigitized"] = "数字化时间",
        ["CreateDate"] = "创建时间",
        ["DateTime"] = "修改时间",
        ["ModifyDate"] = "修改时间",
        ["OffsetTimeOriginal"] = "拍摄时区",
        ["SubSecTimeOriginal"] = "拍摄亚秒",
        ["SceneCaptureType"] = "场景类型",
        ["SensingMethod"] = "传感器类型",
        ["Contrast"] = "对比度",
        ["Saturation"] = "饱和度",
        ["Sharpness"] = "锐度",
        ["DigitalZoomRatio"] = "数码变焦",
        ["LightSource"] = "光源",
        ["BrightnessValue"] = "亮度值",
        ["CustomRendered"] = "自定义渲染",
        ["SubjectDistance"] = "对焦距离",
        ["BitsPerSample"] = "每通道位深",
        ["ColorSpace"] = "色彩空间",
        ["ColorType"] = "色彩类型",
        ["CompressionType"] = "压缩方式",
        ["Compression"] = "压缩算法",
        ["Orientation"] = "图像方向",
        ["ExifImageWidth"] = "图像宽度",
        ["ExifImageHeight"] = "图像高度",
        ["ImageWidth"] = "图像宽度",
        ["ImageHeight"] = "图像高度",
        ["XResolution"] = "水平分辨率",
        ["YResolution"] = "垂直分辨率",
        ["ResolutionUnit"] = "分辨率单位",
        ["SamplesPerPixel"] = "通道数",
        ["PhotometricInterpretation"] = "色彩解释",
        ["InterlaceMethod"] = "隔行扫描",
        ["FilterMethod"] = "滤镜方法",
        ["ProfileDescription"] = "ICC 配置文件",
        ["ProfileName"] = "ICC 配置文件",
        ["Gamma"] = "伽马值",
        ["DetectedFileTypeLongName"] = "文件格式全称",
        ["DetectedFileTypeName"] = "文件格式",
        ["DetectedMIMEType"] = "MIME 类型",
        ["FileName"] = "文件名",
        ["FileSize"] = "文件大小",
        ["FileModifiedDate"] = "文件修改时间",
        ["Software"] = "处理软件",
        ["Artist"] = "作者",
        ["Author"] = "作者",
        ["Creator"] = "创作者",
        ["Copyright"] = "版权信息",
        ["ImageDescription"] = "图像描述",
        ["UserComment"] = "用户备注",
        ["ExifVersion"] = "EXIF 版本",
        ["Rating"] = "评分",
        ["Label"] = "色标",
        ["Title"] = "标题",
        ["Sublocation"] = "子地点",
        ["GPSLatitude"] = "纬度",
        ["GPSLongitude"] = "经度",
        ["GPSAltitude"] = "海拔",
        ["GPSLatitudeRef"] = "南北纬",
        ["GPSLongitudeRef"] = "东西经",
        ["GPSTimeStamp"] = "GPS 时间",
        ["GPSDateStamp"] = "GPS 日期",
        ["City"] = "城市",
        ["ProvinceState"] = "省 / 州",
        ["CountryPrimaryLocationName"] = "国家 / 地区"
    };

    private static readonly IBrush ExifRowHoverSurface = StudioTheme.Brush("#F0F2F5");
    private static readonly IBrush ExifCountSurface = StudioTheme.Brush("#ECEEF2");
    private static readonly IBrush ExifCopySuccessSurface = StudioTheme.Brush("#1823784D");
    private static readonly IReadOnlyDictionary<string, string> EmptyExifTags = new Dictionary<string, string>();

    private readonly TextBlock exifCountText = new()
    {
        FontSize = 10.5,
        FontWeight = FontWeight.Medium,
        Foreground = StudioTheme.InkMuted,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Border exifCountBadge = new()
    {
        Background = ExifCountSurface,
        CornerRadius = new CornerRadius(999),
        Padding = new Thickness(7, 1.5),
        VerticalAlignment = VerticalAlignment.Center,
        IsVisible = false
    };
    private readonly Button copyAllExifButton = new()
    {
        Classes = { "exif-header-copy" },
        Theme = PlainButtonTheme,
        Width = 22,
        Height = 22,
        MinWidth = 22,
        MinHeight = 22,
        Padding = default,
        CornerRadius = new CornerRadius(5),
        VerticalAlignment = VerticalAlignment.Center,
        IsVisible = false
    };
    private readonly Button exifSearchClearButton = new()
    {
        Classes = { "exif-search-clear" },
        Theme = PlainButtonTheme,
        Width = 20,
        Height = 20,
        MinWidth = 20,
        MinHeight = 20,
        Padding = default,
        CornerRadius = new CornerRadius(4),
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 4, 0),
        IsVisible = false,
        Content = new PhosphorIcon("x") { Width = 11, Height = 11 }
    };
    private readonly Grid exifSearchBar = new();
    private readonly WrapPanel exifCategoryBar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, -4), IsVisible = false };
    private readonly TextBlock exifMatchStatus = new()
    {
        FontSize = 11,
        Foreground = StudioTheme.InkSubtle,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Button exifResetFilterButton = new()
    {
        Classes = { "exif-reset-link" },
        Theme = PlainButtonTheme,
        Padding = new Thickness(4, 1),
        CornerRadius = new CornerRadius(4),
        VerticalAlignment = VerticalAlignment.Center,
        Content = new TextBlock { Text = "重置", FontSize = 11, FontWeight = FontWeight.Medium }
    };
    private readonly Grid exifStatusRow = new() { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, IsVisible = false };
    private readonly StackPanel exifRows = new();
    private readonly Border exifCard = new()
    {
        Background = StudioTheme.DialogGroupSurface,
        BorderBrush = StudioTheme.DialogDivider,
        BorderThickness = new Thickness(1),
        CornerRadius = StudioTheme.RadiusMd,
        ClipToBounds = true
    };

    private HashSet<string> xmpTagKeys = new(StringComparer.OrdinalIgnoreCase);
    private ExifCategory selectedExifCategory = ExifCategory.All;
    private bool exifExpanded;
    private KeyValuePair<string, string>[] currentExifMatches = [];
    private int copyAllFeedbackVersion;

    private Control CreateExifHeaderAction()
    {
        exifCountBadge.Child = exifCountText;
        copyAllExifButton.Content = new PhosphorIcon("copy") { Width = 12.5, Height = 12.5 };
        AutomationProperties.SetName(copyAllExifButton, "复制全部 EXIF");
        ToolTip.SetTip(copyAllExifButton, "复制全部 EXIF");
        copyAllExifButton.Click += (_, _) => CopyCurrentExif();

        var host = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { exifCountBadge, copyAllExifButton }
        };
        AttachExifStyles(host);
        return host;
    }

    private Control CreateExifBody()
    {
        search.Watermark = "搜索字段名、中文或数值…";
        search.Height = 28;
        search.MinHeight = 28;
        search.FontSize = 12;
        search.Padding = new Thickness(27, 0, 24, 0);
        search.CornerRadius = new CornerRadius(6);
        search.Background = StudioTheme.CardSurface;
        search.BorderBrush = StudioTheme.Border;
        AutomationProperties.SetName(search, "搜索 EXIF 字段");

        var searchIcon = new PhosphorIcon("magnifying-glass")
        {
            Width = 12.5,
            Height = 12.5,
            Margin = new Thickness(9, 0, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        TextElement.SetForeground(searchIcon, StudioTheme.InkSubtle);

        AutomationProperties.SetName(exifSearchClearButton, "清除 EXIF 搜索");
        ToolTip.SetTip(exifSearchClearButton, "清除搜索");
        exifSearchClearButton.Click += (_, _) =>
        {
            search.Text = "";
            search.Focus();
        };
        search.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || string.IsNullOrEmpty(search.Text)) return;
            search.Text = "";
            e.Handled = true;
        };

        exifSearchBar.Children.Add(search);
        exifSearchBar.Children.Add(searchIcon);
        exifSearchBar.Children.Add(exifSearchClearButton);

        AutomationProperties.SetName(exifResetFilterButton, "重置 EXIF 筛选");
        exifResetFilterButton.Click += (_, _) => ResetExifFilters();
        exifStatusRow.Children.Add(exifMatchStatus);
        Grid.SetColumn(exifResetFilterButton, 1);
        exifStatusRow.Children.Add(exifResetFilterButton);

        exifCard.Child = exifRows;

        var root = new StackPanel
        {
            Spacing = 7,
            Children = { exifSearchBar, exifCategoryBar, exifStatusRow, exifCard }
        };
        AttachExifStyles(root);
        return root;
    }

    private void ResetExifState()
    {
        tags = EmptyExifTags;
        xmpTagKeys = new(StringComparer.OrdinalIgnoreCase);
        selectedExifCategory = ExifCategory.All;
        exifExpanded = false;
        currentExifMatches = [];
        exifRows.Children.Clear();
        exifCategoryBar.Children.Clear();
        exifCategoryBar.IsVisible = false;
        exifStatusRow.IsVisible = false;
        exifSearchBar.IsVisible = false;
        exifSearchClearButton.IsVisible = false;
        foreach (var badge in summaryXmpBadges.Values) badge.IsVisible = false;
        UpdateExifHeader(0, 0, filtered: false);
    }

    private void ResetExifFilters()
    {
        selectedExifCategory = ExifCategory.All;
        exifExpanded = false;
        if (!string.IsNullOrEmpty(search.Text))
            search.Text = "";
        else
            ShowTags();
    }

    private void ShowTags()
    {
        var query = search.Text?.Trim() ?? "";
        exifSearchClearButton.IsVisible = query.Length > 0;

        var ordered = tags.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase).ToArray();
        var categoryCounts = new Dictionary<ExifCategory, int>();
        foreach (var pair in ordered)
        {
            var category = ClassifyExifKey(pair.Key);
            categoryCounts[category] = categoryCounts.GetValueOrDefault(category) + 1;
        }

        if (selectedExifCategory != ExifCategory.All && !categoryCounts.ContainsKey(selectedExifCategory))
            selectedExifCategory = ExifCategory.All;

        var filtered = ordered.Where(pair => MatchesExifFilter(pair, query, selectedExifCategory, xmpTagKeys.Contains(pair.Key))).ToArray();
        currentExifMatches = filtered;

        var isFiltered = query.Length > 0 || selectedExifCategory != ExifCategory.All;
        UpdateExifHeader(filtered.Length, ordered.Length, isFiltered);

        if (exifSection.IsChecked != true)
        {
            exifRows.Children.Clear();
            return;
        }

        exifSearchBar.IsVisible = ordered.Length > 0;
        RenderExifCategoryBar(ordered.Length, categoryCounts);

        exifStatusRow.IsVisible = ordered.Length > 0 && isFiltered;
        if (exifStatusRow.IsVisible)
            exifMatchStatus.Text = $"匹配 {filtered.Length} / {ordered.Length} 项";

        exifRows.Children.Clear();

        if (ordered.Length == 0)
        {
            exifRows.Children.Add(CreateExifEmptyState("info", "暂无可用的 EXIF 信息", showReset: false));
            return;
        }

        if (filtered.Length == 0)
        {
            exifRows.Children.Add(CreateExifEmptyState("magnifying-glass", "未找到匹配的 EXIF 字段", showReset: true));
            return;
        }

        var limit = query.Length > 0 || exifExpanded ? filtered.Length : Math.Min(InitialVisibleExifCount, filtered.Length);
        var hasFooter = query.Length == 0 && filtered.Length > InitialVisibleExifCount;

        for (var i = 0; i < limit; i++)
        {
            var isLastRow = i + 1 == limit && !hasFooter;
            exifRows.Children.Add(CreateExifRow(filtered[i].Key, filtered[i].Value, showDivider: !isLastRow));
        }

        if (hasFooter)
            exifRows.Children.Add(CreateExifFooter(filtered.Length - limit));
    }

    private void UpdateExifHeader(int matched, int total, bool filtered)
    {
        exifCountBadge.IsVisible = total > 0;
        if (total > 0)
        {
            exifCountText.Text = filtered ? $"{matched} / {total}" : $"{total} 项";
            exifCountBadge.Background = filtered ? StudioTheme.AccentSoft : ExifCountSurface;
            exifCountText.Foreground = filtered ? StudioTheme.Accent : StudioTheme.InkMuted;
        }

        var canCopy = matched > 0;
        copyAllExifButton.IsVisible = canCopy;
        if (canCopy)
        {
            var label = filtered ? "复制当前筛选的 EXIF" : "复制全部 EXIF";
            ToolTip.SetTip(copyAllExifButton, label);
        }
    }

    private void RenderExifCategoryBar(int totalCount, Dictionary<ExifCategory, int> counts)
    {
        exifCategoryBar.Children.Clear();
        if (counts.Count < 2)
        {
            exifCategoryBar.IsVisible = false;
            return;
        }

        exifCategoryBar.IsVisible = true;
        foreach (var (category, label) in CategoryDefinitions)
        {
            var count = category == ExifCategory.All ? totalCount : counts.GetValueOrDefault(category);
            if (category != ExifCategory.All && count == 0) continue;

            var active = selectedExifCategory == category;
            var chip = new ToggleButton
            {
                Classes = { "exif-cat-chip" },
                Theme = PlainToggleTheme,
                IsChecked = active,
                Margin = new Thickness(0, 0, 5, 4),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = label, FontSize = 11, VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock
                        {
                            Text = count.ToString(),
                            FontSize = 10,
                            Opacity = active ? 0.9 : 0.65,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    }
                }
            };
            chip.Classes.Set("active", active);
            AutomationProperties.SetName(chip, $"EXIF 分类：{label}");
            chip.Click += (_, _) =>
            {
                selectedExifCategory = category;
                exifExpanded = false;
                ShowTags();
            };
            exifCategoryBar.Children.Add(chip);
        }
    }

    private Border CreateExifRow(string key, string rawValue, bool showDivider)
    {
        var displayValue = string.IsNullOrWhiteSpace(rawValue) ? "—" : rawValue.Trim();
        var chineseLabel = ExifChineseLabels.GetValueOrDefault(key);

        var isFromXmp = xmpTagKeys.Contains(key);
        var keyLine = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        keyLine.Children.Add(new TextBlock
        {
            Text = key,
            FontSize = 11,
            FontWeight = FontWeight.Medium,
            Foreground = StudioTheme.InkMuted,
            LineHeight = 15,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, chineseLabel is null && !isFromXmp ? 0 : 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        if (chineseLabel is not null)
        {
            keyLine.Children.Add(new TextBlock
            {
                Text = chineseLabel,
                FontSize = 10.5,
                Foreground = StudioTheme.InkSubtle,
                LineHeight = 15,
                Margin = new Thickness(0, 0, isFromXmp ? 5 : 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        if (isFromXmp)
        {
            keyLine.Children.Add(CreateXmpBadge());
        }

        var copyBtn = new Button
        {
            Classes = { "exif-copy-btn" },
            Theme = PlainButtonTheme,
            Width = 20,
            Height = 18,
            MinWidth = 20,
            MinHeight = 18,
            Padding = default,
            CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Top,
            Content = new PhosphorIcon("copy") { Width = 11.5, Height = 11.5 }
        };
        AutomationProperties.SetName(copyBtn, $"复制 {key}");
        ToolTip.SetTip(copyBtn, $"复制 {key} 数值");
        var feedbackVersion = 0;
        copyBtn.Click += (_, _) =>
        {
            CopyRequested?.Invoke(rawValue);
            FlashCopied(copyBtn, 11.5, ++feedbackVersion, () => feedbackVersion);
        };

        var header = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 4 };
        header.Children.Add(keyLine);
        Grid.SetColumn(copyBtn, 1);
        header.Children.Add(copyBtn);

        var valueBlock = new SelectableTextBlock
        {
            Text = displayValue,
            FontSize = 12,
            Foreground = StudioTheme.InkPrimary,
            LineHeight = 17,
            TextWrapping = TextWrapping.Wrap,
            SelectionBrush = StudioTheme.AccentSoft
        };
        AutomationProperties.SetName(valueBlock, $"{key} 数值");

        return new Border
        {
            Classes = { "exif-row" },
            Padding = new Thickness(10, 7),
            BorderBrush = StudioTheme.DialogDivider,
            BorderThickness = new Thickness(0, 0, 0, showDivider ? 1 : 0),
            Child = new StackPanel
            {
                Spacing = 2,
                Children = { header, valueBlock }
            }
        };
    }

    private Border CreateExifFooter(int remaining)
    {
        var expand = remaining > 0;
        var label = expand ? $"展开其余 {remaining} 项" : "收起部分字段";
        var icon = new PhosphorIcon(expand ? "caret-down" : "caret-up")
        {
            Width = 11,
            Height = 11,
            VerticalAlignment = VerticalAlignment.Center
        };
        var button = new Button
        {
            Classes = { "exif-expand-btn" },
            Theme = PlainButtonTheme,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Height = 30,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    icon,
                    new TextBlock { Text = label, FontSize = 11.5, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        AutomationProperties.SetName(button, expand ? "展开全部 EXIF" : "收起部分 EXIF");
        button.Click += (_, _) =>
        {
            exifExpanded = expand;
            ShowTags();
        };
        return new Border
        {
            BorderBrush = StudioTheme.DialogDivider,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = button
        };
    }

    private Border CreateExifEmptyState(string iconName, string message, bool showReset)
    {
        var icon = new PhosphorIcon(iconName, "light")
        {
            Width = 18,
            Height = 18,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        TextElement.SetForeground(icon, StudioTheme.InkSubtle);

        var stack = new StackPanel
        {
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                icon,
                new TextBlock
                {
                    Text = message,
                    FontSize = 11.5,
                    Foreground = StudioTheme.InkMuted,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center
                }
            }
        };

        if (showReset)
        {
            var clearBtn = new Button
            {
                Classes = { "exif-empty-reset" },
                Theme = PlainButtonTheme,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0),
                Content = new TextBlock { Text = "清除筛选", FontSize = 11.5, FontWeight = FontWeight.Medium }
            };
            AutomationProperties.SetName(clearBtn, "清除 EXIF 筛选");
            clearBtn.Click += (_, _) => ResetExifFilters();
            stack.Children.Add(clearBtn);
        }

        return new Border
        {
            Padding = new Thickness(12, 18),
            Child = stack
        };
    }

    private void CopyCurrentExif()
    {
        if (currentExifMatches.Length == 0) return;
        var text = string.Join(Environment.NewLine, currentExifMatches.Select(pair => $"{pair.Key}: {pair.Value}"));
        CopyRequested?.Invoke(text);
        FlashCopied(copyAllExifButton, 12.5, ++copyAllFeedbackVersion, () => copyAllFeedbackVersion);
    }

    private static void FlashCopied(Button button, double iconSize, int version, Func<int> currentVersion)
    {
        button.Classes.Add("copied");
        button.Content = new PhosphorIcon("check") { Width = iconSize, Height = iconSize };
        _ = RevertAsync();

        async Task RevertAsync()
        {
            await Task.Delay(1300);
            Dispatcher.UIThread.Post(() =>
            {
                if (currentVersion() != version) return;
                button.Classes.Remove("copied");
                button.Content = new PhosphorIcon("copy") { Width = iconSize, Height = iconSize };
            });
        }
    }

    internal static Border CreateXmpBadge()
    {
        var badge = new Border
        {
            Classes = { "exif-xmp-badge" },
            Background = StudioTheme.AccentSoft,
            BorderBrush = TagChipBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4, 0.5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = "XMP",
                FontSize = 9,
                FontWeight = FontWeight.SemiBold,
                Foreground = StudioTheme.Accent,
                LineHeight = 12,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        ToolTip.SetTip(badge, "该词条来自 XMP 元数据");
        AutomationProperties.SetName(badge, "XMP");
        return badge;
    }

    private static bool MatchesExifFilter(KeyValuePair<string, string> pair, string query, ExifCategory category, bool isFromXmp)
    {
        if (category != ExifCategory.All && ClassifyExifKey(pair.Key) != category)
            return false;
        if (query.Length == 0)
            return true;
        if (isFromXmp && query.Equals("xmp", StringComparison.OrdinalIgnoreCase))
            return true;
        if (pair.Key.Contains(query, StringComparison.OrdinalIgnoreCase))
            return true;
        if (pair.Value.Contains(query, StringComparison.OrdinalIgnoreCase))
            return true;
        return ExifChineseLabels.TryGetValue(pair.Key, out var zh) && zh.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private static ExifCategory ClassifyExifKey(string key)
    {
        if (key.StartsWith("GPS", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Latitude", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Longitude", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Altitude", StringComparison.OrdinalIgnoreCase)
            || key.Equals("City", StringComparison.OrdinalIgnoreCase)
            || key.Equals("CountryPrimaryLocationName", StringComparison.OrdinalIgnoreCase)
            || key.Equals("ProvinceState", StringComparison.OrdinalIgnoreCase)
            || key.Equals("Sublocation", StringComparison.OrdinalIgnoreCase)
            || key.Equals("Location", StringComparison.OrdinalIgnoreCase))
            return ExifCategory.Location;

        if (key.Equals("Make", StringComparison.OrdinalIgnoreCase)
            || key.Equals("Model", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Camera", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Lens", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Exposure", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Shutter", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Aperture", StringComparison.OrdinalIgnoreCase)
            || key.Equals("FNumber", StringComparison.OrdinalIgnoreCase)
            || key.Contains("ISO", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Sensitivity", StringComparison.OrdinalIgnoreCase)
            || key.Contains("FocalLength", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Flash", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Metering", StringComparison.OrdinalIgnoreCase)
            || key.Contains("WhiteBalance", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Focus", StringComparison.OrdinalIgnoreCase)
            || key.Contains("DateTime", StringComparison.OrdinalIgnoreCase)
            || key.Contains("SubSec", StringComparison.OrdinalIgnoreCase)
            || key.Contains("OffsetTime", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Scene", StringComparison.OrdinalIgnoreCase)
            || key.Contains("LightSource", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Brightness", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Sensing", StringComparison.OrdinalIgnoreCase)
            || key.Contains("DigitalZoom", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Subject", StringComparison.OrdinalIgnoreCase)
            || key.Equals("Contrast", StringComparison.OrdinalIgnoreCase)
            || key.Equals("Saturation", StringComparison.OrdinalIgnoreCase)
            || key.Equals("Sharpness", StringComparison.OrdinalIgnoreCase))
            return ExifCategory.Camera;

        if (key.Contains("ImageWidth", StringComparison.OrdinalIgnoreCase)
            || key.Contains("ImageHeight", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Pixel", StringComparison.OrdinalIgnoreCase)
            || key.Contains("BitsPerSample", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Color", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Compression", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Orientation", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Resolution", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Profile", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Photometric", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Planar", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Gamma", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Chromatic", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Interlace", StringComparison.OrdinalIgnoreCase)
            || key.Contains("FilterMethod", StringComparison.OrdinalIgnoreCase)
            || key.Contains("sRGB", StringComparison.OrdinalIgnoreCase))
            return ExifCategory.Image;

        return ExifCategory.Other;
    }

    private static void AttachExifStyles(Control host)
    {
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-header-copy"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, Brushes.Transparent),
                new Setter(BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkMuted)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-header-copy").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.HoverSurface),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkPrimary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-header-copy").Class("copied"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, ExifCopySuccessSurface),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Success)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-search-clear"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, Brushes.Transparent),
                new Setter(BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkSubtle)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-search-clear").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.HoverSurface),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkPrimary)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("exif-cat-chip"))
        {
            Setters =
            {
                new Setter(HeightProperty, 22d),
                new Setter(MinHeightProperty, 22d),
                new Setter(PaddingProperty, new Thickness(8, 0)),
                new Setter(CornerRadiusProperty, new CornerRadius(999)),
                new Setter(BorderThicknessProperty, new Thickness(1)),
                new Setter(BackgroundProperty, StudioTheme.SubtleSurface),
                new Setter(BorderBrushProperty, StudioTheme.DialogDivider),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkSecondary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("exif-cat-chip").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.HoverSurface),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkPrimary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("exif-cat-chip").Class("active"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.AccentSoft),
                new Setter(BorderBrushProperty, TagChipBorder),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Accent),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("exif-cat-chip").Class("active").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.AccentSoftHover),
                new Setter(BorderBrushProperty, StudioTheme.AccentBorder),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.AccentHover)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<Border>().Class("exif-row"))
        {
            Setters = { new Setter(BackgroundProperty, Brushes.Transparent) }
        });
        host.Styles.Add(new Style(x => x.OfType<Border>().Class("exif-row").Class(":pointerover"))
        {
            Setters = { new Setter(BackgroundProperty, ExifRowHoverSurface) }
        });

        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-copy-btn"))
        {
            Setters =
            {
                new Setter(OpacityProperty, 0d),
                new Setter(BackgroundProperty, Brushes.Transparent),
                new Setter(BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkMuted)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<Border>().Class("exif-row").Class(":pointerover").Descendant().OfType<Button>().Class("exif-copy-btn"))
        {
            Setters = { new Setter(OpacityProperty, 1d) }
        });
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-copy-btn").Class(":focus-visible"))
        {
            Setters = { new Setter(OpacityProperty, 1d) }
        });
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-copy-btn").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(OpacityProperty, 1d),
                new Setter(BackgroundProperty, StudioTheme.CardSurface),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkPrimary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-copy-btn").Class("copied"))
        {
            Setters =
            {
                new Setter(OpacityProperty, 1d),
                new Setter(BackgroundProperty, ExifCopySuccessSurface),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Success)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-expand-btn"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, Brushes.Transparent),
                new Setter(BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Accent)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-expand-btn").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, ExifRowHoverSurface),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.AccentHover)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-reset-link"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, Brushes.Transparent),
                new Setter(BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Accent)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-reset-link").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.AccentSoft),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.AccentHover)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-empty-reset"))
        {
            Setters =
            {
                new Setter(HeightProperty, 24d),
                new Setter(PaddingProperty, new Thickness(10, 0)),
                new Setter(CornerRadiusProperty, new CornerRadius(999)),
                new Setter(BorderThicknessProperty, new Thickness(1)),
                new Setter(BackgroundProperty, StudioTheme.CardSurface),
                new Setter(BorderBrushProperty, StudioTheme.Border),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkSecondary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("exif-empty-reset").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(BackgroundProperty, StudioTheme.HoverSurface),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkPrimary)
            }
        });
    }
}
