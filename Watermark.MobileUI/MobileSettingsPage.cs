using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

public enum MobileProfileDestination { Membership, Resources, Diagnostics, Admin, Privacy }

/// <summary>The five original mobile settings cards, using the same settings, account and maintenance services.</summary>
public sealed class MobileSettingsPage:UserControl,IMobileNavigationGuard,IMobileSafeAreaAware,IMobileAsyncPage
{

    private readonly IWMAccountService accounts;
    private readonly IWMAppSettingsService settings;
    private readonly MobileMaintenanceActions maintenance;
    private readonly MobilePageNavigator shell;
    private readonly Action<MobileProfileDestination> navigate;
    private readonly CancellationTokenSource lifetime=new();
    private readonly HashSet<Task> operations=[];
    private readonly StackPanel page=new(){MaxWidth=980,Spacing=20};
    private readonly Grid cards=new(){ColumnSpacing=14,RowSpacing=14};
    private readonly StackPanel accountBody=new(),storageBody=new(),updateBody=new();
    private readonly ToggleSwitch enhanced=new(){OnContent=null,OffContent=null};
    private readonly MobileNumericField threads;
    private readonly TextBlock loading=MobileVisuals.Text("正在加载设置…",13,MobileVisuals.Muted);
    private readonly Button save;
    private readonly TextBlock saveLabel=MobileVisuals.Text("保存处理设置",15,MobileVisuals.Primary,FontWeight.SemiBold);
    private readonly Button retry=MobileApplicationForms.Action("重试加载设置","重新加载",MobileVisuals.PrimarySoft,MobileVisuals.Primary);
    private readonly TextBlock limit=MobileVisuals.Text("",12,MobileVisuals.Muted);
    private WMAppSettingsState? draft;
    private MobileConfirmation? confirmation;
    private Thickness safe;
    private bool disposed,busy,started,saving;
    private readonly bool showMembershipPurchase;
    private long loadVersion;
    public bool IsBusy=>busy;
    public Task PendingLoad{get;private set;}=Task.CompletedTask;
    public Task PendingAction{get;private set;}=Task.CompletedTask;
    public Task PendingDisposal{get;private set;}=Task.CompletedTask;
    private bool Current=>!disposed&&ReferenceEquals(shell.CurrentPage,this);
    public MobileSettingsPage(IWMAccountService accounts,IWMAppSettingsService settings,MobileMaintenanceActions maintenance,MobilePageNavigator shell,Action<MobileProfileDestination> navigate,IWMHapticFeedback? haptic=null,IWMSystemBackDispatcher? back=null,bool showMembershipPurchase=true)
    {
        this.accounts=accounts;this.settings=settings;this.maintenance=maintenance;this.shell=shell;this.navigate=navigate;TopLevel.SetAutoSafeAreaPadding(this,false);MobileVisuals.BindToken(this,BackgroundProperty,"WindowBackgroundBrush");Focusable=true;
        this.showMembershipPurchase=showMembershipPurchase;
        page.Children.Add(MobileApplicationForms.Header(shell,"设置","PREFERENCES"));var stage=new Grid();stage.Children.Add(cards);stage.Children.Add(loading);loading.HorizontalAlignment=HorizontalAlignment.Center;loading.VerticalAlignment=VerticalAlignment.Center;loading.MinHeight=250;retry.IsVisible=false;retry.HorizontalAlignment=HorizontalAlignment.Center;retry.VerticalAlignment=VerticalAlignment.Center;retry.Margin=new(0,70,0,0);retry.Padding=new(18,0);retry.CornerRadius=new(12);retry.Click+=(_,_)=>PendingLoad=LoadAsync();stage.Children.Add(retry);page.Children.Add(stage);
        cards.Children.Add(Card("账号与会员","user-gear",MobileVisuals.Indigo,accountBody));
        var processing=new StackPanel();var toggle=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=12};toggle.Children.Add(Copy("增强EXIF解析","尝试读取厂商扩展元数据"));Grid.SetColumn(enhanced,1);toggle.Children.Add(enhanced);processing.Children.Add(Line(toggle,60));AutomationProperties.SetName(enhanced,"增强EXIF解析");
        var numeric=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=12};var description=new StackPanel{Spacing=2,VerticalAlignment=VerticalAlignment.Center};description.Children.Add(MobileVisuals.Text("最大处理线程",15,weight:FontWeight.Medium));description.Children.Add(limit);numeric.Children.Add(description);
        threads=new(haptic,back){Label="最大处理线程",ShowLabel=false,Minimum=1,Maximum=1,Step=1,Value=1};Grid.SetColumn(threads,1);numeric.Children.Add(threads);processing.Children.Add(Line(numeric,60));
        save=Row("保存处理设置","floppy-disk",()=>PendingAction=SaveAsync(),primary:true,label:saveLabel);processing.Children.Add(save);cards.Children.Add(Card("处理设置","sliders-horizontal",MobileVisuals.Primary,processing));
        cards.Children.Add(Card("资源与缓存","shapes",MobileVisuals.Green,storageBody));cards.Children.Add(Card("版本与诊断","arrows-clockwise",MobileVisuals.Orange,updateBody));var privacy=new StackPanel();privacy.Children.Add(Row("用户协议","arrow-square-out",()=>PendingAction=maintenance.OpenUrlAsync("http://thankful.top/protocol")));privacy.Children.Add(Row("隐私协议","caret-right",()=>Navigate(MobileProfileDestination.Privacy)));privacy.Children.Add(Row("交流群：836325187","copy",()=>PendingAction=maintenance.CopyGroupAsync()));privacy.Children.Add(Row("官网与帮助","arrow-square-out",()=>PendingAction=maintenance.OpenUrlAsync("http://thankful.top/")));privacy.Children.Add(Row("撤回本地隐私授权","shield-slash",()=>PendingAction=RevokePrivacyAsync(),danger:true));cards.Children.Add(Card("隐私与帮助","shield-check",MobileVisuals.Purple,privacy));
        Content=new ScrollViewer{Content=page,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden};accounts.Changed+=AccountChanged;maintenance.Changed+=MaintenanceChanged;SizeChanged+=(_,_)=>Resize();AttachedToVisualTree+=(_,_)=>{Resize();if(!started){started=true;PendingLoad=LoadAsync();}};RenderAccount();RenderMaintenance();cards.IsVisible=false;
    }
    private static StackPanel Copy(string title,string description)
    {var name=MobileVisuals.Text(title,15,weight:FontWeight.Medium);var detail=MobileVisuals.Text(description,12,MobileVisuals.Muted);name.TextWrapping=detail.TextWrapping=TextWrapping.Wrap;return new(){Spacing=2,VerticalAlignment=VerticalAlignment.Center,Children={name,detail}};}
    private static Border Line(Control content,double minimum=54){var b=new Border{Child=content,Padding=new(16,8),MinHeight=minimum,BorderThickness=new(0,0.8,0,0)};MobileVisuals.BindToken(b,Border.BorderBrushProperty,"WorkspaceDividerBrush");return b;}
    private static Border Card(string title,string icon,IBrush iconFill,StackPanel body)
    {
        var content=new StackPanel();var heading=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Margin=new(16,12,16,10)};heading.Children.Add(Gallery.MobileGalleryUi.AppleIconTile(icon,iconFill,size:26,iconSize:14,radius:6.5));heading.Children.Add(MobileVisuals.Text(title,13.5,MobileVisuals.Secondary,FontWeight.SemiBold));content.Children.Add(heading);content.Children.Add(body);var card=MobileApplicationForms.Card(content,16);card.VerticalAlignment=VerticalAlignment.Top;return card;
    }
    private Button Row(string title,string icon,Action action,string? subtitle=null,bool primary=false,bool danger=false,TextBlock? label=null)
    {
        var color=primary?MobileVisuals.Primary:danger?MobileVisuals.Red:null;var row=new Grid{ColumnDefinitions=new("*,20"),ColumnSpacing=12};var copy=new StackPanel{Spacing=2,VerticalAlignment=VerticalAlignment.Center};copy.Children.Add(label??MobileVisuals.Text(title,15,color,primary?FontWeight.SemiBold:FontWeight.Normal));if(subtitle is not null)copy.Children.Add(MobileVisuals.Text(subtitle,12,MobileVisuals.Muted));row.Children.Add(copy);var arrow=MobileVisuals.Icon(icon,icon=="caret-right"?14:18,color??MobileVisuals.Muted);Grid.SetColumn(arrow,1);row.Children.Add(arrow);
        var button=MobileMotion.RowButton(MobileVisuals.Button(title,row));button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.MinHeight=54;button.Padding=new(16,8);button.CornerRadius=new(0);button.BorderThickness=new(0,0.8,0,0);MobileVisuals.BindToken(button,TemplatedControl.BorderBrushProperty,"WorkspaceDividerBrush");button.Click+=(_,_)=>{if(Current&&!busy)action();};return button;
    }
    private Task Run(Func<Task> action){var task=action();operations.Add(task);_=Observe(task);return task;}
    private async Task Observe(Task task){try{await task;}catch{}finally{operations.Remove(task);}}
    public Task LoadAsync()=>Run(async()=>
    {
        if(disposed||busy)return;var version=++loadVersion;loading.Text="正在加载设置…";loading.IsVisible=true;retry.IsVisible=false;cards.IsVisible=false;var failed=false;
        try{var loaded=await settings.LoadAsync(lifetime.Token);if(disposed||version!=loadVersion)return;draft=loaded;enhanced.IsChecked=loaded.EnhancedExif;threads.Maximum=Math.Max(1,loaded.MaximumAllowedThreads);threads.Value=loaded.MaximumThreads;limit.Text=$"1–{loaded.MaximumAllowedThreads}，受设备预算限制";cards.IsVisible=true;_=maintenance.MeasureAsync();}
        catch(OperationCanceledException){}catch(Exception ex){if(!disposed&&version==loadVersion){failed=true;loading.Text="设置加载失败，请重试。";retry.IsVisible=true;Report(ex.Message,true);}}finally{if(!disposed&&version==loadVersion)loading.IsVisible=failed;}
    });
    public Task SaveAsync()=>Run(async()=>
    {
        if(disposed||busy||draft is null)return;busy=saving=true;RefreshBusy();threads.ClosePicker();
        try{var result=await settings.UpdateAsync(enhanced.IsChecked==true,(int)Math.Round(threads.Value),lifetime.Token);if(disposed||lifetime.IsCancellationRequested)return;draft=result;threads.Maximum=Math.Max(1,result.MaximumAllowedThreads);threads.Value=result.MaximumThreads;enhanced.IsChecked=result.EnhancedExif;Report("设置已保存。");}
        catch(OperationCanceledException){}catch(Exception ex){Report(ex.Message,true);}finally{busy=saving=false;if(!disposed)RefreshBusy();}
    });
    public Task SwitchAccountAsync()=>Run(async()=>
    {if(!Current||busy)return;busy=true;RefreshBusy();try{await accounts.SignOutAsync();if(!Current)return;busy=false;OpenAccount(NativeAccountMode.Login);}catch(Exception ex){Report(ex.Message,true);}finally{busy=false;if(!disposed)RefreshBusy();}});
    public Task RevokePrivacyAsync()=>Run(async()=>
    {
        if(!Current||busy)return;busy=true;RefreshBusy();
        try{using var prompt=MobileApplicationForms.Confirm(shell,"撤回隐私授权","将退出本机账号，下次进入应用需要重新确认隐私协议。继续吗？","撤回授权");confirmation=prompt;if(!await prompt.Result||disposed)return;confirmation=null;await settings.RevokePrivacyConsentAsync(lifetime.Token);if(!Current)return;busy=false;await shell.BackAsync();}
        catch(OperationCanceledException){}catch(Exception ex){Report(ex.Message,true);}finally{confirmation=null;busy=false;if(!disposed)RefreshBusy();}
    });
    private void OpenAccount(NativeAccountMode mode){if(!Current||busy)return;var account=new MobileAccountPage(accounts,maintenance.External,shell,mode);if(!shell.Push(account,handlesBottomSafeArea:true))account.Dispose();}
    private void Navigate(MobileProfileDestination destination){if(Current&&!busy)navigate(destination);}
    private void AccountChanged()=>Dispatcher.UIThread.Post(()=>{if(!disposed)RenderAccount();});
    private void MaintenanceChanged(){if(!disposed)RenderMaintenance();}
    private void RenderAccount()
    {
        accountBody.Children.Clear();var state=accounts.State;
        if(state.IsAuthenticated)
        {
            var copy=Copy(state.DisplayName,(state.UserName??"")+" · "+(state.IsVip?"会员":"免费版"));var badge=new Border{Child=copy,Padding=new(12),CornerRadius=new(12),Margin=new(16,0,16,8)};MobileVisuals.BindToken(badge,Border.BackgroundProperty,"SurfaceMutedBrush");accountBody.Children.Add(badge);
            if(showMembershipPurchase)accountBody.Children.Add(Row("会员与权益","caret-right",()=>Navigate(MobileProfileDestination.Membership)));
            accountBody.Children.Add(Row("修改密码","caret-right",()=>OpenAccount(NativeAccountMode.ChangePassword)));accountBody.Children.Add(Row("切换账号","sign-in",()=>PendingAction=SwitchAccountAsync()));accountBody.Children.Add(Row("永久删除账号","caret-right",()=>OpenAccount(NativeAccountMode.Delete),danger:true));
        }
        else accountBody.Children.Add(Row("登录或注册账号","caret-right",()=>OpenAccount(NativeAccountMode.Login)));
        RefreshBusy();RestoreFocus();
    }
    private void RenderMaintenance()
    {
        storageBody.Children.Clear();storageBody.Children.Add(Row("图标与字体","caret-right",()=>Navigate(MobileProfileDestination.Resources)));var summary=maintenance.Summary??new WMCacheSummary(0,0,0);
        foreach(var (title,area,bytes,icon) in new[]{("清理临时缓存",WMCacheArea.Temporary,summary.TemporaryBytes,"broom"),("重置市场预览",WMCacheArea.MarketPreviews,summary.MarketPreviewBytes,"arrows-clockwise"),("重置内置图标库",WMCacheArea.LogoLibrary,summary.LogoBytes,"arrows-clockwise")})
        {var button=Row(title,icon,()=>PendingAction=maintenance.ClearCacheAsync(area),MobileMaintenanceActions.FormatBytes(bytes));button.IsEnabled=!maintenance.CacheBusy;storageBody.Children.Add(button);}
        if (maintenance.HasStagingCache)
        {
            var staging = Row("清理外置暂存", "broom", () => PendingAction = maintenance.ClearStagingAsync(), maintenance.StagingDescription);
            staging.IsEnabled = !maintenance.CacheBusy;
            storageBody.Children.Insert(2, staging);
        }
        updateBody.Children.Clear();var state=maintenance.Updates.State;var info=Copy("轻影 "+state.CurrentVersion,state.Message??"点击检查是否有新版本");var check=MobileApplicationForms.Action("检查更新","检查",MobileVisuals.PrimarySoft,MobileVisuals.PrimaryText);check.MinHeight=34;check.Height=34;check.CornerRadius=new(17);check.Padding=new(14,0);check.IsEnabled=!maintenance.UpdateBusy;check.Click+=(_,_)=>{if(Current)PendingAction=maintenance.CheckUpdateAsync(useAvailable:false);};var row=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=12};row.Children.Add(info);Grid.SetColumn(check,1);row.Children.Add(check);updateBody.Children.Add(Line(row));
        if(state.IsDownloading){var progress=new StackPanel{Spacing=7,Margin=new(2,10,2,12)};progress.Children.Add(MobileVisuals.Text($"正在下载更新 {state.DownloadProgress}%",10.56,MobileVisuals.PrimaryText));progress.Children.Add(new ProgressBar{Minimum=0,Maximum=100,Value=state.DownloadProgress,IsIndeterminate=state.DownloadProgress<=0,Height=4});updateBody.Children.Add(progress);}
        if(state.UpdateAvailable){var update=Row(maintenance.IsAndroid?$"下载并安装 {state.AvailableVersion}":$"获取版本 {state.AvailableVersion}",maintenance.IsAndroid?"download-simple":"arrow-square-out",()=>PendingAction=maintenance.StartUpdateAsync(),primary:true);update.IsEnabled=!maintenance.UpdateBusy;updateBody.Children.Add(update);}
        updateBody.Children.Add(Row("诊断与日志","caret-right",()=>Navigate(MobileProfileDestination.Diagnostics)));RestoreFocus();
    }
    private void RefreshBusy(){enhanced.IsEnabled=threads.IsEnabled=save.IsEnabled=!busy;saveLabel.Text=saving?"正在保存…":"保存处理设置";AutomationProperties.SetName(save,saveLabel.Text);foreach(var child in accountBody.Children)child.IsEnabled=!busy;if(!busy)RestoreFocus();}
    private void RestoreFocus()=>MobileApplicationForms.RestoreFocus(this,shell,lifetime.Token);
    private void Report(string message,bool error=false){if(!disposed)shell.ShowToast(message,error);}
    public Task<bool> CanLeaveAsync(){threads.ClosePicker();return Task.FromResult(!busy);}
    public void ApplySafeArea(Thickness padding){safe=padding;Resize();}
    private void Resize()
    {
        var wide=MobileViewport.Width(this)>=720;page.Margin=new(Math.Max(wide?32:16,safe.Left),Math.Max(wide?48:22,safe.Top),Math.Max(wide?32:16,safe.Right),Math.Max(wide?100:48,safe.Bottom));var columns=wide?2:1;cards.ColumnDefinitions=new(wide?"*,*":"*");cards.RowDefinitions=new(string.Join(',',Enumerable.Repeat("Auto",(cards.Children.Count+columns-1)/columns)));
        for(var i=0;i<cards.Children.Count;i++){Grid.SetColumn(cards.Children[i],i%columns);Grid.SetRow(cards.Children[i],i/columns);cards.Children[i].MinHeight=Bounds.Width>=1024&&i<2?250:0;}
    }
    public void Dispose(){if(disposed)return;disposed=true;accounts.Changed-=AccountChanged;maintenance.Changed-=MaintenanceChanged;lifetime.Cancel();confirmation?.Dispose();threads.Dispose();PendingDisposal=DrainAsync();async Task DrainAsync(){while(operations.Count>0){try{await Task.WhenAll(operations.ToArray());}catch{}await Task.Yield();}lifetime.Dispose();}}
}
