using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.MobileUI.Gallery;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileProfileAccountTests
{

    [AvaloniaTheory]
    [InlineData(NativeAccountMode.Login,320)]
    [InlineData(NativeAccountMode.Register,393)]
    [InlineData(NativeAccountMode.Recover,932)]
    [InlineData(NativeAccountMode.ChangePassword,1100)]
    [InlineData(NativeAccountMode.Delete,320)]
    public async Task AccountOriginalFiveForms_UseSingleViewAndCenteredMaskedFields(NativeAccountMode mode,int width)
    {
        await using var f=await Fixture.CreateAsync(width);f.Hub.OpenAccount(mode);var page=Assert.IsType<MobileAccountPage>(f.Shell.CurrentPage);f.Window.UpdateLayout();
        Assert.All(page.GetVisualDescendants().OfType<TextBox>(),x=>{Assert.Equal(50,x.Bounds.Height);Assert.Equal(VerticalAlignment.Center,x.VerticalContentAlignment);Assert.True(x.TranslatePoint(new Point(x.Bounds.Width,0),f.Window)!.Value.X<=width);});
        Assert.Equal('●',Field(page,"密码").PasswordChar);Assert.Equal(1,f.Shell.NavigationDepth);Assert.Empty(f.Window.OwnedWindows);
        Assert.All(page.GetVisualDescendants().OfType<Button>(),x=>{Assert.Equal(VerticalAlignment.Center,x.VerticalContentAlignment);Assert.True(x.TranslatePoint(new Point(x.Bounds.Width,0),f.Window)!.Value.X<=width);});
        page.SetMode(NativeAccountMode.Login);page.SetMode(mode);Assert.True(await f.Shell.BackAsync());await page.PendingDisposal;Assert.Same(f.Menu,f.Shell.CurrentPage);
    }

    [Trait("Category", "MobileAccountLogic")]
    [AvaloniaTheory]
    [InlineData(NativeAccountMode.Login)]
    [InlineData(NativeAccountMode.Register)]
    [InlineData(NativeAccountMode.Recover)]
    [InlineData(NativeAccountMode.ChangePassword)]
    [InlineData(NativeAccountMode.Delete)]
    public async Task AccountCommands_ForwardExactRequestsAndClearSecretsOnCompletion(NativeAccountMode mode)
    {
        await using var f=await Fixture.CreateAsync();f.Hub.OpenAccount(mode);var page=Assert.IsType<MobileAccountPage>(f.Shell.CurrentPage);Fill(page,mode);
        var submitting=page.SubmitAsync();if(mode==NativeAccountMode.Delete){Assert.Equal(0,f.Accounts.Calls);Assert.Equal(1,f.Shell.Dialogs.Count);Click(f.Shell.Dialogs,"永久删除");}await submitting;
        object expected=mode switch{NativeAccountMode.Register=>new WMRegisterRequest("person@example.com","摄影师","long password","123456"),NativeAccountMode.Recover=>new WMRecoverPasswordRequest("person@example.com","long password","123456"),NativeAccountMode.ChangePassword=>new WMChangePasswordRequest("person@example.com","old password","long password"),NativeAccountMode.Delete=>new WMDeleteAccountRequest("person@example.com","long password","123456"),_=>new WMLoginRequest("person@example.com","long password")};
        Assert.Equal(expected,f.Accounts.LastRequest);Assert.Equal(1,f.Accounts.Calls);Assert.Equal("",Field(page,"密码").Text);
        if(mode==NativeAccountMode.Recover){Assert.Same(page,f.Shell.CurrentPage);Assert.Equal(NativeAccountMode.Login,page.Mode);Assert.Equal("person@example.com",Field(page,"账号或邮箱").Text);}
        else{await page.PendingDisposal;Assert.Same(f.Menu,f.Shell.CurrentPage);}
    }

    [Trait("Category", "MobileAccountLogic")]
    [AvaloniaFact]
    public async Task AccountLogin_AcceptsLegacyUsernameAndPassword_WhileRecoveryRequiresEmail()
    {
        await using var f = await Fixture.CreateAsync();
        f.Hub.OpenAccount(NativeAccountMode.Login);
        var page = Assert.IsType<MobileAccountPage>(f.Shell.CurrentPage);
        var login = Field(page, "账号或邮箱");
        Assert.Equal("请输入账号或邮箱", login.Watermark);
        await page.SubmitAsync();
        Assert.Contains("请输入账号或邮箱，并填写密码。", Texts(page));

        Click(page, "忘记密码");
        var email = Field(page, "邮箱");
        Assert.Equal("name@example.com", email.Watermark);
        email.Text = "legacy-user";
        await page.SendCodeAsync();
        Assert.Contains("邮箱格式不正确。", Texts(page));
        Field(page, "密码").Text = "long password";
        await page.SubmitAsync();
        Assert.Contains("邮箱格式不正确。", Texts(page));
        Assert.Equal(0, f.Accounts.CodeCalls);
        Assert.Equal(0, f.Accounts.Calls);

        page.SetMode(NativeAccountMode.Login);
        Field(page, "账号或邮箱").Text = "legacy-user";
        Field(page, "密码").Text = "oldpass";
        Click(page, "登录");
        await page.PendingAction;
        await page.PendingDisposal;
        Assert.Equal(new WMLoginRequest("legacy-user", "oldpass"), f.Accounts.LastRequest);
        Assert.Equal(1, f.Accounts.Calls);
        Assert.Same(f.Menu, f.Shell.CurrentPage);
    }

    [Trait("Category", "MobileAccountLogic")]
    [AvaloniaFact]
    public async Task AccountFieldValidation_RemainsInlineAndConsentLinksUseExistingDestinations()
    {
        await using var f=await Fixture.CreateAsync();f.Hub.OpenAccount(NativeAccountMode.Register);var page=(MobileAccountPage)f.Shell.CurrentPage;var notices=0;page.Notice+=(_,_)=>notices++;
        await page.SubmitAsync();Assert.Contains(Texts(page),x=>x=="请输入邮箱和密码。");Fill(page,NativeAccountMode.Register);Field(page,"确认密码").Text="different";await page.SubmitAsync();Assert.Contains(Texts(page),x=>x=="两次输入的密码不一致。");
        Field(page,"确认密码").Text="long password";page.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked=false;await page.SubmitAsync();Assert.Contains(Texts(page),x=>x=="请先同意用户协议和隐私协议。");Assert.Equal(0,f.Accounts.Calls);Assert.Equal(0,notices);
        Click(page,"用户协议");await page.PendingAction;Click(page,"隐私协议");await page.PendingAction;Assert.Equal(new[]{"http://thankful.top/protocol","https://thankful.top/private"},f.External.Opened);
    }

    [Trait("Category", "MobileAccountLogic")]
    [AvaloniaFact]
    public async Task BusyAccount_BlocksBackAndModeChanges_RejectsLateUiAndClearsPasswordsImmediately()
    {
        await using var f=await Fixture.CreateAsync();f.Hub.OpenAccount(NativeAccountMode.Login);var page=(MobileAccountPage)f.Shell.CurrentPage;Fill(page,NativeAccountMode.Login);var pending=new TaskCompletionSource<WMAccountResult>(TaskCreationOptions.RunContinuationsAsynchronously);f.Accounts.Request=(_,_)=>pending.Task;var notices=0;page.Notice+=(_,_)=>notices++;
        var request=page.SubmitAsync();Assert.False(await f.Shell.BackAsync());page.SetMode(NativeAccountMode.Register);await page.SubmitAsync();Assert.Equal(NativeAccountMode.Login,page.Mode);Assert.Equal(1,f.Accounts.Calls);
        page.Dispose();Assert.Equal("",Field(page,"密码").Text);Assert.False(page.PendingDisposal.IsCompleted);Assert.True(f.Accounts.Token.IsCancellationRequested);pending.SetResult(new(true,"登录完成"));await request;await page.PendingDisposal;Assert.Equal(0,notices);Assert.Equal(1,f.Shell.NavigationDepth);
    }

    [Trait("Category", "MobileAccountLogic")]
    [AvaloniaFact]
    public async Task VerificationCountdown_UsesElapsedTimeAcrossModesAndDoesNotDuplicateRequests()
    {
        await using var f=await Fixture.CreateAsync();var clock=new Clock();var page=new MobileAccountPage(f.Accounts,f.External,f.Shell,NativeAccountMode.Recover,clock);Assert.True(f.Shell.Push(page));Field(page,"邮箱").Text="person@example.com";
        await page.SendCodeAsync();await page.SendCodeAsync();Assert.Equal(1,f.Accounts.CodeCalls);Assert.Equal(60,page.CountdownSeconds);Assert.False(Button(page,"发送验证码").IsEnabled);
        page.SetMode(NativeAccountMode.Register);Assert.Equal(60,page.CountdownSeconds);clock.Now=clock.Now.AddSeconds(61);page.RefreshCountdown();Assert.True(Button(page,"发送验证码").IsEnabled);await page.SendCodeAsync();Assert.Equal(2,f.Accounts.CodeCalls);
    }

    [Trait("Category", "MobileAccountLogic")]
    [AvaloniaFact]
    public async Task DeleteAccount_RequiresCheckboxAndSecondConfirmation_AndDisposeDismissesItsPrompt()
    {
        await using var f=await Fixture.CreateAsync();f.Hub.OpenAccount(NativeAccountMode.Delete);var page=(MobileAccountPage)f.Shell.CurrentPage;Fill(page,NativeAccountMode.Delete);page.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked=false;await page.SubmitAsync();Assert.Equal(0,f.Shell.Dialogs.Count);Assert.Equal(0,f.Accounts.Calls);
        page.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked=true;var deleting=page.SubmitAsync();Click(f.Shell.Dialogs,"取消");await deleting;Assert.Equal(0,f.Accounts.Calls);deleting=page.SubmitAsync();page.Dispose();await deleting;await page.PendingDisposal;Assert.Equal(0,f.Shell.Dialogs.Count);Assert.Equal(0,f.Accounts.Calls);
    }

    [AvaloniaFact]
    public async Task SettingsFromProfile_KeepRealAccountNavigationAndRouteFactoriesAcrossReturn()
    {
        await using var f=await Fixture.CreateAsync();f.Accounts.Set(SignedIn());await Task.Delay(15);f.Hub.OpenSettings();var settings=(MobileSettingsPage)f.Shell.CurrentPage;await settings.PendingLoad;
        Click(settings,"图标与字体");var resources=Assert.IsType<MobileResourcesPage>(f.Shell.CurrentPage);await resources.PendingLoad;Assert.True(await f.Shell.BackAsync());await resources.PendingDisposal;Assert.Same(settings,f.Shell.CurrentPage);
        Click(settings,"修改密码");var account=Assert.IsType<MobileAccountPage>(f.Shell.CurrentPage);Assert.Equal(NativeAccountMode.ChangePassword,account.Mode);Fill(account,NativeAccountMode.ChangePassword);await account.SubmitAsync();await account.PendingDisposal;Assert.Same(settings,f.Shell.CurrentPage);Assert.True(await f.Shell.BackAsync());await settings.PendingDisposal;Assert.Same(f.Menu,f.Shell.CurrentPage);
    }

    [AvaloniaTheory]
    [InlineData(393,1)]
    [InlineData(1100,2)]
    public async Task SettingsOriginalCards_UseMobileNumericWheelAndSaveFinalValuesOnce(int width,int columns)
    {
        await using var f=await Fixture.CreateAsync(width);f.Hub.OpenSettings();var page=(MobileSettingsPage)f.Shell.CurrentPage;await page.PendingLoad;f.Window.UpdateLayout();var number=Number(page);Assert.Equal(1,number.Minimum);Assert.Equal(8,number.Maximum);Assert.Equal(1,number.Step);Assert.False(number.ShowLabel);Assert.Empty(page.GetVisualDescendants().OfType<Slider>());Assert.Equal(0,f.Haptic.Calls);
        number.Trigger.Focus();number.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Up});number.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyUpEvent,Key=Key.Up});Assert.Equal(4,number.Value);Assert.Equal(1,f.Haptic.Calls);
        page.GetVisualDescendants().OfType<ToggleSwitch>().Single().IsChecked=true;await page.SaveAsync();Assert.Equal((true,4),f.Settings.LastUpdate);Assert.Equal(1,f.Settings.Updates);Assert.Equal(1,f.Haptic.Calls);Assert.All(page.GetVisualDescendants().OfType<Button>(),x=>Assert.Equal(VerticalAlignment.Center,x.VerticalContentAlignment));
        var cardGrid=page.GetVisualDescendants().OfType<Grid>().Single(x=>x.Children.Count==5&&x.Children.All(child=>child is Border));Assert.Equal(columns,cardGrid.ColumnDefinitions.Count);Assert.Empty(f.Window.OwnedWindows);
    }

    [AvaloniaFact]
    public async Task SettingsLoading_LatestWinsAndFailedLoadCanRetry()
    {
        await using var f=await Fixture.CreateAsync();f.Hub.OpenSettings();var page=(MobileSettingsPage)f.Shell.CurrentPage;await page.PendingLoad;var old=new TaskCompletionSource<WMAppSettingsState>(TaskCreationOptions.RunContinuationsAsynchronously);f.Settings.Load=(_,_)=>old.Task;var first=page.LoadAsync();f.Settings.Load=(_,_)=>Task.FromResult(new WMAppSettingsState(true,6,8,true));await page.LoadAsync();old.SetResult(new(false,1,2,true));await first;Assert.Equal(6,Number(page).Value);
        f.Settings.Load=(_,_)=>Task.FromException<WMAppSettingsState>(new IOException("离线"));await page.LoadAsync();Assert.True(Button(page,"重试加载设置").IsVisible);f.Settings.Load=(_,_)=>Task.FromResult(new WMAppSettingsState(false,2,8,true));Click(page,"重试加载设置");await page.PendingLoad;Assert.False(Button(page,"重试加载设置").IsVisible);Assert.Equal(2,Number(page).Value);
    }

    [AvaloniaFact]
    public async Task SettingsSave_BlocksNavigationAndDoesNotRefillFromLateResultsAfterDisposal()
    {
        await using var f=await Fixture.CreateAsync();f.Hub.OpenSettings();var page=(MobileSettingsPage)f.Shell.CurrentPage;await page.PendingLoad;var number=Number(page);var pending=new TaskCompletionSource<WMAppSettingsState>(TaskCreationOptions.RunContinuationsAsynchronously);f.Settings.Update=(_,_,_)=>pending.Task;
        var save=Button(page,"保存处理设置");var saving=page.SaveAsync();Assert.False(await f.Shell.BackAsync());Assert.False(save.IsEnabled);Assert.Equal("正在保存…",AutomationProperties.GetName(save));page.Dispose();pending.SetResult(new(true,7,8,true));await saving;await page.PendingDisposal;Assert.Equal(3,number.Value);
    }

    [Trait("Category", "MobileAccountLogic")]
    [AvaloniaFact]
    public async Task SwitchAccountAndPrivacyRevocation_UseServicesAndReturnToCorrectRoot()
    {
        await using var f=await Fixture.CreateAsync();f.Accounts.Set(SignedIn());await Task.Delay(10);f.Hub.OpenSettings();var page=(MobileSettingsPage)f.Shell.CurrentPage;await page.PendingLoad;await page.SwitchAccountAsync();Assert.Equal(1,f.Accounts.SignOuts);Assert.IsType<MobileAccountPage>(f.Shell.CurrentPage);Assert.True(await f.Shell.BackAsync());Assert.Same(page,f.Shell.CurrentPage);
        var revoking=page.RevokePrivacyAsync();Click(f.Shell.Dialogs,"取消");await revoking;Assert.Equal(0,f.Settings.Revocations);revoking=page.RevokePrivacyAsync();Click(f.Shell.Dialogs,"撤回授权");await revoking;await page.PendingDisposal;Assert.Equal(1,f.Settings.Revocations);Assert.Same(f.Menu,f.Shell.CurrentPage);Assert.Equal(0,f.Shell.NavigationDepth);
    }

    [AvaloniaTheory]
    [InlineData(WMCacheArea.Temporary)]
    [InlineData(WMCacheArea.MarketPreviews)]
    [InlineData(WMCacheArea.LogoLibrary)]
    public async Task CacheMaintenance_PreservesOriginalScopesAndConfirmsResets(WMCacheArea area)
    {
        await using var f=await Fixture.CreateAsync();var clearing=f.Maintenance.ClearCacheAsync(area);if(area!=WMCacheArea.Temporary){Assert.Empty(f.Cache.Cleared);Assert.Equal(1,f.Shell.Dialogs.Count);Click(f.Shell.Dialogs,"重置");}await clearing;Assert.Equal(area,Assert.Single(f.Cache.Cleared));Assert.False(f.Maintenance.CacheBusy);
    }

    [AvaloniaFact]
    public async Task CacheMeasurementBeforeMutation_CannotOverwriteFreshSummaryOrDuplicateClear()
    {
        await using var f=await Fixture.CreateAsync();var old=new TaskCompletionSource<WMCacheSummary>(TaskCreationOptions.RunContinuationsAsynchronously);f.Cache.Measure=token=>old.Task;var measure=f.Maintenance.MeasureAsync();var clear=new TaskCompletionSource<WMCacheResult>(TaskCreationOptions.RunContinuationsAsynchronously);f.Cache.Clear=(_,_)=>clear.Task;var clearing=f.Maintenance.ClearCacheAsync(WMCacheArea.Temporary);await f.Maintenance.ClearCacheAsync(WMCacheArea.Temporary);Assert.Single(f.Cache.Cleared);
        clear.SetResult(new(true,"已清理",new(10,20,30)));await clearing;old.SetResult(new(999,999,999));await measure;Assert.Equal(new WMCacheSummary(10,20,30),f.Maintenance.Summary);Assert.Equal("临时缓存已清理",f.Maintenance.CacheDescription);
    }

    [AvaloniaFact]
    public async Task AndroidUpdate_ConfirmsAvailableReleaseAndSharesDownloadProgressAcrossPages()
    {
        await using var f=await Fixture.CreateAsync(android:true);await f.Maintenance.PendingAction;f.Updates.State=new("1.2.26",HasChecked:true,UpdateAvailable:true,AvailableVersion:"2.0",ReleaseNotes:"更新内容");var checking=f.Maintenance.CheckUpdateAsync();Assert.Equal(1,f.Shell.Dialogs.Count);Assert.Equal(0,f.Updates.Starts);await f.Maintenance.CheckUpdateAsync();Click(f.Shell.Dialogs,"下载并安装");await checking;Assert.Equal(1,f.Updates.Starts);
        f.Updates.State=f.Updates.State with{IsDownloading=true,DownloadProgress=42};f.Updates.Notify();f.Hub.OpenSettings();var settings=(MobileSettingsPage)f.Shell.CurrentPage;await settings.PendingLoad;Assert.Contains(Texts(settings),x=>x=="正在下载更新 42%");Assert.False(Button(settings,"检查更新").IsEnabled);Assert.True(await f.Shell.BackAsync());await settings.PendingDisposal;Assert.True(f.Updates.State.IsDownloading);Assert.Equal(1,f.Updates.Starts);
    }

    [AvaloniaFact]
    public async Task ClosingMaintenance_DismissesOwnedNestedConfirmationsAndRejectsLateChecks()
    {
        await using var f=await Fixture.CreateAsync(android:true);await f.Maintenance.PendingAction;f.Updates.State=f.Updates.State with{UpdateAvailable=true,AvailableVersion="2.0"};var update=f.Maintenance.StartUpdateAsync();var clear=f.Maintenance.ClearCacheAsync(WMCacheArea.LogoLibrary);Assert.Equal(2,f.Shell.Dialogs.Count);f.Maintenance.Dispose();await update;await clear;await f.Maintenance.PendingDisposal;Assert.Equal(0,f.Shell.Dialogs.Count);Assert.Equal(0,f.Updates.Starts);Assert.Empty(f.Cache.Cleared);
    }

    [AvaloniaFact]
    public async Task MaintenanceExternalActions_ReuseDestinationsAndClipboard()
    {
        await using var f=await Fixture.CreateAsync();await f.Maintenance.CopyGroupAsync();await f.Maintenance.OpenUrlAsync("http://thankful.top/");Assert.Equal("836325187",Assert.Single(f.External.Copied));Assert.Equal("http://thankful.top/",Assert.Single(f.External.Opened));
    }
    [AvaloniaFact]
    public async Task AccountModeSwitch_RestoresKeyboardFocusSoEscapeReturnsWithoutAnotherTap()
    {
        await using var f=await Fixture.CreateAsync();f.Hub.OpenAccount(NativeAccountMode.Login);var page=(MobileAccountPage)f.Shell.CurrentPage;var register=Button(page,"注册账号");register.Focus();Click(page,"注册账号");await Until(()=>page.IsFocused);Assert.Equal(NativeAccountMode.Register,page.Mode);
        page.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});await Until(()=>ReferenceEquals(f.Shell.CurrentPage,f.Menu));await page.PendingDisposal;
    }
    [AvaloniaFact]
    public async Task RebuiltSettingsUpdateRows_RestoreFocusAndKeepEscapeWorking()
    {
        await using var f=await Fixture.CreateAsync();f.Hub.OpenSettings();var page=(MobileSettingsPage)f.Shell.CurrentPage;await page.PendingLoad;var check=Button(page,"检查更新");check.Focus();f.Updates.Notify();await Until(()=>page.IsFocused);
        page.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});await Until(()=>ReferenceEquals(f.Shell.CurrentPage,f.Menu));await page.PendingDisposal;
    }
    [AvaloniaFact]
    public async Task ClosingMaintenance_WaitsForUncancelableCheckAndRejectsItsLateNotice()
    {
        await using var f=await Fixture.CreateAsync();var pending=new TaskCompletionSource<WMUpdateState>(TaskCreationOptions.RunContinuationsAsynchronously);f.Updates.Check=token=>pending.Task;var notices=0;f.Maintenance.Notice+=(_,_)=>notices++;var checking=f.Maintenance.CheckUpdateAsync();f.Maintenance.Dispose();Assert.True(f.Updates.CheckToken.IsCancellationRequested);Assert.False(f.Maintenance.PendingDisposal.IsCompleted);
        pending.SetResult(new("9.9",HasChecked:true,UpdateAvailable:true,AvailableVersion:"10.0",Message:"迟到结果"));await checking;await f.Maintenance.PendingDisposal;Assert.Equal(0,notices);Assert.Equal(0,f.Shell.Dialogs.Count);
    }
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SettingsSaveResult_RestoresFocusAfterDisablingItsButton(bool failure)
    {
        await using var f=await Fixture.CreateAsync();f.Hub.OpenSettings();var page=(MobileSettingsPage)f.Shell.CurrentPage;await page.PendingLoad;
        if(failure)f.Settings.Update=(_,_,_)=>Task.FromException<WMAppSettingsState>(new IOException("保存失败"));var save=Button(page,"保存处理设置");save.Focus();Click(page,"保存处理设置");await page.PendingAction;await Until(()=>page.IsFocused);page.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});await Until(()=>ReferenceEquals(f.Shell.CurrentPage,f.Menu));
    }
    [AvaloniaFact]
    public async Task FailedAccountRequest_RestoresFocusAndKeepsRetryFieldsUntilExit()
    {
        await using var f=await Fixture.CreateAsync();f.Hub.OpenAccount(NativeAccountMode.Login);var page=(MobileAccountPage)f.Shell.CurrentPage;Fill(page,NativeAccountMode.Login);f.Accounts.Request=(_,_)=>Task.FromResult(new WMAccountResult(false,"登录失败"));var submit=Button(page,"登录");submit.Focus();Click(page,"登录");await page.PendingAction;await Until(()=>page.IsFocused);Assert.Equal("long password",Field(page,"密码").Text);
        page.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});await Until(()=>ReferenceEquals(f.Shell.CurrentPage,f.Menu));await page.PendingDisposal;Assert.Equal("",Field(page,"密码").Text);
    }

    private static void Fill(MobileAccountPage page,NativeAccountMode mode)
    {
        Field(page,mode==NativeAccountMode.Login?"账号或邮箱":"邮箱").Text="person@example.com";Field(page,"密码").Text="long password";
        if(mode is NativeAccountMode.Register or NativeAccountMode.Recover or NativeAccountMode.ChangePassword)Field(page,"确认密码").Text="long password";
        if(mode==NativeAccountMode.ChangePassword)Field(page,"当前密码").Text="old password";if(mode==NativeAccountMode.Register)Field(page,"展示名称").Text="摄影师";
        if(mode is NativeAccountMode.Register or NativeAccountMode.Recover or NativeAccountMode.Delete)Field(page,"验证码").Text="123456";
        foreach(var check in page.GetVisualDescendants().OfType<CheckBox>())check.IsChecked=true;
    }
    private static WMAccountState SignedIn(string? avatar=null,bool vip=false)=>new(true,"USER","摄影师","person@example.com",avatar,vip,10,null);
    private static byte[] Png(){using var bitmap=new SKBitmap(80,60);bitmap.Erase(SKColors.Coral);using var data=bitmap.Encode(SKEncodedImageFormat.Png,100);return data.ToArray();}
    private static Bitmap Pixels()=>new(new MemoryStream(Png()));
    private static string?[] Texts(Control root){root.UpdateLayout();return root.GetVisualDescendants().OfType<TextBlock>().Select(x=>x.Text).ToArray();}
    private static Button Button(Control root,string name){root.UpdateLayout();return Assert.Single(root.GetVisualDescendants().OfType<Button>(),x=>AutomationProperties.GetName(x)==name);}
    private static MobileNumericField Number(Control root){root.UpdateLayout();return root.GetVisualDescendants().OfType<MobileNumericField>().Single();}
    private static TextBox Field(Control root,string name){root.UpdateLayout();return Assert.Single(root.GetVisualDescendants().OfType<TextBox>(),x=>AutomationProperties.GetName(x)==name);}
    private static void Click(Control root,string name)=>Button(root,name).RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    private static async Task Until(Func<bool> condition){for(var i=0;i<500&&!condition();i++)await Task.Delay(5);Assert.True(condition());}
    private sealed class Clock:TimeProvider{public DateTimeOffset Now=DateTimeOffset.UtcNow;public override DateTimeOffset GetUtcNow()=>Now;}
    private sealed class Haptic:IWMHapticFeedback{public int Calls;public void Perform()=>Calls++;}
    private sealed class Accounts:IWMAccountService
    {
        public WMAccountState State{get;private set;}=new(false,null,"轻影用户",null,null,false,0,null);public event Action? Changed;
        public int Calls,CodeCalls,SignOuts;public object? LastRequest;public CancellationToken Token;public Func<object,CancellationToken,Task<WMAccountResult>> Request=(_,_)=>Task.FromResult(new WMAccountResult(true,"完成"));
        public void Set(WMAccountState state){State=state;Changed?.Invoke();}public void Notify()=>Changed?.Invoke();public Task RefreshAsync(CancellationToken token=default)=>Task.CompletedTask;
        private Task<WMAccountResult> Send(object request,CancellationToken token){Calls++;LastRequest=request;Token=token;return Request(request,token);}
        public Task<WMAccountResult> LoginAsync(WMLoginRequest r,CancellationToken token)=>Send(r,token);public Task<WMAccountResult> RegisterAsync(WMRegisterRequest r,CancellationToken token)=>Send(r,token);public Task<WMAccountResult> RecoverPasswordAsync(WMRecoverPasswordRequest r,CancellationToken token)=>Send(r,token);public Task<WMAccountResult> ChangePasswordAsync(WMChangePasswordRequest r,CancellationToken token)=>Send(r,token);public Task<WMAccountResult> DeleteAccountAsync(WMDeleteAccountRequest r,CancellationToken token)=>Send(r,token);
        public Task<WMAccountResult> SendVerificationCodeAsync(string email,CancellationToken token){CodeCalls++;return Task.FromResult(new WMAccountResult(true,"已发送"));}public Task SignOutAsync(){SignOuts++;Set(new(false,null,"轻影用户",null,null,false,0,null));return Task.CompletedTask;}
    }
    private sealed class Settings:IWMAppSettingsService
    {
        public List<bool> Consents=[];public CancellationToken ConsentToken;public Func<bool,CancellationToken,Task> Consent=(_,_)=>Task.CompletedTask;
        public int Loads,Updates,Revocations;public (bool,int)? LastUpdate;public Func<int,CancellationToken,Task<WMAppSettingsState>> Load=(_,_)=>Task.FromResult(new WMAppSettingsState(false,3,8,true));public Func<bool,int,CancellationToken,Task<WMAppSettingsState>> Update=(exif,threads,_)=>Task.FromResult(new WMAppSettingsState(exif,threads,8,true));
        public Task<WMAppSettingsState> LoadAsync(CancellationToken token=default)=>Load(++Loads,token);public Task<WMAppSettingsState> UpdateAsync(bool exif,int threads,CancellationToken token=default){Updates++;LastUpdate=(exif,threads);return Update(exif,threads,token);}public Task SetPrivacyConsentAsync(bool accepted,CancellationToken token=default){Consents.Add(accepted);ConsentToken=token;return Consent(accepted,token);}public Task RevokePrivacyConsentAsync(CancellationToken token=default){Revocations++;return Task.CompletedTask;}
    }
    private sealed class Cache:IWMCacheMaintenanceService
    {
        public List<WMCacheArea> Cleared=[];public Func<CancellationToken,Task<WMCacheSummary>> Measure=_=>Task.FromResult(new WMCacheSummary(1024,2048,4096));public Func<WMCacheArea,CancellationToken,Task<WMCacheResult>> Clear=(_,_)=>Task.FromResult(new WMCacheResult(true,"已清理",new(0,0,0)));
        public Task<WMCacheSummary> MeasureAsync(CancellationToken token=default)=>Measure(token);public Task<WMCacheResult> ClearAsync(WMCacheArea area,CancellationToken token=default){Cleared.Add(area);return Clear(area,token);}
    }
    private sealed class Updates:IWMAppUpdateService
    {
        public WMUpdateState State{get;set;}=new("1.2.26");public int Checks,Starts;public CancellationToken CheckToken;public event Action? Changed;public Func<CancellationToken,Task<WMUpdateState>>? Check;
        public async Task<WMUpdateState> CheckAsync(CancellationToken token=default){Checks++;CheckToken=token;State=Check is null?State with{HasChecked=true}:await Check(token);Changed?.Invoke();return State;}public Task<WMResourceResult> StartUpdateAsync(CancellationToken token=default){Starts++;return Task.FromResult(new WMResourceResult(true,"已开始"));}public void Notify()=>Changed?.Invoke();
    }
    private sealed class External:IWMExternalActionService{public List<string> Opened=[],Copied=[];public Func<string,Task> Open=_=>Task.CompletedTask;public Task OpenUrlAsync(string url){Opened.Add(url);return Open(url);}public Task CopyTextAsync(string text){Copied.Add(text);return Task.CompletedTask;}}
    private sealed class Admin:IWMAdminDashboardService
    {
        public bool Authorized;public bool IsAuthorized=>Authorized;public string? LastError{get;set;}
        public List<(DateTime Start,DateTime End,bool Force,CancellationToken Token)> Calls=[];
        public Func<CancellationToken,Task<Watermark.Shared.Models.DashboardOverview?>> Load=_=>Task.FromResult<Watermark.Shared.Models.DashboardOverview?>(NativeAdminDashboardTests.Data());
        public Task<Watermark.Shared.Models.DashboardOverview?> LoadAsync(DateTime start,DateTime end,bool forceRefresh=false,CancellationToken token=default){Calls.Add((start,end,forceRefresh,token));return Load(token);}
    }
    private sealed class Capabilities:IWMHostCapabilities{public bool IsMacAppStore{get;set;}}
    private sealed class Membership:IWMMembershipService
    {
        public IReadOnlyList<WMMembershipPlan> Plans{get;set;}=[new("year","年度会员",28,"365 天",true),new("quarter","季度会员",18,"90 天"),new("month","月度会员",8,"30 天")];
        public List<string> Purchases=[],Queries=[];public int Recoveries;public CancellationToken PurchaseToken,QueryToken,RecoveryToken;
        public Func<string,CancellationToken,Task<WMMembershipResult>> Buy=(_,_)=>Task.FromResult(new WMMembershipResult(WMMembershipPaymentState.Pending,"请在支付宝中完成支付。","ORDER"));
        public Func<string,CancellationToken,Task<WMMembershipResult>> Query=(_,_)=>Task.FromResult(new WMMembershipResult(WMMembershipPaymentState.Pending,"等待支付。","ORDER"));
        public Func<CancellationToken,Task<WMMembershipResult?>> Recover=_=>Task.FromResult<WMMembershipResult?>(null);
        public Task<WMMembershipResult> PurchaseAsync(string id,CancellationToken token=default){Purchases.Add(id);PurchaseToken=token;return Buy(id,token);}
        public Task<WMMembershipResult> RefreshAsync(string id,CancellationToken token=default){Queries.Add(id);QueryToken=token;return Query(id,token);}
        public Task<WMMembershipResult?> ReconcilePendingAsync(CancellationToken token=default){Recoveries++;RecoveryToken=token;return Recover(token);}
    }
    private sealed class Destination:UserControl,IDisposable{public bool Disposed;public void Dispose()=>Disposed=true;}
    private sealed class Fixture:IAsyncDisposable
    {
        public ResourceLibrary Resources=new();public DiagnosticCapabilities DiagnosticCapabilities=new();public DiagnosticTraces DiagnosticTraces=new();public DiagnosticReports DiagnosticReports=new();public Membership Members=new();public Capabilities Capabilities=new();public Accounts Accounts=new();public Settings Settings=new();public Cache Cache=new();public Updates Updates=new();public External External=new();public Admin Admin=new();public Haptic Haptic=new();
        private readonly string root = Path.Combine(Path.GetTempPath(), $"mobile-management-{Guid.NewGuid():N}");
        private MobileApplicationServices services = null!;
        private MobileGalleryShell gallery = null!;
        public MobileManagementHubPage Hub = null!;
        public MobilePageNavigator Shell => Hub.Navigation;
        public Control Menu = null!;
        public MobileMaintenanceActions Maintenance => Hub.Maintenance;
        public Window Window = null!;
        public static async Task<Fixture> CreateAsync(int width=393,int height=870,bool android=false,IWMStoreMembership? store=null)
        {
            var f = new Fixture();
            var storage = new MobileMilestone2GalleryTests.Storage();
            if (store is not null) f.Capabilities.IsMacAppStore = true;
            f.services = Milestone4Services(f.root, storage, new WMLocalExportSink()) with
            {
                Accounts = f.Accounts, Admin = f.Admin, Settings = f.Settings, Updates = f.Updates,
                Cache = f.Cache, External = f.External, Membership = store as IWMMembershipService ?? f.Members, Capabilities = f.Capabilities,
                Resources = f.Resources, Haptic = f.Haptic, IsAndroid = android,
                Diagnostics = new(f.DiagnosticCapabilities, f.DiagnosticTraces, f.DiagnosticReports)
            };
            var catalog = new MobileGalleryCatalog(f.root);
            var images = new MobileThumbnailAndMetadataService(storage, f.root);
            f.gallery = new(catalog, new(f.root), storage, images,
                new MobileExternalCopyService(f.root, catalog, storage, images.ReadMetadataAsync));
            f.Hub = new(f.gallery, f.services, new(f.root), f.root);
            f.gallery.PushPage(f.Hub);
            f.Window = new() { Content = f.gallery, Width = width, Height = height };
            f.Window.Show();
            await f.gallery.PendingLoad;
            f.Menu = f.Shell.CurrentPage;
            f.Window.UpdateLayout();
            return f;
        }
        public async ValueTask DisposeAsync()
        {
            Window.Close();
            gallery.Dispose();
            await gallery.PendingDisposal;
            await services.Templates.DisposeAsync();
            await services.Workspace.DisposeAsync();
            Directory.Delete(root, true);
        }
    }
}
