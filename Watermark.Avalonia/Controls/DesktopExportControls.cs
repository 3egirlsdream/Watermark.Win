using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>The desktop WMExportPanel presentation; all work stays in the workspace controller.</summary>
public sealed class DesktopExportControls : UserControl, IDisposable
{
    private static readonly IBrush Accent = Brush("#1769E0");
    private static readonly IBrush Edge = Brush("#1C26344A");
    private static readonly IBrush RunHighlight = Brush("#0E57C5");
    private static readonly IBrush CancelFill = Brush("#263448");
    private static readonly BoxShadows TransparentAccentShadow = BoxShadows.Parse("0 0 0 #001769E0");
    private static readonly BoxShadows FormatSelectionRing = BoxShadows.Parse("0 0 0 2 #121769E0");
    private readonly Dictionary<WMExportFormat, (Button Button, Border Check, Border Mark, TextBlock Text, TextBlock Subtitle)> formats = [];
    private readonly Dictionary<int, Button> sizes = [];
    private readonly Dictionary<WMExportDestinationKind, (Button Button, Border Check, TextBlock Subtitle)> destinations = [];
    private readonly TextBlock overview = Text("0 张照片", 15, Brushes.White, 700);
    private readonly TextBlock overviewDetails = Text("原尺寸 · JPEG · 质量 92", 10, Brush("#B8C3D3"));
    private readonly TextBlock badge = Text("JPEG", 9, Brush("#173A68"), 850);
    private readonly TextBlock qualityValue = Text("92", 10, Brush("#0E57C5"), 800);
    private readonly TextBlock resolutionValue = Text("原尺寸", 10, Brush("#0E57C5"), 800);
    private readonly Border qualitySection;
    private readonly Border customRow;
    private readonly Border directoryRow;
    private readonly TextBlock directory = Text("", 9, Brush("#657186"));
    private readonly Border pending;
    private readonly Button run;
    private readonly Border runSurface;
    private readonly Button retry;
    private readonly TextBlock retryText;
    private readonly Grid runContent;
    private readonly PhosphorIcon runIcon;
    private readonly PhosphorIcon cancelIcon;
    private readonly PhosphorIcon runArrow;
    private readonly TranslateTransform runLift = new();
    private readonly Cursor handCursor = new(StandardCursorType.Hand);
    private readonly Cursor blockedCursor = new(StandardCursorType.No);
    private TopLevel? desktopWindow;
    private BoxShadows runShadow = CssElevation(9, 20, Color.Parse("#3B1769E0"));
    private BoxShadows runHighlightShadow = CssElevation(11, 24, Color.Parse("#4D1769E0"));
    private BoxShadows resolutionShadow = CssElevation(3, 9, Color.Parse("#1A1C2C42"));
    private readonly Border surface;
    private readonly Border[] pixelBorders;
    private readonly Grid overviewLayout;
    private readonly TextBlock runText = Text("导出 0 张照片", 12, Brushes.White, 800);
    private readonly TextBlock hint = Text("完成后保存到设备默认图片目录", 8, Brush("#6F7B8F"));
    private readonly Border progressBox;
    private readonly ExportProgressBar progress = new() { Maximum = 1, Height = 6, Foreground = Accent };
    private readonly TextBlock progressValue = Text("0%", 8, Brush("#0E57C5"), 800);
    private readonly StackPanel results = new() { Spacing = 6 };
    private readonly ScrollViewer resultScroll;
    private readonly Grid resultArea;
    private double borderWidth = 1;
    private WMExportDraft draft = WMExportDraft.Default;
    private bool syncing, busy, transient, disposed;
    private int selected, failed;
    private bool canPng, canTiff;
    public InspectorNumericField Quality { get; }
    public NumericUpDown CustomSize { get; }
    public bool IsShowingCancel => busy;
    public event Action<WMExportDraft>? DraftChanged;
    public event Action<WMExportDestinationKind>? DestinationRequested;
    public event Action? RunOrCancelRequested;
    public event Action? RetryRequested;
    public event Action? CloseRequested;

