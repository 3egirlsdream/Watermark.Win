using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.MobileUI;

/// <summary>The original mobile export drawer. Rendering and saving remain controller/host responsibilities.</summary>
public sealed class MobileExportControls : UserControl, IDisposable
{
    private static readonly IBrush Page = MobileVisuals.Brush("#F6F8FB"), Accent = MobileVisuals.Brush("#1769E0"), Edge = MobileVisuals.Brush("#1C26344A");
    private readonly StackPanel body = new() { Spacing = 10, Margin = new Thickness(20, 8, 20, 12) };
    private readonly TextBlock count = MobileVisuals.Text("", 8.8, MobileVisuals.Muted);
    private readonly TextBlock overview = MobileVisuals.Text("", 15, Brushes.White, FontWeight.Bold);
    private readonly TextBlock details = MobileVisuals.Text("", 10, MobileVisuals.Brush("#B8C3D3"));
    private readonly TextBlock badge = MobileVisuals.Text("JPEG", 9, MobileVisuals.Brush("#173A68"), FontWeight.Bold);
    private readonly TextBlock hint = MobileVisuals.Text("", 9, MobileVisuals.Muted);
    private readonly TextBlock pending = MobileVisuals.Text("先应用或取消当前编辑，再导出稳定版本。", 11, MobileVisuals.Muted);
    private readonly TextBlock progressLabel = MobileVisuals.Text("", 11);
    private readonly ProgressBar progress = new() { Minimum = 0, Maximum = 1, Height = 5 };
    private readonly StackPanel results = new() { Spacing = 7 };
    private readonly StackPanel progressBox = new() { Spacing = 7 };
    private readonly Grid settings = new() { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"), RowSpacing = 10 };
    private readonly Dictionary<WMExportFormat, Button> formats = [];
    private readonly Dictionary<int, Button> sizes = [];
    private readonly Dictionary<WMExportDestinationKind, Button> destinations = [];
    private readonly Button close, run, retry;
    private readonly Border qualitySection;
    private WMExportDraft draft = WMExportDraft.Default;
    private int selected;
    private bool busy, syncing, disposed, canPng, canTiff, transient;
    public MobileNumericField Quality { get; }
    public MobileNumericField CustomSize { get; }
    public bool CanDismiss => !busy;
    public event Action<WMExportDraft>? DraftChanged;
    public event Action? RunOrCancelRequested;
    public event Action? RetryRequested;
    public event Action? CloseRequested;

    public MobileExportControls(IWMHapticFeedback? haptic = null, IWMSystemBackDispatcher? systemBack = null)
    {
        Background = Page;
        var root = new Grid { RowDefinitions = new RowDefinitions("78,*") };
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,44"), Margin = new Thickness(16, 13, 12, 8) };
        var copy = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(MobileVisuals.Text("EXPORT STUDIO", 7.68, Accent, FontWeight.Bold));
        copy.Children.Add(MobileVisuals.Text("导出作品", 13.76, weight: FontWeight.Bold)); copy.Children.Add(count); heading.Children.Add(copy);
        close = MobileVisuals.Button("关闭导出设置", MobileVisuals.Icon("x", 20, MobileVisuals.Brush("#536075"))); close.Classes.Add("color-action");
        close.Width = close.Height = close.MinHeight = 42; close.Background = MobileVisuals.Brush("#E9EDF3"); close.CornerRadius = new CornerRadius(13);
        close.HorizontalContentAlignment = HorizontalAlignment.Center; close.Click += (_, _) => { if (!busy && !disposed) CloseRequested?.Invoke(); };
        Grid.SetColumn(close, 1); heading.Children.Add(close);
        var header = new Grid(); header.Children.Add(heading);
        header.Children.Add(new Border { Width = 36, Height = 4, CornerRadius = new CornerRadius(999), Background = MobileVisuals.Brush("#D5DBE4"),
            VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 7, 0, 0), IsHitTestVisible = false });
        root.Children.Add(new Border { Child = header, BorderBrush = Edge, BorderThickness = new Thickness(0, 0, 0, 1) });

        var overviewGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("42,*,Auto"), ColumnSpacing = 11 };
        overviewGrid.Children.Add(new Border { Width = 42, Height = 42, Background = MobileVisuals.Brush("#1CFFFFFF"), CornerRadius = new CornerRadius(13),
            Child = MobileVisuals.Icon("images", 22, MobileVisuals.Brush("#7FB1FF")) });
        var overviewCopy = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        overviewCopy.Children.Add(MobileVisuals.Text("本次输出", 10, MobileVisuals.Brush("#9DAABD"), FontWeight.Bold)); overviewCopy.Children.Add(overview);
        details.TextTrimming = TextTrimming.CharacterEllipsis; overviewCopy.Children.Add(details); Grid.SetColumn(overviewCopy, 1); overviewGrid.Children.Add(overviewCopy);
        var formatBadge = new Border { Child = badge, Background = Brushes.White, CornerRadius = new CornerRadius(999), Padding = new Thickness(8, 6), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(formatBadge, 2); overviewGrid.Children.Add(formatBadge);
        var glow = new RadialGradientBrush { Center = new RelativePoint(.92, .08, RelativeUnit.Relative), GradientOrigin = new RelativePoint(.92, .08, RelativeUnit.Relative),
            GradientStops = [new(Color.Parse("#474491FF"), 0), new(Color.Parse("#004491FF"), 1)] };
        var glowLayer = new Border { Background = glow, IsHitTestVisible = false };
        glowLayer.SizeChanged += (_, _) =>
        {
            var w = glowLayer.Bounds.Width; var h = glowLayer.Bounds.Height;
            var radius = Math.Sqrt(Math.Pow(w * .92, 2) + Math.Pow(h * .92, 2)) * .34;
            glow.RadiusX = glow.RadiusY = new RelativeScalar(radius, RelativeUnit.Absolute);
        };
        var overviewSurface = new Grid(); overviewSurface.Children.Add(glowLayer); overviewGrid.Margin = new Thickness(13, 12); overviewSurface.Children.Add(overviewGrid);
        body.Children.Add(new Border { Child = overviewSurface, MinHeight = 82, CornerRadius = new CornerRadius(17), ClipToBounds = true,
            BorderBrush = MobileVisuals.Brush("#14FFFFFF"), BorderThickness = new Thickness(1),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 12, Blur = 26, Color = Color.Parse("#21142234") }),
            Background = new LinearGradientBrush { StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight,
                GradientStops = [new(Color.Parse("#111C2C"), 0), new(Color.Parse("#17283D"), 1)] } });

        var formatGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 7 };
        var formatOptions = new[] { (WMExportFormat.Jpeg8, "JPEG", "JPG", "通用 · 文件更小"), (WMExportFormat.Png16, "PNG 16", "PNG", "无损 · 保留细节"), (WMExportFormat.Tiff16, "TIFF 16", "TIF", "专业 · 后期流程") };
        for (var i = 0; i < formatOptions.Length; i++)
        {
            var (format, label, mark, subtitle) = formatOptions[i];
            var content = new StackPanel { Spacing = 7 };
            var markText = MobileVisuals.Text(mark, 8, MobileVisuals.Brush("#5B687A"), FontWeight.Bold); markText.TextAlignment = TextAlignment.Center;
            content.Children.Add(new Border { Child = markText, Width = 31, Height = 25,
                Background = MobileVisuals.Brush("#E8EDF4"), CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left });
            content.Children.Add(MobileVisuals.Text(label, 11, weight: FontWeight.Bold)); var small = MobileVisuals.Text(subtitle, 8, MobileVisuals.Muted); small.TextWrapping = TextWrapping.Wrap; content.Children.Add(small);
            var button = Choice(label, content, 93, new Thickness(9, 10), true); button.Click += (_, _) => Change(draft with { Format = format });
            Grid.SetColumn(button, i); formatGrid.Children.Add(button); formats[format] = button;
        }
        settings.Children.Add(Section("文件格式", "选择兼容性或高精度工作流", formatGrid));
        Quality = new MobileNumericField(haptic, systemBack) { Label = "JPEG 图片质量", ShowLabel = false, Minimum = 60, Maximum = 100, Step = 1 };
        Quality.ValueChanged += value => Change(draft with { Quality = (int)Math.Round(value) });
        var qualityGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,80"), ColumnSpacing = 10 };
        qualityGrid.Children.Add(Heading("图片质量", "更高质量会生成更大的文件")); Grid.SetColumn(Quality, 1); qualityGrid.Children.Add(Quality);
        qualitySection = Card(qualityGrid); Grid.SetRow(qualitySection, 1); settings.Children.Add(qualitySection);
        var resolution = new StackPanel { Spacing = 11 };
        var sizeGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), ColumnSpacing = 4, Margin = new Thickness(4) };
        var sizeOptions = new[] { (0, "原尺寸", "不缩放"), (1920, "1920", "屏幕"), (3840, "3840", "4K"), (-1, "自定义", "精确像素") };
        for (var i = 0; i < sizeOptions.Length; i++)
        {
            var (size, label, subtitle) = sizeOptions[i]; var content = new StackPanel { Spacing = 2 };
            var text = MobileVisuals.Text(label, 10, weight: FontWeight.Bold); text.HorizontalAlignment = HorizontalAlignment.Center; content.Children.Add(text);
            var small = MobileVisuals.Text(subtitle, 8, MobileVisuals.Muted); small.HorizontalAlignment = HorizontalAlignment.Center; content.Children.Add(small);
            var button = Choice(label, content, 50, new Thickness(3, 6)); button.BorderThickness = new Thickness(0); button.CornerRadius = new CornerRadius(10);
            button.Click += (_, _) => Change(draft with { MaximumLongEdge = size == 0 ? null : size }); Grid.SetColumn(button, i); sizeGrid.Children.Add(button); sizes[size] = button;
        }
        resolution.Children.Add(new Border { Child = sizeGrid, Background = MobileVisuals.Brush("#F0F3F7"), CornerRadius = new CornerRadius(13) });
        CustomSize = new MobileNumericField(haptic, systemBack) { Label = "最长边像素", Unit = "px", Minimum = 320, Maximum = 16384, Step = 1 };
        CustomSize.ValueChanged += value => Change(draft with { CustomMaximumLongEdge = (int)Math.Round(value) }); resolution.Children.Add(CustomSize);
        var sizeSection = Section("输出尺寸", "按照片最长边等比缩放", resolution); Grid.SetRow(sizeSection, 2); settings.Children.Add(sizeSection);
        var destinationGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 7 };
        foreach (var (destination, label, subtitle, icon) in new[] { (WMExportDestinationKind.PlatformDefault, "默认目录", "快速保存", "folder-open"), (WMExportDestinationKind.SystemPicker, "选择位置", "使用系统选择器", "magnifying-glass") })
        {
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("25,*"), ColumnSpacing = 8 }; content.Children.Add(MobileVisuals.Icon(icon, 20, MobileVisuals.Muted));
            var text = new StackPanel { Spacing = 2 }; text.Children.Add(MobileVisuals.Text(label, 10, weight: FontWeight.Bold)); text.Children.Add(MobileVisuals.Text(subtitle, 8, MobileVisuals.Muted)); Grid.SetColumn(text, 1); content.Children.Add(text);
            var button = Choice(label, content, 58, new Thickness(9, 8), true); button.Click += (_, _) => Change(draft with { Destination = destination, DestinationDirectory = null });
            Grid.SetColumn(button, destinations.Count); destinationGrid.Children.Add(button); destinations[destination] = button;
        }
        var destinationSection = Section("保存位置", "决定每次导出后的保存方式", destinationGrid); Grid.SetRow(destinationSection, 3); settings.Children.Add(destinationSection);
        body.Children.Add(settings); pending.TextWrapping = TextWrapping.Wrap; body.Children.Add(pending);
        retry = ActionButton("仅重试失败的照片", "arrows-clockwise", MobileVisuals.Primary); retry.Click += (_, _) => { if (!busy && !disposed) RetryRequested?.Invoke(); }; body.Children.Add(retry);
        progressBox.Children.Add(progressLabel); progressBox.Children.Add(progress); body.Children.Add(progressBox); body.Children.Add(results);
        run = ActionButton("导出照片", "export", Accent, true); run.Click += (_, _) => { if (!disposed && (busy || run.IsEnabled)) RunOrCancelRequested?.Invoke(); }; body.Children.Add(run);
        hint.HorizontalAlignment = HorizontalAlignment.Center; hint.TextWrapping = TextWrapping.Wrap; body.Children.Add(hint);
        var scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1); root.Children.Add(scroll); Content = root;
    }
    private static StackPanel Heading(string title, string subtitle)
    {
        var heading = new StackPanel { Spacing = 2 }; heading.Children.Add(MobileVisuals.Text(title, 12, weight: FontWeight.SemiBold));
        var detail = MobileVisuals.Text(subtitle, 9, MobileVisuals.Muted); detail.TextWrapping = TextWrapping.Wrap; heading.Children.Add(detail); return heading;
    }
    private static Border Card(Control content) => new() { Child = content, Padding = new Thickness(13), CornerRadius = new CornerRadius(17), Background = Brushes.White, BorderBrush = Edge, BorderThickness = new Thickness(1) };
    private static Border Section(string title, string subtitle, Control content)
    { var panel = new StackPanel { Spacing = 12 }; panel.Children.Add(Heading(title, subtitle)); panel.Children.Add(content); return Card(panel); }
    private static Button Choice(string label, Control content, double height, Thickness padding, bool checkmark = false)
    {
        if (checkmark)
        {
            var layer = new Grid(); layer.Children.Add(content);
            layer.Children.Add(new Border { Child = MobileVisuals.Icon("check", 12, Brushes.White), Width = 17, Height = 17,
                CornerRadius = new CornerRadius(999), Background = Accent, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, IsVisible = false, Tag = "choice-check", IsHitTestVisible = false });
            content = layer;
        }
        var button = MobileVisuals.Button(label, content); button.Classes.Add("color-action"); button.MinHeight = height; button.Padding = padding;
        button.Background = Page; button.BorderThickness = new Thickness(1); button.BorderBrush = Brushes.Transparent; button.CornerRadius = new CornerRadius(13); return button;
    }
    private static Button ActionButton(string label, string icon, IBrush background, bool arrow = false)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(MobileVisuals.Icon(icon, 20, Brushes.White)); content.Children.Add(MobileVisuals.Text(label, 12, Brushes.White, FontWeight.Bold));
        if (arrow) content.Children.Add(MobileVisuals.Icon("arrow-right", 16, Brushes.White));
        var button = MobileVisuals.Button(label, content); button.Tag = icon; button.Classes.Add("color-action"); button.Background = background; button.CornerRadius = new CornerRadius(13); button.MinHeight = 48; return button;
    }
    private void Change(WMExportDraft next)
    {
        if (disposed || busy || syncing || next == draft) return;
        if (next.Format == WMExportFormat.Png16 && !canPng || next.Format == WMExportFormat.Tiff16 && !canTiff) return;
        draft = next; DraftChanged?.Invoke(next);
    }
    public void Present(WMWorkspaceState state, bool canExportPng16, bool canExportTiff16)
    {
        if (disposed) return; syncing = true;
        try
        {
            draft = state.ExportTool.Draft; busy = state.ExportTool.IsBusy; selected = state.Media.Count(item => item.IsSelected);
            transient = state.HasTransientEdits; canPng = canExportPng16; canTiff = canExportTiff16;
            var label = draft.Format switch { WMExportFormat.Png16 => "PNG 16", WMExportFormat.Tiff16 => "TIFF 16", _ => "JPEG" };
            var size = draft.MaximumLongEdge is null or 0 ? "原尺寸" : (draft.MaximumLongEdge == -1 ? draft.CustomMaximumLongEdge : draft.MaximumLongEdge) + "px";
            count.Text = $"{selected} 张已选 · 确认参数后开始生成"; overview.Text = $"{selected} 张照片"; badge.Text = label;
            details.Text = $"{size} · {label}" + (draft.Format == WMExportFormat.Jpeg8 ? $" · 质量 {draft.Quality}" : " · 16 位");
            settings.IsEnabled = !busy; close.IsEnabled = !busy;
            foreach (var (format, button) in formats) { StyleChoice(button, format == draft.Format); button.IsEnabled = format == WMExportFormat.Jpeg8 || format == WMExportFormat.Png16 && canPng || format == WMExportFormat.Tiff16 && canTiff; }
            foreach (var (edge, button) in sizes) StyleChoice(button, edge == (draft.MaximumLongEdge ?? 0));
            foreach (var (destination, button) in destinations) StyleChoice(button, destination == draft.Destination);
            Quality.Value = draft.Quality; CustomSize.Value = draft.CustomMaximumLongEdge;
            qualitySection.IsVisible = draft.Format == WMExportFormat.Jpeg8; CustomSize.IsVisible = draft.MaximumLongEdge == -1;
            var available = draft.Format == WMExportFormat.Jpeg8 || draft.Format == WMExportFormat.Png16 && canPng || draft.Format == WMExportFormat.Tiff16 && canTiff;
            pending.IsVisible = transient || !available; pending.Text = transient ? "先应用或取消当前编辑，再导出稳定版本。" : "当前设备不支持所选文件格式。";
            retry.IsVisible = state.ExportTool.FailedMediaIds.Count > 0; retry.IsEnabled = !busy && !transient && available;
            SetActionText(retry, $"仅重试失败的 {state.ExportTool.FailedMediaIds.Count} 张");
            run.IsEnabled = busy || selected > 0 && !transient && available;
            SetActionText(run, busy ? "取消导出" : $"导出 {selected} 张照片");
            var iconName = busy ? "stop-circle" : "export";
            if (run.Tag as string != iconName) { ((StackPanel)run.Content!).Children[0] = MobileVisuals.Icon(iconName, 20, Brushes.White); run.Tag = iconName; }
            ((StackPanel)run.Content!).Children[2].IsVisible = !busy;
            run.Background = busy ? MobileVisuals.Brush("#C53A45") : Accent;
            progressBox.IsVisible = busy; progress.Value = Math.Clamp(state.ActiveJob.Progress, 0, 1); progressLabel.Text = $"正在生成照片 · {progress.Value:P0}";
            results.Children.Clear();
            foreach (var result in state.ExportTool.Results)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("20,*"), ColumnSpacing = 8 };
                row.Children.Add(MobileVisuals.Icon(result.Status == WMExportItemStatus.Succeeded ? "check-circle" : "warning-circle", 18,
                    result.Status == WMExportItemStatus.Succeeded ? MobileVisuals.Primary : MobileVisuals.Brush("#C53A45")));
                var copy = new StackPanel { Spacing = 2 }; var name = MobileVisuals.Text(result.SuggestedFileName, 11, weight: FontWeight.SemiBold); name.TextWrapping = TextWrapping.Wrap; copy.Children.Add(name);
                var error = MobileVisuals.Text(result.ErrorMessage ?? (result.Status == WMExportItemStatus.Succeeded ? "已保存" : "已取消"), 9, MobileVisuals.Muted); error.TextWrapping = TextWrapping.Wrap; copy.Children.Add(error);
                Grid.SetColumn(copy, 1); row.Children.Add(copy); results.Children.Add(row);
            }
            hint.IsVisible = !busy; hint.Text = draft.Destination == WMExportDestinationKind.PlatformDefault ? "完成后保存到设备默认图片目录" : "使用系统选择器选择保存位置";
        }
        finally { syncing = false; }
    }
    private static void StyleChoice(Button button, bool selected)
    {
        button.Background = MobileVisuals.Brush(selected ? "#EEF5FF" : "#F6F8FB"); button.BorderBrush = selected ? Accent : Brushes.Transparent;
        if (button.Content is Grid layer)
        {
            foreach (var check in layer.Children.OfType<Border>().Where(border => border.Tag as string == "choice-check")) check.IsVisible = selected;
            if (layer.Children.OfType<StackPanel>().FirstOrDefault()?.Children.OfType<Border>().FirstOrDefault() is { Child: TextBlock text } mark)
            { mark.Background = selected ? Accent : MobileVisuals.Brush("#E8EDF4"); text.Foreground = selected ? Brushes.White : MobileVisuals.Brush("#5B687A"); }
        }
        AutomationProperties.SetHelpText(button, selected ? "当前选项" : "选择选项");
    }
    private static void SetActionText(Button button, string text)
    { ((StackPanel)button.Content!).Children.OfType<TextBlock>().Single().Text = text; AutomationProperties.SetName(button, text); }
    public void Dispose() { if (disposed) return; disposed = true; Quality.Dispose(); CustomSize.Dispose(); Content = null; }
}
