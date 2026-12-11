#nullable enable

using System.Text.Json;
using System.Text.Json.Serialization;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;
using Watermark.Shared.Storage;

namespace Watermark.Razor.Workspace;

public enum WMMembershipPaymentState
{
    Paid,
    Pending,
    Cancelled,
    Failed
}

public sealed record WMMembershipResult(
    WMMembershipPaymentState State,
    string Message,
    string? OrderId = null,
    string? PaymentUrl = null)
{
    public bool Succeeded => State == WMMembershipPaymentState.Paid;
}

public sealed record WMPendingMembershipOrder(
    string UserId,
    string OutTradeNo,
    string PlanId,
    DateTime CreatedAtUtc);

public interface IWMPendingMembershipStore
{
    Task<WMPendingMembershipOrder?> GetAsync(string userId, CancellationToken token = default);
    Task SaveAsync(WMPendingMembershipOrder order, CancellationToken token = default);
    Task DeleteAsync(string userId, string outTradeNo, CancellationToken token = default);
}

public sealed partial class WMPendingMembershipStore : IWMPendingMembershipStore
{
    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true)]
    [JsonSerializable(typeof(PendingMembershipState))]
    private sealed partial class MembershipJsonContext : JsonSerializerContext
    {
    }

    private const string MigrationKeyPrefix = "legacy:pending-membership:";
    private readonly string legacyPath;
    private readonly WMSqliteDatabase database;

    public WMPendingMembershipStore()
        : this(Path.Combine(Global.AppPath.BasePath, "sys", "pending-membership.json"))
    {
    }

    public WMPendingMembershipStore(string path)
    {
        legacyPath = Path.GetFullPath(path);
        database = WMDatabaseRegistry.ForRoot(legacyPath);
    }

    public async Task<WMPendingMembershipOrder?> GetAsync(
        string userId,
        CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return null;
        await EnsureMigratedAsync(token).ConfigureAwait(false);
        return await database.ReadAsync((conn, _) =>
        {
            var row = WMSqliteDatabase.QuerySingleOrDefault(
                conn,
                null,
                "SELECT user_id, out_trade_no, plan_id, created_at_ms FROM pending_membership_orders WHERE user_id = $uid;",
                static r => new WMPendingMembershipOrder(
                    r.GetString(0),
                    r.GetString(1),
                    r.GetString(2),
                    FromStoredTimestamp(r.GetInt64(3))),
                ("$uid", userId));
            return Task.FromResult(row);
        }, token).ConfigureAwait(false);
    }

    public async Task SaveAsync(WMPendingMembershipOrder order, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (string.IsNullOrWhiteSpace(order.UserId) || string.IsNullOrWhiteSpace(order.OutTradeNo))
            throw new ArgumentException("待确认会员订单缺少用户或订单号。", nameof(order));

        await EnsureMigratedAsync(token).ConfigureAwait(false);
        var createdTicks = ToStoredTimestamp(order.CreatedAtUtc);
        await database.WriteAsync((conn, tx, _) =>
        {
            WMSqliteDatabase.ExecuteNonQuery(
                conn,
                tx,
                """
                INSERT INTO pending_membership_orders(user_id, out_trade_no, plan_id, created_at_ms)
                VALUES($uid, $trade, $plan, $created)
                ON CONFLICT(user_id) DO UPDATE SET
                    out_trade_no = excluded.out_trade_no,
                    plan_id = excluded.plan_id,
                    created_at_ms = excluded.created_at_ms;
                """,
                ("$uid", order.UserId),
                ("$trade", order.OutTradeNo),
                ("$plan", order.PlanId),
                ("$created", createdTicks));
            return Task.CompletedTask;
        }, token).ConfigureAwait(false);
    }

    public async Task DeleteAsync(
        string userId,
        string outTradeNo,
        CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(outTradeNo)) return;
        await EnsureMigratedAsync(token).ConfigureAwait(false);
        await database.WriteAsync((conn, tx, _) =>
        {
            WMSqliteDatabase.ExecuteNonQuery(
                conn,
                tx,
                "DELETE FROM pending_membership_orders WHERE user_id = $uid AND out_trade_no = $trade;",
                ("$uid", userId),
                ("$trade", outTradeNo));
            return Task.CompletedTask;
        }, token).ConfigureAwait(false);
    }

    private Task EnsureMigratedAsync(CancellationToken token) =>
        WMLegacyMigrationHelper.RunOnceAsync(
            database,
            MigrationKeyPrefix + legacyPath,
            legacyPath,
            () => File.Exists(legacyPath),
            (conn, tx) =>
            {
                try
                {
                    var text = File.ReadAllText(legacyPath);
                    var state = JsonSerializer.Deserialize(text, MembershipJsonContext.Default.PendingMembershipState);
                    if (state?.Orders is null || state.Orders.Count == 0) return 0;
                    var count = 0;
                    foreach (var order in state.Orders)
                    {
                        if (string.IsNullOrWhiteSpace(order.UserId) || string.IsNullOrWhiteSpace(order.OutTradeNo)) continue;
                        var createdTicks = ToStoredTimestamp(order.CreatedAtUtc);
                        WMSqliteDatabase.ExecuteNonQuery(
                            conn,
                            tx,
                            """
                            INSERT OR REPLACE INTO pending_membership_orders(user_id, out_trade_no, plan_id, created_at_ms)
                            VALUES($uid, $trade, $plan, $created);
                            """,
                            ("$uid", order.UserId),
                            ("$trade", order.OutTradeNo),
                            ("$plan", order.PlanId ?? string.Empty),
                            ("$created", createdTicks));
                        count++;
                    }
                    return count;
                }
                catch
                {
                    return 0;
                }
            },
            () =>
            {
                WMLegacyMigrationHelper.TryDeleteWithCompanions(legacyPath);
                WMLegacyMigrationHelper.TryDeleteDirectoryIfEmpty(Path.GetDirectoryName(legacyPath));
            },
            token);

    private static long ToStoredTimestamp(DateTime dt) =>
        (dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime()).Ticks;

    private static DateTime FromStoredTimestamp(long value) =>
        value >= 10_000_000_000_000_000L
            ? new DateTime(value, DateTimeKind.Utc)
            : DateTimeOffset.FromUnixTimeMilliseconds(value).UtcDateTime;

    private sealed class PendingMembershipState
    {
        public List<WMPendingMembershipOrder> Orders { get; set; } = [];
    }
}

