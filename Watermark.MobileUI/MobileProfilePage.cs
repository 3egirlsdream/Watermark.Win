using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Watermark.Avalonia;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

public enum MobileProfileDestination{Membership,Resources,Diagnostics,Admin,Privacy}

/// <summary>Retained original profile root. Services and secondary-page factories belong to the application.</summary>
public sealed class MobileProfilePage:UserControl,IMobileSafeAreaAware,IMobileAsyncPage
{
    private readonly IWMAccountService accounts;
    private readonly IWMAppSettingsService settings;
    private readonly IWMAdminDashboardService admin;
    private readonly MobileMaintenanceActions maintenance;
    private readonly MobileShell shell;
    private readonly Func<MobileProfileDestination,Control> pageFactory;
    private readonly IWMMembershipService membershipService;
    private readonly IWMHostCapabilities capabilities;
    private readonly NativeDiagnosticsServices diagnostics;
    private readonly IWMResourceLibraryService resources;
    private readonly IWMHapticFeedback? haptic;
    private readonly IWMSystemBackDispatcher? back;
    private readonly NativeMarketImageCache avatars;
    private readonly CancellationTokenSource lifetime=new();
    private readonly StackPanel page=new();
    private readonly Grid identity=new(){ColumnDefinitions=new("56,*,Auto"),ColumnSpacing=12,MinHeight=58,Margin=new(14)};
    private readonly HashSet<Task> avatarOperations=[];
    private readonly StackPanel identityText=new(){Spacing=4,VerticalAlignment=VerticalAlignment.Center};
    private readonly Image avatar=new(){Stretch=Stretch.UniformToFill};
    private readonly Control avatarFallback=MobileVisuals.Icon("user",24,MobileVisuals.Primary);
    private readonly Button membership;
    private readonly TextBlock cacheDescription=MobileVisuals.Text("计算中…",10.24,MobileVisuals.Muted),updateDescription=MobileVisuals.Text("",10.24,MobileVisuals.Muted),updateTitle=MobileVisuals.Text("检查更新",12.48,weight:FontWeight.SemiBold),version=MobileVisuals.Text("",10.24,MobileVisuals.Muted);
    private readonly ProgressBar updateProgress=new(){Minimum=0,Maximum=100,Height=3,Margin=new(0,8,0,0)};
    private readonly Button cacheButton,updateButton,adminButton;
    private Thickness safe;
    private bool disposed,started;
    private long avatarVersion;
    private string? avatarUrl;
    public Task PendingLoad{get;private set;}=Task.CompletedTask;
    public Task PendingAction{get;private set;}=Task.CompletedTask;
    public Task PendingAvatar{get;private set;}=Task.CompletedTask;
    public Task PendingDisposal{get;private set;}=Task.CompletedTask;
    public event Func<Task>? ResourceLibraryChanged;
    private bool Current=>!disposed&&ReferenceEquals(shell.CurrentPage,this);
    public MobileProfilePage(IWMAccountService accounts,IWMAppSettingsService settings,IWMAdminDashboardService admin,MobileMaintenanceActions maintenance,MobileShell shell,Func<MobileProfileDestination,Control> pageFactory,IWMMembershipService membershipService,IWMHostCapabilities capabilities,NativeDiagnosticsServices diagnostics,IWMResourceLibraryService resourceLibrary,IWMHapticFeedback? haptic=null,IWMSystemBackDispatcher? back=null,Func<string,CancellationToken,Task<Bitmap?>>? avatarLoader=null)
    {
        this.accounts=accounts;this.settings=settings;this.admin=admin;this.maintenance=maintenance;this.shell=shell;this.pageFactory=pageFactory;this.membershipService=membershipService;this.capabilities=capabilities;this.diagnostics=diagnostics;this.resources=resourceLibrary;this.haptic=haptic;this.back=back;avatars=new(avatarLoader);TopLevel.SetAutoSafeAreaPadding(this,false);
        Background=MobileVisuals.Page;Focusable=true;var heading=new StackPanel{Margin=new(4,5,4,17),Spacing=3};heading.Children.Add(MobileVisuals.Text("账户与应用",10.08,MobileVisuals.Primary,FontWeight.ExtraBold));heading.Children.Add(MobileVisuals.Text("我的",27.2,weight:FontWeight.Bold));page.Children.Add(heading);
        var avatarGrid=new Grid();avatarGrid.Children.Add(avatarFallback);avatarGrid.Children.Add(avatar);AutomationProperties.SetAutomationId(avatar,"profile-avatar");identity.Children.Add(new Border{Child=avatarGrid,Width=56,Height=56,CornerRadius=new(17),ClipToBounds=true,Background=new LinearGradientBrush{StartPoint=new(0,0,RelativeUnit.Relative),EndPoint=new(1,1,RelativeUnit.Relative),GradientStops={new(global::Avalonia.Media.Color.Parse("#E8F1FF"),0),new(global::Avalonia.Media.Color.Parse("#D7E7FF"),1)}}});Grid.SetColumn(identityText,1);identity.Children.Add(identityText);var identityCard=MobileApplicationForms.Card(identity,16);AutomationProperties.SetAutomationId(identityCard,"profile-identity");page.Children.Add(identityCard);
        var memberBody=new Grid{ColumnDefinitions=new("42,*,24"),ColumnSpacing=12};memberBody.Children.Add(new MobileMembershipMark(compact:true));var copy=new StackPanel{Spacing=4,VerticalAlignment=VerticalAlignment.Center};copy.Children.Add(MobileVisuals.Text("解锁轻影会员",13.12,Brushes.White,FontWeight.Bold));copy.Children.Add(MobileVisuals.Text("批量处理、更多模板与创作者权益",9.92,MobileVisuals.Brush("#A3B0C5")));Grid.SetColumn(copy,1);memberBody.Children.Add(copy);var arrow=MobileVisuals.Icon("arrow-right",24,MobileVisuals.Brush("#FFE2A2"));Grid.SetColumn(arrow,2);memberBody.Children.Add(arrow);
        membership=MobileApplicationForms.Action("解锁轻影会员","");membership.Content=memberBody;membership.Background=new LinearGradientBrush{GradientStops={new(global::Avalonia.Media.Color.Parse("#111A2C"),0),new(global::Avalonia.Media.Color.Parse("#293D5D"),1)}};membership.MinHeight=76;membership.Padding=new(14,12);membership.CornerRadius=new(16);membership.Margin=new(0,12,0,0);membership.HorizontalContentAlignment=HorizontalAlignment.Stretch;membership.Click+=(_,_)=>OpenDestination(MobileProfileDestination.Membership);page.Children.Add(membership);
        Group("资源管理");var resources=new StackPanel();resources.Children.Add(Row("模板与收藏","管理本地、市场和收藏模板","grid-four","blue",()=>PendingAction=NavigateTemplatesAsync()));resources.Children.Add(Row("图标与字体","管理模板使用的个人素材","shapes","amber",()=>OpenDestination(MobileProfileDestination.Resources)));cacheButton=Row("缓存空间",cacheDescription,"database","green",()=>PendingAction=maintenance.ClearCacheAsync(WMCacheArea.Temporary),last:true);resources.Children.Add(cacheButton);page.Children.Add(MobileApplicationForms.Card(resources,14));
        Group("应用");var application=new StackPanel();application.Children.Add(Row("应用设置","EXIF、并发、隐私和缓存选项","gear","slate",OpenSettings));application.Children.Add(Row("诊断与日志","查看设备能力并导出脱敏日志","cpu","blue",()=>OpenDestination(MobileProfileDestination.Diagnostics)));
        updateDescription.TextWrapping=TextWrapping.Wrap;var updateCopy=new StackPanel{Spacing=3};updateCopy.Children.Add(updateTitle);updateCopy.Children.Add(updateDescription);updateCopy.Children.Add(updateProgress);updateButton=Row("检查更新",updateCopy,"arrows-clockwise","slate",()=>PendingAction=maintenance.CheckUpdateAsync(),customCopy:true);application.Children.Add(updateButton);
        adminButton=Row("运营看板","管理员数据与运营指标","squares-four","amber",()=>OpenDestination(MobileProfileDestination.Admin));application.Children.Add(adminButton);application.Children.Add(Row("帮助与反馈","使用指南、问题反馈和官网","question","slate",()=>PendingAction=maintenance.OpenUrlAsync("http://thankful.top/"),last:true,outside:true));page.Children.Add(MobileApplicationForms.Card(application,14));
        var footer=new StackPanel{Spacing=2,Margin=new(0,30,0,10),HorizontalAlignment=HorizontalAlignment.Center};footer.Children.Add(MobileVisuals.Text("轻影 Watermark",10.88,MobileVisuals.Muted));footer.Children.Add(version);page.Children.Add(footer);
        Content=new ScrollViewer{Content=page,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden};accounts.Changed+=AccountChanged;maintenance.Changed+=MaintenanceChanged;SizeChanged+=(_,_)=>Resize();AttachedToVisualTree+=(_,_)=>{Resize();PendingLoad=ActivateAsync();};Refresh();
    }
    private void Group(string text){var title=MobileVisuals.Text(text,10.56,MobileVisuals.Muted,FontWeight.Bold);title.Margin=new(5,23,5,8);page.Children.Add(title);}
    private Button Row(string title,string description,string icon,string color,Action action,bool last=false,bool outside=false)=>Row(title,MobileVisuals.Text(description,10.24,MobileVisuals.Muted),icon,color,action,last,outside);
    private Button Row(string title,Control description,string icon,string color,Action action,bool last=false,bool outside=false,bool customCopy=false)
    {
        var row=new Grid{ColumnDefinitions=new("42,*,22"),ColumnSpacing=12};var (background,foreground)=color switch{"blue"=>("#EAF2FF","#155FCF"),"amber"=>("#FFF1DF","#A85E0A"),"green"=>("#E7F5EF","#187052"),_=>("#EDF0F4","#536075")};row.Children.Add(new Border{Child=MobileVisuals.Icon(icon,24,MobileVisuals.Brush(foreground)),Width=42,Height=42,CornerRadius=new(11),Background=MobileVisuals.Brush(background)});
        Control copy=description;if(!customCopy)copy=new StackPanel{Spacing=3,VerticalAlignment=VerticalAlignment.Center,Children={MobileVisuals.Text(title,12.48,weight:FontWeight.SemiBold),description}};Grid.SetColumn(copy,1);row.Children.Add(copy);var arrow=MobileVisuals.Icon(outside?"arrow-square-out":"caret-right",24,MobileVisuals.Muted);Grid.SetColumn(arrow,2);row.Children.Add(arrow);
        var button=MobileApplicationForms.Action(title,"");button.Content=row;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.MinHeight=70;button.Padding=new(12,10);button.CornerRadius=new(0);button.BorderBrush=MobileVisuals.Divider;button.BorderThickness=new(0,0,0,last?0:1);button.Click+=(_,_)=>{if(Current)action();};return button;
    }
    public async Task ActivateAsync(){if(disposed)return;await maintenance.MeasureAsync();if(!disposed&&!started){started=true;if(maintenance.IsAndroid&&!maintenance.Updates.State.HasChecked)PendingAction=maintenance.CheckUpdateAsync(silent:true);}}
    private Task NavigateTemplatesAsync()=>shell.NavigateAsync(MobileSection.Templates);
    private void AccountChanged()=>Dispatcher.UIThread.Post(()=>{if(!disposed)Refresh();});
    private void MaintenanceChanged(){if(!disposed)RefreshMaintenance();}
    private void Refresh()
    {
        if(disposed)return;var state=accounts.State;identityText.Children.Clear();var name=MobileVisuals.Text(state.IsAuthenticated?state.DisplayName:"欢迎使用轻影",14.72,weight:FontWeight.Bold);name.TextTrimming=TextTrimming.CharacterEllipsis;identityText.Children.Add(name);var subtitle=MobileVisuals.Text(state.IsAuthenticated?state.UserName??"已登录":"登录后同步会员与收藏",10.88,MobileVisuals.Muted);subtitle.TextTrimming=TextTrimming.CharacterEllipsis;identityText.Children.Add(subtitle);
        while(identity.Children.Count>2)identity.Children.RemoveAt(2);Control action;
        if(state.IsAuthenticated)action=new Border{Child=MobileVisuals.Text(state.IsVip?"会员":"免费版",10.4,MobileVisuals.Brush(state.IsVip?"#9B5B0D":"#687386"),FontWeight.Bold),Background=MobileVisuals.Brush(state.IsVip?"#FFF2D9":"#F6F8FB"),CornerRadius=new(8),Padding=new(9,6),VerticalAlignment=VerticalAlignment.Center};
        else{var login=MobileApplicationForms.Action("登录","登录",MobileVisuals.Primary,Brushes.White);login.MinHeight=42;login.VerticalAlignment=VerticalAlignment.Center;login.CornerRadius=new(10);login.Padding=new(14,0);login.Click+=(_,_)=>OpenAccount(NativeAccountMode.Login);action=login;}
        Grid.SetColumn(action,2);identity.Children.Add(action);membership.IsVisible=!state.IsVip&&!capabilities.IsMacAppStore;adminButton.IsVisible=admin.IsAuthorized;RefreshMaintenance();
        var next=state.IsAuthenticated?state.AvatarUrl:null;var retry=next==avatarUrl&&avatar.Source is null&&PendingAvatar.IsCompleted&&!string.IsNullOrWhiteSpace(next);
        if(next!=avatarUrl||retry){if(retry)avatars.Clear();avatarUrl=next;PendingAvatar=LoadAvatarAsync(next,++avatarVersion);avatarOperations.Add(PendingAvatar);_=ObserveAvatar(PendingAvatar);}
    }
    private async Task ObserveAvatar(Task task){try{await task;}catch{}finally{avatarOperations.Remove(task);}}
    private async Task LoadAvatarAsync(string? url,long version)
    {
        avatar.Source=null;avatarFallback.IsVisible=true;avatars.SetVisibleUrls(string.IsNullOrWhiteSpace(url)?[]:[url]);if(string.IsNullOrWhiteSpace(url))return;
        try{var pixels=await avatars.GetAsync(url,lifetime.Token);if(disposed||version!=avatarVersion)return;avatar.Source=pixels;avatarFallback.IsVisible=pixels is null;}catch(OperationCanceledException){}catch{}
    }
    private void RefreshMaintenance(){cacheButton.IsEnabled=!maintenance.CacheBusy;cacheDescription.Text=maintenance.CacheBusy?"正在清理…":maintenance.CacheDescription;var state=maintenance.Updates.State;updateTitle.Text=state.IsDownloading?$"正在下载 {state.DownloadProgress}%":state.UpdateAvailable&&maintenance.IsAndroid?$"下载并安装 {state.AvailableVersion}":"检查更新";updateDescription.Text=state.Message??"点击检查当前版本";updateButton.IsEnabled=!maintenance.UpdateBusy;updateProgress.IsVisible=state.IsDownloading;updateProgress.Value=state.DownloadProgress;version.Text="版本 "+state.CurrentVersion;MobileApplicationForms.RestoreFocus(this,shell,lifetime.Token);}
    public void OpenAccount(NativeAccountMode mode){if(Current)Push(new MobileAccountPage(accounts,maintenance.External,shell,mode));}
    public void OpenSettings(){if(Current)Push(new MobileSettingsPage(accounts,settings,maintenance,shell,PushDestination,haptic,back));}
    public void OpenDestination(MobileProfileDestination destination)
    {
        if(Current)PushDestination(destination);
    }
    private void PushDestination(MobileProfileDestination destination)
    {
        if(disposed)return;if(destination==MobileProfileDestination.Admin&&!admin.IsAuthorized){shell.ShowToast("当前账号没有运营看板权限。",true);return;}
        if(destination==MobileProfileDestination.Privacy){Push(new MobilePrivacyPolicyPage(maintenance.External,()=>shell.BackAsync(),(message,error)=>shell.ShowToast(message,error)));return;}
        if(destination==MobileProfileDestination.Admin){Push(new MobileAdminDashboardPage(admin,accounts,shell));return;}
        if(destination==MobileProfileDestination.Resources){var next=new MobileResourcesPage(resources,shell);next.AssetsChanged+=()=>!disposed&&ResourceLibraryChanged is{} changed?changed():Task.CompletedTask;Push(next);return;}
        if(destination==MobileProfileDestination.Diagnostics){Push(new MobileDiagnosticsPage(diagnostics,shell));return;}
        if(destination==MobileProfileDestination.Membership)
        {
            if(capabilities.IsMacAppStore){if(Current)OpenSettings();return;}
            Push(new MobileMembershipPage(membershipService,accounts,maintenance.External,capabilities,shell));return;
        }
        try{Push(pageFactory(destination));}catch(Exception ex){shell.ShowToast(ex.Message,true);}
    }
    private void Push(Control next){if(!shell.Push(next,handlesBottomSafeArea:true)&&next is IDisposable owner)owner.Dispose();}
    public void ApplySafeArea(Thickness padding){safe=padding;Resize();}
    private void Resize(){var viewport=MobileViewport.Width(this);var wide=viewport>=720;var inset=wide?Math.Max(32,(viewport-720)/2):16;page.Margin=new(Math.Max(inset,safe.Left),Math.Max(wide?46:22,safe.Top),Math.Max(inset,safe.Right),Math.Max(wide?120:30,safe.Bottom));}
    public void Dispose(){if(disposed)return;disposed=true;accounts.Changed-=AccountChanged;maintenance.Changed-=MaintenanceChanged;lifetime.Cancel();avatar.Source=null;avatars.Dispose();PendingDisposal=DrainAsync();async Task DrainAsync(){while(avatarOperations.Count>0){try{await Task.WhenAll(avatarOperations.ToArray());}catch{}await Task.Yield();}lifetime.Dispose();}}
}
