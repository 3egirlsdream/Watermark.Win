using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Razor.Components.Dashboard;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileProfileAccountTests
{
    private static async Task<MobileAdminDashboardPage> OpenAdmin(Fixture f)
    {
        f.Admin.Authorized = true; f.Accounts.Set(SignedIn());
        await Until(() => Button(f.Profile, "运营看板").IsVisible);
        f.Profile.OpenDestination(MobileProfileDestination.Admin);
        var page = Assert.IsType<MobileAdminDashboardPage>(f.Shell.CurrentPage);
        await page.PendingLoad; Dispatcher.UIThread.RunJobs(); f.Window.UpdateLayout(); return page;
    }

    [AvaloniaTheory]
    [InlineData(320, 700)]
    [InlineData(393, 870)]
    [InlineData(500, 900)]
    [InlineData(700, 900)]
    [InlineData(932, 430)]
    [InlineData(1100, 900)]
    [InlineData(1360, 900)]
    public async Task MobileAdmin_AllOriginalModulesKeepDateFieldsIconsAndChartsWithinTheViewport(int width, int height)
    {
        await using var f = await Fixture.CreateAsync(width, height); var page = await OpenAdmin(f);
        f.Shell.ApplySafeArea(new(0, 24, 0, 20)); f.Window.UpdateLayout();
        var title = page.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Text == "运营看板");
        var headerY = title.TranslatePoint(default, f.Window)!.Value.Y;
        Assert.True(headerY >= 24); Assert.Empty(f.Routes); Assert.Single(f.Admin.Calls); Assert.Empty(f.Window.OwnedWindows);
        var dates = page.GetVisualDescendants().OfType<CalendarDatePicker>().ToArray(); Assert.Equal(2, dates.Length);
        foreach (var date in dates)
        {
            var point = date.TranslatePoint(default, f.Window)!.Value;
            Assert.True(point.X >= 0 && point.X + date.Bounds.Width <= width, string.Join(" | ", date.GetVisualAncestors().OfType<Control>().Take(6).Select(x => $"{x.GetType().Name}:{x.Bounds} desired {x.DesiredSize}")));
            Assert.Equal("yyyy-MM-dd", date.CustomDateFormatString); Assert.Equal(page.Session.Today, date.DisplayDateEnd);
            var input = Assert.Single(date.GetVisualDescendants().OfType<TextBox>());
            Assert.True(input.Bounds.Width >= 66, $"date text width: {input.Bounds.Width}");
            Assert.Equal(VerticalAlignment.Center, input.VerticalContentAlignment); Assert.Equal(HorizontalAlignment.Center, input.HorizontalContentAlignment);
            Assert.True(Assert.Single(date.GetVisualDescendants().OfType<Popup>()).ShouldUseOverlayLayer);
            var field = date.GetVisualAncestors().OfType<Border>().First(x => x.Child is Grid grid && grid.Children.Contains(date));
            var relative = date.TranslatePoint(default, field)!.Value;
            Assert.True(relative.X >= field.Padding.Left); Assert.True(relative.X + date.Bounds.Width <= field.Bounds.Width - field.Padding.Right);
        }
        Assert.True(dates[1].TranslatePoint(default, page)!.Value.X >= dates[0].TranslatePoint(default, page)!.Value.X + dates[0].Bounds.Width + 20, "Date fields overlap");
        if (width > 980)
        {
            var range = page.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Text == $"{page.Session.StartDate:yyyy.MM.dd} — {page.Session.EndDate:yyyy.MM.dd} · 30 天");
            Assert.InRange(Math.Abs(range.TranslatePoint(new(0, range.Bounds.Height / 2), page)!.Value.Y - dates[0].TranslatePoint(new(0, dates[0].Bounds.Height / 2), page)!.Value.Y), 0, 2);
        }
        foreach (var (tab, label, charts, expected) in new[] {
            (WMAdminDashboardTab.Overview, "概览", 2, "1,234"), (WMAdminDashboardTab.Traffic, "流量", 3, "页面热度"),
            (WMAdminDashboardTab.Content, "内容", 2, "参考模板"), (WMAdminDashboardTab.Commerce, "商业", 3, "¥135.50") })
        {
            Click(page, label); Dispatcher.UIThread.RunJobs(); f.Window.UpdateLayout();
            Assert.Equal(tab, page.Session.Tab); Assert.Contains(expected, Texts(page)); Assert.Single(f.Admin.Calls);
            var plots = page.GetVisualDescendants().OfType<DashboardChartControls>().ToArray(); Assert.Equal(charts, plots.Length);
            foreach (var chart in plots)
            {
                var p = chart.TranslatePoint(default, f.Window)!.Value; Assert.True(chart.Bounds.Width >= 200);
                Assert.InRange(p.X, 0, width); Assert.True(p.X + chart.Bounds.Width <= width);
            }
            Assert.All(page.GetVisualDescendants().OfType<Button>().Where(x => x.Classes.Contains("color-action")), button =>
            { Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment); Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment); });
            Assert.Equal(16, Button(page, label).GetVisualDescendants().OfType<PhosphorIcon>().Single().Bounds.Width);
        }
        var scroll = page.GetVisualDescendants().OfType<ScrollViewer>().Single(x => AutomationProperties.GetAutomationId(x) == "admin-mobile-body");
        scroll.Offset = new(0, 250); f.Window.UpdateLayout(); Assert.True(scroll.Offset.Y > 0);
        Assert.Equal(headerY, title.TranslatePoint(default, f.Window)!.Value.Y);
        Assert.True(await f.Shell.BackAsync()); await page.PendingDisposal; Assert.Same(f.Profile, f.Shell.CurrentPage);
    }

    [AvaloniaFact]
    public async Task MobileAdmin_DateOverlayConsumesFirstBackAndEscapeWithoutLeavingTheSingleView()
    {
        await using var f = await Fixture.CreateAsync(320); var page = await OpenAdmin(f);
        var date = page.GetVisualDescendants().OfType<CalendarDatePicker>().First(); date.IsDropDownOpen = true; f.Window.UpdateLayout();
        Assert.True(date.IsDropDownOpen); Assert.False(await f.Shell.BackAsync()); Assert.Same(page, f.Shell.CurrentPage); Assert.False(date.IsDropDownOpen);
        date.IsDropDownOpen = true; f.Window.UpdateLayout();
        page.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        Assert.False(date.IsDropDownOpen); Assert.Same(page, f.Shell.CurrentPage); Assert.True(page.IsFocused); Assert.Empty(f.Window.OwnedWindows);
        Assert.True(await f.Shell.BackAsync()); await page.PendingDisposal; Assert.Same(f.Profile, f.Shell.CurrentPage);
    }

    [AvaloniaFact]
    public async Task MobileAdmin_PresetsManualValidationAndRetryReuseTheExistingSessionAndEndpoint()
    {
        await using var f = await Fixture.CreateAsync(); var page = await OpenAdmin(f);
        Click(page, "近 7 天"); await Until(() => !page.Session.IsLoading); Assert.Equal(7, page.Session.RangeDays); Assert.Equal(2, f.Admin.Calls.Count);
        Click(page, "自定义"); Assert.Equal(2, f.Admin.Calls.Count);
        await page.Session.ChangeDateAsync(true, page.Session.Today.AddDays(1)); Dispatcher.UIThread.RunJobs(); f.Window.UpdateLayout();
        Assert.Contains("起始日期不能晚于结束日期", Texts(page)); Assert.Equal(2, f.Admin.Calls.Count);
        await page.Session.ChangeDateAsync(true, page.Session.Today.AddDays(-6)); Assert.Equal(3, f.Admin.Calls.Count);
        f.Admin.Load = _ => Task.FromResult<DashboardOverview?>(null); f.Admin.LastError = "离线刷新失败";
        Click(page, "刷新数据"); await Until(() => !page.Session.IsLoading); Dispatcher.UIThread.RunJobs();
        Assert.True(f.Admin.Calls[^1].Force); Assert.NotNull(page.Session.Data); Assert.Contains("1,234", Texts(page));
        Assert.Contains("离线刷新失败", Texts(f.Shell)); Assert.DoesNotContain("数据暂时没有抵达", Texts(page));
    }

    [AvaloniaFact]
    public async Task MobileAdmin_InitialFailureIsInlineAndRetryRestoresAllModules()
    {
        await using var f = await Fixture.CreateAsync(); f.Admin.Load = _ => Task.FromResult<DashboardOverview?>(null); f.Admin.LastError = "离线加载失败";
        var page = await OpenAdmin(f); Assert.Contains("数据暂时没有抵达", Texts(page)); Assert.Contains("离线加载失败", Texts(page));
        f.Admin.Load = _ => Task.FromResult<DashboardOverview?>(NativeAdminDashboardTests.Data()); Click(page, "重新加载");
        await Until(() => page.Session.Data is not null); Dispatcher.UIThread.RunJobs(); Assert.Contains("1,234", Texts(page)); Assert.Equal(2, f.Admin.Calls.Count); Assert.True(f.Admin.Calls[^1].Force);
    }

    [AvaloniaFact]
    public async Task MobileAdmin_BackCancelsAndDisposalDrainsAnUncooperativeServerWithoutLatePublishing()
    {
        await using var f = await Fixture.CreateAsync(); var response = new TaskCompletionSource<DashboardOverview?>(TaskCreationOptions.RunContinuationsAsynchronously); f.Admin.Load = _ => response.Task;
        f.Admin.Authorized = true; f.Profile.OpenDestination(MobileProfileDestination.Admin); var page = Assert.IsType<MobileAdminDashboardPage>(f.Shell.CurrentPage);
        Assert.Single(f.Admin.Calls); Assert.True(page.Session.IsLoading); Assert.True(await f.Shell.BackAsync()); Assert.True(f.Admin.Calls[0].Token.IsCancellationRequested);
        Assert.False(page.PendingDisposal.IsCompleted); response.SetResult(NativeAdminDashboardTests.Data()); await page.PendingDisposal; await page.PendingLoad;
        Assert.Null(page.Session.Data); Assert.Same(f.Profile, f.Shell.CurrentPage); f.Accounts.Notify(); Dispatcher.UIThread.RunJobs(); Assert.Single(f.Admin.Calls);
    }

    [AvaloniaFact]
    public async Task MobileAdmin_RevokedPermissionClearsStatisticsCancelsRequestsAndKeepsAWorkingReturnButton()
    {
        await using var f = await Fixture.CreateAsync(); var page = await OpenAdmin(f);
        var pending = new TaskCompletionSource<DashboardOverview?>(TaskCreationOptions.RunContinuationsAsynchronously); f.Admin.Load = _ => pending.Task; var refreshing = page.Session.LoadAsync(true);
        f.Admin.Authorized = false; f.Accounts.Notify(); Assert.True(f.Admin.Calls[^1].Token.IsCancellationRequested); Assert.Null(page.Session.Data);
        Dispatcher.UIThread.RunJobs(); f.Window.UpdateLayout(); Assert.Contains("此区域仅对管理员开放", Texts(page)); Assert.DoesNotContain("1,234", Texts(page));
        pending.SetResult(NativeAdminDashboardTests.Data(9999)); await refreshing; Assert.Null(page.Session.Data);
        await page.Session.LoadAsync(); Assert.Equal(2, f.Admin.Calls.Count);
        Click(page, "返回工作台"); await Until(() => ReferenceEquals(f.Shell.CurrentPage, f.Profile)); await page.PendingDisposal;
        f.Profile.OpenDestination(MobileProfileDestination.Admin); Assert.Same(f.Profile, f.Shell.CurrentPage); Assert.Empty(f.Routes);
    }

    [AvaloniaFact]
    public async Task MobileAdmin_AccountSwitchDiscardsOldAdminDataAndReloadsOnceWithoutReloadingForUnchangedIdentity()
    {
        await using var f = await Fixture.CreateAsync(); var page = await OpenAdmin(f); f.Accounts.Notify(); Dispatcher.UIThread.RunJobs(); Assert.Single(f.Admin.Calls);
        var old = new TaskCompletionSource<DashboardOverview?>(TaskCreationOptions.RunContinuationsAsynchronously); f.Admin.Load = _ => old.Task; var stale = page.Session.LoadAsync();
        f.Admin.Load = _ => Task.FromResult<DashboardOverview?>(NativeAdminDashboardTests.Data(777)); f.Accounts.Set(SignedIn() with { UserId = "other-admin" });
        Assert.True(f.Admin.Calls[1].Token.IsCancellationRequested); Assert.Null(page.Session.Data); Dispatcher.UIThread.RunJobs(); await page.PendingLoad;
        old.SetResult(NativeAdminDashboardTests.Data(9999)); await stale; Assert.Equal(777, page.Session.Data!.Summary.TotalUsers); Assert.Equal(3, f.Admin.Calls.Count);
        Dispatcher.UIThread.RunJobs(); Assert.Contains("777", Texts(page)); Assert.DoesNotContain("9,999", Texts(page));
    }

    [AvaloniaFact]
    public async Task MobileAdmin_DirectUnauthorizedEntryDoesNotRequestOrExposeStatistics()
    {
        await using var f = await Fixture.CreateAsync(320); var page = new MobileAdminDashboardPage(f.Admin, f.Accounts, f.Shell); Assert.True(f.Shell.Push(page, handlesBottomSafeArea: true)); await page.PendingLoad;
        Dispatcher.UIThread.RunJobs(); Assert.Empty(f.Admin.Calls); Assert.Contains("此区域仅对管理员开放", Texts(page)); Assert.Empty(f.Window.OwnedWindows);
        Assert.True(await f.Shell.BackAsync()); await page.PendingDisposal;
    }

    [AvaloniaFact]
    public async Task MobileAdmin_PermissionRestoredReloadsOnceAndQueuedAccountChangesUseOnlyTheLatestIdentity()
    {
        await using var f = await Fixture.CreateAsync(); var page = await OpenAdmin(f);
        f.Admin.Authorized = false; f.Accounts.Notify(); Dispatcher.UIThread.RunJobs(); Assert.Null(page.Session.Data);
        f.Admin.Authorized = true; f.Accounts.Notify(); Dispatcher.UIThread.RunJobs(); await page.PendingLoad;
        Assert.NotNull(page.Session.Data); Assert.Equal(2, f.Admin.Calls.Count);
        f.Accounts.Set(SignedIn() with { UserId = "admin-b" }); f.Accounts.Set(SignedIn() with { UserId = "admin-c" }); f.Accounts.Notify();
        Dispatcher.UIThread.RunJobs(); await page.PendingLoad; Assert.Equal(3, f.Admin.Calls.Count); Assert.NotNull(page.Session.Data);
    }

    [AvaloniaTheory]
    [InlineData(DashboardChartType.Line)]
    [InlineData(DashboardChartType.Bar)]
    [InlineData(DashboardChartType.Donut)]
    public void MobileAdmin_ChartValuesCanBeReadByTouchWithoutRequiringHover(DashboardChartType type)
    {
        var plot = new DashboardPlot(type, ["11-22", "11-23"], [new() { Name = "访问", Values = [5, 10] }], "访问", " 次", false);
        var window = new Window { Width = 300, Height = 240, Content = plot }; window.Show(); window.UpdateLayout();
        try
        {
            using var pixels = new RenderTargetBitmap(new PixelSize(300, 240)); pixels.Render(plot);
            var point = type switch
            {
                DashboardChartType.Line => new Point(44 * 300d / 740, 112),
                DashboardChartType.Bar => new Point(120 * 300d / 740, 180),
                _ => new Point((70 + Math.Sin(Math.PI / 3) * 48) * 300d / 140, (70 - Math.Cos(Math.PI / 3) * 48) * 240d / 140)
            };
            var pointer = new Pointer(99, PointerType.Touch, true);
            plot.RaiseEvent(new PointerPressedEventArgs(plot, pointer, window, point, 0, new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other), KeyModifiers.None));
            Assert.Equal(type == DashboardChartType.Donut ? "访问：5 次" : "11-22 · 访问：5 次", plot.SelectedValue);
            Assert.True(plot.IsFocused); Assert.True(ToolTip.GetIsOpen(plot)); Assert.Contains("访问", AutomationProperties.GetHelpText(plot));
            Assert.Null(pointer.Captured); // Reading a value must leave vertical swipe scrolling available.
            plot.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape }); Assert.Null(plot.SelectedValue);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task MobileAdmin_ContentMetricSpacingAndCommerceColumnWeightsMatchOriginalBreakpoints()
    {
        await using var f = await Fixture.CreateAsync(393); var page = await OpenAdmin(f); page.Session.SelectTab(WMAdminDashboardTab.Content); Dispatcher.UIThread.RunJobs(); f.Window.UpdateLayout();
        var metrics = page.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Text == "模板总量").GetVisualAncestors().OfType<Grid>().First();
        Assert.Single(metrics.ColumnDefinitions); Assert.Equal(18, metrics.RowSpacing);
        Assert.All(metrics.Children.OfType<Border>(), border => Assert.Equal(0, border.BorderThickness.Top));
        f.Window.Width = 1100; page.Session.SelectTab(WMAdminDashboardTab.Commerce); Dispatcher.UIThread.RunJobs(); f.Window.UpdateLayout();
        var commerce = page.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Text == "已排除 0.01 元测试订单").GetVisualAncestors().OfType<Grid>().First();
        Assert.Equal(3, commerce.ColumnDefinitions.Count); Assert.Equal(1.5, commerce.ColumnDefinitions[0].Width.Value);
    }

    [AvaloniaFact]
    public void MobileAdmin_FirstTapKeepsTheSelectedValueWhenFocusScrollsAPartlyVisibleChart()
    {
        var plot = new DashboardPlot(DashboardChartType.Line, ["11-22", "11-23"], [new() { Name = "访问", Values = [5, 10] }], "访问", " 次", false) { Height = 240 };
        var focus = new Button { Content = "顶部", Height = 30 }; var content = new StackPanel { Children = { focus, plot } };
        var scroll = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var window = new Window { Width = 300, Height = 250, Content = scroll }; window.Show(); window.UpdateLayout(); focus.Focus();
        try
        {
            using var pixels = new RenderTargetBitmap(new PixelSize(300, 240)); pixels.Render(plot);
            var point = plot.TranslatePoint(new(44 * plot.Bounds.Width / 740, 112), window)!.Value;
            var pointer = new Pointer(101, PointerType.Touch, true);
            plot.RaiseEvent(new PointerPressedEventArgs(plot, pointer, window, point, 0, new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other), KeyModifiers.None));
            Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            Assert.Equal("11-22 · 访问：5 次", plot.SelectedValue); Assert.True(plot.IsFocused); Assert.Null(pointer.Captured);
        }
        finally { window.Close(); }
    }
}
