using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativeAccountMarketTests
{
    [AvaloniaFact]
    public async Task DesktopAccount_BlocksDismissalWhileSubmittingAndRestoresTheOriginalFocus()
    {
        var result = new TaskCompletionSource<WMAccountResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var accounts = new Accounts { Pending = result };
        var trigger = new Button { Content = "账号入口", HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var root = new Grid { Children = { trigger } };
        var window = new Window { Width = 900, Height = 640, Content = root };
        window.Show();
        Assert.True(trigger.Focus());
        using var form = new DesktopAccountForm(accounts, (_, _) => Task.FromResult(false), _ => Task.CompletedTask);
        await using var modal = new DesktopAccountDialog(window, trigger, form);
        root.Children.Add(modal);
        try
        {
            window.UpdateLayout();
            var email = Field(form, "邮箱");
            var password = Field(form, "密码");
            email.Text = "fixture@example.test";
            password.Text = "synthetic";
            Assert.True(password.Focus());
            Press(PhysicalKey.Enter);
            Assert.True(form.IsBusy);
            Assert.Equal(1, accounts.Calls);
            Press(PhysicalKey.Escape);
            window.MouseDown(new Point(5, 5), MouseButton.Left);
            window.MouseUp(new Point(5, 5), MouseButton.Left);
            modal.RequestClose();
            Assert.True(modal.IsOpen);
            Assert.False(trigger.IsHitTestVisible);
            result.SetResult(new(true, "登录成功。"));
            Assert.True(await modal.Result.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.True(trigger.IsFocused);
            Assert.True(trigger.IsHitTestVisible);
            Assert.Empty(password.Text!);
            Assert.Equal(1, accounts.Calls);
        }
        finally { result.TrySetResult(new(false)); window.Close(); }

        void Press(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
        }
    }

    [AvaloniaTheory]
    [InlineData("已有账号？去登录", true)]
    [InlineData("邮箱", false)]
    public async Task DesktopAccount_ResizingKeepsTheFocusedControlInView(string label, bool scrollsWhenShort)
    {
        var background = new Border();
        var root = new Grid { Children = { background } };
        var window = new Window { Width = 982, Height = 625, Content = root };
        window.Show();
        using var form = new DesktopAccountForm(new Accounts(), (_, _) => Task.FromResult(false), _ => Task.CompletedTask, NativeAccountMode.Register);
        await using var modal = new DesktopAccountDialog(window, background, form);
        root.Children.Add(modal);
        try
        {
            Arrange();
            var focused = form.GetVisualDescendants().OfType<Control>().Single(control => AutomationProperties.GetName(control) == label);
            Assert.True(focused.Focus(NavigationMethod.Tab));
            Arrange();
            var scroll = Assert.Single(modal.GetVisualDescendants().OfType<ScrollViewer>(), viewer => ReferenceEquals(viewer.Content, form));
            var outline = focused.GetVisualDescendants().OfType<DesktopAccountFocusOutline>().SingleOrDefault();
            var visual = (Control?)outline ?? focused;

            foreach (var height in new[] { 600, 480, 625 })
            {
                window.Height = height;
                Arrange();
                Assert.Equal(height, window.ClientSize.Height);
                Assert.True(focused.IsFocused);
                Assert.Contains(":focus-visible", focused.Classes);
                var position = visual.TranslatePoint(default, scroll)!.Value;
                Assert.InRange(position.Y, 0, scroll.Viewport.Height);
                Assert.InRange(position.Y + visual.Bounds.Height, 0, scroll.Viewport.Height);
                if (scrollsWhenShort && height == 480) Assert.True(scroll.Offset.Y > 0);
            }

        }
        finally { window.Close(); }

        void Arrange()
        {
            window.UpdateLayout();
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    [AvaloniaTheory]
    [InlineData(NativeAccountMode.Login)]
    [InlineData(NativeAccountMode.Register)]
    [InlineData(NativeAccountMode.Recover)]
    [InlineData(NativeAccountMode.Delete)]
    public async Task DesktopAccount_TabReachesEmailAndEscapeRestoresFocus(NativeAccountMode mode)
    {
        var trigger = new Button { Content = "账号入口" };
        var root = new Grid { Children = { trigger } };
        var window = new Window { Width = 820, Height = 480, Content = root };
        window.Show();
        Assert.True(trigger.Focus());
        using var form = new DesktopAccountForm(new Accounts(), (_, _) => Task.FromResult(false), _ => Task.CompletedTask, mode);
        await using var dialog = new DesktopAccountDialog(window, trigger, form);
        root.Children.Add(dialog);
        try
        {
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Assert.True(Field(form, "邮箱").IsFocused);
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.True(form.IsKeyboardFocusWithin);
            Assert.False(Field(form, "邮箱").IsFocused);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.False(await dialog.Result.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(trigger.IsFocused);
        }
        finally { window.Close(); }
    }
}
