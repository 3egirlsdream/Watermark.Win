using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Studios;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI;

public enum MobileProfileDestination { Membership, Resources, Diagnostics, Admin, Privacy }

/// <summary>The single mobile management and settings page. Management destinations and preferences live on the same level.</summary>
public sealed class MobileSettingsPage:UserControl,IMobileNavigationGuard,IMobileSafeAreaAware,IMobileAsyncPage,IMobileTransitionAware
{
    private readonly MobileGalleryShell gallery;
    private readonly MobileApplicationServices services;
    private readonly MobileExportPreferencesStore exportPreferences;
    private readonly string cacheDir;
    private readonly MobilePageNavigator navigation;
    private readonly MobileMaintenanceActions maintenance;
    private readonly WMSystemBackDispatcher back=new();
    private readonly CancellationTokenSource lifetime=new();
    private readonly MobileTaskGroup work=new();
    private readonly Grid cards=new(){ColumnSpacing=14,RowSpacing=14};
    private readonly StackPanel accountBody=new(),resourcesBody=new(),storageBody=new(),updateBody=new(),privacyBody=new();
    private readonly ToggleSwitch enhanced=new(){OnContent=null,OffContent=null};
    private readonly MobileNumericField threads;
    private readonly TextBlock loading=MobileVisuals.Text("正在加载设置…",13,MobileVisuals.Muted);
    private Button save=null!;
    private readonly TextBlock saveLabel=MobileVisuals.Text("保存处理设置",15,MobileVisuals.Primary,FontWeight.SemiBold);
    private readonly Button retry=MobileApplicationForms.Action("重试加载设置","重新加载",MobileVisuals.PrimarySoft,MobileVisuals.Primary);
    private readonly TextBlock limit=MobileVisuals.Text("",12,MobileVisuals.Muted);
    private WMAppSettingsState? draft;
    private MobileConfirmation? confirmation;
    private Thickness safe;
    private bool disposed,busy,started,saving,measured,transitionSettled=!MobileMotion.ShouldAnimatePages;
    private TaskCompletionSource<bool>? transitionSettledTcs;
    private long loadVersion;
    private Border? menuTopBar;
    private Control? menuRoot;
    public bool IsBusy=>busy;
    public Task PendingLoad{get;private set;}=Task.CompletedTask;
    public Task PendingAction{get;private set;}=Task.CompletedTask;
    public Task PendingDisposal{get;private set;}=Task.CompletedTask;
    public MobilePageNavigator Navigation=>navigation;
    public MobileMaintenanceActions Maintenance=>maintenance;
    internal MobileOverlayHost Dialogs=>navigation.Dialogs;
    private bool Current=>!disposed&&ReferenceEquals(navigation.CurrentPage,menuRoot);
    private bool OffersMembership=>services.Membership is IWMStoreMembership||services.Capabilities.AllowsExternalMembershipPurchase;

    public MobileSettingsPage(MobileGalleryShell gallery,MobileApplicationServices services,MobileExportPreferencesStore exportPreferences,string cacheDir)
    {
        this.gallery=gallery;this.services=services;this.exportPreferences=exportPreferences;this.cacheDir=cacheDir;
        TopLevel.SetAutoSafeAreaPadding(this,false);MobileVisuals.BindToken(this,BackgroundProperty,"WindowBackgroundBrush");Focusable=true;
        threads=new(services.Haptic,back){Label="最大处理线程",ShowLabel=false,Minimum=1,Maximum=1,Step=1,Value=1};
        navigation=new(CreateContent(),back);
        MobileVisuals.BindToken(navigation,BackgroundProperty,"WindowBackgroundBrush");
        maintenance=new(services.Cache,services.Updates,services.External,navigation,services.IsAndroid,services.StagingCache);
        services.Accounts.Changed+=AccountChanged;
        maintenance.Changed+=MaintenanceChanged;
        maintenance.CacheCleared+=OnCacheCleared;
        navigation.Changed+=UpdateChrome;
        AttachedToVisualTree+=(_,_)=>{EnsureLoadStarted();if(!MobileMotion.ShouldAnimatePages)OnPageTransitionSettled();};
        SizeChanged+=(_,_)=>Resize();
        Content=navigation;
        resourcesBody.Children.Add(HubRow("模板库","管理本地模板、模板市场与收藏","squares-four",AmberSoft,AmberText,OpenTemplates));
        resourcesBody.Children.Add(HubRow("个人图标与字体","自定义相机 Logo 图标与字体库","text-aa",AppleGreenSoft,AppleGreen,OpenResources));
        RenderAccount();RenderMaintenance();loading.IsVisible=false;cards.IsVisible=false;
    }

    private void EnsureLoadStarted()
    {
        if(disposed||started)return;
        started=true;
        PendingLoad=LoadAsync();
    }

