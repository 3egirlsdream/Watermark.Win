using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileShellNavigationTests
{
    [AvaloniaTheory]
    [InlineData(320)]
    [InlineData(393)]
    [InlineData(719)]
    [InlineData(720)]
    [InlineData(932)]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(1100)]
    [InlineData(1360)]
    public async Task OrdinaryRoutesKeepTheOriginalNavigation_WhileTheEditorRetainsItsFullViewport(int width)
    {
        await using var shell = new MobileShell(_ => new Border());
        var window = new Window { Content = shell, Width = width, Height = 900 }; window.Show();
        try
        {
            using var route = new Route(); Assert.True(shell.Push(route)); shell.ApplySafeArea(new(8, 24, 12, 34)); window.UpdateLayout();
            var navigation = Assert.Single(shell.GetVisualDescendants().OfType<Border>(), item => AutomationProperties.GetAutomationId(item) == "mobile-app-navigation");
            Assert.True(navigation.IsEffectivelyVisible); Assert.True(shell.IsNavigationVisible);
            var point = route.TranslatePoint(default, window)!.Value;
            if (width < 720)
            {
                Assert.Equal(0, point.X); Assert.Equal(width, route.Bounds.Width); Assert.Equal(792, route.Bounds.Height);
                Assert.Equal(108, navigation.Bounds.Height); Assert.Equal(0, route.Safe.Bottom);
                Assert.Equal("当前页面", AutomationProperties.GetHelpText(Button(shell, "我的")));
                Assert.False(Button(shell, "设置").IsEffectivelyVisible);
            }
            else
            {
                var sidebar = width < 1024 ? 84 : 220;
                Assert.Equal(sidebar, navigation.Bounds.Width); Assert.Equal(sidebar, point.X); Assert.Equal(width - sidebar, route.Bounds.Width); Assert.Equal(900, route.Bounds.Height);
                Assert.Equal(34, route.Safe.Bottom); Assert.Equal("当前页面", AutomationProperties.GetHelpText(Button(shell, "设置")));
                Assert.NotEqual("当前页面", AutomationProperties.GetHelpText(Button(shell, "我的")));
                var selectedIcon = Assert.Single(Button(shell, "设置").GetVisualDescendants().OfType<Watermark.Avalonia.Controls.PhosphorIcon>());
                var iconFrame = Assert.IsType<Border>(selectedIcon.Parent);
                Assert.Equal(width < 1024 ? global::Avalonia.Media.Color.Parse("#EAF2FF") : global::Avalonia.Media.Colors.Transparent, Assert.IsAssignableFrom<global::Avalonia.Media.ISolidColorBrush>(iconFrame.Background).Color);
            }
            foreach (var button in new[] { Button(shell, "创作"), Button(shell, "模板"), Button(shell, "我的") }) Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment);
            var editor = new Border(); Assert.True(shell.Push(editor)); window.UpdateLayout();
            Assert.False(navigation.IsEffectivelyVisible); Assert.Equal(width - 20, editor.Bounds.Width); // Unaware pages receive the horizontal safe insets.
            Assert.True(await shell.BackAsync()); window.UpdateLayout(); Assert.Same(route, shell.CurrentPage); Assert.True(navigation.IsEffectivelyVisible);
            Assert.True(await shell.NavigateAsync(MobileSection.Templates)); Assert.Equal(1, route.Disposals);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task NavigationResizeKeepsTheSamePageAndDialog_AndTabChangesStillHonorTheGuard()
    {
        await using var shell = new MobileShell(_ => new Border()); var route = new Route(); shell.Push(route);
        var window = new Window { Content = shell, Width = 393, Height = 870 }; window.Show();
        try
        {
            var dialog = shell.Dialogs.Show<bool>(new TextBox());
            foreach (var width in new[] { 720, 1100, 719, 1024, 393 }) { window.Width = width; await Task.Delay(20); window.UpdateLayout(); Assert.Equal(width, shell.Bounds.Width); Assert.Same(route, shell.CurrentPage); Assert.Equal(1, shell.NavigationDepth); Assert.Equal(1, shell.Dialogs.Count); Assert.Equal(0, route.Disposals); }
            Assert.False(await shell.NavigateAsync(MobileSection.Create, resetCurrent: true)); dialog.Close(false); route.CanLeave = false;
            Assert.False(await shell.NavigateAsync(MobileSection.Create, resetCurrent: true)); Assert.Same(route, shell.CurrentPage); Assert.Equal(0, route.Disposals);
            route.CanLeave = true; Assert.True(await shell.NavigateAsync(MobileSection.Create, resetCurrent: true)); Assert.Equal(1, route.Disposals);
        }
        finally { window.Close(); }
    }
    [AvaloniaTheory]
    [InlineData(393)]
    [InlineData(1100)]
    public async Task NavigationHoverAndPressPreserveTheOriginalBackgroundAndCenteredIcon(int width)
    {
        await using var shell = new MobileShell(_ => new Border()); shell.Push(new Route());
        var window = new Window { Content = shell, Width = width, Height = 900 }; window.Show(); window.UpdateLayout();
        try
        {
            var button = Button(shell, width < 720 ? "我的" : "设置"); var before = button.Background;
            var presenter = button.GetVisualDescendants().OfType<ContentPresenter>().Single(item => item.Name == "PART_ContentPresenter");
            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseMove(point); Assert.True(button.IsPointerOver); Assert.Equal(before, presenter.Background);
            window.MouseDown(point, MouseButton.Left); Assert.Equal(before, presenter.Background); window.MouseUp(point, MouseButton.Left);
            var icon = Assert.Single(button.GetVisualDescendants().OfType<Watermark.Avalonia.Controls.PhosphorIcon>());
            var center = icon.TranslatePoint(new Point(icon.Bounds.Width / 2, icon.Bounds.Height / 2), button)!.Value;
            Assert.InRange(Math.Abs(width < 720 ? center.X - button.Bounds.Width / 2 : center.Y - button.Bounds.Height / 2), 0, 1);
            var content = Assert.IsType<StackPanel>(button.Content); var contentCenter = content.TranslatePoint(new Point(0, content.Bounds.Height / 2), button)!.Value;
            Assert.InRange(Math.Abs(contentCenter.Y - button.Bounds.Height / 2), 0, 1);
            if (width >= 1024)
            {
                var brand = Button(shell, "轻影创作"); var mark = Assert.Single(brand.GetVisualDescendants().OfType<Border>(), border => border.Child is TextBlock { Text: "影" });
                Assert.Equal(22, mark.TranslatePoint(default, window)!.Value.X); Assert.Equal(48, mark.Bounds.Width);
            }
        }
        finally { window.Close(); }
    }
    [AvaloniaFact]
    public async Task ShortWideSidebarCanScrollToTheLastRecentSessionWithoutMovingTheCurrentPage()
    {
        await using var shell = new MobileShell(_ => new Border()); shell.SetRecentSessions(Enumerable.Range(0, 3).Select(index => new WMWorkspaceSession { Id = "recent-" + index }).ToArray());
        var window = new Window { Content = shell, Width = 1100, Height = 300 }; window.Show(); window.UpdateLayout();
        try
        {
            var page = shell.CurrentPage; var nav = Assert.Single(shell.GetVisualDescendants().OfType<Border>(), item => AutomationProperties.GetAutomationId(item) == "mobile-app-navigation");
            var scroll = Assert.IsType<ScrollViewer>(nav.Child); Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            scroll.Offset = new Vector(0, scroll.Extent.Height); window.UpdateLayout();
            var last = Assert.Single(shell.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetAutomationId(button) == "recent-session-recent-2"); var point = last.TranslatePoint(default, window)!.Value;
            Assert.Equal("未命名会话", ToolTip.GetTip(last)); Assert.DoesNotContain("recent-2", AutomationProperties.GetName(last));
            Assert.InRange(point.Y, 0, 300 - last.Bounds.Height); Assert.Same(page, shell.CurrentPage);
            window.Width = 393; await Task.Delay(20); window.UpdateLayout(); Assert.Equal(393, shell.Bounds.Width); Assert.Equal(74, nav.Bounds.Height); Assert.Equal(new Thickness(12, 4, 12, 0), nav.Padding);
        }
        finally { window.Close(); }
    }
    private static Button Button(Control owner, string name) => Assert.Single(owner.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name);
    private sealed class Route : UserControl, IMobileAppShellPage, IMobileSafeAreaAware, IMobileNavigationGuard, IDisposable
    {
        public MobileNavigationItem? NavigationItem => MobileNavigationItem.Settings;
        public Thickness Safe; public int Disposals; public bool CanLeave = true;
        public bool IsBusy => !CanLeave;
        public Task<bool> CanLeaveAsync() => Task.FromResult(CanLeave);
        public void ApplySafeArea(Thickness padding) => Safe = padding;
        public void Dispose() => Disposals++;
    }
}

