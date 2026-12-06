using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Studios;
using Watermark.Shared.Models;
using Watermark.Razor.Workspace;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

/// <summary>Hosts existing management routes in their shared native page navigator.</summary>
public sealed class MobileManagementHubPage : UserControl, IMobileSafeAreaAware, IMobileAsyncPage
{
    private readonly MobileGalleryShell gallery;
    private readonly MobileApplicationServices services;
    private readonly MobileExportPreferencesStore exportPreferences;
    private readonly string cacheDir;
    private readonly MobilePageNavigator navigation;
    private readonly MobileMaintenanceActions maintenance;
    private readonly WMSystemBackDispatcher back = new();
    private readonly Border templateBack;
    private readonly Border accountHero = new();
    private Border? menuTopBar;
    private Control? menuRoot;
    private readonly CancellationTokenSource lifetime = new();
    private readonly MobileTaskGroup work = new();
    private Thickness safe;
    private bool disposed;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public bool IsEditing => !disposed && navigation.CurrentPage is MobileTemplateDesignerPage;
    public MobilePageNavigator Navigation => navigation;
    public MobileMaintenanceActions Maintenance => maintenance;
    internal MobileOverlayHost Dialogs => navigation.Dialogs;

    public MobileManagementHubPage(MobileGalleryShell gallery, MobileApplicationServices services, MobileExportPreferencesStore exportPreferences, string cacheDir)
    {
        this.cacheDir = cacheDir;
        this.gallery = gallery;
        this.services = services;
        this.exportPreferences = exportPreferences;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        navigation = new(CreateMenu(), back);
        Token(navigation, BackgroundProperty, "WindowBackgroundBrush");
        maintenance = new(services.Cache, services.Updates, services.External, navigation, services.IsAndroid, services.StagingCache);
        services.Accounts.Changed += OnAccountChanged;
        maintenance.CacheCleared += OnCacheCleared;
        navigation.Changed += UpdateChrome;
        templateBack = new Border
        {
            IsVisible = false, VerticalAlignment = VerticalAlignment.Top, ZIndex = 2,
            BorderThickness = new(0, 0, 0, 0.8),
            Child = Bar(Button("返回管理中心", () => _ = navigation.BackAsync(), "caret-left"), Text("模板库", 17, true), new Border { Width = 44 }, 50)
        };
        ((TextBlock)((Grid)templateBack.Child!).Children[1]).HorizontalAlignment = HorizontalAlignment.Center;
        Surface(templateBack);
        BorderLine(templateBack);
        var view = new Grid { RowDefinitions = new("Auto,*"), Children = { templateBack } };
        Grid.SetRow(navigation, 1); view.Children.Add(navigation);
        Content = view;
    }

    private Control CreateMenu()
    {
        var topBar = new Border { BorderThickness = new(0, 0, 0, 0.8) };
        menuTopBar = topBar;
        Surface(topBar);
        BorderLine(topBar);
        var headerTitle = Text("管理与设置", 17, true);
        headerTitle.HorizontalAlignment = HorizontalAlignment.Center;
        var headerBar = Bar(Button("返回图库", () => _ = gallery.RunAsync(async () => await gallery.PopPageAsync()), "caret-left"),
            headerTitle, new Border { Width = 44 }, 50);
        headerBar.Margin = new Thickness(6, 0);
        topBar.Child = headerBar;

        RefreshAccountHero();
        var body = Column(8,
            accountHero,
            SectionLabel("创作资源", new Thickness(12, 12, 0, 4)),
            GroupCard(
                HubRow("模板库", "管理本地模板、模板市场与收藏", "squares-four", AppleBlue, OpenTemplates),
                HubRow("个人图标与字体", "自定义相机 Logo 图标与字体库", "text-aa", AppleGreen, OpenResources)),
            SectionLabel("账号与权益", new Thickness(12, 12, 0, 4)),
            services.Capabilities.IsMacAppStore
                ? GroupCard(HubRow("账户", "登录状态、密码与账号安全", "user", AppleIndigo, OpenAccount))
                : GroupCard(
                    HubRow("账户", "登录状态、密码与账号安全", "user", AppleIndigo, OpenAccount),
                    HubRow("会员", "查看会员权益与订阅服务", "crown", AppleOrange, OpenMembership)),
            SectionLabel("系统与维护", new Thickness(12, 12, 0, 4)),
            GroupCard(
                HubRow("设置", "EXIF 解析、处理线程、缓存与更新", "gear-six", MobileVisuals.Secondary, OpenSettings),
                HubRow("设备诊断", "设备参数、RAW 解码与运行日志", "pulse", ApplePurple, OpenDiagnostics)));
        body.Margin = new Thickness(16, 14, 16, 28);
        body.MaxWidth = 680;

        var layout = new Grid { RowDefinitions = new("Auto,*") };
        layout.Children.Add(topBar);
        var scroller = Scroll(body);
        Grid.SetRow(scroller, 1);
        layout.Children.Add(scroller);
        menuRoot = layout;
        return layout;
    }

