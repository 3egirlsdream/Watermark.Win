using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Galleries;

internal sealed class ExternalSaveDialog : DesktopModalDialog<SaveResult>
{
    private static readonly IBrush RoseActive = ImmutableBrush("#D1344B");
    private static readonly IBrush RoseSoft = ImmutableBrush("#18D1344B");
    private static readonly IBrush RoseBorder = ImmutableBrush("#ECC0C7");
    private static readonly IBrush AcceptBorder = ImmutableBrush("#A8D8BA");
    private static readonly IBrush RejectBorder = ImmutableBrush("#E7B4BC");
    private static readonly IBrush StarActive = ImmutableBrush("#C77600");
    private static readonly IBrush StarIconColor = ImmutableBrush("#E09100");
    private static readonly IBrush StarSoft = ImmutableBrush("#1AE09100");
    private static readonly IBrush StarBorder = ImmutableBrush("#E5C075");
    private static readonly IBrush ModeTrackSurface = ImmutableBrush("#D7E5FB");
    private static readonly IBrush ModeSegmentHover = ImmutableBrush("#142463D4");

    private static IBrush ImmutableBrush(string hex) => new ImmutableSolidColorBrush(global::Avalonia.Media.Color.Parse(hex));

    private readonly ControlTheme chipToggleTheme = CreateButtonTheme(typeof(ToggleButton));
    private readonly ControlTheme chipActionTheme = CreateButtonTheme(typeof(Button));

