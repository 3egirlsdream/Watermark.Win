using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class DesktopPreviewWorkspaceTests
{
    [AvaloniaFact]
    public async Task AuxiliaryNavigation_PreservesSessionAndBlocksWorkspaceUndoUntilReturn()
    {
        var service = new SidebarMarket();
        await using var fixture = await Fixture.Open(marketplace: service);
        var window = fixture.Window; var host = fixture.Host;
        window.Width = 1087; window.UpdateLayout();
        var sidebar = Field<TemplateLibraryControls>(window, "templateSidebar");
        var launch = Button(sidebar, "我的模板");
        Assert.True(launch.Focus());
        Assert.True(host.Controller.State.CanUndo);
        await Until(() => Field<global::Avalonia.Media.Imaging.Bitmap?>(window, "displayed") is not null
            && Field<string?>(window, "displayedUrl") == host.Controller.State.PreviewUrl);
        var before = host.Controller.State;
        var metrics = host.Metrics.Snapshot(); var pixels = Read(host);
        var cache = Field<NativePreviewBitmapCache>(window, "previewPixels"); var decodes = cache.DecodeCount;

        Click(launch);
        var shell = window.GetVisualDescendants().OfType<DesktopAuxiliaryShell>().Single();
        Assert.True(shell.IsVisible);
        Assert.True(shell.Back.IsFocused);
        Assert.Equal(window.ClientSize, shell.Bounds.Size);
        var toolbar = Field<Border>(window, "workspaceToolbar");
        Assert.False(toolbar.IsEffectivelyVisible);
        Assert.False(sidebar.IsEffectivelyVisible);
        var field = Field<TemplateLibraryControls>(window, "templatePage").GetVisualDescendants().OfType<TextBox>().Single();
        Assert.Equal(230, Assert.IsType<Border>(field.Parent!.Parent).Bounds.Width);

        var market = Button(shell, "模板市场");
        Assert.True(market.Focus()); Click(market);
        await Until(() => service.Searches == 1);
        Assert.Contains("active", market.Classes);
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control); window.KeyReleaseQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(before.History, host.Controller.State.History);
        Assert.Equal(before.Media.Select(m => m.Id), host.Controller.State.Media.Select(m => m.Id));
        Assert.Equal(before.CurrentMediaId, host.Controller.State.CurrentMediaId);
        Assert.Equal(before.PreviewUrl, host.Controller.State.PreviewUrl);

        Click(shell.Back);
        Assert.False(shell.IsVisible);
        Assert.True(toolbar.IsEffectivelyVisible);
        Assert.True(launch.IsFocused);
        Assert.Equal(before.History, host.Controller.State.History);
        Assert.Equal(pixels, Read(host));
        Assert.Equal(decodes, cache.DecodeCount);
        Assert.Equal(metrics.Calls.OrderBy(p => p.Key), host.Metrics.Snapshot().Calls.OrderBy(p => p.Key));

        void Click(Button button)
        {
            var point = Center(button, window);
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
            window.UpdateLayout();
        }
    }
}
