using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public sealed class WMAppleStoreMembership : IWMStoreMembership
{
    private static WMAppleStoreMembership? active;
    private readonly Action<IntPtr> start;
    private readonly Action<long, string, string, string> request;
    private readonly string productPrefix;
    private readonly bool useLegacyAccountExpiry;
    private readonly object accountGate = new();
    private WMAccountService? account;
    private Guid? observedOwner;
    private (Guid? Owner, long Expiry) shared;
    private (Guid? Owner, long Expiry) local;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> requests = new();
    private readonly SemaphoreSlim checks = new(1);
    private readonly SemaphoreSlim purchases = new(1);
    private readonly Timer timer;
    private long nextId;
    private bool started;

    public WMAppleStoreMembership(Action<IntPtr> start, Action<long, string, string, string> request, string productPrefix, bool useLegacyAccountExpiry = false)
    {
        this.start = start;
        this.request = request;
        this.productPrefix = productPrefix;
        this.useLegacyAccountExpiry = useLegacyAccountExpiry;
        Global.StoreMembershipExpiry = () => Expiry;
        timer = new(_ => ScheduleRefresh(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public event Action? Changed;
    public DateTimeOffset? Expiry
    {
        get
        {
            var owner = Owner;
            long expiry;
            lock (accountGate)
                expiry = Math.Max(local.Owner == owner ? local.Expiry : 0, shared.Owner == owner ? shared.Expiry : 0);
            var apple = expiry > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(expiry) : (DateTimeOffset?)null;
            var legacy = useLegacyAccountExpiry ? Global.CurrentUser?.EXPIRE_DATE : null;
            return legacy is { } date && (apple is null || date > apple.Value.LocalDateTime) ? new DateTimeOffset(date) : apple;
        }
    }

    private static Guid? Owner => Guid.TryParse(Global.CurrentUser?.ID, out var id) ? id : null;

    public void BindAccount(WMAccountService accounts)
    {
        if (ReferenceEquals(account, accounts)) return;
        if (account is not null)
        {
            account.Changed -= OnAccountChanged;
            Changed -= account.NotifyMembershipChanged;
        }
        account = accounts;
        observedOwner = Owner;
        accounts.Changed += OnAccountChanged;
        Changed += accounts.NotifyMembershipChanged;
    }

    private void OnAccountChanged()
    {
        var owner = Owner;
        lock (accountGate)
        {
            if (observedOwner == owner) return;
            observedOwner = owner;
            shared = default;
            local = default;
        }
        ScheduleRefresh();
    }
    public IReadOnlyList<WMMembershipPlan> Plans => WMMembershipService.StandardPlans;

    public void RefreshOnActivation()
    {
        if (Volatile.Read(ref started)) ScheduleRefresh();
    }

    public async void ScheduleRefresh()
    {
        try { await RefreshEntitlementAsync(CancellationToken.None); }
        catch (Exception error) { System.Diagnostics.Trace.WriteLine(error.Message); }
    }

    private async Task RefreshEntitlementAsync(CancellationToken token, bool restore = false, bool requireAccountSync = false)
    {
        await checks.WaitAsync(token);
        try
        {
            var owner = Owner;
            var result = await RequestAsync("entitlement", "", token, owner).ConfigureAwait(false);
            var localExpiry = result.GetProperty("expires").GetInt64();
            lock (accountGate)
                if (Owner == owner) local = (owner, localExpiry);
            if (owner is { } id)
            {
                var transactions = result.GetProperty("transactions").EnumerateArray().Select(x => x.GetString()!).ToArray();
                try
                {
                    var serverExpiry = await WMAppleStoreAccountApi.SyncAsync(id, transactions, restore, token).ConfigureAwait(false);
                    lock (accountGate)
                        if (Owner == owner) shared = (owner, serverExpiry);
                }
                catch (Exception ex) when (!restore && !requireAccountSync && ex is not OperationCanceledException)
                {
                    System.Diagnostics.Trace.WriteLine(ex.GetType().Name);
                }
            }
        }
        finally
        {
            var interval = TimeSpan.FromMinutes(15);
            if (Expiry is { } end && end > DateTimeOffset.UtcNow)
                interval = TimeSpan.FromMilliseconds(Math.Clamp((end - DateTimeOffset.UtcNow).TotalMilliseconds + 20, 50, interval.TotalMilliseconds));
            timer.Change(interval, Timeout.InfiniteTimeSpan);
            checks.Release();
            Changed?.Invoke();
        }
    }

    public async Task<IReadOnlyDictionary<string, string>> LoadPricesAsync(CancellationToken token)
    {
        var result = await RequestAsync("prices", "", token);
        return Plans.Where(p => result.TryGetProperty(Product(p.Id), out _))
            .ToDictionary(p => p.Id, p => result.GetProperty(Product(p.Id)).GetString()!);
    }

    public async Task<WMMembershipResult> PurchaseAsync(string planId, CancellationToken token = default)
    {
        if (!Plans.Any(p => p.Id == planId)) throw new ArgumentException("未知会员套餐。", nameof(planId));
        var owner = Owner;
        if (owner is null) return new(WMMembershipPaymentState.Failed, "请先登录轻影账号，订阅后即可在 iPhone、iPad 和 Mac 使用会员。");
        if (!await purchases.WaitAsync(0, token)) return new(WMMembershipPaymentState.Pending, "另一个 Apple 付款窗口已打开。");
        try
        {
            await RefreshEntitlementAsync(token, requireAccountSync: true).ConfigureAwait(false);
            if (Owner != owner) return new(WMMembershipPaymentState.Cancelled, "账号已切换，请重新选择套餐。");
            bool hasThisStore;
            lock (accountGate)
                hasThisStore = local.Owner == owner && local.Expiry > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (!hasThisStore && Expiry > DateTimeOffset.UtcNow)
                return new(WMMembershipPaymentState.Paid, "当前账号已有有效会员，无需重复订阅。");
            token.ThrowIfCancellationRequested();
            // The Apple sheet owns the transaction even when the user dismisses our overlay.
            var result = await RequestAsync("purchase", Product(planId), CancellationToken.None, owner);
            switch (result.GetProperty("outcome").GetString())
            {
                case "cancelled": return new(WMMembershipPaymentState.Cancelled, "已取消购买。");
                case "pending": return new(WMMembershipPaymentState.Pending, "正在等待 Apple 批准购买。");
                case "purchased":
                    try { await RefreshEntitlementAsync(CancellationToken.None, requireAccountSync: true).ConfigureAwait(false); }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Trace.WriteLine(ex.GetType().Name);
                        return new(WMMembershipPaymentState.Pending, "Apple 已确认购买，正在同步会员权益。可稍后恢复购买。");
                    }
                    return Expiry > DateTimeOffset.UtcNow ? new(WMMembershipPaymentState.Paid, "会员已开通。")
                        : new(WMMembershipPaymentState.Pending, "Apple 正在更新订阅权益。");
                default: throw new InvalidOperationException("无法识别 Apple 的付款结果。");
            }
        }
        finally { purchases.Release(); }
    }

    public async Task RestoreAsync(CancellationToken token)
    {
        await RequestAsync("restore", "", token);
        await RefreshEntitlementAsync(token, restore: true);
    }

    public async Task<WMMembershipResult> RefreshAsync(string orderId, CancellationToken token = default)
    {
        await RefreshEntitlementAsync(token);
        return Expiry > DateTimeOffset.UtcNow ? new(WMMembershipPaymentState.Paid, "会员已开通。")
            : new(WMMembershipPaymentState.Cancelled, "当前没有有效订阅。");
    }

    public async Task<WMMembershipResult?> ReconcilePendingAsync(CancellationToken token = default)
    {
        await RefreshEntitlementAsync(token);
        return null;
    }

    private string Product(string plan) => productPrefix + plan;

    private unsafe void Start()
    {
        Volatile.Write(ref active, this);
        start((IntPtr)(delegate* unmanaged[Cdecl]<long, IntPtr, void>)&ReceiveNative);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ReceiveNative(long id, IntPtr json)
    {
        try { Volatile.Read(ref active)?.Receive(id, json); }
        catch (Exception e) { System.Diagnostics.Trace.WriteLine(e.GetType().Name); }
    }

    private async Task<JsonElement> RequestAsync(string operation, string product, CancellationToken token, Guid? owner = null)
    {
        token.ThrowIfCancellationRequested();
        lock (requests)
        {
            if (!started) { Start(); started = true; }
        }
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var id = Interlocked.Increment(ref nextId);
        requests[id] = completion;
        try
        {
            request(id, operation, product, owner?.ToString("D") ?? "");
            return await completion.Task.WaitAsync(token).ConfigureAwait(false);
        }
        finally { requests.TryRemove(id, out _); }
    }

    private void Receive(long id, IntPtr json)
    {
        if (id == 0) { ScheduleRefresh(); return; }
        if (!requests.TryGetValue(id, out var completion)) return;
        try
        {
            using var document = JsonDocument.Parse(Marshal.PtrToStringUTF8(json)!);
            var result = document.RootElement;
            if (result.TryGetProperty("error", out var error)) completion.TrySetException(new InvalidOperationException(error.GetString()));
            else completion.TrySetResult(result.Clone());
        }
        catch (Exception error) { completion.TrySetException(error); }
    }

}
