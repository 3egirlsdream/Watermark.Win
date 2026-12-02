using System.Reflection;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMApplicationServicesTests
{
    [Theory]
    [InlineData("/profile", "/profile")]
    [InlineData("/workspace/session-1?tab=color", "/workspace/session-1?tab=color")]
    [InlineData("/settings?section=update", "/settings?section=update")]
    [InlineData("https://example.com", "/profile")]
    [InlineData("//example.com/path", "/profile")]
    [InlineData("/../outside", "/profile")]
    [InlineData("/workspace\\outside", "/profile")]
    public void ReturnUrl_AllowsOnlySafeInternalAbsolutePaths(string candidate, string expected) =>
        Assert.Equal(expected, WMReturnUrl.Normalize(candidate));

    [Fact]
    public void HostNavigationBridge_RejectsExternalNavigation()
    {
        var bridge = new WMHostNavigationBridge();
        string? route = null;
        bridge.NavigationRequested += value => route = value;

        bridge.Navigate("https://example.com");

        Assert.Equal("/create", route);
    }

    [Theory]
    [InlineData("avatar.png", "https://cdn.thankful.top/avatar.png")]
    [InlineData("http://cdn.thankful.top/avatar.png", "https://cdn.thankful.top/avatar.png")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("../avatar.png", null)]
    public void AvatarUrl_IsNormalizedAndRejectsUnsafeValues(string value, string? expected)
    {
        var method = typeof(WMAccountService).GetMethod("ResolveAvatarUrl", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        Assert.Equal(expected, method!.Invoke(null, [value]));
    }
}
