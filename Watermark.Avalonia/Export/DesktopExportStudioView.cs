using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Export;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>
/// Two-column standalone export studio view: clean media queue on the left,
/// compact export settings on the right, adapting to any <see cref="IDesktopExportAdapter"/>
/// (Watermark, StarTrail, ColorGrade, etc.).
/// </summary>
public sealed class DesktopExportStudioView : UserControl, IAsyncDisposable
{
    private readonly IDesktopExportAdapter adapter;
    private readonly TextBlock queueCountText;
    private readonly Button toggleAllButton;
    private readonly Button effectFilterButton;
    private readonly StackPanel queueItemsPanel = new() { Spacing = 6 };
    private readonly Border queueEmptyCard;
    private readonly Border unappliedBanner;
    private readonly TextBlock unappliedMessage;
    private readonly Button applyPendingButton;
    private readonly Border hintBanner;
    private readonly TextBlock hintText;
    private readonly Dictionary<WMExportFormat, FormatCard> formatCards = [];
    private readonly Border qualityCard;
    private readonly TextBlock qualityValueText;
    private readonly Dictionary<int, Button> resolutionButtons = [];
    private readonly TextBlock resolutionValueText;
    private readonly Border customSizeRow;
    private readonly Dictionary<WMExportDestinationKind, DestinationCard> destinationCards = [];
    private readonly Border directoryBadge;
    private readonly TextBlock directoryPathText;
    private readonly Border progressPanel;
    private readonly TextBlock progressLabel;
    private readonly TextBlock progressPercentText;
    private readonly ProgressBar progressBar;
    private readonly Button openFolderButton;
    private readonly Button retryButton;
    private readonly Button primaryButton;
    private readonly TextBlock primaryButtonText;
    private readonly PhosphorIcon primaryButtonIcon;
    private readonly Cursor handCursor = new(StandardCursorType.Hand);

    private CancellationTokenSource? runCts;
    private Task? activeRun;
    private DesktopExportSnapshot snapshot;
    private string? lastExportFolder;
    private string? queueRenderSignature;
    private bool syncing;
    private bool applyingPending;
    private bool presentedBusy;
    private bool disposed;
    private int refreshQueued;

    public InspectorNumericField Quality { get; }
    public NumericUpDown CustomSize { get; }
    public string CurrentTitle => snapshot.WindowTitle;
    public bool IsBusy => snapshot.IsBusy || applyingPending || activeRun is { IsCompleted: false };
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;

    public event Action<string>? TitleChanged;
    public event Action<bool>? BusyChanged;
    public event Action? CloseRequested;
    public event Action<string, bool>? Notice;

