using Watermark.Razor.Workspace;

namespace InteractiveReference;

internal sealed class ReferenceMembership : IWMMembershipService
{
    public IReadOnlyList<WMMembershipPlan> Plans { get; } =
    [
        new("year", "年度会员", 28, "适合长期批量处理", true),
        new("quarter", "季度会员", 18, "适合阶段性创作"),
        new("month", "月度会员", 8, "轻量体验高级能力")
    ];

    public async Task<WMMembershipResult> PurchaseAsync(string planId, CancellationToken token = default)
    {
        await Task.Delay(1200, token);
        return Pending();
    }

    public Task<WMMembershipResult> RefreshAsync(string orderId, CancellationToken token = default) => Task.FromResult(Pending());
    public Task<WMMembershipResult?> ReconcilePendingAsync(CancellationToken token = default) => Task.FromResult<WMMembershipResult?>(null);
    private static WMMembershipResult Pending() =>
        new(WMMembershipPaymentState.Pending, "支付页面已打开。", "ORDER-FIXTURE", "https://pay.example.test/order");
}
