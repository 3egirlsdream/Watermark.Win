using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Razor.Components.Dashboard;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>All four modules of the existing read-only operations dashboard.</summary>
public sealed partial class AdminDashboardControls : Grid, IAsyncDisposable
{
    private static readonly string[] Palette = ["#2864FF", "#00A892", "#F18C3C", "#CB5D78", "#7566D9", "#4C8D9B", "#AD7B45"];
    private static readonly FontFamily Serif = new("Iowan Old Style,Songti SC,SimSun,serif");
    private readonly Grid shell = new() { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*") };
    private readonly StackPanel denied = new() { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(32) };
    private readonly TextBlock updated;
    private readonly TextBlock summary;
    private readonly TextBlock error;
    private readonly Border validation;
    private readonly TextBlock title;
    private readonly CalendarDatePicker start, end;
    private readonly StackPanel content = new() { Spacing = 14, MaxWidth = 1480 };
    private readonly Dictionary<WMAdminDashboardRangePreset, Button> presets = [];
    private readonly Dictionary<WMAdminDashboardTab, Button> tabs = [];
    private readonly Button refresh;
    private readonly Grid filters;
    private readonly Grid header;
    private readonly StackPanel navigation;
    private readonly StackPanel heading, actions;
    private readonly Grid range;
    private readonly Border firstDate, lastDate;
    private readonly bool mobilePresentation;
    private readonly ProgressBar progress = new() { IsIndeterminate = true, Height = 2, Foreground = Brush("#2864FF"), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Top };
    private DashboardOverview? renderedData;
    private WMAdminDashboardTab renderedTab;
    private string? renderedStatus;
    private int renderedWidth = -1, queued;
    private bool syncing, disposed;
    public WMAdminDashboardSession Session { get; }
    public Func<double>? LayoutViewportWidth { get; init; }
    private double ViewportWidth => LayoutViewportWidth?.Invoke() ?? Bounds.Width;
    public event Func<Task>? ReturnRequested;
    public event Action<string, bool>? Notice;

    public AdminDashboardControls(IWMAdminDashboardService service, Func<DateTime>? today = null, bool mobilePresentation = false, bool showClose = true)
    {
        this.mobilePresentation = mobilePresentation;
        Session = new(service, today); Session.Changed += QueueRender;
        Session.Notice += message => Dispatcher.UIThread.Post(() => { if (!disposed) Notice?.Invoke(message, true); });
        updated = mobilePresentation ? Text("", 10, "#8D8F89", mono: true) : DesktopText("", 10, 15, "#8D8F89", mono: true);
        summary = mobilePresentation ? Text("", 11, "#999A94", mono: true) : DesktopText("", 11, 16.5, "#999A94", mono: true);
        error = mobilePresentation ? Text("", 11, "#A84840") : DesktopText("", 11, 16.5, "#A84840");
        title = mobilePresentation ? Text("运营看板", 38, serif: true, weight: FontWeight.SemiBold) : DesktopTitle("运营看板", 38, 39.9);
        start = Date("起始日期", mobilePresentation, () => Session.Today);
        end = Date("结束日期", mobilePresentation, () => Session.Today);
        Children.Add(new DashboardPaper(mobilePresentation));
        if (mobilePresentation) Children.Add(shell);
        else
        {
            UseLayoutRounding = false;
            Children.Add(BuildDesktopScroll());
        }
        Children.Add(denied);
        global::Avalonia.Controls.Documents.TextElement.SetForeground(this, Brush("#222A35"));
        if (!mobilePresentation) global::Avalonia.Controls.Documents.TextElement.SetFontFamily(this, DesktopSans);
        header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(44, 24, 44, 18), ColumnSpacing = 24 };
        heading = new StackPanel { Spacing = mobilePresentation ? 7 : 0, HorizontalAlignment = mobilePresentation ? HorizontalAlignment.Stretch : HorizontalAlignment.Left };
        var kicker = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        kicker.Children.Add(new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = Brush("#F18C3C"), VerticalAlignment = VerticalAlignment.Center });
        var kickerCopy = mobilePresentation ? Text("LIGHTFRAME OPERATIONS", 9, "#8A755C", mono: true) : DesktopText("LIGHTFRAME OPERATIONS", 9, 13.5, "#8A755C", mono: true);
        if (!mobilePresentation) kickerCopy.LetterSpacing = 1.53;
        kicker.Children.Add(kickerCopy); heading.Children.Add(kicker);
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 }; titleRow.Children.Add(title);
        var chip = mobilePresentation
            ? new Border { Child = Text("管理员", 10, "#2864FF"), Background = Brush("#E6EBFA"), Padding = new Thickness(8, 4), CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Center }
            : new Border { Child = DesktopText("管理员", 12, 20, "#FFFFFF"), Background = Brush("#4318FF"), Width = 60, Height = 24,
                CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(chip);
        var subtitle = mobilePresentation ? Text("从流量抵达内容，再到会员转化的一体化观测面板。", 12, "#777973")
            : DesktopText("从流量抵达内容，再到会员转化的一体化观测面板。", 12, 18, "#777973");
        if (!mobilePresentation)
        {
            titleRow.Margin = new Thickness(0, 3, 0, 0);
            subtitle.Margin = new Thickness(0, 7, 0, 0);
            ((TextBlock)chip.Child!).TextAlignment = TextAlignment.Center;
            ((TextBlock)chip.Child!).VerticalAlignment = VerticalAlignment.Center;
        }
        heading.Children.Add(titleRow); heading.Children.Add(subtitle); header.Children.Add(heading);
        actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Top }; updated.VerticalAlignment = VerticalAlignment.Center; updated.Margin = new Thickness(0, 0, 7, 0); actions.Children.Add(updated);
        refresh = Icon("刷新数据", "arrows-clockwise", () => Session.LoadAsync(true)); actions.Children.Add(refresh);
        if (showClose) actions.Children.Add(Icon("关闭看板", "x", () => ReturnRequested?.Invoke() ?? Task.CompletedTask));
        Grid.SetColumn(actions, 1); header.Children.Add(actions);
        var headerTint = new Border { Child = header, Background = Brush("#D1F4F2EC"), BorderBrush = Brush("#1F222A35"), BorderThickness = new Thickness(0, 0, 0, 1) };
        var headerSurface = mobilePresentation ? (Control)headerTint : BuildDesktopHeader(headerTint);
        shell.Children.Add(headerSurface);
        var body = mobilePresentation ? new Grid { RowDefinitions = new("Auto,Auto,Auto,Auto") } : shell;
        var rowOffset = mobilePresentation ? 0 : 1;
        if (mobilePresentation)
        {
            shell.RowDefinitions = new("Auto,*");
            var bodyScroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            AutomationProperties.SetAutomationId(bodyScroll, "admin-mobile-body"); Grid.SetRow(bodyScroll, 1); shell.Children.Add(bodyScroll);
        }
        filters = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), ColumnSpacing = 14, RowSpacing = 10, Margin = new Thickness(44, 12) };
        var presetRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var (value, label, width) in new[] { (WMAdminDashboardRangePreset.SevenDays, "近 7 天", 53.0390625), (WMAdminDashboardRangePreset.ThirtyDays, "近 30 天", 59.9765625),
            (WMAdminDashboardRangePreset.NinetyDays, "近 90 天", 59.15625), (WMAdminDashboardRangePreset.ThisYear, "本年", 42d), (WMAdminDashboardRangePreset.Custom, "自定义", 53d) })
        {
            var button = Command(label, () => Session.SelectPresetAsync(value));
            button.FontSize = 11; button.Padding = new Thickness(10, 7); button.CornerRadius = new CornerRadius(7);
            if (!mobilePresentation)
            {
                button.Width = width; button.Height = 30.5; button.MinWidth = button.MinHeight = 0;
                SetCaption(button, label, 11, 16.5);
                Id(button, "preset" + (int)value);
            }
            presets[value] = button; presetRow.Children.Add(new Border { Child = button, CornerRadius = new(7) });
        }
        filters.Children.Add(new Border { Child = new ScrollViewer { Content = presetRow, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }, Background = Brush("#0E222A35"), CornerRadius = new CornerRadius(10), Padding = new Thickness(3) });
        range = new Grid { ColumnDefinitions = new("Auto,Auto,Auto"), ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var rangeArrow = mobilePresentation ? Text("→", 11, "#999A94") : DesktopText("→", 11, 16.5, "#999A94");
        if (!mobilePresentation) { rangeArrow.Width = 11; rangeArrow.TextAlignment = TextAlignment.Center; }
        rangeArrow.VerticalAlignment = VerticalAlignment.Center;
        firstDate = DateField("起始", start, mobilePresentation); lastDate = DateField("结束", end, mobilePresentation);
        range.Children.Add(firstDate); Grid.SetColumn(rangeArrow, 1); range.Children.Add(rangeArrow); Grid.SetColumn(lastDate, 2); range.Children.Add(lastDate); Grid.SetColumn(range, 1); filters.Children.Add(range);
        summary.HorizontalAlignment = HorizontalAlignment.Right; summary.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(summary, 2); filters.Children.Add(summary);
        var filterBorder = new Border { Child = filters, Background = Brush("#85FFFFFF"), BorderBrush = Brush("#1F222A35"), BorderThickness = new Thickness(0, 0, 0, 1) }; Grid.SetRow(filterBorder, rowOffset); body.Children.Add(filterBorder);
        validation = new Border { Background = Brush("#F8E7E4"), Padding = new Thickness(44, 8), IsVisible = false };
        if (mobilePresentation) validation.Child = error;
        else
        {
            var warning = new PhosphorIcon("warning-circle") { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
            global::Avalonia.Controls.Documents.TextElement.SetForeground(warning, Brush("#A84840"));
            validation.Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { warning, error } };
        }
        Grid.SetRow(validation, rowOffset + 1); body.Children.Add(validation);
        navigation = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(44, 0) };
        foreach (var (value, label, icon) in new[] { (WMAdminDashboardTab.Overview, "概览", "squares-four"), (WMAdminDashboardTab.Traffic, "流量", "chart-line"), (WMAdminDashboardTab.Content, "内容", "images"), (WMAdminDashboardTab.Commerce, "商业", "money-wavy") })
        {
            var button = Command(label, () => { Session.SelectTab(value); return Task.CompletedTask; }, icon);
            button.Padding = new Thickness(16, 12, 16, 10); button.CornerRadius = new CornerRadius(0); button.BorderThickness = new Thickness(0, 0, 0, 2);
            if (!mobilePresentation)
            {
                button.Width = 87; button.Height = 48;
                SetCaption(button, label, 16, 24);
                Id(button, "tab" + (int)value);
            }
            tabs[value] = button; navigation.Children.Add(button);
        }
        var navBorder = new Border { Child = new ScrollViewer { Content = navigation, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }, BorderBrush = Brush("#1F222A35"), BorderThickness = new Thickness(0, 0, 0, 1) };
        if (!mobilePresentation) navigation.Margin = new Thickness(44, 0, 44, -1);
        Grid.SetRow(navBorder, rowOffset + 2); body.Children.Add(navBorder);
        var main = new Grid(); content.Margin = new Thickness(44, 22, 44, 42);
        main.Children.Add(mobilePresentation ? content : new Border { Child = content, MaxWidth = 1480 });
        main.Children.Add(progress); Grid.SetRow(main, rowOffset + 3); body.Children.Add(main);
        if (!mobilePresentation)
        {
            filters.RowSpacing = 14;
            filters.SizeChanged += (_, args) => ArrangeDesktopFilters(args.NewSize.Width);
            Id(shell, "shell"); Id(headerSurface, "header"); Id(heading, "heading"); Id(kicker, "kicker");
            Id(title, "title"); Id(chip, "chip"); Id(subtitle, "subtitle"); Id(actions, "actions"); Id(updated, "updated");
            Id(refresh, "refresh"); Id(filterBorder, "filter"); Id(filters.Children[0], "presets"); Id(range, "range");
            Id(firstDate, "firstDate"); Id(lastDate, "lastDate"); Id(start, "firstInput"); Id(end, "lastInput");
            Id(rangeArrow, "arrow"); Id(summary, "summary"); Id(navBorder, "tabs"); Id(main.Children[0], "body");
            Id(progress, "refreshLine"); progress.MaxWidth = 1480; progress.MinHeight = 0;
        }
        if (mobilePresentation)
            foreach (var picker in new[] { start, end }) picker.TemplateApplied += (_, args) => { if (args.NameScope.Find<Popup>("PART_Popup") is { } popup) popup.ShouldUseOverlayLayer = true; };
        var mark = new Border { Child = new PhosphorIcon("shield-check") { Width = 34, Height = 34, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, Width = 72, Height = 72, Background = Brushes.White, CornerRadius = new CornerRadius(18), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(mark, Brush("#2864FF")); denied.Children.Add(mark);
        denied.Children.Add(Text("ADMINISTRATOR ACCESS", 9, "#8A755C", mono: true)); denied.Children.Add(Text("此区域仅对管理员开放", 28, serif: true, weight: FontWeight.SemiBold));
        denied.Children.Add(Text("当前账号没有查看运营数据的权限，系统不会发起任何统计请求。", 12, "#7F817B"));
        foreach (var text in denied.Children.OfType<TextBlock>()) text.TextAlignment = TextAlignment.Center;
        var back = Command("返回工作台", () => ReturnRequested?.Invoke() ?? Task.CompletedTask); back.Background = Brush("#2864FF"); back.Foreground = Brushes.White; back.HorizontalAlignment = HorizontalAlignment.Center; back.Padding = new Thickness(16, 8); denied.Children.Add(back);
        start.SelectedDateChanged += async (_, _) => { if (!syncing && !disposed && start.SelectedDate != Session.StartDateInput) await Session.ChangeDateAsync(true, start.SelectedDate, !mobilePresentation); };
        end.SelectedDateChanged += async (_, _) => { if (!syncing && !disposed && end.SelectedDate != Session.EndDateInput) await Session.ChangeDateAsync(false, end.SelectedDate, !mobilePresentation); };
        SizeChanged += (_, _) => Render(); Render();
    }
    public Task ActivateAsync() => Session.ActivateAsync();
    public void Deactivate()
    {
        CloseDatePickers();
        Session.Deactivate();
        if (!mobilePresentation) Render();
    }
    public bool CloseDatePickers()
    {
        var open = start.IsDropDownOpen || end.IsDropDownOpen; start.IsDropDownOpen = end.IsDropDownOpen = false; return open;
    }
    public void RefreshAuthorization() { Session.RefreshAuthorization(); if (!disposed) Render(); }
    private void QueueRender()
    {
        if (Interlocked.Exchange(ref queued, 1) != 0) return;
        Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref queued, 0); if (!disposed) Render(); });
    }
    private void Render()
    {
        if (disposed) return;
        var authorized = Session.IsAuthorized; shell.IsVisible = authorized; denied.IsVisible = !authorized;
        if (!authorized)
        {
            CloseDatePickers();
            if (!mobilePresentation) progress.IsIndeterminate = progress.IsVisible = false;
            content.Children.Clear();
            renderedData = null;
            renderedStatus = null;
            return;
        }
        var width = ViewportWidth; var inset = Math.Clamp(width * .03, 18, 44);
        header.Margin = new Thickness(inset, 24, inset, 18);
        navigation.Margin = mobilePresentation ? new Thickness(inset, 0) : new Thickness(inset, 0, inset, -1);
        title.FontSize = Math.Clamp(width * .03, 27, 38); content.Margin = new Thickness(inset, 22, inset, 42);
        filters.Margin = new Thickness(inset, 12);
        summary.Text = $"{Session.StartDate:yyyy.MM.dd} — {Session.EndDate:yyyy.MM.dd} · {Session.RangeDays} 天";
        var stacked = width <= 720; var wrapped = width <= 980;
        if (mobilePresentation)
        {
            Grid.SetColumnSpan(heading, stacked ? 2 : 1); header.ColumnSpacing = stacked ? 0 : 24;
            actions.Margin = stacked ? new Thickness(0, -10, -4, 0) : new Thickness(0);
            var compactDates = width <= 470;
            SetDateWidths(compactDates, 166, 122);
            ArrangeFilters(stacked, wrapped, wrapped);
        }
        else
        {
            title.LineHeight = title.FontSize * 1.05;
            title.LetterSpacing = title.FontSize * -.045;
            header.ColumnSpacing = stacked ? 0 : 24;
            Grid.SetColumnSpan(heading, stacked ? 2 : 1);
            actions.HorizontalAlignment = HorizontalAlignment.Right;
            actions.Margin = stacked ? new Thickness(0, -10, 14 - inset, 0) : default;
            SetDateWidths(Bounds.Width < 300, 114.4453125, 70);
            ArrangeDesktopFilters(filters.Bounds.Width > 0 ? filters.Bounds.Width : Bounds.Width - 2 * inset);
        }
        syncing = true; start.DisplayDateEnd = end.DisplayDateEnd = Session.Today;
        start.SelectedDate = Session.StartDateInput; end.SelectedDate = Session.EndDateInput; syncing = false;
        error.Text = Session.FilterError ?? ""; validation.Padding = new Thickness(inset, 8); validation.IsVisible = Session.FilterError is not null;
        updated.Text = Session.Data is null ? "" : $"更新于 {Session.Data.Range.GeneratedAt:MM-dd HH:mm}"; updated.IsVisible = width > 720 && (mobilePresentation || Session.Data is not null);
        refresh.IsEnabled = !Session.IsLoading; progress.IsVisible = Session.IsLoading && Session.Data is not null;
        if (!mobilePresentation)
        {
            refresh.Opacity = Session.IsLoading ? .38 : 1;
            progress.IsIndeterminate = progress.IsVisible;
        }
        foreach (var (key, button) in presets)
        {
            var selected = key == Session.Preset; button.Background = selected ? Brushes.White : Brushes.Transparent; button.Foreground = Brush(selected ? "#2864FF" : "#71736E"); button.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
            if (!mobilePresentation) ApplyCaptionStyle(button, selected);
            if (button.Parent is Border surface) surface.BoxShadow = selected ? new(new BoxShadow { Blur = 8, OffsetY = 2, Color = Color.Parse("#1A222A35") }) : default;
        }
        foreach (var (key, button) in tabs)
        {
            var selected = key == Session.Tab; button.Foreground = Brush(selected ? "#2864FF" : "#777973"); button.BorderBrush = selected ? Brush("#2864FF") : Brushes.Transparent; button.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
            if (!mobilePresentation) ApplyCaptionStyle(button, selected);
        }
        var bucket = width <= 470 ? 0 : width <= 620 ? 1 : width <= 720 ? 2 : width <= 980 ? 3 : 4;
        var status = Session.Data is null ? Session.IsLoading ? "loading" : Session.ErrorMessage ?? "empty" : "data";
        if (ReferenceEquals(renderedData, Session.Data) && renderedTab == Session.Tab && renderedWidth == bucket && renderedStatus == status) return;
        renderedData = Session.Data; renderedTab = Session.Tab; renderedWidth = bucket; renderedStatus = status; content.Children.Clear();
        if (Session.Data is not { } data)
        {
            if (Session.IsLoading)
            {
                var skeletonColumns = width <= 470 ? 1 : width <= 980 ? 2 : 4;
                var skeletons = Columns(skeletonColumns, 12);
                for (var i = 0; i < 8; i++)
                {
                    var card = mobilePresentation ? MobileSkeleton() : DesktopSkeleton();
                    card.MinHeight = 132; Add(skeletons, card, i, skeletonColumns);
                    if (!mobilePresentation) Id(card, "skeleton" + i);
                }
                content.Children.Add(skeletons);
                if (!mobilePresentation)
                {
                    Id(skeletons, "skeletons");
                    content.Children.Add(DesktopLoading());
                    return;
                }
                var loading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 38) };
                loading.Children.Add(new global::Avalonia.Controls.Shapes.Path { Width = 34, Height = 34, Data = Geometry.Parse("M 17,1.5 A 15.5,15.5 0 1 1 1.5,17"), Stroke = Brush("#2864FF"), StrokeThickness = 3, StrokeLineCap = PenLineCap.Round, RenderTransform = new RotateTransform(), Classes = { "diagnostic-spinner" } });
                var copy = Text("正在汇总运营数据…", 12, "#969892"); copy.VerticalAlignment = VerticalAlignment.Center; loading.Children.Add(copy); content.Children.Add(loading);
            }
            else
            {
                if (!mobilePresentation)
                {
                    if (Session.ErrorMessage is not null) content.Children.Add(DesktopError());
                    return;
                }
                var failed = new StackPanel { Spacing = 9, MinHeight = 210, HorizontalAlignment = HorizontalAlignment.Center };
                failed.Children.Add(new PhosphorIcon("cloud-warning") { Width = 34, Height = 34, HorizontalAlignment = HorizontalAlignment.Center });
                failed.Children.Add(Text("数据暂时没有抵达", 22, serif: true)); failed.Children.Add(Text(Session.ErrorMessage ?? "服务端没有返回可用数据", 12, "#969892"));
                var retry = Command("重新加载", () => Session.LoadAsync(true)); retry.HorizontalAlignment = HorizontalAlignment.Center; retry.Background = Brush("#2864FF"); retry.Foreground = Brushes.White; failed.Children.Add(retry); content.Children.Add(failed);
            }
            return;
        }
        var s = data.Summary;
        var daily = data.DailySeries.Select(item => item.Date.ToString("MM-dd")).ToArray();
        DashboardChartSeries Series(string name, string color, IEnumerable<double> values) => new() { Name = name, Color = color, Values = values.ToArray() };
        IReadOnlyList<DashboardChartSeries> Visits() => [Series("访问", "#2864FF", data.DailySeries.Select(item => (double)item.Visits))];
        IReadOnlyList<DashboardChartSeries> Counts(IReadOnlyList<DashboardCountItem> items, bool canvas = false) => items.Select((item, i) => Series(canvas ? CanvasLabel(item.Name) : item.Name, Palette[i % Palette.Length], [item.Count])).ToArray();
        Control Chart(string eyebrow, string heading, string note, DashboardChartType type, IReadOnlyList<DashboardChartSeries> series, string aria, IReadOnlyList<string>? labels = null, string suffix = "", bool currency = false) =>
            DataCard(eyebrow, heading, note, new DashboardChartControls(type, labels ?? daily, series, aria, suffix, currency,
                narrow: width <= 620, desktopPresentation: !mobilePresentation));
        var two = width <= 720 ? 1 : 2; var grid = Columns(two, 14);
        if (Session.Tab == WMAdminDashboardTab.Overview)
        {
            var kpis = new[] { ("用户总量", $"{s.TotalUsers:N0}", $"本期新增 {s.NewUsers:N0}", "users", "#2864FF"), ("有效会员", $"{s.ActiveVipUsers:N0}", "当前会员库存", "crown", "#D38A27"),
                ("访问次数", $"{s.Visits:N0}", $"{Session.RangeDays} 天汇总", "pulse", "#00A892"), ("实收金额", $"¥{s.PaidRevenue:N2}", $"{s.PaidOrders:N0} 笔实付", "money", "#CB5D78"),
                ("模板总量", $"{s.TotalTemplates:N0}", $"本期新增 {s.NewTemplates:N0}", "images", "#7566D9"), ("累计下载", $"{s.TotalDownloads:N0}", "历史累计快照", "download", "#4C8D9B"),
                ("累计收藏", $"{s.TotalLikes:N0}", "历史累计快照", "heart", "#E06B62"), ("有效订阅", $"{s.ActiveSubscriptions:N0}", $"本期新增 {s.NewSubscriptions:N0}", "user-switch", "#AD7B45") };
            var columns = width <= 470 ? 1 : width <= 980 ? 2 : 4; var kpiGrid = Columns(columns, 12);
            for (var i = 0; i < kpis.Length; i++)
            {
                var k = kpis[i]; var card = Kpi(k.Item1, k.Item2, k.Item3, k.Item4, k.Item5, i == 0);
                if (!mobilePresentation) Id(card, "card" + i);
                Add(kpiGrid, card, i, columns);
            }
            if (!mobilePresentation) Id(kpiGrid, "kpis");
            content.Children.Add(kpiGrid);
            Add(grid, Chart("TRAFFIC PULSE", "访问趋势", "页面访问记录汇总", DashboardChartType.Line, Visits(), "每日访问趋势", suffix: " 次"), 0, two);
            Add(grid, Chart("GROWTH SIGNAL", "内容与用户增长", "注册与新模板按日对齐", DashboardChartType.Line,
                [Series("新用户", "#00A892", data.DailySeries.Select(item => (double)item.SignUps)), Series("新模板", "#F18C3C", data.DailySeries.Select(item => (double)item.NewTemplates))], "每日新增用户和模板趋势"), 1, two);
        }
        else if (Session.Tab == WMAdminDashboardTab.Traffic)
        {
            Add(grid, Chart("VISIT RHYTHM", "访问节奏", "所选时间范围内的页面访问次数", DashboardChartType.Line, Visits(), "每日访问趋势", suffix: " 次"), 0, two);
            Add(grid, Chart("PLATFORM MIX", "平台分布", "不同客户端贡献占比", DashboardChartType.Donut, Counts(data.VisitPlatforms), "平台访问分布", suffix: " 次"), 1, two);
            AddFull(grid, Chart("PAGE GRAVITY", "页面热度", "按访问量从高到低排列", DashboardChartType.Bar,
                [Series("访问量", "#00A892", data.VisitPages.Select(item => (double)item.Count))], "页面访问排行", data.VisitPages.Select(item => item.Name).ToArray(), " 次"), two == 1 ? 2 : 1, two);
        }
        else if (Session.Tab == WMAdminDashboardTab.Content)
        {
            content.Children.Add(Metrics(("模板总量", $"{s.TotalTemplates:N0}", $"本期新增 {s.NewTemplates:N0}"), ("累计下载", $"{s.TotalDownloads:N0}", "历史累计快照"),
                ("累计收藏", $"{s.TotalLikes:N0}", "历史累计快照"), ("有效订阅", $"{s.ActiveSubscriptions:N0}", $"本期新增 {s.NewSubscriptions:N0}")));
            Add(grid, Chart("SHELF STATUS", "模板状态", "当前内容库存", DashboardChartType.Donut, Counts(data.TemplateStates), "模板状态分布"), 0, two);
            Add(grid, Chart("CANVAS FORMAT", "画布策略", "跟随主图与固定画布", DashboardChartType.Donut, Counts(data.TemplateCanvasTypes, true), "海报画布策略分布"), 1, two);
            AddFull(grid, DataCard("TOP CONTENT", "热门模板", "下载优先，收藏次优先", TemplateTable(data.TopTemplates)), two == 1 ? 2 : 1, two);
        }
        else
        {
            content.Children.Add(Metrics(("实收金额", $"¥{s.PaidRevenue:N2}", "已排除 0.01 元测试订单"), ("实付订单", $"{s.PaidOrders:N0}", "仅统计 PAID 状态"), ("当前有效会员", $"{s.ActiveVipUsers:N0}", "以会员到期时间判断")));
            Add(grid, Chart("REVENUE FLOW", "每日实收", "已支付会员订单金额", DashboardChartType.Bar, [Series("实收", "#CB5D78", data.DailySeries.Select(item => (double)item.PaidRevenue))], "每日实收收入", currency: true), 0, two);
            Add(grid, Chart("ORDER PULSE", "实付订单趋势", "按支付日期统计", DashboardChartType.Line, [Series("实付订单", "#D38A27", data.DailySeries.Select(item => (double)item.PaidOrders))], "每日实付订单趋势", suffix: " 单"), 1, two);
            Add(grid, Chart("ORDER STATE", "订单状态", "所选范围内，已排除测试订单", DashboardChartType.Donut, Counts(data.OrderStatuses), "订单状态分布", suffix: " 单"), 2, two);
            var plans = new StackPanel { Spacing = 6, Margin = new Thickness(0, 17, 0, 0) };
            foreach (var plan in data.OrderPlans)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 10, Margin = new Thickness(14, 12) };
                row.Children.Add(Text(plan.Name, 12, weight: FontWeight.SemiBold)); var count = Text($"{plan.Count} 单", 10, "#91938D"); Grid.SetColumn(count, 1); row.Children.Add(count);
                var revenue = Text($"¥{plan.Revenue:N2}", 12, "#CB5D78", mono: true); Grid.SetColumn(revenue, 2); row.Children.Add(revenue); plans.Children.Add(new Border { Child = row, Background = Brush("#09222A35"), CornerRadius = new CornerRadius(10) });
            }
            if (data.OrderPlans.Count == 0) plans.Children.Add(Empty("当前范围暂无实付套餐"));
            Add(grid, DataCard("MEMBERSHIP MIX", "会员套餐", "仅实付订单", plans), 3, two);
        }
        if (!mobilePresentation)
        {
            if (Session.Tab == WMAdminDashboardTab.Traffic) grid.Margin = new Thickness(0, 14, 0, 0);
            Id(grid, "charts");
            for (var index = 0; index < grid.Children.Count; index++) Id(grid.Children[index], "chart" + index);
        }
        content.Children.Add(grid);
    }
    private Border Kpi(string label, string value, string note, string icon, string color, bool first)
    {
        var body = new StackPanel { Margin = new Thickness(18, 17, 18, 15) };
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,16") };
        var labelCopy = mobilePresentation ? Text(label, 11, "#73756F") : DesktopText(label, 11, 16.5, "#73756F");
        top.Children.Add(labelCopy);
        var glyph = new PhosphorIcon(icon) { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(glyph, Brush(color)); Grid.SetColumn(glyph, 1);
        top.Children.Add(glyph); body.Children.Add(top);
        var size = Math.Clamp(ViewportWidth * .024, 22, 31);
        var number = mobilePresentation ? Text(value, size, mono: true) : DesktopText(value, size, size * 1.1, "#222A35", mono: true);
        number.Margin = new Thickness(0, 15, 0, 8); body.Children.Add(number);
        var noteCopy = mobilePresentation ? Text(note, 10, "#989A94") : DesktopText(note, 10, 14.5, "#989A94");
        if (!mobilePresentation)
        {
            number.FontWeight = FontWeight.Bold; number.LetterSpacing = -.07 * size;
            labelCopy.HorizontalAlignment = noteCopy.HorizontalAlignment = HorizontalAlignment.Left;
            noteCopy.Margin = new Thickness(0, 7.5, 0, 0);
            if (first) { Id(labelCopy, "kpiLabel"); Id(glyph, "kpiIcon"); Id(number, "kpiValue"); Id(noteCopy, "kpiNote"); }
        }
        body.Children.Add(noteCopy);
        var stack = new Grid(); stack.Children.Add(body); stack.Children.Add(new Border { Height = 3, Width = 34, Background = Brush(color), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(18, 0, 0, 0) });
        var card = Card(stack, 0, 14); card.MinHeight = 132; return card;
    }
    private Border Metrics(params (string Label, string Value, string Note)[] values)
    {
        var commerce = values.Length == 3; var columns = ViewportWidth <= 470 ? 1 : ViewportWidth <= 720 ? commerce ? 1 : 2 : values.Length;
        var grid = Columns(columns, 0);
        if (!commerce && ViewportWidth <= 720) grid.RowSpacing = 18;
        if (commerce && columns == 3) grid.ColumnDefinitions[0].Width = new GridLength(1.5, GridUnitType.Star);
        for (var i = 0; i < values.Length; i++)
        {
            var text = values[i]; var body = new StackPanel { Spacing = commerce ? 5 : 4, Margin = commerce ? new Thickness(28, 23) : new Thickness(24, 4) };
            var labelSize = commerce ? 11 : 12;
            var valueSize = commerce ? 30 : 28;
            var noteSize = commerce ? 10 : 11;
            var labelColor = commerce ? "#9EFFFFFF" : "#777973";
            var valueColor = commerce ? "#FFFFFF" : "#222A35";
            var noteColor = commerce ? "#73FFFFFF" : "#9B9C96";
            body.Children.Add(mobilePresentation ? Text(text.Label, labelSize, labelColor) : DesktopText(text.Label, labelSize, labelSize * 1.5, labelColor));
            var figure = mobilePresentation ? Text(text.Value, valueSize, valueColor, mono: true) : DesktopText(text.Value, valueSize, valueSize * 1.5, valueColor, mono: true);
            if (!mobilePresentation) { figure.FontWeight = FontWeight.Bold; figure.LetterSpacing = valueSize * (commerce ? -.065 : -.06); }
            body.Children.Add(figure);
            body.Children.Add(mobilePresentation ? Text(text.Note, noteSize, noteColor) : DesktopText(text.Note, noteSize, noteSize * 1.5, noteColor));
            var leftBorder = commerce ? i % columns != 0 : i > 0 && (ViewportWidth > 720 || i % 2 != 0);
            var border = new Border { Child = body, BorderBrush = Brush(commerce ? "#1FFFFFFF" : "#21222A35"), BorderThickness = new Thickness(leftBorder ? 1 : 0, commerce && i >= columns ? 1 : 0, 0, 0) };
            if (commerce && i == 0) border.Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops = new GradientStops { new(Color.Parse("#61CB5D78"), 0), new(Colors.Transparent, 1) } };
            Add(grid, border, i, columns);
        }
        var card = Card(grid, 0, commerce ? 17 : 16); card.Padding = new Thickness(0, commerce ? 0 : 18);
        if (commerce) card.Background = Brush("#222A35");
        if (!mobilePresentation) Id(card, commerce ? "commerce" : "metrics");
        return card;
    }
    private Control TemplateTable(IReadOnlyList<DashboardTopTemplate> templates)
    {
        if (templates.Count == 0) return Empty("暂无模板数据");
        var rows = new StackPanel { MinWidth = 760, Margin = new Thickness(0, 6, 0, 0) };
        var headings = new[] { "#", "模板", "作者", "类型", "状态", "下载", "收藏" };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("40,2*,1.2*,*,*,80,80"), ColumnSpacing = 10, Margin = new Thickness(10, 11) };
        for (var i = 0; i < headings.Length; i++)
        {
            var text = mobilePresentation ? Text(headings[i], 9, "#989A94", weight: FontWeight.SemiBold) : DesktopText(headings[i], 9, 13.5, "#989A94");
            if (!mobilePresentation) { text.FontWeight = FontWeight.SemiBold; text.LetterSpacing = .81; }
            if (i >= 5) text.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(text, i); header.Children.Add(text);
        }
        rows.Children.Add(new Border { Child = header, BorderBrush = Brush("#1F222A35"), BorderThickness = new Thickness(0, 0, 0, 1) });
        for (var i = 0; i < templates.Count; i++)
        {
            var item = templates[i]; var row = new Grid { ColumnDefinitions = new ColumnDefinitions("40,2*,1.2*,*,*,80,80"), ColumnSpacing = 10, Margin = new Thickness(10, 12) };
            var name = mobilePresentation ? Text(item.Name, 12, weight: FontWeight.SemiBold) : DesktopText(item.Name, 12, 18, "#222A35");
            name.FontWeight = FontWeight.SemiBold;
            var date = mobilePresentation ? Text($"{item.CreatedAt:yyyy-MM-dd}", 9, "#A0A19C", mono: true) : DesktopText($"{item.CreatedAt:yyyy-MM-dd}", 9, 13.5, "#A0A19C", mono: true);
            var cells = new Control[] { Text((i + 1).ToString("00"), 11, "#5F625D", mono: true), new StackPanel { Spacing = 2, Children = { name, date } },
                Text(item.Author, 11, "#5F625D"), Text(CanvasLabel(item.CanvasType), 11, "#5F625D"), Text((item.State == "已上架" ? "● " : "· ") + item.State, 11, item.State == "已上架" ? "#00A892" : "#5F625D"), Text($"{item.Downloads:N0}", 11, mono: true), Text($"{item.Likes:N0}", 11, mono: true) };
            for (var c = 0; c < cells.Length; c++) { cells[c].VerticalAlignment = VerticalAlignment.Center; if (c >= 5) cells[c].HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(cells[c], c); row.Children.Add(cells[c]); }
            rows.Children.Add(new Border { Child = row, BorderBrush = Brush("#13222A35"), BorderThickness = new Thickness(0, 0, 0, 1) });
        }
        if (!mobilePresentation) Id(rows, "table");
        return new ScrollViewer { Content = rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }
    private static string CanvasLabel(string? value) => value?.Trim().ToLowerInvariant() switch { "normal" or "0" or "普通模板" => "跟随主图", "split" or "1" or "拼图模板" => "固定画布", _ => string.IsNullOrWhiteSpace(value) ? "未标记" : value };
    private Border DataCard(string eyebrow, string title, string note, Control child)
    {
        var body = new StackPanel { Spacing = 8 }; var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 16 };
        var kicker = mobilePresentation ? Text(eyebrow, 9, "#9A7B55", mono: true) : DesktopText(eyebrow, 9, 13.5, "#9A7B55", mono: true);
        var name = mobilePresentation ? Text(title, 20, serif: true, weight: FontWeight.SemiBold) : DesktopTitle(title, 20, 24);
        if (!mobilePresentation) { kicker.LetterSpacing = 1.44; name.LetterSpacing = -.4; }
        heading.Children.Add(new StackPanel { Spacing = 4, Children = { kicker, name } });
        var caption = mobilePresentation ? Text(note, 11, "#969791") : DesktopText(note, 11, 15.4, "#969791");
        caption.MaxWidth = 180; caption.TextAlignment = TextAlignment.Right; caption.Margin = new Thickness(0, 3, 0, 0);
        Grid.SetColumn(caption, 1); heading.Children.Add(caption); body.Children.Add(heading); body.Children.Add(child);
        return Card(body, 20, 16);
    }
    private static TextBlock Empty(string text) { var empty = Text(text, 12, "#969892"); empty.MinHeight = 210; empty.VerticalAlignment = VerticalAlignment.Center; empty.HorizontalAlignment = HorizontalAlignment.Center; return empty; }
    private static Grid Columns(int count, double gap)
    { var grid = new Grid { ColumnSpacing = gap, RowSpacing = gap }; for (var i = 0; i < count; i++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star)); return grid; }
    private static void Add(Grid grid, Control child, int index, int columns)
    { while (grid.RowDefinitions.Count <= index / columns) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); Grid.SetColumn(child, index % columns); Grid.SetRow(child, index / columns); grid.Children.Add(child); }
    private static void AddFull(Grid grid, Control child, int row, int columns) { Add(grid, child, row * columns, columns); Grid.SetColumnSpan(child, columns); }
    private static Border Card(Control child, double padding, double radius) => new() { Child = child, Padding = new Thickness(padding), CornerRadius = new CornerRadius(radius), Background = Brush("#E0FFFFFF"), BorderBrush = Brush("#1B222A35"), BorderThickness = new Thickness(1), ClipToBounds = true,
        BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 14, Blur = 38, Color = Color.Parse("#0C222A35") }) };
    private static TextBlock Text(string text, double size, string color = "#222A35", bool mono = false, bool serif = false, FontWeight? weight = null) => new() { Text = text, FontSize = size, Foreground = Brush(color), FontFamily = mono ? DashboardPlot.Mono : serif ? Serif : new FontFamily("Avenir Next,PingFang SC,Microsoft YaHei UI,sans-serif"), FontWeight = weight ?? FontWeight.Normal, TextWrapping = TextWrapping.Wrap };
    private Button Icon(string label, string icon, Func<Task> action) { var button = Command(label, action, icon); ((StackPanel)button.Content!).Children.RemoveAt(1); button.Width = button.Height = 34; button.Padding = new Thickness(0); button.Background = Brush("#B8FFFFFF"); button.BorderThickness = new Thickness(1); button.BorderBrush = Brush("#1F222A35"); button.CornerRadius = new CornerRadius(9); return button; }
    private Button Command(string label, Func<Task> action, string? icon = null)
    {
        var copy = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null) copy.Children.Add(new PhosphorIcon(icon) { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center }); copy.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = copy, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brush("#777973"), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Classes = { "color-action" } };
        AutomationProperties.SetName(button, label); ToolTip.SetTip(button, label); button.Click += async (_, _) => { if (!disposed) { try { await action(); } catch (Exception ex) { Notice?.Invoke(ex.Message, true); } } }; return button;
    }
    private static CalendarDatePicker Date(string label, bool mobile, Func<DateTime> today)
    {
        CalendarDatePicker date = mobile ? new CalendarDatePicker() : new DesktopDashboardDatePicker(today);
        date.SelectedDateFormat = CalendarDatePickerFormat.Custom;
        date.CustomDateFormatString = "yyyy-MM-dd";
        date.Height = mobile ? 24 : 17;
        date.MinHeight = 0;
        date.Width = 122;
        date.FontSize = 10;
        date.FontFamily = mobile ? DashboardPlot.Mono : DesktopMono;
        date.Background = Brushes.Transparent;
        date.BorderThickness = default;
        date.HorizontalAlignment = HorizontalAlignment.Stretch;
        date.VerticalAlignment = VerticalAlignment.Center;
        date.TemplateApplied += (_, args) =>
        {
            if (args.NameScope.Find<Button>("PART_Button") is { } button)
            {
                button.Content = new PhosphorIcon("calendar-blank") { Width = 14, Height = 14 };
                button.Classes.Add("color-action"); button.Background = Brushes.Transparent; button.BorderThickness = new Thickness(0);
                button.Width = mobile ? 22 : 16; button.Height = mobile ? 24 : 17; button.MinWidth = button.MinHeight = 0; button.Padding = button.Margin = new Thickness(0);
                button.HorizontalContentAlignment = HorizontalAlignment.Center; button.VerticalContentAlignment = VerticalAlignment.Center;
                AutomationProperties.SetName(button, "选择" + label);
            }
            if (args.NameScope.Find<TextBox>("PART_TextBox") is { } input)
            {
                input.MinHeight = 0; input.Padding = mobile ? new Thickness(3, 0) : default; input.FontSize = 10;
                input.HorizontalContentAlignment = HorizontalAlignment.Center; input.VerticalContentAlignment = VerticalAlignment.Center;
                if (!mobile)
                {
                    input.Background = Brushes.Transparent; input.BorderThickness = default; input.FontFamily = DesktopMono;
                    input.TextAlignment = TextAlignment.Center;
                    AutomationProperties.SetName(input, label);
                }
            }
        };
        AutomationProperties.SetName(date, label); return date;
    }
    private static Border DateField(string label, CalendarDatePicker date, bool mobile)
    {
        var body = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 7, VerticalAlignment = VerticalAlignment.Center };
        var caption = mobile ? new TextBlock { Text = label, FontSize = 9, Foreground = Brush("#999A94") } : DesktopText(label, 9, 13.5, "#999A94");
        caption.VerticalAlignment = VerticalAlignment.Center;
        if (!mobile) caption.LetterSpacing = .72;
        body.Children.Add(caption); Grid.SetColumn(date, 1); body.Children.Add(date);
        return new Border { Child = body, Background = Brush("#BDFFFFFF"), BorderBrush = Brush("#1F222A35"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 5) };
    }
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    public async ValueTask DisposeAsync() { if (disposed) return; disposed = true; CloseDatePickers(); Session.Changed -= QueueRender; content.Children.Clear(); await Session.DisposeAsync(); }
}