    private readonly Button save;
    private readonly Button dismiss;
    private readonly Border validationBanner;
    private readonly TextBlock validation = new()
    {
        TextWrapping = TextWrapping.Wrap,
        FontSize = 12,
        Foreground = StudioTheme.Danger,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBox galleryName = new() { Watermark = "输入新图库名称…" };
    private readonly CheckBox create = new()
    {
        Content = "同时为保存的照片新建本地图库",
        FontSize = 13,
        FontWeight = FontWeight.Medium,
        Foreground = StudioTheme.InkPrimary
    };
    private readonly CullPhoto[] photos;
    private readonly Func<string, string> validate;
    private SaveScopeFilter currentFilter;
    private CullPhoto[] selectedPhotos = [];

    private sealed class CopyLifetime
    {
        public CancellationTokenSource Cancellation { get; } = new();
        public Task Pending { get; set; } = Task.CompletedTask;
        public async Task DisposeAsync()
        {
            try { await Pending; } finally { Cancellation.Dispose(); }
        }
    }

    private readonly CopyLifetime lifetime;
    public override void RequestClose()
    {
        if (running) lifetime.Cancellation.Cancel();
        else base.RequestClose();
    }

    private string destination;
    private bool online = true;
    private bool running;
    internal SaveSettings? Settings { get; private set; }
    internal SaveScopeFilter CurrentFilter => currentFilter;

    internal ExternalSaveDialog(Window owner, Control background, CullPhoto[] photos, string? previous,
        Func<string?, Task<string?>> pick, Func<string, string> validate,
        Func<CullPhoto[], SaveSettings, IProgress<SaveProgress>, CancellationToken, Task<SaveResult>> copy)
        : this(owner, background, photos, previous, pick, validate, copy,
            new Grid { RowDefinitions = new("*,Auto") }, new()) { }

    private ExternalSaveDialog(Window owner, Control background, CullPhoto[] photos, string? previous,
        Func<string?, Task<string?>> pick, Func<string, string> validate,
        Func<CullPhoto[], SaveSettings, IProgress<SaveProgress>, CancellationToken, Task<SaveResult>> copy,
        Grid shell, CopyLifetime lifetime)
        : base(owner, background, shell, 580, "external-save", "保存到电脑", false, lifetime.Cancellation.Cancel, lifetime.DisposeAsync)
    {
        this.lifetime = lifetime;
        this.photos = photos;
        var cancel = lifetime.Cancellation;
        this.validate = validate;
        destination = previous ?? "";

        currentFilter = SaveScopeFilter.DefaultFor(photos);
        var allPhotos = currentFilter.AllPhotos;
        var includeChecked = currentFilter.Checked;
        var includeFavorite = currentFilter.Favorite;
        var selectedPicks = new HashSet<PhotoPick>(currentFilter.Picks);
        var selectedRatings = new HashSet<int>(currentFilter.Ratings);
        var selectedColors = new HashSet<WMPhotoColorLabel>(currentFilter.Colors);
        var selectedTags = new HashSet<string>(currentFilter.Tags, StringComparer.OrdinalIgnoreCase);
        var matchMode = currentFilter.MatchMode;

        // 1. Summary & multi-select scope card
        var countText = new TextBlock
        {
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.Accent,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var sizeText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = StudioTheme.InkMuted,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var metricPill = new Border
        {
            Background = StudioTheme.CardSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusMd,
            Padding = new Thickness(12, 6),
            MinWidth = 104,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Spacing = 1, Children = { countText, sizeText } }
        };

        var scopeCaption = new TextBlock
        {
            Text = "导出范围",
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.Accent,
            VerticalAlignment = VerticalAlignment.Center
        };

        var anyModeButton = CreateModeToggle("满足任一", "匹配方式：满足任一", "满足任一已选条件即导出（合并去重）");
        var allModeButton = CreateModeToggle("同时满足", "匹配方式：同时满足", "同时满足每个已选分类的条件才导出（同分类内多选满足任一）");
        var modeGrid = new Grid { ColumnDefinitions = new("Auto,Auto"), ColumnSpacing = 2 };
        modeGrid.Children.Add(anyModeButton);
        Grid.SetColumn(allModeButton, 1);
        modeGrid.Children.Add(allModeButton);
        var modeTrack = new Border
        {
            Background = ModeTrackSurface,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = modeGrid
        };

        var clearScope = new Button
        {
            Classes = { "save-link" },
            Theme = chipActionTheme,
            Content = "清空",
            FontSize = 11,
            Padding = new Thickness(5, 1),
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(clearScope, "清空导出范围");

        var scopeTitleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { scopeCaption, modeTrack, clearScope }
        };
        var scopeSummary = new TextBlock
        {
            FontSize = 11.5,
            Foreground = StudioTheme.InkSecondary,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var scopeHeaderLeft = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { scopeTitleRow, scopeSummary }
        };
        var summaryGrid = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12 };
        summaryGrid.Children.Add(scopeHeaderLeft);
        Grid.SetColumn(metricPill, 1);
        summaryGrid.Children.Add(metricPill);
        var summaryHeader = new Border
        {
            Background = StudioTheme.AccentSoft,
            BorderBrush = StudioTheme.AccentBorder,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(14, 10),
            Child = summaryGrid
        };

        // Precompute per-condition counts for quick visual scanning
        var checkedCount = photos.Count(p => p.Checked);
        var favoriteCount = photos.Count(p => p.Notes.Favorite);
        var pickCounts = PhotoPickOptions.Choices.ToDictionary(c => c.Value, c => photos.Count(p => p.Notes.Pick == c.Value));
        var ratingCounts = Enumerable.Range(0, 6).ToDictionary(r => r, r => photos.Count(p => p.Notes.Rating == r));
        var colorCounts = PhotoColorLabelOptions.Choices.Select(c => c.Value)
            .Append(WMPhotoColorLabel.None)
            .ToDictionary(c => c, c => photos.Count(p => p.Notes.ColorLabel == c));
        var availableTags = photos.SelectMany(p => p.Notes.Tags)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        // Row 1: Quick status (勾选 / 收藏 / 全部)
        var checkedChip = CreateChip("导出范围：当前勾选", "当前勾选", checkedCount,
            new PhosphorIcon("check") { Width = 11.5, Height = 11.5, VerticalAlignment = VerticalAlignment.Center });
        var favoriteChip = CreateChip("导出范围：已收藏", "已收藏", favoriteCount,
            new PhosphorIcon("heart") { Width = 11.5, Height = 11.5, VerticalAlignment = VerticalAlignment.Center }, "tone-rose");
        var allChip = CreateChip("导出范围：全部照片", "全部照片", photos.Length,
            new PhosphorIcon("images") { Width = 11.5, Height = 11.5, VerticalAlignment = VerticalAlignment.Center });
        var statusWrap = ChipWrap(checkedChip, favoriteChip, allChip);

        // Row 2: Pick / Mark
        var pickChips = new List<(ToggleButton Button, PhotoPick Value, int Count)>();
        var ratingChips = new List<(ToggleButton Button, int Rating, int Count)>();
        var colorChips = new List<(ToggleButton Button, WMPhotoColorLabel Color, int Count)>();
        var tagChips = new List<(ToggleButton Button, string Tag, int Count)>();
        var pickWrap = ChipWrap();
        foreach (var (value, label) in PhotoPickOptions.Choices)
        {
            var pickValue = value;
            var count = pickCounts[pickValue];
            var tone = pickValue switch
            {
                PhotoPick.Accepted => "tone-accept",
                PhotoPick.Rejected => "tone-reject",
                _ => null
            };
            var chip = CreateChip($"导出范围：标记：{label}", label, count, PhotoPickOptions.Icon(pickValue, 11.5), tone);
            chip.Click += (_, _) =>
            {
                allPhotos = false;
                if (!selectedPicks.Add(pickValue)) selectedPicks.Remove(pickValue);
                SyncScope();
            };
            pickChips.Add((chip, pickValue, count));
            pickWrap.Children.Add(chip);
        }

        // Row 3: Ratings (5★..1★ + 未评分)
        var ratingWrap = ChipWrap();
        foreach (var rating in new[] { 5, 4, 3, 2, 1, 0 })
        {
            var r = rating;
            var count = ratingCounts[r];
            var label = r == 0 ? "未评分" : $"{r} 星";
            Control? icon = r > 0 ? CreateStarIcon() : null;
            var chip = CreateChip($"导出范围：星级：{label}", label, count, icon, r > 0 ? "tone-star" : null);
            chip.Click += (_, _) =>
            {
                allPhotos = false;
                if (!selectedRatings.Add(r)) selectedRatings.Remove(r);
                SyncScope();
            };
            ratingChips.Add((chip, r, count));
            ratingWrap.Children.Add(chip);
        }

        // Row 4: Color labels (Red/Yellow/Green/Blue/Purple + 无颜色)
        var colorWrap = ChipWrap();
        foreach (var (value, label, _, _) in PhotoColorLabelOptions.Choices)
        {
            var colorValue = value;
            var count = colorCounts[colorValue];
            var dot = new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = PhotoColorLabelOptions.Brush(colorValue),
                VerticalAlignment = VerticalAlignment.Center
            };
            var chip = CreateChip($"导出范围：颜色：{label}", label, count, dot, "tone-color");
            chip.Click += (_, _) =>
            {
                allPhotos = false;
                if (!selectedColors.Add(colorValue)) selectedColors.Remove(colorValue);
                SyncScope();
            };
            colorChips.Add((chip, colorValue, count));
            colorWrap.Children.Add(chip);
        }
        {
            var noneCount = colorCounts[WMPhotoColorLabel.None];
            var noneChip = CreateChip("导出范围：颜色：无颜色", "无颜色", noneCount, null);
            noneChip.Click += (_, _) =>
            {
                allPhotos = false;
                if (!selectedColors.Add(WMPhotoColorLabel.None)) selectedColors.Remove(WMPhotoColorLabel.None);
                SyncScope();
            };
            colorChips.Add((noneChip, WMPhotoColorLabel.None, noneCount));
            colorWrap.Children.Add(noneChip);
        }

