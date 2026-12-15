using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia;
using Watermark.Razor.Workspace;
using static Watermark.Avalonia.NativeDiagnosticsFormatting;

namespace Watermark.MobileUI;

/// <summary>Original mobile diagnostics layout, using the same owned session and report path as desktop.</summary>
public sealed class MobileDiagnosticsPage : UserControl, IMobileSafeAreaAware, IMobileNavigationGuard, IMobileAsyncPage
{

    private readonly NativeDiagnosticsSession session;
    private readonly MobilePageNavigator shell;
    private readonly CancellationTokenSource lifetime = new();
    private readonly StackPanel page = new(), content = new();
    private readonly Border frame = new() { MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Grid toolbar = new() { ColumnSpacing = 10, RowSpacing = 10, Margin = new(0, 0, 0, 8) };
    private readonly Button back, refresh, export, clear;
    private readonly TextBlock exportTitle = MobileVisuals.Text("导出诊断日志", 13.12, Brushes.White, FontWeight.Bold);
    private readonly TextBlock clearTitle = MobileVisuals.Text("清除", 12.16, MobileVisuals.PrimaryText, FontWeight.Bold);
    private Thickness safe;
    private bool disposed, wide;
    public bool IsBusy => session.IsBusy;
    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public Task PendingAction { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public event Action<string, bool>? Notice;

    public MobileDiagnosticsPage(NativeDiagnosticsServices services, MobilePageNavigator shell)
    {
        this.shell = shell; session = new(services); MobileVisuals.BindToken(this, BackgroundProperty, "WindowBackgroundBrush"); Focusable = true;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        var header = new Grid { ColumnDefinitions = new("48,*,48"), ColumnSpacing = 10, Margin = new(0, 0, 0, 16) };
        back = HeaderAction("返回上一页", "caret-left"); back.Click += async (_, _) => await shell.BackAsync(); header.Children.Add(HeaderSurface(back));
        var titles = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(MobileVisuals.Text("本机诊断", 12, MobileVisuals.PrimaryText, FontWeight.SemiBold));
        var title = MobileVisuals.Text("诊断与日志", 26.4, weight: FontWeight.Bold); titles.Children.Add(title); Grid.SetColumn(titles, 1); header.Children.Add(titles);
        refresh = HeaderAction("重新检测", "arrows-clockwise"); refresh.Click += (_, _) => PendingLoad = RefreshAsync(); var refreshSurface = HeaderSurface(refresh); Grid.SetColumn(refreshSurface, 2); header.Children.Add(refreshSurface); page.Children.Add(header);
        export = Command("导出诊断日志", "file-arrow-up", new StackPanel { Spacing = 2, Children = { exportTitle, MobileVisuals.Text("保存脱敏后的日志与性能报告", 12, MobileVisuals.Brush("#CCFFFFFF")) } }, Brushes.White, MobileVisuals.CtaDark);
        export.Click += (_, _) => PendingAction = ExportAsync(); export.MinHeight = 58; toolbar.Children.Add(export);
        clear = Command("清除", "trash", clearTitle, MobileVisuals.PrimaryText, MobileVisuals.PrimarySoft); clear.MinWidth = 78; clear.BorderThickness = new(0); clear.Click += (_, _) => PendingAction = ClearAsync(); toolbar.Children.Add(clear);
        page.Children.Add(toolbar); page.Children.Add(content); frame.Child = page;
        Content = new ScrollViewer { Content = frame, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        session.Changed += SessionChanged; session.Notice += Report;
        AttachedToVisualTree += (_, _) => { Resize(); PendingLoad = session.ActivateAsync(); };
        DetachedFromVisualTree += (_, _) => session.Deactivate(); SizeChanged += (_, _) => Resize(); Render();
    }
    public Task RefreshAsync() => session.RefreshAsync();
    public Task ExportAsync() => session.ExportAsync();
    public Task ClearAsync() => session.ClearAsync();
    public Task<bool> CanLeaveAsync() => Task.FromResult(!IsBusy);
    private void Report(string message, bool error)
    {
        if (disposed) return; shell.ShowToast(message, error); Notice?.Invoke(message, error);
    }
    private void SessionChanged()
    {
        if (disposed) return;
        if (Dispatcher.UIThread.CheckAccess()) Render(); else Dispatcher.UIThread.Post(() => { if (!disposed) Render(); });
    }
    private void Render()
    {
        if (disposed) return;
        back.IsEnabled = !session.IsBusy; refresh.IsEnabled = export.IsEnabled = clear.IsEnabled = !session.IsRefreshing && !session.IsBusy;
        exportTitle.Text = session.Operation == "export" ? "正在导出…" : "导出诊断日志"; clearTitle.Text = session.Operation == "clear" ? "正在清除…" : "清除";
        content.Children.Clear();
        if (session.Snapshot is not { } snapshot)
        {
            var loading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (session.IsRefreshing) loading.Children.Add(new global::Avalonia.Controls.Shapes.Path { Width = 28, Height = 28, Data = Geometry.Parse("M 14,1.5 A 12.5,12.5 0 1 1 1.5,14"), Stroke = MobileVisuals.Primary, StrokeThickness = 3, StrokeLineCap = PenLineCap.Round, RenderTransform = new RotateTransform(), Classes = { "diagnostic-spinner" } });
            var label = Copy(session.IsRefreshing ? "正在读取本机能力…" : "未取得诊断信息，请重新检测。", 14); loading.Children.Add(label);
            content.Children.Add(new Border { Child = loading, MinHeight = Math.Max(180, Bounds.Height * .48) });
        }
        else
        {
            content.Children.Add(Backend(snapshot)); content.Children.Add(Section("功能状态")); content.Children.Add(Features(snapshot)); content.Children.Add(Section("工作台诊断")); content.Children.Add(TraceCard());
            var note = Copy("日志只保存在本机，导出时由你选择保存位置。报告包含设备能力、工作台事件、性能计数和错误信息；不会包含照片内容、完整文件路径、账号或密钥。", 12.48); note.LineHeight = 19.344; note.Margin = new(4, 16, 4, 0); content.Children.Add(note);
        }
        MobileApplicationForms.RestoreFocus(this, shell, lifetime.Token);
    }
    private Border Backend(WMImagingDiagnosticSnapshot snapshot)
    {
        var body = new StackPanel();
        var status = new Grid { ColumnDefinitions = new("44,*"), ColumnSpacing = 12 };
        status.Children.Add(Glyph(snapshot.NativeBackendLoaded ? "check" : "warning", snapshot.NativeBackendLoaded));
        var copy = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center }; copy.Children.Add(Copy(snapshot.NativeBackendLoaded ? "原生后端已加载" : "原生后端不可用", 16, MobileVisuals.Ink, FontWeight.Bold)); copy.Children.Add(Copy(snapshot.BackendVersion, 13.33)); Grid.SetColumn(copy, 1); status.Children.Add(copy);
        body.Children.Add(new Border { Child = status, BorderBrush = MobileVisuals.Brush("#141E293B"), BorderThickness = new(0, 0, 0, 1), Padding = new(0, 0, 0, 16) });
        var values = Values(wide ? 3 : 2, false, ("设备", snapshot.Platform), ("架构", snapshot.Architecture), ("ABI", snapshot.NativeAbiVersion == 0 ? "—" : snapshot.NativeAbiVersion.ToString()), ("能力位", $"0x{snapshot.CapabilityBits:X8}"), ("可用内存", FormatBytes(snapshot.AvailableMemoryBytes)), ("可用缓存空间", FormatBytes(snapshot.AvailableDiskBytes))); values.Margin = new(0, 18, 0, 0); body.Children.Add(values);
        if (!string.IsNullOrWhiteSpace(snapshot.ErrorMessage))
        {
            var error = new Grid { ColumnDefinitions = new("24,*"), ColumnSpacing = 8 }; error.Children.Add(MobileVisuals.Icon("warning-circle", 24, MobileVisuals.Brush("#8D2D2D"))); var text = Copy(snapshot.ErrorMessage, 12.48, MobileVisuals.Brush("#8D2D2D")); Grid.SetColumn(text, 1); error.Children.Add(text);
            body.Children.Add(new Border { Child = error, Padding = new(12, 10), CornerRadius = new(12), Background = MobileVisuals.Brush("#FFF7F7"), BorderBrush = MobileVisuals.Brush("#2EBE3E3E"), BorderThickness = new(1), Margin = new(0, 14, 0, 0) });
        }
        var card = Card(body, 18); card.BoxShadow = new(new BoxShadow { Blur = 38, OffsetY = 14, Color = Color.Parse("#0F172033") }); return card;
    }
    private static Border Features(WMImagingDiagnosticSnapshot snapshot)
    {
        var body = new StackPanel();
        for (var i = 0; i < snapshot.Features.Count; i++)
        {
            var feature = snapshot.Features[i]; var row = new Grid { ColumnDefinitions = new("44,*,Auto"), ColumnSpacing = 12, MinHeight = 51 };
            row.Children.Add(Glyph(FeatureIcon(feature.Feature), feature.IsAvailable));
            var copy = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center }; copy.Children.Add(Copy(FeatureName(feature.Feature), 16, MobileVisuals.Ink, FontWeight.Bold)); var description = Copy(FeatureDescription(feature), 13.33); description.LineHeight = 18; copy.Children.Add(description); Grid.SetColumn(copy, 1); row.Children.Add(copy);
            var state = new Border { Child = Copy(feature.IsAvailable ? "可用" : "未开放", 11.52, MobileVisuals.Brush(feature.IsAvailable ? "#17734B" : "#687386")), Padding = new(8, 5), CornerRadius = new(999), Background = MobileVisuals.Brush(feature.IsAvailable ? "#E8F6EF" : "#F6F7F9"), VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(state, 2); row.Children.Add(state);
            body.Children.Add(new Border { Child = row, Padding = new(14, 12), BorderBrush = MobileVisuals.Brush("#141E293B"), BorderThickness = new(0, 0, 0, i == snapshot.Features.Count - 1 ? 0 : 1) });
        }
        return Card(body, 0);
    }
    private Border TraceCard()
    {
        var body = new StackPanel { Spacing = 14 };
        if (session.Traces.Count == 0) { var empty = Copy("还没有工作台性能记录。完成一次预览、拼图或导出后会在这里显示。", 12.48); empty.LineHeight = 18.72; body.Children.Add(empty); }
        else
        {
            var latest = session.Traces[0]; body.Children.Add(Values(2, true, ("最近事件", latest.EventName), ("解码", Metric(latest, WMWorkspaceMetricStage.Decode)), ("缩放", Metric(latest, WMWorkspaceMetricStage.Scale)), ("操作重放", Metric(latest, WMWorkspaceMetricStage.Replay)), ("编码", Metric(latest, WMWorkspaceMetricStage.Encode)), ("工作内存", FormatBytes(latest.WorkingMemoryBytes)), ("警告 / 错误", $"{session.Logs.Count(x => x.Level == WMDiagnosticLogLevel.Warning)} / {session.Logs.Count(x => x.Level >= WMDiagnosticLogLevel.Error)}")));
        }
        if (session.Logs.FirstOrDefault(x => x.Level >= WMDiagnosticLogLevel.Warning) is { } problem)
        {
            var copy = new StackPanel { Spacing = 4 }; var red = MobileVisuals.Brush("#8D2D2D"); copy.Children.Add(Copy(problem.Level >= WMDiagnosticLogLevel.Error ? "最近错误" : "最近警告", 11.84, red, FontWeight.Bold)); copy.Children.Add(Copy(problem.EventName, 13.12, red, FontWeight.Bold)); if (!string.IsNullOrWhiteSpace(problem.Message)) copy.Children.Add(Copy(problem.Message, 13.33, MobileVisuals.Brush("#975151")));
            body.Children.Add(new Border { Child = copy, Padding = new(12), CornerRadius = new(12), Background = MobileVisuals.Brush("#FFF7F7"), BorderBrush = MobileVisuals.Brush("#2EBE3E3E"), BorderThickness = new(1) });
        }
        return Card(body, 16);
    }
    private static Grid Values(int columns, bool trace, params (string Title, string Value)[] values)
    {
        var grid = new Grid { ColumnDefinitions = new(string.Join(',', Enumerable.Repeat("*", columns))), RowDefinitions = new(string.Join(',', Enumerable.Repeat("Auto", (values.Length + columns - 1) / columns))), ColumnSpacing = trace ? 12 : 18, RowSpacing = trace ? 12 : 14 };
        for (var i = 0; i < values.Length; i++)
        {
            var cell = new StackPanel { Spacing = trace ? 3 : 4 }; cell.Children.Add(Copy(values[i].Title, trace ? 11.2 : 12)); var value = Copy(values[i].Value, trace ? 12.8 : 16, MobileVisuals.Ink, FontWeight.SemiBold);
            if (!trace) { value.TextWrapping = TextWrapping.NoWrap; value.TextTrimming = TextTrimming.CharacterEllipsis; ToolTip.SetTip(value, values[i].Value); } cell.Children.Add(value); Grid.SetColumn(cell, i % columns); Grid.SetRow(cell, i / columns); grid.Children.Add(cell);
        }
        return grid;
    }
    private static TextBlock Copy(string text, double size, IBrush? brush = null, FontWeight? weight = null) { var label = MobileVisuals.Text(text, size, brush ?? MobileVisuals.Muted, weight); label.TextWrapping = TextWrapping.Wrap; return label; }
    private static TextBlock Section(string text) { var label = Copy(text, 14.4, weight: FontWeight.Bold); label.Margin = new(2, 24, 2, 10); return label; }
    private static Border Card(Control content, double padding) => new() { Child = content, Padding = new(padding), Background = Brushes.White, CornerRadius = new(18), BorderThickness = new(0), BoxShadow = Gallery.MobileGalleryUi.AppleCardShadow };
    private static Border Glyph(string icon, bool ready) => new() { Width = 44, Height = 44, CornerRadius = new(13), Background = MobileVisuals.Brush(ready ? "#E8F6EF" : "#FFF1E8"), Child = MobileVisuals.Icon(icon, 24, MobileVisuals.Brush(ready ? "#17734B" : "#B24E12")) };
    private static Button Command(string name, string icon, Control text, IBrush foreground, IBrush background)
    {
        var body = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }; body.Children.Add(MobileVisuals.Icon(icon, 24, foreground)); body.Children.Add(text);
        var button = MobileApplicationForms.Action(name, "", background, foreground); button.Content = body; button.CornerRadius = new(14); button.Padding = new(16, 8); return button;
    }
    private static Button HeaderAction(string name, string icon)
    {
        var circle = Gallery.MobileGalleryUi.FrostedSurface(
            MobileVisuals.Icon(icon, 20),
            new CornerRadius(19),
            Watermark.Avalonia.Controls.FrostedGlassTone.Button,
            Watermark.Avalonia.Controls.FrostedShadowLevel.Button,
            liveBlur: true,
            blurSigma: 14);
        circle.Width = 38;
        circle.Height = 38;
        circle.HorizontalAlignment = HorizontalAlignment.Center;
        circle.VerticalAlignment = VerticalAlignment.Center;
        var button = MobileMotion.CapsuleButton(MobileVisuals.Button(name, circle));
        button.Width = button.Height = button.MinHeight = 44;
        button.Padding = new(0);
        button.ClipToBounds = false;
        return button;
    }
    private static Border HeaderSurface(Button button) => new() { Child = button, Width = 44, Height = 44, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, ClipToBounds = false };
    public void ApplySafeArea(Thickness padding) { safe = padding; Resize(); }
    private void Resize()
    {
        var viewport = MobileViewport.Width(this); var next = viewport >= 720; var changed = wide != next; wide = next;
        frame.Padding = new(Math.Max(18, safe.Left), 18 + safe.Top, Math.Max(18, safe.Right), 96 + safe.Bottom);
        var stacked = viewport <= 420; toolbar.ColumnDefinitions = new(stacked ? "*" : "*,Auto"); toolbar.RowDefinitions = new(stacked ? "Auto,Auto" : "Auto"); Grid.SetColumn(clear, stacked ? 0 : 1); Grid.SetRow(clear, stacked ? 1 : 0); clear.MinHeight = stacked ? 48 : 58;
        if (changed || session.Snapshot is null) Render();
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true; session.Changed -= SessionChanged; session.Notice -= Report; lifetime.Cancel();
        PendingDisposal = DrainAsync(); async Task DrainAsync() { try { await session.DisposeAsync(); } finally { lifetime.Dispose(); } }
    }
}
