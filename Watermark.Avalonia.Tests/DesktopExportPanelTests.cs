using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class DesktopExportPanelTests
{
    [AvaloniaFact]
    public async Task Workbench_OffersTheOriginalExportChoicesAndSummary()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-desktop-export", Guid.NewGuid().ToString("N"));
        var window = new PhotoWorkspaceWindow(workingRoot: root); window.Show();
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (typeof(PhotoWorkspaceWindow).GetField("initialized", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window) is not true && DateTime.UtcNow < deadline) await Task.Delay(10);
            window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "导出")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout(); await Task.Delay(20); window.UpdateLayout();
            var visible = window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).ToArray();
            foreach (var label in new[] { "JPEG", "PNG 16", "TIFF 16", "原尺寸", "1920", "3840", "自定义", "默认目录", "选择位置" })
                Assert.Contains(visible, button => AutomationProperties.GetName(button) == label);
            var run = Assert.Single(visible, button => AutomationProperties.GetName(button) == "导出选中图片");
            Assert.Contains(run.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "导出 0 张照片");
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == "本次输出");
        }
        finally
        {
            window.Close(); var deadline = DateTime.UtcNow.AddSeconds(15);
            while (window.IsVisible && DateTime.UtcNow < deadline) await Task.Delay(10);
            Assert.False(window.IsVisible); if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
