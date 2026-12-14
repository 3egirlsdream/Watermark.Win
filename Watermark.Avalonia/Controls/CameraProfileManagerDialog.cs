using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>
/// Desktop manager & acquisition guide for Built-in Open-Source, Adobe DNG Converter,
/// and community/custom .dcp camera profiles.
/// </summary>
public sealed class CameraProfileManagerDialog : Window
{
    private readonly string? activeCameraMake;
    private readonly string? activeCameraModel;
    private readonly string? activeUniqueCameraModel;
    private readonly TextBox searchBox;
    private readonly StackPanel listHost = new() { Spacing = 6 };
    private readonly TextBlock summaryText;
    private readonly NativeToast toast = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 0, 14)
    };
    private bool busy;

    public string? SelectedProfileId { get; private set; }
    public bool LibraryChanged { get; private set; }

    public CameraProfileManagerDialog(string? make, string? model, string? uniqueCameraModel, string? currentProfileId)
    {
        activeCameraMake = make;
        activeCameraModel = model;
        activeUniqueCameraModel = uniqueCameraModel;
        SelectedProfileId = currentProfileId;

        Title = "相机配置文件管理 (.dcp)";
        Width = 680;
        Height = 620;
        MinWidth = 560;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = StudioTheme.PanelSurface;

        var headerTitle = new TextBlock
        {
            Text = "相机配置文件 (.dcp)",
            FontSize = 16,
            FontWeight = FontWeight.Bold,
            Foreground = StudioTheme.Brush("#182131")
        };
        var cameraLabel = !string.IsNullOrWhiteSpace(uniqueCameraModel)
            ? $"当前 RAW 机身：{uniqueCameraModel}"
            : !string.IsNullOrWhiteSpace(model)
                ? $"当前 RAW 机身：{model}"
                : "内置开源基准 + Adobe 官方 / 开源社区 .dcp 导入";
        summaryText = new TextBlock
        {
            Text = cameraLabel,
            FontSize = 12,
            Foreground = StudioTheme.InkSecondary
        };
        var headerText = new StackPanel { Spacing = 2, Children = { headerTitle, summaryText } };

        var importFilesBtn = ActionButton("导入 .dcp / .zip", "file-arrow-up", primary: true, ImportFilesAsync);
        var importFolderBtn = ActionButton("导入文件夹", "folder-open", primary: false, ImportFolderAsync);
        var scanAdobeBtn = ActionButton("扫描本机 Adobe 配置", "magnifying-glass", primary: false, ScanAdobeAsync);

        var actionsRow = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 8,
            LineSpacing = 6,
            Children = { importFilesBtn, importFolderBtn, scanAdobeBtn }
        };

        var adobeCard = GuideCard(
            "Adobe 官方配置文件（免费下载）",
            "下载并安装免费的 Adobe DNG Converter 后，系统会自动安装 Adobe Standard 与各大厂商 Camera Matching（如富士胶片模拟、索尼创意风格、佳能人像等）配置文件。",
            OperatingSystem.IsMacOS()
                ? "macOS 默认目录：/Library/Application Support/Adobe/CameraRaw/CameraProfiles"
                : "Windows 默认目录：C:\\ProgramData\\Adobe\\CameraRaw\\CameraProfiles",
            "前往 Adobe 官方下载页",
            "arrow-square-out",
            () => OpenUrlAsync(WMCameraProfiles.AdobeDngConverterUrl));

        var openSourceCard = GuideCard(
            "开源相机配置文件",
            "应用已内置 4 套零 GPL 风险开源基准（基于 LibRaw 千款相机矩阵 + OpenColorIO 基调/AgX）。你也可以下载社区开源 .dcp 或用色卡自制 .dcp 后直接导入。",
            "支持 RawTherapee 开源配置文件库、DCamProf、ColorChecker 生成的 .dcp",
            "浏览开源 .dcp 仓库",
            "arrow-square-out",
            () => OpenUrlAsync(WMCameraProfiles.OpenSourceDcpGuideUrl));

        var guidesGrid = new Grid
        {
            ColumnDefinitions = new("*,*"),
            ColumnSpacing = 10
        };
        guidesGrid.Children.Add(adobeCard);
        Grid.SetColumn(openSourceCard, 1);
        guidesGrid.Children.Add(openSourceCard);

        searchBox = new TextBox
        {
            PlaceholderText = "按机型或配置文件名称筛选（如 Sony、FUJIFILM、Standard）…",
            Height = 32,
            FontSize = 12.5,
            Padding = new Thickness(10, 0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        searchBox.TextChanged += (_, _) => RebuildList();

        var scroll = new ScrollViewer
        {
            Content = listHost,
            Padding = new Thickness(0, 4, 4, 4)
        };

        var closeBtn = new Button
        {
            Content = "完成",
            Height = 32,
            Padding = new Thickness(18, 0),
            CornerRadius = new CornerRadius(7),
            Background = StudioTheme.Accent,
            Foreground = Brushes.White,
            FontWeight = FontWeight.SemiBold,
            Cursor = new Cursor(StandardCursorType.Hand),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        closeBtn.Click += (_, _) => Close();

        var layout = new Grid
        {
            RowDefinitions = new("Auto,Auto,Auto,Auto,*,Auto"),
            RowSpacing = 10,
            Margin = new Thickness(18, 16)
        };
        layout.Children.Add(headerText);
        Grid.SetRow(actionsRow, 1);
        layout.Children.Add(actionsRow);
        Grid.SetRow(guidesGrid, 2);
        layout.Children.Add(guidesGrid);
        Grid.SetRow(searchBox, 3);
        layout.Children.Add(searchBox);
        Grid.SetRow(scroll, 4);
        layout.Children.Add(scroll);
        Grid.SetRow(closeBtn, 5);
        layout.Children.Add(closeBtn);

        Content = new Grid { Children = { layout, toast } };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };

        RebuildList();
    }

    private Button ActionButton(string label, string iconName, bool primary, Func<Task> action)
    {
        var icon = new PhosphorIcon(iconName) { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        var fg = primary ? Brushes.White : StudioTheme.Brush("#1E293B");
        TextElement.SetForeground(icon, fg);
        var btn = new Button
        {
            Height = 32,
            Padding = new Thickness(12, 0),
            CornerRadius = new CornerRadius(7),
            Background = primary ? StudioTheme.Accent : StudioTheme.CardSurface,
            BorderBrush = primary ? StudioTheme.Accent : StudioTheme.Border,
            BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    icon,
                    new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeight.Medium, Foreground = fg, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        AutomationProperties.SetName(btn, label);
        btn.Click += async (_, _) =>
        {
            if (busy) return;
            busy = true;
            try { await action(); }
            catch (Exception ex) { toast.Show(ex.Message, true); }
            finally { busy = false; }
        };
        return btn;
    }

    private Border GuideCard(string title, string desc, string pathHint, string linkLabel, string iconName, Func<Task> onLink)
    {
        var linkIcon = new PhosphorIcon(iconName) { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(linkIcon, StudioTheme.Accent);
        var linkBtn = new Button
        {
            Height = 26,
            Padding = new Thickness(8, 0),
            CornerRadius = new CornerRadius(6),
            Background = StudioTheme.Brush("#EEF4FF"),
            BorderBrush = StudioTheme.Brush("#C7D7F4"),
            BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    linkIcon,
                    new TextBlock { Text = linkLabel, FontSize = 11.5, FontWeight = FontWeight.Medium, Foreground = StudioTheme.Accent, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        linkBtn.Click += async (_, _) => await onLink();

        return new Border
        {
            Background = StudioTheme.CardSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 10),
            Child = new StackPanel
            {
                Spacing = 5,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Brush("#182131") },
                    new TextBlock { Text = desc, FontSize = 11, Foreground = StudioTheme.InkSecondary, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = pathHint, FontSize = 10.5, Foreground = StudioTheme.Brush("#64748B"), TextWrapping = TextWrapping.Wrap },
                    linkBtn
                }
            }
        };
    }

    private async Task OpenUrlAsync(string url)
    {
        try
        {
            if (TopLevel.GetTopLevel(this)?.Launcher is { } launcher)
            {
                await launcher.LaunchUriAsync(new Uri(url));
                return;
            }
            toast.Show($"请访问：{url}");
        }
        catch (Exception ex)
        {
            toast.Show($"无法打开链接：{ex.Message}", true);
        }
    }

    private async Task ImportFilesAsync()
    {
        if (StorageProvider is not { } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择相机配置文件 (.dcp / .zip)",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("相机配置文件 (.dcp / .zip)") { Patterns = ["*.dcp", "*.DCP", "*.zip", "*.ZIP"] }
            ]
        });
        if (files.Count == 0) return;

        var streams = new List<(string Name, Stream Stream)>();
        try
        {
            foreach (var file in files)
                streams.Add((file.Name, await file.OpenReadAsync()));
            var result = await WMCameraProfiles.ImportStreamsAsync(streams);
            LibraryChanged |= result.ImportedCount > 0;
            RebuildList();
            if (result.ImportedCount > 0)
                toast.Show($"已导入 {result.ImportedCount} 个相机配置文件" + (result.SkippedCount > 0 ? $"（跳过 {result.SkippedCount} 个重复）" : ""));
            else if (result.Errors.Count > 0)
                toast.Show(result.Errors[0], true);
            else
                toast.Show("所选配置文件已存在，无需重复导入。");
        }
        finally
        {
            foreach (var (_, s) in streams) await s.DisposeAsync();
            foreach (var f in files) f.Dispose();
        }
    }

    private async Task ImportFolderAsync()
    {
        if (StorageProvider is not { } storage) return;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择包含 .dcp 配置文件的文件夹",
            AllowMultiple = false
        });
        using var folder = folders.FirstOrDefault();
        if (folder?.TryGetLocalPath() is not { Length: > 0 } localPath) return;

        var result = await WMCameraProfiles.ImportFolderAsync(localPath);
        LibraryChanged |= result.ImportedCount > 0;
        RebuildList();
        if (result.ImportedCount > 0)
            toast.Show($"已从文件夹导入 {result.ImportedCount} 个相机配置文件。");
        else if (result.Errors.Count > 0)
            toast.Show(result.Errors[0], true);
        else
            toast.Show("该文件夹内未发现新的有效 .dcp 文件。");
    }

    private async Task ScanAdobeAsync()
    {
        var result = await WMCameraProfiles.ScanAdobeInstalledProfilesAsync();
        LibraryChanged |= result.AddedCount > 0;
        RebuildList();
        if (result.ScannedDirectories.Count == 0)
        {
            toast.Show("未检测到本机 Adobe CameraProfiles 目录，请先安装免费版 Adobe DNG Converter。", true);
            return;
        }
        if (result.DiscoveredCount == 0)
        {
            toast.Show("已扫描 Adobe 目录，但未发现 .dcp 文件。", true);
            return;
        }
        toast.Show($"已扫描 {result.DiscoveredCount} 个 Adobe 配置（覆盖 {result.CameraCount} 款机型，新增 {result.AddedCount} 个）。");
    }

    private void RebuildList()
    {
        listHost.Children.Clear();
        var query = (searchBox.Text ?? string.Empty).Trim();
        var (builtIn, matched, others) = WMCameraProfiles.MatchForCamera(activeCameraMake, activeCameraModel, activeUniqueCameraModel);

        bool MatchesQuery(WMCameraProfileDescriptor item) =>
            string.IsNullOrEmpty(query)
            || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || (item.UniqueCameraModel?.Contains(query, StringComparison.OrdinalIgnoreCase) == true);

        AddGroup("内置开源配置（全机型通用）", builtIn.Where(MatchesQuery).ToList());
        if (matched.Count > 0)
            AddGroup("匹配当前机身的配置文件", matched.Where(MatchesQuery).ToList());
        var filteredOthers = others.Where(MatchesQuery).Take(120).ToList();
        if (filteredOthers.Count > 0)
            AddGroup($"已索引的其他机身配置文件（显示 {filteredOthers.Count}/{others.Count}）", filteredOthers);

        var totalExternal = matched.Count + others.Count;
        var cameraPrefix = !string.IsNullOrWhiteSpace(activeUniqueCameraModel) ? $"当前机身：{activeUniqueCameraModel} · " : "";
        summaryText.Text = $"{cameraPrefix}内置 {builtIn.Count} 套，已导入/索引 {totalExternal} 个 .dcp（匹配本机 {matched.Count} 个）";
    }

    private void AddGroup(string title, IReadOnlyList<WMCameraProfileDescriptor> items)
    {
        if (items.Count == 0) return;
        listHost.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.Brush("#475569"),
            Margin = new Thickness(2, 6, 0, 2)
        });
        foreach (var item in items)
            listHost.Children.Add(ProfileRow(item));
    }

    private Border ProfileRow(WMCameraProfileDescriptor item)
    {
        var isSelected = string.Equals(SelectedProfileId, item.Id, StringComparison.Ordinal);
        var sourceLabel = item.Source switch
        {
            WMCameraProfileSource.BuiltInOpenSource => "内置开源",
            WMCameraProfileSource.AdobeInstalled => "Adobe",
            _ => "已导入"
        };
        var details = new List<string> { sourceLabel };
        if (!string.IsNullOrWhiteSpace(item.UniqueCameraModel)) details.Add(item.UniqueCameraModel!);
        if (item.HasDualIlluminant) details.Add("双光源");
        if (item.HasHueSatMap) details.Add("HueSatMap");
        if (item.HasLookTable) details.Add("LookTable");
        if (item.HasToneCurve) details.Add("曲线");

        var titleStack = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = item.Name, FontSize = 12.5, FontWeight = FontWeight.Medium, Foreground = StudioTheme.Brush("#182131") },
                new TextBlock { Text = string.Join(" · ", details), FontSize = 10.5, Foreground = StudioTheme.Brush("#64748B") }
            }
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        var selectBtn = new Button
        {
            Content = isSelected ? "已使用" : "使用",
            Height = 26,
            Padding = new Thickness(10, 0),
            CornerRadius = new CornerRadius(6),
            Background = isSelected ? StudioTheme.AccentSoft : StudioTheme.CardSurface,
            BorderBrush = isSelected ? StudioTheme.AccentBorder : StudioTheme.Border,
            BorderThickness = new Thickness(1),
            Foreground = isSelected ? StudioTheme.Accent : StudioTheme.Brush("#1E293B"),
            FontSize = 11.5,
            FontWeight = FontWeight.Medium,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        selectBtn.Click += (_, _) =>
        {
            SelectedProfileId = item.Id;
            RebuildList();
        };
        buttons.Children.Add(selectBtn);

        if (!item.IsBuiltIn)
        {
            var trashIcon = new PhosphorIcon("trash") { Width = 13, Height = 13 };
            TextElement.SetForeground(trashIcon, StudioTheme.Brush("#A84437"));
            var removeBtn = new Button
            {
                Content = trashIcon,
                Width = 26,
                Height = 26,
                Padding = default,
                CornerRadius = new CornerRadius(6),
                Background = StudioTheme.CardSurface,
                BorderBrush = StudioTheme.Border,
                BorderThickness = new Thickness(1),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            ToolTip.SetTip(removeBtn, "移除该配置文件");
            removeBtn.Click += (_, _) =>
            {
                if (WMCameraProfiles.RemoveImported(item.Id))
                {
                    LibraryChanged = true;
                    if (SelectedProfileId == item.Id) SelectedProfileId = WMCameraProfiles.DefaultRawProfileId;
                    RebuildList();
                    toast.Show($"已移除「{item.Name}」");
                }
            };
            buttons.Children.Add(removeBtn);
        }

        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        row.Children.Add(titleStack);
        Grid.SetColumn(buttons, 1);
        row.Children.Add(buttons);

        return new Border
        {
            Background = isSelected ? StudioTheme.Brush("#F4F8FF") : StudioTheme.CardSurface,
            BorderBrush = isSelected ? StudioTheme.AccentBorder : StudioTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 7),
            Child = row
        };
    }
}