    private void RefreshAccountHero()
    {
        var state = services.Accounts.State;
        var title = state.IsAuthenticated ? state.DisplayName : "登录或注册轻影账号";
        var subtitle = state.IsAuthenticated
            ? $"{(string.IsNullOrWhiteSpace(state.UserName) ? "已登录" : state.UserName)} · {(state.IsVip ? "会员" : "免费版")}"
            : "登录后可同步云端收藏、模板市场与会员权益";
        var avatar = AppleIconTile(state.IsVip ? "crown" : "user",
            state.IsVip ? AppleOrange : AppleBlue,
            size: 48, iconSize: 23, radius: 24);
        var copy = Column(3, Text(title, 16.5, true), MutedText(subtitle, 12.5));
        copy.VerticalAlignment = VerticalAlignment.Center;
        var chevron = Icon("caret-right", 15);
        Token(chevron, TextElement.ForegroundProperty, "TextMutedBrush");
        var row = new Grid { ColumnDefinitions = new("48,*,16"), ColumnSpacing = 14 };
        row.Children.Add(avatar);
        Grid.SetColumn(copy, 1); row.Children.Add(copy);
        Grid.SetColumn(chevron, 2); row.Children.Add(chevron);

        var heroBtn = MobileMotion.SurfaceButton(Button("账号概览", OpenAccount));
        heroBtn.Content = row;
        heroBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        heroBtn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        heroBtn.Padding = new Thickness(16, 15);
        heroBtn.CornerRadius = new(16);
        heroBtn.BorderThickness = new(0);
        Token(heroBtn, TemplatedControl.BackgroundProperty, "SurfaceBrush");
        accountHero.Child = heroBtn;
    }

    private static Border GroupCard(params Control[] rows) => InsetGroup(58, "SurfaceBrush", rows);

    private static Button HubRow(string label, string subtitle, string icon, IBrush iconFill, Action run)
    {
        var badge = AppleIconTile(icon, iconFill, size: 32, iconSize: 17, radius: 8);
        var copy = Column(2, Text(label, 15.5, false), MutedText(subtitle, 12));
        copy.VerticalAlignment = VerticalAlignment.Center;
        var chevron = Icon("caret-right", 14);
        Token(chevron, TextElement.ForegroundProperty, "TextMutedBrush");
        var row = new Grid { ColumnDefinitions = new("32,*,16"), ColumnSpacing = 12 };
        row.Children.Add(badge);
        Grid.SetColumn(copy, 1); row.Children.Add(copy);
        Grid.SetColumn(chevron, 2); row.Children.Add(chevron);

        var command = MobileMotion.RowButton(Button(label, run));
        command.Content = row;
        command.HorizontalAlignment = HorizontalAlignment.Stretch;
        command.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        command.MinHeight = 58;
        command.Padding = new Thickness(14, 10);
        command.CornerRadius = new(0);
        return command;
    }

    private void Open(Control page)
    {
        if (!navigation.Push(page, handlesBottomSafeArea: true) && page is IDisposable disposable) disposable.Dispose();
    }

