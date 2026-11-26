using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopMultiFrameDefaultsTests
{
    [AvaloniaFact]
    public async Task EmptyWorkbench_PersistsOriginalDesktopDefaultAndRestoresExplicitConfigurationOnRestart()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-desktop-stack-default", Guid.NewGuid().ToString("N"));
        PhotoWorkspaceWindow? window = null;
        try
        {
            window = await OpenWindowAsync(root, resume: false);
            var host = Host(window);
            var id = Assert.IsType<string>(host.Controller.State.SessionId);
            var initial = Assert.IsType<WMWorkspaceSession>((await host.Sessions.OpenAsync(id)).Session);
            Assert.Null(initial.MultiFrameConfiguration);
            Assert.Empty(initial.Media);
            var metrics = host.Metrics.Snapshot().Calls.ToArray();

            SelectMode(window, WMWorkspaceMode.MultiFrame);
            var current = await SavedAsync(host, id, session => session.MultiFrameConfiguration?.Mode == WMStackMode.StaticSky);
            Assert.Equal(initial.Revision + 1, current.Revision);
            Assert.Equal(WMWorkspaceMode.MultiFrame, current.Mode);
            var draft = Assert.IsType<WMMultiFrameDraft>(current.MultiFrameConfiguration);
            var defaults = WMMultiFrameStackSettings.CreateDefault(WMStackMode.StaticSky);
            Assert.Equal(defaults.NormalizeExposure, draft.NormalizeExposure);
            Assert.Equal(defaults.RepairHotPixels, draft.RepairHotPixels);
            Assert.Equal(defaults.AutoCrop, draft.AutoCrop);
            Assert.Equal(WMMultiFrameAdvancedDraft.CreateDefault(WMStackMode.StaticSky), draft.Advanced);
            Assert.Empty(draft.Roles);
            Assert.Equal(WMImagingFeature.MultiFrame, host.Controller.State.MultiFrameTool.Capability?.Feature);
            await UntilAsync(() => Equals(Algorithm(window, "银河堆栈").Tag, true));
            Assert.Equal(false, Algorithm(window, "星轨").Tag);

            Click(Algorithm(window, "星轨"));
            await UntilAsync(() => host.Controller.State.MultiFrameTool.Draft.Mode == WMStackMode.StarTrail);
            Assert.Equal(WMImagingFeature.StarTrail, host.Controller.State.MultiFrameTool.Capability?.Feature);
            await CommandAsync(window, "取消未保存配置");
            await UntilAsync(() => host.Controller.State is { HasTransientEdits: false }
                                   && host.Controller.State.MultiFrameTool.Draft.Mode == WMStackMode.StaticSky);
            Assert.Equal(WMImagingFeature.MultiFrame, host.Controller.State.MultiFrameTool.Capability?.Feature);

            Click(Algorithm(window, "星轨"));
            await UntilAsync(() => host.Controller.State.TransientEditMode == WMWorkspaceMode.MultiFrame &&
                                   Equals(Algorithm(window, "星轨").Tag, true));
            Click(Algorithm(window, "高级设置"));
            var low = Assert.Single(Inspector(window).GetVisualDescendants().OfType<NumericUpDown>(),
                control => AutomationProperties.GetName(control) == "Sigma Low");
            low.Value = 3.7m;
            await CommandAsync(window, "保存素材角色与参数");
            await SavedAsync(host, id, session => session.MultiFrameConfiguration is
                { Mode: WMStackMode.StarTrail, Advanced.SigmaLow: 3.7 });
            SelectMode(window, WMWorkspaceMode.Template);
            await SavedAsync(host, id, session => session.Mode == WMWorkspaceMode.Template);
            Assert.Empty(host.Controller.State.History);
            Assert.Null(host.Controller.State.PreviewUrl);
            Assert.Equal(metrics, host.Metrics.Snapshot().Calls);

            await CloseWindowAsync(window);
            window = await OpenWindowAsync(root, resume: true);
            host = Host(window);
            Assert.Equal(id, host.Controller.State.SessionId);
            SelectMode(window, WMWorkspaceMode.MultiFrame);
            var restored = await SavedAsync(host, id, session => session.Mode == WMWorkspaceMode.MultiFrame);
            Assert.Equal(WMStackMode.StarTrail, restored.MultiFrameConfiguration!.Mode);
            Assert.Equal(3.7, restored.MultiFrameConfiguration.Advanced!.SigmaLow);
            Assert.Equal(WMImagingFeature.StarTrail, host.Controller.State.MultiFrameTool.Capability?.Feature);
            await UntilAsync(() => Equals(Algorithm(window, "星轨").Tag, true));
            Assert.Equal(false, Algorithm(window, "银河堆栈").Tag);
            Assert.Empty(host.Controller.State.History);
            Assert.Null(host.Controller.State.PreviewUrl);
            Assert.DoesNotContain(host.Metrics.Snapshot().Calls, pair => pair.Key is
                WMWorkspaceMetricStage.Decode or WMWorkspaceMetricStage.Replay or WMWorkspaceMetricStage.Encode);
        }
        finally
        {
            if (window is { IsVisible: true }) await CloseWindowAsync(window);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task RepeatedDesktopModeActivation_InitializesOnlyOneEmptySessionRevision()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-desktop-stack-repeat", Guid.NewGuid().ToString("N"));
        try
        {
            await using var host = new WMNativeWorkspaceHost(root);
            var id = await host.CreateAsync();
            var before = Assert.IsType<WMWorkspaceSession>((await host.Sessions.OpenAsync(id)).Session);
            await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => host.Controller.SetDesktopModeAsync(WMWorkspaceMode.MultiFrame)));
            var after = Assert.IsType<WMWorkspaceSession>((await host.Sessions.OpenAsync(id)).Session);
            Assert.Equal(before.Revision + 1, after.Revision);
            Assert.Equal(WMStackMode.StaticSky, after.MultiFrameConfiguration?.Mode);
            Assert.Empty(host.Controller.State.History);
            Assert.False(host.Controller.State.HasTransientEdits);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<PhotoWorkspaceWindow> OpenWindowAsync(string root, bool resume)
    {
        var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "sessions"),
            libraryRoot: Path.Combine(root, "library"), resumeRecentOnStartup: resume) { Width = 900, Height = 640 };
        window.Show();
        await UntilAsync(() => (bool)typeof(PhotoWorkspaceWindow)
            .GetField("initialized", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!);
        window.UpdateLayout();
        return window;
    }

    private static async Task CloseWindowAsync(PhotoWorkspaceWindow window)
    {
        window.Close();
        await UntilAsync(() => !window.IsVisible);
    }

    private static WMNativeWorkspaceHost Host(PhotoWorkspaceWindow window) =>
        (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static MultiFrameControls Inspector(PhotoWorkspaceWindow window) =>
        Assert.Single(window.GetVisualDescendants().OfType<MultiFrameControls>());

    private static Button Algorithm(PhotoWorkspaceWindow window, string name) =>
        Assert.Single(Inspector(window).GetVisualDescendants().OfType<Button>(), control => AutomationProperties.GetName(control) == name);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task CommandAsync(PhotoWorkspaceWindow window, string name)
    {
        var action = Assert.Single(Inspector(window).ContextMenu!.Items.OfType<MenuItem>(),
            item => AutomationProperties.GetName(item) == name);
        await UntilAsync(() => action.IsEnabled);
        action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    private static void SelectMode(PhotoWorkspaceWindow window, WMWorkspaceMode mode)
    {
        var rail = Assert.Single(window.GetVisualDescendants().OfType<DesktopFeatureRail>());
        var button = rail.ModeButtons[mode];
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }

    private static async Task<WMWorkspaceSession> SavedAsync(WMNativeWorkspaceHost host, string id, Func<WMWorkspaceSession, bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        do
        {
            var session = (await host.Sessions.OpenAsync(id)).Session;
            if (session is not null && ready(session)) return session;
            await Task.Delay(20);
        } while (DateTime.UtcNow < deadline);
        throw new TimeoutException("The workspace configuration was not saved.");
    }

    private static async Task UntilAsync(Func<bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!ready() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(ready(), "The workspace did not reach the expected state.");
    }
}
