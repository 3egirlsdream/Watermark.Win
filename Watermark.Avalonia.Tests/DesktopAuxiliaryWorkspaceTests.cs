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
    public async Task AuxiliaryNavigation_KeepsMaterialsAndPreservesActiveSession()
    {
        var service = new SidebarMarket();
        await using var fixture = await Fixture.Open(marketplace: service);
        var window = fixture.Window; var host = fixture.Host;
        var sidebar = Field<TemplateLibraryControls>(window, "templateSidebar");
        var templateMenuBtn = window.GetVisualDescendants().OfType<Button>()
            .Single(b => global::Avalonia.Automation.AutomationProperties.GetAutomationId(b) == "desktop-titlebar-menu-templates");
        var launch = templateMenuBtn.ContextMenu!.Items.OfType<MenuItem>()
            .Single(item => item.Header as string == "我的模板");
        Assert.True(templateMenuBtn.Focus());
        Assert.False(host.Controller.State.CanUndo);
        await Until(() => Field<global::Avalonia.Media.Imaging.Bitmap?>(window, "displayed") is not null
            && Field<string?>(window, "displayedUrl") == host.Controller.State.PreviewUrl);
        var before = host.Controller.State;
        var metrics = host.Metrics.Snapshot(); var pixels = Read(host);
        var cache = Field<NativePreviewBitmapCache>(window, "previewPixels"); var decodes = cache.DecodeCount;

        launch.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        window.UpdateLayout();
        var shell = window.GetVisualDescendants().OfType<DesktopAuxiliaryShell>().Single();
        Assert.True(shell.IsVisible);
        var backButton = window.GetVisualDescendants().OfType<Button>()
            .Single(b => global::Avalonia.Automation.AutomationProperties.GetAutomationId(b) == "desktop-titlebar-back");
        Assert.True(backButton.IsFocused);
        var materials = Field<DesktopMediaStrip>(window, "mediaPane");
        Assert.False(materials.IsEffectivelyVisible);
        Assert.InRange(Math.Abs(shell.Bounds.Width - window.ClientSize.Width), 0, 1);
        Assert.False(sidebar.IsEffectivelyVisible);
        Assert.True(Field<TemplateLibraryControls>(window, "templatePage").IsEffectivelyVisible);

        var market = Button(shell, "模板市场");
        Assert.True(market.Focus()); Click(market);
        await Until(() => service.Searches == 1);
        Assert.Contains("active", market.Classes);
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control); window.KeyReleaseQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(before.History, host.Controller.State.History);
        Assert.Equal(before.Media.Select(m => m.Id), host.Controller.State.Media.Select(m => m.Id));
        Assert.Equal(before.CurrentMediaId, host.Controller.State.CurrentMediaId);
        Assert.Equal(before.PreviewUrl, host.Controller.State.PreviewUrl);

        Click(backButton);
        Assert.False(shell.IsVisible);
        Assert.True(materials.IsEffectivelyVisible);
        Assert.True(templateMenuBtn.IsFocused);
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