    private void OpenAccount() => OpenAccount(NativeAccountMode.Login);
    public void OpenAccount(NativeAccountMode mode) => Open(new MobileAccountPage(services.Accounts, services.External, navigation, mode));
    public void OpenSettings() => Open(new MobileSettingsPage(services.Accounts, services.Settings, maintenance, navigation, NavigateSettings, services.Haptic, back));
    private void OpenResources()
    {
        var page = new MobileResourcesPage(services.Resources, navigation);
        page.AssetsChanged += () => work.Run(() => services.Templates.Library.ForceReloadAsync(lifetime.Token));
        Open(page);
    }
    private void OpenMembership() => Open(new MobileMembershipPage(services.Membership, services.Accounts,
        services.External, services.Capabilities, navigation));
    private void OpenDiagnostics() => Open(new MobileDiagnosticsPage(services.Diagnostics, navigation));
    public void NavigateSettings(MobileProfileDestination destination)
    {
        switch (destination)
        {
            case MobileProfileDestination.Membership:
                if (services.Capabilities.IsMacAppStore) OpenSettings(); else OpenMembership();
                break;
            case MobileProfileDestination.Resources: OpenResources(); break;
            case MobileProfileDestination.Diagnostics: OpenDiagnostics(); break;
            case MobileProfileDestination.Privacy:
                Open(new MobilePrivacyPolicyPage(services.External, async () => await navigation.BackAsync(), (message, error) => navigation.ShowToast(message, error))); break;
            case MobileProfileDestination.Admin:
                if (!services.Admin.IsAuthorized) { navigation.ShowToast("当前账号没有运营看板权限。", true); break; }
                Open(new MobileAdminDashboardPage(services.Admin, services.Accounts, navigation)); break;
        }
    }

    private void OpenTemplates()
    {
        var page = new MobileTemplatesPage(services.Templates, services.Marketplace, services.Workspace,
            services.Assets, services.Photos, navigation, UseTemplateAsync, services.Haptic, back, OpenPreview);
        page.LoginRequested += OpenAccount;
        page.Notice += (message, error) => navigation.ShowToast(message, error);
        Open(page);
    }

    private Stream? OpenPreview(string url) =>
        services.OpenAssetPreview(url) ?? services.Workspace.Surfaces.OpenRead(url) ?? services.Templates.Surfaces.OpenRead(url);

    private Task UseTemplateAsync(WMCanvas canvas, IReadOnlyList<IWMPhotoImportSource> photos, CancellationToken token) =>
        work.Run(async () =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
            linked.Token.ThrowIfCancellationRequested();
            var selection = new MobileTemplateSelection(canvas, photos);
            var context = new MobileStudioLaunchContext([], null, false, false) { Template = selection };
            MobileStudioPage page = selection.IsCollage
                ? new MobileCollageStudioPage(services, gallery, exportPreferences, cacheDir, context, linked.Token)
                : new MobileWatermarkStudioPage(services, gallery, exportPreferences, cacheDir, context, linked.Token);
            gallery.PushPage(page);
            // The picker owns the streams until this callback returns.
            await page.Initialization;
        });

    private void OnAccountChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (disposed) return;
        RefreshAccountHero();
        if (navigation.CurrentPage is MobileTemplatesPage page) page.RefreshAccount();
    });

    private void OnCacheCleared(WMCacheArea area)
    {
        if (!disposed && area == WMCacheArea.MarketPreviews && navigation.CurrentPage is MobileTemplatesPage page) page.ResetPreviewCache();
    }

    internal bool TryHandleNestedBack() => !disposed && back.TryDispatch();

    private void UpdateChrome()
    {
        templateBack.IsVisible = navigation.CurrentPage is MobileTemplatesPage;
        ApplySafeArea(safe);
        gallery.UpdateAppearance();
    }

    public void ApplySafeArea(Thickness padding)
    {
        safe = padding;
        templateBack.Padding = new(padding.Left, padding.Top, padding.Right, 0);
        var onMenu = ReferenceEquals(navigation.CurrentPage, menuRoot);
        if (menuTopBar is not null) menuTopBar.Padding = onMenu ? new(padding.Left, padding.Top, padding.Right, 0) : default;
        navigation.ApplySafeArea(templateBack.IsVisible || onMenu ? new(padding.Left, 0, padding.Right, padding.Bottom) : padding);
    }

    public Task SuspendAsync(CancellationToken ct = default) => disposed ? Task.CompletedTask : work.Run(() =>
        navigation.CurrentPage is MobileTemplateDesignerPage editor ? editor.SuspendAsync(ct) : Task.CompletedTask);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; lifetime.Cancel();
        services.Accounts.Changed -= OnAccountChanged;
        maintenance.CacheCleared -= OnCacheCleared;
        navigation.Changed -= UpdateChrome;
        maintenance.Dispose(); navigation.Dispose();
        PendingDisposal = DrainAsync();
    }

    private async Task DrainAsync()
    {
        try { await Task.WhenAll(work.DrainAsync(), navigation.PendingDisposal, maintenance.PendingDisposal); }
        finally { lifetime.Dispose(); }
    }
}
