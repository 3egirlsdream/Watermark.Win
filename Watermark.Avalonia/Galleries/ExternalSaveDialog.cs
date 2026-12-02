using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;

namespace Watermark.Avalonia.Galleries;

internal sealed class ExternalSaveDialog : DesktopModalDialog<SaveResult>
{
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
    private readonly NativeSelect scope;
    private readonly TextBox galleryName = new() { Watermark = "输入新图库名称…" };
    private readonly CheckBox create = new()
    {
        Content = "同时为保存的照片新建本地图库",
        FontSize = 13,
        FontWeight = FontWeight.Medium,
        Foreground = StudioTheme.InkPrimary
    };
    private readonly CullPhoto[][] groups;
    private readonly Func<string, string> validate;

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

    internal ExternalSaveDialog(Window owner, Control background, CullPhoto[] photos, string? previous,
        Func<string?, Task<string?>> pick, Func<string, string> validate,
        Func<CullPhoto[], SaveSettings, IProgress<SaveProgress>, CancellationToken, Task<SaveResult>> copy)
        : this(owner, background, photos, previous, pick, validate, copy,
            new Grid { RowDefinitions = new("*,Auto") }, new()) { }

    private ExternalSaveDialog(Window owner, Control background, CullPhoto[] photos, string? previous,
        Func<string?, Task<string?>> pick, Func<string, string> validate,
        Func<CullPhoto[], SaveSettings, IProgress<SaveProgress>, CancellationToken, Task<SaveResult>> copy,
        Grid shell, CopyLifetime lifetime)
        : base(owner, background, shell, 540, "external-save", "保存到电脑", false, lifetime.Cancellation.Cancel, lifetime.DisposeAsync)
    {
        this.lifetime = lifetime;
        var cancel = lifetime.Cancellation;
        this.validate = validate;
        destination = previous ?? "";
        groups = Enum.GetValues<SaveScope>().Select(s => photos.Where(p => p.Matches(s)).ToArray()).ToArray();
        string[] labels = ["当前勾选", "已选标记", "已收藏", "≥1 星", "≥2 星", "≥3 星", "≥4 星", "5 星"];
        scope = Select("导入范围", labels.Select((label, i) => $"{label}（{groups[i].Length} 张）").ToArray(),
            Math.Max(0, Array.FindIndex(groups, g => g.Length > 0)));

        // 1. Summary & Scope hero card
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
            Padding = new Thickness(12, 7),
            MinWidth = 104,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Spacing = 1, Children = { countText, sizeText } }
        };
        var scopeCaption = new TextBlock
        {
            Text = "导出范围",
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.Accent
        };
        var scopeColumn = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { scopeCaption, scope } };
        var summaryGrid = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12 };
        summaryGrid.Children.Add(scopeColumn);
        Grid.SetColumn(metricPill, 1);
        summaryGrid.Children.Add(metricPill);
        var summaryCard = new Border
        {
            Background = StudioTheme.AccentSoft,
            BorderBrush = StudioTheme.AccentBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusLg,
            Padding = new Thickness(14, 11),
            Child = summaryGrid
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
            HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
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

        scope.SelectionChanged += (_, _) => Update();
        create.IsCheckedChanged += (_, _) =>
        {
            galleryNameRow.IsVisible = create.IsChecked == true;
            Update();
        };
        galleryName.TextChanged += (_, _) => Update();
        choose.Click += async (_, _) =>
        {
            if (await pick(destination.Length == 0 ? null : destination) is not { } selected) return;
            var autoName = string.IsNullOrWhiteSpace(galleryName.Text) || galleryName.Text == DefaultName();
            destination = selected;
            UpdatePath();
            if (autoName) galleryName.Text = DefaultName();
            Update();
        };

        UpdatePath();
        Update();

        string DefaultName() => Path.GetFileName(Path.TrimEndingDirectorySeparator(destination));

        void UpdatePath()
        {
            var empty = string.IsNullOrWhiteSpace(destination);
            pathText.Text = empty ? "尚未选择电脑目录…" : destination;
            pathText.Foreground = empty ? StudioTheme.InkSubtle : StudioTheme.InkPrimary;
            ToolTip.SetTip(pathBox, empty ? null : destination);
        }

        void Update()
        {
            var group = groups[scope.SelectedIndex];
            countText.Text = $"{group.Length} 张";
            countText.Foreground = group.Length > 0 ? StudioTheme.Accent : StudioTheme.InkSubtle;
            sizeText.Text = $"约 {new PhotoFileFacts(Bytes: group.Sum(p => p.File.Length)).SizeText}";
            Validate();
        }

        async Task StartAsync()
        {
            if (running || !Validate()) return;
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
            statusCount.Text = $"0 / {groups[scope.SelectedIndex].Length}";
            progress.Maximum = Math.Max(1, groups[scope.SelectedIndex].Length);
            progress.Value = 0;
            try
            {
                var result = await copy(groups[scope.SelectedIndex], Settings, new Progress<SaveProgress>(p =>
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
            : groups[scope.SelectedIndex].Length == 0 ? "当前范围没有可保存的照片。"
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
