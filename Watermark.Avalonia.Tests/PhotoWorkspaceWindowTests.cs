using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class PhotoWorkspaceWindowTests
{
    [AvaloniaFact]
    public async Task NativeWorkbench_ExposesImportExportAndScope_AndClosesDuringStartup()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-native-window", Guid.NewGuid().ToString("N"));
        var window = new PhotoWorkspaceWindow(() => new WMCanvas(), root);
        try
        {
            window.Show();
            var buttons = window.GetVisualDescendants().OfType<Button>().ToArray();
            Assert.Contains(buttons, button => AutomationProperties.GetName(button) == "导入图片");
            var export = Assert.Single(buttons, button => AutomationProperties.GetName(button) == "导出");
            export.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); window.UpdateLayout();
            buttons = window.GetVisualDescendants().OfType<Button>().ToArray();
            Assert.Contains(buttons, button => AutomationProperties.GetName(button) == "导出选中图片");
            Assert.Contains(window.GetVisualDescendants().OfType<ComboBox>(), control => AutomationProperties.GetName(control) == "应用范围");
            Assert.All(buttons, button => Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment));
            window.Close();
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (window.IsVisible && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.False(window.IsVisible);
        }
        finally
        {
            window.Close();
            if (!window.IsVisible && Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
