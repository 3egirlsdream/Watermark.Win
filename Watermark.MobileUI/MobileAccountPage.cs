using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>The original mobile account page. The shared account service owns all credential and server changes.</summary>
public sealed class MobileAccountPage:UserControl,IMobileNavigationGuard,IMobileSafeAreaAware,IMobileAsyncPage
{

    private readonly IWMAccountService accounts;
    private readonly IWMExternalActionService external;
    private readonly MobilePageNavigator shell;
    private readonly TimeProvider clock;
    private readonly CancellationTokenSource lifetime=new();
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    private readonly StackPanel page=new(){Spacing=22,MaxWidth=560,HorizontalAlignment=HorizontalAlignment.Stretch};
    private readonly StackPanel body=new(){Spacing=15};
    private readonly Border card;
    private readonly TextBox accountInput=Field("邮箱"),display=Field("展示名称"),password=Field("密码",secret:true),oldPassword=Field("当前密码",secret:true),confirmPassword=Field("确认密码",secret:true),code=Field("验证码");
    private readonly CheckBox agreement=new(),deleteConfirmed=new(){Content="我确认永久删除当前账号",FontSize=11.2};
    private readonly TextBlock validation=MobileVisuals.Text("",11.52,MobileVisuals.Brush("#A13A44"));
    private readonly Button submit,sendCode;
    private readonly List<Control> fields=[];
    private readonly List<Button> commands=[];
    private DateTimeOffset codeAvailableAt;
    private MobileConfirmation? confirmation;
    private bool busy,disposed;
    private Thickness safe;
    public NativeAccountMode Mode{get;private set;}
    public bool IsBusy=>busy;
    public int CountdownSeconds=>Math.Max(0,(int)Math.Ceiling((codeAvailableAt-clock.GetUtcNow()).TotalSeconds));
    public Task PendingAction{get;private set;}=Task.CompletedTask;
    public Task PendingDisposal{get;private set;}=Task.CompletedTask;
    public event Action<string,bool>? Notice;
    public MobileAccountPage(IWMAccountService accounts,IWMExternalActionService external,MobilePageNavigator shell,NativeAccountMode mode=NativeAccountMode.Login,TimeProvider? clock=null)
    {
        this.accounts=accounts;this.external=external;this.shell=shell;this.clock=clock??TimeProvider.System;TopLevel.SetAutoSafeAreaPadding(this,false);Focusable=true;
        submit=MobileApplicationForms.Action("登录","登录",MobileVisuals.CtaDark,Brushes.White);submit.MinHeight=50;submit.CornerRadius=new(25);submit.Click+=(_,_)=>PendingAction=SubmitAsync();
        sendCode=MobileApplicationForms.Action("发送验证码","发送验证码",MobileVisuals.PrimarySoft,MobileVisuals.PrimaryText);sendCode.Height=sendCode.MinHeight=48;sendCode.CornerRadius=new(14);sendCode.Click+=(_,_)=>PendingAction=SendCodeAsync();
        card=MobileApplicationForms.Card(body,20);page.Children.Add(new Border());page.Children.Add(card);
        Content=MobileScrollPhysics.Attach(new ScrollViewer{Content=page,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden});
        accountInput.Text=accounts.State.IsAuthenticated?accounts.State.UserName??"":"";
        validation.TextWrapping=TextWrapping.Wrap;timer.Tick+=(_,_)=>RefreshCountdown();SizeChanged+=(_,_)=>Resize();AttachedToVisualTree+=(_,_)=>{RefreshCountdown();Resize();};
        KeyDown+=(_,e)=>{if(e.Key==Key.Enter&&!e.Handled){e.Handled=true;PendingAction=SubmitAsync();}};SetMode(mode);
    }
    public void SetMode(NativeAccountMode mode)
    {
        if(disposed||busy||!Enum.IsDefined(mode))return;
        foreach(var field in new Control[]{accountInput,display,password,oldPassword,confirmPassword,code,sendCode,agreement,deleteConfirmed,validation,submit})if(field.Parent is Panel panel)panel.Children.Remove(field);
        Mode=mode;ClearSecrets();agreement.IsChecked=deleteConfirmed.IsChecked=false;validation.IsVisible=false;fields.Clear();commands.Clear();body.Children.Clear();
        var title=mode switch{NativeAccountMode.Register=>"注册账号",NativeAccountMode.Recover=>"找回密码",NativeAccountMode.ChangePassword=>"修改密码",NativeAccountMode.Delete=>"删除账号",_=>"登录"};
        page.Children[0]=MobileApplicationForms.Header(shell,title,"ACCOUNT");
        var icon=mode switch{NativeAccountMode.Register=>"user-plus",NativeAccountMode.Recover=>"lock-key-open",NativeAccountMode.ChangePassword=>"password",NativeAccountMode.Delete=>"user-minus",_=>"sign-in"};
        body.Children.Add(Gallery.MobileGalleryUi.AppleIconTile(icon,mode==NativeAccountMode.Delete?MobileVisuals.Red:MobileVisuals.Primary,size:48,iconSize:23,radius:13));
        var description=MobileVisuals.Text(mode switch{NativeAccountMode.Register=>"创建账号后同步会员、收藏和市场权益。",NativeAccountMode.Recover=>"验证邮箱后设置新密码。",NativeAccountMode.ChangePassword=>"修改成功后会更新本机登录凭据。",NativeAccountMode.Delete=>"该操作将永久删除云端账号。",_=>"登录后继续刚才的操作。"},14,MobileVisuals.Muted);description.TextWrapping=TextWrapping.Wrap;description.Margin=new(0,0,0,4);body.Children.Add(description);
        var login = mode == NativeAccountMode.Login;
        var accountLabel = login ? "账号或邮箱" : "邮箱";
        accountInput.Watermark = login ? "请输入账号或邮箱" : "name@example.com";
        AutomationProperties.SetName(accountInput, accountLabel);
        AddField(accountLabel, accountInput);
        if(mode==NativeAccountMode.Register)AddField("展示名称",display);if(mode==NativeAccountMode.ChangePassword)AddField("当前密码",oldPassword);
        AddField(mode is NativeAccountMode.Login or NativeAccountMode.Delete?"密码":"新密码",password);
        if(mode is NativeAccountMode.Register or NativeAccountMode.Recover or NativeAccountMode.ChangePassword)AddField("确认密码",confirmPassword);
        if(mode is NativeAccountMode.Register or NativeAccountMode.Recover or NativeAccountMode.Delete){var row=new Grid{ColumnDefinitions=new("*,112"),ColumnSpacing=8};row.Children.Add(code);Grid.SetColumn(sendCode,1);row.Children.Add(sendCode);AddField("验证码",row);}
        if(mode==NativeAccountMode.Register)
        {
            var links=new WrapPanel();links.Children.Add(MobileVisuals.Text("我已阅读并同意",11.2));Link(links,"用户协议",()=>OpenUrlAsync("http://thankful.top/protocol"));links.Children.Add(MobileVisuals.Text("和",11.2));Link(links,"隐私协议",()=>OpenUrlAsync("https://thankful.top/private"));agreement.Content=links;AutomationProperties.SetName(agreement,"同意用户协议和隐私协议");body.Children.Add(agreement);fields.Add(agreement);
        }
        if(mode==NativeAccountMode.Delete)
        {
            var danger=new StackPanel{Spacing=4};danger.Children.Add(MobileVisuals.Text("删除账号不可恢复",11.2,MobileVisuals.Brush("#9B2F3A"),FontWeight.Bold));var warning=MobileVisuals.Text("模板、会话等本机文件不会自动删除，但云端账号和会员信息将被永久删除。",11.2,MobileVisuals.Brush("#9B2F3A"));warning.TextWrapping=TextWrapping.Wrap;danger.Children.Add(warning);body.Children.Add(new Border{Child=danger,Background=MobileVisuals.Brush("#FFF1F2"),Padding=new(12),CornerRadius=new(12)});body.Children.Add(deleteConfirmed);fields.Add(deleteConfirmed);AutomationProperties.SetName(deleteConfirmed,"确认永久删除账号");
        }
        body.Children.Add(validation);body.Children.Add(submit);
        if(mode==NativeAccountMode.Login){var links=new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=10};var register=Link(links,"注册账号",()=>SwitchAsync(NativeAccountMode.Register));var recover=Link(links,"忘记密码",()=>SwitchAsync(NativeAccountMode.Recover));Grid.SetColumn(recover,1);register.MinHeight=recover.MinHeight=44;register.CornerRadius=recover.CornerRadius=new(12);register.Background=recover.Background=MobileVisuals.PrimarySoft;body.Children.Add(links);}
        RefreshBusy();Resize();
    }
    private Task SwitchAsync(NativeAccountMode mode){SetMode(mode);return Task.CompletedTask;}
    private void AddField(string title,Control field){body.Children.Add(new StackPanel{Spacing=6,Children={MobileVisuals.Text(title,12.5,MobileVisuals.Secondary,FontWeight.SemiBold),field}});fields.Add(field);}
    private static TextBox Field(string name,bool secret=false)
    {var input=new TextBox{PasswordChar=secret?'●':'\0',Height=50,MinHeight=50,FontSize=15,Padding=new(14,0),BorderThickness=new(0),CornerRadius=new(12),VerticalContentAlignment=VerticalAlignment.Center};MobileVisuals.BindToken(input,TemplatedControl.BackgroundProperty,"SurfaceMutedBrush");input.BorderBrush=Brushes.Transparent;AutomationProperties.SetName(input,name);return input;}
    private Button Link(Panel panel,string title,Func<Task> action){var button=MobileApplicationForms.Action(title,title,foreground:MobileVisuals.PrimaryText);button.MinHeight=24;button.Padding=new(2,0);button.Click+=(_,_)=>{if(!busy&&!disposed)PendingAction=action();};commands.Add(button);panel.Children.Add(button);return button;}
    private async Task OpenUrlAsync(string url){try{await external.OpenUrlAsync(url);}catch(Exception ex){Report(ex.Message,true);}}
    private void Invalid(string message){validation.Text=message;validation.IsVisible=true;}
    private void Report(string message,bool error=false){if(disposed)return;shell.ShowToast(message,error);Notice?.Invoke(message,error);}
    public void RefreshCountdown(){if(disposed)return;sendCode.Content=MobileVisuals.Text(CountdownSeconds>0?$"{CountdownSeconds}s":"发送验证码",11.52,MobileVisuals.PrimaryText,FontWeight.Bold);sendCode.IsEnabled=!busy&&CountdownSeconds==0;if(CountdownSeconds==0)timer.Stop();}
    private void RefreshBusy(){foreach(var field in fields)field.IsEnabled=!busy;foreach(var command in commands)command.IsEnabled=!busy;submit.IsEnabled=!busy;var label=busy?"正在处理…":Mode switch{NativeAccountMode.Register=>"注册并登录",NativeAccountMode.Recover=>"重置密码",NativeAccountMode.ChangePassword=>"修改密码",NativeAccountMode.Delete=>"永久删除账号",_=>"登录"};submit.Content=MobileVisuals.Text(label,15,Brushes.White,FontWeight.SemiBold);AutomationProperties.SetName(submit,label);submit.Background=Mode==NativeAccountMode.Delete?MobileVisuals.Red:MobileVisuals.CtaDark;RefreshCountdown();if(!busy)MobileApplicationForms.RestoreFocus(this,shell,lifetime.Token);}
    public Task SubmitAsync(){if(disposed||busy)return Task.CompletedTask;PendingAction=SubmitCoreAsync();return PendingAction;}
    private async Task SubmitCoreAsync()
    {
        validation.IsVisible=false;
        var accountName = accountInput.Text ?? "";
        var enteredPassword = password.Text ?? "";
        if (Mode == NativeAccountMode.Login)
        {
            if (WMAccountService.ValidateLoginCredentials(accountName, enteredPassword) is { } loginError)
            {
                Invalid(loginError);
                return;
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(accountName) || string.IsNullOrWhiteSpace(enteredPassword))
            {
                Invalid("请输入邮箱和密码。");
                return;
            }
            if (WMAccountService.ValidateEmailAndPassword(accountName, enteredPassword) is { } credentialsError)
            {
                Invalid(credentialsError);
                return;
            }
        }
        if(Mode is NativeAccountMode.Register or NativeAccountMode.Recover or NativeAccountMode.ChangePassword&&password.Text!=confirmPassword.Text){Invalid("两次输入的密码不一致。");return;}
        if(Mode==NativeAccountMode.Register&&agreement.IsChecked!=true){Invalid("请先同意用户协议和隐私协议。");return;}
        if(Mode==NativeAccountMode.Register&&string.IsNullOrWhiteSpace(display.Text)){Invalid("请输入展示名称。");return;}
        if(Mode is NativeAccountMode.Register or NativeAccountMode.Recover or NativeAccountMode.Delete&&string.IsNullOrWhiteSpace(code.Text)){Invalid("请输入验证码。");return;}
        if(Mode==NativeAccountMode.ChangePassword&&string.IsNullOrWhiteSpace(oldPassword.Text)){Invalid("请输入当前密码。");return;}
        if(Mode==NativeAccountMode.Delete&&deleteConfirmed.IsChecked!=true){Invalid("请确认永久删除账号。");return;}
        busy=true;RefreshBusy();
        try
        {
            if(Mode==NativeAccountMode.Delete){using var prompt=MobileApplicationForms.Confirm(shell,"确认删除","删除后账号无法恢复，确认继续？","永久删除");confirmation=prompt;if(!await prompt.Result||disposed)return;confirmation=null;}
            var result = Mode switch
            {
                NativeAccountMode.Register => await accounts.RegisterAsync(new(accountName, display.Text ?? "", enteredPassword, code.Text ?? ""), lifetime.Token),
                NativeAccountMode.Recover => await accounts.RecoverPasswordAsync(new(accountName, enteredPassword, code.Text ?? ""), lifetime.Token),
                NativeAccountMode.ChangePassword => await accounts.ChangePasswordAsync(new(accountName, oldPassword.Text ?? "", enteredPassword), lifetime.Token),
                NativeAccountMode.Delete => await accounts.DeleteAccountAsync(new(accountName, enteredPassword, code.Text ?? ""), lifetime.Token),
                _ => await accounts.LoginAsync(new(accountName, enteredPassword), lifetime.Token)
            };
            if(disposed||lifetime.IsCancellationRequested)return;
            if(!result.Succeeded){Report(result.Message??"操作失败，请稍后重试。",true);return;}
            busy=false;var recovery=Mode==NativeAccountMode.Recover;ClearSecrets();if(recovery)SetMode(NativeAccountMode.Login);Report(result.Message??"操作成功。");if(!recovery&&ReferenceEquals(shell.CurrentPage,this))await shell.BackAsync();
        }
        catch(OperationCanceledException){}catch(Exception ex){Report(ex.Message,true);}finally{confirmation=null;busy=false;if(!disposed)RefreshBusy();}
    }
    public Task SendCodeAsync(){if(disposed||busy||CountdownSeconds>0)return Task.CompletedTask;PendingAction=SendCodeCoreAsync();return PendingAction;}
    private async Task SendCodeCoreAsync()
    {
        var email = accountInput.Text ?? "";
        if(!WMAccountService.IsEmail(email)){Invalid("邮箱格式不正确。");return;}busy=true;validation.IsVisible=false;RefreshBusy();
        try{var result=await accounts.SendVerificationCodeAsync(email,lifetime.Token);if(disposed||lifetime.IsCancellationRequested)return;if(result.Succeeded){codeAvailableAt=clock.GetUtcNow().AddSeconds(60);timer.Start();}Report(result.Message??(result.Succeeded?"验证码已发送。":"验证码发送失败。"),!result.Succeeded);}
        catch(OperationCanceledException){}catch(Exception ex){Report(ex.Message,true);}finally{busy=false;if(!disposed)RefreshBusy();}
    }
    private void ClearSecrets()=>password.Text=oldPassword.Text=confirmPassword.Text=code.Text="";
    public Task<bool> CanLeaveAsync()=>Task.FromResult(!busy);
    public void ApplySafeArea(Thickness padding){safe=padding;Resize();}
    private void Resize(){var wide=MobileViewport.Width(this)>=720;page.Margin=new(Math.Max(wide?32:18,safe.Left),Math.Max(wide?54:22,safe.Top),Math.Max(wide?32:18,safe.Right),Math.Max(wide?100:48,safe.Bottom));card.Padding=new(wide?30:22);}
    public void Dispose(){if(disposed)return;disposed=true;lifetime.Cancel();confirmation?.Dispose();timer.Stop();ClearSecrets();PendingDisposal=DrainAsync();async Task DrainAsync(){try{await PendingAction;}finally{ClearSecrets();lifetime.Dispose();}}}
}
