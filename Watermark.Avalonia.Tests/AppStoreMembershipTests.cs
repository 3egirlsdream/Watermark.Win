using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativePreferencesTests
{
    [AvaloniaFact]
    public async Task StoreMembership_GuestCanPurchaseRestoreAndDismissWithoutOpeningWebsite()
    {
        var store = new TestStore();
        var external = new External();
        using var form = new DesktopMembershipForm(store, new Accounts(false), external);
        var owner = new Window { Content = form };
        owner.Show();
        try
        {
            var choices = form.GetVisualDescendants().OfType<Button>().Where(b => b.Content is string).ToArray();
            Assert.Equal(3, choices.Length);
            Assert.False(choices.Single(b => ((string)b.Content!).Contains("季度")).IsEnabled);
            Click(choices.Single(b => ((string)b.Content!).Contains("HK$8")));
            Assert.Equal("month", store.Purchased);
            Click(form, "恢复购买");
            Assert.True(store.Restored);
            bool? dismissed = null;
            form.Finished += result => dismissed = result;
            Click(form, "继续使用基础版");
            Assert.False(dismissed);
            Assert.Empty(external.Opened);
        }
        finally { owner.Close(); }
        await form.PendingDisposal;
    }

    private sealed class TestStore : IWMStoreMembership
    {
        public IReadOnlyList<WMMembershipPlan> Plans => WMMembershipService.StandardPlans;
        public DateTimeOffset? Expiry => null;
        public string? Purchased;
        public bool Restored;
        public Task<IReadOnlyDictionary<string,string>> LoadPricesAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyDictionary<string,string>>(new Dictionary<string,string> { ["month"] = "HK$8", ["year"] = "HK$28" });
        public Task<WMMembershipResult> PurchaseAsync(string planId, CancellationToken token = default)
        {
            Purchased = planId;
            return Task.FromResult(new WMMembershipResult(WMMembershipPaymentState.Cancelled, "已取消购买。"));
        }
        public Task RestoreAsync(CancellationToken token) { Restored = true; return Task.CompletedTask; }
        public Task<WMMembershipResult> RefreshAsync(string orderId, CancellationToken token = default) => throw new NotSupportedException();
        public Task<WMMembershipResult?> ReconcilePendingAsync(CancellationToken token = default) => throw new NotSupportedException();
    }
}

[CollectionDefinition("Store membership global state", DisableParallelization = true)]
public sealed class StoreMembershipCollection { }

[Collection("Store membership global state")]
public sealed class StoreMembershipEntitlementTests
{
    [Fact]
    public void StoreMembership_UsesAppleExpiryForGuestAndWebsiteAccount()
    {
        var previousUser = Global.CurrentUser;
        var previousProvider = Global.StoreMembershipExpiry;
        var accounts = new WMAccountService(new APIHelper(), () => "membership-test");
        try
        {
            Global.CurrentUser = new WMLoginChildModel();
            var expiry = DateTimeOffset.UtcNow.AddHours(1);
            Global.StoreMembershipExpiry = () => expiry;
            Assert.False(accounts.State.IsAuthenticated);
            Assert.True(accounts.State.IsVip);
            Assert.Equal(expiry.LocalDateTime, accounts.State.ExpiresAt);
            Global.VipFuncPermission(() => true, "测试权益");

            Global.CurrentUser = new WMLoginChildModel { ID = "website", EXPIRE_DATE = DateTime.Now.AddDays(1) };
            expiry = DateTimeOffset.UtcNow.AddHours(-1);
            Assert.False(accounts.State.IsVip);
            Assert.Throws<Exception>(() => Global.VipFuncPermission(() => true, "测试权益"));

            Global.StoreMembershipExpiry = () => null;
            Assert.False(Global.HasVipAccess);
            Global.StoreMembershipExpiry = null;
            Assert.True(accounts.State.IsVip);
            Assert.True(Global.HasVipAccess);
        }
        finally
        {
            Global.CurrentUser = previousUser;
            Global.StoreMembershipExpiry = previousProvider;
        }
    }
}
