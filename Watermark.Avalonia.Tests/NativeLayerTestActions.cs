using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Xunit;

namespace Watermark.Avalonia.Tests;

internal static class NativeLayerTestActions
{
    public static void AddLine(Control window) => AddLayer(window, "分割线");

    public static void AddLayer(Control window, string name)
    {
        TopLevel.GetTopLevel(window)?.UpdateLayout();
        var add = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "添加图层");
        add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var menu = Assert.IsType<ContextMenu>(add.ContextMenu);
        var layer = Assert.Single(menu.Items.OfType<MenuItem>(), item => item.Header as string == name);
        layer.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close();
    }
}
