using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>Desktop membership presentation over the existing order and entitlement service.</summary>
public sealed partial class DesktopMembershipForm : Border, IDisposable
{
    private readonly IWMMembershipService membership;
    private readonly IWMAccountService accounts;
    private readonly IWMExternalActionService external;
    private readonly IWMMembershipPaymentClock clock;
    private readonly CancellationTokenSource lifetime = new();
    private readonly HashSet<Task> operations = [];
    private CancellationTokenSource? orderContext, polling;
    private WMMembershipPlan? selected;
    private string? orderId, paymentUrl;
    private (bool Authenticated, string? UserId) identity;
    private bool checkoutOpened, resumePollingAfterOpen;
    private bool creating, querying, opening, disposed;

    public DesktopMembershipForm(IWMMembershipService membership, IWMAccountService accounts,
        IWMExternalActionService external, IWMMembershipPaymentClock? clock = null)
    {
        this.membership = membership; this.accounts = accounts; this.external = external;
        this.clock = clock ?? new WMSystemMembershipPaymentClock();
        identity = Identity(accounts.State);
        selected = membership.Plans.FirstOrDefault();
        if (membership is IWMStoreMembership store)
        {
            BuildStore(store);
            return;
        }
        Build();
        accounts.Changed += AccountChanged;
        Refresh();
    }

    public bool BlocksDismissal => creating || opening;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public event Action<string, bool>? Notice;
    public event Action? LoginRequested;
    public event Action? Paid;
    public event Action<bool>? Finished;

    private bool Busy => creating || querying || opening || polling is not null;
    private bool HasOrder => !string.IsNullOrWhiteSpace(orderId);

    public void RequestClose()
    {
        if (!disposed && !BlocksDismissal) Finished?.Invoke(false);
    }

    private void SelectPlan(WMMembershipPlan plan)
    {
        if (disposed || Busy || selected == plan) return;
        ClearOrder();
        selected = plan;
        statusTitle.Text = $"{plan.Name} · ¥{plan.Price:0.##}";
        statusMessage.Text = "点击付款后，将在系统浏览器打开支付宝收银台。";
        Refresh();
    }

