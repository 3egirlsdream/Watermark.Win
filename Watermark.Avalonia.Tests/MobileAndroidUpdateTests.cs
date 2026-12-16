using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileProfileAccountTests
{
    [AvaloniaFact]
    public async Task AndroidSettingsUpdateCard_RendersCleanReleaseCardAndInsetDownloadProgressWithoutDuplicateAction()
    {
        await using var f = await Fixture.CreateAsync(android: true);
        await f.Hub.PendingLoad;

        f.Updates.State = new("2.0.25", HasChecked: true, UpdateAvailable: true, AvailableVersion: "2.0.26",
            ReleaseNotes: "1. 优化移动端导出体验\n2. 修复已知问题", Message: "发现新版本 2.0.26");
        f.Updates.Notify();
        f.Window.UpdateLayout();

        var texts = Texts(f.Hub);
        Assert.Contains("轻影 2.0.25", texts);
        Assert.Contains("新版本", texts);
        Assert.Contains("轻影 2.0.26", texts);
        Assert.Contains("1. 优化移动端导出体验\n2. 修复已知问题", texts);
        Assert.Empty(f.Hub.GetVisualDescendants().OfType<ProgressBar>());
        Assert.True(Button(f.Hub, "下载并安装 2.0.26").IsEnabled);

        // Switch to downloading at 0%: no duplicate action row, padded progress bar, no "0%" stall copy.
        f.Updates.State = f.Updates.State with { IsDownloading = true, DownloadProgress = 0, Message = "正在下载更新…" };
        f.Updates.Notify();
        f.Window.UpdateLayout();

        var downloadingTexts = Texts(f.Hub);
        Assert.Contains("正在连接更新服务器…", downloadingTexts);
        Assert.DoesNotContain("正在下载更新…", downloadingTexts);
        Assert.DoesNotContain(f.Hub.GetVisualDescendants().OfType<Button>(),
            b => AutomationProperties.GetName(b) == "下载并安装 2.0.26");

        var bar = Assert.Single(f.Hub.GetVisualDescendants().OfType<ProgressBar>());
        var cardGrid = f.Hub.GetVisualDescendants().OfType<Grid>()
            .Single(g => g.Children.Count == 5 && g.Children.All(c => c is Border));
        var updateCard = (Border)cardGrid.Children[3];
        var barOrigin = bar.TranslatePoint(default, updateCard);
        Assert.NotNull(barOrigin);
        Assert.True(barOrigin.Value.X >= 24, $"Expected progress bar inset >= 24px, actual {barOrigin.Value.X}");
        Assert.True(updateCard.Bounds.Width - (barOrigin.Value.X + bar.Bounds.Width) >= 24,
            "Expected symmetrical right inset on progress bar");
        Assert.All(f.Hub.GetVisualDescendants().OfType<Button>(),
            b => Assert.Equal(VerticalAlignment.Center, b.VerticalContentAlignment));
    }

    [AvaloniaFact]
    public async Task AndroidSettingsUpdateDownload_CanBeCancelledFromSettingsProgressCard()
    {
        await using var f = await Fixture.CreateAsync(android: true);
        await f.Hub.PendingLoad;

        var downloadGate = new TaskCompletionSource<WMResourceResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Updates.State = new("2.0.25", HasChecked: true, UpdateAvailable: true, AvailableVersion: "2.0.26",
            ReleaseNotes: "性能优化", Message: "发现新版本 2.0.26");
        f.Updates.Start = token =>
        {
            f.Updates.State = f.Updates.State with { IsDownloading = true, DownloadProgress = 35, Message = "正在下载更新… 35%" };
            f.Updates.Notify();
            token.Register(() =>
            {
                f.Updates.State = f.Updates.State with { IsDownloading = false, DownloadProgress = 0, Message = "更新下载已取消。" };
                f.Updates.Notify();
                downloadGate.TrySetCanceled(token);
            });
            return downloadGate.Task;
        };
        f.Updates.Notify();

        var starting = f.Maintenance.StartUpdateAsync();
        Assert.Equal(1, f.Shell.Dialogs.Count);
        Assert.Contains("2.0.25 → 2.0.26", Texts(f.Shell.Dialogs));
        Assert.Contains("性能优化", Texts(f.Shell.Dialogs));
        Click(f.Shell.Dialogs, "下载并安装");
        await Until(() => f.Updates.State.IsDownloading);
        f.Window.UpdateLayout();

        Assert.Contains("正在下载更新 35%", Texts(f.Hub));
        Click(f.Hub, "取消下载");
        await starting;

        Assert.True(f.Updates.StartToken.IsCancellationRequested);
        Assert.False(f.Updates.State.IsDownloading);
        Assert.True(f.Updates.State.UpdateAvailable);
    }

    [AvaloniaFact]
    public async Task AndroidStartupUpdate_ChecksAfterDelay_ShowsBadgeAndInteractiveDialogWithBackgroundDownload()
    {
        var checkResponse = new TaskCompletionSource<WMUpdateState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloadGate = new TaskCompletionSource<WMResourceResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var f = await ApplicationFixture.CreateAsync(configure: fix =>
        {
            fix.IsAndroid = true;
            fix.StartupUpdateDelay = TimeSpan.FromMilliseconds(40);
            fix.AppUpdates.State = new("2.0.25");
            fix.AppUpdates.Check = _ => checkResponse.Task;
            fix.AppUpdates.Start = token =>
            {
                fix.AppUpdates.State = fix.AppUpdates.State with { IsDownloading = true, DownloadProgress = 65, Message = "正在下载更新… 65%" };
                fix.AppUpdates.Notify();
                token.Register(() => downloadGate.TrySetCanceled(token));
                return downloadGate.Task;
            };
        });

        await f.View.Privacy.PendingStartup;
        // Wait for the delayed check to trigger automatically on Android.
        await Until(() => f.AppUpdates.Checks == 1);
        Assert.False(f.View.Shell!.HasUpdateBadge);

        checkResponse.SetResult(new("2.0.25", HasChecked: true, UpdateAvailable: true, AvailableVersion: "2.0.26",
            ReleaseNotes: "1. 全新更新弹窗\n2. 自动检查更新", Message: "发现新版本 2.0.26"));
        await f.View.PendingStartupUpdate;

        var shell = f.View.Shell!;
        Assert.True(shell.HasUpdateBadge);
        Assert.Equal(1, shell.Dialogs.Count);
        var dialogTexts = Texts(shell.Dialogs);
        Assert.Contains("发现新版本", dialogTexts);
        Assert.Contains("2.0.25 → 2.0.26", dialogTexts);
        Assert.Contains("1. 全新更新弹窗\n2. 自动检查更新", dialogTexts);

        // Tap "下载并安装": transitions inline to progress view inside the dialog.
        Click(shell.Dialogs, "下载并安装");
        await Until(() => f.AppUpdates.Starts == 1 && f.AppUpdates.State.IsDownloading);
        f.Window.UpdateLayout();
        var progressTexts = Texts(shell.Dialogs);
        Assert.Contains("正在下载新版本", progressTexts);
        Assert.Contains("65%", progressTexts);

        // Move to background: dialog closes, download keeps running (NOT cancelled).
        Click(shell.Dialogs, "后台下载");
        await Until(() => shell.Dialogs.Count == 0);
        Assert.False(f.AppUpdates.StartToken.IsCancellationRequested);
        Assert.True(f.AppUpdates.State.IsDownloading);

        // Finish download cleanly.
        f.AppUpdates.State = f.AppUpdates.State with { IsDownloading = false, DownloadProgress = 100, Message = "下载完成，已打开系统安装程序。" };
        f.AppUpdates.Notify();
        downloadGate.SetResult(new(true, "下载完成，已打开系统安装程序。"));
        await Until(() => f.Window.GetVisualDescendants().OfType<NativeToast>().Any(t =>
            t.IsVisible && Texts(t).Contains("下载完成，已打开系统安装程序。")));
    }

    [AvaloniaFact]
    public async Task AndroidStartupUpdate_UsesToastWhenUserIsOnSubpage_AndSkipsOnNonAndroidOrError()
    {
        // 1. Non-Android (iOS) must never auto-check on startup.
        await using (var ios = await ApplicationFixture.CreateAsync(configure: fix =>
        {
            fix.IsAndroid = false;
            fix.StartupUpdateDelay = TimeSpan.Zero;
        }))
        {
            await ios.View.Privacy.PendingStartup;
            await ios.View.PendingStartupUpdate;
            Assert.Equal(0, ios.AppUpdates.Checks);
            Assert.Equal(0, ios.View.Shell!.Dialogs.Count);
        }

        // 2. Android startup network failure is silent (no dialog, no error toast).
        await using (var offline = await ApplicationFixture.CreateAsync(configure: fix =>
        {
            fix.IsAndroid = true;
            fix.StartupUpdateDelay = TimeSpan.Zero;
            fix.AppUpdates.Check = _ => Task.FromResult(new WMUpdateState("2.0.25", HasChecked: true, HasError: true, Message: "网络不可用"));
        }))
        {
            await offline.View.Privacy.PendingStartup;
            await offline.View.PendingStartupUpdate;
            Assert.Equal(1, offline.AppUpdates.Checks);
            Assert.Equal(0, offline.View.Shell!.Dialogs.Count);
            Assert.False(offline.View.Shell.HasUpdateBadge);
            Assert.DoesNotContain(offline.Window.GetVisualDescendants().OfType<NativeToast>(), t => t.IsVisible);
        }

        // 3. When user already pushed a subpage before startup check finishes, show non-intrusive toast instead of modal dialog.
        var pending = new TaskCompletionSource<WMUpdateState>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var f = await ApplicationFixture.CreateAsync(configure: fix =>
        {
            fix.IsAndroid = true;
            fix.StartupUpdateDelay = TimeSpan.Zero;
            fix.AppUpdates.Check = _ => pending.Task;
        });
        await f.View.Privacy.PendingStartup;
        await Until(() => f.AppUpdates.Checks == 1);

        var subpage = new Border { Name = "dummy-subpage" };
        f.View.Shell!.PushPage(subpage);
        pending.SetResult(new("2.0.25", HasChecked: true, UpdateAvailable: true, AvailableVersion: "2.0.26",
            ReleaseNotes: "后台检测到的更新", Message: "发现新版本 2.0.26"));
        await f.View.PendingStartupUpdate;

        Assert.Equal(0, f.View.Shell.Dialogs.Count);
        Assert.True(f.View.Shell.HasUpdateBadge);
        var toast = Assert.Single(f.Window.GetVisualDescendants().OfType<NativeToast>(), t => t.IsVisible);
        Assert.Contains("发现新版本 2.0.26", Texts(toast));
        Assert.True(Button(toast, "查看更新").IsEnabled);
    }
}
