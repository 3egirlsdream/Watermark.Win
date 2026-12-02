using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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
    public async Task WindowsStartupUpdate_ChecksOnceOnTheOriginalScheduleAndUsesTheOwnedPrompt(bool accept)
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
        window.Show();
        try
        {
            await window.CheckStartupUpdateAsync(new DateTime(2026, 1, 2));
            Assert.Empty(requests);
            var startup = window.CheckStartupUpdateAsync(new DateTime(2026, 1, 3));
            await window.CheckStartupUpdateAsync(new DateTime(2026, 1, 3));
            Assert.Contains("Client=WatermarkV3", Assert.Single(requests));
            const string notes = "新增功能与修复\n更新说明保留换行。";
            response.SetResult(new API<WMClientVersion>
            {
                success = true, data = new() { VERSION = "1.2.27", MEMO = notes, PATH = "https://example.test/update" }
            });
            await WaitAsync(() => window.OwnedWindows.Any());
            var prompt = Assert.Single(window.OwnedWindows);
            prompt.UpdateLayout();
            Assert.Equal("软件更新", prompt.Title);
            var text = prompt.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text);
            Assert.Contains("发现新版本 V1.2.27", text);
            Assert.Contains(notes, text);
            Assert.True(Button(prompt, "立即查看").IsDefault);
            Assert.True(Button(prompt, "下次再说").IsCancel);

            Click(prompt, accept ? "立即查看" : "下次再说");
            await startup;
            Assert.Empty(window.OwnedWindows);
            Assert.Equal(accept, window.GetVisualDescendants().OfType<PreferencesControls>().Any(page => page.IsEffectivelyVisible));
            Assert.Empty(external.Opened);
            Assert.True(updates.State.UpdateAvailable);
            await window.CheckStartupUpdateAsync(new DateTime(2026, 1, 3));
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
    public async Task WindowsStartupUpdate_SkipsThePromptWhenTheResultIsCurrentOrTheOwnerClosed(bool closeFirst)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-startup-update", Guid.NewGuid().ToString("N"));
        var response = new TaskCompletionSource<API<WMClientVersion>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var external = new External();
        var updates = new WMAppUpdateService(new NativeDesktopUpdateHost(external, "WatermarkV3", new Version(1, 2, 26), _ => response.Task));
        var window = StartupUpdateWorkbench(root, updates, external);
        window.Show();
        try
        {
            var startup = window.CheckStartupUpdateAsync(new DateTime(2026, 1, 3));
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

    private static PhotoWorkspaceWindow StartupUpdateWorkbench(string root, IWMAppUpdateService updates, External external) =>
        new(workingRoot: root, libraryRoot: Path.Combine(root, "library"), accounts: new Accounts(),
            applicationServices: new NativeApplicationServices(new Membership(), new Settings(), new Cache(), updates, new Resources(), external));
}
