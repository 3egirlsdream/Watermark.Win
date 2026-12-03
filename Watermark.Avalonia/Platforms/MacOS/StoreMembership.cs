using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Platforms.MacOS;

internal sealed class StoreMembership : IWMStoreMembership
{
    private const string Library = "libLitographStoreKit.dylib";
    internal static StoreMembership Instance { get; } = new();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Reply(long id, IntPtr json);
    private readonly Reply reply;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> requests = new();
    private readonly SemaphoreSlim checks = new(1);
    private readonly SemaphoreSlim purchases = new(1);
    private readonly Timer timer;
    private long nextId, expires;
    private bool started;

    private StoreMembership()
    {
        reply = Receive;
        Global.StoreMembershipExpiry = () => Expiry;
        timer = new(_ => ScheduleRefresh(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public event Action? Changed;
    public DateTimeOffset? Expiry => Interlocked.Read(ref expires) is > 0 and var value
        ? DateTimeOffset.FromUnixTimeMilliseconds(value) : null;
    public IReadOnlyList<WMMembershipPlan> Plans => WMMembershipService.StandardPlans;

    internal async void ScheduleRefresh()
    {
        try { await RefreshEntitlementAsync(CancellationToken.None); }
        catch (Exception error) { System.Diagnostics.Trace.WriteLine(error.Message); }
    }

    private async Task RefreshEntitlementAsync(CancellationToken token)
    {
        await checks.WaitAsync(token);
        try
        {
            var result = await RequestAsync("entitlement", "", token);
            Interlocked.Exchange(ref expires, result.GetProperty("expires").GetInt64());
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
        if (!await purchases.WaitAsync(0, token)) return new(WMMembershipPaymentState.Pending, "另一个 Apple 付款窗口已打开。");
        try
        {
            // The Apple sheet owns the transaction even when the user dismisses our overlay.
            var result = await RequestAsync("purchase", Product(planId), CancellationToken.None);
            switch (result.GetProperty("outcome").GetString())
            {
                case "cancelled": return new(WMMembershipPaymentState.Cancelled, "已取消购买。");
                case "pending": return new(WMMembershipPaymentState.Pending, "正在等待 Apple 批准购买。");
                case "purchased":
                    await RefreshEntitlementAsync(CancellationToken.None);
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
        await RefreshEntitlementAsync(token);
    }

    public async Task<WMMembershipResult> RefreshAsync(string orderId, CancellationToken token = default)
    {
        await RefreshEntitlementAsync(token);
        return Expiry > DateTimeOffset.UtcNow ? new(WMMembershipPaymentState.Paid, "会员已开通。")
            : new(WMMembershipPaymentState.Cancelled, "当前没有有效订阅。");
    }

    public Task<WMMembershipResult?> ReconcilePendingAsync(CancellationToken token = default) =>
        Task.FromResult<WMMembershipResult?>(null);

    private static string Product(string plan) => "litograph.vip." + plan;

    private async Task<JsonElement> RequestAsync(string operation, string product, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (requests)
        {
            if (!started) { litograph_store_start(reply); started = true; }
        }
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var id = Interlocked.Increment(ref nextId);
        requests[id] = completion;
        try
        {
            litograph_store_request(id, operation, product);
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

    [DllImport(Library, EntryPoint = "litograph_gallery_restore")]
    internal static extern void RestoreGalleryFolders();
    [DllImport(Library, EntryPoint = "litograph_gallery_remember")]
    private static extern void RememberItem([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int directory);

    internal static string? RetainGalleryPath(string? path, bool directory = true)
    {
        if (path is not null && NativeDesktopUpdateHost.IsStoreBuild && OperatingSystem.IsMacOS())
            global::Avalonia.Threading.Dispatcher.UIThread.Invoke(() => RememberItem(path, directory ? 1 : 0));
        return path;
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void litograph_store_start(Reply reply);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void litograph_store_request(long id, [MarshalAs(UnmanagedType.LPUTF8Str)] string operation,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string product);
}
