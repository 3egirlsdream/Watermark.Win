using System.Runtime.InteropServices;
using Watermark.Avalonia.Platforms.MacOS;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MacSideloadUpdateTests
{
    [Fact]
    public async Task ReplacementOnlyAcceptsBundlesOwnedByTheCurrentUser()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var directory = Directory.CreateTempSubdirectory("litograph-update-bundle-");
        try
        {
            Assert.True(await MacSideloadUpdate.CanReplaceBundleAsync(directory, CancellationToken.None));
            // The PKG installer creates root-owned bundles, which macOS refuses to move.
            Assert.False(await MacSideloadUpdate.CanReplaceBundleAsync(new DirectoryInfo("/usr/bin"), CancellationToken.None));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void PerArchitectureFilesFollowTheRunningProcess()
    {
        if (!OperatingSystem.IsMacOS()) return;
        const string version = "2.0.16";
        var feed = "https://cdn.thankful.top/releases/macos/Litograph-2.0.16-macos.zip";

        var arm = MacSideloadUpdate.ResolveFiles(feed, version, Architecture.Arm64);
        Assert.Equal("https://cdn.thankful.top/releases/macos/Litograph-2.0.16-macos.zip", arm.Archive);
        Assert.Equal("https://cdn.thankful.top/releases/macos/Litograph-2.0.16-macos.dmg", arm.DiskImage);

        var intel = MacSideloadUpdate.ResolveFiles(feed, version, Architecture.X64);
        Assert.Equal("https://cdn.thankful.top/releases/macos/Litograph-2.0.16-macos-intel.zip", intel.Archive);
        Assert.Equal("https://cdn.thankful.top/releases/macos/Litograph-2.0.16-macos-intel.dmg", intel.DiskImage);

        // The Intel feed URL is accepted as well, but the running architecture still wins.
        Assert.Equal(intel, MacSideloadUpdate.ResolveFiles(intel.Archive, version, Architecture.X64));
        // 2.0.15 and older clients receive the universal ZIP name from the feed.
        const string legacy = "https://cdn.thankful.top/releases/macos/Litograph-2.0.16.zip";
        Assert.Equal(arm, MacSideloadUpdate.ResolveFiles(legacy, version, Architecture.Arm64));
        Assert.Equal(intel, MacSideloadUpdate.ResolveFiles(legacy, version, Architecture.X64));
        Assert.Throws<InvalidOperationException>(() =>
            MacSideloadUpdate.ResolveFiles("https://cdn.thankful.top/releases/macos/Litograph-2.0.16.pkg", version, Architecture.Arm64));
        Assert.Throws<InvalidOperationException>(() =>
            MacSideloadUpdate.ResolveFiles("https://cdn.thankful.top/releases/macos/Litograph-2.0.15-macos.zip", version, Architecture.Arm64));
    }
}
