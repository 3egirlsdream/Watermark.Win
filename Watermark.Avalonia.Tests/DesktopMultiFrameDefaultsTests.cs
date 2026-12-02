using Avalonia.Headless.XUnit;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopMultiFrameDefaultsTests
{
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

}
