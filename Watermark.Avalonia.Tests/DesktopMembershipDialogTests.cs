using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativePreferencesTests
{
    [AvaloniaTheory]
    [InlineData(625)]
    [InlineData(480)]
    public async Task Membership_TabFollowsTheFormAndScrollsToTheAgreement(int height)
    {
        var trigger = new Button { Content = "会员入口" };
        var surface = new Grid { Children = { trigger } };
        var window = new Window { Width = 982, Height = height, Content = surface };
        window.Show();
        Assert.True(trigger.Focus());
        var membership = new Membership
        {
            Plans = [new("year", "年度会员", 28, "长期使用"), new("quarter", "季度会员", 18, "阶段使用"), new("month", "月度会员", 8, "短期使用")]
        };
        var external = new External();
        using var form = new DesktopMembershipForm(membership, new Accounts(), external, new Clock());
        await using var dialog = new DesktopMembershipDialog(window, trigger, form);
        surface.Children.Add(dialog);
        try
        {
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var scroll = Assert.Single(dialog.GetVisualDescendants().OfType<ScrollViewer>(), viewer => ReferenceEquals(viewer.Content, form));
            Assert.False(Find("membership-reopen").IsEnabled);
            Assert.False(Find("membership-refresh").IsEnabled);
            string[] order = ["membership-close", "membership-plan-0", "membership-plan-1", "membership-plan-2", "membership-primary", "membership-agreement-link"];
            foreach (var id in order)
            {
                var button = Find(id);
                var presenter = Assert.Single(button.GetVisualDescendants().OfType<ContentPresenter>());
                var padding = presenter.BorderThickness;
                var icon = button.GetVisualDescendants().OfType<PhosphorIcon>().SingleOrDefault();
                var iconPosition = icon?.TranslatePoint(default, button);
                Press(PhysicalKey.Tab);
                Assert.True(button.IsFocused, $"Expected focus on {id}.");
                Assert.Contains(":focus-visible", button.Classes);
                Assert.Equal(padding, presenter.BorderThickness);
                Assert.Equal(iconPosition, icon?.TranslatePoint(default, button));
                if (id == "membership-close")
                    Assert.Equal(Color.Parse("#1F172033"), Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color);
                if (id == "membership-primary")
                    Assert.Equal(Color.Parse("#5A34FF"), Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color);
                if (id == "membership-plan-1") Press(PhysicalKey.Space);
            }

            Assert.Contains("active", Find("membership-plan-1").Classes);
            Assert.Empty(membership.Purchased);
            Assert.True(scroll.Offset.Y > 0);
            var link = Find("membership-agreement-link");
            var linkBottom = link.TranslatePoint(default, scroll)!.Value.Y + link.Bounds.Height;
            Assert.InRange(linkBottom, 0, scroll.Viewport.Height - 4);
            Press(PhysicalKey.Enter);
            Assert.Single(external.Opened);

            Press(PhysicalKey.Tab);
            Assert.True(Find(order[0]).IsFocused);
            Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.True(link.IsFocused);

            membership.Purchase = _ => Task.FromResult(new WMMembershipResult(WMMembershipPaymentState.Failed,
                "浏览器打开失败", "KEYBOARD-ORDER", "https://pay.example.test/order"));
            Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.True(Find("membership-primary").IsFocused);
            Press(PhysicalKey.Enter);
            await WaitAsync(() => Find("membership-reopen").IsEnabled);
            Assert.True(Find("membership-refresh").IsEnabled);
            Assert.Equal("quarter", Assert.Single(membership.Purchased));
            Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.True(Find("membership-refresh").IsFocused);
            Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.True(Find("membership-reopen").IsFocused);

            Press(PhysicalKey.Escape);
            Assert.False(await dialog.Result.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(trigger.IsFocused);
        }
        finally { window.Close(); }

        Control Find(string id) => form.GetVisualDescendants().OfType<Control>()
            .Single(control => AutomationProperties.GetAutomationId(control) == id);
        void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, modifiers);
            window.KeyReleaseQwerty(key, modifiers);
            window.UpdateLayout();
        }
    }

    [AvaloniaTheory]
    [InlineData("idle", 1280, 850)]
    [InlineData("selected", 1280, 850)]
    [InlineData("creating", 1280, 850)]
    [InlineData("pending", 1280, 850)]
    [InlineData("narrow", 760, 900)]
    [InlineData("short", 900, 480)]
    public async Task Membership_MatchesOriginalWindowsWebView2Geometry(string scenario, int width, int height)
    {
        var result = new TaskCompletionSource<WMMembershipResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var membership = new Membership
        {
            Plans =
            [
                new("year", "年度会员", 28, "适合长期批量处理", true),
                new("quarter", "季度会员", 18, "适合阶段性创作"),
                new("month", "月度会员", 8, "轻量体验高级能力")
            ],
            Purchase = _ => result.Task
        };
        var background = new Border();
        var surface = new Grid { Children = { background } };
        var window = new Window { Width = width, Height = height, Content = surface };
        using var form = new DesktopMembershipForm(membership, new Accounts(), new External(), new Clock());
        await using var dialog = new DesktopMembershipDialog(window, background, form);
        surface.Children.Add(dialog);
        window.Show();
        try
        {
            if (scenario == "selected") Click(form, "会员套餐 季度会员");
            if (scenario is "creating" or "pending") Click(form, "前往支付宝付款");
            if (scenario == "pending")
            {
                result.SetResult(new(WMMembershipPaymentState.Pending, "支付页面已打开。", "ORDER-FIXTURE", "https://pay.example.test/order"));
                await WaitAsync(() => Button(form, "重新打开支付页").IsEnabled);
            }
            window.UpdateLayout();
            var controls = new Dictionary<string, Control>
            {
                ["dialog"] = Find("desktop-membership-dialog-frame"),
                ["card"] = form,
                ["header"] = Find("membership-header"),
                ["eyebrow"] = Find("membership-eyebrow"),
                ["title"] = Find("membership-title"),
                ["description"] = Find("membership-description"),
                ["close"] = Find("membership-close"),
                ["closeIcon"] = Icon(Find("membership-close")),
                ["plans"] = Find("membership-plans"),
                ["badge"] = Find("membership-badge"),
                ["planName"] = Find("membership-plan-name", Find("membership-plan-0")),
                ["planPrice"] = Find("membership-plan-price", Find("membership-plan-0")),
                ["planDescription"] = Find("membership-plan-description", Find("membership-plan-0")),
                ["plan0"] = Find("membership-plan-0"),
                ["plan1"] = Find("membership-plan-1"),
                ["plan2"] = Find("membership-plan-2"),
                ["payment"] = Find("membership-payment"),
                ["checkout"] = Find("membership-checkout"),
                ["checkoutHint"] = Find("membership-checkout-hint"),
                ["status"] = Find("membership-status"),
                ["statusDot"] = Find("membership-status-dot"),
                ["statusMessage"] = Find("membership-message"),
                ["actions"] = Find("membership-actions"),
                ["reopen"] = Find("membership-reopen"),
                ["reopenIcon"] = Icon(Find("membership-reopen")),
                ["refresh"] = Find("membership-refresh"),
                ["refreshIcon"] = Icon(Find("membership-refresh")),
                ["primary"] = Find("membership-primary"),
                ["primaryIcon"] = Icon(Find("membership-primary")),
                ["agreement"] = Find("membership-agreement"),
                ["agreementLink"] = Find("membership-agreement-link")
            };
            if (scenario != "creating")
            {
                controls["checkoutIcon"] = Find(scenario == "pending" ? "membership-ready-icon" : "membership-idle-icon");
                controls["checkoutLabel"] = Find("membership-checkout-label");
            }
            else controls["spinner"] = Find("membership-spinner");
            if (scenario == "pending")
            {
                controls["order"] = Find("membership-order");
                controls["orderId"] = Find("membership-order-id");
            }
            using var stream = typeof(NativePreferencesTests).Assembly.GetManifestResourceStream(
                "Watermark.Avalonia.Tests.Fixtures.DesktopMembershipBrowserBaseline.json");
            using var baseline = JsonDocument.Parse(stream!);
            var sample = baseline.RootElement.GetProperty("samples").GetProperty(scenario);
            foreach (var (name, control) in controls)
            {
                var point = control.TranslatePoint(default, surface)!.Value;
                var actual = new[] { point.X, point.Y, control.Bounds.Width, control.Bounds.Height };
                var expected = sample.GetProperty(name).EnumerateArray().Select(value => value.GetDouble()).ToArray();
                // The scroll viewport covers the original narrow card's full width.
                if (scenario == "narrow" && name == "dialog") expected[2] += 20;
                // The native agreement button uses the full line box as its hit target.
                if (name == "agreementLink") { expected[1] -= .5; expected[3] = 16.704; }
                for (var axis = 0; axis < actual.Length; axis++)
                {
                    var difference = Math.Abs(actual[axis] - expected[axis]);
                    Assert.True(difference <= .025, $"{scenario}/{name}[{axis}] differs by {difference:F3} DIP.");
                }
            }
            var style = sample.GetProperty("style");
            await WaitAsync(() => new[] { "plan0", "plan1", "plan2", "primary" }.All(name =>
                ((Button)controls[name]).Background is ISolidColorBrush brush
                && brush.Color == Color.Parse(style.GetProperty(name).GetString()!)));
            foreach (var name in new[] { "reopen", "refresh", "primary" })
            {
                var button = Assert.IsType<Button>(controls[name]);
                var text = button.GetVisualDescendants().OfType<TextBlock>().Single();
                var center = text.TranslatePoint(new Point(0, text.Bounds.Height / 2), button)!.Value;
                Assert.InRange(Math.Abs(center.Y - button.Bounds.Height / 2), 0, .025);
                Assert.Equal(style.GetProperty(name + "Opacity").GetDouble(), button.Opacity);
            }
            if (scenario == "short")
            {
                var frame = Assert.IsType<Border>(controls["dialog"]);
                var scroll = Assert.IsType<ScrollViewer>(frame.Child);
                Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
                var agreement = controls["agreementLink"];
                agreement.BringIntoView();
                window.UpdateLayout();
                Assert.True(scroll.Offset.Y > 0);
                var top = agreement.TranslatePoint(default, frame)!.Value.Y;
                Assert.InRange(top + agreement.Bounds.Height, 0, scroll.Viewport.Height + .025);
            }
        }
        finally
        {
            result.TrySetResult(new(WMMembershipPaymentState.Failed, "样本结束"));
            window.Close();
        }

        Control Find(string id, Control? scope = null) => (scope ?? dialog).GetVisualDescendants().OfType<Control>()
            .Single(control => AutomationProperties.GetAutomationId(control) == id);
        static PhosphorIcon Icon(Control control) => control.GetVisualDescendants().OfType<PhosphorIcon>().Single();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Membership_ReopeningAnExistingCheckoutRestoresPollingOnlyForAnUnsettledOrder(bool terminalOrder)
    {
        const string order = "RECOVERED-ORDER";
        const string url = "https://pay.example.test/recovered";
        var membership = new Membership
        {
            Purchase = _ => Task.FromResult(new WMMembershipResult(WMMembershipPaymentState.Failed, "浏览器打开失败", order, url)),
            Query = _ => Task.FromResult(new WMMembershipResult(WMMembershipPaymentState.Failed, "订单已关闭", order))
        };
        var failedOpen = Task.FromException(new InvalidOperationException("仍无法打开浏览器"));
        var successfulOpen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var opens = 0;
        var external = new External { Open = _ => ++opens == 1 ? failedOpen : successfulOpen.Task };
        var clock = new Clock();
        var window = new MembershipWindow(membership, new Accounts(), external, clock);
        var paid = 0;
        window.Paid += () => paid++;
        window.Show();
        try
        {
            Click(window, "会员套餐 季度会员");
            Click(window, "前往支付宝付款");
            Assert.Equal("支付页打开失败", Text("membership-status"));
            Assert.Equal("支付宝订单已创建", Text("membership-checkout-label"));
            Assert.Equal(order, Text("membership-order-id"));
            Assert.Empty(clock.Waiting);
            Click(window, "重新打开支付页");
            Assert.Equal("支付页打开失败", Text("membership-status"));
            Assert.Empty(clock.Waiting);

            if (terminalOrder)
            {
                Click(window, "刷新状态");
                Assert.Equal("支付未完成", Text("membership-status"));
            }
            else membership.Query = _ => Task.FromResult(new WMMembershipResult(WMMembershipPaymentState.Paid, "完成"));

            Click(window, "重新打开支付页");
            Assert.False(Button(window, "重新打开支付页").IsEnabled);
            Assert.Empty(clock.Waiting);
            successfulOpen.SetResult();
            await WaitAsync(() => Button(window, "重新打开支付页").IsEnabled);
            Assert.Equal(new[] { url, url }, external.Opened);
            Assert.Equal("quarter", Assert.Single(membership.Purchased));
            Assert.Equal(order, Text("membership-order-id"));
            if (terminalOrder)
            {
                Assert.Equal("支付未完成", Text("membership-status"));
                Assert.Empty(clock.Waiting);
                Assert.Equal(order, Assert.Single(membership.Queried));
                Assert.Equal(0, paid);
            }
            else
            {
                Assert.Equal("等待网页支付", Text("membership-status"));
                Assert.Equal("支付宝收银台已打开", Text("membership-checkout-label"));
                Assert.False(Button(window, "等待支付").IsEnabled);
                Assert.Single(clock.Waiting);
                clock.Tick();
                await WaitAsync(() => !window.IsVisible);
                Assert.Equal(order, Assert.Single(membership.Queried));
                Assert.Equal(1, paid);
                Assert.True(clock.LastToken.IsCancellationRequested);
            }
        }
        finally
        {
            successfulOpen.TrySetResult();
            window.Close();
        }

        string? Text(string id) => window.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => AutomationProperties.GetAutomationId(text) == id).Text;
    }

    [AvaloniaFact]
    public async Task Membership_SwitchingAccountsDiscardsTheOldOrderAndKeepsTheNewPlansUsable()
    {
        var oldResult = new TaskCompletionSource<WMMembershipResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var newResult = new TaskCompletionSource<WMMembershipResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var membership = new Membership { Purchase = _ => oldResult.Task };
        var accounts = new Accounts();
        var external = new External();
        using var form = new DesktopMembershipForm(membership, accounts, external, new Clock());
        var window = new Window { Width = 720, Height = 700, Content = form };
        window.Show();
        try
        {
            Click(form, "前往支付宝付款");
            Assert.True(form.BlocksDismissal);
            accounts.Replace(accounts.State with { UserId = "second-user" });
            Assert.True(Button(form, "前往支付宝付款").IsEnabled);
            membership.Purchase = _ => newResult.Task;
            Click(form, "会员套餐 月度会员");
            Click(form, "前往支付宝付款");
            Assert.True(form.BlocksDismissal);
            oldResult.SetResult(new(WMMembershipPaymentState.Pending, "旧订单", "OLD", "https://pay.example.test/old"));
            newResult.SetResult(new(WMMembershipPaymentState.Failed, "新订单样本"));
            await WaitAsync(() => Button(form, "前往支付宝付款").IsEnabled);
            Assert.False(Button(form, "重新打开支付页").IsEnabled);
            Assert.DoesNotContain(form.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "OLD");
            Assert.Empty(external.Opened);
            Assert.Equal(new[] { "year", "month" }, membership.Purchased);
        }
        finally
        {
            oldResult.TrySetResult(new(WMMembershipPaymentState.Failed, "结束"));
            newResult.TrySetResult(new(WMMembershipPaymentState.Failed, "结束"));
            window.Close();
        }
    }
}
