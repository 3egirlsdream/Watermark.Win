using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileProfileAccountTests
{
    private sealed class ApplicationPhoto : IWMPhotoImportSource
    {
        public string DisplayName => "原图.png"; public string? MimeType => "image/png"; public int Opens, Disposals;
        public ValueTask<Stream> OpenReadAsync(CancellationToken token) { token.ThrowIfCancellationRequested(); Opens++; return ValueTask.FromResult<Stream>(new MemoryStream(Png())); }
        public ValueTask DisposeAsync() { Disposals++; return ValueTask.CompletedTask; }
    }
    private sealed class ApplicationPicker : IWMPhotoPicker
    {
        public int Calls; public CancellationToken Token; public Func<CancellationToken, Task<IReadOnlyList<IWMPhotoImportSource>>> Pick = _ => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([]);
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken cancellationToken = default, WMPhotoPickerPresentation presentation = WMPhotoPickerPresentation.SystemPhotoPicker)
        { Calls++; Token = cancellationToken; return Pick(cancellationToken); }
    }
    private sealed class ApplicationAssets : IWMPosterAssetLibrary, IAsyncDisposable
    {
        public int Disposals; public Func<Task> Release = () => Task.CompletedTask;
        public Task<IReadOnlyList<WMPosterAssetReference>> ListAsync(WMPosterAssetSource source, string templateId, CancellationToken token = default) => Task.FromResult<IReadOnlyList<WMPosterAssetReference>>([]);
        public Task<IReadOnlyList<WMPosterAssetReference>> ImportFromDeviceAsync(CancellationToken token = default) => Task.FromResult<IReadOnlyList<WMPosterAssetReference>>([]);
        public Task RememberUseAsync(WMPosterAssetReference asset, CancellationToken token = default) => Task.CompletedTask;
        public async ValueTask DisposeAsync() { Disposals++; await Release(); }
    }
    private sealed class ApplicationMarket : IWMTemplateMarketplaceService
    {
        public WMTemplateMarketplaceResult Mutation = new(WMTemplateMarketplaceStatus.LoginRequired);
        public Task<WMTemplateMarketplacePageResult> SearchAsync(WMTemplateMarketplaceQuery query, CancellationToken token = default) => Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded, []));
        public Task<WMTemplateMarketplacePageResult> GetFavoritesAsync(CancellationToken token = default) => Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded, []));
        public Task<WMTemplateMarketplaceResult> SetFavoriteAsync(WMZipedTemplate template, bool favorite, CancellationToken token = default) => Task.FromResult(Mutation);
        public Task<WMTemplateMarketplaceResult> SetRecommendedAsync(WMZipedTemplate template, bool value, CancellationToken token = default) => Task.FromResult(Mutation);
        public Task<WMTemplateMarketplaceResult> DownloadAsync(WMZipedTemplate template, CancellationToken token = default) => Task.FromResult(Mutation);
        public Task<WMLocalTemplateResult> CreateLocalAsync(IWMPhotoImportSource source, string name, CancellationToken token = default) => throw new NotSupportedException();
        public Task<WMTemplateMarketplaceResult> UploadLocalAsync(WMTemplateUploadRequest request, CancellationToken token = default) => Task.FromResult(Mutation);
        public Task<WMTemplateUploadDefaults?> GetUploadDefaultsAsync(string id, CancellationToken token = default) => Task.FromResult<WMTemplateUploadDefaults?>(null);
        public Task<WMLocalTemplateResult> DeleteLocalAsync(WMTemplateList template, CancellationToken token = default) => throw new NotSupportedException();
        public Task<WMLocalTemplateResult> UndoDeleteLocalAsync(string token, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
    private sealed class ApplicationFixture : IAsyncDisposable
    {
        public readonly string Root = Path.Combine(Path.GetTempPath(), "watermark-mobile-app-" + Guid.NewGuid().ToString("N"));
        public readonly Settings Settings = new(); public readonly Accounts Accounts = new(); public readonly ApplicationPicker Picker = new();
        public readonly ApplicationAssets Assets = new(); public readonly ApplicationMarket Market = new(); public readonly PrivacyStartup Startup = new();
        public WMNativeWorkspaceHost Workspace = null!; public WMNativeTemplateLibraryHost Templates = null!; public MobileApplicationView View = null!; public Window Window = null!;
        public bool AllowDisposalError;
        public static async Task<ApplicationFixture> CreateAsync(bool accepted = true, Action<ApplicationFixture>? configure = null, int width = 393, int height = 870, bool show = true)
        {
            var f = new ApplicationFixture(); Directory.CreateDirectory(f.Root);
            f.Settings.Load = (_, _) => Task.FromResult(new WMAppSettingsState(false, 3, 8, accepted));
            f.Workspace = new(Path.Combine(f.Root, "workspaces")); f.Templates = new(Path.Combine(f.Root, "library")); configure?.Invoke(f);
            f.View = new(new MobileApplicationServices
            {
                Workspace = f.Workspace, Templates = f.Templates, Photos = f.Picker, Assets = f.Assets, OpenAssetPreview = _ => null,
                Accounts = f.Accounts, Marketplace = f.Market, Admin = new Admin(), Membership = new Membership(), Settings = f.Settings,
                Cache = new Cache(), Updates = new Updates(), Resources = new ResourceLibrary(), External = new External(),
                Startup = f.Startup, Capabilities = new Capabilities(),
                Diagnostics = new(f.Workspace.Diagnostics, f.Workspace.Traces, new DiagnosticReports())
            });
            f.Window = new() { Content = f.View, Width = width, Height = height }; if (show) { f.Window.Show(); await f.View.Privacy.PendingLoad; }
            f.Window.UpdateLayout(); return f;
        }
        public async ValueTask DisposeAsync()
        {
            Window.Close(); View.Dispose();
            try { await View.PendingDisposal; } catch (AggregateException) when (AllowDisposalError) { }
            Directory.Delete(Root, true);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MobileApplication_PrivacyDefersAllRootsAndStartupThenComposesTheRealRetainedPages(bool accepted)
    {
        await using var f = await ApplicationFixture.CreateAsync(accepted: false); Assert.Null(f.View.Shell); Assert.Equal(0, f.Startup.Calls);
        await f.View.Privacy.ChooseAsync(accepted); await f.View.Privacy.PendingStartup;
        var shell = Assert.IsType<MobileShell>(f.View.Shell); var home = Assert.IsType<MobileCreateControls>(shell.CurrentPage); Assert.Equal(accepted ? 1 : 0, f.Startup.Calls);
        Assert.True(await shell.NavigateAsync(MobileSection.Templates)); var templates = Assert.IsType<MobileTemplatesPage>(shell.CurrentPage); await templates.PendingLoad;
        Assert.True(await shell.NavigateAsync(MobileSection.Profile)); var profile = Assert.IsType<MobileProfilePage>(shell.CurrentPage); await profile.PendingLoad;
        profile.OpenSettings(); f.Window.UpdateLayout(); var settings = Assert.IsType<MobileSettingsPage>(shell.CurrentPage); await settings.PendingLoad;
        Click(settings, "隐私协议"); Assert.IsType<MobilePrivacyPolicyPage>(shell.CurrentPage); Assert.True(await shell.BackAsync()); Assert.True(await shell.BackAsync());
        Assert.True(await shell.NavigateAsync(MobileSection.Create)); Assert.Same(home, shell.CurrentPage);
        Assert.True(await shell.NavigateAsync(MobileSection.Templates)); Assert.Same(templates, shell.CurrentPage); Assert.Empty(f.Window.OwnedWindows);
    }

    [AvaloniaTheory]
    [InlineData("套用模板", WMWorkspaceMode.Template, typeof(MobileTemplateCategory))]
    [InlineData("照片调色", WMWorkspaceMode.ColorGrade, typeof(MobileColorCategory))]
    [InlineData("多帧合成", WMWorkspaceMode.MultiFrame, typeof(MobileMultiFrameCategory))]
    [InlineData("照片拼图", WMWorkspaceMode.Collage, typeof(MobileCollageCategory))]
    public async Task MobileApplication_EveryHomeModeOpensTheRealWorkspaceAndReturnsToTheRetainedHomeWithOneImport(string button, WMWorkspaceMode mode, Type category)
    {
        var photo = new ApplicationPhoto(); await using var f = await ApplicationFixture.CreateAsync(configure: f => f.Picker.Pick = _ => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([photo]));
        await f.View.Privacy.PendingStartup; var shell = f.View.Shell!; var home = shell.CurrentPage;
        Click(home, button); await Until(() => shell.CurrentPage is MobileWorkspacePage);
        f.Window.UpdateLayout(); var page = Assert.IsType<MobileWorkspacePage>(shell.CurrentPage); var dock = Assert.Single(page.GetVisualDescendants().OfType<MobileWorkspaceDock>());
        Assert.IsType(category, dock.CurrentCategory); Assert.Equal(mode, f.Workspace.Controller.State.Mode);
        Assert.Equal(1, photo.Opens); Assert.Equal(1, photo.Disposals); Assert.Equal(1, f.Picker.Calls);
        var id = f.Workspace.Controller.State.SessionId!; var before = f.Workspace.Metrics.Snapshot();
        await f.View.OpenWorkspaceAsync(id); Assert.Same(page, shell.CurrentPage); Assert.Equal(1, shell.NavigationDepth);
        Assert.Equal(before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode), f.Workspace.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
        Assert.True(await shell.BackAsync()); await page.PendingDisposal; Assert.Same(home, shell.CurrentPage); Assert.Null(f.Workspace.Controller.GetMediaPreviewUrl(f.Workspace.Controller.State.CurrentMediaId!));
        Assert.Equal(1, photo.Opens); Assert.Empty(f.Window.OwnedWindows);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MobileApplication_ClosingWhileThePickerIgnoresCancellationWaitsAndDisposesTheLateSourceWithoutImporting(bool reentrant)
    {
        var result = new TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>(TaskCreationOptions.RunContinuationsAsynchronously); var photo = new ApplicationPhoto();
        await using var f = await ApplicationFixture.CreateAsync(configure: f => f.Picker.Pick = _ => { if (reentrant) f.View.Dispose(); return result.Task; }); await f.View.Privacy.PendingStartup;
        Click(f.View.Shell!.CurrentPage, "导入照片开始创作"); Assert.Equal(1, f.Picker.Calls); f.View.Dispose();
        Assert.True(f.Picker.Token.IsCancellationRequested); Assert.False(f.View.PendingDisposal.IsCompleted); Assert.Equal(0, f.Assets.Disposals);
        result.SetResult([photo]); await f.View.PendingDisposal;
        Assert.Equal(0, photo.Opens); Assert.Equal(1, photo.Disposals); Assert.Equal(1, f.Assets.Disposals);
        Assert.Empty(await f.Workspace.Sessions.ListRecentAsync());
    }

    [AvaloniaFact]
    public async Task MobileApplication_ClosingWaitsForActualStartupAndThenReleasesResourcesEvenWhenAssetReleaseFails()
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var f = await ApplicationFixture.CreateAsync(configure: f => { f.Startup.Initialize = _ => result.Task; f.Assets.Release = () => Task.FromException(new IOException("asset release failed")); f.AllowDisposalError = true; });
        await Until(() => f.Startup.Calls == 1); f.View.Dispose(); Assert.False(f.View.PendingDisposal.IsCompleted); Assert.Equal(0, f.Assets.Disposals);
        result.SetResult(); var error = await Assert.ThrowsAsync<AggregateException>(() => f.View.PendingDisposal);
        Assert.Contains(error.InnerExceptions, e => e.Message == "asset release failed"); Assert.Equal(1, f.Assets.Disposals);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => f.Workspace.CreateAsync());
    }

    [AvaloniaFact]
    public async Task MobileApplication_MarketLoginRequiredClosesItsDetailsAndReturnsToTheSameMarketAfterLogin()
    {
        await using var f = await ApplicationFixture.CreateAsync(); var shell = f.View.Shell!; Assert.True(await shell.NavigateAsync(MobileSection.Templates));
        var page = Assert.IsType<MobileTemplatesPage>(shell.CurrentPage); await page.PendingLoad;
        var item = new WMZipedTemplate { WatermarkId = "LOGIN", Name = "需要登录的模板" }; page.OpenCloudDetails(item); Click(shell.Dialogs, "下载到本地"); await page.PendingAction;
        Assert.Equal(0, shell.Dialogs.Count); var account = Assert.IsType<MobileAccountPage>(shell.CurrentPage); Assert.Equal(NativeAccountMode.Login, account.Mode);
        Assert.True(await shell.BackAsync()); Assert.Same(page, shell.CurrentPage);
    }

    [AvaloniaFact]
    public async Task MobileApplication_BrokenRecentRemainsReachableAndCanRemoveOnlyTheMissingMediaThroughTheExistingRecoveryService()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var id = await f.Workspace.CreateAsync(); var path = Path.Combine(f.Root, "original.png"); await File.WriteAllBytesAsync(path, Png());
        await f.Workspace.Controller.ImportMediaAsync([new WMPhotoImportSource("original.png", _ => Task.FromResult<Stream>(File.OpenRead(path)))]); var missing = f.Workspace.Controller.State.Media[0]; await f.Workspace.Controller.CloseAsync(); File.Delete(missing.Artifact.FilePath);
        var home = Assert.IsType<MobileCreateControls>(f.View.Shell!.CurrentPage); await home.ReloadRecentAsync(); f.Window.UpdateLayout();
        var recent = Assert.Single(home.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b)?.StartsWith("继续创作 ") == true);
        recent.RaiseEvent(new(global::Avalonia.Controls.Button.ClickEvent)); await Until(() => f.View.Shell!.NavigationDepth == 1);
        f.Window.UpdateLayout(); var recovery = Assert.Single(f.View.GetVisualDescendants().OfType<WorkspaceRecoveryControls>()); Assert.True(recovery.IsVisible);
        Click(recovery, "移除缺失素材并继续"); await Until(() => f.View.Shell!.CurrentPage is MobileWorkspacePage);
        Assert.Empty(f.Workspace.Controller.State.Media); Assert.Null(f.Workspace.Controller.State.Recovery); Assert.True(File.Exists(path));
        Assert.Equal(id, f.Workspace.Controller.State.SessionId);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MobileApplication_DiscardRecoveryRequiresConfirmationAndPreservesTheOriginalPhoto(bool approve)
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var id = await f.Workspace.CreateAsync(); var original = Path.Combine(f.Root, "original.png"); await File.WriteAllBytesAsync(original, Png());
        await f.Workspace.Controller.ImportMediaAsync([new WMPhotoImportSource("original.png", _ => Task.FromResult<Stream>(File.OpenRead(original)))]);
        await f.Workspace.Controller.CloseAsync(); var manifest = Path.Combine(f.Workspace.Sessions.GetSessionDirectory(id), "manifest.json");
        await File.WriteAllTextAsync(manifest, "{broken");
        await File.WriteAllTextAsync(Path.Combine(f.Workspace.Sessions.GetSessionDirectory(id), "manifest.lastgood.bak"), "{broken");
        await f.View.OpenWorkspaceAsync(id); f.Window.UpdateLayout();
        var shell = f.View.Shell!; f.Window.UpdateLayout(); var recovery = Assert.Single(f.View.GetVisualDescendants().OfType<WorkspaceRecoveryControls>()); Click(recovery, "放弃这个会话");
        await Until(() => shell.Dialogs.Count == 1); Click(shell.Dialogs, approve ? "放弃" : "取消");
        await Until(() => approve ? shell.NavigationDepth == 0 : recovery.IsEnabled);
        Assert.Equal(!approve, File.Exists(manifest)); Assert.Equal(approve ? 0 : 1, shell.NavigationDepth); Assert.True(File.Exists(original));
    }

    [AvaloniaTheory]
    [InlineData(320, 700)]
    [InlineData(932, 430)]
    [InlineData(1100, 900)]
    public async Task MobileApplication_ForwardsSafeAreaThroughTheGateToTheNativeShellWithoutDuplicateTopPadding(int width, int height)
    {
        await using var f = await ApplicationFixture.CreateAsync(width: width, height: height); f.View.ApplySafeArea(new(8, 59, 12, 34)); f.Window.UpdateLayout();
        var nav = Assert.Single(f.View.Shell!.GetVisualDescendants().OfType<Border>(), item => AutomationProperties.GetAutomationId(item) == "mobile-app-navigation");
        Assert.Equal(width < 720 ? 108 : height, nav.Bounds.Height); Assert.Equal(34, nav.Padding.Bottom);
        if (width >= 720) Assert.Equal(width < 1024 ? 84 : 220, nav.Bounds.Width);
        var home = Assert.IsType<MobileCreateControls>(f.View.Shell!.CurrentPage); Assert.Equal(new Thickness(0), home.Padding);
        var primary = Button(home, "导入照片开始创作"); var point = primary.TranslatePoint(default, f.Window)!.Value;
        Assert.True(point.X >= 8); Assert.True(point.X + primary.Bounds.Width <= width - 12); Assert.Empty(f.Window.OwnedWindows);
    }

    [AvaloniaFact]
    public async Task MobileApplication_ClosingTheColorReferencePickerDrainsItsCategoryBeforeReleasingApplicationAssets()
    {
        var result = new TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>(TaskCreationOptions.RunContinuationsAsynchronously); var late = new ApplicationPhoto();
        await using var f = await ApplicationFixture.CreateAsync(configure: f => f.Picker.Pick = _ => f.Picker.Calls == 1 ? Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([new ApplicationPhoto()]) : result.Task);
        await f.View.Privacy.PendingStartup; Click(f.View.Shell!.CurrentPage, "照片调色"); await Until(() => f.View.Shell!.CurrentPage is MobileWorkspacePage); f.Window.UpdateLayout();
        var dock = Assert.Single(f.View.GetVisualDescendants().OfType<MobileWorkspaceDock>()); var category = Assert.IsType<MobileColorCategory>(dock.CurrentCategory);
        var pending = category.PickReferenceAsync(); Assert.Equal(2, f.Picker.Calls); f.View.Dispose();
        Assert.False(f.View.PendingDisposal.IsCompleted); Assert.True(f.Picker.Token.IsCancellationRequested); Assert.Equal(0, f.Assets.Disposals);
        result.SetResult([late]); Assert.False(await pending); await f.View.PendingDisposal;
        Assert.Equal(0, late.Opens); Assert.Equal(1, late.Disposals); Assert.Equal(1, f.Assets.Disposals);
    }

    [AvaloniaFact]
    public async Task MobileApplication_UnsupportedRecentVersionHasNoDestructiveRecoveryActionAndBackPreservesItsBytes()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup; var id = await f.Workspace.CreateAsync(); await f.Workspace.Controller.CloseAsync();
        var path = Path.Combine(f.Workspace.Sessions.GetSessionDirectory(id), "manifest.json"); var json = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        json["schemaVersion"] = WMWorkspaceSession.CurrentSchemaVersion + 1; var content = json.ToJsonString(); await File.WriteAllTextAsync(path, content);
        await f.View.OpenWorkspaceAsync(id); f.Window.UpdateLayout(); var recovery = Assert.Single(f.View.GetVisualDescendants().OfType<WorkspaceRecoveryControls>());
        Assert.True(recovery.IsVisible); Assert.Empty(recovery.GetVisualDescendants().OfType<Button>()); Assert.True(await f.View.Shell!.BackAsync());
        Assert.Equal(content, await File.ReadAllTextAsync(path)); Assert.IsType<MobileCreateControls>(f.View.Shell.CurrentPage);
    }

    [AvaloniaFact]
    public async Task MobileApplication_RecoveredBackupRequiresAcknowledgementBeforeOpeningTheWorkspace()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup; var id = await f.Workspace.CreateAsync();
        await f.Workspace.Controller.ImportMediaAsync([new ApplicationPhoto()]); await f.Workspace.Controller.CloseAsync();
        var path = Path.Combine(f.Workspace.Sessions.GetSessionDirectory(id), "manifest.json"); await File.WriteAllTextAsync(path, "{broken");
        await f.View.OpenWorkspaceAsync(id); f.Window.UpdateLayout(); var recovery = Assert.Single(f.View.GetVisualDescendants().OfType<WorkspaceRecoveryControls>());
        Assert.DoesNotContain(f.View.GetVisualDescendants(), visual => visual is MobileWorkspacePage);
        Click(recovery, "恢复上次备份"); await Until(() => f.View.Shell!.CurrentPage is MobileWorkspacePage);
        Assert.Null(f.Workspace.Controller.State.Recovery); Assert.NotNull(JsonNode.Parse(await File.ReadAllTextAsync(path)));
        Assert.Equal(id, f.Workspace.Controller.State.SessionId);
    }

    [AvaloniaFact]
    public async Task MobileApplication_UsingALocalTemplateOpensTheSameCanonicalSessionAndExportsWithoutImportingThePhotoAgain()
    {
        var source = new ApplicationPhoto(); await using var f = await ApplicationFixture.CreateAsync(configure: f => f.Picker.Pick = _ => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([source]));
        await f.View.Privacy.PendingStartup; var original = Path.Combine(f.Root, "default.png"); await File.WriteAllBytesAsync(original, Png());
        var canvas = new WMCanvas { ID = Guid.NewGuid().ToString("N").ToUpperInvariant(), Name = "组合入口模板", LayoutSchemaVersion = 2, Path = original,
            ImageProperties = new() { Show = true }, CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary } }; WMPosterAssetSlots.EnsurePrimary(canvas);
        await f.Templates.Store.SaveAsync(canvas, f.Templates.TemplatesRoot); Assert.True(await f.View.Shell!.NavigateAsync(MobileSection.Templates));
        var library = Assert.IsType<MobileTemplatesPage>(f.View.Shell.CurrentPage); await library.PendingLoad; await library.UseLocalAsync(canvas.ID); f.Window.UpdateLayout();
        Assert.IsType<MobileWorkspacePage>(f.View.Shell.CurrentPage); Assert.Equal("/mobile/templates", f.Workspace.Controller.State.ReturnPath);
        Assert.Equal(1, source.Opens); Assert.Equal(1, source.Disposals);
        // Import prepares the source proxy; applying the template decodes that proxy for the new operation version once.
        Assert.Equal(2, f.Workspace.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
        Assert.Equal(1, f.Workspace.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay));
        var before = f.Workspace.Metrics.Snapshot(); var request = new WMExportRequest([f.Workspace.Controller.State.CurrentMediaId!], WMExportFormat.Png16, null, 100, WMExportDestinationKind.SystemPicker) { DestinationDirectory = Path.Combine(f.Root, "exports") };
        var export = await f.Workspace.Controller.ExportAsync(request); Assert.True(export.IsSuccess, f.Workspace.Controller.State.ErrorMessage);
        using var pixels = SkiaSharp.SKBitmap.Decode(Assert.Single(export.Items).DestinationHandle); Assert.Equal(80, pixels.Width); Assert.Equal(60, pixels.Height); Assert.Equal(SkiaSharp.SKColors.Coral, pixels.GetPixel(40, 30));
        // The first 16-bit export is a different precision target from the 8-bit interactive proxy.
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
            Assert.Equal(1, f.Workspace.Metrics.Snapshot().Calls.GetValueOrDefault(stage) - before.Calls.GetValueOrDefault(stage));
        var completed = f.Workspace.Metrics.Snapshot(); Assert.True((await f.Workspace.Controller.ExportAsync(request)).IsSuccess);
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode }) Assert.Equal(completed.Calls.GetValueOrDefault(stage), f.Workspace.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
        Assert.True(await f.View.Shell.BackAsync()); Assert.Same(library, f.View.Shell.CurrentPage); Assert.True(File.Exists(f.Templates.ConfigPath(canvas.ID)));
    }

    [AvaloniaFact]
    public async Task MobileApplication_LiveTemplateSessionHandoffKeepsTheSameGenerationPreviewAndRenderCounters()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var canvas = new WMCanvas { ID = Guid.NewGuid().ToString("N").ToUpperInvariant(), Name = "纯色模板", LayoutSchemaVersion = 2,
            ImageProperties = new() { Show = false }, BackgroundColor = "#FF0000FF", CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 80, ReferenceHeight = 60 } };
        var id = await new WMNativeTemplateWorkspaceLauncher(f.Workspace).LaunchAsync(canvas, [], "/mobile/templates", keepOpen: true);
        Assert.True(f.Workspace.Controller.IsSessionOpen(id)); var generation = f.Workspace.Controller.State.SessionGeneration; var url = f.Workspace.Controller.State.PreviewUrl; var before = f.Workspace.Metrics.Snapshot();
        await f.View.OpenWorkspaceAsync(id); Assert.IsType<MobileWorkspacePage>(f.View.Shell!.CurrentPage);
        Assert.Equal(generation, f.Workspace.Controller.State.SessionGeneration); Assert.Equal(url, f.Workspace.Controller.State.PreviewUrl);
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode }) Assert.Equal(before.Calls.GetValueOrDefault(stage), f.Workspace.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
        Assert.True(await f.View.Shell.BackAsync()); Assert.False(f.Workspace.Controller.IsSessionOpen(id));
    }

    [AvaloniaFact]
    public async Task MobileApplication_AModalArrivingDuringSessionOpenCannotLeaveAnUnpublishedWorkspaceOrItsPreviewAlive()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var id = await f.Workspace.CreateAsync(); await f.Workspace.Controller.ImportMediaAsync([new ApplicationPhoto()]); await f.Workspace.Controller.CloseAsync();
        var shown = false; MobileDialog<bool>? dialog = null;
        void Changed(WMWorkspaceState state)
        {
            if (state.Activity != WMWorkspaceActivity.Loading || shown) return;
            shown = true; Dispatcher.UIThread.Post(() => dialog = f.View.Shell!.Dialogs.Show<bool>(new TextBlock { Text = "等待中的确认" }));
        }
        f.Workspace.Controller.Changed += Changed;
        try
        {
            await f.View.OpenWorkspaceAsync(id); Assert.True(shown); Assert.IsType<MobileCreateControls>(f.View.Shell!.CurrentPage);
            Assert.Equal(0, f.View.Shell.NavigationDepth); Assert.Equal(1, f.View.Shell.Dialogs.Count);
            Assert.False(f.Workspace.Controller.IsSessionOpen(id)); Assert.Null(f.Workspace.Controller.GetMediaPreviewUrl(f.Workspace.Controller.State.CurrentMediaId!));
        }
        finally { f.Workspace.Controller.Changed -= Changed; dialog?.Close(); }
    }
}
