using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativeAdminDashboardTests
{
    [AvaloniaTheory]
    [InlineData("overview", 1280, 850)]
    [InlineData("compact", 900, 620)]
    [InlineData("boundary", 980, 850)]
    [InlineData("above", 981, 850)]
    [InlineData("wide", 1680, 920)]
    [InlineData("scrolled", 900, 620)]
    [InlineData("loading", 1280, 850)]
    [InlineData("error", 1280, 850)]
    [InlineData("refreshing", 1280, 850)]
    [InlineData("traffic", 1280, 850)]
    [InlineData("content", 1280, 850)]
    [InlineData("commerce", 1280, 850)]
    public async Task DesktopDashboard_MatchesWindowsWebView2Layout(string scenario, int width, int height)
    {
        var service = new Service { Blocking = scenario == "loading", Failure = scenario == "error" };
        var window = new Window { Width = width, Height = height };
        var shell = new DesktopAuxiliaryShell(() => { }, _ => { });
        await using var page = new AdminDashboardControls(service, () => Today, showClose: false) { LayoutViewportWidth = () => window.ClientSize.Width };
        shell.Pages.Children.Add(page);
        shell.Present(DesktopAuxiliarySection.Admin);
        window.Content = shell;
        window.Show();
        try
        {
            var activating = page.ActivateAsync();
            if (scenario != "loading") await activating;
            var tab = scenario switch
            {
                "traffic" => WMAdminDashboardTab.Traffic,
                "content" => WMAdminDashboardTab.Content,
                "commerce" => WMAdminDashboardTab.Commerce,
                _ => WMAdminDashboardTab.Overview
            };
            page.Session.SelectTab(tab);
            if (scenario == "refreshing")
            {
                service.Blocking = true;
                _ = page.Session.LoadAsync(true);
            }
            Pump(window);
            Pump(window);
            const string prefix = "desktop-admin-";
            var controls = page.GetVisualDescendants().OfType<Control>()
                .Where(control => control.IsEffectivelyVisible && AutomationProperties.GetAutomationId(control)?.StartsWith(prefix, StringComparison.Ordinal) == true)
                .ToDictionary(control => AutomationProperties.GetAutomationId(control)![prefix.Length..]);
            using var stream = typeof(NativeAdminDashboardTests).Assembly.GetManifestResourceStream(
                "Watermark.Avalonia.Tests.Fixtures.DesktopAdminDashboardBrowserBaseline.json");
            using var baseline = JsonDocument.Parse(stream!);
            var sample = baseline.RootElement.GetProperty("samples").GetProperty(scenario);
            var scroll = Assert.IsType<ScrollViewer>(controls["scroll"]);
            var offset = sample.GetProperty("scroll").GetDouble();
            if (offset > 0)
            {
                scroll.Offset = new Vector(0, offset);
                Pump(window);
            }
            Assert.Equal(offset, scroll.Offset.Y, 3);
            controls["shell"] = page;
            controls["refreshIcon"] = Icon(controls["refresh"]);
            controls["preset"] = controls["preset1"];
            for (var index = 0; index < 4; index++) controls["tabIcon" + index] = Icon(controls["tab" + index]);
            if (Charts(page).FirstOrDefault() is { } chart) controls["chartPlot"] = chart.Plot;
            foreach (var entry in sample.GetProperty("layout").EnumerateObject())
            {
                Assert.True(controls.TryGetValue(entry.Name, out var control), $"Missing {scenario}/{entry.Name}.");
                var point = control!.TranslatePoint(default, shell)!.Value;
                var actual = new[] { point.X, point.Y, control.Bounds.Width, control.Bounds.Height };
                for (var axis = 0; axis < actual.Length; axis++)
                {
                    var difference = Math.Abs(actual[axis] - entry.Value[axis].GetDouble());
                    // The glyph advances of the optional note vary with the host font fallback.
                    var tolerance = entry.Name == "kpiNote" && axis == 2 ? .8 : .025;
                    Assert.True(difference <= tolerance, $"{scenario}/{entry.Name}[{axis}] differs by {difference:F3} DIP.");
                }
            }
            Assert.Equal(scenario is not ("loading" or "refreshing"), Assert.IsType<Button>(controls["refresh"]).IsEnabled);
            var refreshLine = Assert.Single(page.GetVisualDescendants().OfType<ProgressBar>(),
                item => AutomationProperties.GetAutomationId(item) == "desktop-admin-refreshLine");
            Assert.Equal(scenario == "refreshing", refreshLine.IsIndeterminate);
            foreach (var name in new[] { "firstInput", "lastInput" })
            {
                var input = Assert.Single(controls[name].GetVisualDescendants().OfType<TextBox>());
                var presenter = Assert.Single(input.GetVisualDescendants().OfType<TextPresenter>());
                var center = presenter.TranslatePoint(new Point(0, presenter.Bounds.Height / 2), controls[name])!.Value;
                Assert.InRange(Math.Abs(center.Y - controls[name].Bounds.Height / 2), 0, .5);
            }
        }
        finally
        {
            foreach (var call in service.Calls) call.Result.TrySetResult(null);
            window.Close();
        }

        static PhosphorIcon Icon(Control control) => control.GetVisualDescendants().OfType<PhosphorIcon>().Single();
    }

    [AvaloniaFact]
    public async Task DesktopDashboard_ChangingAdministratorsClearsTheOldDataAndCancelsTheOldRequest()
    {
        var directory = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "watermark-admin-account-tests")).CreateSubdirectory(Guid.NewGuid().ToString("N"));
        var accounts = new SignedOut();
        accounts.SetAccount("first-fixture-admin");
        var service = new Service();
        var window = new PhotoWorkspaceWindow(workingRoot: directory.FullName, accounts: accounts, adminDashboard: service);
        window.Show();
        try
        {
            Click("我的模板");
            Click("运营看板");
            var dashboard = window.GetVisualDescendants().OfType<AdminDashboardControls>().Single();
            Assert.Equal(1234, dashboard.Session.Data!.Summary.TotalUsers);

            service.Blocking = true;
            var previousLoad = dashboard.Session.LoadAsync(true);
            accounts.SetAccount("second-fixture-admin");
            Assert.True(service.Calls[1].Token.IsCancellationRequested);
            Assert.Null(dashboard.Session.Data);
            Pump(window);
            Assert.Equal(3, service.Calls.Count);
            service.Calls[1].Result.SetResult(Data(100));
            await previousLoad;
            Assert.Null(dashboard.Session.Data);
            service.Calls[2].Result.SetResult(Data(200));
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (dashboard.Session.IsLoading && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.Equal(200, dashboard.Session.Data!.Summary.TotalUsers);
        }
        finally
        {
            foreach (var call in service.Calls) call.Result.TrySetResult(null);
            window.Close();
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (window.IsVisible && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.False(window.IsVisible);
            if (directory.Exists) directory.Delete(true);
        }

        void Click(string name)
        {
            Pump(window);
            var button = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
                control => control.IsEffectivelyVisible && AutomationProperties.GetName(control) == name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window);
        }
    }
}