public static class WMAlipayOrderInfoParser
{
    public static bool TryGetOutTradeNo(string? orderInfo, out string outTradeNo)
    {
        outTradeNo = string.Empty;
        if (string.IsNullOrWhiteSpace(orderInfo)) return false;
        try
        {
            foreach (var part in orderInfo.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var separator = part.IndexOf('=');
                if (separator <= 0) continue;
                var key = Uri.UnescapeDataString(part[..separator]);
                if (!string.Equals(key, "biz_content", StringComparison.OrdinalIgnoreCase)) continue;
                var encoded = part[(separator + 1)..].Replace("+", " ", StringComparison.Ordinal);
                var json = Uri.UnescapeDataString(encoded);
                using var document = JsonDocument.Parse(json);
                if (!document.RootElement.TryGetProperty("out_trade_no", out var property)) return false;
                outTradeNo = property.GetString()?.Trim() ?? string.Empty;
                return !string.IsNullOrWhiteSpace(outTradeNo);
            }
        }
        catch (Exception ex) when (ex is UriFormatException or JsonException)
        {
        }
        return false;
    }
}

/// <summary>
/// 服务端按内部明文地址（http://域名:4396）拼支付页地址，而域名通过 Caddy 下发 HSTS，
/// 浏览器会把 http 强制升级成 4396 端口上的 https 导致连接失败，这里统一改写到公共 HTTPS 入口。
/// </summary>
public static class WMPayPageUrlResolver
{
    public static string Resolve(string payUrl)
    {
        if (!Uri.TryCreate(payUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || (uri.Scheme == Uri.UriSchemeHttps && uri.Port == 443))
            return payUrl;
        return new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri.AbsoluteUri;
    }
}

public interface IWMMembershipPaymentGateway
{
    Task<API<string>> CreateAndroidOrderAsync(
        decimal cost,
        string planName,
        string userId,
        CancellationToken token = default);
    Task<API<DesktopPayOrder>> CreateDesktopOrderAsync(
        decimal cost,
        string planName,
        string userId,
        CancellationToken token = default);
    Task<API<DesktopPayStatus>> QueryAsync(string outTradeNo, CancellationToken token = default);
}

public sealed class WMMembershipPaymentGateway(APIHelper api) : IWMMembershipPaymentGateway
{
    public async Task<API<string>> CreateAndroidOrderAsync(
        decimal cost,
        string planName,
        string userId,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var result = await api.GetPayToken(cost, planName, userId).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return result;
    }

    public async Task<API<DesktopPayOrder>> CreateDesktopOrderAsync(
        decimal cost,
        string planName,
        string userId,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var result = await api.CreateDesktopPay(cost, planName, userId).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return result;
    }

    public async Task<API<DesktopPayStatus>> QueryAsync(
        string outTradeNo,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var request = api.QueryPay(outTradeNo);
        // The legacy status endpoint is read-only. Closing the Windows dialog
        // can stop waiting for it without holding the membership service open.
        var result = await (Global.DeviceType == DeviceType.Win ? request.WaitAsync(token) : request).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return result;
    }
}

public interface IWMAlipayAppLauncher
{
    Task<WMAlipayAppLaunchResult> LaunchAsync(
        string orderInfo,
        CancellationToken token = default);
}

public sealed class WMClientAlipayAppLauncher(IClientInstance client) : IWMAlipayAppLauncher
{
    public Task<WMAlipayAppLaunchResult> LaunchAsync(
        string orderInfo,
        CancellationToken token = default) =>
        client.LaunchAlipayAppAsync(orderInfo, token);
}

public interface IWMMembershipPaymentClock
{
    DateTime UtcNow { get; }
    Task DelayAsync(TimeSpan delay, CancellationToken token);
}

public sealed class WMSystemMembershipPaymentClock : IWMMembershipPaymentClock
{
    public DateTime UtcNow => DateTime.UtcNow;
    public Task DelayAsync(TimeSpan delay, CancellationToken token) => Task.Delay(delay, token);
}