internal sealed class DashboardPaper : Control
{
    private static readonly IBrush Paper = new SolidColorBrush(Color.Parse("#F4F2EC"));
    private readonly bool mobile;
    private readonly DrawingBrush? desktopPattern;

    public DashboardPaper(bool mobile)
    {
        IsHitTestVisible = false;
        this.mobile = mobile;
        if (mobile) return;
        var tile = new DrawingGroup();
        tile.Children.Add(new GeometryDrawing { Geometry = new RectangleGeometry(new Rect(0, 0, 28, 28)), Brush = Brushes.Transparent });
        tile.Children.Add(new GeometryDrawing { Geometry = Geometry.Parse("M 0,0 L 1.155,0 0,2 Z"), Brush = new SolidColorBrush(Color.Parse("#57FFFFFF")) });
        desktopPattern = new DrawingBrush
        {
            Drawing = tile, TileMode = TileMode.Tile, Stretch = Stretch.None,
            DestinationRect = new RelativeRect(0, 0, 28, 28, RelativeUnit.Absolute)
        };
    }

    public override void Render(DrawingContext context)
    {
        var rectangle = new Rect(Bounds.Size);
        context.FillRectangle(Paper, rectangle);
        if (desktopPattern is not null) context.FillRectangle(desktopPattern, rectangle);
        foreach (var (center, color, stop) in new[] { (new RelativePoint(.09, .04, RelativeUnit.Relative), "#142864FF", .25), (new RelativePoint(.91, .1, RelativeUnit.Relative), "#1AF18C3C", .22) })
        {
            var origin = center.Point;
            var farthestX = Math.Max(origin.X, 1 - origin.X) * Bounds.Width;
            var farthestY = Math.Max(origin.Y, 1 - origin.Y) * Bounds.Height;
            var radius = mobile ? new RelativeScalar(.3, RelativeUnit.Relative)
                : new RelativeScalar(Math.Sqrt(farthestX * farthestX + farthestY * farthestY) * stop, RelativeUnit.Absolute);
            context.FillRectangle(new RadialGradientBrush { Center = center, GradientOrigin = center, RadiusX = radius, RadiusY = radius,
                GradientStops = new GradientStops { new(Color.Parse(color), 0), new(Colors.Transparent, 1) } }, rectangle);
        }
        if (!mobile) return;
        var pen = new Pen(new SolidColorBrush(Color.Parse("#57FFFFFF")), 1);
        for (var x = -Bounds.Height; x < Bounds.Width; x += 28) context.DrawLine(pen, new Point(x, 0), new Point(x + Bounds.Height * .577, Bounds.Height));
    }
}
