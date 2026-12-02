using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using static Watermark.Avalonia.NativeDiagnosticsFormatting;

namespace Watermark.Avalonia.Controls;

/// <summary>Native presentation of the existing diagnostic snapshot, local logs and report exporter.</summary>
public sealed class DiagnosticsControls : Grid, IAsyncDisposable
{
    private readonly NativeDiagnosticsSession session;
    private readonly StackPanel body = new() { Spacing = 12, Margin = new Thickness(18, 0, 18, 96), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button refresh, export, clear;
    private readonly Grid toolbar = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
    private readonly TextBlock loading = Label("正在读取本机能力…", 13);
    private bool disposed, wide;
    private WMImagingDiagnosticSnapshot? snapshot => session.Snapshot;
    private IReadOnlyList<WMWorkspaceTraceEvent> traces => session.Traces;
    private IReadOnlyList<WMDiagnosticLogEvent> logs => session.Logs;
    private bool refreshing => session.IsRefreshing;
    private bool busy => session.IsBusy;
    private string? operation => session.Operation;
    public event Action<string, bool>? Notice;
    public event Func<Task>? ReturnRequested;

    public DiagnosticsControls(NativeDiagnosticsServices services, bool showBackButton = true)
    {
        session = new(services); session.Changed += SessionChanged; session.Notice += Report; Background = Brush("#F4F6F8"); RowDefinitions = new RowDefinitions("Auto,*");
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions(showBackButton ? "48,*,48" : "*,48"), ColumnSpacing = 10, Margin = new Thickness(18), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (showBackButton)
        {
            var back = Command("返回", "arrow-left", () => ReturnRequested?.Invoke() ?? Task.CompletedTask); back.Width = back.Height = 48; heading.Children.Add(back);
        }
        var title = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center }; title.Children.Add(Label("本机诊断", 12));
        title.Children.Add(new TextBlock { Text = "诊断与日志", FontSize = 26, FontWeight = FontWeight.SemiBold, Foreground = Brush("#172033") }); Grid.SetColumn(title, showBackButton ? 1 : 0); heading.Children.Add(title);
        refresh = Command("重新检测", "arrows-clockwise", RefreshAsync); refresh.Width = refresh.Height = 48; Grid.SetColumn(refresh, showBackButton ? 2 : 1); heading.Children.Add(refresh); Children.Add(heading);
        var scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1); Children.Add(scroll);
        export = Command("导出诊断日志", "file-arrow-up", ExportAsync); export.Background = Brush("#155FCF"); export.Foreground = Brushes.White; export.MinHeight = 58;
        ((StackPanel)export.Content!).Children[1] = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children =
        {
            new TextBlock { Text = "导出诊断日志", FontSize = 13, FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = "保存脱敏后的日志与性能报告", FontSize = 10, Foreground = Brush("#BDFFFFFF") }
        } };
        clear = Command("清除", "trash", ClearAsync); clear.Background = Brush("#EEF4FD"); clear.Foreground = Brush("#155FCF"); clear.MinHeight = 58;
        toolbar.Children.Add(export); Grid.SetColumn(clear, 1); toolbar.Children.Add(clear);
        SizeChanged += (_, _) => { var next = Bounds.Width >= 720; if (wide != next) { wide = next; Render(); } };
        Render();
    }
    public Task ActivateAsync() => session.ActivateAsync();
    public void Deactivate() => session.Deactivate();
    public Task RefreshAsync() => session.RefreshAsync();
    public Task ExportAsync() => session.ExportAsync();
    public Task ClearAsync() => session.ClearAsync();
    private void SessionChanged()
    {
        if (disposed) return;
        if (global::Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) Render();
        else global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!disposed) Render(); });
    }
    private void Render()
    {
        body.Children.Clear(); body.Children.Add(toolbar);
        refresh.IsEnabled = export.IsEnabled = clear.IsEnabled = !refreshing && !busy;
        SetCommandText(export, operation == "export" ? "正在导出…" : "导出诊断日志"); SetCommandText(clear, operation == "clear" ? "正在清除…" : "清除");
        if (snapshot is null)
        {
            loading.Text = refreshing ? "正在读取本机能力…" : "未取得诊断信息，请重新检测。";
            loading.HorizontalAlignment = HorizontalAlignment.Center; loading.Margin = new Thickness(18, 80); body.Children.Add(loading); return;
        }
        var backend = new StackPanel { Spacing = 16 };
        var status = new Grid { ColumnDefinitions = new ColumnDefinitions("44,*"), ColumnSpacing = 12 };
        status.Children.Add(Glyph(snapshot.NativeBackendLoaded ? "check" : "warning", snapshot.NativeBackendLoaded));
        var copy = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(new TextBlock { Text = snapshot.NativeBackendLoaded ? "原生后端已加载" : "原生后端不可用", FontWeight = FontWeight.SemiBold, Foreground = Brush("#172033") });
        copy.Children.Add(Label(snapshot.BackendVersion, 12)); Grid.SetColumn(copy, 1); status.Children.Add(copy); backend.Children.Add(status);
        backend.Children.Add(new Border { Height = 1, Background = Brush("#142E293B") });
        backend.Children.Add(Values(wide ? 3 : 2, ("设备", snapshot.Platform), ("架构", snapshot.Architecture), ("ABI", snapshot.NativeAbiVersion == 0 ? "—" : snapshot.NativeAbiVersion.ToString()),
            ("能力位", $"0x{snapshot.CapabilityBits:X8}"), ("可用内存", FormatBytes(snapshot.AvailableMemoryBytes)), ("可用缓存空间", FormatBytes(snapshot.AvailableDiskBytes))));
        if (!string.IsNullOrWhiteSpace(snapshot.ErrorMessage)) backend.Children.Add(Problem("后端信息", snapshot.ErrorMessage));
        body.Children.Add(Card(backend)); body.Children.Add(Section("功能状态"));
        var features = new StackPanel();
        foreach (var feature in snapshot.Features)
        {
            var last = feature == snapshot.Features[^1];
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("44,*,Auto"), ColumnSpacing = 12, MinHeight = last ? 52 : 51, Margin = new Thickness(14, 12) };
            row.Children.Add(Glyph(FeatureIcon(feature.Feature), feature.IsAvailable));
            var info = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = FeatureName(feature.Feature), FontWeight = FontWeight.SemiBold, Foreground = Brush("#172033"), TextWrapping = TextWrapping.Wrap });
            info.Children.Add(Label(FeatureDescription(feature), 12)); Grid.SetColumn(info, 1); row.Children.Add(info);
            var available = new Border { Child = new TextBlock { Text = feature.IsAvailable ? "可用" : "未开放", FontSize = 11 }, Padding = new Thickness(8, 5), CornerRadius = new CornerRadius(20),
                Background = Brush(feature.IsAvailable ? "#E8F6EF" : "#F6F7F9"), VerticalAlignment = VerticalAlignment.Center };
            global::Avalonia.Controls.Documents.TextElement.SetForeground(available, Brush(feature.IsAvailable ? "#17734B" : "#687386")); Grid.SetColumn(available, 2); row.Children.Add(available);
            features.Children.Add(new Border { Child = row, BorderBrush = Brush("#142E293B"), BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1) });
        }
        body.Children.Add(Card(features, 0)); body.Children.Add(Section("工作台诊断"));
        var trace = new StackPanel { Spacing = 14 };
        if (traces.Count == 0) trace.Children.Add(Label("还没有工作台性能记录。完成一次预览、拼图或导出后会在这里显示。", 12));
        else
        {
            var latest = traces[0];
            string Metric(WMWorkspaceMetricStage stage) => NativeDiagnosticsFormatting.Metric(latest, stage);
            trace.Children.Add(Values(2, ("最近事件", latest.EventName), ("解码", Metric(WMWorkspaceMetricStage.Decode)), ("缩放", Metric(WMWorkspaceMetricStage.Scale)),
                ("操作重放", Metric(WMWorkspaceMetricStage.Replay)), ("编码", Metric(WMWorkspaceMetricStage.Encode)), ("工作内存", FormatBytes(latest.WorkingMemoryBytes)),
                ("警告 / 错误", $"{logs.Count(item => item.Level == WMDiagnosticLogLevel.Warning)} / {logs.Count(item => item.Level >= WMDiagnosticLogLevel.Error)}")));
        }
        if (logs.FirstOrDefault(item => item.Level >= WMDiagnosticLogLevel.Warning) is { } problem)
            trace.Children.Add(Problem(problem.Level >= WMDiagnosticLogLevel.Error ? "最近错误" : "最近警告", problem.EventName + "\n" + problem.Message));
        body.Children.Add(Card(trace)); body.Children.Add(Label("日志只保存在本机，导出时由你选择保存位置。报告包含设备能力、工作台事件、性能计数和错误信息；不会包含照片内容、完整文件路径、账号或密钥。", 12));
    }
    private static void SetCommandText(Button button, string text)
    {
        var label = ((StackPanel)button.Content!).Children[1];
        if (label is StackPanel copy) label = copy.Children[0];
        ((TextBlock)label).Text = text;
    }
    private Button Command(string label, string icon, Func<Task> action)
    {
        var body = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(new PhosphorIcon(icon) { VerticalAlignment = VerticalAlignment.Center }); body.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = body, CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 8), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center };
        if (label is "返回" or "重新检测") { body.Children.RemoveAt(1); button.Padding = new Thickness(0); }
        AutomationProperties.SetName(button, label); ToolTip.SetTip(button, label);
        button.Click += async (_, _) => { if (!disposed) await action(); }; return button;
    }
    private static Border Glyph(string icon, bool ready)
    {
        var glyph = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(13), Background = Brush(ready ? "#E8F6EF" : "#FFF1E8"),
            Child = new PhosphorIcon(icon) { Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(glyph, Brush(ready ? "#17734B" : "#B24E12")); return glyph;
    }
    private static Grid Values(int columns, params (string Title, string Value)[] values)
    {
        var grid = new Grid { ColumnSpacing = 18, RowSpacing = 14 };
        for (var i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var i = 0; i < (values.Length + columns - 1) / columns; i++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var i = 0; i < values.Length; i++)
        {
            var cell = new StackPanel { Spacing = 4 }; cell.Children.Add(Label(values[i].Title, 11));
            cell.Children.Add(new TextBlock { Text = values[i].Value, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Brush("#172033"), TextWrapping = TextWrapping.Wrap });
            Grid.SetRow(cell, i / columns); Grid.SetColumn(cell, i % columns); grid.Children.Add(cell);
        }
        return grid;
    }
    private static Border Problem(string title, string text)
    {
        var problem = new Border { Child = new StackPanel { Spacing = 4, Children = { new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold }, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12 } } },
            Padding = new Thickness(12), CornerRadius = new CornerRadius(12), Background = Brush("#FFF7F7"), BorderBrush = Brush("#2EBE3E3E"), BorderThickness = new Thickness(1) };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(problem, Brush("#8D2D2D")); return problem;
    }
    private static Border Card(Control content, double padding = 18) => new() { Child = content, Padding = new Thickness(padding), CornerRadius = new CornerRadius(18), Background = Brushes.White, BorderBrush = Brush("#142E293B"), BorderThickness = new Thickness(1) };
    private static TextBlock Section(string text) => new() { Text = text, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Brush("#687386"), Margin = new Thickness(2, 12, 2, 0) };
    private static TextBlock Label(string text, double size) => new() { Text = text, FontSize = size, Foreground = Brush("#687386"), TextWrapping = TextWrapping.Wrap };
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private void Report(string text, bool error = false) { if (!disposed) Notice?.Invoke(text, error); }
    public async ValueTask DisposeAsync()
    {
        if (!disposed) { disposed = true; session.Changed -= SessionChanged; session.Notice -= Report; }
        await session.DisposeAsync();
    }
}
