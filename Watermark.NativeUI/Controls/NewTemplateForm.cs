using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>FKFinder-styled new-poster template dialog, shared by desktop and touch hosts.</summary>
public partial class NewTemplateForm : Grid, IDisposable
{
    private sealed record Option<T>(T Value, string Label) { public override string ToString() => Label; }
    private readonly Func<WMNewPosterTemplateOptions, CancellationToken, Task<WMLocalTemplateResult>> createTemplate;
    private readonly IWMPhotoPicker picker;
    private readonly CancellationTokenSource lifetime = new();
    private readonly bool touch;
    private readonly NativeSelect mode, ratio;
    private readonly NewTemplateNameField nameField;
    private TextBox name => nameField.Input;
    private readonly ToggleSwitch primary;
    private readonly StackPanel fixedOptions = new() { Spacing = 0 };
    private readonly StackPanel fields;
    private readonly Button choose, create, cancel;
    private readonly Button? close;
    private readonly NewTemplatePhotoFrame photoFrame = new() { BorderThickness = new(1) };
    private readonly Border? photoIconTile;
    private readonly PhosphorIcon? photoIcon;
    private readonly Border? photoActionChip;
    private readonly TextBlock? photoActionLabel;
    private readonly Border? photoRequirementBadge;
    private readonly TextBlock? photoRequirementText;
    private readonly Border? cardRoot;
    private readonly Border? configGroupCard;
    private readonly Border? fixedGroupCard;
    private readonly Control? fixedSectionContainer;
    private readonly PhosphorIcon? touchCloseIcon;
    private readonly List<Border> touchDividers = [];
    private readonly List<TextBlock> touchPrimaryTexts = [];
    private readonly List<TextBlock> touchSecondaryTexts = [];
    private readonly List<TextBlock> touchMutedTexts = [];
    private readonly List<(string Ratio, Button Button, Border Surface, Border Preview, TextBlock Label)> ratioChips = [];
    private readonly TextBlock selected = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = StudioTheme.InkPrimary };
    private readonly TextBlock hint = new() { FontSize = 11, Foreground = StudioTheme.InkMuted };
    private readonly TextBlock message = new() { FontSize = 12, Foreground = StudioTheme.Danger, TextWrapping = TextWrapping.Wrap };
    private readonly Border messageBox;
    private readonly StackPanel processing;
    private readonly DesktopLoadingSpinner spinner = new(14, 2, StudioTheme.InkMuted);
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch elapsed = new();
    private readonly List<Visual> visibilitySources = [];
    private IWMPhotoImportSource? source;
    private bool disposed, busy, creating;
    public bool IsBusy => !disposed && busy;
    public Task PendingAction { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public event Action<string>? Created;
    public event Action? Canceled, BusyChanged;

    public IReadOnlyList<Control> GetKeyboardOrder() =>
        close is { IsEffectivelyVisible: true }
            ? [close, name, .. mode.GetKeyboardOrder(), .. ratio.GetKeyboardOrder(), primary, choose, cancel, create]
            : [name, .. mode.GetKeyboardOrder(), .. ratio.GetKeyboardOrder(), primary, choose, cancel, create];

    public NewTemplateForm(WMNativeTemplateLibraryHost library, IWMPhotoPicker picker, bool touch = false, bool scrollBody = true)
        : this(library.Local.CreateLocalAsync, picker, touch, scrollBody) { }

    public NewTemplateForm(Func<WMNewPosterTemplateOptions, CancellationToken, Task<WMLocalTemplateResult>> createTemplate,
        IWMPhotoPicker picker, bool touch = false, bool scrollBody = true)
    {
        this.createTemplate = createTemplate;
        this.picker = picker;
        this.touch = touch;
        nameField = new(touch);
        fields = new() { Spacing = touch ? 16 : 12 };
        UseLayoutRounding = false;
        TextElement.SetFontFamily(this, StudioTheme.UiFont);
        MaxWidth = 420;

        var layout = new Grid
        {
            RowDefinitions = new(scrollBody ? "Auto,*,Auto" : "Auto,Auto,Auto"),
            VerticalAlignment = scrollBody ? VerticalAlignment.Stretch : VerticalAlignment.Top
        };
        var card = new Border
        {
            Background = touch ? Brushes.Transparent : Brushes.Transparent,
            CornerRadius = touch ? default : default,
            ClipToBounds = !touch,
            Child = layout
        };
        cardRoot = card;
        Children.Add(card);
        Id(card, "new-template-card");

        if (touch)
        {
            var titleBlock = new TextBlock { Text = "新建模板", FontSize = 22, FontWeight = FontWeight.Bold };
            var subtitleBlock = new TextBlock { Text = "配置画布尺寸与默认主图", FontSize = 12.5 };
            touchPrimaryTexts.Add(titleBlock);
            touchSecondaryTexts.Add(subtitleBlock);
            var titleCopy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { titleBlock, subtitleBlock } };

            var closeIcon = new PhosphorIcon("x") { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            touchCloseIcon = closeIcon;
            var closeCircle = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new(17),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = closeIcon
            };
            close = new Button
            {
                Content = closeCircle,
                Width = 40,
                Height = 40,
                MinWidth = 40,
                MinHeight = 40,
                Padding = default,
                BorderThickness = default,
                Background = Brushes.Transparent,
                CornerRadius = new(20),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Classes = { "color-action" }
            };
            close.Click += (_, _) => RequestCancel();
            AutomationProperties.SetName(close, "关闭新建模板");
            ToolTip.SetTip(close, "关闭新建模板");
            Id(close, "new-template-close");

            var headerGrid = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12 };
            headerGrid.Children.Add(titleCopy);
            Grid.SetColumn(close, 1);
            headerGrid.Children.Add(close);
            var header = new Border
            {
                Padding = new(16, 12, 12, 8),
                Background = Brushes.Transparent,
                BorderThickness = default,
                Child = headerGrid
            };
            layout.Children.Add(header);
            Id(header, "new-template-header");
        }

        name.Text = $"我的模板 {DateTime.Now:MM-dd}";
        name.Classes.Add("settings-inline-input");
        AutomationProperties.SetName(name, "模板名称");

        mode = new NativeSelect { TouchStyle = touch, VerticalContentAlignment = VerticalAlignment.Center };
        ratio = new NativeSelect { TouchStyle = touch, VerticalContentAlignment = VerticalAlignment.Center };
        mode.ItemsSource = new[]
        {
            new Option<WMCanvasSizingMode>(WMCanvasSizingMode.FollowPrimary, "跟随主图"),
            new Option<WMCanvasSizingMode>(WMCanvasSizingMode.Fixed, "固定比例")
        };
        mode.SelectedIndex = 0;
        ratio.ItemsSource = new[] { "1:1", "4:3", "3:4", "3:2", "2:3", "16:9", "9:16" };
        ratio.SelectedIndex = 0;
        AutomationProperties.SetName(mode, "画布策略");
        AutomationProperties.SetName(ratio, "画布比例");
        Id(mode, "new-template-select");
        Id(ratio, "new-template-select");

        primary = new ToggleSwitch
        {
            IsChecked = true,
            OnContent = "",
            OffContent = "",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(primary, "启用主图");
        Id(primary, "new-template-switch");

        if (touch)
        {
            mode.MinHeight = mode.Height = 42;
            mode.CornerRadius = new(12);
            mode.BorderThickness = new(0);
            ratio.MinHeight = ratio.Height = 42;
            ratio.CornerRadius = new(12);
            ratio.BorderThickness = new(0);

            var baseHeading = TouchSectionLabel("基本信息");
            var nameRow = TouchRow(nameField.Label, nameField);
            var modeLabel = new TextBlock { Text = "画布策略", FontSize = 14.5, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
            touchPrimaryTexts.Add(modeLabel);
            var modeRow = TouchRow(modeLabel, mode);
            configGroupCard = TouchCard(nameRow, TouchHairline(), modeRow);
            fields.Children.Add(new StackPanel { Spacing = 8, Children = { baseHeading, configGroupCard } });

            var ratioLabel = new TextBlock { Text = "画布比例", FontSize = 14.5, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
            touchPrimaryTexts.Add(ratioLabel);
            var ratioRow = TouchRow(ratioLabel, ratio);
            var ratioChipRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var preset in new[] { "1:1", "4:3", "3:4", "3:2", "2:3", "16:9", "9:16" })
            {
                var parsed = WMAspectRatio.Parse(preset)!;
                var maxDim = Math.Max(parsed.Width, parsed.Height);
                var frameW = Math.Round(18.0 * parsed.Width / maxDim);
                var frameH = Math.Round(18.0 * parsed.Height / maxDim);
                var miniRect = new Border
                {
                    Width = Math.Max(8, frameW),
                    Height = Math.Max(8, frameH),
                    CornerRadius = new(2.5),
                    BorderThickness = new(1.4),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var miniHost = new Border { Width = 20, Height = 20, Child = miniRect };
                var chipLabel = new TextBlock { Text = preset, FontSize = 12, FontWeight = FontWeight.Medium, HorizontalAlignment = HorizontalAlignment.Center };
                var chipContent = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { miniHost, chipLabel } };
                var chipSurface = new Border { CornerRadius = new(12), Padding = new(10, 8), MinWidth = 50, Child = chipContent };
                var chipBtn = new Button
                {
                    Content = chipSurface,
                    Padding = default,
                    BorderThickness = default,
                    Background = Brushes.Transparent,
                    CornerRadius = new(12),
                    MinWidth = 50,
                    MinHeight = 52,
                    Classes = { "color-action" }
                };
                AutomationProperties.SetName(chipBtn, $"比例 {preset}");
                var value = preset;
                chipBtn.Click += (_, _) => { ratio.SelectedItem = value; };
                ratioChips.Add((preset, chipBtn, chipSurface, miniRect, chipLabel));
                ratioChipRow.Children.Add(chipBtn);
            }
            var ratioChipScroll = new ScrollViewer
            {
                Content = ratioChipRow,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new(16, 2, 16, 12)
            };

            var primaryTitle = new TextBlock { Text = "启用主图", FontSize = 14.5, FontWeight = FontWeight.Medium };
            var primarySub = new TextBlock { Text = "关闭后可创建纯文字或图形海报", FontSize = 11.5 };
            touchPrimaryTexts.Add(primaryTitle);
            touchMutedTexts.Add(primarySub);
            var primaryCopy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { primaryTitle, primarySub } };
            var primaryGrid = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12, MinHeight = 56 };
            primaryGrid.Children.Add(primaryCopy);
            Grid.SetColumn(primary, 1);
            primaryGrid.Children.Add(primary);
            var primaryRow = new Border { Padding = new(16, 8), Child = primaryGrid };

            fixedOptions.Children.Add(ratioRow);
            fixedOptions.Children.Add(ratioChipScroll);
            fixedOptions.Children.Add(TouchHairline());
            fixedOptions.Children.Add(primaryRow);
            fixedGroupCard = TouchCard(fixedOptions);
            var canvasHeading = TouchSectionLabel("固定画布设置");
            var fixedSection = new StackPanel { Spacing = 8, Children = { canvasHeading, fixedGroupCard } };
            fixedSectionContainer = fixedSection;
            fields.Children.Add(fixedSection);
        }
        else
        {
            var fixedRatioRow = FKDialogChrome.CreateRow("画布比例", ratio, divider: true, labelWidth: 68);
            var fixedPrimaryRow = FKDialogChrome.CreateRow("启用主图", primary, divider: false, labelWidth: 68);
            fixedOptions.Children.Add(fixedRatioRow);
            fixedOptions.Children.Add(fixedPrimaryRow);

            var nameRow = FKDialogChrome.CreateRow(nameField.Label, nameField, divider: true, labelWidth: 68);
            var modeRow = FKDialogChrome.CreateRow("画布策略", mode, divider: false, labelWidth: 68);
            var configGroup = FKDialogChrome.CreateGroup(nameRow, modeRow);
            fields.Children.Add(configGroup);

            var fixedGroup = new Border { Classes = { "settings-group" }, Child = fixedOptions };
            fields.Children.Add(fixedGroup);
        }

        var icon = new PhosphorIcon("image-square", touch ? "light" : "regular") { Width = touch ? 26 : 24, Height = touch ? 26 : 24 };
        photoIcon = icon;
        if (!touch) TextElement.SetForeground(icon, StudioTheme.InkSecondary);
        var tile = new Border
        {
            Width = touch ? 52 : 38,
            Height = touch ? 52 : 38,
            CornerRadius = touch ? new(16) : StudioTheme.RadiusLg,
            BorderThickness = touch ? default : new(1),
            BorderBrush = touch ? Brushes.Transparent : StudioTheme.Border,
            Background = touch ? Brushes.Transparent : StudioTheme.CardSurface,
            Child = icon,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        photoIconTile = tile;
        selected.FontSize = touch ? 15 : 13;
        selected.FontWeight = FontWeight.SemiBold;
        selected.TextTrimming = TextTrimming.CharacterEllipsis;
        selected.TextWrapping = TextWrapping.NoWrap;
        selected.MaxWidth = 320;
        selected.HorizontalAlignment = hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.FontSize = touch ? 12.5 : 11;
        if (touch)
        {
            touchPrimaryTexts.Add(selected);
            touchSecondaryTexts.Add(hint);
        }
        var pickBody = new StackPanel
        {
            Spacing = touch ? 7 : 6,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { tile, selected, hint }
        };
        if (touch)
        {
            photoActionLabel = new TextBlock { Text = "从相册选择", FontSize = 12.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            photoActionChip = new Border
            {
                CornerRadius = new(14),
                Height = 28,
                Padding = new(14, 0),
                Margin = new(0, 4, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                IsHitTestVisible = false,
                Child = photoActionLabel
            };
            pickBody.Children.Add(photoActionChip);
        }
        var pickInner = new Border { Padding = new(touch ? 20 : 16), Child = pickBody };
        photoFrame.TouchStyle = touch;
        photoFrame.CornerRadius = touch ? 18 : 9;
        photoFrame.Child = pickInner;
        Id(photoFrame, "new-template-photo-frame");

        choose = new Button
        {
            Content = photoFrame,
            Height = touch ? 176 : 136,
            MinWidth = 0,
            MinHeight = 0,
            Padding = default,
            BorderThickness = default,
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            CornerRadius = touch ? new(18) : StudioTheme.RadiusLg,
            Classes = { "color-action" }
        };
        AutomationProperties.SetName(choose, "选择默认主图");
        choose.Click += (_, _) => _ = ChooseAsync();
        choose.PointerEntered += (_, _) => PaintPhoto();
        choose.PointerExited += (_, _) => PaintPhoto();
        if (touch)
        {
            var photoHeading = TouchSectionLabel("默认主图");
            photoRequirementText = new TextBlock { Text = "必选", FontSize = 11, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            photoRequirementBadge = new Border { CornerRadius = new(999), Padding = new(8, 2), VerticalAlignment = VerticalAlignment.Center, Child = photoRequirementText };
            var photoSectionRow = new Grid { ColumnDefinitions = new("*,Auto"), Margin = new(4, 0, 4, 0) };
            photoHeading.Margin = default;
            photoSectionRow.Children.Add(photoHeading);
            Grid.SetColumn(photoRequirementBadge, 1);
            photoSectionRow.Children.Add(photoRequirementBadge);
            fields.Children.Add(new StackPanel { Spacing = 8, Children = { photoSectionRow, choose } });
        }
        else
        {
            fields.Children.Add(choose);
        }
        Id(choose, "new-template-photo"); Id(pickInner, "new-template-photo-content");
        Id(tile, "new-template-photo-icon-frame"); Id(icon, "new-template-photo-icon");
        Id(selected, "new-template-photo-name"); Id(hint, "new-template-photo-hint");

        messageBox = new Border
        {
            Child = message,
            Padding = touch ? new(14, 10) : new(10, 8),
            CornerRadius = touch ? new(14) : default,
            Classes = { "dialog-status-surface", "danger" },
            IsVisible = false
        };
        fields.Children.Add(messageBox);
        Id(messageBox, "new-template-error");

        processing = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            IsVisible = false,
            HorizontalAlignment = touch ? HorizontalAlignment.Center : HorizontalAlignment.Left
        };
        spinner.VerticalAlignment = VerticalAlignment.Center;
        processing.Children.Add(spinner);
        var progressText = new TextBlock { Text = "正在创建模板…", FontSize = 12.5, Foreground = StudioTheme.InkMuted, VerticalAlignment = VerticalAlignment.Center };
        if (touch) touchMutedTexts.Add(progressText);
        processing.Children.Add(progressText);
        fields.Children.Add(processing);
        Id(processing, "new-template-progress"); Id(spinner, "new-template-spinner"); Id(progressText, "new-template-progress-text");

        var body = new Border { Child = fields, Padding = touch ? new(4, 14, 4, 16) : new(16, 14, 16, 14) };
        var scroll = new ScrollViewer
        {
            Content = body,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = scrollBody ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled
        };
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        Id(body, "new-template-body"); Id(scroll, "new-template-scroll");

        Border footer;
        if (touch)
        {
            cancel = new Button
            {
                Content = new TextBlock { Text = "取消", FontSize = 15, FontWeight = FontWeight.Medium, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                Height = 48,
                MinHeight = 48,
                CornerRadius = new(14),
                BorderThickness = default,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                IsCancel = true,
                Classes = { "color-action" }
            };
            cancel.Click += (_, _) => RequestCancel();
            AutomationProperties.SetName(cancel, "取消新建模板");

            var createLabel = new TextBlock { Text = "创建并编辑", FontSize = 15, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            create = new Button
            {
                Content = createLabel,
                Height = 48,
                MinHeight = 48,
                CornerRadius = new(14),
                BorderThickness = default,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                IsDefault = true,
                Classes = { "color-action" }
            };
            create.Click += (_, _) => _ = CreateAsync();
            AutomationProperties.SetName(create, "创建并编辑");

            var actionRow = new Grid { ColumnDefinitions = new("*,1.75*"), ColumnSpacing = 10 };
            actionRow.Children.Add(cancel);
            Grid.SetColumn(create, 1);
            actionRow.Children.Add(create);
            footer = new Border
            {
                Padding = new(4, 10, 4, 8),
                Background = Brushes.Transparent,
                BorderThickness = default,
                Child = actionRow
            };
        }
        else
        {
            cancel = FKDialogChrome.CreateActionButton("取消", "secondary", RequestCancel, isCancel: true, automationName: "取消新建模板");
            create = FKDialogChrome.CreateActionButton("创建并编辑", "primary", () => _ = CreateAsync(), isDefault: true);
            footer = FKDialogChrome.CreateFooter(cancel, create);
        }
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        Id(footer, "new-template-footer"); Id(cancel, "new-template-cancel"); Id(create, "new-template-create");

        mode.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedItem is Option<WMCanvasSizingMode> { Value: WMCanvasSizingMode.FollowPrimary })
                primary.IsChecked = true;
            Refresh();
        };
        ratio.SelectionChanged += (_, _) => RefreshRatioChips();
        name.TextChanged += (_, _) => Refresh();
        clock.Tick += (_, _) =>
        {
            if (disposed || !creating || !IsEffectivelyVisible) { SyncClock(); return; }
            spinner.Elapsed += elapsed.Elapsed;
            elapsed.Restart();
        };
        if (touch)
        {
            ActualThemeVariantChanged += (_, _) => ApplyTouchTheme();
            ApplyTouchTheme();
        }
        Refresh();
    }

    private TextBlock TouchSectionLabel(string text)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = 12.5,
            FontWeight = FontWeight.Medium,
            Margin = new(6, 0, 0, 0)
        };
        touchSecondaryTexts.Add(label);
        return label;
    }

    private Border TouchCard(params Control[] children)
    {
        var stack = new StackPanel();
        foreach (var child in children) stack.Children.Add(child);
        return new Border
        {
            CornerRadius = new(18),
            BorderThickness = default,
            BoxShadow = BoxShadows.Parse("0 1 3 0 #11000000"),
            ClipToBounds = true,
            Child = stack
        };
    }

    private Border TouchHairline()
    {
        var line = new Border { Height = 0.75, Margin = new(16, 0, 16, 0), IsHitTestVisible = false };
        touchDividers.Add(line);
        return line;
    }

    private static Border TouchRow(Control label, Control input)
    {
        var grid = new Grid { ColumnDefinitions = new("76,*"), ColumnSpacing = 12, MinHeight = 56 };
        label.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(label);
        input.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(input, 1);
        grid.Children.Add(input);
        return new Border { Padding = new(16, 7), Child = grid };
    }

    private IBrush ResolveTouchBrush(string key, string lightHex, string darkHex)
    {
        if (this.TryFindResource(key, out var found) && found is IBrush brush) return brush;
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        return new SolidColorBrush(Color.Parse(dark ? darkHex : lightHex));
    }

    private void ApplyTouchTheme()
    {
        if (!touch || disposed) return;
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var pageBg = ResolveTouchBrush("WindowBackgroundBrush", "#F5F6F8", "#111318");
        var surface = ResolveTouchBrush("SurfaceBrush", "#FFFFFF", "#1A1D23");
        var surfaceMuted = ResolveTouchBrush("SurfaceMutedBrush", "#E2E5EA", "#252932");
        var divider = ResolveTouchBrush("WorkspaceDividerBrush", "#0D000000", "#14FFFFFF");
        var textPrimary = ResolveTouchBrush("TextPrimaryBrush", "#14161A", "#F3F4F6");
        var textSecondary = ResolveTouchBrush("TextSecondaryBrush", "#6E7582", "#9CA3AF");
        var textMuted = ResolveTouchBrush("TextMutedBrush", "#9AA1AE", "#6B7280");
        var ctaBg = ResolveTouchBrush("MobilePrimaryCtaBgBrush", "#E614161A", "#EBF3F4F6");
        var ctaFg = ResolveTouchBrush("MobilePrimaryCtaFgBrush", "#FFFFFF", "#14161A");
        var accent = ResolveTouchBrush("AccentBrush", "#2563EB", "#3B82F6");
        var accentSoft = ResolveTouchBrush("AccentSoftBrush", "#142563EB", "#243B82F6");

        if (cardRoot is not null) cardRoot.Background = pageBg;
        if (configGroupCard is not null) configGroupCard.Background = surface;
        if (fixedGroupCard is not null) fixedGroupCard.Background = surface;
        foreach (var line in touchDividers) line.Background = divider;
        foreach (var label in touchPrimaryTexts) label.Foreground = textPrimary;
        foreach (var label in touchSecondaryTexts) label.Foreground = textSecondary;
        foreach (var label in touchMutedTexts) label.Foreground = textMuted;

        if (close?.Content is Border closeCircle) closeCircle.Background = surfaceMuted;
        if (touchCloseIcon is not null) TextElement.SetForeground(touchCloseIcon, textSecondary);
        mode.Background = pageBg;
        mode.Foreground = textPrimary;
        mode.Dark = dark;
        ratio.Background = pageBg;
        ratio.Foreground = textPrimary;
        ratio.Dark = dark;

        cancel.Background = surfaceMuted;
        if (cancel.Content is TextBlock cancelText) cancelText.Foreground = textPrimary;

        create.Background = ctaBg;
        if (create.Content is TextBlock createText)
            createText.Foreground = ctaFg;

        if (photoActionChip is not null) photoActionChip.Background = source is not null ? accentSoft : surfaceMuted;
        if (photoActionLabel is not null) photoActionLabel.Foreground = source is not null ? accent : textPrimary;

        RefreshRatioChips();
        PaintPhoto();
    }

    private void RefreshRatioChips()
    {
        if (!touch || ratioChips.Count == 0) return;
        var selectedRatio = ratio.SelectedItem?.ToString();
        var pageBg = ResolveTouchBrush("WindowBackgroundBrush", "#F5F6F8", "#111318");
        var accent = ResolveTouchBrush("AccentBrush", "#2563EB", "#3B82F6");
        var accentSoft = ResolveTouchBrush("AccentSoftBrush", "#142563EB", "#243B82F6");
        var textPrimary = ResolveTouchBrush("TextPrimaryBrush", "#14161A", "#F3F4F6");
        var textSecondary = ResolveTouchBrush("TextSecondaryBrush", "#6E7582", "#9CA3AF");
        foreach (var (value, _, surface, preview, label) in ratioChips)
        {
            var active = string.Equals(value, selectedRatio, StringComparison.Ordinal);
            surface.Background = active ? accentSoft : pageBg;
            preview.BorderBrush = active ? accent : textSecondary;
            label.Foreground = active ? accent : textPrimary;
            label.FontWeight = active ? FontWeight.SemiBold : FontWeight.Medium;
        }
    }

    private void Refresh()
    {
        if (disposed) return;
        var follows = mode.SelectedItem is Option<WMCanvasSizingMode> { Value: WMCanvasSizingMode.FollowPrimary };
        if (touch)
        {
            if (fixedSectionContainer is not null)
                fixedSectionContainer.IsVisible = !follows;
            selected.Text = source?.DisplayName ?? "选择默认主图";
        }
        else
        {
            if (fixedOptions.Parent is Control fixedGroup)
                fixedGroup.IsVisible = !follows;
            selected.Text = source?.DisplayName ?? (follows ? "选择默认主图（必选）" : "选择默认主图（可选）");
        }
        hint.Text = source is null ? "固定画布可创建纯文字或图形海报" : "点击可重新选择图片";
        choose.IsEnabled = cancel.IsEnabled = !busy;
        create.IsEnabled = !busy && !string.IsNullOrWhiteSpace(name.Text) && (!follows || source is not null);
        if (touch)
        {
            if (photoRequirementBadge is not null && photoRequirementText is not null)
            {
                if (source is not null)
                {
                    photoRequirementText.Text = "已选择";
                    photoRequirementBadge.Background = new SolidColorBrush(Color.Parse("#1F22C55E"));
                    photoRequirementText.Foreground = new SolidColorBrush(Color.Parse("#16A34A"));
                }
                else if (follows)
                {
                    photoRequirementText.Text = "必选";
                    photoRequirementBadge.Background = ResolveTouchBrush("AccentSoftBrush", "#142563EB", "#243B82F6");
                    photoRequirementText.Foreground = ResolveTouchBrush("AccentTextBrush", "#2563EB", "#60A5FA");
                }
                else
                {
                    photoRequirementText.Text = "可选";
                    photoRequirementBadge.Background = ResolveTouchBrush("SurfaceMutedBrush", "#E2E5EA", "#252932");
                    photoRequirementText.Foreground = ResolveTouchBrush("TextSecondaryBrush", "#6E7582", "#9CA3AF");
                }
            }
            if (photoActionLabel is not null) photoActionLabel.Text = source is not null ? "重新选择" : "从相册选择";
            if (photoActionChip is not null)
            {
                var accent = ResolveTouchBrush("AccentBrush", "#2563EB", "#3B82F6");
                var accentSoft = ResolveTouchBrush("AccentSoftBrush", "#142563EB", "#243B82F6");
                var surfaceMuted = ResolveTouchBrush("SurfaceMutedBrush", "#E2E5EA", "#252932");
                var textPrimary = ResolveTouchBrush("TextPrimaryBrush", "#14161A", "#F3F4F6");
                photoActionChip.Background = source is not null ? accentSoft : surfaceMuted;
                if (photoActionLabel is not null) photoActionLabel.Foreground = source is not null ? accent : textPrimary;
            }
        }
        processing.IsVisible = creating;
        messageBox.IsVisible = !string.IsNullOrWhiteSpace(message.Text);
        RefreshRatioChips();
        PaintPhoto();
        SyncClock();
    }

    private void PaintPhoto()
    {
        var hover = choose.IsPointerOver && choose.IsEffectivelyEnabled;
        photoFrame.HasSource = source is not null;
        photoFrame.Hovered = hover;
        if (touch)
        {
            var dark = ActualThemeVariant == ThemeVariant.Dark;
            var surface = ResolveTouchBrush("SurfaceBrush", "#FFFFFF", "#1A1D23");
            var accent = ResolveTouchBrush("AccentBrush", "#2563EB", "#3B82F6");
            var accentSoft = ResolveTouchBrush("AccentSoftBrush", "#142563EB", "#243B82F6");
            var idleStroke = new SolidColorBrush(Color.Parse(dark ? "#38FFFFFF" : "#2614161A"));
            photoFrame.Background = source is not null ? accentSoft : surface;
            photoFrame.BorderBrush = source is not null ? accent : hover ? accent : idleStroke;
            if (photoIconTile is not null)
                photoIconTile.Background = source is not null ? accent : accentSoft;
            if (photoIcon is not null)
                TextElement.SetForeground(photoIcon, source is not null ? Brushes.White : accent);
            photoFrame.InvalidateVisual();
            return;
        }
        photoFrame.Background = source is not null ? StudioTheme.AccentSoft : hover ? StudioTheme.HoverSurface : StudioTheme.DialogGroupSurface;
        photoFrame.BorderBrush = source is not null ? StudioTheme.AccentBorder : hover ? StudioTheme.Accent : StudioTheme.BorderStrong;
        photoFrame.InvalidateVisual();
    }

    private void SyncClock()
    {
        if (clock is null) return;
        var visible = IsVisible && visibilitySources.All(ancestor => ancestor.IsVisible);
        if (!disposed && creating && visible && this.IsAttachedToVisualTree())
        {
            if (!clock.IsEnabled) { elapsed.Restart(); clock.Start(); }
        }
        else
        {
            clock.Stop();
            elapsed.Reset();
            if (!creating) spinner.Elapsed = TimeSpan.Zero;
        }
    }

    private void StopClock() { clock.Stop(); elapsed.Reset(); spinner.Elapsed = TimeSpan.Zero; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        foreach (var ancestor in this.GetVisualAncestors())
        {
            visibilitySources.Add(ancestor);
            ancestor.PropertyChanged += VisibilityChanged;
        }
        SyncClock();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        foreach (var ancestor in visibilitySources) ancestor.PropertyChanged -= VisibilityChanged;
        visibilitySources.Clear();
        StopClock();
        base.OnDetachedFromVisualTree(e);
    }

    private void VisibilityChanged(object? sender, AvaloniaPropertyChangedEventArgs e) { if (e.Property == IsVisibleProperty) SyncClock(); }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == IsVisibleProperty) SyncClock(); }
    private static void Id(Control c, string id) => AutomationProperties.SetAutomationId(c, id);
}
