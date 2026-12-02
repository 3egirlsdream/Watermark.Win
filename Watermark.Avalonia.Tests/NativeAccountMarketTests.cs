using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using Masa.Blazor;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class NativeAccountMarketTests
{
    [AvaloniaFact]
    public void NoticesAcrossWindows_ReplaceThePreviousToast_AndReleaseOnClose()
    {
        using var first = new NativeToast(); using var second = new NativeToast();
        var editor = new Window { Content = first }; var account = new Window { Content = second }; editor.Show(); account.Show();
        try
        {
            first.Show("已保存"); Assert.True(first.IsVisible); Assert.False(second.IsVisible);
            second.Show("操作失败", true); Assert.False(first.IsVisible); Assert.True(second.IsVisible);
            second.Show("重试成功"); Assert.False(first.IsVisible); Assert.True(second.IsVisible);
            second.Dispose(); Assert.False(second.IsVisible); first.Show("新提示"); Assert.True(first.IsVisible);
        }
        finally { account.Close(); editor.Close(); }
    }

    [Fact]
    public async Task ExistingHosts_CanStillResolveOriginalAccountAndMarketplaceConstructors()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-native-service-resolution", Guid.NewGuid().ToString("N"));
        await using var library = new WMNativeTemplateLibraryHost(root);
        var services = new ServiceCollection(); services.AddSingleton<APIHelper>();
        services.AddSingleton(DispatchProxy.Create<IClientInstance, NoCallsProxy>());
        services.AddSingleton(DispatchProxy.Create<IPopupService, NoCallsProxy>());
        services.AddSingleton(library.Store); services.AddSingleton(library.Library);
        services.AddScoped<IWMAccountService, WMAccountService>(); services.AddScoped<IWMTemplateMarketplaceService, WMTemplateMarketplaceService>();
        using var provider = services.BuildServiceProvider(); using var scope = provider.CreateScope();
        Assert.IsType<WMAccountService>(scope.ServiceProvider.GetRequiredService<IWMAccountService>());
        Assert.IsType<WMTemplateMarketplaceService>(scope.ServiceProvider.GetRequiredService<IWMTemplateMarketplaceService>());
    }

    public class NoCallsProxy : DispatchProxy
    { protected override object? Invoke(MethodInfo? method, object?[]? args) => throw new InvalidOperationException("Resolving a service must not invoke client or popup APIs."); }

    [AvaloniaFact]
    public void ChangePassword_PassesCurrentAndNewSecretsToTheSharedAccountService()
    {
        var accounts = new Accounts(); var window = Account(accounts, NativeAccountMode.ChangePassword); window.Show();
        try
        {
            Field(window, "邮箱").Text = "person@example.com"; Field(window, "当前密码").Text = "old password";
            Field(window, "密码").Text = Field(window, "确认密码").Text = "new password"; Click(window, "修改密码");
            Assert.Equal(new WMChangePasswordRequest("person@example.com", "old password", "new password"), accounts.LastRequest); Assert.False(window.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Workbench_ConnectsMarketAndAccount_AndDoesNotCloseUnderAnAccountDialog()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-native-account-owner", Guid.NewGuid().ToString("N"));
        var window = new PhotoWorkspaceWindow(workingRoot: root, accounts: new Accounts(), marketplace: new Market()); window.Show();
        try
        {
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板"); DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "模板市场");
            await WaitAsync(() => window.GetVisualDescendants().OfType<TemplateMarketControls>().Single().IsVisible);
            Click(window, "返回主界面");
            var accountMenu = window.GetVisualDescendants().OfType<DesktopAccountMenu>().Single();
            window.UpdateLayout();
            var trigger = accountMenu.Trigger;
            Assert.Equal("登录", AutomationProperties.GetName(trigger));
            var click = trigger.TranslatePoint(new(trigger.Bounds.Width / 2, trigger.Bounds.Height / 2), window)!.Value;
            window.MouseDown(click, MouseButton.Left);
            window.MouseUp(click, MouseButton.Left);
            await WaitAsync(() => Dialogs().Any());
            Assert.False(accountMenu.IsOpen);
            var account = Assert.Single(Dialogs());
            Assert.Equal(NativeAccountMode.Login, account.Form.Mode);
            Assert.Empty(window.OwnedWindows);
            window.Close(); Assert.True(window.IsVisible); account.RequestClose();
            await WaitAsync(() => !Dialogs().Any()); window.Close(); await WaitAsync(() => !window.IsVisible);
        }
        finally { foreach (var dialog in Dialogs().ToArray()) dialog.RequestClose(); foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close(); window.Close(); await WaitAsync(() => !window.IsVisible); if (Directory.Exists(root)) Directory.Delete(root, true); }

        IEnumerable<DesktopAccountDialog> Dialogs() => window.GetVisualDescendants().OfType<DesktopAccountDialog>();
    }

    [AvaloniaFact]
    public async Task Market_FailureUsesOneNotice_AndExplicitRefreshRetriesTheSameQuery()
    {
        var service = new Market { Search = (_, _) => Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Failed, [], "网络错误")) };
        await using var view = new TemplateMarketControls(service, _ => false, () => false);
        var window = new Window { Content = view }; window.Show(); var notices = new List<(string, bool)>(); view.Notice += (message, error) => notices.Add((message, error));
        try
        {
            await view.ActivateAsync(WMTemplateMarketCategory.Collage, "测试"); Assert.Equal(("网络错误", true), Assert.Single(notices)); Assert.Empty(DownloadButtons(view));
            service.Search = (_, _) => Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded, [Item("RETRY")]));
            await view.ActivateAsync(WMTemplateMarketCategory.Collage, "测试", true); Assert.Single(DownloadButtons(view)); Assert.Single(notices); Assert.True(service.Queries.Last().ForceRefresh);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Workbench_LeavingMarketCancelsItsReadAndRegularEntryRestoresTheFeed(bool favorites)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-native-market-navigation", Guid.NewGuid().ToString("N"));
        var stale = new TaskCompletionSource<WMTemplateMarketplacePageResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new Market
        {
            Search = (query, token) =>
            {
                if (!favorites && query.Keyword == "相机" && request.TrySetResult(token)) return stale.Task;
                return Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded,
                    Enumerable.Range(1, 24).Select(index => new WMZipedTemplate { WatermarkId = $"active-{index}", Name = $"当前市场 {index}" }).ToArray()));
            },
            Favorites = token => { request.TrySetResult(token); return stale.Task; }
        };
        var window = new PhotoWorkspaceWindow(workingRoot: root, accounts: new Accounts(), marketplace: service) { Width = 900, Height = 520 };
        window.Show();
        try
        {
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板");
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "模板市场");
            var view = window.GetVisualDescendants().OfType<TemplateMarketControls>().Single();
            var notices = new List<string>();
            view.Notice += (message, _) => notices.Add(message);
            Click(view, "最新");
            var search = Field(view, "搜索市场模板");
            search.Text = "相机";
            Click(view, "搜索");
            if (favorites) ClickMarketContext(view, "market-tabs", "收藏");
            var readToken = await request.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Click(window, "图标与字体");
            Assert.False(view.IsEffectivelyVisible);
            Assert.True(readToken.IsCancellationRequested);
            if (favorites) await ReturnStaleResult();
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "模板市场");
            await WaitAsync(() => DownloadButtons(view).Any(button => button.IsEffectivelyVisible));
            Assert.Contains("selected", FindButton(view, "最新").Classes);
            Assert.Equal("相机", search.Text);
            Assert.Equal(favorites ? 3 : 4, service.Queries.Count);
            Assert.Equal(WMTemplateMarketCategory.Latest, service.Queries[^1].Category);
            Assert.Equal("相机", service.Queries[^1].Keyword);
            var cards = DownloadButtons(view);

            if (!favorites) await ReturnStaleResult();
            Assert.Equal(cards, DownloadButtons(view));
            Assert.Empty(notices);
            Assert.Empty(window.GetVisualDescendants().OfType<DesktopAccountDialog>());

            window.UpdateLayout();
            var results = Assert.Single(view.GetVisualDescendants().OfType<ScrollViewer>(),
                scroll => AutomationProperties.GetAutomationId(scroll) == "market-results");
            results.Offset = new global::Avalonia.Vector(0, 255);
            window.UpdateLayout();
            Assert.Equal(255, results.Offset.Y);
            Click(window, "图标与字体");
            window.UpdateLayout();
            await global::Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, global::Avalonia.Threading.DispatcherPriority.Background);
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "模板市场");
            window.UpdateLayout();
            Assert.Equal(255, results.Offset.Y);
            Assert.Equal(favorites ? 3 : 4, service.Queries.Count);
            Assert.Equal(24, DownloadButtons(view).Length);
        }
        finally
        {
            stale.TrySetCanceled();
            foreach (var dialog in window.GetVisualDescendants().OfType<DesktopAccountDialog>().ToArray()) dialog.RequestClose();
            window.Close();
            await WaitAsync(() => !window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        async Task ReturnStaleResult()
        {
            stale.SetResult(new(favorites ? WMTemplateMarketplaceStatus.LoginRequired : WMTemplateMarketplaceStatus.Failed, [], "迟到的错误"));
            await global::Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, global::Avalonia.Threading.DispatcherPriority.Background);
        }
    }

    [AvaloniaFact]
    public void LocalLibrary_UploadCardUsesAnAvailablePhosphorIcon_AndDispatchesTheIndexedTemplate()
    {
        var template = new WMTemplateList { ID = "ONE", Canvas = new WMCanvas { Name = "本地模板" } };
        var view = new TemplateLibraryControls(); WMTemplateList? requested = null; view.UploadRequested += item => requested = item;
        var window = new Window { Content = view, Width = 1100, Height = 700 }; window.Show();
        try { view.Present([template], null, _ => null); Click(view, "上传模板 本地模板"); Assert.Same(template, requested); }
        finally { window.Close(); }
    }
    [AvaloniaFact]
    public async Task Login_DelegatesCredentials_AndKeepsBusyWindowOpenUntilCompletion()
    {
        var accounts = new Accounts { Pending = new TaskCompletionSource<WMAccountResult>() };
        var window = Account(accounts); window.Show();
        Field(window, "邮箱").Text = "person@example.com"; var password = Field(window, "密码"); password.Text = "secret password";
        Click(window, "登录"); Assert.Equal(new WMLoginRequest("person@example.com", "secret password"), accounts.LastRequest);
        Assert.Equal('●', Field(window, "密码").PasswordChar); window.Close(); Assert.True(window.IsVisible);
        accounts.Pending.SetResult(new(true, "登录成功。")); await WaitAsync(() => !window.IsVisible);
        Assert.Equal(1, accounts.Calls); Assert.Equal("", password.Text);
    }

    [AvaloniaFact]
    public async Task Registration_RequiresMatchingPasswordsAndConsent_AndSendsOneCodePerCountdown()
    {
        var accounts = new Accounts(); var window = Account(accounts, NativeAccountMode.Register); window.Show();
        try
        {
            Field(window, "邮箱").Text = "person@example.com"; Field(window, "展示名称").Text = "摄影师";
            Field(window, "密码").Text = "long password"; Field(window, "确认密码").Text = "different"; Field(window, "验证码").Text = "123456";
            Click(window, "注册并登录"); Assert.Equal(0, accounts.Calls); Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "两次输入的密码不一致。" && text.IsVisible);
            Field(window, "确认密码").Text = "long password"; Click(window, "注册并登录"); Assert.Equal(0, accounts.Calls);
            Click(window, "发送验证码"); await WaitAsync(() => accounts.CodeCalls == 1); Assert.False(FindButton(window, "发送验证码").IsEnabled); Click(window, "发送验证码"); Assert.Equal(1, accounts.CodeCalls);
            window.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
            Click(window, "注册并登录"); Assert.Equal(new WMRegisterRequest("person@example.com", "摄影师", "long password", "123456"), accounts.LastRequest);
            await WaitAsync(() => !window.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task RecoveryAndModeSwitching_ResetSecrets_PreserveEmailAndUseOriginalRequests()
    {
        var accounts = new Accounts(); var window = Account(accounts); window.Show();
        try
        {
            Field(window, "邮箱").Text = "person@example.com";
            foreach (var mode in new[] { NativeAccountMode.Register, NativeAccountMode.Login, NativeAccountMode.ChangePassword, NativeAccountMode.Delete, NativeAccountMode.Recover }) window.SetMode(mode);
            Field(window, "密码").Text = Field(window, "确认密码").Text = "new password"; Field(window, "验证码").Text = "654321";
            Click(window, "重置密码"); Assert.Equal(new WMRecoverPasswordRequest("person@example.com", "new password", "654321"), accounts.LastRequest);
            Assert.Equal(NativeAccountMode.Login, window.Mode); Assert.True(window.IsVisible); Assert.Equal("", Field(window, "密码").Text); Assert.Equal("person@example.com", Field(window, "邮箱").Text);
            Assert.All(window.GetVisualDescendants().OfType<Button>(), button => Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment));
            Assert.All(window.GetVisualDescendants().OfType<TextBox>(), field => Assert.Equal(VerticalAlignment.Center, field.VerticalContentAlignment));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DeleteAccount_RequiresCheckboxAndAnExplicitSecondConfirmation()
    {
        var accounts = new Accounts(); var confirmed = false; var decisions = 0;
        var window = new AccountWindow(accounts, (_, _) => { decisions++; return Task.FromResult(confirmed); }, _ => Task.CompletedTask, NativeAccountMode.Delete); window.Show();
        try
        {
            Field(window, "邮箱").Text = "person@example.com"; Field(window, "密码").Text = "password"; Field(window, "验证码").Text = "123456";
            Click(window, "永久删除账号"); Assert.Equal(0, decisions); Assert.Equal(0, accounts.Calls);
            window.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true; Click(window, "永久删除账号"); Assert.Equal(1, decisions); Assert.Equal(0, accounts.Calls);
            confirmed = true; Click(window, "永久删除账号"); Assert.Equal(2, decisions); Assert.Equal(new WMDeleteAccountRequest("person@example.com", "password", "123456"), accounts.LastRequest); Assert.False(window.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Market_PagesWithoutDuplicates_ReusesFeedAndImages_AndRefreshBypassesCache()
    {
        var service = new Market(); var imageLoads = 0;
        service.Search = (query, _) => Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded,
            query.Start == 0 ? [Item("ONE"), Item("TWO")] : [Item("TWO"), Item("THREE")], NextStart: query.Start == 0 ? 2 : 3, HasMore: query.Start == 0));
        await using var view = new TemplateMarketControls(service, _ => false, () => false, (_, _) => { imageLoads++; return Task.FromResult<global::Avalonia.Media.Imaging.Bitmap?>(null); });
        var window = new Window { Content = view, Width = 1100, Height = 720 }; window.Show();
        try
        {
            await view.ActivateAsync(WMTemplateMarketCategory.Latest, "照片"); await view.LoadMoreAsync();
            Assert.Equal(3, DownloadButtons(view).Length); Assert.Equal(2, service.Queries.Count); Assert.Equal(2, service.Queries[1].Start); Assert.Equal(1, imageLoads);
            await view.ActivateAsync(WMTemplateMarketCategory.Popular, ""); var before = service.Queries.Count;
            await view.ActivateAsync(WMTemplateMarketCategory.Latest, "照片"); Assert.Equal(before, service.Queries.Count); Assert.Equal(3, DownloadButtons(view).Length);
            await view.ActivateAsync(WMTemplateMarketCategory.Latest, "照片", true); Assert.True(service.Queries.Last().ForceRefresh); Assert.Equal(0, service.Queries.Last().Start);
            Assert.All(view.GetVisualDescendants().OfType<Button>(), button => Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment));
            var download = DownloadButtons(view).First(); Assert.Equal(0, download.Opacity);
            download.Focus(NavigationMethod.Tab); await WaitAsync(() => download.Opacity == 1);
            view.GetVisualDescendants().OfType<TextBox>().Single().Focus(); await WaitAsync(() => download.Opacity == 0);
            view.IsVisible = false; view.ResetPreviewCache(); Assert.Equal(1, imageLoads);
            view.IsVisible = true; view.RefreshDownloads(); Assert.Equal(2, imageLoads);
            before = service.Queries.Count;
            view.Deactivate(); view.IsVisible = false;
            view.IsVisible = true; await view.ShowFeedAsync();
            Assert.Equal(before, service.Queries.Count);
            Assert.Equal(2, imageLoads);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Market_SwitchingFeedsCancelsUnusedThumbnailRequests_AndClosingCancelsTheCurrentPreview()
    {
        var started = new HashSet<string>(); var canceled = new HashSet<string>();
        var service = new Market { Search = (query, _) => Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded,
            [new WMZipedTemplate { WatermarkId = query.Keyword, Name = query.Keyword, Src = "https://example.test/" + query.Keyword }])) };
        var view = new TemplateMarketControls(service, _ => false, () => false, async (url, token) =>
        {
            started.Add(url);
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
            catch (OperationCanceledException) { canceled.Add(url); throw; }
            return null;
        });
        var window = new Window { Content = view }; window.Show();
        try
        {
            await view.ActivateAsync(WMTemplateMarketCategory.Latest, "old"); await WaitAsync(() => started.Count == 1);
            await view.ActivateAsync(WMTemplateMarketCategory.Latest, "new"); await WaitAsync(() => canceled.Contains("https://example.test/old"));
            Assert.Equal(2, started.Count);
            view.Deactivate(); view.IsVisible = false;
            await WaitAsync(() => canceled.Count == 2);
            Assert.Empty(DownloadButtons(view));
            started.Clear(); canceled.Clear();
            view.IsVisible = true; await view.ShowFeedAsync();
            await WaitAsync(() => started.Contains("https://example.test/new"));
            Assert.Equal(2, service.Queries.Count);
            await view.DisposeAsync();
            await WaitAsync(() => canceled.Contains("https://example.test/new"));
        }
        finally { view.Dispose(); window.Close(); }
    }

    [AvaloniaFact]
    public async Task Market_SwitchingCategoriesDiscardsLateResponses_AndCanceledLoadsCanBeRevisited()
    {
        var old = new TaskCompletionSource<WMTemplateMarketplacePageResult>(); var fresh = new TaskCompletionSource<WMTemplateMarketplacePageResult>();
        var service = new Market { Search = (query, _) => query.Keyword == "旧" ? old.Task : fresh.Task };
        await using var view = new TemplateMarketControls(service, _ => false, () => false, (_, _) => Task.FromResult<global::Avalonia.Media.Imaging.Bitmap?>(null)); var window = new Window { Content = view }; window.Show();
        try
        {
            var previous = view.ActivateAsync(WMTemplateMarketCategory.Latest, "旧"); var current = view.ActivateAsync(WMTemplateMarketCategory.Popular, "新");
            fresh.SetResult(new(WMTemplateMarketplaceStatus.Succeeded, [Item("NEW")])); await current;
            old.SetResult(new(WMTemplateMarketplaceStatus.Succeeded, [Item("OLD")])); await previous;
            Assert.Equal("下载模板 NEW", AutomationProperties.GetName(Assert.Single(DownloadButtons(view))));
            await view.ActivateAsync(WMTemplateMarketCategory.Latest, "旧"); Assert.Equal("下载模板 OLD", AutomationProperties.GetName(Assert.Single(DownloadButtons(view)))); Assert.Equal(3, service.Queries.Count);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Market_DownloadAndFavoriteHonorLogin_AndShutdownWaitsForPendingMutation()
    {
        var pending = new TaskCompletionSource<WMTemplateMarketplaceResult>(); var service = new Market { Download = (_, _) => pending.Task };
        var view = new TemplateMarketControls(service, _ => false, () => false, (_, _) => Task.FromResult<global::Avalonia.Media.Imaging.Bitmap?>(null)); var window = new Window { Content = view }; window.Show();
        await view.ActivateAsync(WMTemplateMarketCategory.Recommended, ""); var loginRequests = 0; view.LoginRequested += () => loginRequests++;
        service.FavoriteResult = new(WMTemplateMarketplaceStatus.LoginRequired, [], "请登录。");
        ClickMarketContext(view, "market-tabs", "收藏"); await WaitAsync(() => loginRequests == 1);
        await view.ActivateAsync(WMTemplateMarketCategory.Recommended, "");
        Click(view, "下载模板 ONE"); Assert.Equal(1, service.DownloadCalls); var closing = view.DisposeAsync().AsTask(); Assert.False(closing.IsCompleted);
        pending.SetResult(new(WMTemplateMarketplaceStatus.Succeeded)); await closing.WaitAsync(TimeSpan.FromSeconds(2)); Assert.Equal(1, service.DownloadCalls); window.Close();
    }

    [AvaloniaFact]
    public async Task Market_CancelledDownloadKeepsTheCardAndRemovingItsLocalCopyAllowsAnotherDownload()
    {
        var installed = false;
        var answer = WMTemplateMarketplaceStatus.Cancelled;
        var service = new Market
        {
            Download = (_, _) =>
            {
                installed = answer == WMTemplateMarketplaceStatus.Succeeded;
                return Task.FromResult(new WMTemplateMarketplaceResult(answer));
            }
        };
        await using var view = new TemplateMarketControls(service, _ => installed, () => false,
            (_, _) => Task.FromResult<global::Avalonia.Media.Imaging.Bitmap?>(null));
        var notices = new List<string>();
        view.Notice += (message, _) => notices.Add(message);
        var window = new Window { Content = view };
        window.Show();
        try
        {
            await view.ActivateAsync(WMTemplateMarketCategory.Recommended, "");
            var download = Assert.Single(DownloadButtons(view));
            Assert.True(download.Focus(NavigationMethod.Tab));
            Click(view, "下载模板 ONE");
            Assert.Empty(notices);
            Assert.True(download.IsEnabled);
            Assert.True(download.IsFocused);

            answer = WMTemplateMarketplaceStatus.Succeeded;
            Click(view, "下载模板 ONE");
            await WaitAsync(() => installed && !download.IsEnabled);
            Assert.Equal("模板已下载到我的模板。", Assert.Single(notices));

            installed = false;
            view.RefreshDownloads();
            Assert.Same(download, Assert.Single(DownloadButtons(view)));
            Assert.True(download.IsEnabled);
            Click(view, "下载模板 ONE");
            Assert.Equal(3, service.DownloadCalls);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Workbench_FavoritesReflectLocalDeleteUndoAndRedownloadWithoutReloadingPreview()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-market-local-state", Guid.NewGuid().ToString("N"));
        var library = Path.Combine(root, "library");
        var templates = Path.Combine(library, "Templates");
        var document = new WMCanvas
        {
            ID = "MARKET-LOCAL", Name = "测试市场模板", LayoutSchemaVersion = 2,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 120, ReferenceHeight = 90 },
            ImageProperties = new() { Show = false }, BackgroundColor = "#FF005B91"
        };
        using var pixels = new SkiaSharp.SKBitmap(120, 90);
        pixels.Erase(SkiaSharp.SKColors.Coral);
        using var png = pixels.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        var item = new WMZipedTemplate
        {
            WatermarkId = document.ID, Name = document.Name, Visible = true,
            Src = "data:image/png;base64," + Convert.ToBase64String(png.ToArray())
        };
        var config = Path.Combine(templates, document.ID, "config.json");
        var service = new Market
        {
            Search = (_, _) => Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded, [item])),
            FavoriteResult = new(WMTemplateMarketplaceStatus.Succeeded, [item]),
            Download = async (_, _) =>
            {
                await new WMTemplateStore().SaveAsync(document, templates);
                return new(WMTemplateMarketplaceStatus.Succeeded);
            }
        };
        var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "workbench"), libraryRoot: library,
            marketplace: service, accounts: new Accounts());
        window.Show();
        try
        {
            var view = window.GetVisualDescendants().OfType<TemplateMarketControls>().Single();
            var initialized = typeof(PhotoWorkspaceWindow).GetField("initialized", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await WaitAsync(() => (bool)initialized.GetValue(window)!);
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "模板市场");
            await WaitAsync(() => DownloadButtons(view).Length == 1);
            var original = Assert.Single(DownloadButtons(view));
            Click(view, "下载模板 " + document.Name);
            await WaitAsync(() => File.Exists(config) && DownloadLabel(original) == "已添加");
            var bytes = await File.ReadAllBytesAsync(config);
            await WaitAsync(() => MarketPreview() is not null);
            var thumbnail = MarketPreview();

            await DeleteFromLocalLibrary();
            OpenFavoritesFromWorkbench();
            var restored = Assert.Single(DownloadButtons(view));
            Assert.True(restored.IsEnabled);
            Assert.Same(thumbnail, MarketPreview());
            Assert.Single(service.Queries);

            Click(window, "撤销删除");
            await WaitAsync(() => File.Exists(config) && DownloadLabel(restored) == "已添加");
            Assert.Equal(bytes, await File.ReadAllBytesAsync(config));
            Assert.Same(restored, Assert.Single(DownloadButtons(view)));
            Assert.Same(thumbnail, MarketPreview());
            restored.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, service.DownloadCalls);

            await DeleteFromLocalLibrary();
            OpenFavoritesFromWorkbench();
            Click(view, "下载模板 " + document.Name);
            await WaitAsync(() => service.DownloadCalls == 2 && File.Exists(config) && DownloadButtons(view).Any(button => DownloadLabel(button) == "已添加"));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(config));
            Assert.Same(thumbnail, MarketPreview());
            Assert.Single(service.Queries);

            object? MarketPreview() => view.GetVisualDescendants().OfType<Image>().SingleOrDefault(image => image.Source is not null)?.Source;
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close(false);
            window.Close();
            await WaitAsync(() => !window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        static string? DownloadLabel(Button button) => ((StackPanel)button.Content!).Children.OfType<TextBlock>().Single().Text;

        async Task DeleteFromLocalLibrary()
        {
            Click(window, "返回主界面");
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板");
            await WaitAsync(() => window.GetVisualDescendants().OfType<Button>().Any(button => button.IsEffectivelyEnabled && button.IsEffectivelyVisible
                && AutomationProperties.GetName(button) == "删除模板 " + document.Name));
            Click(window, "删除模板 " + document.Name);
            var dialog = Assert.Single(window.OwnedWindows, candidate => candidate.Title == "删除模板");
            var confirm = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), button => button.Content as string == "确定");
            confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => !File.Exists(config) && window.GetVisualDescendants().OfType<Button>().Any(button => button.IsEffectivelyVisible
                && AutomationProperties.GetName(button) == "撤销删除"));
        }

        void OpenFavoritesFromWorkbench()
        {
            Click(window, "返回主界面");
            var more = (ContextMenu)typeof(PhotoWorkspaceWindow).GetField("moreMenu", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var workbench = Assert.Single(more.Items.OfType<MenuItem>(), item => AutomationProperties.GetName(item) == "工作台");
            var favorites = Assert.Single(workbench.Items.OfType<MenuItem>(), item => AutomationProperties.GetName(item) == "模板收藏");
            favorites.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
    }

    [AvaloniaFact]
    public async Task Workbench_MarketUploadConfirmationStaysAboveUploadAndCancelReturnsToSubmit()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-market-confirm", Guid.NewGuid().ToString("N"));
        var service = new Market();
        var accounts = new Accounts { State = new(true, "creator", "创作者", null, null, false, 1, null) };
        var window = new PhotoWorkspaceWindow(workingRoot: root, accounts: accounts, marketplace: service);
        var confirm = typeof(PhotoWorkspaceWindow).GetMethod("ConfirmOnUiAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var openUpload = typeof(PhotoWorkspaceWindow).GetMethod("UploadTemplateAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var accepted = 0;
        service.Upload = async () =>
        {
            if (!await (Task<bool>)confirm.Invoke(window, ["确认覆盖", "该模板已上传，是否用当前本地版本覆盖市场版本？"])!)
                return new(WMTemplateMarketplaceStatus.Cancelled);
            accepted++;
            return new(WMTemplateMarketplaceStatus.Succeeded);
        };
        window.Show();
        try
        {
            var template = new WMTemplateList { ID = "PUBLISHED", Canvas = new WMCanvas { Name = "已发布模板" } };
            var uploadTask = (Task)openUpload.Invoke(window, [template])!;
            Pump();
            var parent = Assert.Single(window.GetVisualDescendants().OfType<DesktopTemplateUploadDialog>());
            var submit = FindButton(parent, "上传到市场");
            Assert.Single(parent.GetVisualDescendants().OfType<CheckBox>()).IsChecked = true;
            await WaitAsync(() => submit.IsEnabled);
            Assert.True(submit.Focus(NavigationMethod.Tab));
            Click(parent, "上传到市场");
            Pump();
            var child = Assert.IsAssignableFrom<DesktopModalDialog<bool>>(Find("overlay"));
            Assert.Contains(child, parent.GetVisualDescendants());
            Assert.Empty(window.OwnedWindows);
            Assert.False(submit.IsEffectivelyEnabled);
            Assert.Same(Find("frame"), window.FocusManager!.GetFocusedElement());
            window.Close();
            Assert.True(window.IsVisible);
            Press(PhysicalKey.Escape);
            Assert.True(child.IsOpen);
            Press(PhysicalKey.Tab);
            Assert.Same(Find("cancel"), window.FocusManager.GetFocusedElement());
            Press(PhysicalKey.Enter);
            await WaitAsync(() => !child.IsOpen && submit.IsEnabled && submit.IsFocused);
            Assert.True(parent.IsOpen);
            Assert.Equal(0, accepted);

            Click(parent, "上传到市场");
            Pump();
            Press(PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.Same(Find("accept"), window.FocusManager.GetFocusedElement());
            Press(PhysicalKey.Enter);
            await uploadTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, accepted);
            Assert.Equal(2, service.UploadCalls);
        }
        finally
        {
            foreach (var dialog in window.GetVisualDescendants().OfType<DesktopModalDialog<bool>>().Reverse().ToArray())
                dialog.RequestClose();
            window.Close();
            await WaitAsync(() => !window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        Control Find(string id) => window.GetVisualDescendants().OfType<Control>()
            .Single(control => AutomationProperties.GetAutomationId(control) == "desktop-confirm-" + id);
        void Pump() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
        void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, modifiers);
            window.KeyReleaseQwerty(key, modifiers);
            Pump();
        }
    }

    [AvaloniaFact]
    public async Task Market_FavoritesAndAdminRecommendation_UpdateUsingTheOriginalItem()
    {
        var service = new Market(); await using var view = new TemplateMarketControls(service, _ => false, () => true, (_, _) => Task.FromResult<global::Avalonia.Media.Imaging.Bitmap?>(null)); var window = new Window { Content = view }; window.Show();
        try
        {
            await view.ActivateAsync(WMTemplateMarketCategory.Recommended, "");
            Click(view, "加入推荐"); Assert.True(service.LastItem!.Recommend); Assert.Equal("ONE", service.LastItem.WatermarkId);
            await view.ShowFavoritesAsync(); ClickMarketContext(view, "market-card", "取消收藏模板 ONE"); Assert.Empty(DownloadButtons(view)); Assert.False(service.LastFavorite);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Market_LateFavoriteMutationDoesNotChangeTheNextAccountList()
    {
        var pending = new TaskCompletionSource<WMTemplateMarketplaceResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new Market { FavoriteMutation = pending.Task };
        await using var view = new TemplateMarketControls(service, _ => false, () => false, (_, _) => Task.FromResult<global::Avalonia.Media.Imaging.Bitmap?>(null));
        var window = new Window { Content = view };
        window.Show();
        try
        {
            var notices = new List<string>();
            view.Notice += (message, _) => notices.Add(message);
            await view.ShowFavoritesAsync();
            ClickMarketContext(view, "market-card", "取消收藏模板 ONE");
            Assert.False(service.LastFavorite);
            view.RefreshAccount();
            var card = view.GetVisualDescendants().OfType<Border>().Single(border => AutomationProperties.GetAutomationId(border) == "market-card");
            var favorite = Assert.IsType<MenuItem>(Assert.Single(card.ContextMenu!.Items));
            Assert.False(favorite.IsEnabled);
            pending.SetResult(new(WMTemplateMarketplaceStatus.Succeeded));
            await WaitAsync(() => favorite.IsEnabled);
            Assert.Single(DownloadButtons(view));
            Assert.Empty(notices);
        }
        finally
        {
            pending.TrySetCanceled();
            window.Close();
        }
    }

    private static void ClickMarketContext(TemplateMarketControls view, string anchorId, string command)
    {
        var target = view.GetVisualDescendants().OfType<Border>().Single(border => AutomationProperties.GetAutomationId(border) == anchorId);
        var menu = Assert.IsType<ContextMenu>(target.ContextMenu);
        menu.Open(target);
        try
        {
            var item = menu.Items.OfType<MenuItem>().Single(item => (AutomationProperties.GetName(item) ?? item.Header?.ToString()) == command);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        finally { if (menu.IsOpen) menu.Close(); }
    }

    [AvaloniaFact]
    public async Task Upload_LoadsExistingMetadata_NormalizesTagsAndRequiresResourceConsent()
    {
        var canvas = new WMCanvas { Name = "本机" }; canvas.Children.Add(new WMLogo { AutoSetLogo = true });
        var service = new Market { Defaults = new("已发布名称", "说明", 7, "风景；风景;自动图标; 旅行 ") };
        var window = new TemplateUploadWindow(service, new WMTemplateList { ID = "ONE", Canvas = canvas }); window.Show();
        try
        {
            await WaitAsync(() => Field(window, "模板名称").IsEnabled);
            Assert.Equal("已发布名称", Field(window, "模板名称").Text); Assert.Equal("风景;旅行;自动图标", Field(window, "标签").Text);
            Assert.False(FindButton(window, "上传到市场").IsEnabled); window.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true; Click(window, "上传到市场");
            await WaitAsync(() => !window.IsVisible); Assert.Equal(new WMTemplateUploadRequest("ONE", "已发布名称", 7, "说明", "风景;旅行;自动图标"), service.Uploaded);
        }
        finally { window.Close(); }
    }

    private static AccountWindow Account(Accounts accounts, NativeAccountMode mode = NativeAccountMode.Login) => new(accounts, (_, _) => Task.FromResult(true), _ => Task.CompletedTask, mode);
    private static TextBox Field(Control control, string name) => Assert.Single(control.GetVisualDescendants().OfType<TextBox>(), field => AutomationProperties.GetName(field) == name);
    private static Button FindButton(Control control, string name) => Assert.Single(control.GetVisualDescendants().OfType<Button>(), button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);
    private static void Click(Control control, string name) { var button = FindButton(control, name); if (button.IsEnabled) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
    private static Button[] DownloadButtons(Control control) => control.GetVisualDescendants().OfType<Button>().Where(button => AutomationProperties.GetName(button)?.StartsWith("下载模板 ", StringComparison.Ordinal) == true).ToArray();
    private static async Task WaitAsync(Func<bool> condition) { var deadline = DateTime.UtcNow.AddSeconds(5); while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10); Assert.True(condition()); }
    private static WMZipedTemplate Item(string id) => new() { WatermarkId = id, Name = id, Src = "https://example.test/shared-preview.jpg" };

    private sealed class Accounts : IWMAccountService
    {
        public WMAccountState State { get; init; } = new(false, null, "轻影用户", null, null, false, 0, null);
        public event Action? Changed;
        public object? LastRequest; public int Calls; public int CodeCalls; public TaskCompletionSource<WMAccountResult>? Pending;
        private Task<WMAccountResult> Result(object request) { LastRequest = request; Calls++; return Pending?.Task ?? Task.FromResult(new WMAccountResult(true, "操作成功。")); }
        public Task RefreshAsync(CancellationToken token = default) { Changed?.Invoke(); return Task.CompletedTask; }
        public Task<WMAccountResult> LoginAsync(WMLoginRequest request, CancellationToken token) => Result(request);
        public Task<WMAccountResult> RegisterAsync(WMRegisterRequest request, CancellationToken token) => Result(request);
        public Task<WMAccountResult> RecoverPasswordAsync(WMRecoverPasswordRequest request, CancellationToken token) => Result(request);
        public Task<WMAccountResult> ChangePasswordAsync(WMChangePasswordRequest request, CancellationToken token) => Result(request);
        public Task<WMAccountResult> DeleteAccountAsync(WMDeleteAccountRequest request, CancellationToken token) => Result(request);
        public Task<WMAccountResult> SendVerificationCodeAsync(string email, CancellationToken token) { CodeCalls++; return Pending?.Task ?? Task.FromResult(new WMAccountResult(true)); }
        public Task SignOutAsync() => Task.CompletedTask;
    }
    private sealed class Market : IWMTemplateMarketplaceService
    {
        public List<WMTemplateMarketplaceQuery> Queries = [];
        public Func<WMTemplateMarketplaceQuery, CancellationToken, Task<WMTemplateMarketplacePageResult>> Search = (_, _) => Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded, [Item("ONE")]));
        public Func<WMZipedTemplate, CancellationToken, Task<WMTemplateMarketplaceResult>> Download = (_, _) => Task.FromResult(new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded));
        public WMTemplateMarketplacePageResult FavoriteResult = new(WMTemplateMarketplaceStatus.Succeeded, [Item("ONE")]);
        public Func<CancellationToken, Task<WMTemplateMarketplacePageResult>>? Favorites;
        public Task<WMTemplateMarketplaceResult>? FavoriteMutation;
        public WMTemplateUploadDefaults? Defaults;
        public WMTemplateUploadRequest? Uploaded;
        public Func<Task<WMTemplateMarketplaceResult>> Upload = () => Task.FromResult(new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded));
        public int UploadCalls;
        public WMZipedTemplate? LastItem;
        public bool LastFavorite;
        public int DownloadCalls;
        public Task<WMTemplateMarketplacePageResult> SearchAsync(WMTemplateMarketplaceQuery query, CancellationToken cancellationToken = default) { Queries.Add(query); return Search(query, cancellationToken); }
        public Task<WMTemplateMarketplacePageResult> GetFavoritesAsync(CancellationToken cancellationToken = default) => Favorites?.Invoke(cancellationToken) ?? Task.FromResult(FavoriteResult);
        public Task<WMTemplateMarketplaceResult> SetFavoriteAsync(WMZipedTemplate template, bool favorite, CancellationToken cancellationToken = default) { LastItem = template; LastFavorite = favorite; return FavoriteMutation ?? Task.FromResult(new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded)); }
        public Task<WMTemplateMarketplaceResult> SetRecommendedAsync(WMZipedTemplate template, bool recommended, CancellationToken cancellationToken = default) { LastItem = template; template.Recommend = recommended; return Task.FromResult(new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded)); }
        public Task<WMTemplateMarketplaceResult> DownloadAsync(WMZipedTemplate template, CancellationToken cancellationToken = default) { DownloadCalls++; return Download(template, cancellationToken); }
        public Task<WMLocalTemplateResult> CreateLocalAsync(IWMPhotoImportSource source, string name, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<WMTemplateMarketplaceResult> UploadLocalAsync(WMTemplateUploadRequest request, CancellationToken cancellationToken = default) { Uploaded = request; UploadCalls++; return Upload(); }
        public Task<WMTemplateUploadDefaults?> GetUploadDefaultsAsync(string templateId, CancellationToken cancellationToken = default) => Task.FromResult(Defaults);
        public Task<WMLocalTemplateResult> DeleteLocalAsync(WMTemplateList template, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<WMLocalTemplateResult> UndoDeleteLocalAsync(string undoToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
