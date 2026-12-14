using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;
using static Watermark.Avalonia.Controls.DesktopColorTypography;

namespace Watermark.Avalonia.Controls;

/// <summary>Capture One-inspired light-studio desktop color inspector with 4 dedicated tool tabs.</summary>
public sealed class ColorGradeControls : UserControl
{
    private enum ToolTab { Tone, Color, Curves, Style }

    private sealed record Section(
        string Key,
        ToolTab Tab,
        Border Container,
        Button Toggle,
        Border Body,
        PhosphorIcon Caret,
        Border ModifiedDot,
        Button? ResetButton);

    private sealed record TabEntry(Button Button, PhosphorIcon Icon, NativeCssTextBlock Label, Border ModDot, Border Indicator);

    private readonly Dictionary<string, (DesktopColorSlider Field, Func<WMColorGradeSettings, float> Read)> basic = new();
    private readonly Dictionary<string, DesktopColorSlider> hsl = new();
    private readonly Dictionary<string, Section> sections = new();
    private readonly Dictionary<ToolTab, TabEntry> tabs = new();
    private readonly Dictionary<string, (Button Button, NativeCssTextBlock Label)> channels = new();
    private readonly Dictionary<WMHslBand, (Button Button, Border Ring, Border Swatch, Border ModDot, string Color)> bands = new();
    private readonly Dictionary<string, MenuItem> presetItems = new();
    private readonly HashSet<string> openSections = ["CameraProfile", "Style", "WhiteBalance", "Exposure", "Hdr", "Presence", "Curves", "Hsl"];

    private readonly PhotoHistogram histogram = new() { Height = 56 };
    private readonly NativeCssTextBlock histogramReadout = Text("", 10, 14, "#64748B");
    private readonly Border histogramContainer, histogramBody, shadowClipDot, highlightClipDot;
    private readonly PhosphorIcon histogramCaret;
    private bool histogramOpen = true;
    private Bitmap? histogramSourceBitmap;
    private bool hasGpuHistogram;

    private readonly ColorCurveEditor curve = new() { DesktopInspectorStyle = true, Height = double.NaN, MinHeight = 204, MinWidth = 0 };
    private readonly CheckBox referenceEnabled = Check("启用"), preserveLuminance = Check("保留原图亮度");
    private readonly Image referenceImage = new() { Stretch = Stretch.UniformToFill };
    private readonly NativeCssTextBlock referenceName = Text("", 11.5, 16, "#182131", 600);
    private readonly NativeCssTextBlock hslActiveBadgeText = Text("红", 10, 14, "#EF4444", 600);
    private readonly Border hslActiveBadge;
    private readonly DesktopColorSlider strength;
    private readonly Border referenceCard, referencePreview, cameraProfileHeaderSlot, styleHeaderSlot, styleEmptyHint, batchSlot = new() { IsVisible = false };
    private bool cameraProfileVisible;
    private readonly Button apply, save, reset, rematch, clearReference, curveReset, curveSPreset;
    private readonly bool galleryTool;
    private readonly MenuItem cancel, export, chooseReference, clearReferenceCommand, delete, presetMenu, scopeMenu;
    private readonly TextBox presetName = new()
    {
        Watermark = "风格名称",
        MinWidth = 160,
        Height = 34,
        FontSize = 13,
        Padding = new Thickness(10, 0),
        VerticalContentAlignment = VerticalAlignment.Center
    };

    private WMColorRecipe recipe = new() { Name = "桌面调整" };
    private WMColorRecipe? fieldStart;
    private ToolTab activeTab = ToolTab.Tone;
    private string channel = "RGB", presetSignature = "";
    private WMHslBand band = WMHslBand.Red;
    private bool updating, available = true, busy, presetMutationBusy, hasReference;
    private string? selectedPreset;
    private (long Session, string Recipe)? presetNameOwner;
    private string? suggestedPresetName;

    public event Action<WMColorRecipe>? RecipeChanged;
    public event Action<WMApplyScope>? ScopeChanged;
    public event Action? ApplyRequested, CancelRequested, ChooseReferenceRequested, ClearReferenceRequested, ExportRequested;
    public event Action<string>? SavePresetRequested, PresetSelected, DeletePresetRequested;

    public ColorGradeControls() : this(false) { }

    public ColorGradeControls(bool galleryTool)
    {
        this.galleryTool = galleryTool;
        UseLayoutRounding = false;
        ClipToBounds = true;
        FontFamily = Family;

        // Rows: 0 = Pinned collapsible Histogram, 1 = 4 Dedicated Tool Tabs, 2 = Active Tab ScrollViewer, 3 = Footer
        var root = new Grid { RowDefinitions = new("Auto,Auto,*,Auto") };

        // 0. Pinned Collapsible RGB Histogram (shared across all 4 tabs, reuses PhotoHistogram)
        histogramReadout.FontFeatures = new FontFeatureCollection { FontFeature.Parse("tnum") };
        histogramReadout.VerticalAlignment = VerticalAlignment.Center;
        histogramCaret = Icon("caret-down", 10.5, "#64748B");
        var histTitle = Text("直方图", 11.5, 15, "#182131", 600);
        histTitle.VerticalAlignment = VerticalAlignment.Center;
        var histToggle = SmallButton("直方图", () =>
        {
            histogramOpen = !histogramOpen;
            RefreshHistogramChrome();
        });
        histToggle.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { histogramCaret, histTitle }
        };
        histToggle.Height = 26;
        histToggle.Padding = new Thickness(12, 0, 6, 0);
        histToggle.HorizontalAlignment = HorizontalAlignment.Stretch;
        histToggle.HorizontalContentAlignment = HorizontalAlignment.Left;
        histToggle.Cursor = new Cursor(StandardCursorType.Hand);

        var histHeader = new Grid { ColumnDefinitions = new("*,Auto") };
        histHeader.Children.Add(histToggle);
        histogramReadout.Margin = new Thickness(0, 0, 12, 0);
        Grid.SetColumn(histogramReadout, 1);
        histHeader.Children.Add(histogramReadout);

