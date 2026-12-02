using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTemplateFavoritesTests
{
    [AvaloniaFact]
    public async Task MenuAndSidebarFavorites_ActivateFavoritesSectionFilterLocallyAndSyncCardHeart()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-favorites-ui", Guid.NewGuid().ToString("N"));
        using var bmp = new SKBitmap(80, 60);
        bmp.Erase(SKColors.SteelBlue);
        using var png = bmp.Encode(SKEncodedImageFormat.Png, 100);
        var previewUrl = "data:image/png;base64," + Convert.ToBase64String(png.ToArray());

        var alpha = new WMZipedTemplate { WatermarkId = "FAV-ALPHA", Name = "胶片边框", UserDisplayName = "摄影师A", Src = previewUrl, DownloadTimes = 42 };
        var beta = new WMZipedTemplate { WatermarkId = "FAV-BETA", Name = "极简留白", UserDisplayName = "摄影师B", Src = previewUrl, DownloadTimes = 128 };
        var market = new FakeMarketplace
        {
            MarketItems = [alpha, beta],
            FavoriteItems = [alpha, beta]
        };
        var accounts = new FakeAccounts(authenticated: true);
        var window = new PhotoWorkspaceWindow(workingRoot: root, accounts: accounts, marketplace: market) { Width = 1200, Height = 760 };
        window.Show();
        try
        {
            // 1. Enter Favorites from top menu: 模板 -> 模板收藏
            var templateMenuButton = window.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "desktop-titlebar-menu-templates");
            var favoritesMenuItem = templateMenuButton.ContextMenu!.Items.OfType<MenuItem>()
                .Single(item => item.Header as string == "模板收藏");
            favoritesMenuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            window.UpdateLayout();

            var shell = window.GetVisualDescendants().OfType<DesktopAuxiliaryShell>().Single();
            var view = window.GetVisualDescendants().OfType<TemplateMarketControls>().Single();
            await WaitAsync(() => shell.IsVisible && view.IsEffectivelyVisible && market.FavoriteCalls == 1 && Cards(view).Length == 2);

            Assert.Equal("模板收藏", shell.CurrentTitle);
            var titleText = window.GetVisualDescendants().OfType<TextBlock>()
                .Single(t => AutomationProperties.GetAutomationId(t) == "desktop-titlebar-page-title");
            Assert.Equal("模板收藏", titleText.Text);

            var favRoute = SidebarButton(shell, "模板收藏");
            Assert.Contains("active", favRoute.Classes);
            Assert.False(ControlById(view, "market-tabs").IsVisible);
            Assert.False(ControlById(view, "market-submit").IsVisible);
            Assert.True(ControlById(view, "market-favorites-hint").IsVisible);
            Assert.Equal("共 2 个收藏模板", ((TextBlock)ControlById(view, "market-favorites-hint")).Text);

            // 2. Local search filters favorites without triggering market queries
            var searchBox = Assert.IsType<TextBox>(ControlById(view, "market-input"));
            searchBox.Text = "胶片";
            window.UpdateLayout();
            Assert.Single(Cards(view));
            Assert.Equal("筛选结果 1 / 2 个模板", ((TextBlock)ControlById(view, "market-favorites-hint")).Text);
            Assert.Empty(market.Queries);

            // No-match filter shows clear search action
            searchBox.Text = "不存在的模板";
            window.UpdateLayout();
            Assert.Empty(Cards(view));
            Assert.Contains("没有找到匹配的收藏模板", AllTexts(view));
            var clearAction = view.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && AutomationProperties.GetAutomationId(b) == "market-empty-action" && AutomationProperties.GetName(b) == "清除搜索");
            clearAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.Equal("", searchBox.Text);
            Assert.Equal(2, Cards(view).Length);

            // 3. Unfavorite via card heart button removes item immediately
            var firstHeart = view.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "market-card-favorite"
                    && AutomationProperties.GetName(b) == "取消收藏模板 胶片边框");
            Assert.Contains("favorited", firstHeart.Classes);
            firstHeart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => Cards(view).Length == 1);
            Assert.False(market.LastFavoriteValue);
            Assert.Equal("FAV-ALPHA", market.LastFavoriteItem?.WatermarkId);
            Assert.Equal("共 1 个收藏模板", ((TextBlock)ControlById(view, "market-favorites-hint")).Text);

            // 4. Switch to Market from sidebar, verify preview bitmap is reused and heart button toggles favorite back on
            await WaitAsync(() => view.GetVisualDescendants().OfType<Image>().Any(img => img.Source is not null));
            var betaThumbnail = view.GetVisualDescendants().OfType<Image>().Single(img => img.Source is not null).Source;
            var marketRoute = SidebarButton(shell, "模板市场");
            marketRoute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => market.Queries.Count == 1 && ControlById(view, "market-tabs").IsVisible && Cards(view).Length == 2);
            Assert.Equal("模板市场", shell.CurrentTitle);
            Assert.Contains("active", marketRoute.Classes);
            Assert.DoesNotContain("active", favRoute.Classes);
            Assert.Contains(view.GetVisualDescendants().OfType<Image>(), img => ReferenceEquals(img.Source, betaThumbnail));

            var alphaHeartInMarket = view.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "market-card-favorite"
                    && AutomationProperties.GetName(b) == "收藏模板 胶片边框");
            Assert.DoesNotContain("favorited", alphaHeartInMarket.Classes);
            alphaHeartInMarket.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => alphaHeartInMarket.Classes.Contains("favorited"));
            Assert.True(market.LastFavoriteValue);

            // 5. Switch back to Favorites from sidebar: both items appear again
            market.FavoriteItems = [alpha, beta];
            favRoute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => market.FavoriteCalls == 2 && !ControlById(view, "market-tabs").IsVisible && Cards(view).Length == 2);
            Assert.Equal("模板收藏", shell.CurrentTitle);
            Assert.Contains("active", favRoute.Classes);
        }
        finally
        {
            window.Close();
            await WaitAsync(() => !window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    public async Task FavoritesStates_ShowLoginRetryEmptyAndBrowseMarketAction()
    {
        var market = new FakeMarketplace
        {
            FavoriteResultOverride = new(WMTemplateMarketplaceStatus.LoginRequired, [], "登录后可同步收藏模板。")
        };
        var loginCalls = 0;
        var browseCalls = 0;
        await using var view = new TemplateMarketControls(market, _ => false, () => false,
            (_, _) => Task.FromResult<Bitmap?>(null));
        view.LoginRequested += () => loginCalls++;
        view.BrowseMarketRequested += () => { browseCalls++; return Task.CompletedTask; };
        var window = new Window { Content = view, Width = 1100, Height = 700 };
        window.Show();
        try
        {
            // LoginRequired state
            await view.ShowFavoritesAsync();
            window.UpdateLayout();
            Assert.Equal(1, loginCalls);
            Assert.Contains("登录后查看收藏模板", AllTexts(view));
            ClickButton(view, "立即登录");
            Assert.Equal(2, loginCalls);

            // Failure state with retry
            market.FavoriteResultOverride = new(WMTemplateMarketplaceStatus.Failed, [], "网络异常");
            await view.ShowFavoritesAsync();
            window.UpdateLayout();
            Assert.Contains("收藏列表加载失败", AllTexts(view));
            Assert.Contains("网络异常", AllTexts(view));

            // Retry transitions to empty favorites state
            market.FavoriteResultOverride = new(WMTemplateMarketplaceStatus.Succeeded, []);
            ClickButton(view, "重新加载");
            await WaitAsync(() => AllTexts(view).Contains("还没有收藏的模板"));
            ClickButton(view, "去模板市场逛逛");
            Assert.Equal(1, browseCalls);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task LeavingFavoritesCancelsInFlightRequest()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-favorites-cancel", Guid.NewGuid().ToString("N"));
        var pending = new TaskCompletionSource<WMTemplateMarketplacePageResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tokenSource = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var market = new FakeMarketplace
        {
            FavoritesHandler = token => { tokenSource.TrySetResult(token); return pending.Task; }
        };
        var window = new PhotoWorkspaceWindow(workingRoot: root, accounts: new FakeAccounts(authenticated: true), marketplace: market) { Width = 1100, Height = 700 };
        window.Show();
        try
        {
            var templateMenuButton = window.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "desktop-titlebar-menu-templates");
            var favoritesMenuItem = templateMenuButton.ContextMenu!.Items.OfType<MenuItem>()
                .Single(item => item.Header as string == "模板收藏");
            favoritesMenuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            var token = await tokenSource.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(token.IsCancellationRequested);

            var shell = window.GetVisualDescendants().OfType<DesktopAuxiliaryShell>().Single();
            SidebarButton(shell, "图标与字体").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => token.IsCancellationRequested);
            Assert.True(token.IsCancellationRequested);
        }
        finally
        {
            pending.TrySetCanceled();
            window.Close();
            await WaitAsync(() => !window.IsVisible);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static Border[] Cards(Control root) => root.GetVisualDescendants().OfType<Border>()
        .Where(b => AutomationProperties.GetAutomationId(b) == "market-card").ToArray();

    private static Control ControlById(Control root, string id) => root.GetVisualDescendants().OfType<Control>()
        .Single(c => AutomationProperties.GetAutomationId(c) == id);

    private static Button SidebarButton(DesktopAuxiliaryShell shell, string name) => shell.GetVisualDescendants().OfType<Button>()
        .Single(b => b.Classes.Contains("auxiliary-route") && AutomationProperties.GetName(b) == name);

    private static void ClickButton(Control root, string name)
    {
        var button = root.GetVisualDescendants().OfType<Button>()
            .Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static string[] AllTexts(Control root) => root.GetVisualDescendants().OfType<TextBlock>()
        .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
        .Select(t => t.Text!).ToArray();

    private static async Task WaitAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(15);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition());
    }

    private sealed class FakeMarketplace : IWMTemplateMarketplaceService
    {
        public List<WMTemplateMarketplaceQuery> Queries { get; } = [];
        public WMZipedTemplate[] MarketItems { get; set; } = [];
        public WMZipedTemplate[] FavoriteItems { get; set; } = [];
        public WMTemplateMarketplacePageResult? FavoriteResultOverride { get; set; }
        public Func<CancellationToken, Task<WMTemplateMarketplacePageResult>>? FavoritesHandler { get; set; }
        public int FavoriteCalls { get; private set; }
        public WMZipedTemplate? LastFavoriteItem { get; private set; }
        public bool LastFavoriteValue { get; private set; }

        public Task<WMTemplateMarketplacePageResult> SearchAsync(WMTemplateMarketplaceQuery query, CancellationToken cancellationToken = default)
        {
            Queries.Add(query);
            return Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded, MarketItems));
        }

        public Task<WMTemplateMarketplacePageResult> GetFavoritesAsync(CancellationToken cancellationToken = default)
        {
            FavoriteCalls++;
            if (FavoritesHandler is not null) return FavoritesHandler(cancellationToken);
            if (FavoriteResultOverride is not null) return Task.FromResult(FavoriteResultOverride);
            return Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded, FavoriteItems));
        }

        public Task<WMTemplateMarketplaceResult> SetFavoriteAsync(WMZipedTemplate template, bool favorite, CancellationToken cancellationToken = default)
        {
            LastFavoriteItem = template;
            LastFavoriteValue = favorite;
            return Task.FromResult(new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded));
        }

        public Task<WMTemplateMarketplaceResult> SetRecommendedAsync(WMZipedTemplate template, bool recommended, CancellationToken cancellationToken = default)
            => Task.FromResult(new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded));

        public Task<WMTemplateMarketplaceResult> DownloadAsync(WMZipedTemplate template, CancellationToken cancellationToken = default)
            => Task.FromResult(new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded));

        public Task<WMLocalTemplateResult> CreateLocalAsync(IWMPhotoImportSource source, string name, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<WMLocalTemplateResult> CreateLocalAsync(WMNewPosterTemplateOptions options, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<WMTemplateMarketplaceResult> UploadLocalAsync(WMTemplateUploadRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded));

        public Task<WMTemplateUploadDefaults?> GetUploadDefaultsAsync(string templateId, CancellationToken cancellationToken = default)
            => Task.FromResult<WMTemplateUploadDefaults?>(null);

        public Task<WMLocalTemplateResult> DeleteLocalAsync(WMTemplateList template, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<WMLocalTemplateResult> UndoDeleteLocalAsync(string undoToken, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeAccounts(bool authenticated) : IWMAccountService
    {
        public WMAccountState State { get; private set; } = authenticated
            ? new(true, "user-1", "测试摄影师", "tester@example.com", null, false, 1, null)
            : new(false, null, "轻影用户", null, null, false, 0, null);
        public event Action? Changed;
        public Task RefreshAsync(CancellationToken cancellationToken = default) { Changed?.Invoke(); return Task.CompletedTask; }
        public Task<WMAccountResult> LoginAsync(WMLoginRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new WMAccountResult(true));
        public Task<WMAccountResult> RegisterAsync(WMRegisterRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new WMAccountResult(true));
        public Task<WMAccountResult> RecoverPasswordAsync(WMRecoverPasswordRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new WMAccountResult(true));
        public Task<WMAccountResult> ChangePasswordAsync(WMChangePasswordRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new WMAccountResult(true));
        public Task<WMAccountResult> DeleteAccountAsync(WMDeleteAccountRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new WMAccountResult(true));
        public Task<WMAccountResult> SendVerificationCodeAsync(string email, CancellationToken cancellationToken = default) => Task.FromResult(new WMAccountResult(true));
        public Task SignOutAsync() { State = new(false, null, "轻影用户", null, null, false, 0, null); Changed?.Invoke(); return Task.CompletedTask; }
    }
}
