using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Watermark.Avalonia;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeExternalActionTests
{
    private sealed class Launcher : ILauncher
    {
        public List<Uri> Opened = []; public bool OnUiThread, Success = true;
        public Task<bool> LaunchUriAsync(Uri uri) { Opened.Add(uri); OnUiThread = Dispatcher.UIThread.CheckAccess(); return Task.FromResult(Success); }
        public Task<bool> LaunchFileAsync(IStorageItem storageItem) => throw new NotSupportedException();
    }
    [AvaloniaTheory]
    [InlineData("http://thankful.top/protocol")]
    [InlineData("https://thankful.top/private")]
    [InlineData("mailto:1002033394@qq.com")]
    public async Task PortableService_UsesOnePlatformLaunchOnTheUiThreadEvenWhenCalledByAWorker(string url)
    {
        var owner = new Window(); var launcher = new Launcher(); var service = new NativeExternalActions(owner, launcher);
        await Task.Run(() => service.OpenUrlAsync(url)); Assert.Equal(new Uri(url), Assert.Single(launcher.Opened)); Assert.True(launcher.OnUiThread);
        Assert.Equal(typeof(Controls.PhosphorIcon).Assembly, typeof(NativeExternalActions).Assembly);
    }
    [AvaloniaTheory]
    [InlineData("file:///C:/private.txt")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://files.example.test/a")]
    [InlineData("relative/path")]
    [InlineData("")]
    public async Task UnsupportedLinks_DoNotReachThePlatformLauncher(string url)
    {
        var launcher = new Launcher(); var service = new NativeExternalActions(new Window(), launcher);
        await Assert.ThrowsAsync<ArgumentException>(() => service.OpenUrlAsync(url)); Assert.Empty(launcher.Opened);
    }
    [AvaloniaFact]
    public async Task PlatformRejection_IsReportedAsAnErrorInsteadOfSilentlyClaimingTheLinkOpened()
    {
        var launcher = new Launcher { Success = false }; var service = new NativeExternalActions(new Window(), launcher);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.OpenUrlAsync("mailto:1002033394@qq.com")); Assert.Contains("无法打开", error.Message); Assert.Single(launcher.Opened);
    }
}
