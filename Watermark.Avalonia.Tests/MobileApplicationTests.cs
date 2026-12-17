using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.MobileUI;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Studios;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileProfileAccountTests
{
    private sealed class ApplicationPhoto(string path) : IWMPhotoImportSource
    {
        public string DisplayName => Path.GetFileName(path);
        public string? MimeType => "image/png";
        public int Opens, Disposals;
        public ValueTask<Stream> OpenReadAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Opens++;
            return ValueTask.FromResult<Stream>(File.OpenRead(path));
        }
        public ValueTask DisposeAsync() { Disposals++; return ValueTask.CompletedTask; }
    }
    private sealed class ApplicationExportSink(string directory) : IWMExportSink
    {
        private readonly WMLocalExportSink local = new();
        public List<(string Rendered, string Published)> Outputs { get; } = [];

        public async Task<string> SaveAsync(string renderedPath, string suggestedFileName, WMExportFormat format,
            WMExportDestinationKind destination, CancellationToken token = default)
        {
            var published = await local.SaveAsync(renderedPath, suggestedFileName, format,
                WMExportDestinationKind.SystemPicker, directory, token);
            Outputs.Add((renderedPath, published));
            return published;
        }
    }
    private sealed class ApplicationPicker : IWMPhotoPicker
    {
        public int Calls; public CancellationToken Token; public Func<CancellationToken, Task<IReadOnlyList<IWMPhotoImportSource>>> Pick = _ => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([]);
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken cancellationToken = default, WMPhotoPickerPresentation presentation = WMPhotoPickerPresentation.SystemPhotoPicker)
        { Calls++; Token = cancellationToken; return Pick(cancellationToken); }
    }
    private sealed class ApplicationSystemPhotos : IMobileSystemPhotoLibrary
    {
        public MobilePhotoLibraryAccess Access = MobilePhotoLibraryAccess.Denied;
        public int AccessChecks, AccessRequests;
        public Task<MobilePhotoLibraryAccess> GetAccessAsync(CancellationToken ct = default)
        {
            AccessChecks++;
            return Task.FromResult(Access);
        }
        public Task<MobilePhotoLibraryAccess> RequestAccessAsync(CancellationToken ct = default)
        {
            AccessRequests++;
            return Task.FromResult(Access);
        }
        public Task<IReadOnlyList<MobileSystemAlbum>> GetAlbumsAsync(IProgress<MobilePhotoLibraryProgress>? progress = null,
            CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MobileSystemAlbum>>([]);
        public Task<IReadOnlyList<MobilePhotoEntry>> GetPhotosAsync(string albumId,
            IProgress<MobilePhotoLibraryProgress>? progress = null, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<MobilePhotoEntry>>([]);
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
        public Func<WMTemplateMarketplaceQuery, WMTemplateMarketplacePageResult>? Search { get; init; }
        public Func<WMZipedTemplate, Task<WMTemplateMarketplaceResult>>? Download { get; init; }
        public Task<WMTemplateMarketplacePageResult> SearchAsync(WMTemplateMarketplaceQuery query, CancellationToken token = default) =>
            Task.FromResult(Search?.Invoke(query) ?? new(WMTemplateMarketplaceStatus.Succeeded, []));
        public Task<WMTemplateMarketplacePageResult> GetFavoritesAsync(CancellationToken token = default) => Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded, []));
        public Task<WMTemplateMarketplaceResult> SetFavoriteAsync(WMZipedTemplate template, bool favorite, CancellationToken token = default) => Task.FromResult(Mutation);
        public Task<WMTemplateMarketplaceResult> SetRecommendedAsync(WMZipedTemplate template, bool value, CancellationToken token = default) => Task.FromResult(Mutation);
        public Task<WMTemplateMarketplaceResult> DownloadAsync(WMZipedTemplate template, CancellationToken token = default) =>
            Download?.Invoke(template) ?? Task.FromResult(Mutation);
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
        public IMobileSystemPhotoLibrary? SystemPhotos;
        public readonly Updates AppUpdates = new();
        public WMNativeWorkspaceHost Workspace = null!; public WMNativeTemplateLibraryHost Templates = null!; public MobileV2ApplicationView View = null!; public Window Window = null!;
        public ApplicationExportSink Exports = null!;
        public bool IsAndroid;
        public TimeSpan? StartupUpdateDelay;
        public bool AllowDisposalError;
        public static async Task<ApplicationFixture> CreateAsync(bool accepted = true, Action<ApplicationFixture>? configure = null, int width = 393, int height = 870, bool show = true)
        {
            var f = new ApplicationFixture(); Directory.CreateDirectory(f.Root);
            f.Settings.Load = (_, _) => Task.FromResult(new WMAppSettingsState(false, 3, 8, accepted));
            f.Workspace = new(Path.Combine(f.Root, "workspaces")); f.Templates = new(Path.Combine(f.Root, "library")); configure?.Invoke(f);
            f.Exports = new(Path.Combine(f.Root, "exports"));
            f.View = new(new MobileApplicationServices
            {
                Workspace = f.Workspace, Templates = f.Templates, Photos = f.Picker, Assets = f.Assets, OpenAssetPreview = _ => null,
                Accounts = f.Accounts, Marketplace = f.Market, Admin = new Admin(), Membership = new Membership(), Settings = f.Settings,
                Cache = new Cache(), Updates = f.AppUpdates, Resources = new ResourceLibrary(), External = new External(),
                Startup = f.Startup, Capabilities = new Capabilities(), Storage = new MobileMilestone2GalleryTests.Storage(),
                ExportSink = f.Exports, SystemPhotos = f.SystemPhotos, IsAndroid = f.IsAndroid,
                Diagnostics = new(f.Workspace.Diagnostics, f.Workspace.Traces, new DiagnosticReports())
            }, f.Root, Path.Combine(f.Root, "cache"));
            if (f.StartupUpdateDelay is { } delay) f.View.StartupUpdateCheckDelay = delay;
            f.Window = new() { Content = f.View, Width = width, Height = height }; if (show) { f.Window.Show(); await f.View.Privacy.PendingLoad; }
            f.Window.UpdateLayout(); return f;
        }
        public MobilePageNavigator Navigation => Assert.Single(Window.GetVisualDescendants().OfType<MobilePageNavigator>());

        public async Task<MobileTemplatesPage> OpenLibraryAsync()
        {
            var gallery = View.Shell!;
            await gallery.PendingLoad;
            if (gallery.CurrentPage is not MobileSettingsPage)
            {
                Window.UpdateLayout();
                Click(gallery, "设置");
            }
            Window.UpdateLayout();
            if (Navigation.CurrentPage is not MobileTemplatesPage)
            {
                Click(Navigation, "模板库");
                Window.UpdateLayout();
            }
            var library = Assert.IsType<MobileTemplatesPage>(Navigation.CurrentPage);
            await library.PendingLoad;
            return library;
        }

        public async Task OpenDraftAsync(string id)
        {
            var library = await OpenLibraryAsync();
            var session = (await Workspace.Sessions.OpenAsync(id)).Session!;
            await library.EditLocalAsync(session.TemplateId!);
        }

        public async ValueTask DisposeAsync()
        {
            Window.Close(); View.Dispose();
            try { await View.PendingDisposal; } catch (AggregateException) when (AllowDisposalError) { }
            Directory.Delete(Root, true);
        }
    }

    [AvaloniaFact]
    public async Task MobileApplication_StartupDoesNotRequestSystemPhotoPermission()
    {
        var photos = new ApplicationSystemPhotos();
        await using var f = await ApplicationFixture.CreateAsync(configure: fix =>
        {
            fix.IsAndroid = true;
            fix.SystemPhotos = photos;
        });
        await f.View.Privacy.PendingStartup;

        Assert.Equal(0, photos.AccessChecks);
        Assert.Equal(0, photos.AccessRequests);
    }

    [AvaloniaFact]
    public async Task MobileApplication_SystemAlbumPermissionRequiresFeatureAndUserAction()
    {
        var photos = new ApplicationSystemPhotos();
        await using var f = await ApplicationFixture.CreateAsync(configure: fix =>
        {
            fix.IsAndroid = true;
            fix.SystemPhotos = photos;
        });
        await f.View.Privacy.PendingStartup;
        var shell = f.View.Shell!;
        await shell.PendingLoad;

        Assert.Equal((0, 0), (photos.AccessChecks, photos.AccessRequests));
        Click(shell, "系统相册");
        await Until(() => photos.AccessChecks == 1);
        Assert.Equal(0, photos.AccessRequests);
        await Until(() => Button(shell, "授权访问").IsVisible);
        Click(shell, "授权访问");
        await Until(() => photos.AccessRequests == 1);
        await Until(() => Button(shell, "重新申请").IsVisible);
        await Task.Delay(100);
        Assert.Equal(1, photos.AccessRequests);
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
        await using var f = await ApplicationFixture.CreateAsync(); await f.OpenLibraryAsync(); var shell = f.Navigation;
        var page = Assert.IsType<MobileTemplatesPage>(shell.CurrentPage); await page.PendingLoad;
        var item = new WMZipedTemplate { WatermarkId = "LOGIN", Name = "需要登录的模板" }; page.OpenCloudDetails(item); Click(shell.Dialogs, "下载到本地"); await page.PendingAction;
        Assert.Equal(0, shell.Dialogs.Count); var account = Assert.IsType<MobileAccountPage>(shell.CurrentPage); Assert.Equal(NativeAccountMode.Login, account.Mode);
        Assert.True(await shell.BackAsync()); Assert.Same(page, shell.CurrentPage);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TemplateLibrary_SinglePrimarySlotWatermarksEachPhotoAndReusesTheExportArtifacts(bool legacy)
    {
        await using var f = await ApplicationFixture.CreateAsync();
        await f.View.Privacy.PendingStartup;
        await new MobileExportPreferencesStore(f.Root).WriteAsync(new(nameof(WMExportFormat.Png16), 100, "default", 4096,
            nameof(WMExportDestinationKind.PlatformDefault)));
        var first = await WriteTemplatePhotoAsync(f.Root, "first.png", SKColors.Red);
        var second = await WriteTemplatePhotoAsync(f.Root, "second.png", SKColors.Blue);
        var sources = new[] { new ApplicationPhoto(first), new ApplicationPhoto(second) };
        f.Picker.Pick = _ => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>(sources);

        const string id = "single-primary", name = "单槽水印";
        var config = f.Templates.ConfigPath(id);
        string fallback;
        if (legacy)
        {
            await WriteLegacyTemplateAsync(config, $$"""
                {"ID":"{{id}}","Name":"{{name}}","LayoutSchemaVersion":1,"CanvasType":0,"ImageProperties":{"Show":true},
                 "Containers":[{"ID":"mark","PNode":{"PID":"0","SEQ":0},"WidthPercent":25,"HeightPercent":25,"BackgroundColor":"#00FF00"}],
                 "Logos":[],"Lines":[],"Texts":[]}
                """);
            fallback = await WriteTemplatePhotoAsync(Path.GetDirectoryName(config)!, "default.jpg", SKColors.White, SKEncodedImageFormat.Jpeg);
        }
        else
        {
            fallback = await WriteTemplatePhotoAsync(f.Root, "fallback.png", SKColors.White);
            var canvas = new WMCanvas
            {
                ID = id, Name = name, LayoutSchemaVersion = 2, Path = fallback,
                ImageProperties = new() { Show = true }, CanvasSizing = new() { Mode = WMCanvasSizingMode.FollowPrimary },
                Children = [new WMContainer
                {
                    ID = "mark", PNode = new(0, "0"), BackgroundColor = "#00FF00",
                    Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(25), Height = WMStyleLength.Percent(25) }
                }]
            };
            WMPosterAssetSlots.EnsurePrimary(canvas);
            await f.Templates.Store.SaveAsync(canvas, f.Templates.TemplatesRoot);
        }
        var unchanged = new[] { first, second, fallback, config }.ToDictionary(path => path, File.ReadAllBytes);

        var library = await f.OpenLibraryAsync();
        var hub = Assert.IsType<MobileSettingsPage>(f.View.Shell!.CurrentPage);
        await StartTemplateUse(f, library, name);
        var studio = Assert.IsType<MobileWatermarkStudioPage>(f.View.Shell.CurrentPage);
        await studio.Initialization;
        await studio.WaitForCanvasAsync();
        var editor = Assert.IsType<WMTemplateEditorState>(studio.Editor);
        Assert.Equal(id, editor.Draft.ID);
        Assert.Equal(2, editor.Draft.LayoutSchemaVersion);
        Assert.Equal("#FFFFFFFF", editor.Draft.BackgroundColor);
        Assert.Single(WMPosterAssetSlots.OrderedPhotoSlots(editor.Draft));
        Assert.False(editor.CanUndo);
        var workspace = await AssertPrivateTemplateSessionAsync(f, studio);
        var controller = workspace.Host.Controller;
        Assert.Equal(new[] { "first.png", "second.png" }, controller.State.Media.Select(media => media.DisplayName));
        Assert.All(controller.State.Media, media =>
        {
            Assert.Equal(id, controller.GetMediaTemplateId(media.Id));
            Assert.StartsWith(workspace.DirectoryPath + Path.DirectorySeparatorChar, media.Artifact.FilePath);
        });
        Assert.Equal(1, f.Picker.Calls);

        await ExportTemplateAsync(f, studio, "导出水印");
        Assert.Equal(2, f.Exports.Outputs.Count);
        Assert.All(f.Exports.Outputs, output => Assert.Equal(16, File.ReadAllBytes(output.Published)[24]));
        using var firstOutput = DecodeOutput(f.Exports.Outputs[0].Published, 96, 64);
        using var secondOutput = DecodeOutput(f.Exports.Outputs[1].Published, 96, 64);
        AssertPixel(firstOutput, 48, 32, SKColors.Red);
        AssertPixel(secondOutput, 48, 32, SKColors.Blue);
        AssertPixel(firstOutput, 12, 8, SKColors.Lime);
        AssertPixel(secondOutput, 12, 8, SKColors.Lime);

        var firstExport = workspace.Host.Metrics.Snapshot();
        await ExportTemplateAsync(f, studio, "导出水印");
        Assert.Equal(4, f.Exports.Outputs.Count);
        for (var index = 0; index < 2; index++)
        {
            Assert.Equal(f.Exports.Outputs[index].Rendered, f.Exports.Outputs[index + 2].Rendered);
            Assert.Equal(File.ReadAllBytes(f.Exports.Outputs[index].Published), File.ReadAllBytes(f.Exports.Outputs[index + 2].Published));
        }
        AssertExportStagesUnchanged(firstExport, workspace.Host.Metrics.Snapshot());
        await ReturnToLibraryAsync(f, hub, library, studio, workspace);
        AssertReadAndReleasedOnce(sources);
        AssertFilesUnchanged(unchanged);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TemplateLibrary_MultiSlotCollageBindsConfirmedOrderAndExportsOnePoster(bool legacy)
    {
        await using var f = await ApplicationFixture.CreateAsync();
        await f.View.Privacy.PendingStartup;
        var first = await WriteTemplatePhotoAsync(f.Root, "first.png", SKColors.Red);
        var second = await WriteTemplatePhotoAsync(f.Root, "second.png", SKColors.Blue);
        var sources = new[] { new ApplicationPhoto(first), new ApplicationPhoto(second) };
        f.Picker.Pick = _ => Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>(sources);

        const string id = "two-frames", name = "双槽拼图", leftId = "left", rightId = "right";
        var config = f.Templates.ConfigPath(id);
        if (legacy)
        {
            await WriteLegacyTemplateAsync(config, $$"""
                {"ID":"{{id}}","Name":"{{name}}","LayoutSchemaVersion":1,"CanvasType":1,"CustomWidth":200,"CustomHeight":100,
                 "Containers":[
                   {"ID":"{{leftId}}","PNode":{"PID":"0","SEQ":0},"WidthPercent":50,"HeightPercent":100,"ContainerAlignment":0},
                   {"ID":"{{rightId}}","PNode":{"PID":"0","SEQ":1},"WidthPercent":50,"HeightPercent":100,"ContainerAlignment":2}],
                 "Logos":[],"Lines":[],"Texts":[]}
                """);
        }
        else
        {
            var canvas = WMCollageTemplate.Create();
            canvas.ID = id;
            canvas.Name = name;
            canvas.CanvasSizing.ReferenceWidth = 200;
            canvas.CanvasSizing.ReferenceHeight = 100;
            var left = WMCollageTemplate.AddFrame(canvas);
            var right = WMCollageTemplate.AddFrame(canvas);
            left.ID = leftId;
            right.ID = rightId;
            left.Style = FrameStyle(0);
            right.Style = FrameStyle(50);
            await f.Templates.Store.SaveAsync(canvas, f.Templates.TemplatesRoot);
        }
        var unchanged = new[] { first, second, config }.ToDictionary(path => path, File.ReadAllBytes);

        var library = await f.OpenLibraryAsync();
        var hub = Assert.IsType<MobileSettingsPage>(f.View.Shell!.CurrentPage);
        var usingTemplate = StartTemplateUse(f, library, name);
        await Until(() => f.Navigation.Dialogs.GetVisualDescendants().OfType<MobilePosterPhotoAssignment>().Any());
        Assert.Same(hub, f.View.Shell.CurrentPage);
        Assert.All(sources, source => Assert.Equal(0, source.Opens));
        Click(f.Navigation.Dialogs, "下移照片 1");
        Click(f.Navigation.Dialogs, "生成海报");
        await usingTemplate;

        var studio = Assert.IsType<MobileCollageStudioPage>(f.View.Shell.CurrentPage);
        await studio.Initialization;
        await studio.WaitForCanvasAsync();
        var draft = Assert.IsType<WMTemplateEditorState>(studio.Editor).Draft;
        Assert.Equal(id, draft.ID);
        Assert.Equal(2, draft.LayoutSchemaVersion);
        Assert.Equal("#FFFFFFFF", draft.BackgroundColor);
        var workspace = await AssertPrivateTemplateSessionAsync(f, studio);
        var media = workspace.Host.Controller.State.Media;
        Assert.Equal(new[] { "second.png", "first.png" }, media.Select(item => item.DisplayName));
        Assert.Collection(WMCollageTemplate.Frames(draft),
            frame => Assert.Equal((leftId, media[0].Artifact.FilePath), (frame.ID, frame.Path)),
            frame => Assert.Equal((rightId, media[1].Artifact.FilePath), (frame.ID, frame.Path)));
        Assert.All(media, item => Assert.StartsWith(workspace.DirectoryPath + Path.DirectorySeparatorChar, item.Artifact.FilePath));
        Assert.Equal(1, f.Picker.Calls);

        var before = workspace.Host.Metrics.Snapshot();
        await ExportTemplateAsync(f, studio, "导出拼图");
        var output = Assert.Single(f.Exports.Outputs);
        using var image = DecodeOutput(output.Published, 2560, 1280);
        AssertPixel(image, 640, 640, SKColors.Blue);
        AssertPixel(image, 1920, 640, SKColors.Red);
        var after = workspace.Host.Metrics.Snapshot();
        Assert.Equal(1, after.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay) - before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay));
        Assert.Equal(1, after.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode) - before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));
        await ReturnToLibraryAsync(f, hub, library, studio, workspace);
        Assert.True(File.Exists(output.Published));
        AssertReadAndReleasedOnce(sources);
        AssertFilesUnchanged(unchanged);

        static WMStyle FrameStyle(int left) => new()
        {
            Position = WMPosition.Absolute, Left = WMStyleLength.Percent(left), Top = WMStyleLength.Percent(0),
            Width = WMStyleLength.Percent(50), Height = WMStyleLength.Percent(100), ZIndex = int.MinValue
        };
    }

    [AvaloniaFact]
    public async Task TemplateLibrary_LegacyZeroSlotCollageExportsFixedCanvasWithoutPickingPhotos()
    {
        await using var f = await ApplicationFixture.CreateAsync();
        await f.View.Privacy.PendingStartup;
        var config = f.Templates.ConfigPath("legacy-zero");
        await WriteLegacyTemplateAsync(config, """
            {"ID":"legacy-zero","Name":"零槽旧拼图","LayoutSchemaVersion":1,"CanvasType":1,
             "CustomWidth":160,"CustomHeight":120,"BackgroundColor":"#2986B5",
             "Containers":[],"Logos":[],"Lines":[],"Texts":[]}
            """);
        var originalConfig = await File.ReadAllBytesAsync(config);

        var library = await f.OpenLibraryAsync();
        var hub = Assert.IsType<MobileSettingsPage>(f.View.Shell!.CurrentPage);
        await StartTemplateUse(f, library, "零槽旧拼图");
        var studio = Assert.IsType<MobileCollageStudioPage>(f.View.Shell.CurrentPage);
        await studio.Initialization;
        await studio.WaitForCanvasAsync();
        var draft = Assert.IsType<WMTemplateEditorState>(studio.Editor).Draft;
        Assert.Equal("legacy-zero", draft.ID);
        Assert.Equal(2, draft.LayoutSchemaVersion);
        Assert.Equal(WMTemplateKind.Collage, draft.PosterManifest.Kind);
        Assert.Equal(WMCanvasSizingMode.Fixed, draft.CanvasSizing.Mode);
        Assert.Equal((160, 120), (draft.CanvasSizing.ReferenceWidth, draft.CanvasSizing.ReferenceHeight));
        Assert.Empty(WMPosterAssetSlots.OrderedPhotoSlots(draft));
        Assert.Equal(0, f.Picker.Calls);
        var workspace = await AssertPrivateTemplateSessionAsync(f, studio);
        Assert.Empty(workspace.Host.Controller.State.Media);

        await ExportTemplateAsync(f, studio, "导出拼图");
        var output = Assert.Single(f.Exports.Outputs);
        using var image = DecodeOutput(output.Published, 2560, 1920);
        AssertPixel(image, 1280, 960, new(41, 134, 181));
        Assert.Empty(workspace.Host.Controller.State.Media);
        await ReturnToLibraryAsync(f, hub, library, studio, workspace);
        Assert.True(File.Exists(output.Published));
        Assert.Equal(0, f.Picker.Calls);
        Assert.Equal(originalConfig, await File.ReadAllBytesAsync(config));
    }

    private static Task StartTemplateUse(ApplicationFixture f, MobileTemplatesPage library, string name)
    {
        Click(library, $"查看模板 {name}");
        Click(f.Navigation.Dialogs, "使用模板");
        return library.PendingAction;
    }

    private static async Task<MobileEphemeralWorkspace> AssertPrivateTemplateSessionAsync(ApplicationFixture f, MobileStudioPage studio)
    {
        var workspace = Assert.IsType<MobileEphemeralWorkspace>(studio.Session);
        Assert.StartsWith(Path.Combine(f.Root, "cache", "ephemeral") + Path.DirectorySeparatorChar, workspace.DirectoryPath);
        Assert.True(Directory.Exists(workspace.DirectoryPath));
        var privateSession = Assert.Single(await workspace.Host.Sessions.ListRecentAsync());
        Assert.Equal(privateSession.Id, workspace.Host.Controller.State.SessionId);
        Assert.Empty(await f.Workspace.Sessions.ListRecentAsync());
        return workspace;
    }

    private static async Task ExportTemplateAsync(ApplicationFixture f, MobileStudioPage studio, string command)
    {
        Assert.True(Button(studio, command).IsEffectivelyEnabled, command);
        Click(studio, command);
        var overlays = f.View.Shell!.Dialogs;
        await Until(() => !studio.IsBusy || overlays.GetVisualDescendants().OfType<MobileExportSheet>().Any());
        var sheet = overlays.GetVisualDescendants().OfType<MobileExportSheet>().SingleOrDefault();
        Assert.True(sheet is not null, string.Join(" | ", f.Window.GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.IsEffectivelyVisible).Select(text => text.Text)));
        const string start = "开始导出";
        await Until(() => sheet.GetVisualDescendants().OfType<Button>().Any(button =>
            button.IsEffectivelyVisible && button.IsEffectivelyEnabled && AutomationProperties.GetName(button)?.StartsWith(start, StringComparison.Ordinal) == true));
        var export = Assert.Single(sheet.GetVisualDescendants().OfType<Button>(), button =>
            button.IsEffectivelyVisible && AutomationProperties.GetName(button)?.StartsWith(start, StringComparison.Ordinal) == true);
        export.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        await Until(() => sheet.GetVisualDescendants().OfType<Button>().Any(button =>
            button.IsEffectivelyVisible && button.IsEffectivelyEnabled && AutomationProperties.GetName(button) == "完成"));
        Click(sheet, "完成");
        await Until(() => overlays.Count == 0 && !studio.IsBusy);
    }

    private static async Task ReturnToLibraryAsync(ApplicationFixture f, MobileSettingsPage hub, MobileTemplatesPage library,
        MobileStudioPage studio, MobileEphemeralWorkspace workspace)
    {
        Click(studio, "返回");
        await Until(() => ReferenceEquals(hub, f.View.Shell!.CurrentPage));
        await studio.PendingDisposal;
        Assert.Same(library, f.Navigation.CurrentPage);
        Assert.False(Directory.Exists(workspace.DirectoryPath));
        Assert.Empty(await f.Workspace.Sessions.ListRecentAsync());
    }

    private static async Task WriteLegacyTemplateAsync(string config, string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        await File.WriteAllTextAsync(config, json);
    }

    private static async Task<string> WriteTemplatePhotoAsync(string root, string name, SKColor color, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        var path = Path.Combine(root, name);
        using var bitmap = new SKBitmap(96, 64);
        bitmap.Erase(color);
        using var data = bitmap.Encode(format, 100);
        await File.WriteAllBytesAsync(path, data.ToArray());
        return path;
    }

    private static SKBitmap DecodeOutput(string path, int width, int height)
    {
        var bitmap = Assert.IsType<SKBitmap>(SKBitmap.Decode(path));
        Assert.Equal((width, height), (bitmap.Width, bitmap.Height));
        return bitmap;
    }

    private static void AssertPixel(SKBitmap bitmap, int x, int y, SKColor expected)
    {
        var pixel = bitmap.GetPixel(x, y);
        Assert.True(Math.Abs(expected.Red - pixel.Red) <= 5 && Math.Abs(expected.Green - pixel.Green) <= 5
            && Math.Abs(expected.Blue - pixel.Blue) <= 5, $"Pixel ({x}, {y}) was {pixel}, expected {expected}.");
    }

    private static void AssertReadAndReleasedOnce(IEnumerable<ApplicationPhoto> sources) =>
        Assert.All(sources, source => Assert.Equal((1, 1), (source.Opens, source.Disposals)));

    private static void AssertFilesUnchanged(IReadOnlyDictionary<string, byte[]> files)
    {
        foreach (var (path, bytes) in files) Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    private static void AssertExportStagesUnchanged(WMWorkspaceMetricSnapshot before, WMWorkspaceMetricSnapshot after)
    {
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Scale, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
            Assert.Equal(before.Calls.GetValueOrDefault(stage), after.Calls.GetValueOrDefault(stage));
    }
}
