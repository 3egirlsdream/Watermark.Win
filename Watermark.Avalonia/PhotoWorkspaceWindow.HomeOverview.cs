using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private enum OverviewFilterMode { All, Local, External, Collections }
    private enum OverviewSortMode { Recent, Name, Count }

    private const double OverviewFolderSize = 152;
    private const double OverviewFolderCardWidth = 224;

    private readonly Grid galleryOverviewHost = new()
    {
        RowDefinitions = new RowDefinitions("*,Auto"),
        Background = FrostedOverviewChrome.StudioBackdrop,
        IsVisible = false
    };

    private OverviewFilterMode overviewFilterMode = OverviewFilterMode.All;
    private OverviewSortMode overviewSortMode = OverviewSortMode.Recent;
    private string overviewSearchQuery = string.Empty;
    private bool externalDeckExpanded = true;

    private readonly Dictionary<OverviewFilterMode, Button> overviewFilterButtons = [];
    private TextBox overviewSearchBox = null!;
    private Button overviewSearchClear = null!;
    private NativeSelect overviewSortSelect = null!;
    private TextBlock overviewGalleryFilterHint = null!;
    private Border overviewEmptyFilterState = null!;
    private TextBlock overviewEmptyFilterMessage = null!;
    private Border workflowExternalCardHost = null!;
    private Border workflowQuickImportCard = null!;
    private TextBlock overviewFooterRightText = null!;
    private Border overviewCountPillBorder = null!;

    private void InitializeHomeOverviewLayout()
    {
        galleryOverview.Background = Brushes.Transparent;
        galleryOverview.IsVisible = false;
        InitializeExternalStorageChrome();

        // 1. Hero Header (eyebrow + etched title + frosted archive count pill)
        var eyebrow = FrostedOverviewChrome.CreateArchivalCode("STUDIO WORKSPACE · LOCAL OFFLINE", 10.5);
        var mainTitle = FrostedOverviewChrome.CreateEtchedDisplayTitle("照片图库", 23);

        galleryOverviewCount.FontSize = 11;
        galleryOverviewCount.FontFamily = StudioTheme.MonoFont;
        galleryOverviewCount.FontWeight = FontWeight.SemiBold;
        galleryOverviewCount.LetterSpacing = 0.8;
        galleryOverviewCount.Foreground = FrostedOverviewChrome.InkEtchedMuted;
        galleryOverviewCount.VerticalAlignment = VerticalAlignment.Center;
        galleryOverviewCount.Margin = default;

        overviewCountPillBorder = new Border
        {
            Background = StudioTheme.Brush("#C8FFFFFF"),
            BorderBrush = StudioTheme.Brush("#1A0F172A"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(9, 2.5),
            VerticalAlignment = VerticalAlignment.Center,
            BoxShadow = FrostedOverviewChrome.FrostedPillShadow,
            Child = galleryOverviewCount
        };

        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { mainTitle, overviewCountPillBorder }
        };

        // 2. Controls Bar (left frosted segmented filter | right search + manage + create)
        var segmentPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center
        };
        overviewFilterButtons.Clear();
        AddOverviewFilterSegment(segmentPanel, OverviewFilterMode.All, "全部", "overview-filter-all");
        AddOverviewFilterSegment(segmentPanel, OverviewFilterMode.Local, "本地图库", "overview-filter-local");
        AddOverviewFilterSegment(segmentPanel, OverviewFilterMode.External, "外置存储", "overview-filter-external");
        AddOverviewFilterSegment(segmentPanel, OverviewFilterMode.Collections, "收藏与标签", "overview-filter-collections");
        UpdateOverviewFilterButtons();

        var segmentedTrack = new Border
        {
            Background = FrostedOverviewChrome.SegmentTrackFill,
            BorderBrush = StudioTheme.Brush("#180F172A"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(3),
            BoxShadow = FrostedOverviewChrome.FrostedPillShadow,
            VerticalAlignment = VerticalAlignment.Center,
            Child = segmentPanel
        };

        var searchIcon = new PhosphorIcon("magnifying-glass") { Width = 13.5, Height = 13.5, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(searchIcon, FrostedOverviewChrome.InkEtchedMuted);

        overviewSearchBox = new TextBox
        {
            PlaceholderText = "搜索图库、标签或设备…",
            FontSize = 12,
            FontFamily = StudioTheme.UiFont,
            Foreground = FrostedOverviewChrome.InkEtchedPrimary,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            MinHeight = 0,
            Height = 24,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "embedded-input" }
        };
        AutomationProperties.SetName(overviewSearchBox, "搜索图库、标签或设备");
        AutomationProperties.SetAutomationId(overviewSearchBox, "gallery-overview-search");

        var clearGlyph = new PhosphorIcon("x") { Width = 11, Height = 11, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(clearGlyph, FrostedOverviewChrome.InkEtchedMuted);
        overviewSearchClear = new Button
        {
            Content = clearGlyph,
            Classes = { "icon-action" },
            Width = 20,
            MinWidth = 20,
            Height = 20,
            MinHeight = 20,
            Padding = default,
            IsVisible = false,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(overviewSearchClear, "清除搜索");
        overviewSearchClear.Click += (_, _) =>
        {
            overviewSearchBox.Text = string.Empty;
            overviewSearchBox.Focus();
        };

        overviewSearchBox.TextChanged += (_, _) =>
        {
            var next = (overviewSearchBox.Text ?? string.Empty).Trim();
            overviewSearchClear.IsVisible = next.Length > 0;
            if (string.Equals(overviewSearchQuery, next, StringComparison.Ordinal)) return;
            overviewSearchQuery = next;
            BuildGalleryCards();
        };

        var searchInner = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 7,
            Children = { searchIcon, At(overviewSearchBox, 1), At(overviewSearchClear, 2) }
        };
        var searchShell = new Border
        {
            Width = 220,
            Height = 30,
            Padding = new Thickness(11, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "frosted-search-pill" },
            Child = searchInner
        };
        AutomationProperties.SetAutomationId(searchShell, "gallery-overview-search-shell");
        searchShell.PointerPressed += (_, e) =>
        {
            if (e.Source is Visual origin && origin.GetSelfAndVisualAncestors().Any(v => ReferenceEquals(v, overviewSearchClear)))
                return;
            overviewSearchBox.Focus();
        };

        var manageBtn = new Button
        {
            Classes = { "frosted-pill-btn" },
            Content = new TextBlock
            {
                Text = "管理图库",
                FontSize = 12,
                LineHeight = 16,
                FontWeight = FontWeight.Medium,
                Foreground = FrostedOverviewChrome.InkEtchedPrimary,
                VerticalAlignment = VerticalAlignment.Center
            },
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(manageBtn, "首页管理图库");
        AutomationProperties.SetAutomationId(manageBtn, "gallery-overview-manage");
        manageBtn.Click += async (_, _) => await RunAsync(() => ManageGalleriesAsync());

        var createIcon = new PhosphorIcon("plus") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(createIcon, Brushes.White);
        var overviewCreateButton = new Button
        {
            Classes = { "frosted-primary-btn" },
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    createIcon,
                    new TextBlock
                    {
                        Text = "新建图库",
                        FontSize = 12,
                        LineHeight = 16,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = Brushes.White,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                }
            }
        };
        AutomationProperties.SetName(overviewCreateButton, "首页新建图库");
        AutomationProperties.SetAutomationId(overviewCreateButton, "gallery-overview-create");
        overviewCreateButton.Click += async (_, _) => await RunAsync(CreateGalleryAsync);

        var rightControls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { searchShell, manageBtn, overviewCreateButton }
        };

        var controlsBar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 12,
            Margin = new Thickness(0, 2, 0, 0),
            Children = { segmentedTrack, At(rightControls, 2) }
        };

        var heroSection = new StackPanel
        {
            Spacing = 8,
            Children = { eyebrow, titleRow, controlsBar }
        };

        // 3. Core Workflow Strip ("01 / WORKFLOW")
        workflowExternalCardHost = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        var templateStudioCard = BuildTemplateStudioWorkflowCard();
        workflowQuickImportCard = BuildQuickImportWorkflowCard();

        var workflowGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
            ColumnSpacing = 12,
            Children =
            {
                workflowExternalCardHost,
                At(templateStudioCard, 1),
                At(workflowQuickImportCard, 2)
            }
        };

        var workflowSection = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                FrostedOverviewChrome.CreateArchivalCode("01 / WORKFLOW", 10.5),
                workflowGrid
            }
        };

        // 4. Multi-External-Disk Section (shown automatically when 2+ disks are connected)
        // externalVolumesSection is initialized in InitializeHomeOverviewHost().

        // 5. Photo Galleries Section ("02 / PHOTO GALLERIES")
        overviewGalleryFilterHint = FrostedOverviewChrome.CreateEtchedText("", 11.5, FontWeight.Medium, FrostedOverviewChrome.InkEtchedMuted);
        overviewGalleryFilterHint.IsVisible = false;

        var galleriesHeaderLeft = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                FrostedOverviewChrome.CreateArchivalCode("02 / PHOTO GALLERIES", 10.5),
                FrostedOverviewChrome.CreateEtchedText("我的图库与集合", 12.5, FontWeight.SemiBold, FrostedOverviewChrome.InkEtchedSecondary),
                overviewGalleryFilterHint
            }
        };

        overviewSortSelect = new NativeSelect
        {
            Width = 112,
            Height = 28,
            MinHeight = 28,
            FontSize = 11.5,
            CornerRadius = new CornerRadius(999),
            Background = FrostedOverviewChrome.InputFill,
            BorderBrush = StudioTheme.Brush("#1A0F172A"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(11, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ItemsSource = new Option<OverviewSortMode>[]
            {
                new(OverviewSortMode.Recent, "最近使用"),
                new(OverviewSortMode.Name, "名称排序"),
                new(OverviewSortMode.Count, "项目数量")
            },
            SelectedIndex = 0
        };
        AutomationProperties.SetName(overviewSortSelect, "图库排序");
        AutomationProperties.SetAutomationId(overviewSortSelect, "gallery-overview-sort");
        overviewSortSelect.SelectionChanged += (_, _) =>
        {
            if (overviewSortSelect.SelectedItem is Option<OverviewSortMode> option && option.Value != overviewSortMode)
            {
                overviewSortMode = option.Value;
                BuildGalleryCards();
            }
        };

        var galleriesHeader = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 12,
            Children = { galleriesHeaderLeft, At(overviewSortSelect, 1) }
        };

        galleryCards.ItemSpacing = 12;
        galleryCards.LineSpacing = 10;

        overviewEmptyFilterMessage = FrostedOverviewChrome.CreateEtchedText("没有匹配的图库或集合", 13, FontWeight.Medium, FrostedOverviewChrome.InkEtchedSecondary);
        var resetFilterBtn = FrostedOverviewChrome.CreateCompactFrostedButton("重置筛选", "arrows-clockwise", () =>
        {
            overviewFilterMode = OverviewFilterMode.All;
            overviewSearchQuery = string.Empty;
            overviewSearchBox.Text = string.Empty;
            UpdateOverviewFilterButtons();
            BuildGalleryCards();
            return Task.CompletedTask;
        });
        overviewEmptyFilterState = FrostedOverviewChrome.CreateFrostedCard(
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { overviewEmptyFilterMessage, resetFilterBtn }
            },
            dashed: true,
            padding: new Thickness(20, 18));
        overviewEmptyFilterState.IsVisible = false;

        var galleriesSection = new StackPanel
        {
            Spacing = 8,
            ClipToBounds = false,
            Children = { galleriesHeader, galleryCards, overviewEmptyFilterState }
        };

        galleryOverview.Content = new StackPanel
        {
            Spacing = 18,
            Margin = new Thickness(30, 18, 30, 24),
            ClipToBounds = false,
            Children = { heroSection, workflowSection, externalVolumesSection, galleriesSection }
        };

        // 6. Pinned Frosted Bottom Status Bar (hairline border matching top titlebar)
        var footerLeft = FrostedOverviewChrome.CreateArchivalCode("NATIVE RAW ENGINE · 100% 本地离线运行", 10.5);
        overviewFooterRightText = FrostedOverviewChrome.CreateArchivalCode("0 个图库 · EXIF & ICC 色彩保留", 10.5);
        var footerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { footerLeft, At(overviewFooterRightText, 1) }
        };
        var footerBar = new Border
        {
            Height = 30,
            Background = FrostedOverviewChrome.FooterBackground,
            BorderBrush = FrostedOverviewChrome.HairlineBorder,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(30, 0),
            Child = footerGrid
        };
        AutomationProperties.SetAutomationId(footerBar, "gallery-overview-footer");

        galleryOverviewHost.Children.Clear();
        galleryOverviewHost.Children.Add(galleryOverview);
        Grid.SetRow(footerBar, 1);
        galleryOverviewHost.Children.Add(footerBar);

        UpdateOverviewExternalWorkflowCard();
        UpdateOverviewFooterSummary();
    }

    private void AddOverviewFilterSegment(StackPanel parent, OverviewFilterMode mode, string label, string automationId)
    {
        var button = new Button
        {
            Classes = { "frosted-segment" },
            Content = label
        };
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetAutomationId(button, automationId);
        button.Click += (_, _) =>
        {
            if (overviewFilterMode == mode) return;
            overviewFilterMode = mode;
            UpdateOverviewFilterButtons();
            BuildGalleryCards();
        };
        overviewFilterButtons[mode] = button;
        parent.Children.Add(button);
    }

    private void UpdateOverviewFilterButtons()
    {
        foreach (var (mode, button) in overviewFilterButtons)
            button.Classes.Set("active", mode == overviewFilterMode);
    }

    private Border BuildTemplateStudioWorkflowCard()
    {
        var topRow = new Grid
        {
            Height = 24,
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
            Children =
            {
                FrostedOverviewChrome.CreateArchivalCode("02 / TEMPLATE STUDIO", 10),
                At(FrostedOverviewChrome.CreateTemplateStudioPreview(), 1)
            }
        };

        var title = FrostedOverviewChrome.CreateEtchedText("水印与拼图工坊", 14, FontWeight.SemiBold);
        var subtitle = FrostedOverviewChrome.CreateEtchedText("V2 弹性相框 · 自动读取 EXIF", 11.5, FontWeight.Normal, FrostedOverviewChrome.InkEtchedMuted);
        subtitle.TextTrimming = TextTrimming.CharacterEllipsis;

        var myTemplatesBtn = FrostedOverviewChrome.CreateCompactFrostedButton("我的模板", null, () =>
        {
            ShowLibrary(true);
            return Task.CompletedTask;
        }, "我的模板");
        var marketBtn = FrostedOverviewChrome.CreateCompactFrostedButton("模板市场", null, ShowMarketAsync, "模板市场");

        var actionsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { myTemplatesBtn, marketBtn }
        };

        var bottomGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { title, subtitle } },
                At(actionsRow, 1)
            }
        };

        var card = FrostedOverviewChrome.CreateFrostedCard(new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            RowSpacing = 6,
            Children = { topRow, AtRow(bottomGrid, 1) }
        });
        AutomationProperties.SetAutomationId(card, "overview-workflow-templates");
        return card;
    }

    private Border BuildQuickImportWorkflowCard()
    {
        var dropIcon = new PhosphorIcon("tray-arrow-down") { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(dropIcon, FrostedOverviewChrome.InkEtchedMuted);

        var topRow = new Grid
        {
            Height = 24,
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
            Children =
            {
                FrostedOverviewChrome.CreateArchivalCode("03 / QUICK IMPORT", 10),
                At(dropIcon, 1)
            }
        };

        var title = FrostedOverviewChrome.CreateEtchedText("拖拽照片或文件夹导入", 14, FontWeight.SemiBold);
        var subtitle = FrostedOverviewChrome.CreateEtchedText("支持原生 RAW 解码 · 图标库与品牌 Logo", 11.5, FontWeight.Normal, FrostedOverviewChrome.InkEtchedMuted);
        subtitle.TextTrimming = TextTrimming.CharacterEllipsis;

        var importBtn = FrostedOverviewChrome.CreateCompactFrostedButton("导入图片", null, ImportAsync, "快捷导入图片");
        var resourcesBtn = FrostedOverviewChrome.CreateCompactFrostedButton("图标库", null, ShowResourcesAsync, "图标库");

        var actionsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { importBtn, resourcesBtn }
        };

        var bottomGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { title, subtitle } },
                At(actionsRow, 1)
            }
        };

        var card = FrostedOverviewChrome.CreateFrostedCard(new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            RowSpacing = 6,
            Children = { topRow, AtRow(bottomGrid, 1) }
        }, dashed: true);
        AutomationProperties.SetAutomationId(card, "overview-workflow-import");

        DragDrop.SetAllowDrop(card, true);
        card.AddHandler(DragDrop.DragEnterEvent, OnQuickImportDragOver);
        card.AddHandler(DragDrop.DragOverEvent, OnQuickImportDragOver);
        card.AddHandler(DragDrop.DragLeaveEvent, OnQuickImportDragLeave);
        card.AddHandler(DragDrop.DropEvent, OnQuickImportDrop);
        return card;
    }

    private void OnQuickImportDragOver(object? sender, DragEventArgs e)
    {
        if (workflowQuickImportCard is null) return;
        UpdatePhotoDropEffect(sender, e);
        var active = e.DragEffects != DragDropEffects.None;
        workflowQuickImportCard.Background = active ? FrostedOverviewChrome.CardDropActiveFill : FrostedOverviewChrome.CardFill;
        workflowQuickImportCard.BorderBrush = active ? FrostedOverviewChrome.CardDropActiveBorder : FrostedOverviewChrome.CardBorder;
    }

    private void OnQuickImportDragLeave(object? sender, DragEventArgs e)
    {
        if (workflowQuickImportCard is null) return;
        workflowQuickImportCard.Background = FrostedOverviewChrome.CardFill;
        workflowQuickImportCard.BorderBrush = FrostedOverviewChrome.CardBorder;
    }

    private void OnQuickImportDrop(object? sender, DragEventArgs e)
    {
        if (workflowQuickImportCard is not null)
        {
            workflowQuickImportCard.Background = FrostedOverviewChrome.CardFill;
            workflowQuickImportCard.BorderBrush = FrostedOverviewChrome.CardBorder;
        }
        OnPhotoDrop(sender, e);
    }

    private void UpdateOverviewExternalWorkflowCard()
    {
        if (workflowExternalCardHost is null) return;

        if (volumes.Length == 0)
        {
            var statusPill = FrostedOverviewChrome.CreateFrostedPill("待连接", Color.Parse("#64748B"), Color.FromArgb(20, 100, 116, 139), 10);
            var driveIcon = new PhosphorIcon("hard-drive") { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };
            TextElement.SetForeground(driveIcon, FrostedOverviewChrome.InkEtchedMuted);

            var topLeft = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { FrostedOverviewChrome.CreateArchivalCode("01 / CARD CULLING", 10), statusPill }
            };
            var topRow = new Grid { Height = 24, ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { topLeft, At(driveIcon, 1) } };

            var title = FrostedOverviewChrome.CreateEtchedText("读卡选片 · 外置存储", 14, FontWeight.SemiBold);
            var subtitle = FrostedOverviewChrome.CreateEtchedText("插入 SD 卡或外置硬盘，只读零拷贝选片", 11.5, FontWeight.Normal, FrostedOverviewChrome.InkEtchedMuted);
            subtitle.TextTrimming = TextTrimming.CharacterEllipsis;

            var refreshBtn = FrostedOverviewChrome.CreateCompactFrostedButton("重新检测", "arrows-clockwise", () => RefreshVolumesAsync(true), "重新检测外置存储");
            refreshBtn.VerticalAlignment = VerticalAlignment.Center;

            var bottomGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { title, subtitle } },
                    At(refreshBtn, 1)
                }
            };

            workflowExternalCardHost.Child = FrostedOverviewChrome.CreateFrostedCard(new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*"),
                RowSpacing = 6,
                Children = { topRow, AtRow(bottomGrid, 1) }
            });
            return;
        }

        if (volumes.Length == 1)
        {
            var volume = volumes[0];
            var statusPill = FrostedOverviewChrome.CreateFrostedPill("已连接", Color.Parse("#15803D"), Color.FromArgb(28, 22, 163, 74), 10);
            var driveIcon = new PhosphorIcon("hard-drive") { Width = 15.5, Height = 15.5, VerticalAlignment = VerticalAlignment.Center };
            TextElement.SetForeground(driveIcon, StudioTheme.Brush("#15803D"));

            var topLeft = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { FrostedOverviewChrome.CreateArchivalCode("01 / CARD CULLING", 10), statusPill }
            };
            var topRow = new Grid { Height = 24, ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { topLeft, At(driveIcon, 1) } };

            var title = FrostedOverviewChrome.CreateEtchedText(volume.Name, 14, FontWeight.SemiBold);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var subtitle = FrostedOverviewChrome.CreateEtchedText($"只读零拷贝选片 · {volume.Root}", 11.5, FontWeight.Normal, FrostedOverviewChrome.InkEtchedMuted);
            subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(subtitle, volume.Root);

            var openDrive = FrostedOverviewChrome.CreateCompactFrostedButton("立即选片", null,
                () => RunAsync(() => CreateExternalGalleryAsync(volume, volume.Root)), volume.Name, primary: true);
            ToolTip.SetTip(openDrive, $"打开「{volume.Name}」整盘浏览选片");

            var pickFolder = FrostedOverviewChrome.CreateCompactFrostedButton("选文件夹", null, async () =>
            {
                await RunAsync(async () =>
                {
                    var folders = await PickExternalFoldersAsync(volume.Root, "选择盘内文件夹");
                    if (folders.Length > 0)
                        await CreateExternalGalleryAsync(volume, folders);
                });
            }, $"选择「{volume.Name}」中的文件夹");
            ToolTip.SetTip(pickFolder, $"选择「{volume.Name}」中的文件夹");

            var actionsRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { pickFolder, openDrive }
            };

            var bottomGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { title, subtitle } },
                    At(actionsRow, 1)
                }
            };

            workflowExternalCardHost.Child = FrostedOverviewChrome.CreateFrostedCard(new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*"),
                RowSpacing = 6,
                Children = { topRow, AtRow(bottomGrid, 1) }
            });
            return;
        }

        // Multiple external disks (2+): Card 1 becomes a compact multi-disk hub while the adaptive deck below lists every disk cleanly.
        {
            var statusPill = FrostedOverviewChrome.CreateFrostedPill($"{volumes.Length} 台已连接", Color.Parse("#15803D"), Color.FromArgb(28, 22, 163, 74), 10);
            var driveIcon = new PhosphorIcon("hard-drive") { Width = 15.5, Height = 15.5, VerticalAlignment = VerticalAlignment.Center };
            TextElement.SetForeground(driveIcon, StudioTheme.Brush("#15803D"));

            var topLeft = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { FrostedOverviewChrome.CreateArchivalCode("01 / CARD CULLING", 10), statusPill }
            };
            var topRow = new Grid { Height = 24, ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { topLeft, At(driveIcon, 1) } };

            var title = FrostedOverviewChrome.CreateEtchedText("多台外置存储已就绪", 14, FontWeight.SemiBold);
            var summaryNames = string.Join(" · ", volumes.Select(v => v.Name));
            var subtitle = FrostedOverviewChrome.CreateEtchedText(summaryNames, 11.5, FontWeight.Normal, FrostedOverviewChrome.InkEtchedMuted);
            subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
            ToolTip.SetTip(subtitle, summaryNames);

            var refreshBtn = FrostedOverviewChrome.CreateCompactFrostedButton("检测", "arrows-clockwise", () => RefreshVolumesAsync(true), "重新检测外置存储");
            var toggleLabel = externalDeckExpanded ? "收起列表" : "展开列表";
            var toggleBtn = FrostedOverviewChrome.CreateCompactFrostedButton(toggleLabel, externalDeckExpanded ? "caret-up" : "caret-down", () =>
            {
                externalDeckExpanded = !externalDeckExpanded;
                externalVolumesSection.IsVisible = volumes.Length >= 2 && externalDeckExpanded;
                UpdateOverviewExternalWorkflowCard();
                return Task.CompletedTask;
            }, "切换外置存储列表");

            var actionsRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { refreshBtn, toggleBtn }
            };

            var bottomGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { title, subtitle } },
                    At(actionsRow, 1)
                }
            };

            workflowExternalCardHost.Child = FrostedOverviewChrome.CreateFrostedCard(new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*"),
                RowSpacing = 6,
                Children = { topRow, AtRow(bottomGrid, 1) }
            });
        }
    }

    private void UpdateOverviewFooterSummary()
    {
        if (overviewFooterRightText is null) return;
        var total = galleries.Length + 1 + HomeTagLibrary().Length;
        overviewFooterRightText.Text = volumes.Length > 0
            ? $"{total} 个图库集合 · {volumes.Length} 台外置存储 · EXIF & ICC 色彩保留"
            : $"{total} 个图库集合 · EXIF & ICC 色彩保留";
    }

    private Button CreateGhostCreateFolderTile()
    {
        var ghost = new FrostedGhostFolderControl
        {
            FolderSize = OverviewFolderSize,
            Title = "新建图库",
            Subtitle = "添加文件夹或外置卷",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var button = new Button
        {
            Content = ghost,
            Width = OverviewFolderCardWidth,
            Classes = { "frosted-ghost-folder" }
        };
        AutomationProperties.SetName(button, "新增图库");
        AutomationProperties.SetAutomationId(button, "gallery-overview-create-tile");
        button.Click += async (_, _) => await RunAsync(CreateGalleryAsync);
        return button;
    }

    private static T AtRow<T>(T control, int row) where T : Control
    {
        Grid.SetRow(control, row);
        return control;
    }

    private static bool MatchesOverviewSearch(string query, params string?[] fields)
    {
        if (string.IsNullOrEmpty(query)) return true;
        foreach (var field in fields)
            if (!string.IsNullOrWhiteSpace(field) && field.Contains(query, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
