using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Net;
using System.Reflection;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Components.Dashboard;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativeAdminDashboardTests
{
    private static readonly DateTime Today = new(2024, 12, 31);

    [Fact]
    public async Task ProductionServiceAndApi_EnforcePermissionAndReuseTheExistingCancelableOverviewEndpoint()
    {
        var transport = new Transport(); using var client = new HttpClient(transport) { BaseAddress = new Uri("https://offline.invalid") };
        var api = new APIHelper(); typeof(APIHelper).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(api, client);
        var service = new WMAdminDashboardService(api, new SignedOut());
        Assert.False(service.IsAuthorized); Assert.Null(await service.LoadAsync(Today, Today)); Assert.NotNull(service.LastError); Assert.Empty(transport.Paths);
        var response = await api.GetDashboardOverviewAsync(Today.AddDays(-6), Today, true);
        Assert.True(response.success); Assert.Equal(4321, response.data.Summary.TotalUsers);
        Assert.Equal("/api/Dashboard/GetOverview?startDate=2024-12-25&endDate=2024-12-31&refresh=true", Assert.Single(transport.Paths));
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => api.GetDashboardOverviewAsync(Today, Today, false, canceled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.LoadAsync(Today, Today, false, canceled.Token));
        Assert.Single(transport.Paths);
    }

    [Fact]
    public async Task Ranges_MatchInclusiveCalendarPresetsAndRejectInvalidDatesWithoutRequests()
    {
        var service = new Service(); await using var session = new WMAdminDashboardSession(service, () => Today);
        await session.ActivateAsync(); Assert.Equal(Today.AddDays(-29), service.Calls[0].Start); Assert.Equal(30, session.RangeDays);
        foreach (var (preset, days) in new[] { (WMAdminDashboardRangePreset.SevenDays, 7), (WMAdminDashboardRangePreset.ThirtyDays, 30), (WMAdminDashboardRangePreset.NinetyDays, 90), (WMAdminDashboardRangePreset.ThisYear, 366) })
        {
            await session.SelectPresetAsync(preset); Assert.Equal(days, session.RangeDays);
            Assert.Equal(Today.AddDays(1 - days), service.Calls[^1].Start); Assert.Equal(Today, service.Calls[^1].End);
        }
        var count = service.Calls.Count; await session.SelectPresetAsync(WMAdminDashboardRangePreset.Custom); Assert.Equal(count, service.Calls.Count);
        await session.ChangeDateAsync(true, Today.AddDays(-366)); Assert.Contains("366", session.FilterError); Assert.Equal(count, service.Calls.Count);
        await session.ChangeDateAsync(true, Today.AddDays(1)); Assert.Contains("不能晚于结束", session.FilterError); Assert.Equal(count, service.Calls.Count);
        await session.ChangeDateAsync(true, Today.AddDays(-6)); Assert.Null(session.FilterError); Assert.Equal(++count, service.Calls.Count);
        await session.ChangeDateAsync(false, Today.AddDays(1)); Assert.Contains("不能晚于今天", session.FilterError); Assert.Equal(count, service.Calls.Count);
        await session.ChangeDateAsync(false, null); Assert.Contains("有效日期", session.FilterError); Assert.Equal(count, service.Calls.Count);
        await session.ChangeDateAsync(false, Today); await session.LoadAsync(true); Assert.True(service.Calls[^1].Force);
        Assert.All(service.Calls, call => { Assert.Equal(call.Start.Date, call.Start); Assert.Equal(call.End.Date, call.End); });
    }

    [Fact]
    public async Task LatestRequestWins_EvenWhenTheServerIgnoresCancellation_AndInvalidEditCancelsPendingLoad()
    {
        var service = new Service { Blocking = true }; await using var session = new WMAdminDashboardSession(service, () => Today);
        var stale = session.ActivateAsync(); var latest = session.SelectPresetAsync(WMAdminDashboardRangePreset.SevenDays);
        Assert.True(service.Calls[0].Token.IsCancellationRequested); Assert.True(session.IsLoading);
        service.Calls[1].Result.SetResult(Data(222)); await latest;
        service.Calls[0].Result.SetResult(Data(111)); await stale; Assert.Equal(222, session.Data!.Summary.TotalUsers); Assert.False(session.IsLoading);
        var pending = session.LoadAsync(); await session.ChangeDateAsync(true, Today.AddDays(1));
        Assert.True(service.Calls[2].Token.IsCancellationRequested); service.Calls[2].Result.SetResult(Data(333)); await pending;
        Assert.Equal(222, session.Data.Summary.TotalUsers); Assert.NotNull(session.FilterError); Assert.False(session.IsLoading);
    }

    [Fact]
    public async Task AuthorizationAndNavigation_StopPublishingAndDisposalWaitsForOutstandingRequests()
    {
        var service = new Service { Authorized = false, Blocking = true }; var session = new WMAdminDashboardSession(service, () => Today);
        await session.ActivateAsync(); Assert.Empty(service.Calls); Assert.Null(session.Data);
        service.Authorized = true; var first = session.ActivateAsync(); session.Deactivate(); Assert.True(service.Calls[0].Token.IsCancellationRequested);
        service.Calls[0].Result.SetResult(Data()); await first; Assert.Null(session.Data);
        var second = session.ActivateAsync(); service.Calls[1].Result.SetResult(Data()); await second; Assert.NotNull(session.Data);
        var revoked = session.LoadAsync(); service.Authorized = false; session.RefreshAuthorization(); Assert.Null(session.Data);
        Assert.True(service.Calls[2].Token.IsCancellationRequested); service.Calls[2].Result.SetResult(Data()); await revoked; Assert.Null(session.Data);
        service.Authorized = true; var closingRequest = session.ActivateAsync(); var closing = session.DisposeAsync().AsTask();
        Assert.True(service.Calls[3].Token.IsCancellationRequested); Assert.False(closing.IsCompleted);
        service.Calls[3].Result.SetResult(Data()); await closing; await closingRequest;
        await session.ActivateAsync(); Assert.Equal(4, service.Calls.Count); Assert.Null(session.Data); Assert.False(session.IsAuthorized);
    }

    [Fact]
    public async Task RefreshFailure_KeepsDisplayedDataAndEmitsOneNoticeWhileInitialFailureStaysInContent()
    {
        var service = new Service { Failure = true }; await using var session = new WMAdminDashboardSession(service, () => Today);
        var notices = new List<string>(); session.Notice += notices.Add;
        await session.ActivateAsync(); Assert.Null(session.Data); Assert.NotNull(session.ErrorMessage); Assert.Empty(notices);
        service.Failure = false; await session.LoadAsync(true); var data = session.Data; Assert.NotNull(data); Assert.Null(session.ErrorMessage);
        service.Failure = true; await session.LoadAsync(true); Assert.Same(data, session.Data); Assert.Single(notices); Assert.False(session.IsLoading);
        service.Failure = false; await session.LoadAsync(true); Assert.Null(session.ErrorMessage); Assert.Single(notices);
    }

    [AvaloniaFact]
    public async Task Page_HasAllFourModulesAndOriginalData_WithCenteredCommandsAndDateFields()
    {
        var service = new Service(); await using var page = new AdminDashboardControls(service, () => Today);
        var window = new Window { Width = 1360, Height = 1200, Content = page }; window.Show();
        try
        {
            await page.ActivateAsync(); Pump(window);
            foreach (var text in new[] { "运营看板", "用户总量", "有效会员", "访问次数", "实收金额", "模板总量", "累计下载", "累计收藏", "有效订阅", "访问趋势", "内容与用户增长" }) Assert.Contains(text, Texts(page));
            Assert.Equal(2, Charts(page).Length); Assert.All(Charts(page), chart => Assert.Equal(DashboardChartType.Line, chart.Plot.Type));
            page.Session.SelectTab(WMAdminDashboardTab.Traffic); Pump(window);
            foreach (var text in new[] { "访问节奏", "平台分布", "页面热度", "Windows" }) Assert.Contains(text, Texts(page));
            Assert.Equal(3, Charts(page).Length); Assert.Contains(Charts(page), chart => chart.Plot.Type == DashboardChartType.Donut);
            Assert.Contains(Charts(page), chart => chart.Plot.Type == DashboardChartType.Bar && chart.Plot.Labels.SequenceEqual(new[] { "工作台", "模板市场" }));
            page.Session.SelectTab(WMAdminDashboardTab.Content); Pump(window);
            foreach (var text in new[] { "模板状态", "画布策略", "热门模板", "跟随主图", "固定画布", "参考模板", "作者甲", "2024-12-12" }) Assert.Contains(text, Texts(page));
            Assert.Contains(page.GetVisualDescendants().OfType<ScrollViewer>(), scroll => scroll.HorizontalScrollBarVisibility == global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto && scroll.Extent.Width >= 760);
            page.Session.SelectTab(WMAdminDashboardTab.Commerce); Pump(window);
            foreach (var text in new[] { "每日实收", "实付订单趋势", "订单状态", "会员套餐", "年度会员", "已排除 0.01 元测试订单" }) Assert.Contains(text, Texts(page));
            Assert.Contains(Charts(page), chart => chart.Plot.FormatValue(135.5) == $"¥{135.5:N2}");
            Assert.Single(service.Calls); // Tabs reuse the same server overview.
            Assert.NotEmpty(page.GetVisualDescendants().OfType<PhosphorIcon>());
            Assert.All(page.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("color-action")), button =>
            { Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment); Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment); });
            Assert.Equal(2, page.GetVisualDescendants().OfType<CalendarDatePicker>().Count());
            Assert.All(page.GetVisualDescendants().OfType<CalendarDatePicker>(), date =>
            {
                Assert.Equal("yyyy-MM-dd", date.CustomDateFormatString); Assert.Equal(Today, date.DisplayDateEnd);
                var input = Assert.Single(date.GetVisualDescendants().OfType<TextBox>()); Assert.Equal(VerticalAlignment.Center, input.VerticalContentAlignment);
                Assert.Equal(HorizontalAlignment.Center, input.HorizontalContentAlignment);
                Assert.Contains(date.GetVisualDescendants().OfType<Button>(), button => button.Content is PhosphorIcon && AutomationProperties.GetName(button).StartsWith("选择"));
                Assert.Contains(date.GetVisualDescendants().OfType<PhosphorIcon>(), icon => icon.Bounds.Width == 14);
            });
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(1360)] [InlineData(1000)] [InlineData(700)] [InlineData(500)] [InlineData(400)]
    public async Task Page_ReflowsChartsAndFiltersWithoutClippingDateInputs(double width)
    {
        await using var page = new AdminDashboardControls(new Service(), () => Today); var window = new Window { Width = width, Height = 1200, Content = page }; window.Show();
        try
        {
            await page.ActivateAsync(); Pump(window);
            foreach (var date in page.GetVisualDescendants().OfType<CalendarDatePicker>())
            {
                var position = date.TranslatePoint(default, page); Assert.NotNull(position); Assert.True(position.Value.X >= 0);
                Assert.True(position.Value.X + date.Bounds.Width <= page.Bounds.Width, $"Date exceeds {width}: {position} {date.Bounds}");
            }
            var charts = Charts(page); Assert.Equal(2, charts.Length);
            var positions = charts.Select(chart => chart.TranslatePoint(default, page)!.Value).ToArray();
            Assert.Equal(width > 720, Math.Abs(positions[0].Y - positions[1].Y) < 1);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DesktopEntry_UsesTheExistingServiceAndCancelsOnReturnOrRevokedAccount()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-admin-entry", Guid.NewGuid().ToString("N"));
        var service = new Service { Blocking = true }; var account = new SignedOut();
        var window = new PhotoWorkspaceWindow(workingRoot: root, accounts: account, adminDashboard: service); window.Show();
        try
        {
            Pump(window);
            var library = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "我的模板" && button.IsEffectivelyVisible);
            library.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(window);
            var navigation = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "运营看板" && button.IsEffectivelyVisible);
            navigation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(window); Assert.Single(service.Calls);
            var page = Assert.Single(window.GetVisualDescendants().OfType<AdminDashboardControls>()); Assert.True(page.IsVisible);
            var back = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "返回工作台" && button.IsEffectivelyVisible);
            back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.True(service.Calls[0].Token.IsCancellationRequested); Assert.False(page.IsVisible);
            service.Calls[0].Result.SetResult(Data()); await Task.Yield(); Pump(window); Assert.Null(page.Session.Data);
            service.Authorized = false; account.NotifyChanged(); Pump(window); Assert.False(navigation.IsVisible);
        }
        finally
        {
            foreach (var call in service.Calls) call.Result.TrySetResult(null);
            window.Close(); var deadline = DateTime.UtcNow.AddSeconds(10);
            while (window.IsVisible && DateTime.UtcNow < deadline) { await Task.Delay(10); Pump(window); }
            Assert.False(window.IsVisible);
            var absolute = Path.GetFullPath(root); var expected = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "watermark-admin-entry")) + Path.DirectorySeparatorChar;
            Assert.StartsWith(expected, absolute, StringComparison.OrdinalIgnoreCase);
            if (Directory.Exists(absolute)) Directory.Delete(absolute, true);
        }
    }

    [AvaloniaFact]
    public async Task PermissionRevoked_RemovesAllStatisticsAndDoesNotRequestAgain()
    {
        var service = new Service(); await using var page = new AdminDashboardControls(service, () => Today); var window = new Window { Content = page }; window.Show();
        try
        {
            await page.ActivateAsync(); Pump(window); Assert.NotEmpty(Charts(page));
            service.Authorized = false; page.RefreshAuthorization(); Pump(window);
            Assert.Null(page.Session.Data); Assert.Empty(Charts(page)); Assert.Contains("此区域仅对管理员开放", Texts(page));
            await page.ActivateAsync(); Assert.Single(service.Calls);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void NativePlots_PreserveSharedGeometryAndSupportKeyboardValueInspection()
    {
        DashboardChartSeries[] series = [new() { Name = "访问", Color = "#2864FF", Values = [5, 10] }];
        var plot = new DashboardPlot(DashboardChartType.Line, ["12-30", "12-31"], series, "趋势", " 次", false);
        var window = new Window { Width = 740, Height = 240, Content = plot }; window.Show(); window.UpdateLayout();
        try
        {
            using var bitmap = new RenderTargetBitmap(new PixelSize(740, 240)); bitmap.Render(plot);
            plot.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Home });
            Assert.Equal($"12-30 · 访问：{5:N0} 次", plot.SelectedValue);
            plot.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.End });
            Assert.Equal($"12-31 · 访问：{10:N0} 次", plot.SelectedValue);
            plot.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape }); Assert.Null(plot.SelectedValue);
            Assert.Equal((380d, 18d), DashboardChartMath.Point([.5], 0, .5));
            Assert.Equal("380,112", DashboardChartMath.BuildLinePoints([.5], .5)); // Preserve existing SVG line scaling below one.
            var bar = DashboardChartMath.Bar([new() { Values = [.5] }], 0, 0, 1, .5);
            Assert.Equal(188, bar.Height); Assert.Equal(18, bar.Y);
            var donut = new DashboardPlot(DashboardChartType.Donut, [], [new() { Name = "Windows", Values = [100] }], "平台", "", false);
            window.Content = donut; window.UpdateLayout(); bitmap.Render(donut);
            donut.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.End }); Assert.Equal($"Windows：{100:N0}", donut.SelectedValue);
            Assert.False(double.IsNaN(DashboardChartMath.Maximum([]))); Assert.Equal(1, DashboardChartMath.Maximum([new() { Values = [0, 0] }]));
        }
        finally { window.Close(); }
    }

    private static void Pump(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }
    private static string?[] Texts(Control root) => root.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).Select(text => text.Text).ToArray();
    private static DashboardChartControls[] Charts(Control root) => root.GetVisualDescendants().OfType<DashboardChartControls>().ToArray();
    internal static DashboardOverview Data(int total = 1234) => new()
    {
        Range = new() { StartDate = Today.AddDays(-29), EndDate = Today, GeneratedAt = Today.AddHours(10) },
        Summary = new() { TotalUsers = total, NewUsers = 55, ActiveVipUsers = 100, Visits = 3540, TotalTemplates = 280, NewTemplates = 18, TotalDownloads = 13250, TotalLikes = 702, ActiveSubscriptions = 82, NewSubscriptions = 9, PaidOrders = 12, PaidRevenue = 135.5m },
        DailySeries = [new() { Date = Today.AddDays(-1), Visits = 100, SignUps = 3, NewTemplates = 2, PaidOrders = 1, PaidRevenue = 35.5m }, new() { Date = Today, Visits = 200, SignUps = 5, NewTemplates = 3, PaidOrders = 2, PaidRevenue = 100 }],
        VisitPlatforms = [new() { Name = "Windows", Count = 75 }, new() { Name = "Mac", Count = 25 }],
        VisitPages = [new() { Name = "工作台", Count = 400 }, new() { Name = "模板市场", Count = 200 }],
        TemplateStates = [new() { Name = "已上架", Count = 200 }, new() { Name = "草稿", Count = 80 }],
        TemplateCanvasTypes = [new() { Name = "normal", Count = 180 }, new() { Name = "split", Count = 100 }],
        OrderStatuses = [new() { Name = "PAID", Count = 12 }], OrderPlans = [new() { Name = "年度会员", Count = 2, Revenue = 135.5m }],
        TopTemplates = [new() { Name = "参考模板", Author = "作者甲", State = "已上架", CanvasType = "normal", CreatedAt = new(2024, 12, 12), Downloads = 1000, Likes = 23 }]
    };
    private sealed record Call(DateTime Start, DateTime End, bool Force, CancellationToken Token)
    { public TaskCompletionSource<DashboardOverview?> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously); }
    private sealed class Service : IWMAdminDashboardService
    {
        public bool Authorized = true, Blocking, Failure;
        public bool IsAuthorized => Authorized;
        public string? LastError => Failure ? "离线加载失败" : null;
        public List<Call> Calls { get; } = [];
        public Task<DashboardOverview?> LoadAsync(DateTime startDate, DateTime endDate, bool forceRefresh = false, CancellationToken token = default)
        {
            var call = new Call(startDate, endDate, forceRefresh, token); Calls.Add(call);
            return Blocking ? call.Result.Task : Task.FromResult(Failure ? null : Data());
        }
    }
    private sealed class Transport : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); Paths.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"success\":true,\"data\":{\"Summary\":{\"TotalUsers\":4321}}}") });
        }
    }
    private sealed class SignedOut : IWMAccountService
    {
        public WMAccountState State { get; private set; } = new(false, null, "", null, null, false, 0, null);
        public event Action? Changed;
        public void NotifyChanged() => Changed?.Invoke();
        public void SetAccount(string id)
        {
            State = State with { IsAuthenticated = true, UserId = id };
            NotifyChanged();
        }
        public Task RefreshAsync(CancellationToken token = default) => throw new NotSupportedException();
        public Task<WMAccountResult> LoginAsync(WMLoginRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<WMAccountResult> RegisterAsync(WMRegisterRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<WMAccountResult> RecoverPasswordAsync(WMRecoverPasswordRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<WMAccountResult> ChangePasswordAsync(WMChangePasswordRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<WMAccountResult> DeleteAccountAsync(WMDeleteAccountRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<WMAccountResult> SendVerificationCodeAsync(string email, CancellationToken token) => throw new NotSupportedException();
        public Task SignOutAsync() => throw new NotSupportedException();
    }
}
