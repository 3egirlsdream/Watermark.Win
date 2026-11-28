using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMIOSAppUpdateTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IOSStoreUpdatesKeepTheIOSHostIdentityAndNeverQueryOrDownloadAnAndroidPackage(bool fail)
    {
        var host = new StoreHost(fail); var service = new WMAppUpdateService(host);
        Assert.False(host.IsMacAppStore); var state = await service.CheckAsync(); Assert.Equal(1, host.Opens);
        Assert.Equal(fail, state.HasError); Assert.False(state.UpdateAvailable); Assert.False(state.IsDownloading); Assert.Contains("App Store", state.Message);
        var result = await service.StartUpdateAsync(); Assert.Equal(2, host.Opens); Assert.Equal(!fail, result.Succeeded);
    }
    [Fact]
    public async Task AnAlreadyCanceledStoreCheckDoesNotOpenTheStore()
    {
        var host = new StoreHost(false); var service = new WMAppUpdateService(host); using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CheckAsync(cancel.Token)); Assert.Equal(0, host.Opens);
    }
    private sealed class StoreHost(bool fail) : IWMAppUpdateHost
    {
        public bool IsMacAppStore => false;
        public bool UsesAppStore => true;
        public int Opens;
        public Version GetVersion() => new(1, 2, 26);
        public string UpdateVersion => "";
        public string UpdateMessage => "";
        public string LinkPath => "https://apps.apple.com/app/id6504527992";
        public Task<bool> CheckUpdate() => throw new InvalidOperationException("iOS must not query an Android update channel");
        public Task Update(Action<long, long> progress) { Opens++; return fail ? Task.FromException(new IOException("offline")) : Task.CompletedTask; }
    }
}
