using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia;

/// <summary>Desktop membership dialog using the same order, gateway and entitlement service as Razor.</summary>
public sealed class MembershipWindow : Window
{
    private readonly IWMMembershipService membership;
    private readonly IWMAccountService accounts;
    private readonly IWMExternalActionService external;
    private readonly IWMMembershipPaymentClock clock;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<WMMembershipPlan, Button> plans = [];
    private readonly Grid planGrid = new() { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 10, RowSpacing = 10 };
    private readonly StackPanel checkout = new() { Spacing = 12, Margin = new Thickness(20), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock statusTitle = new() { Text = "等待选择套餐", FontSize = 16, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock statusMessage = new() { Text = "请选择一个会员套餐，系统会打开支付宝网页收银台。", FontSize = 13, Foreground = Brush("#667085"), TextWrapping = TextWrapping.Wrap, LineHeight = 21 };
    private readonly TextBlock orderText = new() { FontSize = 12, Foreground = Brush("#344054"), TextWrapping = TextWrapping.Wrap };
    private readonly Border statusDot = new() { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Background = Brush("#98A2B3"), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button primary = Command("前往支付宝付款", "arrow-square-out");
    private readonly Button refresh = Command("刷新状态", "arrows-clockwise");
    private readonly Button reopen = Command("重新打开支付页", "arrow-square-out");
    private readonly NativeToast toast = new();
    private CancellationTokenSource? polling;
    private WMMembershipPlan? selected;
    private string? orderId;
    private string? paymentUrl;
    private string? orderUserId;
    private bool creating;
    private bool querying;
    private bool opening;
    private bool closed;
    public event Action<string, bool>? Notice;
    public event Action? LoginRequested;
    public event Action? Paid;

    public MembershipWindow(IWMMembershipService membership, IWMAccountService accounts,
        IWMExternalActionService external, IWMMembershipPaymentClock? clock = null)
    {
        this.membership = membership; this.accounts = accounts; this.external = external; this.clock = clock ?? new WMSystemMembershipPaymentClock();
        Title = "开通会员"; Width = 720; SizeToContent = SizeToContent.Height; CanResize = false; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; SystemDecorations = SystemDecorations.None;
        Background = Brushes.Transparent;
        var content = new StackPanel { Margin = new Thickness(22), Spacing = 18 };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,30"), ColumnSpacing = 16 };
        var titles = new StackPanel { Spacing = 6 }; titles.Children.Add(Text("MEMBERSHIP", 11, "#6B7280")); titles.Children.Add(new TextBlock { Text = "开通会员", FontSize = 22, FontWeight = FontWeight.SemiBold });
        titles.Children.Add(new TextBlock { Text = "选择套餐后前往支付宝网页付款，支付成功会自动刷新账号状态。", FontSize = 13, Foreground = Brush("#667085"), TextWrapping = TextWrapping.Wrap }); header.Children.Add(titles);
        var close = Command("关闭", "x"); close.Content = new PhosphorIcon("x"); close.Width = 30; close.Padding = new Thickness(0); close.VerticalAlignment = VerticalAlignment.Top; close.Click += (_, _) => Close(); Grid.SetColumn(close, 1); header.Children.Add(close); content.Children.Add(header);
        var index = 0;
        foreach (var plan in membership.Plans)
        {
            var body = new StackPanel { Spacing = 7 };
            body.Children.Add(new TextBlock { Text = plan.Name, FontSize = 13, FontWeight = FontWeight.SemiBold }); body.Children.Add(new TextBlock { Text = $"¥{plan.Price:0.##}", FontSize = 25, FontWeight = FontWeight.Bold, Foreground = Brush("#111827") }); body.Children.Add(Text(plan.Description, 12, "#667085"));
            var card = new Grid(); card.Children.Add(body);
            if (plan.Recommended) card.Children.Add(new Border { Child = new TextBlock { Text = "推荐", FontSize = 11, Foreground = Brushes.White }, Padding = new Thickness(7, 3), CornerRadius = new CornerRadius(12), Background = Brush("#2563EB"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top });
            var button = new Button { Content = card, MinHeight = 118, Padding = new Thickness(13), HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), Classes = { "color-action" } };
            AutomationProperties.SetName(button, "会员套餐 " + plan.Name); button.Click += (_, _) => SelectPlan(plan); plans.Add(plan, button);
            Grid.SetColumn(button, index % 3); Grid.SetRow(button, index / 3); if (index % 3 == 0) planGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); planGrid.Children.Add(button); index++;
        }
        selected = membership.Plans.FirstOrDefault(); content.Children.Add(planGrid);
        var payment = new Grid { ColumnDefinitions = new ColumnDefinitions("220,*"), ColumnSpacing = 18 };
        payment.Children.Add(new Border { Child = checkout, Width = 220, Height = 220, Background = Brushes.White, BorderBrush = Brush("#E4E7EC"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9) });
        var info = new StackPanel { Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        var status = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 }; status.Children.Add(statusDot); status.Children.Add(statusTitle); info.Children.Add(status); info.Children.Add(statusMessage); info.Children.Add(orderText); Grid.SetColumn(info, 1); payment.Children.Add(info);
        content.Children.Add(new Border { Child = payment, Padding = new Thickness(16), Background = Brush("#F8FAFC"), BorderBrush = Brush("#E4E7EC"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10) });
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 8 }; actions.Children.Add(reopen); Grid.SetColumn(refresh, 2); actions.Children.Add(refresh); Grid.SetColumn(primary, 3); actions.Children.Add(primary); content.Children.Add(actions);
        primary.Background = Brush("#1769D2"); primary.Foreground = Brushes.White;
        var agreement = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center }; agreement.Children.Add(Text("开通或续费会员即表示您已阅读并同意", 11, "#8A94A6"));
        var link = Command("《会员服务协议》"); link.Foreground = Brush("#1769D2"); link.FontSize = 11; link.Height = 18; link.MinHeight = 18; link.Padding = new Thickness(0); link.Click += async (_, _) => await OpenAgreementAsync(); agreement.Children.Add(link); content.Children.Add(agreement);
        var overlay = new Grid(); overlay.Children.Add(content); overlay.Children.Add(toast); Content = new Border { Child = overlay, Background = Brushes.White, CornerRadius = new CornerRadius(12), BorderBrush = Brush("#E4E7EC"), BorderThickness = new Thickness(1), ClipToBounds = true };
        primary.Click += async (_, _) => await CreateOrderAsync(); refresh.Click += async (_, _) => await QueryAsync(lifetime.Token); reopen.Click += async (_, _) => await ReopenAsync();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        Closing += (_, e) => { if (creating || opening) e.Cancel = true; };
        Closed += (_, _) => { closed = true; StopPolling(); lifetime.Cancel(); lifetime.Dispose(); toast.Dispose(); };
        Refresh();
    }

