using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Watermark.Avalonia;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>Platform adapters and application-owned services. The view releases assets, templates and workspace after its pages drain.</summary>
public sealed record MobileApplicationServices
{
    public required WMNativeWorkspaceHost Workspace { get; init; }
    public required WMNativeTemplateLibraryHost Templates { get; init; }
    public required IWMPhotoPicker Photos { get; init; }
    public required IWMPosterAssetLibrary Assets { get; init; }
    public required Func<string, Stream?> OpenAssetPreview { get; init; }
    public required IWMAccountService Accounts { get; init; }
    public required IWMTemplateMarketplaceService Marketplace { get; init; }
    public required IWMAdminDashboardService Admin { get; init; }
    public required IWMMembershipService Membership { get; init; }
    public required IWMAppSettingsService Settings { get; init; }
    public required IWMCacheMaintenanceService Cache { get; init; }
    public required IWMAppUpdateService Updates { get; init; }
    public required IWMResourceLibraryService Resources { get; init; }
    public required IWMExternalActionService External { get; init; }
    public required IWMApplicationStartupService Startup { get; init; }
    public required IWMHostCapabilities Capabilities { get; init; }
    public required NativeDiagnosticsServices Diagnostics { get; init; }
    public IWMSystemBackDispatcher Back { get; init; } = new WMSystemBackDispatcher();
    public IWMHapticFeedback? Haptic { get; init; }
    public bool IsAndroid { get; init; } = OperatingSystem.IsAndroid();
}

/// <summary>The mobile application: privacy gate, retained roots and all native workspace categories over one shared host.</summary>
public sealed class MobileApplicationView : UserControl, IMobileAsyncPage, IAsyncDisposable, IMobileSafeAreaAware
{
    private readonly MobileApplicationServices services;
    private readonly CancellationTokenSource lifetime = new();
    private readonly MobileTaskGroup operations = new();
    private MobileMaintenanceActions? maintenance;
    private MobileCreateControls? create;
    private MobileTemplatesPage? templates;
    private MobileProfilePage? profile;
    private bool disposed, opening;
    private Task? startup;
    public MobilePrivacyStartupGate Privacy { get; }
    public MobileShell? Shell { get; private set; }
    public Task PendingAction { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public Task PendingRecents { get; private set; } = Task.CompletedTask;
    public Task SuspendAsync(CancellationToken token = default) => disposed ? Task.CompletedTask : operations.Run(async () =>
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
        if (Shell?.CurrentPage is MobileTemplateDesignerPage editor) await editor.SuspendAsync(linked.Token);
    });