    private async Task CreateOrderAsync()
    {
        if (disposed || Busy || selected is null) return;
        UpdateIdentity(Identity(accounts.State));
        if (!identity.Authenticated)
        {
            LoginRequested?.Invoke();
            RequestClose();
            return;
        }
        var restoreKeyboardFocus = primary.IsFocused && primary.Classes.Contains(":focus-visible");
        ClearOrder();
        var planId = selected.Id;
        var context = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        orderContext = context;
        var token = context.Token;
        creating = true;
        statusTitle.Text = "正在创建订单";
        statusMessage.Text = "正在向服务端申请支付宝网页订单...";
        Refresh();
        try
        {
            var result = await membership.PurchaseAsync(planId, token);
            if (IsCurrent(token)) Apply(result, fromPurchase: true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (IsCurrent(token))
            {
                statusTitle.Text = "创建订单失败";
                statusMessage.Text = CreateFailureMessage(error.Message);
            }
        }
        finally
        {
            if (ReferenceEquals(orderContext, context))
            {
                creating = false;
                Refresh();
                if (restoreKeyboardFocus && primary.IsEffectivelyEnabled && !IsKeyboardFocusWithin && this.GetVisualRoot() is not null)
                    primary.Focus(NavigationMethod.Tab);
            }
        }
    }

    private void Apply(WMMembershipResult result, bool fromPurchase)
    {
        if (!string.IsNullOrWhiteSpace(result.OrderId)) orderId = result.OrderId;
        if (!string.IsNullOrWhiteSpace(result.PaymentUrl)) paymentUrl = result.PaymentUrl;
        if (fromPurchase)
        {
            checkoutOpened = HasOrder && result.State == WMMembershipPaymentState.Pending;
            resumePollingAfterOpen = HasOrder && result.State == WMMembershipPaymentState.Failed && !string.IsNullOrWhiteSpace(paymentUrl);
        }
        else if (result.State != WMMembershipPaymentState.Pending)
            resumePollingAfterOpen = false;
        statusMessage.Text = result.Message;
        switch (result.State)
        {
            case WMMembershipPaymentState.Paid:
                StopPolling();
                creating = opening = false;
                Paid?.Invoke();
                Notice?.Invoke("会员已开通，账号状态已刷新。", false);
                Finished?.Invoke(true);
                return;
            case WMMembershipPaymentState.Pending:
                statusTitle.Text = fromPurchase ? "等待网页支付" : "等待支付";
                if (fromPurchase && HasOrder) StartPolling();
                break;
            case WMMembershipPaymentState.Cancelled:
                StopPolling();
                statusTitle.Text = "订单已取消";
                break;
            default:
                StopPolling();
                statusTitle.Text = fromPurchase
                    ? resumePollingAfterOpen ? "支付页打开失败" : "创建订单失败"
                    : "支付未完成";
                if (fromPurchase) statusMessage.Text = CreateFailureMessage(result.Message);
                break;
        }
        Refresh();
    }

    private static string CreateFailureMessage(string? message) =>
        string.IsNullOrWhiteSpace(message) ? "暂时无法创建支付宝订单，请稍后重试。" : message;

    private void StartPolling()
    {
        StopPolling();
        var source = CancellationTokenSource.CreateLinkedTokenSource(orderContext!.Token);
        polling = source;
        Track(PollAsync(source));
    }

    private void StopPolling()
    {
        var active = polling;
        polling = null;
        active?.Cancel();
    }

    private async Task PollAsync(CancellationTokenSource source)
    {
        var token = source.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                await clock.DelayAsync(TimeSpan.FromSeconds(2), token);
                token.ThrowIfCancellationRequested();
                await QueryAsync(token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (IsCurrent(token)) ShowQueryFailure(error);
        }
        finally
        {
            if (ReferenceEquals(polling, source)) polling = null;
            source.Dispose();
            Refresh();
        }
    }

    private async Task QueryAsync(CancellationToken token)
    {
        if (disposed || querying || !HasOrder || !IsCurrent(token)) return;
        var context = orderContext;
        querying = true;
        Refresh();
        try
        {
            var result = await membership.RefreshAsync(orderId!, token);
            if (IsCurrent(token)) Apply(result, fromPurchase: false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (IsCurrent(token)) ShowQueryFailure(error);
        }
        finally
        {
            if (ReferenceEquals(orderContext, context))
            {
                querying = false;
                Refresh();
            }
        }
    }

    private void ShowQueryFailure(Exception error)
    {
        StopPolling();
        statusTitle.Text = "支付结果待确认";
        statusMessage.Text = error.Message;
    }

    private async Task ReopenAsync()
    {
        if (disposed || creating || opening || string.IsNullOrWhiteSpace(paymentUrl) || orderContext is null) return;
        var context = orderContext;
        var token = context.Token;
        if (!IsCurrent(token)) return;
        opening = true;
        Refresh();
        try
        {
            await external.OpenUrlAsync(paymentUrl);
            if (!IsCurrent(token)) return;
            checkoutOpened = true;
            if (resumePollingAfterOpen)
            {
                resumePollingAfterOpen = false;
                statusTitle.Text = "等待网页支付";
                statusMessage.Text = "支付页面已打开。";
                StartPolling();
            }
        }
        catch (Exception)
        {
            if (IsCurrent(token))
            {
                statusTitle.Text = "支付页打开失败";
                statusMessage.Text = "订单已经创建，请点击“重新打开支付页”再次尝试。";
            }
        }
        finally
        {
            if (ReferenceEquals(orderContext, context))
            {
                opening = false;
                Refresh();
            }
        }
    }

    private async Task OpenAgreementAsync()
    {
        try { await external.OpenUrlAsync("https://thankful.top/membership-agreement"); }
        catch (Exception error) { if (!disposed) Notice?.Invoke(error.Message, true); }
    }

    private bool IsCurrent(CancellationToken token) => !disposed && !token.IsCancellationRequested
        && identity.Authenticated && identity == Identity(accounts.State);

    private static (bool, string?) Identity(WMAccountState state) => (state.IsAuthenticated, state.UserId);

    private void AccountChanged()
    {
        if (Dispatcher.UIThread.CheckAccess()) UpdateIdentity(Identity(accounts.State));
        else Dispatcher.UIThread.Post(() => UpdateIdentity(Identity(accounts.State)));
    }

    private void UpdateIdentity((bool Authenticated, string? UserId) current)
    {
        if (disposed || current == identity) return;
        identity = current;
        ClearOrder();
        creating = querying = opening = false;
        var currentPlans = membership.Plans;
        if (!plans.Keys.SequenceEqual(currentPlans))
        {
            selected = currentPlans.FirstOrDefault();
            BuildPlans();
            ArrangeColumns();
        }
        statusTitle.Text = current.Authenticated ? "等待选择套餐" : "请先登录";
        statusMessage.Text = current.Authenticated ? "请选择一个会员套餐，系统会打开支付宝网页收银台。" : "请先登录后再开通会员。";
        Refresh();
    }

    private void ClearOrder()
    {
        StopPolling();
        var context = orderContext;
        orderContext = null;
        context?.Cancel();
        context?.Dispose();
        orderId = paymentUrl = null;
        checkoutOpened = resumePollingAfterOpen = false;
    }

    private void Track(Task operation)
    {
        operations.Add(operation);
        _ = RemoveAfterCompletionAsync(operation);
    }

    private async Task RemoveAfterCompletionAsync(Task operation)
    {
        try { await operation; }
        finally { operations.Remove(operation); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        storeUnsubscribe?.Invoke();
        accounts.Changed -= AccountChanged;
        StopAnimation();
        ClearOrder();
        lifetime.Cancel();
        PendingDisposal = DrainAsync();
    }

    private async Task DrainAsync()
    {
        try { await Task.WhenAll(operations.ToArray()); }
        finally { lifetime.Dispose(); }
    }
}