        shadowClipDot = new Border
        {
            Width = 6, Height = 6, CornerRadius = new(999), Background = Brush("#3B82F6"),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(5, 5, 0, 0), Opacity = 0.22
        };
        highlightClipDot = new Border
        {
            Width = 6, Height = 6, CornerRadius = new(999), Background = Brush("#EF4444"),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 5, 5, 0), Opacity = 0.22
        };
        ToolTip.SetTip(shadowClipDot, "暗部溢出提示");
        ToolTip.SetTip(highlightClipDot, "高光溢出提示");
        var histogramStage = new Border
        {
            Child = new Grid { Children = { histogram, shadowClipDot, highlightClipDot } },
            Background = Brush("#F3F5F9"),
            BorderBrush = Brush("#E1E5ED"),
            BorderThickness = new(1),
            CornerRadius = new(6),
            ClipToBounds = true
        };
        var zoneLabels = new Grid { ColumnDefinitions = new("*,*,*,*,*"), Margin = new Thickness(2, 3, 2, 0) };
        var zones = new[] { "黑色", "阴影", "曝光", "高光", "白色" };
        for (var i = 0; i < zones.Length; i++)
        {
            var z = Text(zones[i], 9.5, 12.5, "#8A94A3");
            z.HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : i == zones.Length - 1 ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            Grid.SetColumn(z, i);
            zoneLabels.Children.Add(z);
        }
        histogramBody = new Border
        {
            Child = new StackPanel { Children = { histogramStage, zoneLabels } },
            Padding = new Thickness(12, 0, 12, 8)
        };
        histogramContainer = new Border
        {
            Child = new StackPanel { Children = { histHeader, histogramBody } },
            Background = Brushes.White,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            IsVisible = false
        };
        Id(histogramContainer, "color-histogram-panel");
        root.Children.Add(histogramContainer);

        // 1. 4 Dedicated Tool Tabs (影调 / 色彩 / 曲线 / 风格)
        var tabGrid = new Grid { ColumnDefinitions = new("*,*,*,*") };
        var tabDefs = new[]
        {
            (ToolTab.Tone, "影调", "sun"),
            (ToolTab.Color, "色彩", "palette"),
            (ToolTab.Curves, "曲线", "chart-line"),
            (ToolTab.Style, "风格", "sparkle")
        };
        for (var i = 0; i < tabDefs.Length; i++)
        {
            var (tab, label, iconName) = tabDefs[i];
            var icon = Icon(iconName, 13, "#64748B");
            var text = Text(label, 11.5, 16, "#64748B", 500);
            text.VerticalAlignment = VerticalAlignment.Center;
            var modDot = new Border
            {
                Width = 4,
                Height = 4,
                CornerRadius = new(999),
                Background = Brush("#2463D4"),
                VerticalAlignment = VerticalAlignment.Center,
                IsVisible = false
            };
            var content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { icon, text, modDot }
            };
            var btn = SmallButton($"工具页签：{label}", () => SelectTab(tab));
            btn.Content = content;
            btn.Height = 35;
            btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            btn.HorizontalContentAlignment = HorizontalAlignment.Center;
            btn.Cursor = new Cursor(StandardCursorType.Hand);
            var indicator = new Border
            {
                Height = 2,
                Margin = new Thickness(10, 0),
                CornerRadius = new CornerRadius(2, 2, 0, 0),
                Background = Brush("#2463D4"),
                VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false,
                IsVisible = false
            };
            var shell = new Grid { Children = { btn, indicator } };
            Grid.SetColumn(shell, i);
            tabGrid.Children.Add(shell);
            tabs[tab] = new(btn, icon, text, modDot, indicator);
            Id(btn, $"color-tab-{tab.ToString().ToLowerInvariant()}");
        }
        var tabBar = new Border
        {
            Child = tabGrid,
            Background = Brushes.White,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        Id(tabBar, "color-tool-tabs");
        Grid.SetRow(tabBar, 1);
        root.Children.Add(tabBar);

        // 2. Flat hairline modular stack inside ScrollViewer (each section belongs to ONE dedicated tab)
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Top };

        // --- TAB 1: 影调 (相机配置文件 + 曝光 + 高动态范围) ---
        cameraProfileHeaderSlot = new Border { IsVisible = false };
        AddSection("CameraProfile", "相机配置文件", ToolTab.Tone, cameraProfileHeaderSlot,
            onReset: () => Change(next => next.CameraProfileId = WMCameraProfiles.DefaultRawProfileId));

        var expPanel = new StackPanel { Spacing = 1 };
        AddBasic(expPanel, "曝光", "Exposure", g => g.Exposure, (g, v) => g.Exposure = v, -5, 5, .05, "0.00", " EV");
        AddBasic(expPanel, "对比度", "Contrast", g => g.Contrast, (g, v) => g.Contrast = v);
        AddSection("Exposure", "曝光", ToolTab.Tone, expPanel,
            onReset: () => Change(next => { next.Grade.Exposure = 0; next.Grade.Contrast = 0; }));

        var hdrPanel = new StackPanel { Spacing = 1 };
        AddBasic(hdrPanel, "高光", "Highlights", g => g.Highlights, (g, v) => g.Highlights = v);
        AddBasic(hdrPanel, "阴影", "Shadows", g => g.Shadows, (g, v) => g.Shadows = v);
        AddBasic(hdrPanel, "白色", "Whites", g => g.Whites, (g, v) => g.Whites = v);
        AddBasic(hdrPanel, "黑色", "Blacks", g => g.Blacks, (g, v) => g.Blacks = v);
        AddSection("Hdr", "高动态范围", ToolTab.Tone, hdrPanel,
            onReset: () => Change(next => { next.Grade.Highlights = 0; next.Grade.Shadows = 0; next.Grade.Whites = 0; next.Grade.Blacks = 0; }));

        // --- TAB 2: 色彩 (白平衡 + 色彩鲜艳度 + 分色调整 HSL) ---
        var tempGrad = DesktopColorSlider.HorizontalGradient((0, "#3B82F6"), (0.46, "#CBD5E1"), (0.54, "#CBD5E1"), (1, "#F59E0B"));
        var tintGrad = DesktopColorSlider.HorizontalGradient((0, "#22C55E"), (0.46, "#CBD5E1"), (0.54, "#CBD5E1"), (1, "#EC4899"));
        var wbPanel = new StackPanel { Spacing = 1 };
        AddBasic(wbPanel, "色温", "Temperature", g => g.Temperature, (g, v) => g.Temperature = v, railGradient: tempGrad);
        AddBasic(wbPanel, "色调", "Tint", g => g.Tint, (g, v) => g.Tint = v, railGradient: tintGrad);
        AddSection("WhiteBalance", "白平衡", ToolTab.Color, wbPanel,
            onReset: () => Change(next => { next.Grade.Temperature = 0; next.Grade.Tint = 0; }));

        var satGrad = DesktopColorSlider.HorizontalGradient((0, "#94A3B8"), (0.55, "#818CF8"), (1, "#EC4899"));
        var presencePanel = new StackPanel { Spacing = 1 };
        AddBasic(presencePanel, "自然饱和度", "Vibrance", g => g.Vibrance, (g, v) => g.Vibrance = v, railGradient: satGrad);
        AddBasic(presencePanel, "饱和度", "Saturation", g => g.Saturation, (g, v) => g.Saturation = v, railGradient: satGrad);
        AddSection("Presence", "色彩鲜艳度", ToolTab.Color, presencePanel,
            onReset: () => Change(next => { next.Grade.Vibrance = 0; next.Grade.Saturation = 0; }));

        hslActiveBadge = new Border
        {
            Child = hslActiveBadgeText,
            Padding = new Thickness(6, 1),
            CornerRadius = new(999),
            Background = Brush("#18EF4444"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0)
        };
        var hslPanel = new StackPanel { Spacing = 4 };
        var bandGrid = new Grid { ColumnDefinitions = new("*,*,*,*,*,*,*,*"), Margin = new Thickness(0, 2, 0, 4) };
        var bandLabels = new[] { "红", "橙", "黄", "绿", "青", "蓝", "紫", "洋红" };
        var bandColors = new[] { "#EF4444", "#F28C28", "#E5B700", "#2CA56C", "#16A6B6", "#3478F6", "#8657D8", "#D946A8" };
        for (var i = 0; i < 8; i++)
        {
            var value = (WMHslBand)i;
            var swatch = new Border
            {
                Width = 14,
                Height = 14,
                Background = Brush(bandColors[i]),
                BorderBrush = Brush("#220F172A"),
                BorderThickness = new(0.8),
                CornerRadius = new(999),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var ring = new Border
            {
                Child = swatch,
                Width = 22,
                Height = 22,
                CornerRadius = new(999),
                BorderBrush = Brushes.Transparent,
                BorderThickness = new(1.6),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var modDot = new Border
            {
                Width = 4,
                Height = 4,
                CornerRadius = new(999),
                Background = Brush("#2463D4"),
                HorizontalAlignment = HorizontalAlignment.Center,
                IsVisible = false
            };
            var stack = new StackPanel
            {
                Spacing = 2,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { ring, modDot }
            };
            var b = SmallButton(bandLabels[i] + "色 HSL", () => { band = value; RefreshFields(); });
            b.Content = stack;
            b.Height = 30;
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Center;
            b.Cursor = new Cursor(StandardCursorType.Hand);
            ToolTip.SetTip(b, bandLabels[i] + "色");
            Grid.SetColumn(b, i);
            bandGrid.Children.Add(b);
            bands[value] = (b, ring, swatch, modDot, bandColors[i]);
            Id(b, "color-band");
            Id(swatch, "color-band-swatch");
        }
        hslPanel.Children.Add(bandGrid);

        var hueGrad = DesktopColorSlider.HorizontalGradient(
            (0, "#EF4444"), (0.17, "#F59E0B"), (0.33, "#22C55E"), (0.5, "#06B6D4"),
            (0.67, "#3B82F6"), (0.83, "#A855F7"), (1, "#EF4444"));
        AddHsl("色相", "Hue", (a, v) => a.Hue = v, hueGrad);
        AddHsl("饱和度", "Saturation", (a, v) => a.Saturation = v, null);
        AddHsl("明度", "Luminance", (a, v) => a.Luminance = v, null);

        AddSection("Hsl", "分色调整", ToolTab.Color, hslPanel,
            titleBadge: hslActiveBadge,
            onReset: () => Change(next => { next.Grade.Hsl[band] = new WMHslAdjustment(); }));

        // --- TAB 3: 曲线 (色调曲线) ---
        var curvePanel = new StackPanel { Spacing = 8 };
        var channelGrid = new Grid { ColumnDefinitions = new("*,*,*,*"), ColumnSpacing = 2 };
        var channelMeta = new[] { ("RGB", "RGB", "#334155"), ("R", "红", "#EF4444"), ("G", "绿", "#22C55E"), ("B", "蓝", "#3B82F6") };
        for (var i = 0; i < channelMeta.Length; i++)
        {
            var (key, display, dotHex) = channelMeta[i];
            var dot = new Border { Width = 6, Height = 6, CornerRadius = new(999), Background = Brush(dotHex), VerticalAlignment = VerticalAlignment.Center };
            var lbl = Text(display, 11, 15, "#64748B", 600);
            lbl.VerticalAlignment = VerticalAlignment.Center;
            var b = SmallButton(key + " 曲线", () => { channel = key; RefreshFields(); });
            b.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { dot, lbl }
            };
            b.Height = 24;
            b.CornerRadius = new(4.5);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Center;
            b.Cursor = new Cursor(StandardCursorType.Hand);
            Grid.SetColumn(b, i);
            channelGrid.Children.Add(b);
            channels[key] = (b, lbl);
            Id(b, "color-channel");
        }
        var channelBar = new Border
        {
            Child = channelGrid,
            Padding = new Thickness(2),
            Background = Brush("#EEF1F6"),
            BorderBrush = Brush("#DCE2EC"),
            BorderThickness = new(1),
            CornerRadius = new(6)
        };
        curvePanel.Children.Add(channelBar);
        curvePanel.Children.Add(curve);
        var curveHint = Text("拖动节点调整亮度映射，选中节点后可用方向键微调。", 10.5, 15, "#8A94A3");
        curveHint.TextWrapping = TextWrapping.Wrap;
        curvePanel.Children.Add(curveHint);
        curve.PointsChanged += points => { if (curve.IsEffectivelyVisible) Change(next => WriteCurve(next.Grade, points)); };

        curveSPreset = MicroTextButton("S 曲线", "应用轻柔 S 对比曲线", "#475569", "#EEF2F7", () =>
            Change(next => WriteCurve(next.Grade,
            [
                new() { X = 0f, Y = 0f },
                new() { X = 0.25f, Y = 0.20f },
                new() { X = 0.50f, Y = 0.50f },
                new() { X = 0.75f, Y = 0.80f },
                new() { X = 1f, Y = 1f }
            ])));
        curveReset = MicroIconButton("重置当前曲线", "arrow-counter-clockwise", () => Change(next => WriteCurve(next.Grade, WMCurvePoint.Identity())));
        var curveHeaderActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { curveSPreset, curveReset }
        };
        AddSection("Curves", "色调曲线", ToolTab.Curves, curvePanel,
            extraRight: curveHeaderActions, onReset: null);

        // --- TAB 4: 风格 (风格预设 + 参考图匹配) ---
        styleHeaderSlot = new Border { IsVisible = false };
        referencePreview = new Border
        {
            Child = referenceImage,
            Width = 44,
            Height = 34,
            CornerRadius = new(5),
            ClipToBounds = true,
            BorderBrush = Brush("#CBD5E1"),
            BorderThickness = new(1),
            Background = Brush("#E2E8F0"),
            VerticalAlignment = VerticalAlignment.Center
        };
        referenceName.TextTrimming = TextTrimming.CharacterEllipsis;
        var refHint = Text("蓝色刻度 = 参考自动基准", 10, 14, "#64748B");
        var refTextStack = new StackPanel
        {
            Spacing = 1,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { referenceName, refHint }
        };
        referenceEnabled.VerticalAlignment = VerticalAlignment.Center;
        var refTopRow = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 8 };
        refTopRow.Children.Add(referencePreview);
        Grid.SetColumn(refTextStack, 1);
        refTopRow.Children.Add(refTextStack);
        Grid.SetColumn(referenceEnabled, 2);
        refTopRow.Children.Add(referenceEnabled);

        strength = Number("风格强度", 0, 100, 1, "0", "%",
            value => Change(next => { next.ReferenceMapping.Strength = (float)value; next.ReferenceMapping.IsConfigured = true; }),
            defaultValue: 55);

        rematch = MicroTextButton("重选", "重新匹配当前图片", "#334155", "#EEF2F7", () => ChooseReferenceRequested?.Invoke());
        clearReference = MicroTextButton("清除", "清除参考风格", "#B91C1C", "#FEE2E2", () => ClearReferenceRequested?.Invoke());
        var refBottomActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { rematch, clearReference }
        };
        var refBottomRow = new Grid
        {
            ColumnDefinitions = new("*,Auto"),
            Margin = new Thickness(0, 4, 0, 0)
        };
        preserveLuminance.VerticalAlignment = VerticalAlignment.Center;
        refBottomRow.Children.Add(preserveLuminance);
        Grid.SetColumn(refBottomActions, 1);
        refBottomRow.Children.Add(refBottomActions);

        var refBottomDivider = new Border
        {
            Child = refBottomRow,
            Padding = new Thickness(0, 6, 0, 0),
            BorderBrush = Brush("#E2E8F0"),
            BorderThickness = new Thickness(0, 1, 0, 0)
        };

        referenceCard = new Border
        {
            Child = new StackPanel { Spacing = 6, Children = { refTopRow, strength, refBottomDivider } },
            Padding = new Thickness(9, 8),
            Background = Brush("#F7F9FC"),
            BorderBrush = Brush("#DCE3EE"),
            BorderThickness = new(1),
            CornerRadius = new(7),
            IsVisible = false
        };
        referenceEnabled.IsCheckedChanged += (_, _) =>
        {
            if (!updating) Change(next => { next.ReferenceMapping.Enabled = referenceEnabled.IsChecked == true; next.ReferenceMapping.IsConfigured = true; });
        };
        preserveLuminance.IsCheckedChanged += (_, _) =>
        {
            if (!updating) Change(next => { next.ReferenceMapping.PreserveLuminance = preserveLuminance.IsChecked == true; next.ReferenceMapping.IsConfigured = true; });
        };

        var emptyChooseRef = ActionButton("选择参考图匹配风格", "选择参考图", () => ChooseReferenceRequested?.Invoke(), primary: false, subtle: true);
        styleEmptyHint = new Border
        {
            Child = emptyChooseRef,
            IsVisible = true
        };

        var styleBody = new StackPanel { Spacing = 8, Children = { styleHeaderSlot, styleEmptyHint, referenceCard } };
        AddSection("Style", "风格与参考", ToolTab.Style, styleBody, onReset: null);

        var scroll = new ScrollViewer
        {
            Content = body,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            AllowAutoHide = false
        };
        if (galleryTool) scroll.Classes.Add("desktop-webview-scroll");
        else scroll.Styles.Add(new Style(s => s.OfType<ScrollBar>()) { Setters = { new Setter(WidthProperty, 10d), new Setter(MinWidthProperty, 0d), new Setter(MaxWidthProperty, 10d) } });
        Grid.SetRow(scroll, 2);
        root.Children.Add(scroll);

        // 3. Clean Docked Action Footer
        var actions = new Grid { ColumnDefinitions = new("*,*"), RowDefinitions = new("32,36"), ColumnSpacing = 8, RowSpacing = 8 };
        reset = ActionButton("重置微调", "重置人工调整", () => Replace(new() { Name = "桌面调整" }), primary: false, subtle: false);
        save = ActionButton("存为风格", "保存调色风格", Save, primary: false, subtle: true);
        apply = ActionButton("应用到当前照片", "应用到当前照片", () => ApplyRequested?.Invoke(), primary: true, subtle: false);
        actions.Children.Add(reset);
        Grid.SetColumn(save, 1);
        actions.Children.Add(save);
        Grid.SetRow(apply, 1);
        Grid.SetColumnSpan(apply, 2);
        actions.Children.Add(apply);

        Control footerBody = actions;
        if (galleryTool)
        {
            batchSlot.Margin = new Thickness(0, 7, 0, 0);
            footerBody = new StackPanel { Children = { actions, batchSlot } };
        }
        var footer = new Border
        {
            Child = footerBody,
            Padding = new Thickness(12, 10),
            Background = Brushes.White,
            BorderBrush = StudioTheme.Border,
            BorderThickness = new Thickness(0, 1, 0, 0)
        };
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        Content = new Border
        {
            Child = root,
            Background = Brush("#F8F9FB"),
            BorderBrush = StudioTheme.Border,
            BorderThickness = galleryTool ? default : new Thickness(1, 0, 0, 0)
        };

        // Context Menu (preserved for full command & test parity)
        cancel = Menu("取消未应用调整", () => CancelRequested?.Invoke());
        export = Menu("导出成片", () => ExportRequested?.Invoke());
        chooseReference = Menu("选择参考图", () => ChooseReferenceRequested?.Invoke());
        clearReferenceCommand = Menu("清除参考风格", () => ClearReferenceRequested?.Invoke());
        delete = Menu("删除所选风格", () => { if (selectedPreset is { } id) DeletePresetRequested?.Invoke(id); });
        presetMenu = new MenuItem { Header = "调色风格" };
        scopeMenu = new MenuItem { Header = "调色应用范围", IsVisible = !galleryTool };
        foreach (var (value, label) in new[] { (WMApplyScope.Current, "当前照片"), (WMApplyScope.Selected, "选中照片") })
        {
            var item = Menu(label, () => ScopeChanged?.Invoke(value));
            item.Tag = value;
            scopeMenu.Items.Add(item);
        }
        var nameBody = new StackPanel { Spacing = 4 };
        nameBody.Children.Add(Text("调色风格名称", 11, 16.5, "#64748B"));
        nameBody.Children.Add(presetName);
        AutomationProperties.SetName(presetName, "调色风格名称");
        ContextMenu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                chooseReference, clearReferenceCommand, presetMenu,
                new MenuItem { Header = nameBody, StaysOpenOnClick = true },
                delete, scopeMenu, new Separator(), cancel, export
            }
        };
        delete.Icon = Icon("trash", 16, "#A84437");
        presetName.AddHandler(InputElement.KeyDownEvent, (_, args) =>
        {
            if (args.Key != Key.Enter || !save.IsEnabled) return;
            args.Handled = true;
            Save();
            ContextMenu.Close();
        }, RoutingStrategies.Tunnel);

        Id(this, "color-inspector");
        Id(root, "color-layout");
        Id(scroll, "color-scroll");
        Id(referenceCard, "color-card");
        Id(referencePreview, "color-reference-preview");
        Id(referenceImage, "color-reference-image");
        Id(referenceName, "color-reference-name");
        Id(rematch, "color-reference-action");
        Id(clearReference, "color-reference-action");
        Id(channelBar, "color-channel-tabs");
        Id(curveReset, "color-curve-reset");
        Id(curve, "color-curve-graph");
        Id(bandGrid, "color-bands");
        Id(footer, "color-footer");
        Id(actions, "color-actions");
        Id(apply, "color-apply");
        Id(save, "color-save");
        Id(reset, "color-reset");
        RefreshFields();

        void AddBasic(StackPanel host, string label, string key, Func<WMColorGradeSettings, float> read,
            Action<WMColorGradeSettings, float> write, double min = -100, double max = 100,
            double step = 1, string format = "0", string suffix = "", IBrush? railGradient = null)
        {
            var field = Number(label, min, max, step, format, suffix, v => Change(next => write(next.Grade, (float)v)), railGradient: railGradient);
            basic[key] = (field, read);
            host.Children.Add(field);
        }

        void AddHsl(string label, string key, Action<WMHslAdjustment, float> write, IBrush? railGradient)
        {
            var f = Number("HSL " + label, -100, 100, 1, "0", "", v => Change(next => write(next.Grade.Hsl[band], (float)v)), label, railGradient);
            hsl[key] = f;
            hslPanel.Children.Add(f);
        }

        void AddSection(string key, string label, ToolTab ownerTab, Control content,
            Control? titleBadge = null, Control? extraRight = null, Action? onReset = null)
        {
            var caret = Icon("caret-down", 11, "#64748B");
            var title = Text(label, 12, 16, "#182131", 600);
            title.VerticalAlignment = VerticalAlignment.Center;
            var modDot = new Border
            {
                Width = 5,
                Height = 5,
                CornerRadius = new(999),
                Background = Brush("#2463D4"),
                VerticalAlignment = VerticalAlignment.Center,
                IsVisible = false
            };
            var leftStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { caret, title, modDot }
            };
            if (titleBadge is not null) leftStack.Children.Add(titleBadge);

            var toggle = SmallButton(label, () =>
            {
                if (!openSections.Add(key)) openSections.Remove(key);
                RefreshSections();
            });
            toggle.Content = leftStack;
            toggle.Height = 32;
            toggle.Padding = new Thickness(12, 0, 6, 0);
            toggle.HorizontalAlignment = HorizontalAlignment.Stretch;
            toggle.HorizontalContentAlignment = HorizontalAlignment.Left;
            toggle.Cursor = new Cursor(StandardCursorType.Hand);

            Button? resetBtn = null;
            var headerRow = new Grid { ColumnDefinitions = new("*,Auto") };
            headerRow.Children.Add(toggle);

            if (extraRight is not null || onReset is not null)
            {
                var rightHost = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 2,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                };
                if (extraRight is not null) rightHost.Children.Add(extraRight);
                if (onReset is not null)
                {
                    resetBtn = MicroIconButton($"重置{label}", "arrow-counter-clockwise", onReset);
                    rightHost.Children.Add(resetBtn);
                }
                Grid.SetColumn(rightHost, 1);
                headerRow.Children.Add(rightHost);
            }

            var panelBody = new Border
            {
                Child = content,
                Padding = new Thickness(12, 2, 12, 10)
            };
            var container = new Border
            {
                Child = new StackPanel { Children = { headerRow, panelBody } },
                Background = Brushes.White,
                BorderBrush = Brush("#E4E8F0"),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            body.Children.Add(container);
            sections[key] = new(key, ownerTab, container, toggle, panelBody, caret, modDot, resetBtn);
            Id(container, "color-section");
            Id(toggle, "color-section-toggle");
            Id(panelBody, "color-section-panel");
        }
    }

    private void SelectTab(ToolTab tab)
    {
        if (activeTab == ToolTab.Tone && tab != ToolTab.Tone)
            foreach (var select in cameraProfileHeaderSlot.GetVisualDescendants().OfType<NativeSelect>())
                select.IsDropDownOpen = false;
        if (activeTab == ToolTab.Style && tab != ToolTab.Style)
            foreach (var select in styleHeaderSlot.GetVisualDescendants().OfType<NativeSelect>())
                select.IsDropDownOpen = false;
        activeTab = tab;
        RefreshSections();
    }

    public void SetCameraProfileSectionContent(Control? content)
    {
        cameraProfileHeaderSlot.Child = content;
        cameraProfileHeaderSlot.IsVisible = content is not null;
        RefreshSections();
    }

    public void SetCameraProfileVisible(bool visible)
    {
        if (cameraProfileVisible == visible) return;
        cameraProfileVisible = visible;
        RefreshSections();
    }

    public void SetStyleSectionContent(Control? content)
    {
        styleHeaderSlot.Child = content;
        styleHeaderSlot.IsVisible = content is not null;
        RefreshSections();
    }

    public void SetHistogramSource(Bitmap? source)
    {
        hasGpuHistogram = false;
        if (ReferenceEquals(histogramSourceBitmap, source)) return;
        histogramSourceBitmap = source;
        ApplyHistogramData(PhotoHistogramData.FromBitmap(source));
    }

    public void SetHistogramData(PhotoHistogramData? data)
    {
        hasGpuHistogram = data is not null;
        histogramSourceBitmap = null;
        ApplyHistogramData(data);
    }

    public bool HasGpuHistogram => hasGpuHistogram;

    private void ApplyHistogramData(PhotoHistogramData? data)
    {
        histogram.SetData(data);
        curve.SetHistogram(data);
        histogramReadout.Text = data is null ? "" : $"R {data.MeanR} · G {data.MeanG} · B {data.MeanB}";
        shadowClipDot.Opacity = data is { ShadowClipped: true } ? 0.92 : 0.22;
        highlightClipDot.Opacity = data is { HighlightClipped: true } ? 0.92 : 0.22;
        RefreshHistogramChrome();
    }

    private void RefreshHistogramChrome()
    {
        histogramContainer.IsVisible = histogram.Available;
        histogramBody.IsVisible = histogramOpen;
        histogramCaret.RenderTransform = new RotateTransform(histogramOpen ? 0 : -90);
    }

    private DesktopColorSlider Number(string label, double min, double max, double step, string format, string unit,
        Action<double> changed, string? visibleLabel = null, IBrush? railGradient = null, double defaultValue = 0)
    {
        var f = new DesktopColorSlider(visibleLabel ?? label, min, max, step, format, unit, changed,
            () => fieldStart = WMColorRecipeSnapshot.Copy(recipe),
            () => fieldStart = null,
            () => { if (fieldStart is { } before) Replace(before); fieldStart = null; },
            railGradient, defaultValue);
        if (visibleLabel is not null)
        {
            AutomationProperties.SetName(f.Number, label);
            AutomationProperties.SetName(f.Track, label);
        }
        return f;
    }

    public void Present(WMWorkspaceState state, bool engineAvailable, Bitmap? reference)
    {
        recipe = WMColorRecipeSnapshot.Copy(state.ColorGradeTool.Draft)!;
        recipe.Normalize();
        available = engineAvailable;
        busy = state.ColorGradeTool.IsBusy;
        updating = true;
        try
        {
            hasReference = recipe.ReferenceProfile is not null;
            referenceCard.IsVisible = hasReference;
            referenceEnabled.IsChecked = recipe.ReferenceMapping.Enabled;
            preserveLuminance.IsChecked = recipe.ReferenceMapping.PreserveLuminance;
            referenceEnabled.IsEnabled = preserveLuminance.IsEnabled = strength.IsEnabled = clearReferenceCommand.IsEnabled = hasReference && available && !busy;
            referenceImage.Source = reference;
            referencePreview.IsVisible = hasReference && reference is not null;
            referenceName.Text = state.ColorGradeTool.Reference.DisplayName ?? recipe.ReferenceProfile?.SourceName ?? "";

            apply.IsEnabled = available && !busy && state.CurrentMediaId is not null;
            var applyLabel = state.ApplyScope == WMApplyScope.Current ? "应用到当前照片" : "应用到选中照片";
            if (apply.Content is TextBlock applyText) applyText.Text = applyLabel;
            AutomationProperties.SetName(apply, applyLabel);
            reset.IsEnabled = rematch.IsEnabled = clearReference.IsEnabled = available && !busy;
            cancel.IsEnabled = state.HasTransientEdits && state.TransientEditMode == WMWorkspaceMode.ColorGrade;
            chooseReference.IsEnabled = available && !busy;
            export.IsEnabled = !busy;
            selectedPreset = state.ColorGradeTool.SelectedPresetId;

            var nameOwner = (state.SessionGeneration, recipe.Id);
            var suggestion = state.ColorGradeTool.Presets.FirstOrDefault(preset => preset.Id == selectedPreset)?.Name ?? recipe.DisplayName;
            if (presetNameOwner != nameOwner || presetName.Text == suggestedPresetName)
                presetName.Text = suggestion;
            presetNameOwner = nameOwner;
            suggestedPresetName = suggestion;
            RefreshPresetCommands();

            var signature = string.Join('|', state.ColorGradeTool.Presets.Select(p => p.Id + ":" + p.Name));
            if (signature != presetSignature)
            {
                presetSignature = signature;
                presetMenu.Items.Clear();
                presetItems.Clear();
                foreach (var p in state.ColorGradeTool.Presets)
                {
                    MenuItem? item = null;
                    var id = p.Id;
                    item = Menu(p.Name, () => { if (presetItems.TryGetValue(id, out var current) && ReferenceEquals(current, item)) PresetSelected?.Invoke(id); });
                    presetItems[id] = item;
                    presetMenu.Items.Add(item);
                }
            }
            foreach (var (id, item) in presetItems)
            {
                if (id == selectedPreset) item.Icon ??= Icon("check", 16, "#2463D4");
                else item.Icon = null;
            }
            foreach (var item in scopeMenu.Items.OfType<MenuItem>())
                item.Icon = item.Tag is WMApplyScope v && v == state.ApplyScope ? new PhosphorIcon("check") : null;
            foreach (var f in basic.Values) f.Field.IsEnabled = available && !busy;
            foreach (var f in hsl.Values) f.IsEnabled = available && !busy;
            curve.IsEnabled = curveReset.IsEnabled = curveSPreset.IsEnabled = available && !busy;
        }
        finally { updating = false; }
        RefreshFields();
    }

    private void RefreshFields()
    {
        foreach (var f in basic.Values)
            f.Field.SetValue(f.Read(recipe.Grade), recipe.GeneratedBaseGrade is { } auto ? f.Read(auto) : null);
        strength.SetValue(recipe.ReferenceMapping.Strength);

        var current = recipe.Grade.Hsl[band];
        var bandHex = bands[band].Color;
        hsl["Saturation"].SetRailGradient(DesktopColorSlider.HorizontalGradient((0, "#94A3B8"), (1, bandHex)));
        hsl["Luminance"].SetRailGradient(DesktopColorSlider.HorizontalGradient((0, "#1E293B"), (0.5, bandHex), (1, "#F8FAFC")));
        hsl["Hue"].SetValue(current.Hue);
        hsl["Saturation"].SetValue(current.Saturation);
        hsl["Luminance"].SetValue(current.Luminance);

        hslActiveBadgeText.Text = BandLabel(band) + "色";
        hslActiveBadgeText.Foreground = Brush(bandHex);
        var bandColor = Color.Parse(bandHex);
        hslActiveBadge.Background = new SolidColorBrush(Color.FromArgb(26, bandColor.R, bandColor.G, bandColor.B));

        foreach (var (key, entry) in channels)
        {
            var selected = key == channel;
            entry.Button.Background = selected ? Brushes.White : Brushes.Transparent;
            entry.Label.Foreground = Brush(selected ? "#182131" : "#64748B");
            entry.Label.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Medium;
        }

        foreach (var (key, entry) in bands)
        {
            var selected = key == band;
            var adj = recipe.Grade.Hsl[key];
            var modified = Math.Abs(adj.Hue) > .4f || Math.Abs(adj.Saturation) > .4f || Math.Abs(adj.Luminance) > .4f;
            entry.Ring.BorderBrush = selected ? Brush("#182131") : Brushes.Transparent;
            entry.ModDot.IsVisible = modified;
        }

        curve.SetPoints(ReadCurve(recipe.Grade), channel);
        RefreshSections();
    }

    private void RefreshSections()
    {
        var g = recipe.Grade;
        var modState = new Dictionary<string, bool>
        {
            ["CameraProfile"] = cameraProfileVisible && !string.IsNullOrWhiteSpace(recipe.CameraProfileId)
                                && recipe.CameraProfileId != WMCameraProfiles.DefaultRawProfileId,
            ["Style"] = (hasReference && recipe.ReferenceMapping.Enabled) || selectedPreset is not null,
            ["WhiteBalance"] = Math.Abs(g.Temperature) > .4f || Math.Abs(g.Tint) > .4f,
            ["Exposure"] = Math.Abs(g.Exposure) > .01f || Math.Abs(g.Contrast) > .4f,
            ["Hdr"] = Math.Abs(g.Highlights) > .4f || Math.Abs(g.Shadows) > .4f || Math.Abs(g.Whites) > .4f || Math.Abs(g.Blacks) > .4f,
            ["Presence"] = Math.Abs(g.Vibrance) > .4f || Math.Abs(g.Saturation) > .4f,
            ["Curves"] = IsCurveModified(g.MasterCurve) || IsCurveModified(g.RedCurve) || IsCurveModified(g.GreenCurve) || IsCurveModified(g.BlueCurve),
            ["Hsl"] = g.Hsl.Values.Any(v => Math.Abs(v.Hue) > .4f || Math.Abs(v.Saturation) > .4f || Math.Abs(v.Luminance) > .4f)
        };

        var tabMod = new Dictionary<ToolTab, bool>
        {
            [ToolTab.Tone] = modState["CameraProfile"] || modState["Exposure"] || modState["Hdr"],
            [ToolTab.Color] = modState["WhiteBalance"] || modState["Presence"] || modState["Hsl"],
            [ToolTab.Curves] = modState["Curves"],
            [ToolTab.Style] = modState["Style"]
        };

        foreach (var (tab, entry) in tabs)
        {
            var active = tab == activeTab;
            entry.Indicator.IsVisible = active;
            entry.ModDot.IsVisible = tabMod[tab];
            entry.Label.Foreground = Brush(active ? "#182131" : "#64748B");
            entry.Label.FontWeight = active ? FontWeight.SemiBold : FontWeight.Medium;
            TextElement.SetForeground(entry.Icon, Brush(active ? "#2463D4" : "#64748B"));
        }

        styleEmptyHint.IsVisible = !styleHeaderSlot.IsVisible && !hasReference;

        foreach (var (key, s) in sections)
        {
            var visible = s.Tab == activeTab && (key != "CameraProfile" || (cameraProfileVisible && cameraProfileHeaderSlot.IsVisible));
            s.Container.IsVisible = visible;
            var open = openSections.Contains(key);
            s.Body.IsVisible = open;
            s.Caret.RenderTransform = new RotateTransform(open ? 0 : -90);
            var modified = modState.GetValueOrDefault(key);
            s.ModifiedDot.IsVisible = modified;
            if (s.ResetButton is not null)
            {
                s.ResetButton.Opacity = modified ? 0.95 : 0.35;
                s.ResetButton.IsEnabled = available && !busy && modified;
            }
        }
        RefreshHistogramChrome();
    }

    private static bool IsCurveModified(IReadOnlyList<WMCurvePoint> pts) =>
        pts.Any(p => Math.Abs(p.X - p.Y) > 0.008f);

    private bool CanEdit() => !updating && available && !busy && IsEffectivelyVisible && IsEffectivelyEnabled;
    private void Change(Action<WMColorRecipe> mutation)
    {
        if (!CanEdit()) return;
        var next = WMColorRecipeSnapshot.Copy(recipe)!;
        mutation(next);
        next.UserAdjustments = next.Grade;
        Replace(next);
    }

    private void Replace(WMColorRecipe value)
    {
        if (!CanEdit()) return;
        recipe = WMColorRecipeSnapshot.Copy(value)!;
        recipe.Normalize();
        RefreshFields();
        RecipeChanged?.Invoke(WMColorRecipeSnapshot.Copy(recipe)!);
    }

    public void SetBatchAction(Control? action)
    {
        batchSlot.Child = action;
        batchSlot.IsVisible = action is not null;
    }

    public void SetBatchActionVisible(bool visible) => batchSlot.IsVisible = visible && batchSlot.Child is not null;

    public void SetPresetMutationBusy(bool value)
    {
        presetMutationBusy = value;
        RefreshPresetCommands();
    }

    private void RefreshPresetCommands()
    {
        save.IsEnabled = presetName.IsEnabled = available && !busy && !presetMutationBusy;
        delete.IsEnabled = selectedPreset is not null && !WMFilmLooks.IsBuiltInPreset(selectedPreset) && !busy && !presetMutationBusy;
    }

    private void Save()
    {
        if (!CanEdit() || presetMutationBusy) return;
        var name = (presetName.Text ?? recipe.DisplayName).Trim();
        if (string.IsNullOrWhiteSpace(name) || name is "桌面调整" or "工作台调整" or "未命名调色")
            name = $"调色预设 {DateTime.Now:MMdd HHmm}";
        presetName.Text = name;
        SavePresetRequested?.Invoke(name);
    }

    private IReadOnlyList<WMCurvePoint> ReadCurve(WMColorGradeSettings g) => channel switch { "R" => g.RedCurve, "G" => g.GreenCurve, "B" => g.BlueCurve, _ => g.MasterCurve };
    private void WriteCurve(WMColorGradeSettings g, IReadOnlyList<WMCurvePoint> points)
    {
        var copy = WMCurvePoint.Normalize(points);
        switch (channel)
        {
            case "R": g.RedCurve = copy; break;
            case "G": g.GreenCurve = copy; break;
            case "B": g.BlueCurve = copy; break;
            default: g.MasterCurve = copy; break;
        }
    }

    private MenuItem Menu(string label, Action action)
    {
        var m = new MenuItem { Header = label };
        AutomationProperties.SetName(m, label);
        m.Click += (_, _) => { if (m.IsEnabled && IsEffectivelyVisible && IsEffectivelyEnabled) action(); };
        return m;
    }

    private static PhosphorIcon Icon(string name, double size, string color)
    {
        var icon = new PhosphorIcon(name) { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        TextElement.SetForeground(icon, Brush(color));
        return icon;
    }

    private static Button SmallButton(string label, Action action)
    {
        var b = new Button
        {
            MinWidth = 0,
            MinHeight = 0,
            Padding = new(0),
            BorderThickness = new(0),
            Background = Brushes.Transparent,
            Classes = { "desktop-color" },
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(b, label);
        b.Click += (_, _) => { if (b.IsEffectivelyVisible && b.IsEffectivelyEnabled) action(); };
        return b;
    }

    private static Button MicroIconButton(string label, string iconName, Action action)
    {
        var b = SmallButton(label, action);
        b.Content = Icon(iconName, 13, "#64748B");
        b.Width = 22;
        b.Height = 22;
        b.CornerRadius = new(4.5);
        b.HorizontalContentAlignment = HorizontalAlignment.Center;
        b.Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(b, label);
        return b;
    }

    private static Button MicroTextButton(string text, string automationName, string fgHex, string bgHex, Action action)
    {
        var b = SmallButton(automationName, action);
        b.Content = Text(text, 10.5, 14, fgHex, 500);
        b.Height = 21;
        b.Padding = new Thickness(7, 0);
        b.CornerRadius = new(4.5);
        b.Background = Brush(bgHex);
        b.HorizontalContentAlignment = HorizontalAlignment.Center;
        b.Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(b, automationName);
        return b;
    }

    private static Button ActionButton(string text, string automationName, Action action, bool primary, bool subtle)
    {
        var b = SmallButton(automationName, action);
        var fg = primary ? "#FFFFFF" : subtle ? "#1D4ED8" : "#334155";
        b.Content = Text(text, primary ? 12.5 : 12, primary ? 17 : 16, fg, primary ? 600 : 500);
        b.Height = primary ? 36 : 32;
        b.Padding = new Thickness(12, 0);
        b.Background = primary ? StudioTheme.Accent : subtle ? StudioTheme.AccentSoft : Brushes.White;
        b.BorderThickness = primary ? default : new Thickness(1);
        b.BorderBrush = primary ? null : subtle ? StudioTheme.AccentBorder : StudioTheme.Border;
        b.CornerRadius = new(7);
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.HorizontalContentAlignment = HorizontalAlignment.Center;
        b.Cursor = new Cursor(StandardCursorType.Hand);
        return b;
    }

    private static CheckBox Check(string label)
    {
        var c = new CheckBox
        {
            Content = Text(label, 11.5, 16, "#3B4658", 500),
            Height = 18,
            MinHeight = 0,
            Padding = new(0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Center,
            Classes = { "color-check" }
        };
        AutomationProperties.SetName(c, label);
        Id(c, "color-check");
        return c;
    }

    private static string BandLabel(WMHslBand b) => b switch
    {
        WMHslBand.Red => "红",
        WMHslBand.Orange => "橙",
        WMHslBand.Yellow => "黄",
        WMHslBand.Green => "绿",
        WMHslBand.Aqua => "青",
        WMHslBand.Blue => "蓝",
        WMHslBand.Purple => "紫",
        _ => "洋红"
    };
}