public sealed partial class MobileProfileAccountTests
{
    [AvaloniaFact]
    public async Task SidebarSettingsUsesTheApplicationRoute_AndRetainsThePreviousTemplateRootWithoutRendering()
    {
        await using var f = await ApplicationFixture.CreateAsync(width: 1100, height: 900); await f.View.Privacy.PendingStartup; await f.View.PendingRecents;
        var shell = f.View.Shell!; Assert.True(await shell.NavigateAsync(MobileSection.Templates)); var templates = Assert.IsType<MobileTemplatesPage>(shell.CurrentPage); await templates.PendingLoad;
        var before = f.Workspace.Metrics.Snapshot().Calls; Click(shell, "设置"); await f.View.PendingAction;
        var settings = Assert.IsType<MobileSettingsPage>(shell.CurrentPage); await settings.PendingLoad; Assert.Equal(MobileSection.Profile, shell.Section);
        Assert.True(await shell.BackAsync()); Assert.IsType<MobileProfilePage>(shell.CurrentPage);
        Assert.True(await shell.NavigateAsync(MobileSection.Templates)); Assert.Same(templates, shell.CurrentPage); Assert.Equal(before, f.Workspace.Metrics.Snapshot().Calls);
    }

    [AvaloniaFact]
    public async Task SidebarRecentCannotReplaceAnInFlightPhotoPicker_AndThenOpensTheOwnedSession()
    {
        var picked = new TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var f = await ApplicationFixture.CreateAsync(width: 1100, height: 900, configure: fixture => fixture.Picker.Pick = _ => picked.Task);
        await f.View.Privacy.PendingStartup; var shell = f.View.Shell!; var home = Assert.IsType<MobileCreateControls>(shell.CurrentPage);
        var source = Path.Combine(f.Root, "recent.png"); await File.WriteAllBytesAsync(source, Png());
        var id = await f.Workspace.Sessions.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.ColorGrade, [source]));
        shell.SetRecentSessions(await f.Workspace.Sessions.ListRecentAsync()); f.Window.UpdateLayout();
        var recent = Assert.Single(shell.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetAutomationId(button) == "recent-session-" + id);
        Click(home, "照片调色"); Assert.True(home.IsBusy); recent.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent)); await f.View.PendingAction;
        Assert.Same(home, shell.CurrentPage); Assert.Null(f.Workspace.Controller.State.SessionId);
        picked.SetResult([]); await Until(() => !home.IsBusy);
        recent.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent)); await f.View.PendingAction;
        Assert.IsType<MobileWorkspacePage>(shell.CurrentPage); Assert.Equal(id, f.Workspace.Controller.State.SessionId); Assert.False(shell.IsNavigationVisible);
        Assert.Equal(1, f.Workspace.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
    }

    [AvaloniaTheory]
    [InlineData("account", 393)]
    [InlineData("settings", 393)]
    [InlineData("resources", 393)]
    [InlineData("membership", 393)]
    [InlineData("diagnostics", 393)]
    [InlineData("admin", 393)]
    [InlineData("privacy", 393)]
    [InlineData("account", 1100)]
    [InlineData("settings", 1100)]
    [InlineData("resources", 1100)]
    [InlineData("membership", 1100)]
    [InlineData("diagnostics", 1100)]
    [InlineData("admin", 1100)]
    [InlineData("privacy", 1100)]
    public async Task BusinessRoutesRetainTheSameAppChromeAndTheOriginalActiveNavigation(string route, int width)
    {
        await using var f = await Fixture.CreateAsync(width, 900);
        switch (route)
        {
            case "account": f.Profile.OpenAccount(Watermark.Avalonia.NativeAccountMode.Login); break;
            case "settings": f.Profile.OpenSettings(); break;
            case "admin": await OpenAdmin(f); break;
            default: f.Profile.OpenDestination(route switch { "resources" => MobileProfileDestination.Resources, "membership" => MobileProfileDestination.Membership, "diagnostics" => MobileProfileDestination.Diagnostics, _ => MobileProfileDestination.Privacy }); break;
        }
        f.Window.UpdateLayout(); var page = f.Shell.CurrentPage; Assert.IsAssignableFrom<IMobileAppShellPage>(page); Assert.True(f.Shell.IsNavigationVisible);
        Assert.Equal(width < 720 ? 826 : 900, page.Bounds.Height);
        Assert.Equal(width < 720 ? 393 : 880, page.Bounds.Width);
        var active = route is "admin" or "privacy" ? null : width >= 720 && route is "settings" or "resources" or "diagnostics" ? "设置" : "我的";
        var navigation = Assert.Single(f.Shell.GetVisualDescendants().OfType<Border>(), item => AutomationProperties.GetAutomationId(item) == "mobile-app-navigation");
        foreach (var button in navigation.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible && new[] { "创作", "模板", "我的", "设置" }.Contains(AutomationProperties.GetName(button))))
            Assert.Equal(AutomationProperties.GetName(button) == active, AutomationProperties.GetHelpText(button) == "当前页面");
        Assert.True(await f.Shell.BackAsync()); Assert.Same(f.Profile, f.Shell.CurrentPage); Assert.Empty(f.Window.OwnedWindows);
    }
}