    public DesktopExportStudioView(IDesktopExportAdapter adapter)
    {
        this.adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
        snapshot = adapter.Snapshot;

        UseLayoutRounding = false;
        TextElement.SetFontFamily(this, StudioTheme.UiFont);
        Background = Brushes.Transparent;
        AutomationProperties.SetAutomationId(this, "export-studio-root");

        // Conditional unapplied edits warning banner
        unappliedMessage = new TextBlock
        {
            FontSize = 11.5,
            Foreground = StudioTheme.InkPrimary,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        applyPendingButton = FKDialogChrome.CreateActionButton("应用调整", "primary", () => _ = ApplyPendingEditsAsync());
        AutomationProperties.SetAutomationId(applyPendingButton, "export-apply-pending");
        var unappliedIcon = new PhosphorIcon("warning-circle") { Width = 15, Height = 15, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(unappliedIcon, StudioTheme.Warning);
        var unappliedGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 9
        };
        unappliedGrid.Children.Add(unappliedIcon);
        Grid.SetColumn(unappliedMessage, 1);
        unappliedGrid.Children.Add(unappliedMessage);
        Grid.SetColumn(applyPendingButton, 2);
        unappliedGrid.Children.Add(applyPendingButton);
        unappliedBanner = new Border
        {
            Child = unappliedGrid,
            Background = StudioTheme.Brush("#FFF8EB"),
            BorderBrush = StudioTheme.Brush("#F3D5A5"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 8),
            IsVisible = false
        };
        AutomationProperties.SetAutomationId(unappliedBanner, "export-unapplied-banner");

        // Conditional scenario hint strip (only shown when scenario provides a meaningful hint)
        hintText = new TextBlock
        {
            FontSize = 11,
            Foreground = StudioTheme.InkSecondary,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        var hintIcon = new PhosphorIcon("info") { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(hintIcon, StudioTheme.Accent);
        var hintRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { hintIcon, hintText }
        };
        hintBanner = new Border
        {
            Child = hintRow,
            Background = StudioTheme.AccentSoft,
            BorderBrush = StudioTheme.DialogDivider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 7),
            IsVisible = false
        };
        AutomationProperties.SetAutomationId(hintBanner, "export-hint-banner");

        // Left column: minimal single-line header + clean scrollable queue list
        queueCountText = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkSecondary,
            VerticalAlignment = VerticalAlignment.Center
        };
        toggleAllButton = SmallLinkButton("全选", () =>
        {
            var selectAll = snapshot.SelectedCount < snapshot.Items.Count;
            _ = RunSafeAsync(() => adapter.SetAllItemsSelectionAsync(selectAll));
        });
        effectFilterButton = SmallLinkButton("仅已加水印", () => _ = RunSafeAsync(() => adapter.SelectEffectItemsOnlyAsync()));
        effectFilterButton.IsVisible = false;

        var queueHeaderActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { effectFilterButton, toggleAllButton }
        };
        var queueHeaderGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 6
        };
        queueHeaderGrid.Children.Add(queueCountText);
        Grid.SetColumn(queueHeaderActions, 1);
        queueHeaderGrid.Children.Add(queueHeaderActions);

        var queueHeader = new Border
        {
            Padding = new Thickness(12, 8, 8, 6),
            Child = queueHeaderGrid
        };

        var emptyIcon = new PhosphorIcon("images") { Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Center };
        TextElement.SetForeground(emptyIcon, StudioTheme.InkMuted);
        queueEmptyCard = new Border
        {
            Padding = new Thickness(12, 24),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
            Child = new StackPanel
            {
                Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    emptyIcon,
                    new TextBlock { Text = "暂无可导出图片", FontSize = 12, Foreground = StudioTheme.InkMuted, HorizontalAlignment = HorizontalAlignment.Center }
                }
            }
        };

        var queueScroll = new ScrollViewer
        {
            Content = new Grid { Margin = new Thickness(10, 2, 10, 10), Children = { queueItemsPanel, queueEmptyCard } },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetAutomationId(queueScroll, "export-queue-list");
        AutomationProperties.SetName(queueScroll, "待导出列表");

        var leftPane = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = StudioTheme.WindowBackground };
        leftPane.Children.Add(queueHeader);
        Grid.SetRow(queueScroll, 1);
        leftPane.Children.Add(queueScroll);

        // Right column: compact export settings (all 4 sections visible without scrolling)
        var settingsStack = new StackPanel { Spacing = 10, Margin = new Thickness(14, 12, 14, 12) };

        // 1. Format section
        var formatGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 8 };
        var formatDefs = new (WMExportFormat Format, string Title, string Mark, string Desc)[]
        {
            (WMExportFormat.Jpeg8, "JPEG", "JPG", "通用 · 体积小"),
            (WMExportFormat.Png16, "PNG 16", "PNG", "无损 · 16-bit"),
            (WMExportFormat.Tiff16, "TIFF 16", "TIF", "专业 · 后期")
        };
        for (var i = 0; i < formatDefs.Length; i++)
        {
            var def = formatDefs[i];
            var card = BuildFormatCard(def.Format, def.Title, def.Mark, def.Desc);
            Grid.SetColumn(card.Button, i);
            formatGrid.Children.Add(card.Button);
            formatCards[def.Format] = card;
        }
        settingsStack.Children.Add(BuildSection("文件格式", formatGrid));

        // 2. JPEG Quality section
        qualityValueText = ValuePill("92");
        Quality = new InspectorNumericField(
            "JPEG 图片质量", 92, 60, 100, 1,
            value => CommitDraft(snapshot.Draft with { Quality = (int)Math.Round(value) }),
            () => { }, () => { }, () => { },
            showLabel: false);
        qualityCard = BuildSection("图片质量", Quality, qualityValueText);
        settingsStack.Children.Add(qualityCard);

        // 3. Resolution section
        resolutionValueText = ValuePill("原尺寸");
        var resGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), ColumnSpacing = 6 };
        var resDefs = new (int Edge, string Title, string Sub)[]
        {
            snapshot.Kind == DesktopExportScenarioKind.Collage
                ? (0, "默认", $"长边 {WMCollageTemplate.DefaultExportLongEdge}")
                : (0, "原尺寸", "不缩放"),
            (1920, "1920", "屏幕"),
            (3840, "3840", "4K"),
            (-1, "自定义", "指定长边")
        };
        for (var i = 0; i < resDefs.Length; i++)
        {
            var def = resDefs[i];
            var btn = BuildResolutionButton(def.Edge, def.Title, def.Sub);
            Grid.SetColumn(btn, i);
            resGrid.Children.Add(btn);
            resolutionButtons[def.Edge] = btn;
        }
        CustomSize = new NumericUpDown
        {
            Minimum = 320,
            Maximum = 16384,
            Increment = 1,
            Value = 4096,
            ClipValueToMinMax = true,
            ShowButtonSpinner = false,
            Width = 84,
            Height = 28,
            MinHeight = 28,
            FormatString = "0",
            HorizontalContentAlignment = HorizontalAlignment.Right,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(CustomSize, "最长边像素");
        CustomSize.ValueChanged += (_, _) =>
        {
            if (!syncing && CustomSize.Value is { } v)
                CommitDraft(snapshot.Draft with { CustomMaximumLongEdge = (int)v });
        };
        var customGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 6 };
        customGrid.Children.Add(new TextBlock { Text = "最长边像素", FontSize = 12, Foreground = StudioTheme.InkSecondary, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(CustomSize, 1);
        customGrid.Children.Add(CustomSize);
        var pxSuffix = new TextBlock { Text = "px", FontSize = 11, Foreground = StudioTheme.InkMuted, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(pxSuffix, 2);
        customGrid.Children.Add(pxSuffix);
        customSizeRow = new Border
        {
            Child = customGrid,
            BorderBrush = StudioTheme.DialogDivider,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(0, 8, 0, 0),
            IsVisible = false
        };
        settingsStack.Children.Add(BuildSection("输出尺寸",
            new StackPanel { Children = { resGrid, customSizeRow } }, resolutionValueText));

        // 4. Destination section
        var destGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8 };
        var defaultDest = BuildDestinationCard(WMExportDestinationKind.PlatformDefault, "默认目录", "保存到系统图片目录", "folder-open");
        var pickerDest = BuildDestinationCard(WMExportDestinationKind.SystemPicker, "选择位置", "指定输出文件夹", "magnifying-glass");
        Grid.SetColumn(defaultDest.Button, 0);
        Grid.SetColumn(pickerDest.Button, 1);
        destGrid.Children.Add(defaultDest.Button);
        destGrid.Children.Add(pickerDest.Button);
        destinationCards[WMExportDestinationKind.PlatformDefault] = defaultDest;
        destinationCards[WMExportDestinationKind.SystemPicker] = pickerDest;

        directoryPathText = new TextBlock
        {
            FontSize = 11,
            Foreground = StudioTheme.InkSecondary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var dirIcon = new PhosphorIcon("folder-open") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(dirIcon, StudioTheme.Accent);
        var dirRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 7 };
        dirRow.Children.Add(dirIcon);
        Grid.SetColumn(directoryPathText, 1);
        dirRow.Children.Add(directoryPathText);
        directoryBadge = new Border
        {
            Child = dirRow,
            Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(10, 6),
            Background = StudioTheme.WindowBackground,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusMd,
            IsVisible = false
        };
        AutomationProperties.SetAutomationId(directoryBadge, "export-directory-row");
        settingsStack.Children.Add(BuildSection("保存位置",
            new StackPanel { Children = { destGrid, directoryBadge } }));

        var rightScroll = new ScrollViewer
        {
            Content = settingsStack,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        var splitDivider = new Border
        {
            Width = 1,
            Background = StudioTheme.DialogDivider,
            IsHitTestVisible = false
        };
        var bodyGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("248,1,*") };
        bodyGrid.Children.Add(leftPane);
        Grid.SetColumn(splitDivider, 1);
        bodyGrid.Children.Add(splitDivider);
        Grid.SetColumn(rightScroll, 2);
        bodyGrid.Children.Add(rightScroll);

        // Footer leading area: compact inline export progress while exporting (always visible, never scrolled out),
        // or left-aligned "打开目录" button after export succeeds.
        progressLabel = new TextBlock
        {
            Text = "正在导出…",
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        progressPercentText = new TextBlock
        {
            Text = "0%",
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.Accent,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        var progressHeader = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8
        };
        progressHeader.Children.Add(progressLabel);
        Grid.SetColumn(progressPercentText, 1);
        progressHeader.Children.Add(progressPercentText);
        progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 1,
            Height = 6,
            Foreground = StudioTheme.Accent,
            Background = StudioTheme.Brush("#E2EAF6"),
            CornerRadius = new CornerRadius(999)
        };
        progressPanel = new Border
        {
            Child = new StackPanel { Spacing = 6, Children = { progressHeader, progressBar } },
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false
        };
        AutomationProperties.SetAutomationId(progressPanel, "export-progress-panel");

        openFolderButton = FKDialogChrome.CreateActionButton("打开目录", "secondary", () => _ = RevealLastFolderAsync());
        openFolderButton.HorizontalAlignment = HorizontalAlignment.Left;
        openFolderButton.IsVisible = false;
        AutomationProperties.SetAutomationId(openFolderButton, "export-open-folder-button");

        var footerLeading = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { openFolderButton, progressPanel }
        };

        retryButton = FKDialogChrome.CreateActionButton("重试失败", "secondary", () => _ = ExecuteExportAsync(retryFailed: true));
        retryButton.IsVisible = false;
        AutomationProperties.SetAutomationId(retryButton, "export-retry-button");

        primaryButtonIcon = new PhosphorIcon("export") { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(primaryButtonIcon, Brushes.White);
        primaryButtonText = new TextBlock { Text = "导出", VerticalAlignment = VerticalAlignment.Center };
        primaryButton = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { primaryButtonIcon, primaryButtonText }
            },
            IsDefault = true,
            Classes = { "primary", "compact", "dialog-action" }
        };
        AutomationProperties.SetAutomationId(primaryButton, "export-primary-button");
        primaryButton.Click += (_, _) => _ = OnPrimaryClickedAsync();

        var footer = FKDialogChrome.CreateFooter(footerLeading, retryButton, primaryButton);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
        root.Children.Add(unappliedBanner);
        Grid.SetRow(hintBanner, 1);
        root.Children.Add(hintBanner);
        Grid.SetRow(bodyGrid, 2);
        root.Children.Add(bodyGrid);
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);
        Content = root;

        adapter.Changed += OnAdapterChanged;
        Present(snapshot);
    }

    public void RequestClose()
    {
        if (disposed) return;
        if (IsBusy)
        {
            _ = adapter.CancelExportAsync();
            return;
        }
        CloseRequested?.Invoke();
    }

    private void OnAdapterChanged()
    {
        if (disposed || Interlocked.Exchange(ref refreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref refreshQueued, 0);
            if (!disposed) Present(adapter.Snapshot);
        });
    }

    private void Present(DesktopExportSnapshot next)
    {
        var previousTitle = snapshot.WindowTitle;
        snapshot = next;
        var nowBusy = IsBusy;

        syncing = true;
        try
        {
            if (!string.Equals(previousTitle, next.WindowTitle, StringComparison.Ordinal))
                TitleChanged?.Invoke(next.WindowTitle);
            if (presentedBusy != nowBusy)
            {
                presentedBusy = nowBusy;
                BusyChanged?.Invoke(nowBusy);
            }

            queueCountText.Text = next.Capabilities.SupportsBatchSelection
                ? $"已选 {next.SelectedCount}/{next.Items.Count}"
                : $"共 {next.Items.Count} 项";

            var showToggleAll = next.Capabilities.SupportsBatchSelection && next.Items.Count > 1;
            toggleAllButton.IsVisible = showToggleAll;
            toggleAllButton.Content = next.SelectedCount < next.Items.Count ? "全选" : "取消全选";
            toggleAllButton.IsEnabled = !nowBusy;

            effectFilterButton.IsVisible = next.Capabilities.SupportsEffectFilter && next.Items.Count > 1;
            effectFilterButton.Content = next.Capabilities.EffectFilterLabel;
            effectFilterButton.IsEnabled = !nowBusy;

            unappliedBanner.IsVisible = next.HasUnappliedEdits;
            unappliedMessage.Text = next.UnappliedEditsMessage ?? "当前有未应用的调整，请先应用后再导出。";
            applyPendingButton.IsVisible = !string.IsNullOrWhiteSpace(next.UnappliedEditsActionLabel);
            applyPendingButton.Content = next.UnappliedEditsActionLabel ?? "应用调整";
            applyPendingButton.IsEnabled = !nowBusy;

            hintBanner.IsVisible = !string.IsNullOrWhiteSpace(next.ScenarioHint);
            hintText.Text = next.ScenarioHint ?? string.Empty;

            RenderQueueItems(next, nowBusy);

            var draft = next.Draft;
            foreach (var (format, card) in formatCards)
            {
                var supported = format == WMExportFormat.Jpeg8
                    || (format == WMExportFormat.Png16 && next.Capabilities.CanPng16)
                    || (format == WMExportFormat.Tiff16 && next.Capabilities.CanTiff16);
                var selected = draft.Format == format;
                card.Button.IsEnabled = supported && !nowBusy;
                card.Button.BorderBrush = selected ? StudioTheme.Accent : StudioTheme.Border;
                card.Button.Background = selected ? StudioTheme.AccentSoft : StudioTheme.CardSurface;
                card.MarkBox.Background = selected ? StudioTheme.Accent : StudioTheme.WindowBackground;
                card.MarkText.Foreground = selected ? Brushes.White : StudioTheme.InkSecondary;
                card.RecommendedTag.IsVisible = supported && next.Capabilities.RecommendedFormat == format
                    && next.Kind == DesktopExportScenarioKind.StarTrail;
            }

            qualityCard.IsVisible = draft.Format == WMExportFormat.Jpeg8;
            qualityValueText.Text = draft.Quality.ToString();
            Quality.SetValue(draft.Quality);
            Quality.IsEnabled = !nowBusy;

            var activeEdge = draft.MaximumLongEdge ?? 0;
            resolutionValueText.Text = activeEdge switch
            {
                0 when next.Kind == DesktopExportScenarioKind.Collage => $"{WMCollageTemplate.DefaultExportLongEdge} px",
                0 => "原尺寸",
                -1 => $"{draft.CustomMaximumLongEdge} px",
                _ => $"{activeEdge} px"
            };
            foreach (var (edge, button) in resolutionButtons)
            {
                var selected = activeEdge == edge;
                button.IsEnabled = !nowBusy;
                button.BorderBrush = selected ? StudioTheme.Accent : StudioTheme.Border;
                button.Background = selected ? StudioTheme.AccentSoft : StudioTheme.CardSurface;
            }
            customSizeRow.IsVisible = activeEdge == -1;
            CustomSize.Value = draft.CustomMaximumLongEdge;
            CustomSize.IsEnabled = !nowBusy;

            var effectiveDestination = draft.Format == WMExportFormat.Tiff16
                ? WMExportDestinationKind.SystemPicker
                : draft.Destination;
            foreach (var (destKind, card) in destinationCards)
            {
                var enabled = !nowBusy && (destKind == WMExportDestinationKind.SystemPicker || draft.Format != WMExportFormat.Tiff16);
                var selected = effectiveDestination == destKind;
                card.Button.IsEnabled = enabled;
                card.Button.BorderBrush = selected ? StudioTheme.Accent : StudioTheme.Border;
                card.Button.Background = selected ? StudioTheme.AccentSoft : StudioTheme.CardSurface;
                card.Subtitle.Text = destKind == WMExportDestinationKind.PlatformDefault && draft.Format == WMExportFormat.Tiff16
                    ? "TIFF 16 需指定输出目录"
                    : card.DefaultSubtitle;
            }

            var hasCustomDir = !string.IsNullOrWhiteSpace(draft.DestinationDirectory);
            directoryBadge.IsVisible = effectiveDestination == WMExportDestinationKind.SystemPicker && hasCustomDir;
            directoryPathText.Text = draft.DestinationDirectory ?? string.Empty;
            ToolTip.SetTip(directoryBadge, draft.DestinationDirectory);

            var generatingMaster = applyingPending && next.Kind == DesktopExportScenarioKind.StarTrail;
            progressPanel.IsVisible = next.IsBusy || generatingMaster;
            if (progressPanel.IsVisible)
            {
                var clamped = Math.Clamp(next.Progress, 0, 1);
                progressBar.IsIndeterminate = generatingMaster && clamped == 0;
                progressPercentText.IsVisible = !progressBar.IsIndeterminate;
                progressBar.Value = clamped;
                progressPercentText.Text = $"{Math.Round(clamped * 100):0}%";
                var defaultMessage = generatingMaster ? "正在生成全分辨率母版…" : $"正在{next.ActionVerb}…";
                progressLabel.Text = string.IsNullOrWhiteSpace(next.ProgressMessage) ? defaultMessage : next.ProgressMessage;
            }

            var failedCount = next.RetryableFailedIds.Count;
            retryButton.IsVisible = failedCount > 0 && !nowBusy;
            retryButton.Content = $"仅重试失败 ({failedCount})";
            retryButton.IsEnabled = !nowBusy;

            var succeededFolder = next.Results
                .Where(r => r.Status == WMExportItemStatus.Succeeded)
                .Select(r => adapter.ResolveContainingFolder(r.DestinationHandle))
                .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path));
            if (!string.IsNullOrWhiteSpace(succeededFolder))
                lastExportFolder = succeededFolder;
            openFolderButton.IsVisible = !nowBusy && !string.IsNullOrWhiteSpace(lastExportFolder);

            primaryButtonIcon.IsVisible = !next.IsBusy;
            if (next.IsBusy)
            {
                primaryButtonText.Text = "取消导出";
                primaryButton.IsEnabled = true;
                AutomationProperties.SetName(primaryButton, "取消导出");
            }
            else
            {
                var label = next.Capabilities.SupportsBatchSelection
                    ? $"导出 {next.SelectedCount} {next.ItemNoun}"
                    : next.ActionVerb;
                primaryButtonText.Text = label;
                primaryButton.IsEnabled = !nowBusy && !next.HasUnappliedEdits && next.SelectedCount > 0;
                AutomationProperties.SetName(primaryButton, label);
            }
        }
        finally
        {
            syncing = false;
        }
    }

    private void RenderQueueItems(DesktopExportSnapshot current, bool busy)
    {
        var resultsById = current.Results
            .GroupBy(r => r.MediaId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        var signature = $"{busy}:{current.Capabilities.SupportsBatchSelection}:" + string.Join('|',
            current.Items.Select(item =>
            {
                resultsById.TryGetValue(item.Id, out var r);
                return $"{item.Id}:{item.DisplayName}:{item.Subtitle}:{item.IsSelected}:{item.HasEffect}:{r?.Status}:{r?.ErrorMessage}";
            }));
        if (string.Equals(signature, queueRenderSignature, StringComparison.Ordinal))
            return;
        queueRenderSignature = signature;

        queueItemsPanel.Children.Clear();
        queueEmptyCard.IsVisible = current.Items.Count == 0;

        foreach (var item in current.Items)
        {
            resultsById.TryGetValue(item.Id, out var result);
            queueItemsPanel.Children.Add(BuildQueueRow(item, result, current.Capabilities.SupportsBatchSelection, busy));
        }
    }

    private Control BuildQueueRow(DesktopExportItem item, WMExportItemResult? result, bool allowToggle, bool busy)
    {
        var thumbHost = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = StudioTheme.RadiusSm,
            Background = StudioTheme.Brush("#E7ECF3"),
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (item.LoadThumbnail?.Invoke() is { } img)
        {
            thumbHost.Child = new Image { Source = img, Stretch = Stretch.UniformToFill };
        }
        else
        {
            var fallback = new PhosphorIcon("image") { Width = 15, Height = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            TextElement.SetForeground(fallback, StudioTheme.InkMuted);
            thumbHost.Child = fallback;
        }

        var title = new TextBlock
        {
            Text = item.DisplayName,
            FontSize = 12,
            FontWeight = FontWeight.Medium,
            Foreground = StudioTheme.InkPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var sub = new TextBlock
        {
            Text = item.Subtitle,
            FontSize = 10.5,
            Foreground = StudioTheme.InkMuted,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var copy = new StackPanel { Spacing = 1, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center, Children = { title, sub } };
        if (result is { Status: WMExportItemStatus.Failed, ErrorMessage.Length: > 0 })
        {
            copy.Children.Add(new TextBlock
            {
                Text = result.ErrorMessage,
                FontSize = 10,
                Foreground = StudioTheme.Danger,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }

        Control trailing;
        if (result is { Status: WMExportItemStatus.Succeeded })
        {
            trailing = StatusPill("已完成", StudioTheme.Success, StudioTheme.Brush("#EBF7EE"));
        }
        else if (result is { Status: WMExportItemStatus.Failed })
        {
            trailing = StatusPill("失败", StudioTheme.Danger, StudioTheme.Brush("#FDECEC"));
        }
        else if (allowToggle)
        {
            trailing = new CheckBox
            {
                IsChecked = item.IsSelected,
                IsEnabled = !busy,
                IsHitTestVisible = false,
                MinWidth = 0,
                MinHeight = 0,
                Padding = default,
                Margin = default,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }
        else
        {
            trailing = StatusPill("就绪", StudioTheme.Accent, StudioTheme.AccentSoft);
        }

        var rowGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8
        };
        rowGrid.Children.Add(thumbHost);
        Grid.SetColumn(copy, 1);
        rowGrid.Children.Add(copy);
        Grid.SetColumn(trailing, 2);
        rowGrid.Children.Add(trailing);

        var rowButton = new Button
        {
            Content = rowGrid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 7),
            CornerRadius = StudioTheme.RadiusMd,
            BorderThickness = new Thickness(1),
            BorderBrush = item.IsSelected ? StudioTheme.AccentBorder : StudioTheme.Border,
            Background = item.IsSelected ? StudioTheme.CardSurface : StudioTheme.Brush("#F9FAFC"),
            Cursor = allowToggle && !busy ? handCursor : Cursor.Default,
            IsEnabled = !busy || !allowToggle
        };
        AutomationProperties.SetName(rowButton, item.DisplayName);
        if (allowToggle)
            rowButton.Click += (_, _) => _ = RunSafeAsync(() => adapter.ToggleItemSelectionAsync(item.Id));
        return rowButton;
    }

    private FormatCard BuildFormatCard(WMExportFormat format, string title, string mark, string desc)
    {
        var markText = new TextBlock
        {
            Text = mark,
            FontSize = 9,
            FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var markBox = new Border
        {
            Child = markText,
            Width = 32,
            Height = 20,
            CornerRadius = StudioTheme.RadiusSm,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var recTag = new Border
        {
            Child = new TextBlock { Text = "推荐", FontSize = 9, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.Accent },
            Background = StudioTheme.AccentSoft,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(5, 1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false
        };
        var topRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        topRow.Children.Add(markBox);
        Grid.SetColumn(recTag, 1);
        topRow.Children.Add(recTag);

        var body = new StackPanel
        {
            Spacing = 3,
            Children =
            {
                topRow,
                new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.InkPrimary, Margin = new Thickness(0, 1, 0, 0) },
                new TextBlock { Text = desc, FontSize = 10, Foreground = StudioTheme.InkMuted, TextTrimming = TextTrimming.CharacterEllipsis }
            }
        };
        var button = new Button
        {
            Content = body,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(9, 8),
            CornerRadius = StudioTheme.RadiusLg,
            BorderThickness = new Thickness(1),
            Cursor = handCursor
        };
        AutomationProperties.SetName(button, title);
        button.Click += (_, _) => CommitDraft(snapshot.Draft with { Format = format });
        return new FormatCard(button, markBox, markText, recTag);
    }

    private Button BuildResolutionButton(int edge, string title, string sub)
    {
        var content = new StackPanel
        {
            Spacing = 1,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new TextBlock { Text = title, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.InkPrimary, TextAlignment = TextAlignment.Center },
                new TextBlock { Text = sub, FontSize = 9.5, Foreground = StudioTheme.InkMuted, TextAlignment = TextAlignment.Center }
            }
        };
        var button = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(6, 6),
            CornerRadius = StudioTheme.RadiusMd,
            BorderThickness = new Thickness(1),
            Cursor = handCursor
        };
        AutomationProperties.SetName(button, title);
        button.Click += (_, _) => CommitDraft(snapshot.Draft with { MaximumLongEdge = edge == 0 ? null : edge });
        return button;
    }

    private DestinationCard BuildDestinationCard(WMExportDestinationKind kind, string title, string subtitle, string iconName)
    {
        var icon = new PhosphorIcon(iconName) { Width = 17, Height = 17, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(icon, StudioTheme.InkSecondary);
        var subText = new TextBlock { Text = subtitle, FontSize = 10, Foreground = StudioTheme.InkMuted, TextTrimming = TextTrimming.CharacterEllipsis };
        var copy = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.InkPrimary },
                subText
            }
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        grid.Children.Add(icon);
        Grid.SetColumn(copy, 1);
        grid.Children.Add(copy);
        var button = new Button
        {
            Content = grid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 8),
            CornerRadius = StudioTheme.RadiusLg,
            BorderThickness = new Thickness(1),
            Cursor = handCursor
        };
        AutomationProperties.SetName(button, title);
        button.Click += (_, _) => _ = RunSafeAsync(() => adapter.SetDestinationAsync(kind));
        return new DestinationCard(button, subText, subtitle);
    }

    private static Border BuildSection(string title, Control content, Control? trailing = null)
    {
        var header = new Grid { ColumnDefinitions = trailing is null ? new ColumnDefinitions("*") : new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        header.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = StudioTheme.InkPrimary,
            VerticalAlignment = VerticalAlignment.Center
        });
        if (trailing is not null)
        {
            trailing.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(trailing, 1);
            header.Children.Add(trailing);
        }
        return new Border
        {
            Background = StudioTheme.CardSurface,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = StudioTheme.RadiusLg,
            Padding = new Thickness(12, 10),
            Child = new StackPanel { Spacing = 8, Children = { header, content } }
        };
    }

    private static TextBlock ValuePill(string text) => new()
    {
        Text = text,
        FontSize = 11.5,
        FontWeight = FontWeight.SemiBold,
        Foreground = StudioTheme.Accent
    };

    private static Border StatusPill(string text, IBrush foreground, IBrush background) => new()
    {
        Child = new TextBlock { Text = text, FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = foreground },
        Background = background,
        CornerRadius = new CornerRadius(999),
        Padding = new Thickness(6, 2),
        VerticalAlignment = VerticalAlignment.Center
    };

    private Button SmallLinkButton(string text, Action onClick)
    {
        var button = new Button
        {
            Content = text,
            Classes = { "ghost", "compact" },
            Height = 22,
            MinHeight = 22,
            Padding = new Thickness(6, 0),
            FontSize = 11,
            CornerRadius = StudioTheme.RadiusSm,
            Cursor = handCursor
        };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => onClick();
        return button;
    }

    private void CommitDraft(WMExportDraft nextDraft)
    {
        if (syncing || disposed || IsBusy) return;
        _ = RunSafeAsync(() => adapter.UpdateDraftAsync(nextDraft));
    }

    private async Task ApplyPendingEditsAsync()
    {
        if (disposed || IsBusy) return;
        applyingPending = true;
        Present(snapshot);
        try
        {
            var applied = await adapter.ApplyUnappliedEditsAsync();
            if (applied && !disposed)
                Notice?.Invoke("已应用当前调整，可以开始导出。", false);
        }
        catch (Exception ex)
        {
            if (!disposed) Notice?.Invoke(ex.Message, true);
        }
        finally
        {
            applyingPending = false;
            if (!disposed) Present(adapter.Snapshot);
        }
    }

    private async Task OnPrimaryClickedAsync()
    {
        if (disposed) return;
        if (snapshot.IsBusy)
        {
            await adapter.CancelExportAsync();
            return;
        }
        await ExecuteExportAsync(retryFailed: false);
    }

    private async Task ExecuteExportAsync(bool retryFailed)
    {
        if (disposed || IsBusy) return;
        using var cts = new CancellationTokenSource();
        runCts = cts;
        var task = RunExportCoreAsync(retryFailed, cts.Token);
        activeRun = task;
        Present(snapshot);
        try
        {
            await task;
        }
        finally
        {
            if (ReferenceEquals(runCts, cts)) runCts = null;
            if (ReferenceEquals(activeRun, task)) activeRun = null;
            if (!disposed) Present(adapter.Snapshot);
        }
    }

    internal Func<IReadOnlyList<WMExportItemResult>, Task>? RegisterOutputsAsync { get; set; }

    private async Task RunExportCoreAsync(bool retryFailed, CancellationToken cancellationToken)
    {
        try
        {
            var results = await adapter.StartExportAsync(retryFailed, cancellationToken);
            if (disposed || cancellationToken.IsCancellationRequested || results.Count == 0) return;

            var completed = results.Count(item => item.Status == WMExportItemStatus.Succeeded);
            var failed = results.Count(item => item.Status == WMExportItemStatus.Failed);
            var folder = results
                .Where(item => item.Status == WMExportItemStatus.Succeeded)
                .Select(item => adapter.ResolveContainingFolder(item.DestinationHandle))
                .FirstOrDefault(path => !string.IsNullOrWhiteSpace(path));
            if (!string.IsNullOrWhiteSpace(folder))
                lastExportFolder = folder;

            if (completed > 0 && RegisterOutputsAsync is not null) await RegisterOutputsAsync(results);

            if (completed == 0)
                Notice?.Invoke(failed > 0 ? $"导出失败，共 {failed} 张未能保存。" : "没有生成可保存的图片。", true);
            else if (failed == 0)
                Notice?.Invoke($"已成功导出 {completed} {snapshot.ItemNoun}。", false);
            else
                Notice?.Invoke($"已导出 {completed} 张，失败 {failed} 张，可点击「仅重试失败」。", true);
        }
        catch (OperationCanceledException)
        {
            if (!disposed) Notice?.Invoke("已取消导出。", false);
        }
        catch (Exception ex)
        {
            if (!disposed) Notice?.Invoke(ex.Message, true);
        }
    }

    private async Task RevealLastFolderAsync()
    {
        if (disposed || string.IsNullOrWhiteSpace(lastExportFolder)) return;
        if (!await adapter.RevealFolderAsync(lastExportFolder))
            Notice?.Invoke("无法打开导出目录。", true);
    }

    private async Task RunSafeAsync(Func<Task> action)
    {
        if (disposed) return;
        try { await action(); }
        catch (Exception ex)
        {
            if (!disposed) Notice?.Invoke(ex.Message, true);
        }
    }

    public ValueTask DisposeAsync()
    {
        if (disposed) return new ValueTask(PendingDisposal);
        disposed = true;
        adapter.Changed -= OnAdapterChanged;
        runCts?.Cancel();
        PendingDisposal = DisposeCoreAsync();
        return new ValueTask(PendingDisposal);
    }

    private async Task DisposeCoreAsync()
    {
        if (activeRun is { } pending)
            await pending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await adapter.DisposeAsync();
    }

    private sealed record FormatCard(Button Button, Border MarkBox, TextBlock MarkText, Border RecommendedTag);
    private sealed record DestinationCard(Button Button, TextBlock Subtitle, string DefaultSubtitle);
}