    private bool Busy => creating || querying || opening || polling is not null;
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private static TextBlock Text(string text, double size, string color) => new() { Text = text, FontSize = size, Foreground = Brush(color), TextWrapping = TextWrapping.Wrap };
    private static Button Command(string label, string? icon = null)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null) content.Children.Add(new PhosphorIcon(icon) { Width = 14, Height = 14 }); content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = content, FontSize = 13, Height = 34, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Classes = { "color-action" } }; AutomationProperties.SetName(button, label); return button;
    }
    private void SelectPlan(WMMembershipPlan plan)
    {
        if (Busy || selected == plan) return;
        StopPolling(); selected = plan; orderId = paymentUrl = orderUserId = null;
        statusTitle.Text = $"{plan.Name} · ¥{plan.Price:0.##}"; statusMessage.Text = "点击付款后，将在系统浏览器打开支付宝收银台。"; Refresh();
    }
    private void Refresh()
    {
        if (closed) return;
        foreach (var (plan, button) in plans) { button.IsEnabled = !Busy; button.Background = Brush(plan == selected ? "#EFF6FF" : "#F8FAFC"); button.BorderBrush = Brush(plan == selected ? "#3483FA" : "#E4E7EC"); }
        var hasOrder = !string.IsNullOrWhiteSpace(orderId);
        primary.IsEnabled = !Busy && selected is not null;
        var action = creating ? "正在创建订单…" : polling is not null ? "等待支付" : hasOrder ? "重新创建订单" : "前往支付宝付款";
        if (primary.Content is StackPanel body && body.Children.OfType<TextBlock>().LastOrDefault() is { } label) label.Text = action;
        AutomationProperties.SetName(primary, action);
        refresh.IsEnabled = hasOrder && !Busy; reopen.IsEnabled = !string.IsNullOrWhiteSpace(paymentUrl) && !creating && !opening;
        statusDot.Background = Brush(hasOrder ? "#3483FA" : "#98A2B3");
        orderText.IsVisible = hasOrder; orderText.Text = hasOrder ? $"订单号  {orderId}\n套餐    {selected?.Name} · ¥{selected?.Price:0.##}" : "";
        checkout.Children.Clear(); var icon = new PhosphorIcon(creating ? "arrows-clockwise" : hasOrder ? "arrow-square-out" : "globe") { Width = 52, Height = 52, HorizontalAlignment = HorizontalAlignment.Center };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(icon, Brush(hasOrder ? "#3483FA" : "#98A2B3")); checkout.Children.Add(icon);
        var title = Text(creating ? "正在创建支付宝收银台" : hasOrder ? "支付宝收银台已打开" : "网页安全支付", 14, "#344054"); title.FontWeight = FontWeight.SemiBold; title.TextAlignment = TextAlignment.Center; checkout.Children.Add(title);
        checkout.Children.Add(new TextBlock { Text = hasOrder ? "请在浏览器中扫码或登录付款" : "点击后将在系统浏览器打开", FontSize = 13, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Foreground = Brush("#667085") });
    }
    private async Task CreateOrderAsync()
    {
        if (Busy || selected is null || closed) return;
        if (!accounts.State.IsAuthenticated) { LoginRequested?.Invoke(); Close(false); return; }
        StopPolling(); orderId = paymentUrl = null; orderUserId = accounts.State.UserId; creating = true;
        statusTitle.Text = "正在创建订单"; statusMessage.Text = "正在向服务端申请支付宝网页订单..."; Refresh();
        try { var result = await membership.PurchaseAsync(selected.Id, lifetime.Token); if (!closed) Apply(result, true); }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception ex) { statusTitle.Text = "创建订单失败"; statusMessage.Text = ex.Message; }
        finally { creating = false; Refresh(); }
    }
    private void Apply(WMMembershipResult result, bool fromPurchase)
    {
        if (closed) return;
        if (!string.IsNullOrWhiteSpace(result.OrderId)) orderId = result.OrderId;
        if (!string.IsNullOrWhiteSpace(result.PaymentUrl)) paymentUrl = result.PaymentUrl;
        statusMessage.Text = result.Message;
        switch (result.State)
        {
            case WMMembershipPaymentState.Paid:
                StopPolling(); creating = false; Paid?.Invoke(); Notice?.Invoke("会员已开通，账号状态已刷新。", false); Close(true); return;
            case WMMembershipPaymentState.Pending:
                statusTitle.Text = fromPurchase ? "等待网页支付" : "等待支付";
                if (fromPurchase && !string.IsNullOrWhiteSpace(orderId)) StartPolling(); break;
            case WMMembershipPaymentState.Cancelled: StopPolling(); statusTitle.Text = "订单已取消"; break;
            default: StopPolling(); statusTitle.Text = fromPurchase ? "创建订单失败" : "支付未完成"; break;
        }
        Refresh();
    }
    private void StartPolling() { StopPolling(); polling = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); _ = PollAsync(polling.Token); }
    private void StopPolling() { polling?.Cancel(); polling?.Dispose(); polling = null; }
    private async Task PollAsync(CancellationToken token)
    {
        try { while (!token.IsCancellationRequested) { await clock.DelayAsync(TimeSpan.FromSeconds(2), token); token.ThrowIfCancellationRequested(); await QueryAsync(token); } }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!closed) { StopPolling(); statusTitle.Text = "支付结果待确认"; statusMessage.Text = ex.Message; Refresh(); } }
    }
    private async Task QueryAsync(CancellationToken token)
    {
        if (closed || querying || string.IsNullOrWhiteSpace(orderId)) return;
        if (!accounts.State.IsAuthenticated || accounts.State.UserId != orderUserId) { StopPolling(); statusTitle.Text = "请先登录原账号"; statusMessage.Text = "账号已切换，请登录订单所属账号后查询。"; Refresh(); return; }
        querying = true; Refresh();
        try { var result = await membership.RefreshAsync(orderId, token); token.ThrowIfCancellationRequested(); Apply(result, false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!closed) { StopPolling(); statusTitle.Text = "支付结果待确认"; statusMessage.Text = ex.Message; } }
        finally { querying = false; Refresh(); }
    }
    private async Task ReopenAsync()
    {
        if (string.IsNullOrWhiteSpace(paymentUrl) || opening || closed) return;
        opening = true; Refresh();
        try { await external.OpenUrlAsync(paymentUrl); }
        catch (Exception) { statusTitle.Text = "支付页打开失败"; statusMessage.Text = "订单已经创建，请点击“重新打开支付页”再次尝试。"; }
        finally { opening = false; Refresh(); }
    }
    private async Task OpenAgreementAsync() { try { await external.OpenUrlAsync("https://thankful.top/membership-agreement"); } catch (Exception ex) { toast.Show(ex.Message, true); } }
}
