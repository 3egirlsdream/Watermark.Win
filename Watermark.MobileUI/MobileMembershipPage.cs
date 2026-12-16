using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>The original mobile membership page; all order, launch, recovery and entitlement decisions remain in IWMMembershipService.</summary>
public sealed class MobileMembershipPage:UserControl,IMobileNavigationGuard,IMobileSafeAreaAware,IMobileAsyncPage
{

    private readonly IWMMembershipService membership;
    private readonly IWMAccountService accounts;
    private readonly IWMStoreMembership? store;
    private readonly Button? restore;
    private IReadOnlyDictionary<string,string> storePrices = new Dictionary<string,string>();
    private readonly IWMExternalActionService external;
    private readonly IWMHostCapabilities capabilities;
    private readonly MobilePageNavigator shell;
    private readonly CancellationTokenSource lifetime=new();
    private readonly HashSet<Task> operations=[];
    private readonly StackPanel page=new();
    private readonly Border frame=new(){MaxWidth=980,HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly Grid hero=new(){ColumnDefinitions=new("Auto,*"),ColumnSpacing=18};
    private readonly Border heroFrame;
    private readonly MobileMembershipMark mark=new();
    private readonly TextBlock title=MobileVisuals.Text("水印相框软件会员",32,weight:FontWeight.Bold),heroTitle=MobileVisuals.Text("",24,Brushes.White,FontWeight.Bold),status=MobileVisuals.Text("",14,MobileVisuals.Brush("#B3FFFFFF"));
    private readonly Button login,refresh,agreement;
    private readonly Grid planGrid=new(){ColumnSpacing=12,RowSpacing=12};
    private readonly StackPanel planStrip=new(){Orientation=Orientation.Horizontal,Spacing=10,AreHorizontalSnapPointsRegular=true};
    private readonly ScrollViewer planScroll;
    private readonly Border planHost=new(){Margin=new(0,24,0,0)};
    private readonly List<PlanCard> planCards=[];
    private readonly Grid benefits=new(){ColumnSpacing=12,RowSpacing=12,Margin=new(0,18)};
    private readonly TextBlock pendingMessage=MobileVisuals.Text("",12,MobileVisuals.Brush("#28764A"));
    private readonly Border pendingFrame;
    private readonly Grid header=new(){ColumnDefinitions=new("48,*"),ColumnSpacing=14};
    private readonly Button back;
    private CancellationTokenSource? context;
    private Thickness safe;
    private string? owner,orderId;
    private long contextVersion,cardVersion;
    private bool disposed,loading,purchasing,querying,retryReconcile;
    public bool IsBusy=>purchasing;
    public bool IsWorking=>loading||purchasing||querying;
    public bool IsRestricted=>store is null&&!capabilities.AllowsExternalMembershipPurchase;
    public string? OrderId=>orderId;
    public Task PendingLoad{get;private set;}=Task.CompletedTask;
    public Task PendingAction{get;private set;}=Task.CompletedTask;
    public Task PendingDisposal{get;private set;}=Task.CompletedTask;
    public event Action<string,bool>? Notice;
    public event Action? Paid;
    private bool Current=>!disposed&&ReferenceEquals(shell.CurrentPage,this);
    private sealed record PlanCard(WMMembershipPlan Plan,Border Frame,Button Button,Grid Content,Border? Badge);
    public MobileMembershipPage(IWMMembershipService membership,IWMAccountService accounts,IWMExternalActionService external,IWMHostCapabilities capabilities,MobilePageNavigator shell)
    {
        this.membership=membership;store=membership as IWMStoreMembership;this.accounts=accounts;this.external=external;this.capabilities=capabilities;this.shell=shell;Focusable=true;MobileVisuals.BindToken(this,BackgroundProperty,"WindowBackgroundBrush");TopLevel.SetAutoSafeAreaPadding(this,false);
        var backCircle=Gallery.MobileGalleryUi.FrostedSurface(MobileVisuals.Icon("caret-left",19),new CornerRadius(19),Watermark.Avalonia.Controls.FrostedGlassTone.Button,Watermark.Avalonia.Controls.FrostedShadowLevel.Button,liveBlur:false,blurSigma:14);backCircle.Width=38;backCircle.Height=38;
        back=MobileMotion.CapsuleButton(MobileVisuals.Button("返回上一页",backCircle));back.Width=back.Height=back.MinHeight=44;back.ClipToBounds=false;back.VerticalAlignment=VerticalAlignment.Center;back.Click+=async(_,_)=>await shell.BackAsync();header.Children.Add(back);
        var titles=new StackPanel{Spacing=1,VerticalAlignment=VerticalAlignment.Center};titles.Children.Add(MobileVisuals.Text("MEMBERSHIP",11,MobileVisuals.Orange,FontWeight.SemiBold));title.TextWrapping=TextWrapping.Wrap;titles.Children.Add(title);Grid.SetColumn(titles,1);header.Children.Add(titles);page.Children.Add(header);
        hero.Children.Add(mark);var heroCopy=new StackPanel{Spacing=6,VerticalAlignment=VerticalAlignment.Center};heroTitle.TextWrapping=status.TextWrapping=TextWrapping.Wrap;heroCopy.Children.Add(heroTitle);heroCopy.Children.Add(status);Grid.SetColumn(heroCopy,1);hero.Children.Add(heroCopy);
        heroFrame=new(){Child=hero,CornerRadius=new(22),BorderThickness=new(0),Background=new LinearGradientBrush{StartPoint=new(0,0,RelativeUnit.Relative),EndPoint=new(1,1,RelativeUnit.Relative),GradientStops={new(Color.Parse("#111A2C"),0),new(Color.Parse("#293D5D"),1)}},BoxShadow=new(new BoxShadow{Blur=16,OffsetY=4,Color=Color.Parse("#24111A2C")})};page.Children.Add(heroFrame);
        login=Action("登录后选择会员套餐","sign-in",()=>OpenLogin());login.Margin=new(0,24,0,0);page.Children.Add(login);
        planScroll=new(){Content=planStrip,HorizontalSnapPointsType=SnapPointsType.Mandatory,HorizontalSnapPointsAlignment=SnapPointsAlignment.Near,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};page.Children.Add(planHost);
        foreach(var (icon,name,detail) in new[]{("images","批量工作台","多素材统一应用模板和调色"),("cloud-arrow-down","市场模板","解锁更多高质量创作模板"),("speedometer","高效处理","获得更完整的批量能力")})
        {
            var content=new Grid{ColumnDefinitions=new("34,*"),RowDefinitions=new("Auto,Auto"),RowSpacing=5};content.Children.Add(MobileVisuals.Icon(icon,24,MobileVisuals.Brush("#A96E16")));var nameText=MobileVisuals.Text(name,16,weight:FontWeight.Bold);Grid.SetColumn(nameText,1);content.Children.Add(nameText);var description=MobileVisuals.Text(detail,12,MobileVisuals.Muted);description.TextWrapping=TextWrapping.Wrap;Grid.SetColumn(description,1);Grid.SetRow(description,1);content.Children.Add(description);var card=MobileApplicationForms.Card(content,16);card.Padding=new(18);benefits.Children.Add(card);
        }
        page.Children.Add(benefits);refresh=Action("刷新会员支付状态","arrows-clockwise",()=>PendingAction=RefreshPaymentAsync());refresh.Background=Brushes.White;refresh.BorderThickness=new(0);refresh.Classes.Add("mobile-shadow");SetActionText(refresh,"我已完成支付，刷新状态",MobileVisuals.PrimaryText);page.Children.Add(refresh);
        pendingMessage.TextWrapping=TextWrapping.Wrap;pendingMessage.TextAlignment=TextAlignment.Center;pendingFrame=new(){Child=pendingMessage,Background=MobileVisuals.Brush("#EDF8F2"),CornerRadius=new(12),Padding=new(16,12),Margin=new(0,18,0,0),MaxWidth=560,HorizontalAlignment=HorizontalAlignment.Stretch};page.Children.Add(pendingFrame);
        if (store is not null)
        {
            title.Text="轻影会员";
            var storeDetails=MobileVisuals.Text("订阅会自动续期。登录同一个轻影账号后，iPhone、iPad 和 Mac 可共享会员。", 13, MobileVisuals.Muted);
            storeDetails.TextWrapping=TextWrapping.Wrap;
            storeDetails.TextAlignment=TextAlignment.Center;
            page.Children.Add(storeDetails);
            restore=MobileApplicationForms.Action("恢复购买","恢复购买");
            restore.Click+=(_,_)=>PendingAction=RestoreApplePurchaseAsync();
            page.Children.Add(restore);
            var links=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center};
            AddStoreLink("管理订阅","https://apps.apple.com/account/subscriptions");
            AddStoreLink("隐私政策","https://thankful.top/private");
            page.Children.Add(links);
            void AddStoreLink(string name,string url)
            {
                var button=MobileApplicationForms.Action(name,name);
                button.Click+=(_,_)=>PendingAction=OpenLinkAsync(url);
                links.Children.Add(button);
            }
        }
        agreement=MobileApplicationForms.Action("会员服务协议",store is null?"《会员服务协议》":"《Apple 使用条款》",foreground:MobileVisuals.PrimaryText);agreement.MinHeight=16.704;agreement.FontSize=11.52;agreement.Padding=new(1,0);
        if(agreement.Content is TextBlock agreementLabel){agreementLabel.FontSize=11.52;agreementLabel.FontWeight=FontWeight.Bold;}
        agreement.Click+=(_,_)=>PendingAction=OpenAgreementAsync();
        var notice=new TextBlock{FontSize=11.52,LineHeight=16.704,Foreground=MobileVisuals.Muted,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new(12,20,12,0),Inlines=new InlineCollection{new Run("开通或续费会员即表示您已阅读并同意"),new InlineUIContainer(agreement)}};
        page.Children.Add(notice);
        frame.Child=page;Content=MobileScrollPhysics.Attach(new ScrollViewer{Content=frame,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden});accounts.Changed+=AccountChanged;SizeChanged+=(_,_)=>Resize();AttachedToVisualTree+=(_,_)=>{Resize();PendingLoad=ActivateAsync();};DetachedFromVisualTree+=(_,_)=>{if(!purchasing)CancelContext();};owner=Owner();RefreshView();
    }
    private string? Owner(){var state=accounts.State;return state.IsAuthenticated?state.UserId??"user:"+state.UserName:null;}
    private Task Run(Func<Task> action){var task=action();operations.Add(task);_=Observe(task);return task;}
    private async Task Observe(Task task){try{await task;}catch{}finally{operations.Remove(task);}}
    private void CancelContext(){contextVersion++;context?.Cancel();context?.Dispose();context=null;loading=querying=false;}
    private (long Version,CancellationToken Token,string? Owner) BeginContext(){CancelContext();context=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);return(contextVersion,context.Token,Owner());}
    private bool Matches((long Version,CancellationToken Token,string? Owner) request)=>!disposed&&!request.Token.IsCancellationRequested&&contextVersion==request.Version&&Owner()==request.Owner&&!IsRestricted;
    public Task ActivateAsync()=>Run(async()=>
    {
        if(disposed||purchasing||IsWorking)return;if(IsRestricted){await Task.Yield();if(Current)await shell.BackAsync();return;}owner=Owner();RefreshView();if(owner is null)return;
        var request=BeginContext();loading=true;RefreshBusy();
        try
        {
            if (store is not null)
            {
                var prices=await store.LoadPricesAsync(request.Token);
                if (!Matches(request)) return;
                storePrices=prices;
                retryReconcile=prices.Count<store.Plans.Count;
                if (prices.Count==0) Report("App Store 暂时没有可用套餐，可稍后重试。",true);
            }
            var result=await membership.ReconcilePendingAsync(request.Token);
            if(Matches(request)&&result is not null)Apply(result);
        }
        catch(OperationCanceledException){}catch(Exception ex){if(Matches(request)){retryReconcile=true;Report(ex.Message,true);}}
        finally{if(Matches(request)){loading=false;if(store is null)RefreshBusy();else RefreshView();}}
    });
    public Task PurchaseAsync(string planId)=>Run(async()=>
    {
        if(!Current||IsWorking||IsRestricted)return;if(!accounts.State.IsAuthenticated){OpenLogin();return;}if(!membership.Plans.Any(x=>x.Id==planId)||(store is not null&&!storePrices.ContainsKey(planId)))return;
        var request=BeginContext();purchasing=true;RefreshBusy();
        try{var result=await membership.PurchaseAsync(planId,request.Token);if(Matches(request))Apply(result);}
        catch(OperationCanceledException){}catch(Exception ex){if(Matches(request))Report(ex.Message,true);}
        finally{if(!disposed&&request.Version==contextVersion){purchasing=false;RefreshBusy();}}
    });
    public Task RefreshPaymentAsync()=>Run(async()=>
    {
        if(!Current||IsWorking||IsRestricted)return;if(string.IsNullOrWhiteSpace(orderId)){if(store is not null||retryReconcile)await ActivateAsync();return;}
        var id=orderId;var request=BeginContext();querying=true;RefreshBusy();
        try{var result=await membership.RefreshAsync(id,request.Token);if(Matches(request))Apply(result);}
        catch(OperationCanceledException){}catch(Exception ex){if(Matches(request))Report(ex.Message,true);}
        finally{if(Matches(request)){querying=false;RefreshBusy();}}
    });
    private void Apply(WMMembershipResult result)
    {
        retryReconcile=false;orderId=result.State==WMMembershipPaymentState.Pending?result.OrderId??orderId:null;
        if(result.State==WMMembershipPaymentState.Pending)pendingMessage.Text=result.Message;
        else{pendingMessage.Text="";Report(result.Message,result.State==WMMembershipPaymentState.Failed);if(result.State==WMMembershipPaymentState.Paid)Paid?.Invoke();}
        RefreshView();
    }
    private void AccountChanged()=>Dispatcher.UIThread.Post(()=>
    {
        if(disposed)return;var next=Owner();var changed=next!=owner;if(changed){CancelContext();purchasing=false;owner=next;orderId=null;pendingMessage.Text="";retryReconcile=false;}
        RefreshView();if(changed&&Current)PendingLoad=ActivateAsync();
    });
    public void OpenLogin(){if(!Current||IsWorking||IsRestricted)return;var account=new MobileAccountPage(accounts,external,shell);if(!shell.Push(account,handlesBottomSafeArea:true))account.Dispose();}
    public Task OpenAgreementAsync()=>OpenLinkAsync(store is null ? "https://thankful.top/membership-agreement" :
        "https://www.apple.com/legal/internet-services/itunes/dev/stdeula/");

    private Task OpenLinkAsync(string url)=>Run(async()=>
    {
        if(disposed||IsRestricted)return;
        try{await external.OpenUrlAsync(url);}catch(Exception ex){Report(ex.Message,true);}
    });

    private Task RestoreApplePurchaseAsync()=>Run(async()=>
    {
        if(store is null||!Current||IsWorking)return;
        if(!accounts.State.IsAuthenticated){OpenLogin();return;}
        var request=BeginContext();querying=true;RefreshBusy();
        try
        {
            await store.RestoreAsync(request.Token);
            if(Matches(request))
                Report(accounts.State.IsVip?"已同步会员权益。":"没有可恢复的 App Store 订阅。");
        }
        catch(OperationCanceledException) when(request.Token.IsCancellationRequested){}
        catch(Exception ex){if(Matches(request))Report(ex.Message,true);}
        finally{if(Matches(request)){querying=false;RefreshView();}}
    });
    private void Report(string message,bool error=false){if(disposed)return;shell.ShowToast(message,error);Notice?.Invoke(message,error);}
    private void RefreshView()
    {
        if(disposed)return;page.IsVisible=!IsRestricted;var state=accounts.State;heroTitle.Text=state.IsVip?"会员权益已生效":"让每次创作更从容";status.Text=state.IsVip?(state.ExpiresAt is null?"感谢你的支持。":$"有效期至 {state.ExpiresAt:yyyy-MM-dd}"):"模板、批量和高质量导出能力，都在同一工作台中。";
        login.IsVisible=!state.IsAuthenticated;planHost.IsVisible=state.IsAuthenticated;BuildPlans();RefreshBusy();Resize();
    }
    private void BuildPlans()
    {
        cardVersion++;foreach(var card in planCards){if(card.Frame.Parent is Panel parent)parent.Children.Remove(card.Frame);}planCards.Clear();var version=cardVersion;
        foreach(var plan in IsRestricted?Array.Empty<WMMembershipPlan>():membership.Plans)
        {
            var copy=new StackPanel{Spacing=5,HorizontalAlignment=HorizontalAlignment.Center};var name=MobileVisuals.Text(plan.Name,16,weight:FontWeight.Bold);name.HorizontalAlignment=HorizontalAlignment.Center;copy.Children.Add(name);var description=MobileVisuals.Text(plan.Description,13.33,MobileVisuals.Muted);description.TextWrapping=TextWrapping.Wrap;description.TextAlignment=TextAlignment.Center;copy.Children.Add(description);
            var layout=new Grid{RowDefinitions=new("*,Auto"),RowSpacing=8};layout.Children.Add(copy);var displayPrice=store is null?$"¥{plan.Price:0.##}":storePrices.TryGetValue(plan.Id,out var value)?$"{value} / {StorePeriod(plan.Id)}":"暂不可用";var price=MobileVisuals.Text(displayPrice,21.6,MobileVisuals.Brush("#9A6414"),FontWeight.Bold);price.HorizontalAlignment=HorizontalAlignment.Center;Grid.SetRow(price,1);layout.Children.Add(price);
            var content=new Grid();content.Children.Add(layout);Border? badge=null;if(plan.Recommended){badge=new(){Child=MobileVisuals.Text("推荐",10.4,Brushes.White,FontWeight.ExtraBold),Background=MobileVisuals.Brush("#DBA34B"),CornerRadius=new(0,14,0,14),Padding=new(11,5),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top};content.Children.Add(badge);}
            var button=MobileApplicationForms.Action("会员套餐 "+plan.Name,"");button.Content=content;button.Background=Brushes.White;button.BorderThickness=new(0);button.CornerRadius=new(16);button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Click+=(_,_)=>{if(version==cardVersion)PendingAction=PurchaseAsync(plan.Id);};
            var border=new Border{Child=button,CornerRadius=new(16),BoxShadow=plan.Recommended?new(new BoxShadow{Blur=12,OffsetY=2,Color=Color.Parse("#30DBA34B")}):Gallery.MobileGalleryUi.AppleCardShadow};planCards.Add(new(plan,border,button,content,badge));
        }
    }
    private void RefreshBusy()
    {
        foreach(var card in planCards)card.Button.IsEnabled=!IsWorking&&(store is null||storePrices.ContainsKey(card.Plan.Id));login.IsEnabled=!IsWorking;refresh.IsEnabled=!IsWorking;refresh.IsVisible=!IsRestricted&&(orderId is not null||retryReconcile||(store is not null&&accounts.State.IsAuthenticated&&storePrices.Count<store.Plans.Count));pendingFrame.IsVisible=!IsRestricted&&(store is not null||orderId is not null)&&!string.IsNullOrWhiteSpace(pendingMessage.Text);back.IsEnabled=!purchasing;
        if(restore is not null)restore.IsEnabled=!IsWorking;
        SetActionText(refresh,store is not null?"重新加载 App Store 价格":retryReconcile&&orderId is null?"重新检查会员状态":"我已完成支付，刷新状态",MobileVisuals.PrimaryText);if(!IsWorking)MobileApplicationForms.RestoreFocus(this,shell,lifetime.Token);
    }
    private static string StorePeriod(string plan)=>plan switch{"month"=>"月","quarter"=>"季度","year"=>"年",_=>""};
    private Button Action(string name,string icon,Action action)
    {
        var body=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};body.Children.Add(MobileVisuals.Icon(icon,24,Brushes.White));body.Children.Add(MobileVisuals.Text(name,16,Brushes.White,FontWeight.SemiBold));var button=MobileApplicationForms.Action(name,"");button.Content=body;button.Background=MobileVisuals.CtaDark;button.Padding=new(22,0);button.MinHeight=48;button.CornerRadius=new(24);button.HorizontalAlignment=HorizontalAlignment.Center;button.Click+=(_,_)=>{if(Current)action();};return button;
    }
    private static void SetActionText(Button button,string text,IBrush color){if(button.Content is StackPanel row){if(row.Children[0] is Control icon)global::Avalonia.Controls.Documents.TextElement.SetForeground(icon,color);if(row.Children[1] is TextBlock label){label.Text=text;label.Foreground=color;}}}
    public Task<bool> CanLeaveAsync()=>Task.FromResult(!purchasing);
    public void ApplySafeArea(Thickness padding){safe=padding;Resize();}
    private void Resize()
    {
        var width=MobileViewport.Width(this);var phone=width<720;var horizontal=Math.Clamp(width*.04,18,48);frame.Padding=new(Math.Max(horizontal,safe.Left),Math.Max(phone?16:Math.Clamp(width*.04,22,52),safe.Top),Math.Max(horizontal,safe.Right),Math.Max(100,safe.Bottom));title.FontSize=Math.Clamp(width*.04,25.6,36);header.Margin=new(0,0,0,phone?12:24);heroFrame.Padding=new(phone?16:Math.Clamp(width*.05,24,42));hero.ColumnSpacing=phone?12:18;mark.SetPresentation(false,phone);heroTitle.FontSize=phone?17.28:Math.Clamp(width*.04,20.8,32);status.FontSize=phone?11.52:16;
        var target=phone?(Control)planScroll:planGrid;
        if(!ReferenceEquals(planHost.Child,target)){planHost.Child=null;planGrid.Children.Clear();planStrip.Children.Clear();planHost.Child=target;}
        planHost.Margin=phone?new(-18,12,-18,0):new(0,24,0,0);planStrip.Margin=new(18,2,18,12);planGrid.ColumnDefinitions=new("*,*,*");planGrid.RowDefinitions=new(string.Join(',',Enumerable.Repeat("Auto",Math.Max(1,(planCards.Count+2)/3))));
        var phoneCardWidth = planCards.Count switch
        {
            <= 1 => Math.Max(180, width - horizontal * 2),
            2 => Math.Max(148, Math.Floor((width - horizontal * 2 - 10) / 2)),
            _ => Math.Clamp(width * .46, 152, 220)
        };
        for(var i=0;i<planCards.Count;i++){var card=planCards[i];if(card.Frame.Parent is Panel parent&&!ReferenceEquals(parent,phone?planStrip:planGrid))parent.Children.Remove(card.Frame);var host=phone?(Panel)planStrip:planGrid;if(!host.Children.Contains(card.Frame))host.Children.Add(card.Frame);card.Frame.Width=phone?phoneCardWidth:double.NaN;card.Button.MinHeight=phone?116:160;card.Button.Padding=phone?new(14,17):new(16,24);card.Content.MinHeight=card.Button.MinHeight-card.Button.Padding.Top-card.Button.Padding.Bottom-card.Button.BorderThickness.Top-card.Button.BorderThickness.Bottom;if(card.Badge is{} badge)badge.Margin=new(0,-card.Button.Padding.Top-1,-card.Button.Padding.Right-1,0);Grid.SetColumn(card.Frame,i%3);Grid.SetRow(card.Frame,i/3);}
        benefits.ColumnDefinitions=new(phone?"*":"*,*,*");benefits.RowDefinitions=new(phone?"Auto,Auto,Auto":"Auto");for(var i=0;i<benefits.Children.Count;i++){Grid.SetColumn(benefits.Children[i],phone?0:i);Grid.SetRow(benefits.Children[i],phone?i:0);if(benefits.Children[i] is Border card){card.Padding=new(phone?14:18);if(card.Child is Grid body){body.ColumnDefinitions=new(phone?"34,*":"*");body.RowDefinitions=new(phone?"Auto,Auto":"Auto,Auto,Auto");for(var j=0;j<body.Children.Count;j++){Grid.SetColumn(body.Children[j],phone&&j>0?1:0);Grid.SetRow(body.Children[j],phone?(j==2?1:0):j);}}}
    }
    }
    public void Dispose(){if(disposed)return;disposed=true;accounts.Changed-=AccountChanged;lifetime.Cancel();CancelContext();PendingDisposal=DrainAsync();async Task DrainAsync(){while(operations.Count>0){try{await Task.WhenAll(operations.ToArray());}catch{}await Task.Yield();}lifetime.Dispose();}}
}
