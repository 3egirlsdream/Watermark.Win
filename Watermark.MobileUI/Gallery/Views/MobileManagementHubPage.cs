using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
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
            Child = Bar(Button("返回管理中心", () => _ = navigation.BackAsync(), "arrow-left"), Text("模板库", 16, true), new Border(), 48)
        };
        Surface(templateBack);
        var view = new Grid { RowDefinitions = new("Auto,*"), Children = { templateBack } };
        Grid.SetRow(navigation, 1); view.Children.Add(navigation);
        Content = view;
    }

    private Control CreateMenu()
    {
        var body = Column(8);
        body.Margin = new(12, 0);
        body.Children.Add(Bar(Button("返回图库", () => _ = gallery.RunAsync(async () => await gallery.PopPageAsync()), "arrow-left"),
            Text("管理与设置", 20, true), new Border(), 52));
        Add("模板库", "squares-four", OpenTemplates);
        Add("个人图标与字体", "text-aa", OpenResources);
        Add("账户", "user", OpenAccount);
        if (!services.Capabilities.IsMacAppStore) Add("会员", "crown", OpenMembership);
        Add("设置", "gear-six", OpenSettings);
        Add("设备诊断", "pulse", OpenDiagnostics);
        return Scroll(body);

        void Add(string label, string icon, Action run)
        {
            var command = Button(label, run);
            command.Content = Bar(Icon(icon), Text(label, 15, true), Icon("caret-right", 16), 54);
            command.HorizontalAlignment = HorizontalAlignment.Stretch;
            command.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            command.Padding = new(12, 0);
            command.CornerRadius = StudioTheme.RadiusLg;
            Token(command, global::Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "SurfaceBrush");
            body.Children.Add(command);
        }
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
        if (!disposed && navigation.CurrentPage is MobileTemplatesPage page) page.RefreshAccount();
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
        navigation.ApplySafeArea(templateBack.IsVisible ? new(padding.Left, 0, padding.Right, padding.Bottom) : padding);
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
