using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Xunit;

namespace Watermark.Avalonia.Tests;

internal static class DesktopMenuTestAccess
{
    public static MenuItem GalleryPhotoCommand(Button photo, string label)
    {
        photo.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
        return Assert.Single(photo.ContextMenu!.Items.OfType<MenuItem>(), item => Equals(item.Header, label));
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
