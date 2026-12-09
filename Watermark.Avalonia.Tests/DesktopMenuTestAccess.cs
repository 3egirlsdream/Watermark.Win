using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

internal static class DesktopMenuTestAccess
{
    public static MenuItem GalleryPhotoCommand(Button photo, string label)
    {
        photo.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
        return Assert.Single(photo.ContextMenu!.Items.OfType<MenuItem>(), item => Equals(item.Header, label));
    }

    public static void SetWatermark(PhotoWorkspaceWindow window, string photoName, string templateName)
    {
        window.UpdateLayout();
        var strip = Assert.Single(window.GetVisualDescendants().OfType<DesktopMediaStrip>(), control => control.IsEffectivelyVisible);
        var photo = Assert.Single(strip.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == photoName);
        photo.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
        var menu = Assert.Single(photo.ContextMenu!.Items.OfType<MenuItem>(),
            item => AutomationProperties.GetAutomationId(item) == "desktop-media-set-watermark");
        Assert.True(menu.IsEnabled);
        var option = Assert.Single(menu.Items.OfType<MenuItem>(), item => Equals(item.Header, templateName));
        option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        strip.CloseMenus();
    }

    public static void Invoke(PhotoWorkspaceWindow window, string menuId, string label)
    {
        var trigger = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
            button => AutomationProperties.GetAutomationId(button) == menuId);
        var command = Assert.Single(trigger.ContextMenu!.Items.OfType<MenuItem>(),
            item => item.Header as string == label);
        Assert.True(command.IsEnabled);
        command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
}
