using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopConfirmationTests
{
    [AvaloniaTheory]
    [InlineData(390, true)]
    [InlineData(900, false)]
    public async Task Confirmation_TrapsKeyboardFocusAndRestoresTheTrigger(int width, bool warning)
    {
        const string heading = "确认操作";
        const string copy = "是否继续执行当前操作？";
        var trigger = new Button { Content = "打开确认" };
        var background = new Grid { Children = { trigger } };
        var overlay = new Grid { Children = { background } };
        var window = new Window { Width = width, Height = 600, Content = overlay };
        window.Show();
        Assert.True(trigger.Focus());
        await using var dialog = new DesktopConfirmDialog(window, background, heading, copy, warning);
        overlay.Children.Add(dialog);
        try
        {
            Pump();
            var frame = Find("frame");
            Assert.Equal(heading, AutomationProperties.GetName(frame));
            Assert.Equal(copy, Assert.IsAssignableFrom<TextBlock>(Find("message")).Text);
            var cancel = Assert.IsType<Button>(Find("cancel"));
            var accept = Assert.IsType<Button>(Find("accept"));
            Assert.True(cancel.IsCancel);
            Assert.True(accept.IsDefault);
            Assert.False(background.IsHitTestVisible);
            Assert.Same(frame, window.FocusManager!.GetFocusedElement());
            window.MouseDown(new Point(10, 20), MouseButton.Left);
            window.MouseUp(new Point(10, 20), MouseButton.Left);
            Press(PhysicalKey.Escape);
            Assert.True(dialog.IsOpen);
            Press(PhysicalKey.Tab);
            Assert.Same(cancel, window.FocusManager.GetFocusedElement());
            Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.Same(accept, window.FocusManager.GetFocusedElement());
            Press(PhysicalKey.Enter);
            Assert.True(await dialog.Result.WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.True(trigger.IsFocused);
            Assert.True(background.IsHitTestVisible);
            Assert.Empty(window.OwnedWindows);
        }
        finally { window.Close(); }

        Control Find(string name) => dialog.GetVisualDescendants().OfType<Control>()
            .Single(control => AutomationProperties.GetAutomationId(control) == "desktop-confirm-" + name);
        void Pump() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
        void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, modifiers);
            window.KeyReleaseQwerty(key, modifiers);
            Pump();
        }
    }
}
