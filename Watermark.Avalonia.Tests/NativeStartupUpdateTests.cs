using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativePreferencesTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesktopStartupUpdate_ChecksOnceInBackgroundAndOffersSettingsInAToast(bool accept)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-startup-update", Guid.NewGuid().ToString("N"));
        var response = new TaskCompletionSource<API<WMClientVersion>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<string>();
        var external = new External();
        var updates = new WMAppUpdateService(new NativeDesktopUpdateHost(external, "WatermarkV3", new Version(1, 2, 26), url =>
        {
            requests.Add(url);
            return response.Task;
        }));
        var window = StartupUpdateWorkbench(root, updates, external);
        window.Height = 500;
        window.Show();
        try
        {
            var startup = window.CheckStartupUpdateAsync(TimeSpan.FromMilliseconds(200));
            Assert.Empty(requests);
            await window.CheckStartupUpdateAsync(TimeSpan.Zero);
            await WaitAsync(() => requests.Count == 1);
            Assert.Contains("Client=WatermarkV3", Assert.Single(requests));
            const string notes = "新增功能与修复\n更新说明保留换行。";
            response.SetResult(new API<WMClientVersion>
            {
                success = true, data = new() { VERSION = "1.2.27", MEMO = notes, PATH = "https://example.test/update" }
            });
            await startup;
            Assert.Empty(window.OwnedWindows);
            var toast = Assert.Single(window.GetVisualDescendants().OfType<NativeToast>(), toast => toast.IsEffectivelyVisible);
            var message = Assert.Single(toast.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "发现新版本 1.2.27");
            Assert.True(Button(toast, "查看更新").IsEnabled);
            if (accept)
            {
                window.UpdateLayout();
                var center = message.TranslatePoint(new Point(message.Bounds.Width / 2, message.Bounds.Height / 2), window)!.Value;
                window.MouseDown(center, MouseButton.Left);
                window.MouseUp(center, MouseButton.Left);
            }
            else Click(toast, "忽略");
            var page = Assert.Single(window.GetVisualDescendants().OfType<PreferencesControls>());
            await page.PendingLoad;
            Assert.Equal(accept, window.GetVisualDescendants().OfType<PreferencesControls>().Any(page => page.IsEffectivelyVisible));
            Assert.False(toast.IsVisible);
            if (accept)
            {
                window.UpdateLayout();
                var scroll = Assert.Single(page.GetVisualDescendants().OfType<ScrollViewer>(), view =>
                    AutomationProperties.GetAutomationId(view) == "settings-scroll");
                var action = Button(page, "立即更新");
                var point = action.TranslatePoint(default, scroll);
                Assert.NotNull(point);
                Assert.InRange(point.Value.Y, 0, scroll.Bounds.Height - action.Bounds.Height);
                Assert.Equal(notes, AutomationProperties.GetHelpText(page.GetVisualDescendants().OfType<TextBlock>()
                    .Single(text => text.Text == "发现新版本 1.2.27")));
            }
            Assert.Empty(external.Opened);
            Assert.True(updates.State.UpdateAvailable);
            await window.CheckStartupUpdateAsync(TimeSpan.Zero);
            Assert.Single(requests);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
            await WaitAsync(() => !window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesktopStartupUpdate_SkipsTheToastWhenTheResultIsCurrentOrTheOwnerClosed(bool closeFirst)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-startup-update", Guid.NewGuid().ToString("N"));
        var response = new TaskCompletionSource<API<WMClientVersion>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var external = new External();
        var updates = new WMAppUpdateService(new NativeDesktopUpdateHost(external, "WatermarkV3", new Version(1, 2, 26), _ => response.Task));
        var window = StartupUpdateWorkbench(root, updates, external);
        window.Show();
        try
        {
            var toast = Assert.Single(window.GetVisualDescendants().OfType<NativeToast>());
            var startup = window.CheckStartupUpdateAsync(TimeSpan.Zero);
            if (closeFirst)
            {
                window.Close();
                await WaitAsync(() => !window.IsVisible);
            }
            response.SetResult(new API<WMClientVersion>
            {
                success = true, data = new() { VERSION = closeFirst ? "1.2.27" : "1.2.26", PATH = "https://example.test/update" }
            });
            await startup;
            Assert.False(toast.IsVisible);
            Assert.Empty(window.OwnedWindows);
            Assert.Empty(external.Opened);
        }
        finally
        {
            window.Close();
            await WaitAsync(() => !window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    public async Task DesktopUpdate_AllowsReturnHomeAndCancelsTheDownloadWhenTheWindowCloses()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-update-close", Guid.NewGuid().ToString("N"));
        var unfinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var updates = new Updates { Download = unfinished.Task };
        var window = StartupUpdateWorkbench(root, updates, new External());
        window.Show();
        try
        {
            await window.CheckStartupUpdateAsync(TimeSpan.FromMilliseconds(200));
            var toast = Assert.Single(window.GetVisualDescendants().OfType<NativeToast>(), toast => toast.IsEffectivelyVisible);
            Click(toast, "查看更新");
            var page = Assert.Single(window.GetVisualDescendants().OfType<PreferencesControls>());
            await page.PendingLoad;
            await WaitAsync(() => page.GetVisualDescendants().OfType<Button>().Any(button =>
                button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "立即更新"));
            Click(page, "立即更新");
            await WaitAsync(() => updates.State.IsDownloading);
            var operation = page.PendingAction;

            Click(window, "返回主界面");
            Assert.False(page.IsEffectivelyVisible);
            Assert.False(operation.IsCompleted);

            window.Close();
            await WaitAsync(() => !window.IsVisible);
            await operation;
            Assert.Equal(1, updates.Cancelled);
        }
        finally
        {
            unfinished.TrySetResult();
            if (window.IsVisible) window.Close();
            await WaitAsync(() => !window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    public async Task DesktopUpdateButton_AppearsInTopRightWhenUpdateAvailableAndOpensUpdateSettings()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-update-button", Guid.NewGuid().ToString("N"));
        var external = new External();
        var updates = new WMAppUpdateService(new NativeDesktopUpdateHost(external, "WatermarkV3", new Version(1, 2, 26), _ =>
            Task.FromResult(new API<WMClientVersion>
            {
                success = true,
                data = new() { VERSION = "1.2.27", MEMO = "修复已知问题", PATH = "https://example.test/update" }
            })));
        var window = StartupUpdateWorkbench(root, updates, external);
        window.Width = 1080;
        window.Height = 520;
        window.Show();
        try
        {
            var updateButton = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
                button => AutomationProperties.GetAutomationId(button) == "desktop-titlebar-update");
            Assert.False(updateButton.IsEffectivelyVisible);

            await window.CheckStartupUpdateAsync(TimeSpan.Zero);
            var toast = Assert.Single(window.GetVisualDescendants().OfType<NativeToast>(), t => t.IsEffectivelyVisible);
            Click(toast, "忽略");
            Assert.False(toast.IsVisible);

            window.UpdateLayout();
            Assert.True(updateButton.IsEffectivelyVisible);
            Assert.Contains("update-available", updateButton.Classes);
            Assert.Equal("有新版本", AutomationProperties.GetName(updateButton));
            Assert.Contains("1.2.27", ToolTip.GetTip(updateButton) as string ?? "", StringComparison.Ordinal);

            var buttonOrigin = updateButton.TranslatePoint(default, window);
            Assert.NotNull(buttonOrigin);
            Assert.True(buttonOrigin.Value.X > window.Width / 2);
            Assert.InRange(buttonOrigin.Value.Y, 0, 44);

            Click(updateButton);
            var page = Assert.Single(window.GetVisualDescendants().OfType<PreferencesControls>());
            await page.PendingLoad;
            Assert.True(page.IsEffectivelyVisible);
            Assert.True(Button(page, "立即更新").IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
            await WaitAsync(() => !window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    public async Task DesktopPeriodicUpdate_SilentlyChecksEveryEightHoursAndShowsTopRightUpdateButton()
    {
        Assert.Equal(TimeSpan.FromHours(8), PhotoWorkspaceWindow.PeriodicUpdateCheckInterval);

        var root = Path.Combine(Path.GetTempPath(), "watermark-periodic-update", Guid.NewGuid().ToString("N"));
        var external = new External();
        var callCount = 0;
        var updates = new WMAppUpdateService(new NativeDesktopUpdateHost(external, "WatermarkV3", new Version(1, 2, 26), _ =>
        {
            var current = Interlocked.Increment(ref callCount);
            return current switch
            {
                1 => Task.FromResult(new API<WMClientVersion>
                {
                    success = true,
                    data = new() { VERSION = "1.2.26", PATH = "https://example.test/current" }
                }),
                2 => Task.FromException<API<WMClientVersion>>(new InvalidOperationException("offline")),
                3 => Task.FromResult(new API<WMClientVersion>
                {
                    success = true,
                    data = new() { VERSION = "1.2.28", MEMO = "后台发现新版本", PATH = "https://example.test/update" }
                }),
                _ => Task.FromException<API<WMClientVersion>>(new InvalidOperationException("transient offline"))
            };
        }));
        var window = StartupUpdateWorkbench(root, updates, external);
        window.Show();
        try
        {
            var updateButton = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
                button => AutomationProperties.GetAutomationId(button) == "desktop-titlebar-update");
            var toast = Assert.Single(window.GetVisualDescendants().OfType<NativeToast>());

            await window.CheckStartupUpdateAsync(TimeSpan.Zero, TimeSpan.FromMilliseconds(80));
            Assert.Equal(1, Volatile.Read(ref callCount));
            Assert.False(updateButton.IsEffectivelyVisible);
            Assert.False(toast.IsVisible);

            await WaitAsync(() => Volatile.Read(ref callCount) >= 3 && updateButton.IsEffectivelyVisible);
            Assert.True(updates.State.UpdateAvailable);
            Assert.Equal("1.2.28", updates.State.AvailableVersion);
            Assert.Contains("1.2.28", ToolTip.GetTip(updateButton) as string ?? "", StringComparison.Ordinal);
            Assert.False(toast.IsVisible);

            await WaitAsync(() => Volatile.Read(ref callCount) >= 4);
            Assert.True(updates.State.UpdateAvailable);
            Assert.Equal("1.2.28", updates.State.AvailableVersion);
            Assert.True(updateButton.IsEffectivelyVisible);

            window.Close();
            await WaitAsync(() => !window.IsVisible);
            var countAfterClose = Volatile.Read(ref callCount);
            await Task.Delay(220);
            Assert.Equal(countAfterClose, Volatile.Read(ref callCount));
        }
        finally
        {
            if (window.IsVisible) window.Close();
            await WaitAsync(() => !window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static PhotoWorkspaceWindow StartupUpdateWorkbench(string root, IWMAppUpdateService updates, External external) =>
        new(workingRoot: root, libraryRoot: Path.Combine(root, "library"), accounts: new Accounts(),
            applicationServices: new NativeApplicationServices(new Membership(), new Settings(), new Cache(), updates, new Resources(), external));
}
