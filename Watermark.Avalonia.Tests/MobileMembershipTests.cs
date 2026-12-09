using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileProfileAccountTests
{
    private static async Task<MobileMembershipPage> OpenMember(Fixture f,bool authenticated=true)
    {
        if(authenticated)f.Accounts.Set(SignedIn());
        f.Hub.NavigateSettings(MobileProfileDestination.Membership);
        var page=Assert.IsType<MobileMembershipPage>(f.Shell.CurrentPage);await page.PendingLoad;f.Window.UpdateLayout();return page;
    }
    private static WMMembershipResult Result(WMMembershipPaymentState state,string? order="ORDER")=>new(state,state==WMMembershipPaymentState.Pending?"等待支付宝支付。":"支付结果已更新。",order,"https://checkout.example.test");
    private static TaskCompletionSource<T> Pending<T>()=>new(TaskCreationOptions.RunContinuationsAsynchronously);

    [AvaloniaFact]
    public async Task Membership_AppStoreOnlyShowsApplePricesAndRestoresWithoutOpeningAnExternalCheckout()
    {
        var store = new MobileAppleStore();
        await using var f = await Fixture.CreateAsync(store: store);
        var page = await OpenMember(f);
        var choices = page.GetVisualDescendants().OfType<Button>()
            .Where(b => AutomationProperties.GetName(b)?.StartsWith("会员套餐 ") == true).ToArray();
        Assert.False(page.IsRestricted);
        Assert.Single(choices, b => b.IsEnabled);
        Assert.Contains(page.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "HK$8 / 月");

        await page.PurchaseAsync("year");
        await page.PurchaseAsync("month");
        Assert.Equal("month", store.Purchased);
        var restore = page.GetVisualDescendants().OfType<Button>()
            .Single(b => AutomationProperties.GetName(b) == "恢复购买");
        restore.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        await page.PendingAction;
        Assert.True(store.Restored);
        Assert.Empty(f.External.Opened);
        Assert.Empty(f.Members.Purchases);
    }

    private sealed class MobileAppleStore : IWMStoreMembership
    {
        public IReadOnlyList<WMMembershipPlan> Plans => WMMembershipService.StandardPlans;
        public DateTimeOffset? Expiry => null;
        public string? Purchased { get; private set; }
        public bool Restored { get; private set; }
        public Task<IReadOnlyDictionary<string,string>> LoadPricesAsync(CancellationToken token) =>
            Task.FromResult<IReadOnlyDictionary<string,string>>(new Dictionary<string,string> { ["month"] = "HK$8" });
        public Task<WMMembershipResult> PurchaseAsync(string plan, CancellationToken token = default)
        {
            Purchased = plan;
            return Task.FromResult(new WMMembershipResult(WMMembershipPaymentState.Cancelled, "已取消购买。"));
        }
        public Task RestoreAsync(CancellationToken token)
        {
            Restored = true;
            return Task.CompletedTask;
        }
        public Task<WMMembershipResult> RefreshAsync(string orderId, CancellationToken token = default) => throw new NotSupportedException();
        public Task<WMMembershipResult?> ReconcilePendingAsync(CancellationToken token = default) => Task.FromResult<WMMembershipResult?>(null);
    }

    [AvaloniaTheory]
    [InlineData(320,700,true)]
    [InlineData(393,870,true)]
    [InlineData(932,430,false)]
    [InlineData(1100,900,false)]
    public async Task Membership_PreservesOriginalCarouselWideGridAndCenteredControls(int width,int height,bool phone)
    {
        await using var f=await Fixture.CreateAsync(width,height);var page=await OpenMember(f);var plans=page.GetVisualDescendants().OfType<Button>().Where(x=>AutomationProperties.GetName(x)?.StartsWith("会员套餐 ")==true).ToArray();Assert.Equal(3,plans.Length);
        Assert.All(plans,x=>{Assert.Equal(phone?116:160,x.MinHeight);Assert.Equal(VerticalAlignment.Center,x.VerticalContentAlignment);});
        if(phone){var strip=page.GetVisualDescendants().OfType<StackPanel>().Single(x=>x.Orientation==Orientation.Horizontal&&x.Children.OfType<Border>().Count()==3);Assert.All(strip.Children,x=>Assert.Equal(Math.Clamp(width*.46,152,220),x.Width));Assert.Contains(page.GetVisualDescendants().OfType<ScrollViewer>(),x=>ReferenceEquals(x.Content,strip)&&x.HorizontalScrollBarVisibility==ScrollBarVisibility.Hidden&&x.HorizontalSnapPointsType==SnapPointsType.Mandatory);Assert.Equal(strip.Children[1].Bounds.X-strip.Children[0].Bounds.X,((IScrollSnapPointsInfo)strip).GetRegularSnapPoints(Orientation.Horizontal,SnapPointsAlignment.Near,out _));}
        else{var grid=page.GetVisualDescendants().OfType<Grid>().Single(x=>x.Children.OfType<Border>().Any(b=>b.Child==plans[0]));Assert.Equal(3,grid.ColumnDefinitions.Count);Assert.Equal(0,Grid.GetRow((Control)plans[2].Parent!));Assert.True(plans[2].TranslatePoint(new Point(plans[2].Bounds.Width,0),f.Window)!.Value.X<=width);}
        var mark=Assert.Single(page.GetVisualDescendants().OfType<MobileMembershipMark>());Assert.Equal(phone?48:64,mark.Bounds.Width);Assert.Contains("¥28",Texts(page));Assert.Contains("批量工作台",Texts(page));Assert.Empty(f.Window.OwnedWindows);Assert.Equal(1,f.Members.Recoveries);
        Assert.All(page.GetVisualDescendants().OfType<Button>(),x=>Assert.Equal(VerticalAlignment.Center,x.VerticalContentAlignment));
        var badge=(Border)page.GetVisualDescendants().OfType<TextBlock>().Single(x=>x.Text=="推荐").Parent!;var badgeTop=badge.TranslatePoint(default,plans[0])!.Value;Assert.InRange(badgeTop.Y,-1,3);Assert.InRange(badgeTop.X+badge.Bounds.Width-plans[0].Bounds.Width,-3,1);
        if(width==320){var agreement=Button(page,"会员服务协议");Assert.InRange(agreement.TranslatePoint(new Point(agreement.Bounds.Width/2,0),f.Window)!.Value.X,width/2d-1,width/2d+1);}
    }
    [AvaloniaFact]
    public async Task Membership_ProfileAndSettingsOpenConcretePageAndReturnToCaller()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenMember(f);Assert.True(await f.Shell.BackAsync());await page.PendingDisposal;Assert.Same(f.Menu,f.Shell.CurrentPage);
        f.Hub.OpenSettings();var settings=Assert.IsType<MobileSettingsPage>(f.Shell.CurrentPage);await settings.PendingLoad;Click(settings,"会员与权益");page=Assert.IsType<MobileMembershipPage>(f.Shell.CurrentPage);await page.PendingLoad;Assert.Equal(2,f.Shell.NavigationDepth);Assert.True(await f.Shell.BackAsync());await page.PendingDisposal;Assert.Same(settings,f.Shell.CurrentPage);
    }
    [AvaloniaFact]
    public async Task Membership_AnonymousLoginUsesAccountFormAndReturnsToPlans()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenMember(f,false);Assert.Equal(0,f.Members.Recoveries);Assert.True(Button(page,"登录后选择会员套餐").IsVisible);Assert.Empty(f.Members.Purchases);
        Click(page,"登录后选择会员套餐");var login=Assert.IsType<MobileAccountPage>(f.Shell.CurrentPage);Fill(login,NativeAccountMode.Login);f.Accounts.Request=(_,_)=>{f.Accounts.Set(SignedIn());return Task.FromResult(new WMAccountResult(true,"登录完成"));};await login.SubmitAsync();await login.PendingDisposal;Assert.Same(page,f.Shell.CurrentPage);await page.PendingLoad;Assert.False(Button(page,"登录后选择会员套餐").IsVisible);Assert.Equal(1,f.Members.Recoveries);
    }
    [AvaloniaFact]
    public async Task Membership_ServiceDefinedExtraPlanIsRenderedAndPurchasedByExactId()
    {
        await using var f=await Fixture.CreateAsync();f.Members.Plans=[new("special","测试会员",.01m,"1 分钟")];var page=await OpenMember(f);Assert.Contains("¥0.01",Texts(page));Click(page,"会员套餐 测试会员");await page.PendingAction;Assert.Equal("special",Assert.Single(f.Members.Purchases));Assert.Equal("ORDER",page.OrderId);Assert.Empty(f.External.Opened);
    }
    [AvaloniaFact]
    public async Task Membership_PurchaseIsSingleFlightAndBlocksBackUntilItsResult()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenMember(f);var pending=Pending<WMMembershipResult>();f.Members.Buy=(_,_)=>pending.Task;var button=Button(page,"会员套餐 年度会员");button.Focus();var buying=page.PurchaseAsync("year");await page.PurchaseAsync("year");Assert.Single(f.Members.Purchases);Assert.False(button.IsEnabled);Assert.False(await f.Shell.BackAsync());Assert.True(page.IsBusy);
        pending.SetResult(Result(WMMembershipPaymentState.Pending));await buying;Assert.False(page.IsBusy);Assert.True(Button(page,"刷新会员支付状态").IsVisible);Assert.Empty(f.External.Opened);Assert.True(await f.Shell.BackAsync());await page.PendingDisposal;
    }
    [AvaloniaFact]
    public async Task Membership_PendingOrderUsesManualRefreshAndDoesNotOpenCheckoutTwice()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenMember(f);await page.PurchaseAsync("year");await Task.Delay(35);Assert.Empty(f.Members.Queries);Assert.Equal("ORDER",page.OrderId);Assert.Contains("请在支付宝中完成支付。",Texts(page));Assert.Empty(f.External.Opened);
        var pending=Pending<WMMembershipResult>();f.Members.Query=(_,_)=>pending.Task;var refreshing=page.RefreshPaymentAsync();await page.RefreshPaymentAsync();Assert.Equal("ORDER",Assert.Single(f.Members.Queries));pending.SetResult(Result(WMMembershipPaymentState.Pending));await refreshing;Assert.Equal("ORDER",page.OrderId);Assert.Empty(f.External.Opened);
    }
    [AvaloniaTheory]
    [InlineData(WMMembershipPaymentState.Paid,false)]
    [InlineData(WMMembershipPaymentState.Cancelled,false)]
    [InlineData(WMMembershipPaymentState.Failed,true)]
    public async Task Membership_TerminalResultUsesOneToastAndKeepsOriginalPage(WMMembershipPaymentState state,bool error)
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenMember(f);await page.PurchaseAsync("year");var notices=new List<(string,bool)>();var paid=0;page.Notice+=(text,isError)=>notices.Add((text,isError));page.Paid+=()=>paid++;f.Members.Query=(_,_)=>Task.FromResult(Result(state));await page.RefreshPaymentAsync();Assert.Equal(("支付结果已更新。",error),Assert.Single(notices));Assert.Equal(state==WMMembershipPaymentState.Paid?1:0,paid);Assert.Null(page.OrderId);Assert.False(Button(page,"刷新会员支付状态").IsVisible);Assert.Same(page,f.Shell.CurrentPage);Assert.DoesNotContain("支付结果已更新。",Texts(page));
    }
    [AvaloniaFact]
    public async Task Membership_RecoveredPendingOrderCanRefreshWithoutCreatingAnotherPayment()
    {
        await using var f=await Fixture.CreateAsync();f.Members.Recover=_=>Task.FromResult<WMMembershipResult?>(Result(WMMembershipPaymentState.Pending,"RECOVERED"));var page=await OpenMember(f);Assert.Equal("RECOVERED",page.OrderId);Assert.Empty(f.Members.Purchases);await page.RefreshPaymentAsync();Assert.Equal("RECOVERED",Assert.Single(f.Members.Queries));
    }
    [AvaloniaFact]
    public async Task Membership_FailedRecoveryOffersRetryAndDoesNotRequireAnotherPurchase()
    {
        await using var f=await Fixture.CreateAsync();f.Members.Recover=_=>Task.FromException<WMMembershipResult?>(new IOException("离线"));var page=await OpenMember(f);Assert.Contains("重新检查会员状态",Texts(page));Assert.True(Button(page,"刷新会员支付状态").IsEnabled);f.Members.Recover=_=>Task.FromResult<WMMembershipResult?>(Result(WMMembershipPaymentState.Pending));await page.RefreshPaymentAsync();Assert.Equal(2,f.Members.Recoveries);Assert.Equal("ORDER",page.OrderId);Assert.Empty(f.Members.Purchases);
    }
    [AvaloniaFact]
    public async Task Membership_FailedRefreshPreservesPendingOrderAndAllowsRetry()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenMember(f);await page.PurchaseAsync("year");var notices=new List<(string,bool)>();page.Notice+=(text,error)=>notices.Add((text,error));f.Members.Query=(_,_)=>Task.FromException<WMMembershipResult>(new IOException("查询离线"));await page.RefreshPaymentAsync();Assert.Equal("ORDER",page.OrderId);Assert.Equal(("查询离线",true),Assert.Single(notices));Assert.True(Button(page,"刷新会员支付状态").IsEnabled);f.Members.Query=(_,_)=>Task.FromResult(Result(WMMembershipPaymentState.Paid));await page.RefreshPaymentAsync();Assert.Null(page.OrderId);
    }
    [AvaloniaFact]
    public async Task Membership_SameAccountEntitlementEventDoesNotInvalidatePaidPurchase()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenMember(f);var paid=0;page.Paid+=()=>paid++;f.Members.Buy=async(_,token)=>{f.Accounts.Set(SignedIn(vip:true));await Task.Delay(15,token);return Result(WMMembershipPaymentState.Paid);};await page.PurchaseAsync("year");Assert.Equal(1,paid);Assert.Contains("会员权益已生效",Texts(page));Assert.False(page.IsWorking);
    }
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Membership_AccountChangeCancelsOldOrderAndRejectsLateResult(bool query)
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenMember(f);var pending=Pending<WMMembershipResult>();if(query){await page.PurchaseAsync("year");f.Members.Query=(_,_)=>pending.Task;}else f.Members.Buy=(_,_)=>pending.Task;
        var paid=0;page.Paid+=()=>paid++;var work=query?page.RefreshPaymentAsync():page.PurchaseAsync("year");var oldToken=query?f.Members.QueryToken:f.Members.PurchaseToken;f.Accounts.Set(SignedIn() with{UserId="OTHER"});await Until(()=>oldToken.IsCancellationRequested);pending.SetResult(Result(WMMembershipPaymentState.Paid));await work;await page.PendingLoad;Assert.Null(page.OrderId);Assert.Equal(0,paid);Assert.False(page.IsWorking);Assert.Equal(2,f.Members.Recoveries);
    }
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Membership_DisposalCancelsReadAndWaitsForLateResultWithoutNotice(bool query)
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenMember(f);var pending=Pending<WMMembershipResult?>();Task work;CancellationToken token;
        if(query){await page.PurchaseAsync("year");f.Members.Query=async(_,_)=> (await pending.Task)!;work=page.RefreshPaymentAsync();token=f.Members.QueryToken;}else{f.Members.Recover=_=>pending.Task;work=page.ActivateAsync();token=f.Members.RecoveryToken;}
        var notices=0;page.Notice+=(_,_)=>notices++;Assert.True(await f.Shell.BackAsync());Assert.True(token.IsCancellationRequested);Assert.False(page.PendingDisposal.IsCompleted);pending.SetResult(Result(WMMembershipPaymentState.Paid));await work;await page.PendingDisposal;Assert.Equal(0,notices);Assert.Same(f.Menu,f.Shell.CurrentPage);
    }
    [AvaloniaFact]
    public async Task Membership_ClosedPurchaseCancelsAndRejectsItsLatePaidNotification()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenMember(f);var pending=Pending<WMMembershipResult>();f.Members.Buy=(_,_)=>pending.Task;var paid=0;page.Paid+=()=>paid++;var buying=page.PurchaseAsync("year");page.Dispose();Assert.True(f.Members.PurchaseToken.IsCancellationRequested);Assert.False(page.PendingDisposal.IsCompleted);pending.SetResult(Result(WMMembershipPaymentState.Paid));await buying;await page.PendingDisposal;Assert.Equal(0,paid);
    }
    [AvaloniaFact]
    public async Task Membership_StalePlanButtonCannotPurchaseAfterAccountRefresh()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenMember(f);var stale=Button(page,"会员套餐 年度会员");f.Accounts.Notify();await Until(()=>!ReferenceEquals(stale,Button(page,"会员套餐 年度会员")));stale.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));Assert.Empty(f.Members.Purchases);await page.PurchaseAsync("unknown");Assert.Empty(f.Members.Purchases);
    }
    [AvaloniaFact]
    public async Task Membership_MacAppStorePolicyHidesPurchaseAndRoutesBackWithoutServiceCalls()
    {
        await using var f=await Fixture.CreateAsync();f.Capabilities.IsMacAppStore=true;f.Accounts.Notify();f.Hub.NavigateSettings(MobileProfileDestination.Membership);Assert.IsType<MobileSettingsPage>(f.Shell.CurrentPage);Assert.True(await f.Shell.BackAsync());
        var page=new MobileMembershipPage(f.Members,f.Accounts,f.External,f.Capabilities,f.Shell);Assert.True(f.Shell.Push(page));await page.PendingLoad;Assert.Same(f.Menu,f.Shell.CurrentPage);await page.PendingDisposal;Assert.Empty(f.Members.Purchases);Assert.Empty(f.Members.Queries);Assert.Equal(0,f.Members.Recoveries);Assert.Empty(f.External.Opened);
    }
    [AvaloniaFact]
    public async Task Membership_AgreementUsesExistingUrlAndPurchaseResultRestoresEscapeFocus()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenMember(f);await page.OpenAgreementAsync();Assert.Equal("https://thankful.top/membership-agreement",Assert.Single(f.External.Opened));var button=Button(page,"会员套餐 年度会员");button.Focus();Click(page,"会员套餐 年度会员");await page.PendingAction;await Until(()=>page.IsFocused);page.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});await Until(()=>ReferenceEquals(f.Shell.CurrentPage,f.Menu));await page.PendingDisposal;
    }
}
