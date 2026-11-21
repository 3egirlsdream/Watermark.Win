using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>Native presentation of the desktop stack inspector; the shared controller owns all image work.</summary>
public sealed class MultiFrameControls : UserControl
{
    private sealed record Option<T>(T Value, string Label) { public override string ToString() => Label; }
    private readonly StackPanel content = new() { Spacing = 12, Margin = new Thickness(12, 14) };
    private readonly StackPanel frames = new();
    private readonly TextBlock summary = new() { Foreground = Brush("#64748B"), FontSize = 11, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock capability = new() { Foreground = Brush("#31577F"), TextWrapping = TextWrapping.Wrap };
    private readonly Border capabilityCard;
    private readonly TextBlock progressText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11 };
    private readonly StackPanel progressPanel = new() { Spacing = 6, IsVisible = false };
    private readonly ProgressBar progress = new() { Minimum = 0, Maximum = 100, Height = 6 };
    private readonly Button starTrail, staticSky, preview, apply, save, discard, export;
    private readonly ComboBox alignment = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox reduction = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown sigmaLow, sigmaHigh, iterations;
    private readonly CheckBox automatic = new() { Content = "自动选择合成算法" };
    private readonly CheckBox normalize = new() { Content = "曝光归一化" };
    private readonly CheckBox repair = new() { Content = "坏点修复" };
    private readonly CheckBox crop = new() { Content = "有效区域自动裁切" };
    private readonly Dictionary<(string Id, string Choice), Button> roleButtons = new();
    private WMMultiFrameDraft draft = new(WMStackMode.StarTrail, new Dictionary<string, WMFrameRole?>(), false, true, false);
    private bool updating;
    private string? mediaSignature;
    private WMMultiFrameAdvancedDraft Advanced => draft.Advanced ?? WMMultiFrameAdvancedDraft.CreateDefault(draft.Mode);
    public event Action<WMMultiFrameDraft>? DraftChanged;
    public event Action? PreviewRequested;
    public event Action? ApplyRequested;
    public event Action? SaveRequested;
    public event Action? DiscardRequested;
    public event Action? CancelRequested;
    public event Action? ExportRequested;

