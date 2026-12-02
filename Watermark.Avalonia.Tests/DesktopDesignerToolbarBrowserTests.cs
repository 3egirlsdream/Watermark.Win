using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerToolbarBrowserTests
{
    [AvaloniaFact]
    public async Task SavingSpinner_AnimatesOnlyWhileSavingAndAttached()
    {
        var toolbar = new DesignerToolbar(); toolbar.Present("正在保存的模板", true, true, false, 1, saving: true);
        var spinner = (Grid)NativeDesignerTestAccess.Field(toolbar, "saveSpinner");
        Assert.DoesNotContain("spinning", spinner.Classes);
        var window = new Window { Width = 1100, Height = 100, Content = toolbar }; window.Show(); Pump(window);
        try
        {
            Assert.Contains("spinning", spinner.Classes); var rotation = Assert.IsType<RotateTransform>(spinner.RenderTransform);
            var start = rotation.Angle; await Task.Delay(100); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Pump(window);
            Assert.NotEqual(start, rotation.Angle);
            window.Content = null; Assert.DoesNotContain("spinning", spinner.Classes);
            window.Content = toolbar; Pump(window); Assert.Contains("spinning", spinner.Classes);
            toolbar.Present("保存完毕", false, true, false, 1, saving: false); Pump(window);
            Assert.DoesNotContain("spinning", spinner.Classes); Assert.False(spinner.IsVisible);
            Assert.True(Command(toolbar, "保存").IsEnabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.F10, RawInputModifiers.Shift)]
    [InlineData(PhysicalKey.ContextMenu, RawInputModifiers.None)]
    public void ToolbarContextCommands_RemainReachableByPointerAndKeyboard(PhysicalKey key, RawInputModifiers modifiers)
    {
        var toolbar = new DesignerToolbar(); var calls = 0; var command = new MenuItem { Header = "打开模板" }; command.Click += (_, _) => calls++;
        toolbar.MoreMenu.Items.Add(command);
        var window = new Window { Width = 1100, Height = 100, Content = new StackPanel { Children = { toolbar } } }; window.Show(); Pump(window);
        try
        {
            window.MouseDown(new Point(300, 24), MouseButton.Right); window.MouseUp(new Point(300, 24), MouseButton.Right); Pump(window);
            Assert.True(toolbar.MoreMenu.IsOpen); command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); toolbar.MoreMenu.Close(); Assert.Equal(1, calls);
            Command(toolbar, "返回上一页").Focus();
            window.KeyPressQwerty(key, modifiers); Pump(window);
            Assert.False(toolbar.MoreMenu.IsOpen); // A native popup would consume and dismiss on this key's release.
            window.KeyReleaseQwerty(key, modifiers); Pump(window);
            Assert.True(toolbar.MoreMenu.IsOpen);
            Assert.InRange(toolbar.MoreMenu.PointToScreen(default).X - Command(toolbar, "返回上一页").PointToScreen(default).X, -1, 1);
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Assert.Equal(2, calls);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None); Pump(window);
            Assert.False(toolbar.MoreMenu.IsOpen);
        }
        finally { toolbar.MoreMenu.Close(); window.Close(); }
    }

    [AvaloniaFact]
    public void MoreTemplateOperations_ReopensBelowTheButtonAfterEscape()
    {
        var toolbar = new DesignerToolbar();
        toolbar.MoreMenu.Items.Add(new MenuItem { Header = "打开模板" });
        var window = new Window { Width = 1100, Height = 160, Content = new StackPanel { Children = { toolbar } } };
        window.Show();
        Pump(window);
        try
        {
            var button = Command(toolbar, "更多模板操作");
            var position = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            var menuAnchor = button.PointToScreen(new Point(0, button.Bounds.Height));

            for (var attempt = 0; attempt < 2; attempt++)
            {
                window.MouseDown(position, MouseButton.Left);
                window.MouseUp(position, MouseButton.Left);
                Pump(window);

                Assert.True(toolbar.MoreMenu.IsOpen);
                var menuOrigin = toolbar.MoreMenu.PointToScreen(default);
                Assert.InRange(menuOrigin.X - menuAnchor.X, -1, 1);
                Assert.InRange(menuOrigin.Y - menuAnchor.Y, -1, 1);

                window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                Pump(window);
                Assert.False(toolbar.MoreMenu.IsOpen);
            }
        }
        finally { toolbar.MoreMenu.Close(); window.Close(); }
    }

    private static Button Command(Control root, string name) => root.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
    private static void Pump(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
}