    public DesktopExportControls()
    {
        Background = Brush("#F4F6F9"); Foreground = Brush("#172033"); UseLayoutRounding = false; ClipToBounds = true;
        FontFamily = new FontFamily("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
        overview.LetterSpacing = -.15; badge.LetterSpacing = .27;
        var body = new StackPanel { Spacing = 12 };
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var headingFrame = new Border { Child = heading, Padding = new Thickness(3, 0, 3, 1) };
        AutomationProperties.SetAutomationId(headingFrame, "desktop-export-heading");
        var title = new StackPanel(); title.Children.Add(Text("EXPORT STUDIO", 11, Brush("#7B8492"), 760));
        title.Children.Add(new NativeCssTextBlock { Text = "输出作品", FontSize = 15, FontWeight = (FontWeight)760, LineHeight = 18.75, Foreground = Brush("#182131"), Margin = new Thickness(0, 3, 0, 0) }); heading.Children.Add(title);
        var closeForeground = Brush("#1F2937");
        var closeCaption = OptionText("关闭", 12, closeForeground, 500);
        closeCaption.LineHeight = 16;
        var close = new DesktopRippleButton
        {
            Content = closeCaption, Width = 50, Height = 28, MinWidth = 0, MinHeight = 0,
            Background = Brushes.Transparent, Foreground = closeForeground, CornerRadius = new CornerRadius(4),
            BorderThickness = default, Padding = default, Cursor = handCursor,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Classes = { "workspace-toolbar-button" }
        };
        AutomationProperties.SetName(close, "关闭导出设置");
        close.Click += (_, _) => { if (!disposed) CloseRequested?.Invoke(); };
        Grid.SetColumn(close, 1); heading.Children.Add(close); body.Children.Add(headingFrame);
        var pendingCopy = new StackPanel { Spacing = 5 }; pendingCopy.Children.Add(Text("当前画面尚未应用", 13, Brush("#203148"), 700));
        pendingCopy.Children.Add(Text("先应用或取消正在编辑的效果，再导出稳定版本。", 12, Brush("#34465D")));
        pending = new Border { Child = pendingCopy, Padding = new Thickness(11), Margin = new Thickness(0, 0, 0, 12), BorderBrush = Brush("#C9D7EA"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Background = Brush("#F5F8FC"), IsVisible = false }; body.Children.Add(pending);
        AutomationProperties.SetAutomationId(pending, "desktop-export-pending");
        var sections = new StackPanel { Spacing = 10, Margin = new Thickness(10, 0, 10, 4) };
        AutomationProperties.SetAutomationId(sections, "desktop-export-body");
        var (overviewFrame, overviewContent, overviewOutline, overviewIcon) = BuildOverview();
        overviewLayout = overviewContent;
        sections.Children.Add(overviewFrame);

        var formatGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 7 };
        foreach (var (value, label, mark, subtitle) in new[] { (WMExportFormat.Jpeg8, "JPEG", "JPG", "通用 · 文件更小"), (WMExportFormat.Png16, "PNG 16", "PNG", "无损 · 保留细节"), (WMExportFormat.Tiff16, "TIFF 16", "TIF", "专业 · 后期流程") })
        {
            var markText = OptionText(mark, 8, Brush("#5B687A"), 850); markText.TextAlignment = TextAlignment.Center; markText.LetterSpacing = .32;
            var markBox = new Border { Child = markText, Width = 31, Height = 25, CornerRadius = new CornerRadius(8), Background = Brush("#E8EDF4"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            markText.VerticalAlignment = VerticalAlignment.Center;
            var copy = new StackPanel { Spacing = 2 };
            var name = OptionText(label, 11, Brush("#26364C"), 700);
            name.LineHeight = 12.65;
            var small = Text(subtitle, 8, Brush("#7D8999"));
            small.LineHeight = 10;
            if (OperatingSystem.IsWindows())
            {
                // Match the original Windows glyph baselines within the measured CSS line boxes.
                name.RenderTransform = new TranslateTransform(0, -1);
                small.RenderTransform = new TranslateTransform(0, -.5);
            }
            copy.Children.Add(name);
            copy.Children.Add(small);
            var content = new FormatCopyLayout(markBox, copy);
            var surface = new Grid(); surface.Children.Add(content); var check = Check(); check.HorizontalAlignment = HorizontalAlignment.Right; check.VerticalAlignment = VerticalAlignment.Top; check.Margin = new Thickness(-2, -3, -2, 0);
            check.IsVisible = true;
            check.Opacity = 0;
            check.RenderTransform = new ScaleTransform(.72, .72);
            surface.Children.Add(check);
            var button = Command(label, surface, 93, 13, "export-option");
            button.Classes.Add("export-format");
            button.Padding = new Thickness(9, 10); button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.BorderThickness = new Thickness(1);
            button.SizeChanged += (_, _) => UpdateContentHeight();
            button.PropertyChanged += (_, change) =>
            {
                if (change.Property == BorderThicknessProperty || change.Property == PaddingProperty) UpdateContentHeight();
            };
            void UpdateContentHeight()
            {
                var inset = button.Padding.Top + button.Padding.Bottom + button.BorderThickness.Top + button.BorderThickness.Bottom;
                content.Height = Math.Max(0, button.Bounds.Height - inset);
            }
            button.Click += (_, _) => { if (value == WMExportFormat.Jpeg8 || value == WMExportFormat.Png16 && canPng || value == WMExportFormat.Tiff16 && canTiff) Change(draft with { Format = value }); };
            var frame = new Border { Child = button, CornerRadius = new CornerRadius(13), Background = Brushes.Transparent, RenderTransform = new TranslateTransform() };
            RenderOptions.SetRequiresFullOpacityHandling(frame, true);
            Grid.SetColumn(frame, formats.Count); formatGrid.Children.Add(frame); formats[value] = (button, check, markBox, markText, small);
        }
        var formatSection = Section("文件格式", "选择兼容性或高精度工作流", formatGrid);
        sections.Children.Add(formatSection);
        var qualityNumber = new NativeNumberInput(wholeNumbers: false, updateWhileTyping: true)
        {
            ClipValueToMinMax = true,
            FontFamily = NativeCssSystemFonts.Resolve(FontFamily, FontWeight.Normal),
            Foreground = Brush("#253247"),
            Classes = { "export-quality-value" }
        };
        Quality = new InspectorNumericField(qualityNumber, "JPEG 图片质量", 92, 60, 100, 1, value => Change(draft with { Quality = (int)Math.Round(value) }),
            () => { }, () => { }, () => { }, showLabel: false, useContinuousRail: true);
        qualityNumber.Margin = new Thickness(9, 0);
        qualityNumber.Height = qualityNumber.MinHeight = 28;
        qualityNumber.HorizontalContentAlignment = HorizontalAlignment.Right;
        Quality.NumberFrame.ClearValue(Border.BorderBrushProperty);
        Quality.NumberFrame.Classes.Add("export-quality-frame");
        var qualityBody = new StackPanel { Spacing = 0 }; qualityBody.Children.Add(Quality);
        var scale = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") }; scale.Children.Add(Text("更小文件", 8, Brush("#929CAB"))); var best = Text("最佳画质", 8, Brush("#929CAB")); best.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(best, 1); scale.Children.Add(best); qualityBody.Children.Add(scale);
        qualitySection = Section("图片质量", "更高质量会生成更大的文件", qualityBody, qualityValue); sections.Children.Add(qualitySection);
        ((StackPanel)qualitySection.Child!).Spacing = 8;
        var resolutionGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), ColumnSpacing = 4 };
        foreach (var (edge, label, subtitle) in new[] { (0, "原尺寸", "不缩放"), (1920, "1920", "屏幕"), (3840, "3840", "4K"), (-1, "自定义", "精确像素") })
        {
            var copy = new StackPanel { Spacing = 2 }; var strong = OptionText(label, 10, Brush("#657186"), 700); strong.TextAlignment = TextAlignment.Center; copy.Children.Add(strong);
            var small = Text(subtitle, 8, Brush("#8B96A6")); small.TextAlignment = TextAlignment.Center; copy.Children.Add(small);
            var button = Command(label, copy, 50, 10, "export-option"); button.Cursor = handCursor; button.Padding = new Thickness(3, 6); button.Click += (_, _) => Change(draft with { MaximumLongEdge = edge == 0 ? null : edge });
            var frame = new Border { Child = button, CornerRadius = new CornerRadius(10) }; Grid.SetColumn(frame, sizes.Count); resolutionGrid.Children.Add(frame); sizes[edge] = button;
        }
        var sizeBody = new StackPanel { Spacing = 12 }; sizeBody.Children.Add(new Border { Child = resolutionGrid, Padding = new Thickness(4), CornerRadius = new CornerRadius(13), Background = Brush("#F0F3F7") });
        var customSize = new NativeNumberInput(wholeNumbers: true)
        {
            Minimum = 320, Maximum = 16384, Increment = 1, Value = 4096,
            MinWidth = 0, Width = 70, Margin = new Thickness(8, 0), Height = 16.5, MinHeight = 0,
            FontSize = 11, FontWeight = (FontWeight)750, FontFamily = NativeCssSystemFonts.Resolve(FontFamily, (FontWeight)750),
            Foreground = Brush("#25354A"), FormatString = "0", BorderThickness = default, Background = Brushes.Transparent,
            Padding = default, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Right, Classes = { "inspector-value", "export-size-value" }
        };
        CustomSize = customSize;
        AutomationProperties.SetName(customSize, "最长边像素");
        customSize.ValueChanged += (_, _) => { if (customSize.Value is { } value) Change(draft with { CustomMaximumLongEdge = (int)value }); };
        var number = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") }; number.Children.Add(CustomSize); var suffix = Text("px", 9, Brush("#8490A0")); suffix.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(suffix, 1); number.Children.Add(suffix);
        var custom = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Background = Brushes.Transparent };
        var customLabel = OptionText("最长边像素", 10, Brush("#526075"), 700);
        customLabel.VerticalAlignment = VerticalAlignment.Center;
        custom.Children.Add(customLabel);
        AutomationProperties.SetLabeledBy(customSize, customLabel);
        custom.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left || e.Source is not Visual source ||
                source == customSize || customSize.IsVisualAncestorOf(source)) return;
            e.Handled = customSize.FocusEditor(NavigationMethod.Pointer);
        }, RoutingStrategies.Bubble);
        var customNumberFrame = new Border { Child = number, MinHeight = 38, Background = Brush("#F2F5F9"), BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(0, 0, 9, 0), HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(customNumberFrame, 1);
        custom.Children.Add(customNumberFrame);
        AutomationProperties.SetAutomationId(customNumberFrame, "desktop-export-custom-number");
        customRow = new Border { Child = custom, BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 11, 0, 0), IsVisible = false }; sizeBody.Children.Add(customRow);
        var sizeSection = Section("输出尺寸", "按照片最长边等比缩放", sizeBody, resolutionValue);
        sections.Children.Add(sizeSection);
        var destinationGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 7 };
        foreach (var (value, label, icon, subtitle) in new[] { (WMExportDestinationKind.PlatformDefault, "默认目录", "folder-open", "快速保存"), (WMExportDestinationKind.SystemPicker, "选择位置", "magnifying-glass", "点击选择文件夹") })
        {
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("25,*,18"), ColumnSpacing = 8 };
            var destinationIcon = Icon(icon, 24, Brush("#657186"));
            destinationIcon.HorizontalAlignment = HorizontalAlignment.Left;
            content.Children.Add(destinationIcon);
            var copy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            copy.Children.Add(OptionText(label, 10, Brush("#2C3B50"), 700));
            var small = Text(subtitle, 8, Brush("#8490A0"));
            copy.Children.Add(small);
            Grid.SetColumn(copy, 1);
            content.Children.Add(copy);
            var check = Check();
            check.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(check, 2);
            content.Children.Add(check);
            var button = Command(label, content, 58, 13, "export-option"); button.Cursor = handCursor; button.Padding = new Thickness(9, 8); button.HorizontalContentAlignment = HorizontalAlignment.Stretch; button.Click += (_, _) => { if (!disposed) DestinationRequested?.Invoke(value); };
            button.BorderThickness = new Thickness(1);
            Grid.SetColumn(button, destinations.Count); destinationGrid.Children.Add(button); destinations[value] = (button, check, small);
        }
        var destinationBody = new StackPanel { Spacing = 12 }; destinationBody.Children.Add(destinationGrid);
        var directoryContent = new Grid { ColumnDefinitions = new ColumnDefinitions("18,*"), ColumnSpacing = 7 }; var directoryIcon = Icon("folder-open", 24, Accent); directoryIcon.HorizontalAlignment = HorizontalAlignment.Left; directoryContent.Children.Add(directoryIcon); directory.TextTrimming = TextTrimming.CharacterEllipsis; directory.TextWrapping = TextWrapping.NoWrap; directory.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(directory, 1); directoryContent.Children.Add(directory);
        directoryRow = new Border { Child = directoryContent, MinHeight = 34, Padding = new Thickness(9, 6), Background = Brush("#F4F7FB"), BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), IsVisible = false }; destinationBody.Children.Add(directoryRow);
        AutomationProperties.SetAutomationId(directoryRow, "desktop-export-directory");
        var destinationSection = Section("保存位置", "决定每次导出后的保存方式", destinationBody);
        sections.Children.Add(destinationSection);
        var retryForeground = Brush("#0E57C5");
        retryText = Text("仅重试失败的 0 张", 11, retryForeground, 750);
        retryText.FontFamily = NativeCssSystemFonts.Resolve(FontFamily, retryText.FontWeight);
        retryText.VerticalAlignment = VerticalAlignment.Center;
        var retryContent = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { Icon("arrows-clockwise", 24, retryForeground, disabledForeground: retryForeground), retryText }
        };
        retry = Command(retryText.Text!, retryContent, 46, 13, "desktop-browser-outline");
        retry.Classes.Add("export-retry");
        retry.Background = Brush("#EAF2FF");
        retry.Cursor = new Cursor(StandardCursorType.Hand);
        retry.IsVisible = false;
        RenderOptions.SetRequiresFullOpacityHandling(retry, true);
        retry.Click += (_, _) => { if (!disposed && !busy && failed > 0) RetryRequested?.Invoke(); }; sections.Children.Add(retry);
        var progressLabel = Text("正在生成照片", 10, Brush("#172033"), 700);
        progressLabel.FontFamily = NativeCssSystemFonts.Resolve(FontFamily, progressLabel.FontWeight);
        progressLabel.HorizontalAlignment = HorizontalAlignment.Left;
        progressValue.FontFamily = NativeCssSystemFonts.Resolve(FontFamily, progressValue.FontWeight);
        progressValue.VerticalAlignment = VerticalAlignment.Top;
        var progressHeading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        progressHeading.Children.Add(progressLabel);
        Grid.SetColumn(progressValue, 1);
        progressHeading.Children.Add(progressValue);
        var progressContent = new StackPanel { Spacing = 9, Children = { progressHeading, progress } };
        progressBox = new Border { Child = progressContent, Padding = new Thickness(12), Background = Brush("#EDF4FF"), BorderBrush = Brush("#1F1769E0"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), IsVisible = false }; sections.Children.Add(progressBox);
        AutomationProperties.SetAutomationId(progressBox, "desktop-export-progress");
        resultScroll = new ExportResultScrollViewer
        {
            Content = results,
            MaxHeight = 144,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            AllowAutoHide = false,
            Classes = { "desktop-webview-scroll", "export-result-scroll" },
            FocusAdorner = null
        };
        AutomationProperties.SetName(resultScroll, "导出结果");
        var resultOutline = new DesktopAccountFocusOutline
        {
            Name = "ExportResultsFocusOutline", Margin = new Thickness(-2), IsHitTestVisible = false, IsVisible = false
        };
        resultScroll.Classes.CollectionChanged += (_, _) => resultOutline.IsVisible = resultScroll.Classes.Contains(":focus-visible");
        resultArea = new Grid { IsVisible = false, Children = { resultScroll, resultOutline } };
        sections.Children.Add(resultArea);
        var footer = new StackPanel { Spacing = 7 };
        runContent = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*,24"), ColumnSpacing = 10 };
        runIcon = Icon("export", 24, Brushes.White, Brushes.White);
        runContent.Children.Add(runIcon);
        cancelIcon = Icon("stop-circle", 24, Brushes.White);
        runText.FontFamily = NativeCssSystemFonts.Resolve(FontFamily, runText.FontWeight);
        runText.LineHeight = 16;
        runText.TextAlignment = TextAlignment.Center;
        runText.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(runText, 1);
        runContent.Children.Add(runText);
        runArrow = Icon("arrow-right", 24, Brushes.White, Brushes.White);
        Grid.SetColumn(runArrow, 2);
        runContent.Children.Add(runArrow);
        run = Command("导出 0 张照片", runContent, 54, 15, "export-primary");
        run.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        run.Padding = new Thickness(15, 0);
        run.Background = Accent;
        run.Foreground = Brushes.White;
        run.FocusAdorner = null;
        run.Click += (_, _) => { if (!disposed && (busy || selected > 0 && !transient && Available(draft.Format))) RunOrCancelRequested?.Invoke(); };
        runSurface = new Border { Child = run, CornerRadius = new CornerRadius(15), Background = Accent, RenderTransform = runLift };
        RenderOptions.SetRequiresFullOpacityHandling(runSurface, true);
        footer.Children.Add(runSurface);
        hint.TextAlignment = TextAlignment.Center; footer.Children.Add(hint);
        var footerFrame = new Border { Child = footer, Padding = new Thickness(10, 20, 10, 11), Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Absolute), EndPoint = new RelativePoint(0, 16, RelativeUnit.Absolute), GradientStops = [new(Color.Parse("#00F6F8FB"), 0), new(Color.Parse("#F6F8FB"), 1)] } };
        AutomationProperties.SetAutomationId(footerFrame, "desktop-export-actions");
        var footerSpace = new FooterSpace(footerFrame);
        var panelBody = new StackPanel(); panelBody.Children.Add(sections); panelBody.Children.Add(footerSpace);
        var panel = new Border { Child = panelBody, Margin = new Thickness(0, 4, 0, 0), Background = Brush("#F6F8FB"), BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), ClipToBounds = true };
        pixelBorders = [panel, pending, overviewOutline, overviewIcon, formatSection, qualitySection, sizeSection, destinationSection,
            Quality.NumberFrame, customNumberFrame, directoryRow, progressBox];
        AutomationProperties.SetAutomationId(panel, "desktop-export-panel"); body.Children.Add(panel);
        var scroll = new ScrollViewer
        {
            Content = new Border
            {
                Child = body, Padding = new Thickness(14, 14, 12, 18),
                Focusable = true, IsTabStop = false, FocusAdorner = null
            },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, AllowAutoHide = false,
            IsTabStop = false,
            Classes = { "desktop-thin-scroll", "export-outer-scroll" }
        };
        AutomationProperties.SetAutomationId(scroll, "desktop-export-scroll");
        var layout = new ExportLayout(scroll, resultScroll, footerFrame, footerSpace, panel);
        surface = new Border { BorderBrush = Brush("#1A1F2937"), BorderThickness = new Thickness(1, 0, 0, 0), Child = layout };
        Content = surface;
        Quality.GotFocus += (_, _) => layout.RevealAboveFooter(Quality);
        customSize.GotFocus += (_, _) => layout.RevealAboveFooter(custom);
        PropertyChanged += (_, change) =>
        {
            if (change.Property != IsVisibleProperty || IsVisible) return;
            layout.ResetScroll();
        };
        foreach (var button in formats.Values.Select(item => item.Button).Concat(sizes.Values).Concat(destinations.Values.Select(item => item.Button)).Append(run))
        {
            button.PropertyChanged += (_, change) => { if (change.Property == IsPointerOverProperty || change.Property == IsEnabledProperty) RefreshInteractionStyles(); };
            button.Classes.CollectionChanged += (_, _) => RefreshInteractionStyles();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!OperatingSystem.IsWindows() || TopLevel.GetTopLevel(this) is not { } window
            || window.TryGetPlatformHandle()?.HandleDescriptor != "HWND")
            return;

        desktopWindow = window;
        window.ScalingChanged += UpdateElevations;
        UpdateElevations(window, EventArgs.Empty);
        const uint getClientAreaAnimation = 0x1042;
        if (SystemParametersInfo(getClientAreaAnimation, 0, out var enabled, 0) == 0 || enabled == 0)
            return;

        var duration = TimeSpan.FromMilliseconds(140);
        var ease = new SplineEasing(.25, .1, .25, 1);
        var fieldDuration = TimeSpan.FromMilliseconds(100);
        Quality.NumberFrame.Transitions =
        [
            new BrushTransition { Property = Border.BorderBrushProperty, Duration = fieldDuration, Easing = ease },
            new BoxShadowsTransition { Property = Border.BoxShadowProperty, Duration = fieldDuration, Easing = ease }
        ];
        runSurface.Transitions =
        [
            new BrushTransition { Property = Border.BackgroundProperty, Duration = duration, Easing = ease },
            new BoxShadowsTransition { Property = Border.BoxShadowProperty, Duration = duration, Easing = ease }
        ];
        runLift.Transitions = [new DoubleTransition { Property = TranslateTransform.YProperty, Duration = duration, Easing = ease }];
        var checkDuration = TimeSpan.FromMilliseconds(130);
        foreach (var (button, check, _, _, _) in formats.Values)
        {
            button.Classes.Add("export-animate");
            var frame = (Border)button.Parent!;
            if (frame.BoxShadow.Count == 0)
                frame.BoxShadow = TransparentAccentShadow;
            frame.Transitions = [new BoxShadowsTransition { Property = Border.BoxShadowProperty, Duration = duration, Easing = ease }];
            ((TranslateTransform)frame.RenderTransform!).Transitions =
                [new DoubleTransition { Property = TranslateTransform.YProperty, Duration = duration, Easing = ease }];
            check.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = checkDuration, Easing = ease }];
            ((ScaleTransform)check.RenderTransform!).Transitions =
            [
                new DoubleTransition { Property = ScaleTransform.ScaleXProperty, Duration = checkDuration, Easing = ease },
                new DoubleTransition { Property = ScaleTransform.ScaleYProperty, Duration = checkDuration, Easing = ease }
            ];
        }
        RefreshInteractionStyles();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (desktopWindow is { } window)
            window.ScalingChanged -= UpdateElevations;
        desktopWindow = null;
        Quality.NumberFrame.Transitions = null;
        runSurface.Transitions = null;
        runLift.Transitions = null;
        foreach (var (button, check, _, _, _) in formats.Values)
        {
            button.Classes.Remove("export-animate");
            var frame = (Border)button.Parent!;
            frame.Transitions = null;
            ((TranslateTransform)frame.RenderTransform!).Transitions = null;
            check.Transitions = null;
            ((ScaleTransform)check.RenderTransform!).Transitions = null;
        }
        UpdateElevations(null, EventArgs.Empty);
        base.OnDetachedFromVisualTree(e);
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern int SystemParametersInfo(uint action, uint param, out int value, uint flags);

    private (Border Frame, Grid Content, Border Outline, Border IconFrame) BuildOverview()
    {
        var radius = new CornerRadius(17);
        var layout = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("42,*,Auto"), ColumnSpacing = 11,
            Margin = new Thickness(14, 13), ClipToBounds = true
        };
        var iconTint = Brush("#1CFFFFFF");
        var iconFrame = new Border
        {
            Child = Icon("images", 24, Brush("#7FB1FF")),
            Width = 42, Height = 42, Background = iconTint, BackgroundSizing = BackgroundSizing.OuterBorderEdge,
            BorderBrush = iconTint, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13), VerticalAlignment = VerticalAlignment.Center
        };
        layout.Children.Add(iconFrame);
        var copy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(Text("本次输出", 10, Brush("#9DAABD"), 700));
        copy.Children.Add(overview);
        overviewDetails.TextTrimming = TextTrimming.CharacterEllipsis;
        overviewDetails.TextWrapping = TextWrapping.NoWrap;
        copy.Children.Add(overviewDetails);
        Grid.SetColumn(copy, 1);
        layout.Children.Add(copy);
        var format = new Border
        {
            Child = badge, Padding = new Thickness(8, 6), Background = Brushes.White,
            CornerRadius = new CornerRadius(999), VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(format, 2);
        layout.Children.Add(format);
        AutomationProperties.SetAutomationId(format, "desktop-export-format-badge");

        var gradient = new LinearGradientBrush
        {
            GradientStops = [new(Color.Parse("#111C2C"), 0), new(Color.Parse("#17283D"), 1)]
        };
        var glow = new RadialGradientBrush
        {
            GradientStops = [new(Color.Parse("#474491FF"), 0), new(Color.Parse("#004491FF"), 1)]
        };
        var glowLayer = new Border { Background = glow, CornerRadius = radius, IsHitTestVisible = false };
        var outline = new Border { BorderBrush = Brush("#14FFFFFF"), BorderThickness = new Thickness(1), CornerRadius = radius, IsHitTestVisible = false };
        glowLayer.SizeChanged += (_, _) => UpdateGradients();
        outline.PropertyChanged += (_, change) =>
        {
            if (change.Property == Border.BorderThicknessProperty) UpdateGradients();
        };

        void UpdateGradients()
        {
            var border = outline.BorderThickness.Left;
            // CSS positions gradients inside the border and paints them underneath it.
            var width = Math.Max(0, glowLayer.Bounds.Width - 2 * border);
            var height = Math.Max(0, glowLayer.Bounds.Height - 2 * border);
            // CSS 135deg keeps a 45-degree vector even in a wide overview card.
            gradient.StartPoint = new RelativePoint(border + (width - height) / 4, border + (height - width) / 4, RelativeUnit.Absolute);
            gradient.EndPoint = new RelativePoint(border + (3 * width + height) / 4, border + (3 * height + width) / 4, RelativeUnit.Absolute);
            glow.Center = glow.GradientOrigin = new RelativePoint(border + width * .92, border + height * .08, RelativeUnit.Absolute);
            var glowRadius = Math.Sqrt(Math.Pow(width * .92, 2) + Math.Pow(height * .92, 2)) * .34;
            glow.RadiusX = glow.RadiusY = new RelativeScalar(glowRadius, RelativeUnit.Absolute);
        }
        var surface = new Grid
        {
            Children =
            {
                new Border { Background = gradient, CornerRadius = radius, IsHitTestVisible = false },
                glowLayer,
                outline,
                layout
            }
        };
        var frame = new Border
        {
            Child = surface, MinHeight = 82, CornerRadius = radius,
            BoxShadow = CssElevation(12, 26, Color.Parse("#21142234"))
        };
        AutomationProperties.SetAutomationId(frame, "desktop-export-overview");
        return (frame, layout, outline, iconFrame);
    }

    private void Change(WMExportDraft next) { if (disposed || syncing || next == draft) return; draft = next; DraftChanged?.Invoke(next); }
    private bool Available(WMExportFormat format) => format == WMExportFormat.Jpeg8 || format == WMExportFormat.Png16 && canPng || format == WMExportFormat.Tiff16 && canTiff;
    public void Present(WMWorkspaceState state, bool canExportPng16, bool canExportTiff16)
    {
        if (disposed) return; syncing = true;
        try
        {
            draft = state.ExportTool.Draft; canPng = canExportPng16; canTiff = canExportTiff16; busy = state.ExportTool.IsBusy; transient = state.HasTransientEdits;
            selected = state.Media.Count(item => item.IsSelected); failed = state.GetRetryableExportMediaIds().Count;
            var label = draft.Format switch { WMExportFormat.Png16 => "PNG 16", WMExportFormat.Tiff16 => "TIFF 16", _ => "JPEG" };
            var size = draft.MaximumLongEdge is null or 0 ? "原尺寸" : $"{(draft.MaximumLongEdge == -1 ? draft.CustomMaximumLongEdge : draft.MaximumLongEdge)}px";
            overview.Text = $"{selected} 张照片"; badge.Text = label; overviewDetails.Text = $"{size} · {label}" + (draft.Format == WMExportFormat.Jpeg8 ? $" · 质量 {draft.Quality}" : " · 16 位");
            qualityValue.Text = draft.Quality.ToString(); resolutionValue.Text = size; Quality.SetValue(draft.Quality); CustomSize.Value = draft.CustomMaximumLongEdge;
            qualitySection.IsVisible = draft.Format == WMExportFormat.Jpeg8; customRow.IsVisible = draft.MaximumLongEdge == -1; pending.IsVisible = transient;
            foreach (var (format, view) in formats)
            {
                var chosen = format == draft.Format;
                var enabled = Available(format);
                StyleChoice(view.Button, chosen);
                view.Check.Opacity = chosen ? 1 : 0;
                var scale = (ScaleTransform)view.Check.RenderTransform!;
                scale.ScaleX = scale.ScaleY = chosen ? 1 : .72;
                view.Mark.Background = chosen ? Accent : Brush("#E8EDF4");
                view.Text.Foreground = chosen ? Brushes.White : Brush("#5B687A");
                var frame = (Border)view.Button.Parent!;
                frame.BoxShadow = chosen ? FormatSelectionRing : frame.Transitions is null ? default : TransparentAccentShadow;
                view.Button.IsEnabled = enabled;
                frame.Opacity = enabled ? 1 : .45;
                frame.Cursor = enabled ? handCursor : blockedCursor;
                ToolTip.SetTip(frame, enabled ? null : format == WMExportFormat.Png16 ? "当前设备不支持 16 位 PNG" : "当前设备不支持 16 位 TIFF");
                view.Subtitle.Text = !enabled ? "当前设备不可用" : format switch { WMExportFormat.Png16 => "无损 · 保留细节", WMExportFormat.Tiff16 => "专业 · 后期流程", _ => "通用 · 文件更小" };
            }
            foreach (var (edge, button) in sizes)
            {
                var chosen = edge == (draft.MaximumLongEdge ?? 0);
                if (button.Content is StackPanel copy) { ((TextBlock)copy.Children[0]).Foreground = Brush(chosen ? "#0E57C5" : "#657186"); ((TextBlock)copy.Children[1]).Foreground = Brush(chosen ? "#6689B9" : "#8B96A6"); }
                if (button.Parent is Border frame) frame.BoxShadow = chosen ? resolutionShadow : default;
            }
            foreach (var (destination, view) in destinations)
            {
                var chosen = destination == draft.Destination; StyleChoice(view.Button, chosen); view.Check.IsVisible = chosen; view.Button.BorderBrush = Brush(chosen ? "#801769E0" : "#001769E0");
                if (view.Button.Content is Grid content && content.Children[0] is PhosphorIcon image) TextElement.SetForeground(image, chosen ? Accent : Brush("#657186"));
            }
            destinations[WMExportDestinationKind.SystemPicker].Subtitle.Text = string.IsNullOrWhiteSpace(draft.DestinationDirectory) ? "点击选择文件夹" : "已选择文件夹";
            directoryRow.IsVisible = draft.Destination == WMExportDestinationKind.SystemPicker && !string.IsNullOrWhiteSpace(draft.DestinationDirectory); directory.Text = draft.DestinationDirectory; ToolTip.SetTip(directoryRow, draft.DestinationDirectory);
            retry.IsVisible = failed > 0;
            retry.IsEnabled = !busy;
            retry.Opacity = busy ? .5 : 1;
            var retryLabel = $"仅重试失败的 {failed} 张";
            retryText.Text = retryLabel;
            AutomationProperties.SetName(retry, retryLabel);
            progressBox.IsVisible = busy; progress.Value = Math.Clamp(state.ActiveJob.Progress / 100, 0, 1); progressValue.Text = progress.Value.ToString("P0");
            resultArea.IsVisible = state.ExportTool.Results.Count > 0;
            results.Children.Clear(); foreach (var item in state.ExportTool.Results)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*"), ColumnSpacing = 8 };
                var resultForeground = Brush("#172033");
                row.Children.Add(Icon(item.Status == WMExportItemStatus.Succeeded ? "check-circle" : "warning-circle", 24, resultForeground));
                var fileName = item.SuggestedFileName;
                if (item.Status == WMExportItemStatus.Succeeded && item.DestinationHandle is { Length: > 0 } path
                    && Path.IsPathFullyQualified(path) && Path.GetFileName(path) is { Length: > 0 } savedFileName)
                    fileName = savedFileName;
                var copy = new StackPanel();
                var name = Text(fileName, 10, resultForeground, 700);
                name.FontFamily = NativeCssSystemFonts.Resolve(FontFamily, name.FontWeight);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.TextWrapping = TextWrapping.NoWrap;
                copy.Children.Add(name);
                var detail = Text(item.ErrorMessage ?? "已保存", 9, Brush("#6F7B8F"));
                detail.TextTrimming = TextTrimming.CharacterEllipsis;
                detail.TextWrapping = TextWrapping.NoWrap;
                copy.Children.Add(detail);
                Grid.SetColumn(copy, 1);
                row.Children.Add(copy);
                var frame = new Border { Child = row, Padding = new Thickness(9), Background = Brushes.White,
                    BackgroundSizing = BackgroundSizing.OuterBorderEdge, BorderBrush = Edge, BorderThickness = new Thickness(borderWidth), CornerRadius = new CornerRadius(12) };
                AutomationProperties.SetAutomationId(frame, "desktop-export-result-" + results.Children.Count); results.Children.Add(frame);
            }
            runText.Text = busy ? "取消导出" : $"导出 {selected} 张照片";
            // Retain the desktop automation action name while the visible label and
            // accessible help describe the current selection, as in WMExportPanel.
            AutomationProperties.SetName(run, busy ? "取消导出" : "导出选中图片"); AutomationProperties.SetHelpText(run, runText.Text);
            var leadingIcon = busy ? cancelIcon : runIcon;
            if (runContent.Children[0] != leadingIcon)
                runContent.Children[0] = leadingIcon;
            if (busy) runContent.Children.Remove(runArrow); else if (runArrow.Parent is null) runContent.Children.Add(runArrow);
            runContent.ColumnDefinitions = new ColumnDefinitions(busy ? "24,*" : "24,*,24");
            run.IsEnabled = busy
                ? state.ActiveJob.Kind != WMWorkspaceJobKind.Export || state.ActiveJob.CanCancel
                : selected > 0 && !transient && Available(draft.Format);
            runSurface.Opacity = run.IsEnabled ? 1 : .42;
            hint.IsVisible = !busy; hint.Text = draft.Destination == WMExportDestinationKind.PlatformDefault ? "完成后保存到设备默认图片目录" : string.IsNullOrWhiteSpace(draft.DestinationDirectory) ? "请先选择保存文件夹" : "完成后保存到已选文件夹";
            RefreshInteractionStyles();
        }
        finally { syncing = false; }
    }

    private static double ExportPageStep(double viewportHeight) => viewportHeight * .875;

    private static void ScrollWithKey(ScrollViewer scroll, KeyEventArgs e)
    {
        if (e.Handled || scroll.ScrollBarMaximum.Y <= 0) return;
        var pageStep = ExportPageStep(scroll.Viewport.Height);
        var offset = scroll.Offset;
        var viewportFocused = scroll.IsFocused || scroll.Content is Control { IsFocused: true };
        double? position = (e.Key, e.KeyModifiers) switch
        {
            (Key.Up, KeyModifiers.None) => offset.Y - 40,
            (Key.Down, KeyModifiers.None) => offset.Y + 40,
            (Key.PageUp, KeyModifiers.None) => offset.Y - pageStep,
            (Key.PageDown, KeyModifiers.None) => offset.Y + pageStep,
            (Key.Home, KeyModifiers.None) => 0,
            (Key.End, KeyModifiers.None) => scroll.ScrollBarMaximum.Y,
            (Key.Space, KeyModifiers.None) when viewportFocused => offset.Y + pageStep,
            (Key.Space, KeyModifiers.Shift) when viewportFocused => offset.Y - pageStep,
            _ => null
        };
        if (position is not { } y) return;
        scroll.SetCurrentValue(ScrollViewer.OffsetProperty, new Vector(offset.X, y));
        e.Handled = true;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var scale = LayoutHelper.GetLayoutScale(this);
        // CSS one-DIP borders round down while keeping at least one device pixel.
        var width = Math.Max(1, Math.Floor(scale)) / scale;
        if (borderWidth != width)
        {
            borderWidth = width;
            var border = new Thickness(width);
            surface.BorderThickness = new Thickness(width, 0, 0, 0);
            customRow.BorderThickness = new Thickness(0, width, 0, 0);
            foreach (var frame in pixelBorders) frame.BorderThickness = border;
            foreach (Border row in results.Children) row.BorderThickness = border;
            foreach (var format in formats.Values) format.Button.BorderThickness = border;
            foreach (var destination in destinations.Values) destination.Button.BorderThickness = border;
            overviewLayout.Margin = new Thickness(13 + width, 12 + width);
            Quality.Number.Margin = new Thickness(8 + width, 0);
            Quality.Number.Height = Quality.Number.MinHeight = 30 - 2 * width;
        }
        return base.MeasureOverride(availableSize);
    }

    private sealed class ExportResultScrollViewer() : DevicePixelScrollViewer(11, MidpointRounding.ToNegativeInfinity)
    {
        protected override void OnScrollChanged(ScrollChangedEventArgs e)
        {
            Focusable = ScrollBarMaximum.Y > 0;
            base.OnScrollChanged(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (IsFocused) ScrollWithKey(this, e);
            if (!e.Handled) base.OnKeyDown(e);
        }
    }

    private sealed class ExportProgressBar : ProgressBar
    {
        private static readonly IBrush Track = Brush("#EFEFEF");
        private static readonly IPen TrackBorder = new Pen(Brush("#7F757575"));

        static ExportProgressBar() => AffectsRender<ExportProgressBar>(ValueProperty, ForegroundProperty);

        public override void Render(DrawingContext context)
        {
            var track = new Rect(0, Bounds.Height / 4, Bounds.Width, Bounds.Height / 2);
            var radius = track.Height / 2;
            context.DrawRectangle(Track, null, track, radius, radius);
            using var clip = context.PushClip(new RoundedRect(track, radius));

            // The WebView track truncates the fill to whole device pixels.
            var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            var pixels = Math.Floor(track.Width * scale * Value);
            if (pixels > 0)
            {
                var filled = new Rect(track.X, track.Y, Math.Max(2, pixels) / scale, track.Height);
                context.DrawRectangle(Foreground, null, filled);
            }

            // The same translucent outline crosses the filled and empty portions.
            var border = track.Deflate(.5);
            context.DrawRectangle(null, TrackBorder, border, radius - .5, radius - .5);
        }
    }
    public void Dispose() { disposed = true; Quality.Dispose(); }

    private void RefreshInteractionStyles()
    {
        if (disposed) return;
        static bool Highlighted(Button button) => button.IsEnabled && (button.IsPointerOver || button.Classes.Contains(":focus-visible"));
        foreach (var (format, view) in formats)
        {
            var chosen = format == draft.Format; var highlight = Highlighted(view.Button);
            view.Button.BorderBrush = Brush(chosen ? "#9E1769E0" : highlight ? "#571769E0" : "#001769E0");
            var frame = (Border)view.Button.Parent!;
            ((TranslateTransform)frame.RenderTransform!).Y = highlight ? -1 : 0;
        }
        foreach (var (edge, button) in sizes)
            button.Background = edge == (draft.MaximumLongEdge ?? 0) ? Brushes.White : Highlighted(button) ? Brush("#9EFFFFFF") : Brushes.Transparent;
        foreach (var (destination, view) in destinations)
            view.Button.BorderBrush = Brush(destination == draft.Destination ? "#801769E0" : Highlighted(view.Button) ? "#471769E0" : "#001769E0");
        var highlighted = Highlighted(run);
        // The cancel state overrides keyboard focus colors, while pointer hover takes precedence.
        var blueHighlight = run.IsEnabled && (run.IsPointerOver || !busy && highlighted);
        run.Background = blueHighlight ? RunHighlight : busy ? CancelFill : Accent;
        runSurface.Background = run.Background;
        // Avalonia interpolates between shadows with equal counts. A fully transparent
        // shadow lets the visible elevation fade in and out of the cancel state.
        var noShadow = runSurface.Transitions is null ? default : TransparentAccentShadow;
        runSurface.BoxShadow = blueHighlight ? runHighlightShadow : run.IsEnabled && !busy ? runShadow : noShadow;
        runSurface.Cursor = run.IsEnabled ? handCursor : blockedCursor;
        runLift.Y = highlighted && !run.Classes.Contains(":pressed") ? -1 : 0;
    }

    private void UpdateElevations(object? sender, EventArgs e)
    {
        // Skia applies this box-shadow offset after the Win32 compositor's DPI transform.
        var scale = desktopWindow?.RenderScaling ?? 1;
        runShadow = CssElevation(9 * scale, 20, Color.Parse("#3B1769E0"));
        runHighlightShadow = CssElevation(11 * scale, 24, Color.Parse("#4D1769E0"));
        resolutionShadow = CssElevation(3 * scale, 9, Color.Parse("#1A1C2C42"));
        if (sizes.TryGetValue(draft.MaximumLongEdge ?? 0, out var size) && size.Parent is Border selectedSize)
            selectedSize.BoxShadow = resolutionShadow;
        RefreshInteractionStyles();
    }

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));

    private static BoxShadows CssElevation(double offset, double cssBlur, Color color) => new(new BoxShadow
    {
        OffsetY = offset,
        // CSS uses half the blur radius as sigma. Match that sigma in Avalonia's Skia backend.
        Blur = (cssBlur / 2 - .5) / .288675,
        Color = color
    });

    private static TextBlock Text(string text, double size, IBrush color, int weight = 400) => new NativeCssTextBlock { Text = text, FontSize = size, LineHeight = size * 1.5, Foreground = color, FontWeight = (FontWeight)weight, TextWrapping = TextWrapping.Wrap };
    private TextBlock OptionText(string text, double size, IBrush color, int weight)
    {
        var label = Text(text, size, color, weight);
        label.FontFamily = NativeCssSystemFonts.Resolve(FontFamily, label.FontWeight);
        return label;
    }

    private static PhosphorIcon Icon(string name, double size, IBrush color, IBrush? disabledForeground = null)
    {
        var icon = new PhosphorIcon(name)
        {
            Width = size,
            Height = size,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            DisabledForeground = disabledForeground
        };
        TextElement.SetForeground(icon, color);
        return icon;
    }
    private static Border Check() => new() { Child = Icon("check", 11, Brushes.White, Brushes.White), Width = 17, Height = 17, Background = Accent, CornerRadius = new CornerRadius(999), VerticalAlignment = VerticalAlignment.Center, IsVisible = false, IsHitTestVisible = false };
    private static Button Command(string name, object content, double height, double radius, string styleClass = "color-action")
    {
        var button = new Button { Content = content, MinWidth = 0, MinHeight = height, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(radius), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Classes = { styleClass } }; AutomationProperties.SetName(button, name); return button;
    }
    private static void StyleChoice(Button button, bool selected) { button.Background = Brush(selected ? "#EEF5FF" : "#F6F8FB"); button.BorderBrush = Brush(selected ? "#9E1769E0" : "#001769E0"); }
    private static Border Section(string title, string subtitle, Control content, TextBlock? output = null)
    {
        var layout = new StackPanel { Spacing = 12 }; var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") }; var copy = new StackPanel { Spacing = 2 }; var name = Text(title, 12, Brush("#172033"), 700); name.LineHeight = 15; copy.Children.Add(name); copy.Children.Add(Text(subtitle, 9, Brush("#6F7B8F"))); heading.Children.Add(copy);
        if (output is not null) { output.TextAlignment = TextAlignment.Center; var pill = new Border { Child = output, MinWidth = 44, Padding = new Thickness(8, 5), Background = Brush("#E8F1FF"), CornerRadius = new CornerRadius(999), VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(pill, 1); heading.Children.Add(pill); }
        layout.Children.Add(heading); layout.Children.Add(content); var section = new Border { Child = layout, Padding = new Thickness(13), Background = Brushes.White, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(17) };
        AutomationProperties.SetAutomationId(section, "desktop-export-" + title); return section;
    }
    private sealed class FormatCopyLayout : Panel
    {
        private readonly Control mark, copy;
        public FormatCopyLayout(Control mark, Control copy) { this.mark = mark; this.copy = copy; Children.Add(mark); Children.Add(copy); }
        protected override Size MeasureOverride(Size availableSize)
        {
            mark.Measure(availableSize); copy.Measure(availableSize);
            return new Size(Math.Max(mark.DesiredSize.Width, copy.DesiredSize.Width), mark.DesiredSize.Height + 7 + copy.DesiredSize.Height);
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            var extra = Math.Max(0, finalSize.Height - mark.DesiredSize.Height - 7 - copy.DesiredSize.Height) / 2;
            mark.Arrange(new Rect(0, 0, finalSize.Width, mark.DesiredSize.Height));
            copy.Arrange(new Rect(0, mark.DesiredSize.Height + 7 + extra, finalSize.Width, copy.DesiredSize.Height)); return finalSize;
        }
    }
    private sealed class FooterSpace(Control footer) : Control
    {
        protected override Size MeasureOverride(Size availableSize) { footer.Measure(availableSize); return footer.DesiredSize; }
    }
    private sealed class ExportScrollbar
    {
        private const double ScrollbarHoldStepsPerSecond = 20;
        private const double ScrollbarSnapBackWidths = 8;
        private static readonly TimeSpan ArrowScrollDuration = TimeSpan.FromMilliseconds(200);
        private static readonly TimeSpan TrackPageDuration = TimeSpan.FromMilliseconds(100);
        private static readonly TimeSpan ResultPageDuration = TimeSpan.FromMilliseconds(160);
        private static readonly TimeSpan ResultPageRepeatDelay = TimeSpan.FromMilliseconds(80);
        private static readonly TimeSpan ResultPageResumeDelay = TimeSpan.FromMilliseconds(50);
        private static readonly TimeSpan ScrollbarHoldDelay = TimeSpan.FromMilliseconds(250);
        private static readonly SplineEasing ScrollbarScrollEasing = new() { X1 = .42, Y1 = 0, X2 = .58, Y2 = 1 };
        private readonly ScrollViewer scroll;
        private readonly TimeSpan pageDuration;
        private readonly bool repeatTrackPages;
        private ScrollBar? verticalScrollBar;
        private Thumb? hoveredThumb;
        private Point? scrollbarPointer;
        private double? scrollbarScrollTarget;
        private long scrollbarScrollGeneration;
        private bool writingScrollbarOffset;
        private ScrollbarPress? scrollbarPress;
        private ScrollbarThumbDrag? scrollbarThumbDrag;

        private sealed record ScrollbarThumbDrag(Track Track, Thumb Thumb, IPointer Pointer, double OriginalOffset, double GrabOffset);

        private sealed class ScrollbarPress(RepeatButton button, IPointer pointer, double velocity, long pressedAt, Track? track = null)
        {
            public RepeatButton Button { get; } = button;
            public IPointer Pointer { get; } = pointer;
            public double Velocity { get; } = velocity;
            public Track? Track { get; } = track;
            public bool Clicked { get; set; }
            public bool FramePending { get; set; }
            public bool Ready { get; set; }
            public IDisposable? Delay { get; set; }
            public long StartAfter { get; } = pressedAt + (long)(ScrollbarHoldDelay.TotalSeconds * Stopwatch.Frequency);
            public long? InsideSince { get; set; } = pressedAt;
            public long? LastStep { get; set; }
            public TimeSpan? TrackFrameInterval { get; set; }
            public TimeSpan? LastTrackFrame { get; set; }
        }

        public ExportScrollbar(ExportLayout owner, ScrollViewer scroll, bool repeatTrackPages = false)
        {
            this.scroll = scroll;
            this.repeatTrackPages = repeatTrackPages;
            pageDuration = repeatTrackPages ? ResultPageDuration : TrackPageDuration;
            scroll.TemplateApplied += (_, e) =>
            {
                CancelInput();
                if (verticalScrollBar is not null) verticalScrollBar.PointerExited -= LeaveScrollbar;
                ClearScrollbarHover();
                verticalScrollBar = e.NameScope.Find<ScrollBar>("PART_VerticalScrollBar");
                if (verticalScrollBar is not null) verticalScrollBar.PointerExited += LeaveScrollbar;
                if (!repeatTrackPages) UpdateOuterWidth();
                UpdatePageStep();
            };
            scroll.ScrollChanged += (_, e) =>
            {
                if (e.Source == scroll && e.ViewportDelta.Y != 0) UpdatePageStep();
            };
            scroll.PropertyChanged += (_, e) =>
            {
                if (e.Property == ScrollViewer.OffsetProperty && !writingScrollbarOffset &&
                    (scrollbarScrollTarget.HasValue || scrollbarPress is not null))
                    InterruptScrollbarScroll();
            };
            owner.LayoutUpdated += (_, _) =>
            {
                if (scrollbarPointer.HasValue) UpdateThumbHover();
            };
            owner.AddHandler(PointerMovedEvent, OnScrollbarMove, RoutingStrategies.Tunnel, handledEventsToo: true);
            owner.AddHandler(PointerPressedEvent, OnScrollbarPress, RoutingStrategies.Tunnel, handledEventsToo: true);
            owner.AddHandler(PointerReleasedEvent, OnScrollbarRelease, RoutingStrategies.Tunnel, handledEventsToo: true);
            owner.AddHandler(PointerCaptureLostEvent, (_, e) =>
            {
                if (scrollbarPress?.Pointer == e.Pointer) EndScrollbarPress();
                if (scrollbarThumbDrag?.Pointer == e.Pointer) EndScrollbarThumbDrag();
            }, RoutingStrategies.Bubble, handledEventsToo: true);
        }

        public void UpdateOuterWidth() =>
            DevicePixelScrollViewer.SetVerticalScrollbarWidth(scroll, verticalScrollBar, 10, MidpointRounding.AwayFromZero);

        private void UpdatePageStep()
        {
            if (verticalScrollBar is not null) verticalScrollBar.LargeChange = ExportPageStep(scroll.Viewport.Height);
        }

        private void TrackScrollbarPointer(PointerEventArgs e)
        {
            scrollbarPointer = null;
            if (verticalScrollBar is { IsEffectivelyVisible: true } bar && e.Pointer.Type == PointerType.Mouse)
            {
                var position = e.GetPosition(bar);
                if (new Rect(bar.Bounds.Size).Contains(position)) scrollbarPointer = position;
            }
            UpdateThumbHover();
        }

        private void LeaveScrollbar(object? sender, PointerEventArgs e)
        {
            // Moving the thumb can change the hit-test target while a track press still owns the pointer.
            if (scrollbarPress?.Pointer == e.Pointer) TrackScrollbarPointer(e);
            else ClearScrollbarHover();
            UpdateScrollbarHold();
        }

        private void ClearScrollbarHover()
        {
            scrollbarPointer = null;
            UpdateThumbHover();
        }

        private void UpdateThumbHover()
        {
            // Layout can move the thumb under a stationary mouse after a track click.
            var underPointer = scrollbarThumbDrag?.Thumb;
            if (underPointer is null && scrollbarPointer is { } point && verticalScrollBar is { } bar)
            {
                var thumb = bar.GetVisualDescendants().OfType<Thumb>().FirstOrDefault();
                if (thumb is { IsEffectivelyVisible: true } && thumb.TranslatePoint(default, bar) is { } origin &&
                    new Rect(origin, thumb.Bounds.Size).Contains(point))
                    underPointer = thumb;
            }
            if (underPointer == hoveredThumb) return;
            hoveredThumb?.Classes.Remove("export-scroll-hover");
            hoveredThumb = underPointer;
            hoveredThumb?.Classes.Add("export-scroll-hover");
        }

        private int ArrowDirection(RepeatButton button) => button.TemplatedParent == verticalScrollBar
            ? button.Name switch { "PART_LineUpButton" => -1, "PART_LineDownButton" => 1, _ => 0 }
            : 0;

        private void OnScrollbarPress(object? sender, PointerPressedEventArgs e)
        {
            TrackScrollbarPointer(e);
            if (e.Pointer.Type != PointerType.Mouse ||
                e.GetCurrentPoint(scroll).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
                return;

            var source = e.Source as Visual;
            if (OperatingSystem.IsWindows() && source?.FindAncestorOfType<Thumb>(includeSelf: true) is { } thumb &&
                thumb.FindAncestorOfType<Track>() is { } track && track.Thumb == thumb && CanDragThumb(track, thumb))
            {
                BeginScrollbarThumbDrag(track, thumb, e, centerThumb: false);
                return;
            }

            var button = source?.FindAncestorOfType<RepeatButton>(includeSelf: true);
            if (button is not null && TryStartTrackPress(button, e))
                return;

            var direction = button is not null ? ArrowDirection(button) : 0;
            if (button is not null && verticalScrollBar is { } bar && direction != 0)
            {
                EndScrollbarPress();
                scrollbarPress = new ScrollbarPress(button, e.Pointer, direction * bar.SmallChange * ScrollbarHoldStepsPerSecond,
                    Stopwatch.GetTimestamp());
            }
            else InterruptScrollbarScroll();
        }

        private void OnScrollbarRelease(object? sender, PointerReleasedEventArgs e)
        {
            TrackScrollbarPointer(e);
            if (scrollbarThumbDrag?.Pointer == e.Pointer && e.InitialPressMouseButton == MouseButton.Left)
            {
                EndScrollbarThumbDrag(releaseCapture: true);
                e.Handled = true;
                return;
            }
            if (scrollbarPress is not { } press || press.Pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left)
                return;

            if (press.LastStep is { } last)
                AdvanceHeldScrollbar(press, last, Stopwatch.GetTimestamp());
            EndScrollbarPress(releaseCapture: press.Track is not null);
            if (press.Track is not null) e.Handled = true;
        }

        private bool TryStartTrackPress(RepeatButton button, PointerPressedEventArgs e)
        {
            if (verticalScrollBar is not { } bar || button.FindAncestorOfType<Track>() is not { Thumb: { } thumb } track ||
                (track.IncreaseButton != button && track.DecreaseButton != button) || !CanDragThumb(track, thumb))
                return false;

            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                BeginScrollbarThumbDrag(track, thumb, e, centerThumb: true);
                return true;
            }

            if (!OperatingSystem.IsWindows()) return false;
            InterruptScrollbarScroll();
            e.Handled = true;
            e.PreventGestureRecognition();
            var page = button == track.IncreaseButton ? bar.LargeChange : -bar.LargeChange;
            e.Pointer.Capture(button);
            var press = new ScrollbarPress(button, e.Pointer, page * ScrollbarHoldStepsPerSecond, Stopwatch.GetTimestamp(), track);
            scrollbarPress = press;
            ScrollBy(page, pageDuration, press);
            return true;
        }

        private bool CanDragThumb(Track track, Thumb thumb) =>
            track.TemplatedParent == verticalScrollBar && scroll.ScrollBarMaximum.Y > 0 && track.Bounds.Height > thumb.Bounds.Height;

        private void BeginScrollbarThumbDrag(Track track, Thumb thumb, PointerPressedEventArgs e, bool centerThumb)
        {
            InterruptScrollbarScroll();
            e.Handled = true;
            e.PreventGestureRecognition();
            var grabOffset = centerThumb ? thumb.Bounds.Height / 2 : e.GetPosition(thumb).Y;
            e.Pointer.Capture(thumb);
            scrollbarThumbDrag = new ScrollbarThumbDrag(track, thumb, e.Pointer, scroll.Offset.Y, grabOffset);
            if (centerThumb) UpdateScrollbarThumbDrag(scrollbarThumbDrag, e.GetPosition(track));
            UpdateThumbHover();
        }

        private void OnScrollbarMove(object? sender, PointerEventArgs e)
        {
            TrackScrollbarPointer(e);
            UpdateScrollbarHold();
            if (scrollbarThumbDrag is not { } drag || drag.Pointer != e.Pointer) return;
            UpdateScrollbarThumbDrag(drag, e.GetPosition(drag.Track));
            e.Handled = true;
        }

        private void UpdateScrollbarThumbDrag(ScrollbarThumbDrag drag, Point position)
        {
            var (track, thumb, _, originalOffset, grabOffset) = drag;
            if (track.Bounds.Height <= thumb.Bounds.Height) return;
            var margin = track.Bounds.Width * ScrollbarSnapBackWidths;
            // Keep the grab point anchored to the pointer even if a move is clamped to an end of the track.
            var target = position.X < -margin || position.X > track.Bounds.Width + margin
                ? originalOffset : TrackOffsetAt(track, position.Y - grabOffset);
            SetScrollbarOffset(Math.Clamp(target, 0, scroll.ScrollBarMaximum.Y));
        }

        private static double TrackOffsetAt(Track track, double y) =>
            (track.IsDirectionReversed ? track.Minimum : track.Maximum) + track.ValueFromDistance(0, y);

        private void EndScrollbarThumbDrag(bool releaseCapture = false)
        {
            if (scrollbarThumbDrag is not { } drag) return;
            scrollbarThumbDrag = null;
            if (releaseCapture && drag.Pointer.Captured == drag.Thumb)
                drag.Pointer.Capture(null);
            UpdateThumbHover();
        }

        public void OnScrollArrowClick(RepeatButton button, RoutedEventArgs e)
        {
            var direction = ArrowDirection(button);
            if (direction == 0) return;
            var press = scrollbarPress?.Button == button ? scrollbarPress : null;
            if (press is { Clicked: true })
            {
                // The native repeat clicks still drive pressed feedback. The held offset is advanced per frame.
                e.Handled = true;
                return;
            }
            if (verticalScrollBar is not { } bar ||
                !OperatingSystem.IsWindows() || TopLevel.GetTopLevel(scroll) is not { } window ||
                window.TryGetPlatformHandle()?.HandleDescriptor != "HWND")
            {
                if (press is not null) EndScrollbarPress();
                return;
            }

            e.Handled = true;
            if (press is not null) press.Clicked = true;
            ScrollBy(direction * bar.SmallChange, ArrowScrollDuration, press);
        }

        private void ScrollBy(double distance, TimeSpan duration, ScrollbarPress? press)
        {
            var start = scroll.Offset.Y;
            var target = Math.Clamp((scrollbarScrollTarget ?? start) + distance, 0, scroll.ScrollBarMaximum.Y);
            if (target == scrollbarScrollTarget) return;
            if (target == start)
            {
                CancelScrollbarScroll();
                return;
            }

            if (repeatTrackPages)
                duration *= Math.Sqrt(Math.Min(1, Math.Abs((target - start) / distance)));
            var generation = ++scrollbarScrollGeneration;
            var startTime = Stopwatch.GetTimestamp();
            TimeSpan? previousFrame = null;
            var trackFrameIntervals = !repeatTrackPages && press is { Track: not null } ? new List<TimeSpan>() : null;
            if (TopLevel.GetTopLevel(scroll) is { } host && host.TryGetPlatformHandle()?.HandleDescriptor == "HWND" &&
                SystemParametersInfo(0x1042, 0, out var animations, 0) != 0 && animations != 0)
            {
                scrollbarScrollTarget = target;
                host.RequestAnimationFrame(frame => Advance(host, frame));
            }
            else
            {
                CancelScrollbarScroll();
                SetScrollbarOffset(target);
            }
            if (press is not null)
                ScheduleScrollbarHold(press, ScrollbarHoldDelay);

            void Advance(TopLevel window, TimeSpan frame)
            {
                if (generation != scrollbarScrollGeneration) return;
                if (!scroll.IsEffectivelyVisible || TopLevel.GetTopLevel(scroll) != window)
                {
                    CancelScrollbarScroll();
                    return;
                }
                if (trackFrameIntervals is not null)
                {
                    if (previousFrame is { } previous && frame > previous)
                        trackFrameIntervals.Add(frame - previous);
                    previousFrame = frame;
                }
                var progress = Math.Min(1, Stopwatch.GetElapsedTime(startTime) / duration);
                SetScrollbarOffset(start + (target - start) * ScrollbarScrollEasing.Ease(progress));
                if (progress < 1)
                {
                    window.RequestAnimationFrame(next => Advance(window, next));
                    return;
                }
                if (press is not null && trackFrameIntervals is { Count: > 0 })
                {
                    // The median is insensitive to either a missed render or an unusually short callback interval.
                    trackFrameIntervals.Sort();
                    press.TrackFrameInterval = trackFrameIntervals[trackFrameIntervals.Count / 2];
                }
                CancelScrollbarScroll();
            }
        }

        private void ScheduleScrollbarHold(ScrollbarPress press, TimeSpan delay) =>
            press.Delay = DispatcherTimer.RunOnce(() =>
            {
                if (scrollbarPress != press) return;
                press.Delay = null;
                press.Ready = true;
                UpdateScrollbarHold();
            }, delay);

        private void UpdateScrollbarHold()
        {
            if (scrollbarPress is not { } press) return;
            if (!scroll.IsEffectivelyVisible || !scroll.IsEffectivelyEnabled)
            {
                InterruptScrollbarScroll();
                return;
            }
            var now = Stopwatch.GetTimestamp();
            if (scrollbarPointer is not { } point || verticalScrollBar is not { } bar || !IsInsideHeldPart(press, bar, point))
            {
                if (press.LastStep is { } last) AdvanceHeldScrollbar(press, last, now);
                press.LastStep = null;
                press.LastTrackFrame = null;
                press.InsideSince = null;
                return;
            }

            var enteredTrackSegment = press.InsideSince is null;
            press.InsideSince ??= now;
            if (!press.Ready) return;
            var ownsPress = press.Track is null ? press.Button.IsPressed : press.Pointer.Captured == press.Button;
            if (!ownsPress || TopLevel.GetTopLevel(scroll) is not { } window)
            {
                EndScrollbarPress(releaseCapture: true);
                return;
            }
            if (repeatTrackPages && press.Track is not null)
            {
                // The custom result scrollbar repeats whole pages while the pointer is on the pressed track segment.
                if (press.Delay is null && CanAdvanceHeldScrollbar(press))
                {
                    if (!enteredTrackSegment) ScrollBy(Math.Sign(press.Velocity) * bar.LargeChange, pageDuration, null);
                    ScheduleScrollbarHold(press, enteredTrackSegment ? ResultPageResumeDelay : ResultPageRepeatDelay);
                }
                return;
            }

            if (press.FramePending) return;
            if (scrollbarScrollTarget is { } target)
            {
                CancelScrollbarScroll();
                SetScrollbarOffset(target);
            }
            if (!CanAdvanceHeldScrollbar(press))
            {
                press.LastStep = null;
                press.LastTrackFrame = null;
                return;
            }
            if (press.Track is null) press.LastStep ??= Math.Max(press.InsideSince.Value, press.StartAfter);
            press.FramePending = true;
            window.RequestAnimationFrame(frame =>
            {
                press.FramePending = false;
                if (scrollbarPress != press) return;
                if (press.Track is not null) AdvanceHeldTrack(press, frame);
                else if (press.LastStep is { } last) AdvanceHeldScrollbar(press, last, Stopwatch.GetTimestamp());
                UpdateScrollbarHold();
            });
        }

        private bool IsInsideHeldPart(ScrollbarPress press, ScrollBar bar, Point position)
        {
            Control part = !repeatTrackPages && press.Track is { } track ? track : press.Button;
            return part.TranslatePoint(default, bar) is { } origin && new Rect(origin, part.Bounds.Size).Contains(position);
        }

        private void AdvanceHeldTrack(ScrollbarPress press, TimeSpan frame)
        {
            var interval = press.TrackFrameInterval.GetValueOrDefault();
            var elapsed = press.LastTrackFrame is { } previous ? frame - previous : interval;
            // Some input-driven callbacks arrive between display frames. Keep their elapsed time for the next frame.
            if (elapsed < interval * .9) return;
            press.LastTrackFrame = frame;
            if (elapsed <= TimeSpan.Zero || scrollbarPointer is not { } point || verticalScrollBar is not { } bar ||
                !IsInsideHeldPart(press, bar, point) || !TryGetTrackBoundary(press, out var boundary))
                return;

            var secondsToBoundary = (boundary - scroll.Offset.Y) / press.Velocity;
            if (secondsToBoundary <= 0) return;
            if (interval > TimeSpan.Zero && elapsed > interval * 1.5)
            {
                // A delayed callback can span several frames. Stop at the first one that would reach the pointer.
                var framesToBoundary = Math.Ceiling(secondsToBoundary / interval.TotalSeconds);
                if (elapsed / interval > framesToBoundary) elapsed = interval * framesToBoundary;
            }
            MoveScrollbar(press.Velocity * elapsed.TotalSeconds);
        }

        private void AdvanceHeldScrollbar(ScrollbarPress press, long previous, long now)
        {
            if (now <= previous || !CanAdvanceHeldScrollbar(press)) return;
            press.LastStep = now;
            MoveScrollbar(press.Velocity * Stopwatch.GetElapsedTime(previous, now).TotalSeconds);
        }

        private void MoveScrollbar(double distance) =>
            SetScrollbarOffset(Math.Clamp(scroll.Offset.Y + distance, 0, scroll.ScrollBarMaximum.Y));

        private bool CanAdvanceHeldScrollbar(ScrollbarPress press)
        {
            var forward = press.Velocity > 0;
            var current = scroll.Offset.Y;
            var edge = forward ? scroll.ScrollBarMaximum.Y : 0;
            if (current == edge) return false;
            return press.Track is null ||
                (TryGetTrackBoundary(press, out var boundary) && (forward ? current < boundary : current > boundary));
        }

        private bool TryGetTrackBoundary(ScrollbarPress press, out double boundary)
        {
            boundary = 0;
            if (press.Track is not { Thumb: { } thumb } track || scrollbarPointer is not { } point ||
                verticalScrollBar?.TranslatePoint(point, track) is not { } position)
                return false;

            // Composited track hit testing uses whole device pixels. The forward segment includes its first pixel.
            var scale = !repeatTrackPages ? (TopLevel.GetTopLevel(scroll)?.RenderScaling ?? 1) : 0;
            var edgeY = scale > 0 ? (Math.Floor(position.Y * scale) + 1) / scale : position.Y;
            boundary = TrackOffsetAt(track, edgeY - (press.Velocity > 0 ? thumb.Bounds.Height : 0));
            return true;
        }

        private void SetScrollbarOffset(double y)
        {
            writingScrollbarOffset = true;
            try { scroll.SetCurrentValue(ScrollViewer.OffsetProperty, new Vector(scroll.Offset.X, y)); }
            finally { writingScrollbarOffset = false; }
        }

        private void CancelScrollbarScroll()
        {
            ++scrollbarScrollGeneration;
            scrollbarScrollTarget = null;
        }

        private void EndScrollbarPress(bool releaseCapture = false)
        {
            if (scrollbarPress is not { } press) return;
            scrollbarPress = null;
            press.Delay?.Dispose();
            if (releaseCapture && press.Pointer.Captured is Visual target &&
                (target == press.Button || press.Button.IsVisualAncestorOf(target)))
                press.Pointer.Capture(null);
        }

        private void InterruptScrollbarScroll()
        {
            CancelScrollbarScroll();
            EndScrollbarPress(releaseCapture: true);
        }

        public void CancelInput(bool clearHover = false)
        {
            EndScrollbarThumbDrag(releaseCapture: true);
            InterruptScrollbarScroll();
            if (clearHover) ClearScrollbarHover();
        }
    }

    private sealed class ExportLayout : Panel
    {
        private readonly ScrollViewer scroll, resultScroll;
        private readonly Control footer, footerSpace;
        private readonly Border panel;
        private readonly ExportScrollbar outerScrollbar;
        private readonly ExportScrollbar? resultScrollbar;


        static ExportLayout()
        {
            // Handle the export arrow at the source, before ScrollBar's immediate click handler.
            Button.ClickEvent.AddClassHandler<RepeatButton>(static (button, e) =>
            {
                if (e.Source == button && button.TemplatedParent is ScrollBar &&
                    (button.Name is "PART_LineUpButton" or "PART_LineDownButton") &&
                    button.FindAncestorOfType<ExportLayout>() is { } layout)
                    layout.outerScrollbar.OnScrollArrowClick(button, e);
            });
        }

        public ExportLayout(ScrollViewer scroll, ScrollViewer resultScroll, Control footer, Control footerSpace, Border panel)
        {
            this.scroll = scroll; this.resultScroll = resultScroll; this.footer = footer; this.footerSpace = footerSpace; this.panel = panel;
            Children.Add(scroll); Children.Add(footer);
            outerScrollbar = new ExportScrollbar(this, scroll);
            if (OperatingSystem.IsWindows()) resultScrollbar = new ExportScrollbar(this, resultScroll, repeatTrackPages: true);
            scroll.ScrollChanged += (_, _) => InvalidateArrange();

            AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Source is not Visual source || IsNumericInput(source)) return;
                if (IsResultInput(source))
                {
                    if (resultScrollbar is null || !resultScroll.IsFocused) return;
                    ScrollWithKey(resultScroll, e);
                }
                else ScrollWithKey(scroll, e);

                if (e.Handled) CancelScrollbarInput();
            }, RoutingStrategies.Tunnel);
            if (OperatingSystem.IsWindows())
                AddHandler(PointerWheelChangedEvent, ScrollWithWheel, RoutingStrategies.Tunnel);
        }

        private void CancelScrollbarInput(bool clearHover = false)
        {
            outerScrollbar.CancelInput(clearHover);
            resultScrollbar?.CancelInput(clearHover);
        }

        public void ResetScroll()
        {
            CancelScrollbarInput(clearHover: true);
            scroll.ScrollToHome();
            resultScroll.ScrollToHome();
        }


        private bool IsResultInput(Visual source) => source == resultScroll || resultScroll.IsVisualAncestorOf(source);

        private static bool IsNumericInput(Visual source) => source.GetSelfAndVisualAncestors().Any(element =>
            element is NativeNumberInput { IsKeyboardFocusWithin: true } or Slider { IsKeyboardFocusWithin: true });

        private void ScrollWithWheel(object? sender, PointerWheelEventArgs e)
        {
            if (e.Delta.Y == 0 || e.KeyModifiers != KeyModifiers.None || e.Source is not Visual source || IsNumericInput(source))
                return;

            CancelScrollbarInput();
            // A standard Win32 wheel notch scrolls 100 CSS pixels for the default three lines.
            var lines = SystemParametersInfo(0x0068, 0, out var configured, 0) != 0 ? configured : 3;
            // A notch that reaches the result list's boundary stays in that list. The next notch can scroll the sidebar.
            if (!IsResultInput(source) || !TryScroll(resultScroll))
                TryScroll(scroll);
            e.Handled = true;

            bool TryScroll(ScrollViewer target)
            {
                var step = lines == -1 ? ExportPageStep(target.Viewport.Height) : lines * (100d / 3);
                var offset = target.Offset;
                var next = Math.Clamp(offset.Y - e.Delta.Y * step, 0, target.ScrollBarMaximum.Y);
                if (next == offset.Y) return false;
                target.SetCurrentValue(ScrollViewer.OffsetProperty, new Vector(offset.X, next));
                return true;
            }
        }

        public void RevealAboveFooter(Control field)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!field.IsEffectivelyVisible || !field.IsKeyboardFocusWithin ||
                    field.TranslatePoint(new Point(0, field.Bounds.Height), this) is not { } bottom)
                    return;
                var overlap = bottom.Y - footer.Bounds.Top;
                if (overlap > 0)
                    scroll.Offset += new Vector(0, overlap);
            }, DispatcherPriority.Loaded);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            CancelScrollbarInput(clearHover: true);
            base.OnDetachedFromVisualTree(e);
        }
        protected override Size MeasureOverride(Size availableSize)
        {
            outerScrollbar.UpdateOuterWidth();
            scroll.Measure(availableSize); return scroll.DesiredSize;
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            scroll.Arrange(new Rect(finalSize));
            var natural = footerSpace.TranslatePoint(default, this) ?? default; var panelTop = panel.TranslatePoint(default, this)?.Y ?? 0;
            var border = panel.BorderThickness.Top;
            var clipTop = panelTop + border;
            var radius = panel.CornerRadius.TopLeft - border;
            var top = Math.Max(clipTop, Math.Min(natural.Y, finalSize.Height - 18 - footer.DesiredSize.Height));
            footer.Arrange(new Rect(natural.X, top, footerSpace.Bounds.Width, footer.DesiredSize.Height));
            footer.Clip = new RectangleGeometry(new Rect(0, clipTop - top, footerSpace.Bounds.Width, Math.Max(0, panel.Bounds.Height - 2 * border)), radius, radius);
            return finalSize;
        }
    }
}