    public MobileApplicationView(MobileApplicationServices services)
    {
        this.services = services; TopLevel.SetAutoSafeAreaPadding(this, false);
        Privacy = new(services.Settings, new Startup(this), services.External, CreateShell, services.Back);
        Content = Privacy; services.Accounts.Changed += AccountChanged;
    }
    private Control CreateShell()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        Shell = new(CreateRoot, services.Back);
        maintenance = new(services.Cache, services.Updates, services.External, Shell, services.IsAndroid);
        maintenance.CacheCleared += CacheCleared;
        Shell.SettingsRequested += OpenSettings;
        Shell.RecentSessionRequested += OpenRecent;
        PendingRecents = operations.Run(async () =>
        {
            try { var recent = await services.Workspace.Sessions.ListRecentAsync(3, lifetime.Token); if (!disposed) Shell.SetRecentSessions(recent); }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception ex) { Notice(ex.Message, true); }
        });
        return Shell;
    }
    private void OpenSettings() => PendingAction = operations.Run(async () =>
    {
        if (disposed || Shell is null || Shell.CurrentPage is MobileSettingsPage) return;
        if (await Shell.NavigateAsync(MobileSection.Profile, resetCurrent: true) && !disposed) profile?.OpenSettings();
    });
    private void OpenRecent(string id) => PendingAction = operations.Run(async () =>
    {
        if (disposed || Shell is null) return;
        if (await Shell.NavigateAsync(MobileSection.Create, resetCurrent: true) && !disposed) await OpenWorkspaceAsync(id);
    });
    private Control CreateRoot(MobileSection section)
    {
        switch (section)
        {
            case MobileSection.Create:
                create = new(services.Photos, new WMWorkspaceLauncher(services.Workspace.Sessions, services.Workspace.Traces),
                    services.Workspace.Sessions, id => OpenWorkspaceAsync(id), services.Haptic);
                create.Notice += Notice; return create;
            case MobileSection.Templates:
                templates = new(services.Templates, services.Marketplace, services.Workspace, services.Assets, services.Photos,
                    Shell!, OpenWorkspaceAsync, services.Haptic, services.Back, OpenPreview);
                templates.LoginRequested += OpenLogin; return templates;
            case MobileSection.Profile:
                profile = new(services.Accounts, services.Settings, services.Admin, maintenance!, Shell!,
                    destination => throw new ArgumentOutOfRangeException(nameof(destination), destination, "没有对应的移动页面。"),
                    services.Membership, services.Capabilities, services.Diagnostics, services.Resources, services.Haptic, services.Back);
                profile.ResourceLibraryChanged += ReloadResourcesAsync; return profile;
            default: throw new ArgumentOutOfRangeException(nameof(section));
        }
    }
    private Stream? OpenPreview(string url) => services.OpenAssetPreview(url) ?? services.Workspace.Surfaces.OpenRead(url) ?? services.Templates.Surfaces.OpenRead(url);
    private void Notice(string message, bool error) { if (!disposed) Shell?.ShowToast(message, error); }
    private void OpenLogin()
    {
        if (disposed || Shell is null) return;
        var page = new MobileAccountPage(services.Accounts, services.External, Shell, NativeAccountMode.Login);
        if (!Shell.Push(page, handlesBottomSafeArea: true)) page.Dispose();
    }
    private void AccountChanged() => Dispatcher.UIThread.Post(() => { if (!disposed) templates?.RefreshAccount(); });
    private void CacheCleared(WMCacheArea area)
    {
        if (!disposed && area == WMCacheArea.MarketPreviews) templates?.ResetPreviewCache();
    }
    private Task ReloadResourcesAsync() => operations.Run(async () =>
    {
        if (!disposed) await services.Templates.Library.ForceReloadAsync(lifetime.Token);
    });
    private Task StartAsync(CancellationToken token)
    {
        // The shared service's waiter is cancelable. Own the underlying startup until its resources have settled.
        startup ??= operations.Run(async () =>
        {
            await services.Startup.InitializeAfterPrivacyConsentAsync();
            if (!disposed) await services.Templates.Library.ForceReloadAsync(lifetime.Token);
        });
        return startup.WaitAsync(token);
    }
    public Task OpenWorkspaceAsync(string id, CancellationToken token = default)
    {
        if (disposed || opening || Shell is null || Shell.IsNavigating || Shell.Dialogs.Count > 0 || Shell.NavigationDepth > 0) return Task.CompletedTask;
        opening = true;
        return PendingAction = operations.Run(async () =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
            try
            {
                // A template-card launch already owns the decoded pixels and final preview. Transfer that live session.
                var opened = services.Workspace.Controller.IsSessionOpen(id) || await services.Workspace.OpenAsync(id, linked.Token);
                if (!opened || services.Workspace.Controller.State.Recovery is { Issues.Count: > 0 })
                {
                    if (!disposed && services.Workspace.Controller.State.Recovery is { } recovery)
                    {
                        var page = new MobileWorkspaceRecoveryPage(recovery, Shell, RecoverAsync, CloseRecoveryAsync);
                        if (!Shell.Push(page, handlesBottomSafeArea: true)) page.Dispose();
                    }
                    else Notice(services.Workspace.Controller.State.ErrorMessage ?? "无法打开工作台会话。", true);
                    return;
                }
                linked.Token.ThrowIfCancellationRequested();
                if (!disposed) await PushWorkspaceAsync(linked.Token);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested) { }
            catch (Exception ex) { Notice(ex.Message, true); }
            finally { opening = false; }
        });
    }
    private async Task PushWorkspaceAsync(CancellationToken token = default)
    {
        if (services.Workspace.Controller.State.Mode == WMWorkspaceMode.TemplateDesign) { await PushTemplateWorkspaceAsync(token); return; }
        var host = services.Workspace; var thumbnails = new MobileWorkspaceThumbnailCache(host);
        MobileWorkspaceDock? dock = null; MobileWorkspacePage? page = null;
        try
        {
            dock = new(host, new Dictionary<WMWorkspaceMode, Func<MobileWorkspaceCategory>>
            {
                [WMWorkspaceMode.Template] = () => new MobileTemplateCategory(host, services.Templates, services.Assets, services.Haptic, services.Back, OpenPreview),
                [WMWorkspaceMode.ColorGrade] = () => new MobileColorCategory(host, services.Photos, Shell!.Dialogs, services.Haptic, services.Back),
                [WMWorkspaceMode.MultiFrame] = () => new MobileMultiFrameCategory(host, thumbnails, services.Haptic),
                [WMWorkspaceMode.Collage] = () => new MobileCollageCategory(host, thumbnails, services.Haptic)
            }, services.Haptic);
            page = new(host, Shell!, dock, services.Haptic, services.Back, thumbnails);
            if (!Shell!.Push(page, handlesBottomSafeArea: true))
            { page.Dispose(); await page.PendingDisposal; await host.Controller.CloseAsync(); }
        }
        catch
        {
            try
            {
                if (page is not null) { page.Dispose(); await page.PendingDisposal; }
                else { dock?.Dispose(); if (dock is not null) await dock.PendingDisposal; thumbnails.Dispose(); }
            }
            finally { await host.Controller.CloseAsync(); }
            throw;
        }
    }
    private async Task PushTemplateWorkspaceAsync(CancellationToken token)
    {
        var host = services.Workspace; var state = host.Controller.State; MobileTemplateDesignerPage? page = null;
        try
        {
            page = await MobileTemplateWorkspaceLauncher.CreateAsync(host, services.Templates, services.Assets, OpenPreview, Shell!, services.Haptic, services.Back, token);
            if (disposed || page is null || !Shell!.Push(page, handlesBottomSafeArea: true))
            {
                if (page is not null) { page.Dispose(); await page.PendingDisposal; }
                else await host.Controller.CloseIfCurrentAsync(state.SessionId!, state.SessionGeneration);
            }
        }
        catch
        {
            try { if (page is not null) { page.Dispose(); await page.PendingDisposal; } }
            finally { await host.Controller.CloseIfCurrentAsync(state.SessionId!, state.SessionGeneration); }
            throw;
        }
    }
    private Task RecoverAsync(MobileWorkspaceRecoveryPage page, WMWorkspaceRecoveryRequest request) => operations.Run(async () =>
    {
        if (disposed || opening || Shell is null || !ReferenceEquals(Shell.CurrentPage, page)) return;
        opening = true; page.SetBusy(true);
        try
        {
            if (request.Action == WMWorkspaceRecoveryAction.DiscardSession &&
                !await Shell.Dialogs.ConfirmAsync("放弃这个会话", "确认放弃此会话？原始照片不会删除。", "放弃")) return;
            if (disposed) return;
            var opened = await services.Workspace.RecoverAsync(request, lifetime.Token);
            if (disposed) return;
            if (opened || request.Action == WMWorkspaceRecoveryAction.DiscardSession)
            {
                page.AllowReplacement = true; await Shell.BackAsync();
                if (opened && !disposed) await PushWorkspaceAsync();
            }
            else page.Present(services.Workspace.Controller.State.Recovery);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) { Notice(ex.Message, true); }
        finally { opening = false; page.SetBusy(false); }
    });
    private async Task CloseRecoveryAsync() { if (!disposed) await services.Workspace.Controller.CloseAsync(); }
    public void ApplySafeArea(Thickness padding) => Privacy.ApplySafeArea(padding);
    public void Dispose()
    {
        if (disposed) return; disposed = true; services.Accounts.Changed -= AccountChanged; lifetime.Cancel();
        if (maintenance is not null) { maintenance.CacheCleared -= CacheCleared; maintenance.Dispose(); }
        Privacy.Dispose(); Content = null; PendingDisposal = DrainAsync();
        async Task DrainAsync()
        {
            var errors = new List<Exception>();
            async Task Release(Func<Task> action) { try { await action(); } catch (Exception ex) { errors.Add(ex); } }
            await Release(() => Task.WhenAll(Privacy.PendingDisposal, maintenance?.PendingDisposal ?? Task.CompletedTask, operations.DrainAsync()));
            if (services.Assets is IAsyncDisposable assets) await Release(() => assets.DisposeAsync().AsTask());
            else if (services.Assets is IDisposable disposableAssets) await Release(() => { disposableAssets.Dispose(); return Task.CompletedTask; });
            await Release(() => services.Templates.DisposeAsync().AsTask());
            await Release(() => services.Workspace.DisposeAsync().AsTask()); lifetime.Dispose();
            if (errors.Count > 0) throw new AggregateException(errors);
        }
    }
    public ValueTask DisposeAsync() { Dispose(); return new(PendingDisposal); }
    private sealed class Startup(MobileApplicationView owner) : IWMApplicationStartupService
    { public Task InitializeAfterPrivacyConsentAsync(CancellationToken cancellationToken = default) => owner.StartAsync(cancellationToken); }
}
