using System.Net;
using JsonContent = System.Net.Http.Json.JsonContent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

internal static partial class WMAppleStoreAccountApi
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(12)
    };

    public static async Task<long> SyncAsync(Guid owner, IReadOnlyList<string> transactions, bool restore, CancellationToken token)
    {
        var credentials = await Global.ReadLocalAsync().WaitAsync(token).ConfigureAwait(false);
        if (!Guid.TryParse(Global.CurrentUser?.ID, out var current) || current != owner ||
            string.IsNullOrWhiteSpace(credentials.Item1) || string.IsNullOrEmpty(credentials.Item2))
            throw new InvalidOperationException("请重新登录轻影账号，然后同步会员。");

        using var body = JsonContent.Create(new SyncRequest(credentials.Item1, credentials.Item2, owner, transactions, restore),
            MembershipJson.Default.SyncRequest);
        using var response = await Http.PostAsync(APIHelper.HOST.TrimEnd('/') + "/api/AppleMembership/Sync", body, token)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Conflict)
            throw new InvalidOperationException("这笔 Apple 订阅已绑定到另一个轻影账号。");
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("请重新登录轻影账号，然后同步会员。");
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("暂时无法同步跨设备会员，请稍后重试。");
        await using var result = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(result, cancellationToken: token).ConfigureAwait(false);
        return document.RootElement.GetProperty("expiry").GetInt64();
    }

    internal sealed record SyncRequest(string User, string Pwd, Guid Account, IReadOnlyList<string> Transactions, bool Restore);

    [JsonSerializable(typeof(SyncRequest))]
    private sealed partial class MembershipJson : JsonSerializerContext;
}
