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

    private static PhotoWorkspaceWindow StartupUpdateWorkbench(string root, IWMAppUpdateService updates, External external) =>
        new(workingRoot: root, libraryRoot: Path.Combine(root, "library"), accounts: new Accounts(),
            applicationServices: new NativeApplicationServices(new Membership(), new Settings(), new Cache(), updates, new Resources(), external));
}
