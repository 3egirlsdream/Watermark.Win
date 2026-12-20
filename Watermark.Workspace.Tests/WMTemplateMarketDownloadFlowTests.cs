using System.IO.Compression;
using SkiaSharp;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMTemplateMarketDownloadFlowTests
{
    [Fact]
    public async Task Download_InstallsValidatedAssetsInTheSelectedLibraryAndReplacesARenamedFolder()
    {
        await using var fixture = new Fixture();
        await fixture.SeedLocalAsync(renamed: true);
        var originalJson = await File.ReadAllBytesAsync(fixture.LocalConfig);
        var archive = CreateArchive(Global.CanvasSerialize(Document("新市场版本", withImage: true)), includeImage: true);
        fixture.Transport.OnCopy = async (destination, token) =>
        {
            Assert.Equal(originalJson, await File.ReadAllBytesAsync(fixture.LocalConfig, token));
            await destination.WriteAsync(archive, token);
        };
        fixture.Transport.OnRegister = async () =>
        {
            Assert.Equal(originalJson, await File.ReadAllBytesAsync(fixture.LocalConfig));
            return new API<bool> { success = true, data = true };
        };

        var result = await fixture.Service.DownloadAsync(fixture.Item);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(new[] { "confirm", "authorize", "archive", "register" }, fixture.Events);
        var installed = Assert.Single(fixture.Library.Templates);
        Assert.Equal(fixture.LocalConfig, installed.Path);
        Assert.False(Directory.Exists(Path.Combine(fixture.TemplatesRoot, fixture.Item.WatermarkId)));
        var loaded = await WMTemplateDocument.LoadAsync(installed.Path);
        Assert.Equal("新市场版本", loaded.Name);
        var logo = Assert.IsType<WMLogo>(WMControlTree.Find(loaded, "LOGO"));
        using var bitmap = SKBitmap.Decode(logo.Path);
        Assert.Equal(SKColors.Coral, bitmap.GetPixel(1, 1));
        fixture.AssertNoTemporaryDirectories();
    }

    [Fact]
    public async Task Download_KeepsLegacyFixedCanvasConfigurationOpenable()
    {
        await using var fixture = new Fixture();
        const string json = """
            {"ID":"DOWNLOAD-POSTER","Name":"旧版海报","CanvasType":1,"CustomWidth":320,"CustomHeight":240,
             "LayoutSchemaVersion":1,"Containers":[],"Logos":[],"Lines":[],"Texts":[]}
            """;
        var archive = CreateArchive(json);
        fixture.Transport.OnCopy = async (destination, token) => await destination.WriteAsync(archive, token);
        var result = await fixture.Service.DownloadAsync(fixture.Item);

        Assert.True(result.IsSuccess, result.Message);
        var loaded = await WMTemplateDocument.LoadAsync(Assert.Single(fixture.Library.Templates).Path);
        Assert.Equal(WMCanvasSizingMode.Fixed, loaded.CanvasSizing.Mode);
        Assert.Equal(320, loaded.CanvasSizing.ReferenceWidth);
        Assert.Equal(240, loaded.CanvasSizing.ReferenceHeight);
        Assert.Equal(json, await File.ReadAllTextAsync(fixture.LocalConfig));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{bad")]
    [InlineData("""{"ID":"OTHER"}""")]
    public async Task InvalidDownload_LeavesExistingTemplateAndAvoidsRecordingAnInstallation(string? config)
    {
        await using var fixture = new Fixture();
        await fixture.SeedLocalAsync();
        var original = await File.ReadAllBytesAsync(fixture.LocalConfig);
        var archive = CreateArchive(config);
        fixture.Transport.OnCopy = async (destination, token) => await destination.WriteAsync(archive, token);

        var result = await fixture.Service.DownloadAsync(fixture.Item);

        Assert.Equal(WMTemplateMarketplaceStatus.Failed, result.Status);
        Assert.Equal(new[] { "confirm", "authorize", "archive" }, fixture.Events);
        Assert.Equal(original, await File.ReadAllBytesAsync(fixture.LocalConfig));
        fixture.AssertNoTemporaryDirectories();
    }

    [Fact]
    public async Task RegistrationFailure_DoesNotReplaceTheLocalTemplate()
    {
        await using var fixture = new Fixture();
        await fixture.SeedLocalAsync();
        var original = await File.ReadAllBytesAsync(fixture.LocalConfig);
        fixture.Transport.OnRegister = () => Task.FromResult(
            new API<bool> { success = false, message = new APISub { content = "记录未保存" } });

        var result = await fixture.Service.DownloadAsync(fixture.Item);

        Assert.Equal(WMTemplateMarketplaceStatus.Failed, result.Status);
        Assert.Equal("记录未保存", result.Message);
        Assert.Equal(original, await File.ReadAllBytesAsync(fixture.LocalConfig));
        fixture.AssertNoTemporaryDirectories();
    }

    [Fact]
    public async Task Download_RejectsAnOverlappingRequestAndPreservesEditsMadeWhileStaging()
    {
        await using var fixture = new Fixture();
        await fixture.SeedLocalAsync();
        var archive = CreateArchive(Global.CanvasSerialize(Document("即将覆盖")));
        var copying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Transport.OnCopy = async (destination, token) =>
        {
            copying.TrySetResult();
            await release.Task.WaitAsync(token);
            await destination.WriteAsync(archive, token);
        };
        var current = fixture.Service.DownloadAsync(fixture.Item);
        await copying.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            Assert.Equal(WMTemplateMarketplaceStatus.Failed, (await fixture.Service.DownloadAsync(fixture.Item)).Status);
            await File.WriteAllTextAsync(fixture.LocalConfig, Global.CanvasSerialize(Document("刚刚保存的编辑")));
        }
        finally { release.TrySetResult(); }

        var result = await current;
        Assert.Equal(WMTemplateMarketplaceStatus.Failed, result.Status);
        Assert.Contains("本地模板已更改", result.Message);
        Assert.Equal("刚刚保存的编辑", (await WMTemplateDocument.LoadAsync(fixture.LocalConfig)).Name);
        Assert.Equal(1, fixture.Events.Count(eventName => eventName == "archive"));
        Assert.DoesNotContain("register", fixture.Events);
        fixture.AssertNoTemporaryDirectories();
    }

    [Fact]
    public async Task Download_PreservesAnEditSavedWhileWaitingForRegistration()
    {
        await using var fixture = new Fixture();
        await fixture.SeedLocalAsync();
        var edited = Global.CanvasSerialize(Document("登记期间保存的模板"));
        fixture.Transport.OnRegister = async () =>
        {
            await File.WriteAllTextAsync(fixture.LocalConfig, edited);
            return new API<bool> { success = true };
        };

        var result = await fixture.Service.DownloadAsync(fixture.Item);

        Assert.Equal(WMTemplateMarketplaceStatus.Failed, result.Status);
        Assert.Contains("本地模板已更改", result.Message);
        Assert.Equal(new[] { "confirm", "authorize", "archive", "register" }, fixture.Events);
        Assert.Equal(edited, await File.ReadAllTextAsync(fixture.LocalConfig));
        fixture.AssertNoTemporaryDirectories();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Download_UsesTheCurrentFolderOfAnUnindexedTemplateOnRetry(bool appearsDuringRegistration)
    {
        await using var fixture = new Fixture();
        var folder = Path.Combine(fixture.TemplatesRoot, "模板归档");
        var config = Path.Combine(folder, "config.json");
        var local = Global.CanvasSerialize(Document("刚放入模板库的版本"));
        var archive = CreateArchive(Global.CanvasSerialize(Document("市场版本")));
        if (appearsDuringRegistration)
        {
            fixture.Transport.OnRegister = async () =>
            {
                await AddLocalAsync();
                return new API<bool> { success = true };
            };
        }
        else
        {
            fixture.Transport.OnCopy = async (destination, token) =>
            {
                await AddLocalAsync();
                await destination.WriteAsync(archive, token);
            };
        }

        var result = await fixture.Service.DownloadAsync(fixture.Item);

        Assert.Equal(WMTemplateMarketplaceStatus.Failed, result.Status);
        Assert.Contains("本地模板已更改", result.Message);
        Assert.Equal(appearsDuringRegistration ? new[] { "authorize", "archive", "register" } : new[] { "authorize", "archive" }, fixture.Events);
        Assert.Equal(local, await File.ReadAllTextAsync(config));
        Assert.False(Directory.Exists(Path.GetDirectoryName(fixture.LocalConfig)));
        Assert.Empty(fixture.Library.Templates);
        fixture.AssertNoTemporaryDirectories();

        fixture.Events.Clear();
        fixture.Transport.OnCopy = async (destination, token) => await destination.WriteAsync(archive, token);
        fixture.Transport.OnRegister = () => Task.FromResult(new API<bool> { success = true });
        var retried = await fixture.Service.DownloadAsync(fixture.Item);

        Assert.True(retried.IsSuccess, retried.Message);
        Assert.Equal(new[] { "confirm", "authorize", "archive", "register" }, fixture.Events);
        Assert.Equal(config, Assert.Single(fixture.Library.Templates).Path);
        Assert.Equal("市场版本", (await WMTemplateDocument.LoadAsync(config)).Name);
        Assert.False(Directory.Exists(Path.GetDirectoryName(fixture.LocalConfig)));
        fixture.AssertNoTemporaryDirectories();

        async Task AddLocalAsync()
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(config, local);
        }
    }

    [Fact]
    public async Task Download_DoesNotConfirmAnOverwriteOfAnUnrelatedPackageInTheStandardFolder()
    {
        await using var fixture = new Fixture();
        var unrelated = Document("这个目录里的其他模板");
        unrelated.ID = "UNRELATED";
        var original = Global.CanvasSerialize(unrelated);
        Directory.CreateDirectory(Path.GetDirectoryName(fixture.LocalConfig)!);
        await File.WriteAllTextAsync(fixture.LocalConfig, original);

        var result = await fixture.Service.DownloadAsync(fixture.Item);

        Assert.Equal(WMTemplateMarketplaceStatus.Failed, result.Status);
        Assert.Contains("其他模板", result.Message);
        Assert.Empty(fixture.Events);
        Assert.Equal(original, await File.ReadAllTextAsync(fixture.LocalConfig));
        fixture.AssertNoTemporaryDirectories();
    }

    [Fact]
    public async Task Download_DoesNotSelectTheStandardFolderWhenThereAreTwoCopiesOfTheTemplate()
    {
        await using var fixture = new Fixture();
        await fixture.SeedLocalAsync();
        var alternative = Path.Combine(fixture.TemplatesRoot, "另一份本地模板");
        Directory.CreateDirectory(alternative);
        var config = Path.Combine(alternative, "config.json");
        var original = await File.ReadAllTextAsync(fixture.LocalConfig);
        var duplicate = Global.CanvasSerialize(Document("另一份本地模板"));
        await File.WriteAllTextAsync(config, duplicate);

        var result = await fixture.Service.DownloadAsync(fixture.Item);

        Assert.Equal(WMTemplateMarketplaceStatus.Failed, result.Status);
        Assert.Contains("多个相同标识", result.Message);
        Assert.Empty(fixture.Events);
        Assert.Equal(original, await File.ReadAllTextAsync(fixture.LocalConfig));
        Assert.Equal(duplicate, await File.ReadAllTextAsync(config));
        fixture.AssertNoTemporaryDirectories();
    }

    [Fact]
    public async Task Cancellation_RemovesPartialArchiveAndLeavesTheOldConfigVisible()
    {
        await using var fixture = new Fixture();
        await fixture.SeedLocalAsync();
        var original = await File.ReadAllBytesAsync(fixture.LocalConfig);
        using var cancellation = new CancellationTokenSource();
        fixture.Transport.OnCopy = async (destination, token) =>
        {
            await destination.WriteAsync(new byte[] { 1, 2, 3 }, token);
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Service.DownloadAsync(fixture.Item, cancellation.Token));

        Assert.DoesNotContain("register", fixture.Events);
        Assert.Equal(original, await File.ReadAllBytesAsync(fixture.LocalConfig));
        fixture.AssertNoTemporaryDirectories();
    }

    [Theory]
    [InlineData(false, WMTemplateMarketplaceStatus.Denied)]
    [InlineData(true, WMTemplateMarketplaceStatus.Cancelled)]
    public async Task DeclinedOverwriteOrAuthorization_NeverFetchesTheArchive(bool declined, WMTemplateMarketplaceStatus expected)
    {
        await using var fixture = new Fixture();
        await fixture.SeedLocalAsync();
        fixture.Confirm = !declined;
        fixture.Transport.Authorized = false;
        var result = await fixture.Service.DownloadAsync(fixture.Item);
        Assert.Equal(expected, result.Status);
        Assert.Equal(declined ? new[] { "confirm" } : new[] { "confirm", "authorize", "account-refresh" }, fixture.Events);
        fixture.AssertNoTemporaryDirectories();
    }

    [Fact]
    public async Task Download_BlocksUnsupportedFeatureLevelBeforeAuthorizationOrArchive()
    {
        await using var fixture = new Fixture();
        await fixture.SeedLocalAsync();
        fixture.Item.RequiredFeatureLevel = WMTemplateFeatureLevels.Current + 1;

        var result = await fixture.Service.DownloadAsync(fixture.Item);

        Assert.Equal(WMTemplateMarketplaceStatus.UpgradeRequired, result.Status);
        Assert.Contains("升级", result.Message, StringComparison.Ordinal);
        Assert.Empty(fixture.Events);
        fixture.AssertNoTemporaryDirectories();
    }

    [Fact]
    public async Task FailedTemplateRename_RestoresTheExistingDirectory()
    {
        await using var fixture = new Fixture();
        await fixture.SeedLocalAsync();
        var before = await File.ReadAllBytesAsync(fixture.LocalConfig);
        var target = Path.GetDirectoryName(fixture.LocalConfig)!;
        var missing = Path.Combine(fixture.TemplatesRoot, "missing-staging");

        Assert.ThrowsAny<IOException>(() => WMTemplateStore.PublishStagedDirectory(missing, target));

        Assert.Equal(before, await File.ReadAllBytesAsync(fixture.LocalConfig));
        fixture.AssertNoTemporaryDirectories();
    }

    private static WMCanvas Document(string name, bool withImage = false) => new()
    {
        ID = "DOWNLOAD-POSTER", Name = name, LayoutSchemaVersion = 2,
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 },
        ImageProperties = new() { Show = false },
        Children = withImage
            ? [new WMLogo { ID = "LOGO", Path = "resources/logo.png", Percent = 20, Style = new() { Position = WMPosition.Absolute } }]
            : []
    };

    private static byte[] CreateArchive(string? config, bool includeImage = false)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            if (config is not null)
            {
                using var entry = new StreamWriter(archive.CreateEntry("config.json").Open());
                entry.Write(config);
            }
            if (includeImage)
            {
                using var bitmap = new SKBitmap(12, 12);
                bitmap.Erase(SKColors.Coral);
                using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                using var entry = archive.CreateEntry("resources/logo.png").Open();
                encoded.SaveTo(entry);
            }
        }
        return buffer.ToArray();
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string root = Directory.CreateTempSubdirectory("WMMarketDownload-").FullName;
        private readonly WMObjectUrlRegistry urls;
        private readonly WMTemplateStore store = new();
        public List<string> Events { get; } = [];
        public WMTemplateLibraryService Library { get; }
        public WMTemplateMarketplaceService Service { get; }
        public TestTransport Transport { get; }
        public bool Confirm { get; set; } = true;
        public WMZipedTemplate Item { get; } = new() { WatermarkId = "DOWNLOAD-POSTER", UserId = "creator" };
        public string TemplatesRoot => Path.Combine(root, "library");
        public string LocalConfig { get; private set; }

        public Fixture()
        {
            LocalConfig = Path.Combine(TemplatesRoot, Item.WatermarkId, "config.json");
            var metrics = new WMWorkspacePerformanceCounters();
            urls = new(new WMNativeSurfaceBackend(), metrics);
            Library = new(new WatermarkHelper(), urls, metrics, TemplatesRoot, Path.Combine(root, "previews"));
            Transport = new TestTransport(Events);
            var api = new APIHelper();
            Service = new(api, store, Library, new Accounts(),
                (_, _) => { Events.Add("confirm"); return Task.FromResult(Confirm); },
                () => { Events.Add("account-refresh"); return Task.CompletedTask; },
                api, new WMTemplateRenderer(new WatermarkHelper()), Transport);
        }

        public async Task SeedLocalAsync(bool renamed = false)
        {
            await store.SaveAsync(Document("本地版本"), TemplatesRoot);
            if (renamed)
            {
                var renamedDirectory = Path.Combine(TemplatesRoot, "imported package");
                Directory.Move(Path.GetDirectoryName(LocalConfig)!, renamedDirectory);
                LocalConfig = Path.Combine(renamedDirectory, "config.json");
                await Library.RefreshChangedAsync();
            }
        }

        public void AssertNoTemporaryDirectories() =>
            Assert.Empty(Directory.EnumerateDirectories(TemplatesRoot, ".*", SearchOption.TopDirectoryOnly));

        public async ValueTask DisposeAsync()
        {
            await Library.DisposeAsync();
            await urls.DisposeAsync();
            Item.Dispose();
            Directory.Delete(root, true);
        }
    }

    private sealed class TestTransport(List<string> events) : IWMMarketTemplateDownloadApi
    {
        public bool Authorized { get; set; } = true;
        public Func<Stream, CancellationToken, Task> OnCopy { get; set; } = async (destination, token) =>
            await destination.WriteAsync(CreateArchive(Global.CanvasSerialize(Document("市场版本"))), token);
        public Func<Task<API<bool>>> OnRegister { get; set; } = () => Task.FromResult(new API<bool> { success = true });

        public Task<API<bool?>> AuthorizeMarketDownloadAsync(string templateId, string userId, CancellationToken token)
        {
            events.Add("authorize");
            return Task.FromResult(new API<bool?> { success = Authorized });
        }

        public Task CopyMarketArchiveAsync(string templateId, Stream destination, CancellationToken token)
        {
            events.Add("archive");
            return OnCopy(destination, token);
        }

        public Task<API<bool>> RegisterMarketDownloadAsync(string templateId, string userId, CancellationToken token)
        {
            events.Add("register");
            return OnRegister();
        }
    }

    private sealed class Accounts : IWMAccountService
    {
        public WMAccountState State { get; } = new(true, "recipient", "下载账号", null, null, false, 10, null);
        public event Action? Changed { add { } remove { } }
        public Task RefreshAsync(CancellationToken token = default) => Task.CompletedTask;
        public Task<WMAccountResult> LoginAsync(WMLoginRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<WMAccountResult> RegisterAsync(WMRegisterRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<WMAccountResult> RecoverPasswordAsync(WMRecoverPasswordRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<WMAccountResult> ChangePasswordAsync(WMChangePasswordRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<WMAccountResult> DeleteAccountAsync(WMDeleteAccountRequest request, CancellationToken token) => throw new NotSupportedException();
        public Task<WMAccountResult> SendVerificationCodeAsync(string email, CancellationToken token) => throw new NotSupportedException();
        public Task SignOutAsync() => throw new NotSupportedException();
    }
}
