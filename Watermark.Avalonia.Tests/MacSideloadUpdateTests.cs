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
}