        // Optional Row 5: Tags (only displayed when external gallery photos contain tags)
        Control? tagRow = null;
        if (availableTags.Length > 0)
        {
            var tagWrap = ChipWrap();
            foreach (var tag in availableTags)
            {
                var t = tag;
                var count = photos.Count(p => p.Notes.HasTag(t));
                var chip = CreateChip($"导出范围：标签：{t}", t, count,
                    new PhosphorIcon("tag") { Width = 10.5, Height = 10.5, VerticalAlignment = VerticalAlignment.Center });
                chip.Click += (_, _) =>
                {
                    allPhotos = false;
                    if (!selectedTags.Add(t)) selectedTags.Remove(t);
                    SyncScope();
                };
                tagChips.Add((chip, t, count));
                tagWrap.Children.Add(chip);
            }
            var tagHost = new ScrollViewer
            {
                MaxHeight = 58,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = tagWrap
            };
            tagRow = ScopeRow("标签", tagHost, divider: false);
        }

        var filterRowsStack = new StackPanel
        {
            Background = StudioTheme.DialogGroupSurface,
            Children =
            {
                ScopeRow("状态", statusWrap, divider: true),
                ScopeRow("标记", pickWrap, divider: true),
                ScopeRow("星级", ratingWrap, divider: true),
                ScopeRow("颜色", colorWrap, divider: tagRow is not null)
            }
        };
        if (tagRow is not null) filterRowsStack.Children.Add(tagRow);

