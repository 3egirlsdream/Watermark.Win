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
    [AvaloniaTheory]
    [InlineData("login", NativeAccountMode.Login, 1280, 850)]
    [InlineData("register", NativeAccountMode.Register, 1280, 850)]
    [InlineData("recover", NativeAccountMode.Recover, 1280, 850)]
    [InlineData("change-password", NativeAccountMode.ChangePassword, 1280, 850)]
    [InlineData("delete", NativeAccountMode.Delete, 1280, 850)]
    [InlineData("register-short", NativeAccountMode.Register, 900, 480)]
    public async Task DesktopAccount_MatchesTheOriginalWindowsWebView2Form(string scenario, NativeAccountMode mode, int width, int height)
    {
        var underlying = new Border();
        var root = new Grid { Children = { underlying } };
        var window = new Window { Width = width, Height = height, Content = root };
        using var form = new DesktopAccountForm(new Accounts(), (_, _) => Task.FromResult(false), _ => Task.CompletedTask, mode);
        await using var modal = new DesktopAccountDialog(window, underlying, form);
        root.Children.Add(modal);
        window.Show();
        try
        {
            window.UpdateLayout();
            var footer = Find("account-footer");
            var links = footer.GetVisualDescendants().OfType<Button>().ToArray();
            var fields = form.GetVisualDescendants().OfType<TextBox>().ToArray();
            var check = form.GetVisualDescendants().OfType<CheckBox>().SingleOrDefault();
            var boxes = new Dictionary<string, Control>
            {
                ["dialog"] = Find("desktop-account-dialog-frame"),
                ["card"] = form,
                ["header"] = Find("account-header"),
                ["title"] = Find("account-title"),
                ["description"] = Find("account-description"),
                ["symbol"] = Find("account-symbol"),
                ["symbolIcon"] = Icon(Find("account-symbol")),
                ["close"] = Find("account-close"),
                ["closeIcon"] = Icon(Find("account-close")),
                ["form"] = Find("account-form"),
                ["footer"] = footer,
                ["footerLeft"] = links[0],
                ["submit"] = Find("account-submit")
            };
            if (mode == NativeAccountMode.Login) boxes["footerRight"] = links[1];
            else boxes["backIcon"] = Icon(links[0]);
            if (mode is NativeAccountMode.Register or NativeAccountMode.Recover or NativeAccountMode.Delete)
                boxes["codeButton"] = Find("account-send-code");
            if (check is not null)
            {
                boxes["agreement"] = check;
                boxes["checkbox"] = check.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "mark");
            }
            if (mode == NativeAccountMode.Delete) boxes["danger"] = Find("account-danger-note");
            for (var index = 0; index < fields.Length; index++)
            {
                boxes[$"label{index}"] = Find($"account-label-{index}");
                boxes[$"input{index}"] = fields[index];
            }
            var measured = boxes.ToDictionary(pair => pair.Key, pair => Measure(pair.Value));
            using var stream = typeof(NativeAccountMarketTests).Assembly.GetManifestResourceStream(
                "Watermark.Avalonia.Tests.Fixtures.DesktopAccountBrowserBaseline.json");
            using var baseline = JsonDocument.Parse(stream!);
            var layout = baseline.RootElement.GetProperty("samples").GetProperty(scenario);
            foreach (var (name, rectangle) in measured)
            {
                var expected = layout.GetProperty(name);
                for (var axis = 0; axis < rectangle.Length; axis++)
                {
                    var difference = Math.Abs(rectangle[axis] - expected[axis].GetDouble());
                    Assert.True(difference <= .025, $"{scenario}/{name}[{axis}] differs by {difference:F3} DIP.");
                }
            }
            foreach (var field in fields)
            {
                var text = field.GetVisualDescendants().OfType<TextPresenter>().Single();
                var center = text.TranslatePoint(new Point(0, text.Bounds.Height / 2), field)!.Value;
                Assert.InRange(Math.Abs(center.Y - field.Bounds.Height / 2), 0, .5);
            }
            if (scenario == "login")
            {
                Assert.True(fields[0].Focus());
                window.UpdateLayout();
                var border = fields[0].GetVisualDescendants().OfType<Border>().Single(item => item.Name == "PART_BorderElement");
                Assert.Equal(Color.Parse("#5592DF"), Assert.IsAssignableFrom<ISolidColorBrush>(border.BorderBrush).Color);
                Assert.Equal(3, border.BoxShadow[0].Spread);
                Assert.Equal(measured["input0"], Measure(fields[0]));
            }
            if (scenario == "register-short")
            {
                var submit = boxes["submit"];
                var frame = Assert.IsType<Border>(boxes["dialog"]);
                var scroll = Assert.IsType<ScrollViewer>(frame.Child);
                Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
                submit.BringIntoView();
                window.UpdateLayout();
                Assert.True(scroll.Offset.Y > 0);
                var top = submit.TranslatePoint(default, frame)!.Value.Y;
                Assert.InRange(top + submit.Bounds.Height, 0, scroll.Viewport.Height + .025);
                var point = submit.TranslatePoint(new Point(submit.Bounds.Width / 2, submit.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Assert.True(Find("account-validation").IsEffectivelyVisible);
            }
        }
        finally { window.Close(); }

        Control Find(string id) => modal.GetVisualDescendants().OfType<Control>()
            .Single(control => AutomationProperties.GetAutomationId(control) == id);
        static PhosphorIcon Icon(Control root) => root.GetVisualDescendants().OfType<PhosphorIcon>().Single();
        double[] Measure(Control control)
        {
            var point = control.TranslatePoint(default, root)!.Value;
            return [point.X, point.Y, control.Bounds.Width, control.Bounds.Height];
        }
    }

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
    [InlineData(NativeAccountMode.Login)]
    [InlineData(NativeAccountMode.Recover)]
    public async Task DesktopAccount_PendingButtonsMatchOriginalColorsAndKeepTheirCaptionsCentered(NativeAccountMode mode)
    {
        var response = new TaskCompletionSource<WMAccountResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var accounts = new Accounts { Pending = response };
        var background = new Border();
        var root = new Grid { Children = { background } };
        var window = new Window { Width = 982, Height = 625, Content = root };
        using var form = new DesktopAccountForm(accounts, (_, _) => Task.FromResult(false), _ => Task.CompletedTask, mode);
        await using var modal = new DesktopAccountDialog(window, background, form);
        root.Children.Add(modal);
        window.Show();
        try
        {
            window.UpdateLayout();
            var email = Field(form, "邮箱");
            email.Text = "fixture@example.test";
            Field(form, "密码").Text = "fixture";
            Assert.True(email.Focus());
            var signingIn = mode == NativeAccountMode.Login;
            var submit = FindButton(form, signingIn ? "登录" : "重置密码");
            var sendCode = signingIn ? null : FindButton(form, "发送验证码");
            Click(form, signingIn ? "登录" : "发送验证码");
            await WaitAsync(() => form.IsBusy);
            window.UpdateLayout();

            using var stream = typeof(NativeAccountMarketTests).Assembly.GetManifestResourceStream(
                "Watermark.Avalonia.Tests.Fixtures.DesktopAccountBrowserBaseline.json");
            using var baseline = JsonDocument.Parse(stream!);
            var interaction = baseline.RootElement.GetProperty("interaction");
            Assert.False(email.IsEffectivelyEnabled);
            AssertButton(submit, interaction.GetProperty("submit"), "正在处理…");
            Assert.True(RenderOptions.GetRequiresFullOpacityHandling(submit));
            if (sendCode is not null) AssertButton(sendCode, interaction.GetProperty("sendCode"), "发送验证码");

            response.SetResult(new WMAccountResult(!signingIn));
            await WaitAsync(() => !form.IsBusy);
            window.UpdateLayout();
            Assert.True(email.IsEffectivelyEnabled);
            Assert.True(submit.IsEffectivelyEnabled);
            Assert.Equal(1, submit.Opacity);
            Assert.Equal(signingIn ? 1 : 0, accounts.Calls);
            Assert.Equal(signingIn ? 0 : 1, accounts.CodeCalls);
            if (sendCode is not null) AssertButton(sendCode, interaction.GetProperty("sendCode"), "60s");
        }
        finally { response.TrySetResult(new(false)); window.Close(); }

        static void AssertButton(Button button, JsonElement expected, string expectedCaption)
        {
            Assert.False(button.IsEffectivelyEnabled);
            Assert.Equal(expected.GetProperty("opacity").GetDouble(), button.Opacity);
            var content = Assert.Single(button.GetVisualDescendants().OfType<ContentPresenter>());
            Assert.Equal(Color.Parse(expected.GetProperty("background").GetString()!),
                Assert.IsAssignableFrom<ISolidColorBrush>(content.Background).Color);
            var caption = Assert.Single(content.GetVisualDescendants().OfType<TextBlock>());
            Assert.Equal(expectedCaption, caption.Text);
            Assert.Equal(expected.GetProperty("fontSize").GetDouble(), caption.FontSize);
            Assert.Equal(expected.GetProperty("lineHeight").GetDouble(), caption.LineHeight);
            var center = caption.TranslatePoint(new Point(caption.Bounds.Width / 2, caption.Bounds.Height / 2), button)!.Value;
            Assert.Equal(button.Bounds.Width / 2, center.X, 4);
            Assert.Equal(button.Bounds.Height / 2 + expected.GetProperty("captionCenterOffsetY").GetDouble(), center.Y, 4);
        }
    }

    [AvaloniaTheory]
    [InlineData(625)]
    [InlineData(646)]
    [InlineData(649)]
    public async Task DesktopAccount_KeepsTheCompleteRegisterCardStationaryWhenItFitsTheClient(int height)
    {
        var background = new Border();
        var root = new Grid { Children = { background } };
        var window = new Window { Width = 982, Height = height, Content = root };
        window.Show();
        using var form = new DesktopAccountForm(new Accounts(), (_, _) => Task.FromResult(false), _ => Task.CompletedTask);
        await using var modal = new DesktopAccountDialog(window, background, form);
        root.Children.Add(modal);
        try
        {
            var field = form.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "注册账号");
            Click(field);
            Assert.Equal(NativeAccountMode.Register, form.Mode);
            var footer = form.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "返回登录");
            var scroll = Assert.Single(modal.GetVisualDescendants().OfType<ScrollViewer>(), viewer => ReferenceEquals(viewer.Content, form));
            using var stream = typeof(NativeAccountMarketTests).Assembly.GetManifestResourceStream(
                "Watermark.Avalonia.Tests.Fixtures.DesktopAccountBrowserBaseline.json");
            using var baseline = JsonDocument.Parse(stream!);
            var sample = baseline.RootElement.GetProperty("registerViewport").GetProperty(height.ToString());
            AssertBounds(form, sample.GetProperty("card"));
            AssertBounds(footer, sample.GetProperty("footerButton"));

            window.MouseWheel(new Point(512, height / 2), new Vector(0, -8));
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.Shift);
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.Shift);
            Arrange();
            Assert.True(footer.IsFocused);
            Assert.Equal(0, scroll.Offset.Y);
            AssertBounds(form, sample.GetProperty("card"));
            AssertBounds(footer, sample.GetProperty("footerButton"));

            Click(footer);
            Assert.Equal(NativeAccountMode.Login, form.Mode);
        }
        finally { window.Close(); }

        void Arrange()
        {
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }

        void Click(Button button)
        {
            Arrange();
            var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), root)!.Value;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Arrange();
        }

        void AssertBounds(Control control, JsonElement bounds)
        {
            var origin = control.TranslatePoint(default, root)!.Value;
            double[] actual = [origin.X, origin.Y, control.Bounds.Width, control.Bounds.Height];
            for (var axis = 0; axis < actual.Length; axis++)
                Assert.InRange(Math.Abs(actual[axis] - bounds[axis].GetDouble()), 0, .025);
        }
    }

    [AvaloniaTheory]
    [InlineData("返回登录", true)]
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
            if (scrollsWhenShort) Assert.True(outline?.IsEffectivelyVisible);
            var visual = (Control?)outline ?? focused;
            var initialPosition = visual.TranslatePoint(default, root);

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
                Assert.Equal(scrollsWhenShort && height < 625, scroll.Offset.Y > 0);
            }

            Assert.Equal(initialPosition, visual.TranslatePoint(default, root));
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
    [InlineData("login", NativeAccountMode.Login, 625)]
    [InlineData("recover", NativeAccountMode.Recover, 625)]
    [InlineData("register", NativeAccountMode.Register, 625)]
    [InlineData("register", NativeAccountMode.Register, 480)]
    [InlineData("delete", NativeAccountMode.Delete, 625)]
    public async Task DesktopAccount_TabStartsAtCloseAndPreservesButtonAndIconGeometry(string scenario, NativeAccountMode mode, int height)
    {
        var trigger = new Button { Content = "账号入口" };
        var root = new Grid { Children = { trigger } };
        var window = new Window { Width = 982, Height = height, Content = root };
        window.Show();
        Assert.True(trigger.Focus());
        using var form = new DesktopAccountForm(new Accounts(), (_, _) => Task.FromResult(false), _ => Task.CompletedTask, mode);
        await using var modal = new DesktopAccountDialog(window, trigger, form);
        root.Children.Add(modal);
        try
        {
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            using var stream = typeof(NativeAccountMarketTests).Assembly.GetManifestResourceStream(
                "Watermark.Avalonia.Tests.Fixtures.DesktopAccountBrowserBaseline.json");
            using var baseline = JsonDocument.Parse(stream!);
            var expected = baseline.RootElement.GetProperty("keyboard").GetProperty(scenario).EnumerateArray()
                .Select(name => name.GetString()!).ToArray();
            var buttons = form.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("account-command")).ToDictionary(
                button => AutomationProperties.GetName(button)!,
                button => button.GetVisualDescendants().OfType<Control>()
                    .Where(control => control is PhosphorIcon or TextBlock).Append(button).Select(Measure).ToArray());

            var scroll = Assert.IsType<ScrollViewer>(modal.GetVisualDescendants().OfType<Border>()
                .Single(control => AutomationProperties.GetAutomationId(control) == "desktop-account-dialog-frame").Child);
            var scrolled = false;
            foreach (var name in expected.Append(expected[0]))
            {
                Press(PhysicalKey.Tab);
                var focused = Assert.IsAssignableFrom<Control>(window.FocusManager?.GetFocusedElement());
                Assert.Equal(name, AutomationProperties.GetName(focused));
                Assert.Contains(":focus-visible", focused.Classes);
                window.UpdateLayout();
                scrolled |= scroll.Offset.Y > 0;
                if (focused is CheckBox check)
                {
                    var outline = Assert.Single(check.GetVisualDescendants().OfType<DesktopAccountFocusOutline>(),
                        control => control.Name == "AccountCheckFocusOutline");
                    Assert.True(outline.IsEffectivelyVisible);
                    var mark = Assert.Single(check.GetVisualDescendants().OfType<Border>(), control => control.Name == "mark");
                    Assert.Equal(Measure(mark).Inflate(4), Measure(outline));
                }
                else if (focused is Button button)
                {
                    var presenter = Assert.Single(button.GetVisualDescendants().OfType<ContentPresenter>());
                    Assert.Equal(default, presenter.BorderThickness);
                    Assert.Equal(buttons[name], button.GetVisualDescendants().OfType<Control>()
                        .Where(control => control is PhosphorIcon or TextBlock).Append(button).Select(Measure).ToArray());
                    var outline = Assert.Single(button.GetVisualDescendants().OfType<Control>(), control => control.Name == "AccountFocusOutline");
                    Assert.True(outline.IsEffectivelyVisible);
                    Assert.Equal(Measure(button).Inflate(2), Measure(outline));
                    Assert.False(outline.IsHitTestVisible);
                    Assert.Null(button.FocusAdorner);
                }
            }
            if (height == 480) Assert.True(scrolled);

            Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.Equal(expected[^1], AutomationProperties.GetName(Assert.IsAssignableFrom<Control>(window.FocusManager?.GetFocusedElement())));
            Press(PhysicalKey.Escape);
            Assert.False(await modal.Result.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(trigger.IsFocused);
        }
        finally { window.Close(); }

        Rect Measure(Control item) => new(item.TranslatePoint(default, form)!.Value, item.Bounds.Size);

        void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, modifiers);
            window.KeyReleaseQwerty(key, modifiers);
        }
    }
}
