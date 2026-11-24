using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Xunit;

namespace Watermark.Avalonia.Tests;

internal static class NativeLayerTestActions
{
    public static void AddLine(Control window)
    {
        TopLevel.GetTopLevel(window)?.UpdateLayout();
        var add = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "添加图层");
        add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var menu = Assert.IsType<ContextMenu>(add.ContextMenu);
        var line = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Header as string == "分割线");
        line.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); menu.Close();
    }
}