        var scopeCardStack = new StackPanel { Children = { summaryHeader, filterRowsStack } };
        AttachScopeStyles(scopeCardStack);
        var summaryCard = new Border
        {
            Background = StudioTheme.CardSurface,
            BorderBrush = StudioTheme.AccentBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusLg,
            ClipToBounds = true,
            Child = scopeCardStack
        };

        // Wire quick status & match mode events
        checkedChip.Click += (_, _) => { allPhotos = false; includeChecked = !includeChecked; SyncScope(); };
        favoriteChip.Click += (_, _) => { allPhotos = false; includeFavorite = !includeFavorite; SyncScope(); };
        allChip.Click += (_, _) =>
        {
            if (allPhotos)
            {
                allPhotos = false;
            }
            else
            {
                allPhotos = true;
                includeChecked = false;
                includeFavorite = false;
                selectedPicks.Clear();
                selectedRatings.Clear();
                selectedColors.Clear();
                selectedTags.Clear();
            }
            SyncScope();
        };
        anyModeButton.Click += (_, _) => { matchMode = SaveScopeMatchMode.Any; SyncScope(); };
        allModeButton.Click += (_, _) => { matchMode = SaveScopeMatchMode.All; SyncScope(); };
        clearScope.Click += (_, _) =>
        {
            allPhotos = false;
            includeChecked = false;
            includeFavorite = false;
            selectedPicks.Clear();
            selectedRatings.Clear();
            selectedColors.Clear();
            selectedTags.Clear();
            SyncScope();
        };

        // 2. Destination & Rules grouped settings card
        var folderIcon = new PhosphorIcon("folder-open") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(folderIcon, StudioTheme.InkMuted);
        var pathText = new TextBlock
        {
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var pathContent = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 7 };
        pathContent.Children.Add(folderIcon);
        Grid.SetColumn(pathText, 1);
        pathContent.Children.Add(pathText);
        var pathBox = new Border
        {
            Background = StudioTheme.CardSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusMd,
            Height = 30,
            Padding = new Thickness(9, 0),
            Child = pathContent
        };
        var choose = new Button
        {
            Content = "选择目录…",
            Classes = { "secondary", "compact" },
            Height = 30,
            MinHeight = 30,
            MinWidth = 84,
            Padding = new Thickness(10, 0),
            CornerRadius = StudioTheme.RadiusMd
        };
        AutomationProperties.SetName(choose, "选择电脑目录");
        var destinationRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        destinationRow.Children.Add(pathBox);
        Grid.SetColumn(choose, 1);
        destinationRow.Children.Add(choose);

        var layout = Select("目录组织方式", ["平铺存入目标目录", "按拍摄日期建子目录（YYYY-MM-DD）", "保留外置盘原目录结构"]);
        var conflict = Select("重名冲突策略", ["智能去重（同名同大小跳过，不同则自动重命名）", "跳过已存在文件", "全部自动重命名（_1、_2…）", "覆盖已存在文件"]);

        var rulesGroup = FKDialogChrome.CreateGroup(
            FKDialogChrome.CreateRow("目标目录", destinationRow, divider: true, labelWidth: 82, compact: false),
            FKDialogChrome.CreateRow("目录结构", layout, divider: true, labelWidth: 82, compact: false),
            FKDialogChrome.CreateRow("重名处理", conflict, divider: false, labelWidth: 82, compact: false));

