using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeWorkspaceStorageCapabilityTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-storage-probe", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Host_ProbesTheActualSessionVolume()
    {
        Assert.False(Directory.Exists(root));
        await using var host = new WMNativeWorkspaceHost(root);
        AssertVolume(host.Capabilities, root);
    }

    [Fact]
    public void Provider_ProbesTheSelectedVolumeWithoutCreatingTheDirectory()
    {
        Assert.False(Directory.Exists(root));
        AssertVolume(new WMHostImagingCapabilityProvider(new WMNativeImagingCapabilities(), root), root);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void LegacyHost_StillProbesTheApplicationDataVolume() =>
        AssertVolume(new WMHostImagingCapabilityProvider(new WMNativeImagingCapabilities()), Global.AppPath.BasePath);

    [Theory]
    [InlineData("")]
    [InlineData("\0invalid")]
    public void InvalidStoragePath_FailsClosedWithoutFallingBackToAnotherVolume(string root)
    {
        var provider = new WMHostImagingCapabilityProvider(new WMNativeImagingCapabilities(), root);
        var status = provider.Probe(WMImagingFeature.Png16);
        Assert.Equal(0, status.AvailableDiskBytes);
        Assert.False(status.IsAvailable);
    }

    [Fact]
    public void RequiredSpace_StillRejectsAnOperationOnTheSelectedVolume()
    {
        var provider = new WMHostImagingCapabilityProvider(new WMNativeImagingCapabilities(), Path.GetTempPath());
        var status = provider.Probe(WMImagingFeature.Png16, long.MaxValue);
        Assert.False(status.IsAvailable);
        Assert.Contains("磁盘空间不足", status.UnavailableReason);
    }

    private static void AssertVolume(IWMImagingCapabilityProvider provider, string path)
    {
        var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!);
        var before = drive.AvailableFreeSpace;
        var status = provider.Probe(WMImagingFeature.Png16);
        var after = drive.AvailableFreeSpace;
        // Other processes may write to the volume during the probe.
        const long tolerance = 64L * 1024 * 1024;
        Assert.InRange(status.AvailableDiskBytes, Math.Max(0, Math.Min(before, after) - tolerance), Math.Max(before, after) + tolerance);
    }

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
