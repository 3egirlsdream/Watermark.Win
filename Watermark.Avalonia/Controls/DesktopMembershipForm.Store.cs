using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

public sealed partial class DesktopMembershipForm
{
    private void BuildStore(IWMStoreMembership store)
    {
        var panel = new StackPanel { Margin = new Thickness(24, 16, 24, 20), Spacing = 12 };
        var heading = new TextBlock { FontSize = 19, FontWeight = FontWeight.SemiBold };
        void UpdateHeading() => heading.Text = store.Expiry is { } end && end > DateTimeOffset.UtcNow
            ? $"会员有效至 {end.LocalDateTime:yyyy-MM-dd HH:mm}" : "轻影会员";
        UpdateHeading();
        void Changed() => Dispatcher.UIThread.Post(() => { if (!disposed) UpdateHeading(); });
        accounts.Changed += Changed;
        storeUnsubscribe = () => accounts.Changed -= Changed;
        panel.Children.Add(heading);
        panel.Children.Add(new TextBlock { Text = "订阅后可下载会员市场模板，并在水印中按拍摄坐标显示地点。三个周期享有相同权益。", TextWrapping = TextWrapping.Wrap });
        var buttons = new Dictionary<string, Button>();
        var focus = new List<Control>();
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 20 };
        IReadOnlyDictionary<string, string> prices = new Dictionary<string, string>();
        var working = false;
        var restore = ActionButton("恢复购买", "arrows-clockwise");
        var retry = ActionButton("刷新价格", "arrows-clockwise");
        void UpdateButtons()
        {
            foreach (var (id, button) in buttons) button.IsEnabled = !working && prices.ContainsKey(id);
            retry.IsEnabled = restore.IsEnabled = !working;
        }
        async Task Run(Func<CancellationToken, Task> action)
        {
            if (working || disposed) return;
            working = true;
            UpdateButtons();
            try { await action(lifetime.Token); }
            catch (OperationCanceledException) when (disposed) { }
            catch (Exception e) { if (!disposed) status.Text = e.Message; }
            finally { if (!disposed) { working = false; UpdateButtons(); UpdateHeading(); } }
        }
        async Task Load(CancellationToken token)
        {
            status.Text = "正在获取 App Store 价格…";
            prices = await store.LoadPricesAsync(token);
            if (disposed) return;
            foreach (var plan in store.Plans)
                buttons[plan.Id].Content = prices.TryGetValue(plan.Id, out var price)
                    ? $"{plan.Name}     {price} / {Period(plan.Id)}" : $"{plan.Name}     暂不可用";
            status.Text = buttons.Keys.All(prices.ContainsKey) ? "选择套餐后，通过 Apple 确认付款。" : "部分套餐暂不可用，可刷新价格或继续使用基础版。";
        }
        foreach (var plan in store.Plans)
        {
            var button = new Button { Content = plan.Name, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 8), Classes = { "secondary" } };
            button.Click += (_, _) => Track(Run(async token =>
            {
                if (store is WMAppleStoreMembership && !accounts.State.IsAuthenticated)
                {
                    LoginRequested?.Invoke();
                    RequestClose();
                    return;
                }
                var result = await store.PurchaseAsync(plan.Id, token);
                if (disposed) return;
                status.Text = result.Message;
                if (result.Succeeded) Paid?.Invoke();
            }));
            panel.Children.Add(button);
            buttons.Add(plan.Id, button);
            focus.Add(button);
        }
        panel.Children.Add(status);
        panel.Children.Add(new TextBlock { Text = "订阅将自动续期。登录同一个轻影账号后，iPhone、iPad 和 Mac 可共享会员。你可以在 Apple 账户的订阅设置中管理或取消。", FontSize = 12, TextWrapping = TextWrapping.Wrap });
        var links = new WrapPanel();
        void Add(Button button, Action action)
        {
            button.Margin = new Thickness(0, 0, 6, 6);
            button.Click += (_, _) => action();
            links.Children.Add(button);
            focus.Add(button);
        }
        Add(restore, () => Track(Run(async token =>
        {
            await store.RestoreAsync(token);
            if (!disposed) status.Text = store.Expiry > DateTimeOffset.UtcNow
                ? accounts.State.IsAuthenticated ? "已同步会员权益。" : "已恢复购买。登录轻影账号后再次恢复购买，即可同步到其他设备。"
                : "没有可恢复的 App Store 订阅。";
        })));
        Add(retry, () => Track(Run(Load)));
        void Link(string label, string url) => Add(ActionButton(label, "arrow-square-out"), () => Track(OpenLink(url)));
        async Task OpenLink(string url)
        {
            try { await external.OpenUrlAsync(url); }
            catch (Exception e) { if (!disposed) status.Text = e.Message; }
        }
        Link("管理订阅", "https://apps.apple.com/account/subscriptions");
        Link("使用条款", "https://www.apple.com/legal/internet-services/itunes/dev/stdeula/");
        Link("隐私政策", "https://thankful.top/private");
        panel.Children.Add(links);
        var close = ActionButton(store.Expiry > DateTimeOffset.UtcNow ? "返回工作台" : "继续使用基础版", "arrow-left");
        close.Click += (_, _) => RequestClose();
        panel.Children.Add(close);
        focus.Add(close);
        KeyboardOrder = focus;
        Child = panel;
        Track(Run(Load));
    }

    private Action? storeUnsubscribe;
    private static string Period(string id) => id switch { "year" => "年", "quarter" => "季度", "month" => "月", _ => throw new ArgumentOutOfRangeException(nameof(id)) };
}