    public MultiFrameControls()
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Background = Brush("#F7F8FA") };
        var header = new StackPanel { Spacing = 3 };
        header.Children.Add(new TextBlock { Text = "Multi-frame", Foreground = Brush("#7B8492"), FontSize = 11 });
        header.Children.Add(new TextBlock { Text = "多帧影像", FontWeight = FontWeight.SemiBold, FontSize = 15 }); content.Children.Add(header);
        content.Children.Add(Card(new TextBlock { Text = "可直接应用，或先用 1600px 代理预览；应用合成生成全分辨率 16-bit 母版。", Foreground = Brush("#64748B"), FontSize = 11, TextWrapping = TextWrapping.Wrap }));
        capabilityCard = Card(capability); capabilityCard.Background = Brush("#EEF5FF"); content.Children.Add(capabilityCard);
        starTrail = Mode("星轨", "Maximum · 不对齐", "shooting-star", WMStackMode.StarTrail);
        staticSky = Mode("银河堆栈", "星点配准 · Sigma", "moon-stars", WMStackMode.StaticSky);
        content.Children.Add(starTrail); content.Children.Add(staticSky); content.Children.Add(summary);
        content.Children.Add(new Border { Child = new ScrollViewer { Content = frames, MaxHeight = 310 },
            Background = Brushes.White, BorderBrush = Brush("#DDE1E7"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), MinHeight = 70 });
        var advanced = new StackPanel { Spacing = 10, Margin = new Thickness(0, 8, 0, 0) };
        alignment.ItemsSource = new[] { new Option<WMAlignmentMode>(WMAlignmentMode.None, "不对齐"), new Option<WMAlignmentMode>(WMAlignmentMode.Stars, "星点配准") };
        reduction.ItemsSource = new[] { new Option<WMReductionMode>(WMReductionMode.Maximum, "最大值 Maximum"), new Option<WMReductionMode>(WMReductionMode.Lighten, "变亮 Lighten"), new Option<WMReductionMode>(WMReductionMode.WinsorizedMean, "Winsorized Mean"), new Option<WMReductionMode>(WMReductionMode.SigmaClippedMean, "Sigma-Clipped Mean") };
        AutomationProperties.SetName(alignment, "多帧对齐方式"); AutomationProperties.SetName(reduction, "多帧合成算法");
        advanced.Children.Add(Label("对齐", alignment)); advanced.Children.Add(automatic); advanced.Children.Add(Label("合成算法", reduction));
        sigmaLow = Number("Sigma Low", 1, 8, .1m, value => Advanced with { SigmaLow = (double)value });
        sigmaHigh = Number("Sigma High", 1, 8, .1m, value => Advanced with { SigmaHigh = (double)value });
        iterations = Number("迭代", 1, 5, 1, value => Advanced with { SigmaIterations = (int)value });
        advanced.Children.Add(Label("Sigma Low", sigmaLow)); advanced.Children.Add(Label("Sigma High", sigmaHigh)); advanced.Children.Add(Label("迭代", iterations));
        advanced.Children.Add(normalize); advanced.Children.Add(repair); advanced.Children.Add(crop);
        alignment.SelectionChanged += (_, _) => { if (!updating && alignment.SelectedItem is Option<WMAlignmentMode> value) Change(draft with { Advanced = Advanced with { Alignment = value.Value } }); };
        reduction.SelectionChanged += (_, _) => { if (!updating && reduction.SelectedItem is Option<WMReductionMode> value) Change(draft with { Advanced = Advanced with { Reduction = value.Value, AutomaticReduction = false } }); };
        automatic.IsCheckedChanged += (_, _) => { if (!updating) Change(draft with { Advanced = Advanced with { AutomaticReduction = automatic.IsChecked == true } }); };
        normalize.IsCheckedChanged += (_, _) => { if (!updating) Change(draft with { NormalizeExposure = normalize.IsChecked == true }); };
        repair.IsCheckedChanged += (_, _) => { if (!updating) Change(draft with { RepairHotPixels = repair.IsChecked == true }); };
        crop.IsCheckedChanged += (_, _) => { if (!updating) Change(draft with { AutoCrop = crop.IsChecked == true }); };
        advanced.IsVisible = false;
        var advancedHeading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        advancedHeading.Children.Add(new TextBlock { Text = "高级设置", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var chevron = new PhosphorIcon("caret-down") { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(chevron, 1); advancedHeading.Children.Add(chevron);
        var advancedToggle = Command(null, "高级设置", () =>
        { advanced.IsVisible = !advanced.IsVisible; chevron.RenderTransform = new RotateTransform(advanced.IsVisible ? 180 : 0); });
        advancedToggle.Content = advancedHeading; advancedToggle.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        advancedToggle.Background = Brushes.Transparent; advancedToggle.BorderThickness = new Thickness(0); advancedToggle.Padding = new Thickness(0);
        var advancedCard = new StackPanel(); advancedCard.Children.Add(advancedToggle); advancedCard.Children.Add(advanced); content.Children.Add(Card(advancedCard));
        progressPanel.Children.Add(progressText); progressPanel.Children.Add(progress);
        progressPanel.Children.Add(Command("stop-circle", "取消合成", () => CancelRequested?.Invoke())); content.Children.Add(progressPanel);
        root.Children.Add(new ScrollViewer { Content = content, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        var footer = new StackPanel { Margin = new Thickness(12), Spacing = 7 };
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8 };
        preview = Command("eye", "预览合成", () => PreviewRequested?.Invoke());
        apply = Command("stack", "应用合成", () => ApplyRequested?.Invoke()); apply.Background = Brush("#155FCF"); apply.Foreground = Brushes.White;
        actions.Children.Add(preview); Grid.SetColumn(apply, 1); actions.Children.Add(apply); footer.Children.Add(actions);
        save = Command("floppy-disk", "保存素材角色与参数", () => SaveRequested?.Invoke()); footer.Children.Add(save);
        discard = Command("x", "取消未保存配置", () => DiscardRequested?.Invoke()); footer.Children.Add(discard);
        export = Command("export", "导出成片", () => ExportRequested?.Invoke()); footer.Children.Add(export);
        var footerBorder = new Border { Child = footer, BorderBrush = Brush("#DDE1E7"), BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetRow(footerBorder, 1); root.Children.Add(footerBorder); Content = root;
    }

    public void Present(WMWorkspaceState state)
    {
        updating = true;
        try
        {
            draft = Copy(state.MultiFrameTool.Draft);
            var busy = state.MultiFrameTool.IsBusy || state.CanCancel;
            // Keep cancellation available while the remaining settings are locked.
            foreach (var child in content.Children) child.IsEnabled = !busy || child == progressPanel;
            export.IsEnabled = !busy;
            Selected(starTrail, draft.Mode == WMStackMode.StarTrail, true); Selected(staticSky, draft.Mode == WMStackMode.StaticSky, true);
            var lights = draft.Roles.Count(pair => pair.Value == WMFrameRole.Light); var darks = draft.Roles.Count(pair => pair.Value == WMFrameRole.Dark);
            var minimum = draft.Mode == WMStackMode.StarTrail ? 2 : 3;
            var bytes = state.Media.Sum(media => media.Artifact.SourceFingerprint?.Length ?? 0) * 4;
            summary.Text = $"{lights} Light · {darks} Dark · 最少 {minimum} Light\n预计缓存 {FormatBytes(bytes)}";
            capabilityCard.IsVisible = state.MultiFrameTool.Capability is { IsAvailable: false };
            capability.Text = state.MultiFrameTool.Capability?.UnavailableReason;
            preview.IsEnabled = apply.IsEnabled = !busy && lights >= minimum && state.MultiFrameTool.Capability?.IsAvailable == true;
            save.IsEnabled = discard.IsEnabled = !busy && state.TransientEditMode == WMWorkspaceMode.MultiFrame;
            alignment.SelectedIndex = (int)Advanced.Alignment;
            automatic.IsChecked = Advanced.AutomaticReduction; reduction.SelectedIndex = (int)Advanced.Reduction; reduction.IsEnabled = !Advanced.AutomaticReduction;
            sigmaLow.Value = (decimal)Advanced.SigmaLow; sigmaHigh.Value = (decimal)Advanced.SigmaHigh; iterations.Value = Advanced.SigmaIterations;
            normalize.IsChecked = draft.NormalizeExposure; repair.IsChecked = draft.RepairHotPixels; crop.IsChecked = draft.AutoCrop;
            normalize.IsEnabled = crop.IsEnabled = draft.Mode == WMStackMode.StaticSky;
            progressPanel.IsVisible = state.MultiFrameTool.IsBusy; progressText.Text = state.Message; progress.Value = state.Progress;
            var signature = string.Join('|', state.Media.Select(media => media.Id + ":" + media.DisplayName));
            if (signature != mediaSignature) { mediaSignature = signature; BuildFrames(state.Media); }
            foreach (var ((id, choice), button) in roleButtons)
                Selected(button, choice == "参考" ? Advanced.ReferenceMediaId == id : choice == "Light" ? draft.Roles.GetValueOrDefault(id) == WMFrameRole.Light : choice == "Dark" ? draft.Roles.GetValueOrDefault(id) == WMFrameRole.Dark : draft.Roles.GetValueOrDefault(id) is null);
        }
        finally { updating = false; }
    }

    private void BuildFrames(IReadOnlyList<WMWorkspaceMedia> media)
    {
        frames.Children.Clear(); roleButtons.Clear();
        if (media.Count == 0) frames.Children.Add(new TextBlock { Text = "导入照片后分配 Light / Dark", Margin = new Thickness(10), TextWrapping = TextWrapping.Wrap, Foreground = Brush("#7B8492") });
        foreach (var item in media)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 5, Margin = new Thickness(7), MinHeight = 25 };
            var title = new TextBlock { Text = item.DisplayName, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(title, item.DisplayName); row.Children.Add(title);
            var choices = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto"), ColumnSpacing = 4 };
            var labels = new[] { "Light", "Dark", "排除", "参考" };
            for (var i = 0; i < labels.Length; i++)
            {
                var label = labels[i];
                var button = Command(null, label, () =>
                {
                    if (label == "参考") Change(draft with { Advanced = Advanced with { ReferenceMediaId = Advanced.ReferenceMediaId == item.Id ? null : item.Id } });
                    else Change(draft with { Roles = new Dictionary<string, WMFrameRole?>(draft.Roles, StringComparer.Ordinal) { [item.Id] = label == "Light" ? WMFrameRole.Light : label == "Dark" ? WMFrameRole.Dark : null } });
                });
                AutomationProperties.SetName(button, item.DisplayName + " " + label); button.FontSize = 11; button.Padding = new Thickness(5, 0); button.Height = button.MinHeight = 25;
                Grid.SetColumn(button, i); choices.Children.Add(button); roleButtons[(item.Id, label)] = button;
            }
            Grid.SetColumn(choices, 1); row.Children.Add(choices); frames.Children.Add(new Border { Child = row, BorderBrush = Brush("#E9ECF0"), BorderThickness = new Thickness(0, 0, 0, 1) });
        }
    }

    private Button Mode(string label, string detail, string icon, WMStackMode mode)
    {
        var text = new StackPanel { Spacing = 3 }; text.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold }); text.Children.Add(new TextBlock { Text = detail, Foreground = Brush("#7B8492"), FontSize = 11 });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new PhosphorIcon(icon) { VerticalAlignment = VerticalAlignment.Center }); row.Children.Add(text);
        var button = Command(null, label, () =>
        {
            var defaults = WMMultiFrameStackSettings.CreateDefault(mode);
            Change(draft with { Mode = mode, NormalizeExposure = defaults.NormalizeExposure, RepairHotPixels = defaults.RepairHotPixels, AutoCrop = defaults.AutoCrop, Advanced = WMMultiFrameAdvancedDraft.CreateDefault(mode) });
        });
        button.Content = row; button.Padding = new Thickness(13); button.BorderThickness = new Thickness(1); button.CornerRadius = new CornerRadius(8); button.HorizontalContentAlignment = HorizontalAlignment.Left; return button;
    }

    private NumericUpDown Number(string name, decimal min, decimal max, decimal step, Func<decimal, WMMultiFrameAdvancedDraft> update)
    {
        var number = new NumericUpDown { Minimum = min, Maximum = max, Increment = step, ShowButtonSpinner = false, FormatString = "0.#", Height = 34, Padding = new Thickness(8, 0) };
        AutomationProperties.SetName(number, name);
        number.ValueChanged += (_, _) => { if (!updating && number.Value is { } value) Change(draft with { Advanced = update(value) }); }; return number;
    }
    private void Change(WMMultiFrameDraft next) { if (updating) return; draft = Copy(next); DraftChanged?.Invoke(Copy(draft)); }
    private static WMMultiFrameDraft Copy(WMMultiFrameDraft value) => value with { Roles = new Dictionary<string, WMFrameRole?>(value.Roles, StringComparer.Ordinal) };
    private static StackPanel Label(string name, Control input) { var row = new StackPanel { Spacing = 5 }; row.Children.Add(new TextBlock { Text = name, Foreground = Brush("#526074") }); row.Children.Add(input); return row; }
    private static Border Card(Control child) => new() { Child = child, Padding = new Thickness(12), Background = Brushes.White, BorderBrush = Brush("#DDE1E7"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) };
    private static void Selected(Button button, bool selected, bool mode = false)
    { button.Background = Brush(selected ? mode ? "#EDF5FF" : "#2F81FF" : mode ? "#FFFFFF" : "#F2F5F9"); button.Foreground = selected && !mode ? Brushes.White : Brush("#263244"); button.BorderBrush = Brush(selected ? "#2F81FF" : "#DDE1E7"); }
    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
    private static string FormatBytes(long value) => value >= 1024L * 1024 * 1024 ? $"{value / 1024d / 1024d / 1024d:0.0} GB" : $"{value / 1024d / 1024d:0} MB";
    private static Button Command(string? icon, string label, Action command)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null) row.Children.Add(new PhosphorIcon(icon)); row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = row, Classes = { "color-action" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(button, label); button.Click += (_, _) => command(); return button;
    }
}