    public void OnPageTransitionSettled()
    {
        if(disposed)return;
        transitionSettled=true;
        transitionSettledTcs?.TrySetResult(true);
        EnsureLoadStarted();
        if(!measured&&draft is not null){measured=true;_=maintenance.MeasureAsync();}
    }

    private Control CreateContent()
    {
        var topBar=new Border{BorderThickness=new(0),VerticalAlignment=VerticalAlignment.Top,ZIndex=2};
        menuTopBar=topBar;ApplyScrollGlassBar(topBar,scrolled:false);
        var backBtn=ChromeCircleButton("返回图库","caret-left",()=>_=gallery.RunAsync(async()=>await gallery.PopPageAsync()),scrolled:false);
        var backCircle=backBtn.Content as Border;
        var headerTitle=Text("设置",18,true);headerTitle.HorizontalAlignment=HorizontalAlignment.Center;
        var headerBar=Bar(backBtn,headerTitle,new Border{Width=36},54);
        headerBar.Margin=new Thickness(14,0,14,0);topBar.Child=headerBar;

        cards.Children.Add(Card("账号与会员","user-gear",MobileVisuals.Indigo,accountBody));
        var processing=new StackPanel();
        var toggle=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=12};toggle.Children.Add(Copy("增强EXIF解析","尝试读取厂商扩展元数据"));Grid.SetColumn(enhanced,1);toggle.Children.Add(enhanced);processing.Children.Add(Line(toggle,60));AutomationProperties.SetName(enhanced,"增强EXIF解析");
        var numeric=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=12};var description=new StackPanel{Spacing=2,VerticalAlignment=VerticalAlignment.Center};description.Children.Add(MobileVisuals.Text("最大处理线程",15,weight:FontWeight.Medium));description.Children.Add(limit);numeric.Children.Add(description);
        Grid.SetColumn(threads,1);numeric.Children.Add(threads);processing.Children.Add(Line(numeric,60));
        save=Row("保存处理设置","floppy-disk",()=>PendingAction=SaveAsync(),primary:true,label:saveLabel);processing.Children.Add(save);
        cards.Children.Add(Card("处理设置","sliders-horizontal",MobileVisuals.Primary,processing));
        var resourceBody=new StackPanel();resourceBody.Children.Add(resourcesBody);resourceBody.Children.Add(storageBody);
        cards.Children.Add(Card("资源与维护","shapes",MobileVisuals.Green,resourceBody));
        cards.Children.Add(Card("版本与诊断","arrows-clockwise",MobileVisuals.Orange,updateBody));
        privacyBody.Children.Add(Row("用户协议","arrow-square-out",()=>PendingAction=maintenance.OpenUrlAsync("http://thankful.top/protocol")));
        privacyBody.Children.Add(Row("隐私协议","caret-right",()=>Navigate(MobileProfileDestination.Privacy)));
        privacyBody.Children.Add(Row("交流群：836325187","copy",()=>PendingAction=maintenance.CopyGroupAsync()));
        privacyBody.Children.Add(Row("官网与帮助","arrow-square-out",()=>PendingAction=maintenance.OpenUrlAsync("http://thankful.top/")));
        privacyBody.Children.Add(Row("撤回本地隐私授权","shield-slash",()=>PendingAction=RevokePrivacyAsync(),danger:true));
        cards.Children.Add(Card("隐私与帮助","shield-check",MobileVisuals.Purple,privacyBody));

        loading.HorizontalAlignment=HorizontalAlignment.Center;loading.VerticalAlignment=VerticalAlignment.Center;loading.MinHeight=250;
        retry.IsVisible=false;retry.HorizontalAlignment=HorizontalAlignment.Center;retry.VerticalAlignment=VerticalAlignment.Center;retry.Margin=new(0,70,0,0);retry.Padding=new(18,0);retry.CornerRadius=new(12);retry.Click+=(_,_)=>PendingLoad=LoadAsync();
        var body=new Grid{Margin=new Thickness(16,14,16,28),MaxWidth=680,HorizontalAlignment=HorizontalAlignment.Stretch};
        body.Children.Add(cards);
        var stage=new Grid{Children={body,loading,retry}};
        var scroller=Scroll(stage);
        var headerScrolled=false;
        scroller.ScrollChanged+=(_,_)=>
        {
            var scrolled=scroller.Offset.Y>12;
            if(headerScrolled==scrolled)return;
            headerScrolled=scrolled;
            ApplyScrollGlassBar(topBar,scrolled);
        };
        topBar.SizeChanged+=(_,_)=>
        {
            var topH=topBar.Bounds.Height>1?topBar.Bounds.Height:60;
            body.Margin=new Thickness(16,topH+10,16,28);
        };
        var layout=new Grid{Children={scroller,topBar}};
        layout.Focusable=true;menuRoot=layout;return layout;
    }

    public Task LoadAsync()=>Run(async()=>
    {
        if(disposed||busy)return;var version=++loadVersion;retry.IsVisible=false;var failed=false;
        try
        {
            var loadTask=services.Settings.LoadAsync(lifetime.Token);
            var wasSync=loadTask.IsCompletedSuccessfully;
            if(!loadTask.IsCompleted)
            {
                loading.Text="正在加载设置…";loading.IsVisible=true;cards.IsVisible=false;
            }
            var loaded=await loadTask;
            if(!transitionSettled&&!wasSync)
            {
                transitionSettledTcs??=new(TaskCreationOptions.RunContinuationsAsynchronously);
                using var reg=lifetime.Token.Register(()=>transitionSettledTcs.TrySetCanceled());
                await transitionSettledTcs.Task;
            }
            if(disposed||version!=loadVersion)return;
            draft=loaded;enhanced.IsChecked=loaded.EnhancedExif;threads.Maximum=Math.Max(1,loaded.MaximumAllowedThreads);threads.Value=loaded.MaximumThreads;limit.Text=$"1–{loaded.MaximumAllowedThreads}，受设备预算限制";cards.IsVisible=true;loading.IsVisible=false;
            if(transitionSettled&&!measured){measured=true;_=maintenance.MeasureAsync();}
        }
        catch(OperationCanceledException){}catch(Exception ex){if(!disposed&&version==loadVersion){failed=true;loading.Text="设置加载失败，请重试。";retry.IsVisible=true;cards.IsVisible=false;Report(ex.Message,true);}}finally{if(!disposed&&version==loadVersion)loading.IsVisible=failed;}
    });

    public Task SaveAsync()=>Run(async()=>
    {
        if(disposed||busy||draft is null)return;busy=saving=true;RefreshBusy();threads.ClosePicker();
        try{var result=await services.Settings.UpdateAsync(enhanced.IsChecked==true,(int)Math.Round(threads.Value),lifetime.Token);if(disposed||lifetime.IsCancellationRequested)return;draft=result;threads.Maximum=Math.Max(1,result.MaximumAllowedThreads);threads.Value=result.MaximumThreads;enhanced.IsChecked=result.EnhancedExif;Report("设置已保存。");}
        catch(OperationCanceledException){}catch(Exception ex){Report(ex.Message,true);}finally{busy=saving=false;if(!disposed)RefreshBusy();}
    });

    public Task SwitchAccountAsync()=>Run(async()=>
    {if(!Current||busy)return;busy=true;RefreshBusy();try{await services.Accounts.SignOutAsync();if(!Current)return;busy=false;OpenAccount(NativeAccountMode.Login);}catch(Exception ex){Report(ex.Message,true);}finally{busy=false;if(!disposed)RefreshBusy();}});

    public Task RevokePrivacyAsync()=>Run(async()=>
    {
        if(!Current||busy)return;busy=true;RefreshBusy();
        try{using var prompt=MobileApplicationForms.Confirm(navigation,"撤回隐私授权","将退出本机账号，下次进入应用需要重新确认隐私协议。继续吗？","撤回授权");confirmation=prompt;if(!await prompt.Result||disposed)return;confirmation=null;await services.Settings.RevokePrivacyConsentAsync(lifetime.Token);if(!Current)return;busy=false;await gallery.PopPageAsync();}
        catch(OperationCanceledException){}catch(Exception ex){Report(ex.Message,true);}finally{confirmation=null;busy=false;if(!disposed)RefreshBusy();}
    });

    public void OpenAccount()=>OpenAccount(NativeAccountMode.Login);
    public void OpenAccount(NativeAccountMode mode)
    {
        if(disposed)return;
        var page=new MobileAccountPage(services.Accounts,services.External,navigation,mode);
        if(!navigation.Push(page,handlesBottomSafeArea:true))page.Dispose();
    }
    public void NavigateSettings(MobileProfileDestination destination)
    {
        if(disposed)return;switch(destination)
        {
            case MobileProfileDestination.Membership:if(OffersMembership)OpenMembership();break;
            case MobileProfileDestination.Resources:OpenResources();break;
            case MobileProfileDestination.Diagnostics:OpenDiagnostics();break;
            case MobileProfileDestination.Privacy:Open(new MobilePrivacyPolicyPage(services.External,async()=>await navigation.BackAsync(),(message,error)=>navigation.ShowToast(message,error)));break;
            case MobileProfileDestination.Admin:if(!services.Admin.IsAuthorized){navigation.ShowToast("当前账号没有运营看板权限。",true);break;}Open(new MobileAdminDashboardPage(services.Admin,services.Accounts,navigation));break;
        }
    }
    private void Open(Control page){if(!navigation.Push(page,handlesBottomSafeArea:true)&&page is IDisposable disposable)disposable.Dispose();}
    private void Navigate(MobileProfileDestination destination){if(Current&&!busy)NavigateSettings(destination);}
    private void OpenResources(){var page=new MobileResourcesPage(services.Resources,navigation);page.AssetsChanged+=()=>work.Run(()=>services.Templates.Library.ForceReloadAsync(lifetime.Token));Open(page);}
    private void OpenMembership()=>Open(new MobileMembershipPage(services.Membership,services.Accounts,services.External,services.Capabilities,navigation));
    private void OpenDiagnostics()=>Open(new MobileDiagnosticsPage(services.Diagnostics,navigation));
    private void OpenTemplates()
    {
        var page=new MobileTemplatesPage(services.Templates,services.Marketplace,services.Workspace,services.Assets,services.Photos,navigation,UseTemplateAsync,services.Haptic,back,OpenPreview);
        page.LoginRequested+=OpenAccount;
        page.Notice+=(message,error)=>navigation.ShowToast(message,error);
        Open(page);
    }
    private Stream? OpenPreview(string url)=>services.OpenAssetPreview(url)??services.Workspace.Surfaces.OpenRead(url)??services.Templates.Surfaces.OpenRead(url);
    private Task UseTemplateAsync(WMCanvas canvas,IReadOnlyList<IWMPhotoImportSource> photos,CancellationToken token)=>work.Run(async()=>
    {
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token,token);linked.Token.ThrowIfCancellationRequested();
        var selection=new MobileTemplateSelection(canvas,photos);
        var context=new MobileStudioLaunchContext([],null,false,false){Template=selection};
        MobileStudioPage page=selection.IsCollage?new MobileCollageStudioPage(services,gallery,exportPreferences,cacheDir,context,linked.Token):new MobileWatermarkStudioPage(services,gallery,exportPreferences,cacheDir,context,linked.Token);
        gallery.PushPage(page);
        await page.Initialization;
    });

    private void AccountChanged()
    {
        if(disposed)return;
        if(Dispatcher.UIThread.CheckAccess())RenderAccount();
        else Dispatcher.UIThread.Post(()=>{if(!disposed)RenderAccount();});
    }
    private void MaintenanceChanged()
    {
        if(disposed)return;
        if(Dispatcher.UIThread.CheckAccess())RenderMaintenance();
        else Dispatcher.UIThread.Post(()=>{if(!disposed)RenderMaintenance();});
    }
    private void OnCacheCleared(WMCacheArea area)
    {
        if (disposed || area != WMCacheArea.MarketPreviews) return;
        if (navigation.CurrentPage is MobileTemplatesPage page) page.ResetPreviewCache();
        gallery.ResetMarketPreviewCache();
    }
    private void RenderAccount()
    {
        accountBody.Children.Clear();var state=services.Accounts.State;
        if(state.IsAuthenticated)
        {
            var copy=Copy(state.DisplayName,(state.UserName??"")+" · "+(state.IsVip?"会员":"免费版"));var badge=new Border{Child=copy,Padding=new(12),CornerRadius=new(12),Margin=new(16,0,16,8)};MobileVisuals.BindToken(badge,Border.BackgroundProperty,"SurfaceMutedBrush");accountBody.Children.Add(badge);
            if(OffersMembership)accountBody.Children.Add(Row("会员与权益","caret-right",()=>Navigate(MobileProfileDestination.Membership)));
            accountBody.Children.Add(Row("修改密码","caret-right",()=>OpenAccount(NativeAccountMode.ChangePassword)));
            accountBody.Children.Add(Row("切换账号","sign-in",()=>PendingAction=SwitchAccountAsync()));
            accountBody.Children.Add(Row("永久删除账号","caret-right",()=>OpenAccount(NativeAccountMode.Delete),danger:true));
        }
        else
        {
            var hint=Global.StoreMembershipExpiry is not null?(state.IsVip?"App Store 会员已开通":"基础版可直接使用，订阅可解锁会员权益。"):"登录后同步会员和模板权益。";
            var empty=new Grid{ColumnDefinitions=new("Auto,*"),ColumnSpacing=10};var glyph=Icon("user-circle",24,MobileVisuals.Muted);glyph.VerticalAlignment=VerticalAlignment.Center;var text=MobileVisuals.Text(hint,12.5,MobileVisuals.Secondary);text.VerticalAlignment=VerticalAlignment.Center;empty.Children.Add(glyph);Grid.SetColumn(text,1);empty.Children.Add(text);
            var card=new Border{Child=empty,Padding=new(14,13),CornerRadius=new(12),Margin=new(16,0,16,8)};MobileVisuals.BindToken(card,Border.BackgroundProperty,"SurfaceMutedBrush");accountBody.Children.Add(card);
            if(Global.StoreMembershipExpiry is not null)accountBody.Children.Add(Row("会员与权益","caret-right",()=>Navigate(MobileProfileDestination.Membership)));
            accountBody.Children.Add(Row("登录或注册账号","caret-right",()=>OpenAccount(NativeAccountMode.Login),primary:true));
        }
        RefreshBusy();RestoreFocus();
    }
    private void RenderMaintenance()
    {
        storageBody.Children.Clear();var summary=maintenance.Summary??new WMCacheSummary(0,0,0);
        foreach(var (title,area,bytes,icon) in new[]{("清理临时缓存",WMCacheArea.Temporary,summary.TemporaryBytes,"broom"),("重置市场预览",WMCacheArea.MarketPreviews,summary.MarketPreviewBytes,"arrows-clockwise"),("重置内置图标库",WMCacheArea.LogoLibrary,summary.LogoBytes,"arrows-clockwise")})
        {var button=Row(title,icon,()=>PendingAction=maintenance.ClearCacheAsync(area),MobileMaintenanceActions.FormatBytes(bytes));button.IsEnabled=!maintenance.CacheBusy;storageBody.Children.Add(button);}
        if(maintenance.HasStagingCache)
        {
            var staging=Row("清理外置暂存","broom",()=>PendingAction=maintenance.ClearStagingAsync(),maintenance.StagingDescription);
            staging.IsEnabled=!maintenance.CacheBusy;storageBody.Children.Insert(1,staging);
        }
        updateBody.Children.Clear();
        RenderUpdateSection(maintenance.Updates.State);
        updateBody.Children.Add(Row("诊断与日志","caret-right",()=>Navigate(MobileProfileDestination.Diagnostics)));
        RestoreFocus();
    }

    private void RenderUpdateSection(WMUpdateState state)
    {
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var versionTitle = MobileVisuals.Text("轻影 " + state.CurrentVersion, 15, weight: FontWeight.Medium);
        titleRow.Children.Add(versionTitle);
        if (state.UpdateAvailable && !state.IsDownloading)
        {
            var badgeLabel = MobileVisuals.Text("新版本", 11, weight: FontWeight.SemiBold);
            MobileVisuals.BindToken(badgeLabel, TextBlock.ForegroundProperty, "AccentTextBrush");
            var badge = new Border
            {
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(7, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = badgeLabel
            };
            MobileVisuals.BindToken(badge, Border.BackgroundProperty, "AccentSoftBrush");
            titleRow.Children.Add(badge);
        }

        string statusCopy;
        string statusBrushKey;
        if (state.IsDownloading)
        {
            statusCopy = state.AvailableVersion is { Length: > 0 } target ? $"正在升级至 {target}" : "新版本安装包";
            statusBrushKey = "TextMutedBrush";
        }
        else if (state.IsChecking)
        {
            statusCopy = "正在检查新版本…";
            statusBrushKey = "TextMutedBrush";
        }
        else if (state.HasError)
        {
            statusCopy = state.Message ?? "检查更新失败，请重试";
            statusBrushKey = "DangerBrush";
        }
        else if (state.UpdateAvailable && state.AvailableVersion is { Length: > 0 } available)
        {
            statusCopy = $"发现新版本 {available}";
            statusBrushKey = "AccentTextBrush";
        }
        else
        {
            statusCopy = state.Message ?? "点击检查是否有新版本";
            statusBrushKey = "TextMutedBrush";
        }

        var statusText = MobileVisuals.Text(statusCopy, 12);
        statusText.TextWrapping = TextWrapping.Wrap;
        MobileVisuals.BindToken(statusText, TextBlock.ForegroundProperty, statusBrushKey);

        var info = new StackPanel
        {
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { titleRow, statusText }
        };

        var checkLabel = MobileVisuals.Text(state.IsChecking ? "检查中…" : "检查", 13.5, weight: FontWeight.SemiBold);
        MobileVisuals.BindToken(checkLabel, TextBlock.ForegroundProperty, "AccentTextBrush");
        var check = MobileMotion.SurfaceButton(MobileVisuals.Button("检查更新", checkLabel));
        check.Classes.Remove("tool");
        check.HorizontalAlignment = HorizontalAlignment.Right;
        check.HorizontalContentAlignment = HorizontalAlignment.Center;
        check.VerticalContentAlignment = VerticalAlignment.Center;
        check.MinHeight = 34;
        check.Height = 34;
        check.CornerRadius = new CornerRadius(17);
        check.Padding = new Thickness(14, 0);
        MobileVisuals.BindToken(check, TemplatedControl.BackgroundProperty, "AccentSoftBrush");
        check.IsEnabled = !maintenance.UpdateBusy;
        check.Click += (_, _) => { if (Current) PendingAction = maintenance.CheckUpdateAsync(useAvailable: false); };

        var headerRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 12 };
        headerRow.Children.Add(info);
        Grid.SetColumn(check, 1);
        headerRow.Children.Add(check);
        updateBody.Children.Add(Line(headerRow));

        if (state.IsDownloading)
        {
            var progress = Math.Clamp(state.DownloadProgress, 0, 100);
            var cancelling = maintenance.IsCancellingUpdate;
            var downloadIcon = MobileVisuals.Icon("download-simple", 15);
            MobileVisuals.BindToken(downloadIcon, TextElement.ForegroundProperty, "AccentTextBrush");
            var progressText = MobileVisuals.Text(
                cancelling
                    ? "正在取消下载…"
                    : progress > 0 ? $"正在下载更新 {progress}%" : "正在连接更新服务器…",
                13,
                weight: FontWeight.SemiBold);
            var progressLead = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { downloadIcon, progressText }
            };

            var progressHeader = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10 };
            progressHeader.Children.Add(progressLead);
            if (maintenance.CanCancelUpdate)
            {
                var cancelLabel = MobileVisuals.Text("取消", 12, weight: FontWeight.Medium);
                MobileVisuals.BindToken(cancelLabel, TextBlock.ForegroundProperty, "TextSecondaryBrush");
                var cancel = MobileMotion.SurfaceButton(MobileVisuals.Button("取消下载", cancelLabel));
                cancel.Classes.Remove("tool");
                cancel.HorizontalAlignment = HorizontalAlignment.Right;
                cancel.HorizontalContentAlignment = HorizontalAlignment.Center;
                cancel.VerticalContentAlignment = VerticalAlignment.Center;
                cancel.MinWidth = 0;
                cancel.MinHeight = 28;
                cancel.Height = 28;
                cancel.Padding = new Thickness(10, 0);
                cancel.CornerRadius = new CornerRadius(14);
                MobileVisuals.BindToken(cancel, TemplatedControl.BackgroundProperty, "SurfaceBrush");
                cancel.Click += (_, _) => maintenance.CancelUpdateDownload();
                Grid.SetColumn(cancel, 1);
                progressHeader.Children.Add(cancel);
            }
            else if (state.AvailableVersion is { Length: > 0 } target)
            {
                var targetTag = MobileVisuals.Text("v" + target, 11.5);
                MobileVisuals.BindToken(targetTag, TextBlock.ForegroundProperty, "TextMutedBrush");
                Grid.SetColumn(targetTag, 1);
                progressHeader.Children.Add(targetTag);
            }

            var bar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = progress,
                IsIndeterminate = !cancelling && progress <= 0,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(0, 10, 0, 8)
            };
            AutomationProperties.SetName(bar, "更新下载进度");

            var helper = MobileVisuals.Text(
                maintenance.IsAndroid ? "下载完成后将自动打开系统安装程序" : "正在处理版本更新",
                11.5);
            helper.TextWrapping = TextWrapping.Wrap;
            MobileVisuals.BindToken(helper, TextBlock.ForegroundProperty, "TextMutedBrush");

            var progressBox = new Border
            {
                Margin = new Thickness(16, 4, 16, 14),
                Padding = new Thickness(14, 12),
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(0.8),
                Child = new StackPanel { Children = { progressHeader, bar, helper } }
            };
            MobileVisuals.BindToken(progressBox, Border.BackgroundProperty, "WindowBackgroundBrush");
            MobileVisuals.BindToken(progressBox, Border.BorderBrushProperty, "BorderBrush");
            updateBody.Children.Add(progressBox);
        }
        else if (state.UpdateAvailable)
        {
            var badgeIcon = MobileVisuals.Icon("rocket-launch", 18);
            MobileVisuals.BindToken(badgeIcon, TextElement.ForegroundProperty, "AccentTextBrush");
            var badgeTile = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(10),
                VerticalAlignment = VerticalAlignment.Center,
                Child = badgeIcon
            };
            MobileVisuals.BindToken(badgeTile, Border.BackgroundProperty, "AccentSoftBrush");

            var releaseTitle = MobileVisuals.Text($"轻影 {state.AvailableVersion}", 14.5, weight: FontWeight.SemiBold);
            var releaseSubtitle = MobileVisuals.Text(
                state.HasError ? "上次下载未完成，可重新尝试" : "新版本已准备就绪",
                12);
            MobileVisuals.BindToken(releaseSubtitle, TextBlock.ForegroundProperty, state.HasError ? "DangerBrush" : "TextMutedBrush");
            var releaseMeta = new StackPanel
            {
                Spacing = 2,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { releaseTitle, releaseSubtitle }
            };
            var releaseHeader = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 10 };
            releaseHeader.Children.Add(badgeTile);
            Grid.SetColumn(releaseMeta, 1);
            releaseHeader.Children.Add(releaseMeta);

            var boxBody = new StackPanel { Spacing = 0, Children = { releaseHeader } };
            if (!string.IsNullOrWhiteSpace(state.ReleaseNotes))
            {
                var notes = MobileVisuals.Text(state.ReleaseNotes.Trim(), 12.5);
                notes.TextWrapping = TextWrapping.Wrap;
                notes.LineHeight = 18.5;
                notes.MaxLines = 4;
                notes.TextTrimming = TextTrimming.CharacterEllipsis;
                notes.Margin = new Thickness(0, 10, 0, 0);
                MobileVisuals.BindToken(notes, TextBlock.ForegroundProperty, "TextSecondaryBrush");
                boxBody.Children.Add(notes);
            }

            var actionName = maintenance.IsAndroid ? $"下载并安装 {state.AvailableVersion}" : $"获取版本 {state.AvailableVersion}";
            var actionText = maintenance.IsAndroid && state.HasError ? $"重新下载 {state.AvailableVersion}" : actionName;
            var ctaInner = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    MobileVisuals.Icon(maintenance.IsAndroid ? "download-simple" : "arrow-square-out", 16, Brushes.White),
                    MobileVisuals.Text(actionText, 14, Brushes.White, FontWeight.SemiBold)
                }
            };
            var cta = MobileMotion.SurfaceButton(MobileVisuals.Button(actionName, ctaInner));
            cta.Classes.Remove("tool");
            cta.HorizontalAlignment = HorizontalAlignment.Stretch;
            cta.HorizontalContentAlignment = HorizontalAlignment.Center;
            cta.VerticalContentAlignment = VerticalAlignment.Center;
            cta.MinHeight = 42;
            cta.Height = 42;
            cta.CornerRadius = new CornerRadius(12);
            cta.Margin = new Thickness(0, 12, 0, 0);
            MobileVisuals.BindToken(cta, TemplatedControl.BackgroundProperty, "AccentBrush");
            cta.IsEnabled = !maintenance.UpdateBusy;
            cta.Click += (_, _) => { if (Current && !busy) PendingAction = maintenance.StartUpdateAsync(); };
            boxBody.Children.Add(cta);

            var releaseBox = new Border
            {
                Margin = new Thickness(16, 4, 16, 14),
                Padding = new Thickness(14, 13),
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(0.8),
                Child = boxBody
            };
            MobileVisuals.BindToken(releaseBox, Border.BackgroundProperty, "WindowBackgroundBrush");
            MobileVisuals.BindToken(releaseBox, Border.BorderBrushProperty, "BorderBrush");
            updateBody.Children.Add(releaseBox);
        }
    }
    private void RefreshBusy(){enhanced.IsEnabled=threads.IsEnabled=save.IsEnabled=!busy;saveLabel.Text=saving?"正在保存…":"保存处理设置";AutomationProperties.SetName(save,saveLabel.Text);foreach(var child in accountBody.Children)child.IsEnabled=!busy;if(!busy)RestoreFocus();}
    private void RestoreFocus()
    {
        if(menuRoot is not null)MobileApplicationForms.RestoreFocus(menuRoot,navigation,lifetime.Token);
    }
    private void Report(string message,bool error=false){if(!disposed)navigation.ShowToast(message,error);}
    public Task<bool> CanLeaveAsync(){threads.ClosePicker();return Task.FromResult(!busy);}
    public void ApplySafeArea(Thickness padding)
    {
        safe=padding;var onMenu=ReferenceEquals(navigation.CurrentPage,menuRoot);
        if(menuTopBar is not null)menuTopBar.Padding=onMenu?new(padding.Left,padding.Top,padding.Right,0):default;
        navigation.ApplySafeArea(onMenu?new Thickness(padding.Left,0,padding.Right,padding.Bottom):padding);
        Resize();
    }
    private void UpdateChrome(){ApplySafeArea(safe);gallery.UpdateAppearance();}
    private void Resize()
    {
        var wide=MobileViewport.Width(this)>=720;var columns=wide?2:1;
        cards.ColumnDefinitions=new(wide?"*,*":"*");
        cards.RowDefinitions=new(string.Join(',',Enumerable.Repeat("Auto",(cards.Children.Count+columns-1)/columns)));
        for(var i=0;i<cards.Children.Count;i++){Grid.SetColumn(cards.Children[i],i%columns);Grid.SetRow(cards.Children[i],i/columns);}
    }
    private static StackPanel Copy(string title,string description){var name=MobileVisuals.Text(title,15,weight:FontWeight.Medium);var detail=MobileVisuals.Text(description,12,MobileVisuals.Muted);name.TextWrapping=detail.TextWrapping=TextWrapping.Wrap;return new(){Spacing=2,VerticalAlignment=VerticalAlignment.Center,Children={name,detail}};}
    private static Border Line(Control content,double minimum=54){var b=new Border{Child=content,Padding=new(16,8),MinHeight=minimum,BorderThickness=new(0,0.8,0,0)};MobileVisuals.BindToken(b,Border.BorderBrushProperty,"WorkspaceDividerBrush");return b;}
    private static Border Card(string title,string icon,IBrush iconFill,StackPanel body)
    {
        var content=new StackPanel();var heading=new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Margin=new(16,12,16,10)};heading.Children.Add(AppleIconTile(icon,iconFill,size:26,iconSize:14,radius:6.5));heading.Children.Add(MobileVisuals.Text(title,13.5,MobileVisuals.Secondary,FontWeight.SemiBold));content.Children.Add(heading);content.Children.Add(body);var card=MobileApplicationForms.Card(content,16);card.VerticalAlignment=VerticalAlignment.Top;return card;
    }
    private static Button HubRow(string label,string subtitle,string icon,IBrush iconBg,IBrush iconFg,Action run)
    {
        var badge=IconBadge(icon,iconBg,iconFg,size:34,iconSize:18,radius:10);var copy=Column(2,Text(label,15.5,false),MutedText(subtitle,12));copy.VerticalAlignment=VerticalAlignment.Center;var chevron=Icon("caret-right",14);Token(chevron,TextElement.ForegroundProperty,"TextMutedBrush");var row=new Grid{ColumnDefinitions=new("34,*,16"),ColumnSpacing=12};row.Children.Add(badge);Grid.SetColumn(copy,1);row.Children.Add(copy);Grid.SetColumn(chevron,2);row.Children.Add(chevron);
        var command=MobileMotion.RowButton(Button(label,run));command.Content=row;command.HorizontalAlignment=HorizontalAlignment.Stretch;command.HorizontalContentAlignment=HorizontalAlignment.Stretch;command.MinHeight=58;command.Padding=new(14,10);command.CornerRadius=new(0);return command;
    }
    private Button Row(string title,string icon,Action action,string? subtitle=null,bool primary=false,bool danger=false,TextBlock? label=null)
    {
        var color=primary?MobileVisuals.Primary:danger?MobileVisuals.Red:null;var row=new Grid{ColumnDefinitions=new("*,20"),ColumnSpacing=12};var copy=new StackPanel{Spacing=2,VerticalAlignment=VerticalAlignment.Center};copy.Children.Add(label??MobileVisuals.Text(title,15,color,primary?FontWeight.SemiBold:FontWeight.Normal));if(subtitle is not null)copy.Children.Add(MobileVisuals.Text(subtitle,12,MobileVisuals.Muted));row.Children.Add(copy);var arrow=MobileVisuals.Icon(icon,icon=="caret-right"?14:18,color??MobileVisuals.Muted);Grid.SetColumn(arrow,1);row.Children.Add(arrow);
        var button=MobileMotion.RowButton(MobileVisuals.Button(title,row));button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.MinHeight=54;button.Padding=new(16,8);button.CornerRadius=new(0);button.BorderThickness=new(0,0.8,0,0);MobileVisuals.BindToken(button,TemplatedControl.BorderBrushProperty,"WorkspaceDividerBrush");button.Click+=(_,_)=>{if(Current&&!busy)action();};return button;
    }
    private Task Run(Func<Task> action)
    {
        if(disposed)return Task.CompletedTask;
        var task=action();
        work.Run(async()=>{try{await task;}catch{}});
        return task;
    }
    internal bool TryHandleNestedBack()=>!disposed&&back.TryDispatch();
    public Task SuspendAsync(CancellationToken ct=default)=>disposed?Task.CompletedTask:work.Run(()=>navigation.CurrentPage is MobileStudioPage editor?editor.SuspendAsync(ct):Task.CompletedTask);
    public void Dispose()
    {
        if(disposed)return;disposed=true;lifetime.Cancel();
        services.Accounts.Changed-=AccountChanged;
        maintenance.Changed-=MaintenanceChanged;
        maintenance.CacheCleared-=OnCacheCleared;
        navigation.Changed-=UpdateChrome;
        confirmation?.Dispose();threads.Dispose();
        maintenance.Dispose();navigation.Dispose();
        PendingDisposal=DrainAsync();
    }
    private async Task DrainAsync()
    {
        try{await Task.WhenAll(work.DrainAsync(),navigation.PendingDisposal,maintenance.PendingDisposal);}
        finally{lifetime.Dispose();}
    }
}