        var shield = new PhosphorIcon("shield-check") { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(shield, StudioTheme.Success);
        var safetyNote = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(4, 0, 0, 0),
            Children =
            {
                shield,
                new TextBlock
                {
                    Text = "仅拷贝至本地目录，绝不修改或删除外置存储原文件",
                    FontSize = 11.5,
                    Foreground = StudioTheme.InkMuted,
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        };

        // 3. Local gallery sync group
        galleryName.Text = DefaultName();
        AutomationProperties.SetName(galleryName, "新图库名称");
        var syncToggleStack = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                create,
                new TextBlock
                {
                    Text = "精确入库本次保存的照片，并自动迁移星级、收藏、标签与备注",
                    Classes = { "settings-description" },
                    Margin = new Thickness(24, 0, 0, 0)
                }
            }
        };
        var syncToggleRow = new Border { Classes = { "settings-row" }, Child = syncToggleStack };
        var galleryNameRow = FKDialogChrome.CreateRow("新图库名称", galleryName, divider: false, labelWidth: 82, compact: false);
        galleryNameRow.BorderBrush = StudioTheme.DialogDivider;
        galleryNameRow.BorderThickness = new Thickness(0, 1, 0, 0);
        galleryNameRow.IsVisible = false;
        var syncGroup = FKDialogChrome.CreateGroup(syncToggleRow, galleryNameRow);

        var options = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                summaryCard,
                Section("保存位置与规则", rulesGroup, safetyNote),
                Section("图库同步", syncGroup)
            }
        };

        // 4. Validation banner (only visible when an issue exists)
        var alertIcon = new PhosphorIcon("warning-circle") { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(alertIcon, StudioTheme.Danger);
        var validationGrid = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8 };
        validationGrid.Children.Add(alertIcon);
        Grid.SetColumn(validation, 1);
        validationGrid.Children.Add(validation);
        validationBanner = new Border
        {
            Background = StudioTheme.DangerSoft,
            CornerRadius = StudioTheme.RadiusMd,
            Padding = new Thickness(12, 8),
            IsVisible = false,
            Child = validationGrid
        };

        // 5. Progress card (only visible while copying)
        var statusFile = new TextBlock
        {
            FontSize = 12.5,
            FontWeight = FontWeight.Medium,
            Foreground = StudioTheme.InkPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var statusCount = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.Accent,
            VerticalAlignment = VerticalAlignment.Center
        };
        var progressHeader = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        progressHeader.Children.Add(statusFile);
        Grid.SetColumn(statusCount, 1);
        progressHeader.Children.Add(statusCount);
        var progress = new ProgressBar
        {
            Minimum = 0,
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Foreground = StudioTheme.Accent,
            Background = StudioTheme.HoverSurface
        };
        var progressCard = new Border
        {
            Background = StudioTheme.CardSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusLg,
            Padding = new Thickness(14, 11),
            IsVisible = false,
            Child = new StackPanel { Spacing = 8, Children = { progressHeader, progress } }
        };

        var body = new StackPanel
        {
            Spacing = 12,
            Margin = new Thickness(18, 16),
            Children = { options, validationBanner, progressCard }
        };
        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = body
        };
        shell.Children.Add(scroll);

        // 6. Pinned footer (titlebar close button handles dismissal when idle; show stop button only while copying)
        var footerHint = new TextBlock
        {
            FontSize = 11.5,
            Foreground = StudioTheme.InkMuted,
            VerticalAlignment = VerticalAlignment.Center,
            Text = "安全原子写入，拷贝中可随时停止"
        };
        dismiss = FKDialogChrome.CreateActionButton("停止保存", "secondary", () => { if (running) cancel.Cancel(); else RequestClose(); });
        dismiss.IsVisible = false;
        save = FKDialogChrome.CreateActionButton("保存", "primary", () => lifetime.Pending = StartAsync(), isDefault: true, automationName: "保存");
        var footer = FKDialogChrome.CreateFooter(footerHint, dismiss, save);
        Grid.SetRow(footer, 1);
        shell.Children.Add(footer);

        create.IsCheckedChanged += (_, _) =>
        {
            galleryNameRow.IsVisible = create.IsChecked == true;
            Validate();
        };
        galleryName.TextChanged += (_, _) => Validate();
        choose.Click += async (_, _) =>
        {
            if (await pick(destination.Length == 0 ? null : destination) is not { } selected) return;
            var autoName = string.IsNullOrWhiteSpace(galleryName.Text) || galleryName.Text == DefaultName();
            destination = selected;
            UpdatePath();
            if (autoName) galleryName.Text = DefaultName();
            Validate();
        };

        UpdatePath();
        SyncScope();

        string DefaultName() => Path.GetFileName(Path.TrimEndingDirectorySeparator(destination));

        void UpdatePath()
        {
            var empty = string.IsNullOrWhiteSpace(destination);
            pathText.Text = empty ? "尚未选择电脑目录…" : destination;
            pathText.Foreground = empty ? StudioTheme.InkSubtle : StudioTheme.InkPrimary;
            ToolTip.SetTip(pathBox, empty ? null : destination);
        }

        void SyncScope()
        {
            currentFilter = new SaveScopeFilter
            {
                AllPhotos = allPhotos,
                Checked = includeChecked,
                Favorite = includeFavorite,
                Picks = selectedPicks.ToArray(),
                Ratings = selectedRatings.ToArray(),
                Colors = selectedColors.ToArray(),
                Tags = selectedTags.ToArray(),
                MatchMode = matchMode
            };
            selectedPhotos = currentFilter.Filter(photos);

            SyncChip(checkedChip, includeChecked, checkedCount);
            SyncChip(favoriteChip, includeFavorite, favoriteCount);
            SyncChip(allChip, allPhotos, photos.Length);

            foreach (var (button, value, count) in pickChips)
                SyncChip(button, selectedPicks.Contains(value), count);

            foreach (var (button, rating, count) in ratingChips)
                SyncChip(button, selectedRatings.Contains(rating), count);

            foreach (var (button, color, count) in colorChips)
            {
                var on = selectedColors.Contains(color);
                SyncChip(button, on, count);
                if (color != WMPhotoColorLabel.None)
                {
                    if (on)
                    {
                        button.Background = PhotoColorLabelOptions.SoftBrush(color);
                        button.BorderBrush = PhotoColorLabelOptions.Brush(color);
                    }
                    else
                    {
                        button.ClearValue(TemplatedControl.BackgroundProperty);
                        button.ClearValue(TemplatedControl.BorderBrushProperty);
                    }
                }
            }

            foreach (var (button, tag, count) in tagChips)
                SyncChip(button, selectedTags.Contains(tag), count);

            var anyActive = matchMode == SaveScopeMatchMode.Any;
            anyModeButton.IsChecked = anyActive;
            anyModeButton.Classes.Set("active", anyActive);
            allModeButton.IsChecked = !anyActive;
            allModeButton.Classes.Set("active", !anyActive);
            modeTrack.IsEnabled = !allPhotos;
            modeTrack.Opacity = allPhotos ? 0.45 : 1.0;

            clearScope.IsVisible = !currentFilter.IsEmpty;

            var description = currentFilter.Describe(photos.Length);
            scopeSummary.Text = description;
            scopeSummary.Foreground = currentFilter.IsEmpty ? StudioTheme.InkSubtle : StudioTheme.InkSecondary;
            ToolTip.SetTip(scopeSummary, description);

            countText.Text = $"{selectedPhotos.Length} 张";
            countText.Foreground = selectedPhotos.Length > 0 ? StudioTheme.Accent : StudioTheme.InkSubtle;
            sizeText.Text = $"约 {new PhotoFileFacts(Bytes: selectedPhotos.Sum(p => p.File.Length)).SizeText}";
            Validate();
        }

        async Task StartAsync()
        {
            if (running || !Validate()) return;
            var batch = selectedPhotos;
            Settings = new(destination, (SaveLayout)layout.SelectedIndex, (SaveConflict)conflict.SelectedIndex,
                create.IsChecked == true ? galleryName.Text!.Trim() : null);
            running = true;
            options.IsEnabled = save!.IsEnabled = false;
            dismiss!.IsVisible = true;
            footerHint.Text = "正在写入本地目录…";
            SetDialogCanClose(false);
            validationBanner.IsVisible = false;
            progressCard.IsVisible = true;
            statusFile.Text = "正在准备拷贝…";
            statusCount.Text = $"0 / {batch.Length}";
            progress.Maximum = Math.Max(1, batch.Length);
            progress.Value = 0;
            try
            {
                var result = await copy(batch, Settings, new Progress<SaveProgress>(p =>
                {
                    statusFile.Text = string.IsNullOrWhiteSpace(p.Filename) ? "正在完成…" : p.Filename;
                    statusCount.Text = $"{p.Completed} / {p.Total}";
                    progress.Maximum = Math.Max(1, p.Total);
                    progress.Value = p.Completed;
                }), cancel.Token);
                Complete(result);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                running = false;
                options.IsEnabled = true;
                dismiss!.IsVisible = false;
                footerHint.Text = "安全原子写入，拷贝中可随时停止";
                progressCard.IsVisible = false;
                SetDialogCanClose(true);
                Validate();
                ShowValidation(e.Message);
            }
        }
    }

    private static void SyncChip(ToggleButton chip, bool active, int count)
    {
        chip.IsChecked = active;
        chip.Classes.Set("active", active);
        chip.Classes.Set("empty", !active && count == 0);
    }

    private static WrapPanel ChipWrap(params Control[] children)
    {
        var wrap = new WrapPanel { ItemSpacing = 5, LineSpacing = 5, VerticalAlignment = VerticalAlignment.Center };
        foreach (var child in children) wrap.Children.Add(child);
        return wrap;
    }

    private static Border ScopeRow(string label, Control content, bool divider)
    {
        var rowLabel = new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            FontWeight = FontWeight.Medium,
            Foreground = StudioTheme.InkMuted,
            VerticalAlignment = VerticalAlignment.Center
        };
        var grid = new Grid { ColumnDefinitions = new("38,*"), ColumnSpacing = 8 };
        grid.Children.Add(rowLabel);
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);
        return new Border
        {
            Padding = new Thickness(12, 7),
            BorderBrush = StudioTheme.DialogDivider,
            BorderThickness = new Thickness(0, 0, 0, divider ? 1 : 0),
            Child = grid
        };
    }

    private static Control CreateStarIcon()
    {
        var icon = new PhosphorIcon("star") { Width = 11, Height = 11, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(icon, StarIconColor);
        return icon;
    }

    private ToggleButton CreateChip(string automationName, string label, int count, Control? leading, string? toneClass = null)
    {
        var stack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (leading is not null) stack.Children.Add(leading);
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            MaxWidth = 132,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });
        if (count > 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = count.ToString(),
                FontSize = 10.5,
                Opacity = 0.72,
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        var button = new ToggleButton
        {
            Content = stack,
            MinWidth = 0,
            MinHeight = 0,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Transitions = null,
            Theme = chipToggleTheme
        };
        button.Classes.Add("save-chip");
        if (toneClass is not null) button.Classes.Add(toneClass);
        AutomationProperties.SetName(button, automationName);
        ToolTip.SetTip(button, $"{label}（{count} 张）");
        return button;
    }

    private ToggleButton CreateModeToggle(string label, string automationName, string tooltip)
    {
        var button = new ToggleButton
        {
            Content = new TextBlock { Text = label, FontSize = 11, VerticalAlignment = VerticalAlignment.Center },
            MinWidth = 0,
            MinHeight = 0,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Transitions = null,
            Theme = chipToggleTheme,
            Classes = { "save-seg" }
        };
        AutomationProperties.SetName(button, automationName);
        ToolTip.SetTip(button, tooltip);
        return button;
    }

    private static ControlTheme CreateButtonTheme(Type targetType) => new(targetType)
    {
        Setters =
        {
            new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Button>((parent, scope) =>
            {
                var presenter = new ContentPresenter
                {
                    Name = "PART_ContentPresenter",
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                scope.Register("PART_ContentPresenter", presenter);
                presenter.Bind(ContentPresenter.ContentProperty, parent.GetObservable(ContentControl.ContentProperty));
                presenter.Bind(ContentPresenter.BackgroundProperty, parent.GetObservable(TemplatedControl.BackgroundProperty));
                presenter.Bind(ContentPresenter.BorderBrushProperty, parent.GetObservable(TemplatedControl.BorderBrushProperty));
                presenter.Bind(ContentPresenter.BorderThicknessProperty, parent.GetObservable(TemplatedControl.BorderThicknessProperty));
                presenter.Bind(ContentPresenter.CornerRadiusProperty, parent.GetObservable(TemplatedControl.CornerRadiusProperty));
                presenter.Bind(ContentPresenter.PaddingProperty, parent.GetObservable(TemplatedControl.PaddingProperty));
                presenter.Bind(ContentPresenter.HorizontalContentAlignmentProperty, parent.GetObservable(ContentControl.HorizontalContentAlignmentProperty));
                presenter.Bind(ContentPresenter.VerticalContentAlignmentProperty, parent.GetObservable(ContentControl.VerticalContentAlignmentProperty));
                return presenter;
            }))
        }
    };

    private static void AttachScopeStyles(Control host)
    {
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("save-chip"))
        {
            Setters =
            {
                new Setter(HeightProperty, 24d),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(8, 0)),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(999)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.BackgroundProperty, StudioTheme.CardSurface),
                new Setter(TemplatedControl.BorderBrushProperty, StudioTheme.Border),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkSecondary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("save-chip").Class("empty"))
        {
            Setters =
            {
                new Setter(OpacityProperty, 0.56)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("save-chip").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, StudioTheme.HoverSurface),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkPrimary),
                new Setter(OpacityProperty, 1.0)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("save-chip").Class("active"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, StudioTheme.AccentSoft),
                new Setter(TemplatedControl.BorderBrushProperty, StudioTheme.AccentBorder),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Accent),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold),
                new Setter(OpacityProperty, 1.0)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("save-chip").Class("tone-rose").Class("active"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, RoseSoft),
                new Setter(TemplatedControl.BorderBrushProperty, RoseBorder),
                new Setter(TemplatedControl.ForegroundProperty, RoseActive)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("save-chip").Class("tone-accept").Class("active"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, StudioTheme.SuccessSoft),
                new Setter(TemplatedControl.BorderBrushProperty, AcceptBorder),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Success)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("save-chip").Class("tone-reject").Class("active"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, StudioTheme.DangerSoft),
                new Setter(TemplatedControl.BorderBrushProperty, RejectBorder),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Danger)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("save-chip").Class("tone-star").Class("active"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, StarSoft),
                new Setter(TemplatedControl.BorderBrushProperty, StarBorder),
                new Setter(TemplatedControl.ForegroundProperty, StarActive)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("save-chip").Class("tone-color").Class("active"))
        {
            Setters =
            {
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkPrimary)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("save-seg"))
        {
            Setters =
            {
                new Setter(HeightProperty, 20d),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(7, 0)),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(4.5)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkSecondary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("save-seg").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, ModeSegmentHover),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.InkPrimary)
            }
        });
        host.Styles.Add(new Style(x => x.OfType<ToggleButton>().Class("save-seg").Class("active"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, StudioTheme.CardSurface),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Accent),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold)
            }
        });

        host.Styles.Add(new Style(x => x.OfType<Button>().Class("save-link"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Accent),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(4))
            }
        });
        host.Styles.Add(new Style(x => x.OfType<Button>().Class("save-link").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, ModeSegmentHover)
            }
        });
    }

    private static StackPanel Section(string title, params Control[] children)
    {
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(new TextBlock { Text = title, Classes = { "settings-section-title" } });
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }

    private void ShowValidation(string message)
    {
        validation.Text = message;
        validationBanner.IsVisible = !string.IsNullOrEmpty(message);
    }

    private bool Validate()
    {
        var message = !online ? "外置磁盘未连接。"
            : currentFilter.IsEmpty ? "请至少选择一个导出条件。"
            : selectedPhotos.Length == 0 ? "当前导出范围内没有可保存的照片。"
            : destination.Length == 0 ? "请选择电脑上的目标目录。"
            : create.IsChecked == true && string.IsNullOrWhiteSpace(galleryName.Text) ? "请输入新图库名称。"
            : "";
        if (message.Length == 0)
            try { validate(destination); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { message = e.Message; }
        ShowValidation(message);
        return save.IsEnabled = !running && message.Length == 0;
    }

    internal void SetOnline(bool value)
    {
        online = value;
        if (running && !value) lifetime.Cancellation.Cancel();
        Validate();
    }

    private static NativeSelect Select(string name, string[] values, int index = 0)
    {
        var select = new NativeSelect { ItemsSource = values, SelectedIndex = index };
        AutomationProperties.SetName(select, name);
        return select;
    }
}
