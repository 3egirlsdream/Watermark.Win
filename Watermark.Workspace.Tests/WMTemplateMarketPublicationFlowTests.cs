using System.IO.Compression;
using SkiaSharp;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMTemplateMarketPublicationFlowTests
{
    [Fact]
    public async Task PublishRetry_UsesPortableV2PackageAndLeavesTheSelectedLocalTemplateIntact()
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.Publisher.Ownership = new(true, true, 40);
        var confirmed = 0;
        var published = 0;
        string? staging = null;
        fixture.Publisher.OnPublish = async (publication, token) =>
        {
            published++;
            staging = Path.GetDirectoryName(publication.ArchivePath);
            Assert.Equal("模板市场名称", publication.Name);
            Assert.Equal(41, publication.Version);
            Assert.Equal("market-test-owner", publication.UserId);
            Assert.Equal("示例", publication.Description);
            Assert.Equal("城市", publication.Tags);
            using (var preview = SKBitmap.Decode(publication.PreviewPath))
            {
                Assert.NotNull(preview);
                Assert.Equal(1152, preview.Width);
                Assert.Equal(1080, preview.Height);
            }

            var extracted = Path.Combine(fixture.Root, "extracted-" + published);
            ZipFile.ExtractToDirectory(publication.ArchivePath, extracted);
            Assert.False(File.Exists(Path.Combine(extracted, "local-note.txt")));
            var document = await WMTemplateDocument.LoadAsync(Path.Combine(extracted, "config.json"), token);
            Assert.Equal(fixture.Request.TemplateId, document.ID);
            Assert.Equal(publication.Name, document.Name);
            Assert.Equal(publication.Version, document.Version);
            Assert.Equal(2, document.LayoutSchemaVersion);
            var logo = Assert.IsType<WMLogo>(WMControlTree.Find(document, "LOGO"));
            var text = Assert.IsType<WMText>(WMControlTree.Find(document, "TEXT"));
            Assert.Equal(await File.ReadAllBytesAsync(fixture.LogoPath, token), await File.ReadAllBytesAsync(logo.Path, token));
            Assert.Equal(await File.ReadAllBytesAsync(fixture.FontPath, token), await File.ReadAllBytesAsync(text.FontFamily, token));
            return new API<bool?> { success = published == 2, data = true, message = new APISub { content = "连接中断" } };
        };
        var service = fixture.CreateService((_, _) => { confirmed++; return Task.FromResult(true); });

        var first = await service.UploadLocalAsync(fixture.Request, CancellationToken.None, fixture.ConfigPath);
        Assert.Equal(WMTemplateMarketplaceStatus.Failed, first.Status);
        Assert.Equal("连接中断", first.Message);
        Assert.False(Directory.Exists(staging));
        await fixture.VerifyOriginalAsync();
        var second = await service.UploadLocalAsync(fixture.Request, CancellationToken.None, fixture.ConfigPath);
        Assert.True(second.IsSuccess);
        Assert.Equal(2, confirmed);
        Assert.Equal(2, published);
        Assert.False(Directory.Exists(staging));
        await fixture.VerifyOriginalAsync();
        Assert.Equal(1080, Assert.Single(fixture.Renderer.Requests).MaximumShortSide);
    }

    [Fact]
    public async Task CollagePublishesPopulatedCoverAndEmptyPortableFrames()
    {
        await using var fixture = await Fixture.CreateAsync();
        var document = WMCollageTemplate.Create();
        document.ID = fixture.Request.TemplateId;
        document.CanvasSizing.ReferenceWidth = document.CanvasSizing.ReferenceHeight = 160;
        var frame = WMCollageTemplate.AddFrame(document);
        var folder = Path.GetDirectoryName(fixture.ConfigPath)!;
        var sessionPhoto = Path.Combine(Path.GetDirectoryName(folder)!, "session-photo.png");
        File.Copy(fixture.LogoPath, sessionPhoto);
        WMCollageTemplate.Assign(document, frame, sessionPhoto);
        var slot = WMPosterAssetSlots.Find(document, frame)!;
        slot.SetCropSettings(WMCropSettings.Identity with { CenterX = .33, VisibleWidth = .5 }, 48, 32);
        var expectedCrop = slot.Crop.Settings;
        var second = WMCollageTemplate.AddFrame(document);
        var sparse = WMPosterApplicationPlanner.FromCollage(document, [second.PosterMetadata!.AssetSlotId], ["blue"]);
        Assert.Equal(second.PosterMetadata.AssetSlotId, Assert.Single(Assert.Single(sparse.Outputs).Bindings).SlotId);
        await new WMTemplateStore().SaveForEditorAsync(document, Path.GetDirectoryName(folder)!, Path.GetFileName(folder));
        Assert.Equal(sessionPhoto, frame.Path);
        Assert.False(File.Exists(fixture.LogoPath));
        var reopened = await WMTemplateDocument.LoadAsync(fixture.ConfigPath);
        Assert.All(WMCollageTemplate.Frames(reopened), f => Assert.True(string.IsNullOrEmpty(f.Path)));
        var coverPath = Path.Combine(folder, WMTemplateStore.CollagePreviewFile);
        var composedPreview = await File.ReadAllBytesAsync(coverPath);
        var timestamp = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(coverPath, timestamp);
        await new WMTemplateStore().SaveForEditorAsync(document, Path.GetDirectoryName(folder)!, Path.GetFileName(folder));
        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(coverPath));
        await new WMTemplateStore().SaveForEditorAsync(reopened, Path.GetDirectoryName(folder)!, Path.GetFileName(folder));
        Assert.Equal(composedPreview, await File.ReadAllBytesAsync(coverPath));
        fixture.Publisher.OnPublish = (publication, _) =>
        {
            using var image = SKBitmap.Decode(publication.PreviewPath);
            var photo = image.GetPixel(40, 40);
            Assert.True(photo.Red > 240 && photo.Green < 160 && photo.Blue < 115, $"预览照片像素 {photo}");
            Assert.True(image.GetPixel(112, 40).Green > 245);
            using var archive = ZipFile.OpenRead(publication.ArchivePath);
            Assert.Equal("config.json", Assert.Single(archive.Entries).FullName);
            using var reader = new StreamReader(archive.Entries[0].Open());
            var template = Global.ReadConfig(reader.ReadToEnd());
            var frames = WMCollageTemplate.Frames(template);
            Assert.Equal(2, frames.Count);
            Assert.All(frames, f =>
            {
                Assert.True(string.IsNullOrEmpty(f.Path));
                Assert.Null(WMPosterAssetSlots.Find(template, f)!.DefaultAssetId);
            });
            Assert.Equal(expectedCrop, WMPosterAssetSlots.Find(template, frames[0])!.Crop.Settings);
            return Task.FromResult(new API<bool?> { success = true, data = true });
        };
        var result = await fixture.CreateService().UploadLocalAsync(fixture.Request, default, fixture.ConfigPath);
        Assert.True(result.IsSuccess, result.Message);

        // Referenced artwork remains portable alongside the empty photo frames.
        var decoration = (WMLogo)WMControlTree.Add(reopened, typeof(WMLogo), null);
        decoration.Path = coverPath;
        var exportRoot = Path.Combine(Path.GetDirectoryName(folder)!, "portable-test");
        await new WMTemplateStore().SavePackageAsync(reopened, exportRoot);
        var packageRoot = Path.Combine(exportRoot, reopened.ID);
        var packaged = await WMTemplateDocument.LoadAsync(Path.Combine(packageRoot, "config.json"));
        Assert.True(File.Exists(Assert.Single(packaged.Children.OfType<WMLogo>()).Path));
        Assert.All(WMCollageTemplate.Frames(packaged), f => Assert.True(string.IsNullOrEmpty(f.Path)));
        Assert.Equal(2, Directory.EnumerateFiles(packageRoot, "*", SearchOption.AllDirectories).Count());
    }

    [Theory]
    [InlineData(false, WMTemplateMarketplaceStatus.Denied)]
    [InlineData(true, WMTemplateMarketplaceStatus.Cancelled)]
    public async Task PublishRejected_DoesNotRenderOrBuildACloudPackage(bool ownsTemplate, WMTemplateMarketplaceStatus expected)
    {
        await using var fixture = await Fixture.CreateAsync();
        fixture.Publisher.Ownership = new(true, ownsTemplate, 2);
        var confirmations = 0;
        var service = fixture.CreateService((_, _) => { confirmations++; return Task.FromResult(false); });

        var result = await service.UploadLocalAsync(fixture.Request, CancellationToken.None, fixture.ConfigPath);

        Assert.Equal(expected, result.Status);
        Assert.Equal(ownsTemplate ? 1 : 0, confirmations);
        Assert.Empty(fixture.Renderer.Requests);
        Assert.Equal(0, fixture.Publisher.UploadCount);
        await fixture.VerifyOriginalAsync();
    }

    [Fact]
    public async Task Publish_ReportsRequiredFeatureLevelForVisualStylesTemplate()
    {
        await using var fixture = await Fixture.CreateAsync();
        var canvas = Global.ReadConfig(await File.ReadAllTextAsync(fixture.ConfigPath));
        canvas.SheetPresentation = new WMSheetPresentation { Rotation = -1.5 };
        await File.WriteAllTextAsync(fixture.ConfigPath, Global.CanvasSerializeTemplateFile(canvas));

        WMMarketTemplatePublication? captured = null;
        fixture.Publisher.OnPublish = (publication, _) =>
        {
            captured = publication;
            return Task.FromResult(new API<bool?> { success = true, data = true });
        };

        var result = await fixture.CreateService().UploadLocalAsync(fixture.Request, CancellationToken.None, fixture.ConfigPath);

        Assert.True(result.IsSuccess);
        Assert.NotNull(captured);
        Assert.Equal(WMTemplateFeatureLevels.VisualStylesV1, captured!.RequiredFeatureLevel);
    }

    [Fact]
    public async Task PublishCancelled_ReleasesThePackageAndUnblocksAnotherAttempt()
    {
        await using var fixture = await Fixture.CreateAsync();
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Publisher.OnPublish = async (publication, token) =>
        {
            entered.SetResult(publication.ArchivePath);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new API<bool?> { success = true, data = true };
        };
        var active = fixture.CreateService().UploadLocalAsync(fixture.Request, cancellation.Token, fixture.ConfigPath);
        var archive = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            Assert.True(File.Exists(archive));
            var second = await fixture.CreateService().UploadLocalAsync(fixture.Request, CancellationToken.None, fixture.ConfigPath);
            Assert.Equal(WMTemplateMarketplaceStatus.Failed, second.Status);
            Assert.Equal(1, fixture.Publisher.UploadCount);
        }
        finally { cancellation.Cancel(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => active);
        Assert.False(Directory.Exists(Path.GetDirectoryName(archive)));
        await fixture.VerifyOriginalAsync();

        fixture.Publisher.OnPublish = (_, _) => Task.FromResult(new API<bool?> { success = true, data = true });
        Assert.True((await fixture.CreateService().UploadLocalAsync(fixture.Request, CancellationToken.None, fixture.ConfigPath)).IsSuccess);
        Assert.Equal(2, fixture.Publisher.UploadCount);
        Assert.Single(fixture.Renderer.Requests);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string libraryRoot;
        private readonly string templateFolder;
        private readonly WMObjectUrlRegistry urls;
        private readonly WMTemplateStore store = new();
        private readonly WMTemplateLibraryService library;
        private Dictionary<string, byte[]> original = [];
        private Fixture()
        {
            Root = Directory.CreateTempSubdirectory("WatermarkMarketFlow-").FullName;
            libraryRoot = Path.Combine(Root, "templates");
            templateFolder = Path.Combine(libraryRoot, "Imported folder");
            var resources = Path.Combine(templateFolder, "resources");
            Directory.CreateDirectory(resources);
            LogoPath = Path.Combine(resources, "accent.png");
            FontPath = Path.Combine(resources, "local-font.ttf");
            var metrics = new WMWorkspacePerformanceCounters();
            urls = new(new WMNativeSurfaceBackend(), metrics);
            library = new(new WatermarkHelper(), urls, metrics, libraryRoot, Path.Combine(Root, "previews"));
            Request = new("POSTER", " 模板市场名称 ", 3, " 示例 ", " 城市 ");
            ConfigPath = Path.Combine(templateFolder, "config.json");
        }

        public string Root { get; }
        public string LogoPath { get; }
        public string FontPath { get; }
        public string ConfigPath { get; }
        public WMTemplateUploadRequest Request { get; }
        public TestPublisher Publisher { get; } = new();
        public RecordingRenderer Renderer { get; } = new();

        public static async Task<Fixture> CreateAsync()
        {
            var fixture = new Fixture();
            using var logo = new SKBitmap(48, 32);
            logo.Erase(SKColors.Coral);
            using var data = logo.Encode(SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(fixture.LogoPath, data.ToArray());
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "WatermarkTestMarks.ttf"), fixture.FontPath);
            var document = new WMCanvas
            {
                ID = "POSTER", Name = "本地模板", Version = 2, LayoutSchemaVersion = 2,
                ImageProperties = new() { Show = false },
                CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 1280, ReferenceHeight = 1200 },
                Children =
                [
                    new WMLogo { ID = "LOGO", Path = "resources/accent.png", Percent = 10, Style = new() { Position = WMPosition.Absolute } },
                    new WMText
                    {
                        ID = "TEXT", FontFamily = "resources/local-font.ttf", FontSize = 4,
                        Exifs = [new() { Prefix = "Photo" }], Style = new() { Position = WMPosition.Absolute }
                    }
                ]
            };
            await File.WriteAllTextAsync(fixture.ConfigPath, Global.CanvasSerialize(document));
            await File.WriteAllTextAsync(Path.Combine(fixture.templateFolder, "local-note.txt"), "Only stored locally.");
            var files = Directory.EnumerateFiles(fixture.templateFolder, "*", SearchOption.AllDirectories);
            foreach (var path in files) fixture.original[path] = await File.ReadAllBytesAsync(path);
            return fixture;
        }

        public WMTemplateMarketplaceService CreateService(Func<string, string, Task<bool>>? confirm = null) =>
            new(new APIHelper(), store, library, new Accounts(), confirm ?? ((_, _) => Task.FromResult(true)),
                () => Task.CompletedTask, Publisher, Renderer);

        public async Task VerifyOriginalAsync()
        {
            Assert.Equal(original.Keys.Order(), Directory.EnumerateFiles(templateFolder, "*", SearchOption.AllDirectories).Order());
            foreach (var pair in original) Assert.Equal(pair.Value, await File.ReadAllBytesAsync(pair.Key));
        }

        public async ValueTask DisposeAsync()
        {
            await library.DisposeAsync();
            await urls.DisposeAsync();
            Directory.Delete(Root, true);
        }
    }

    private sealed class TestPublisher : IWMMarketTemplatePublicationApi
    {
        public WMMarketTemplateOwnership Ownership { get; set; } = new(false, false);
        public int UploadCount { get; private set; }
        public Func<WMMarketTemplatePublication, CancellationToken, Task<API<bool?>>>? OnPublish { get; set; }
        public Task<WMMarketTemplateOwnership> InspectPublicationAsync(string templateId, string userId, CancellationToken token) =>
            Task.FromResult(Ownership);
        public Task<API<bool?>> PublishMarketTemplateAsync(WMMarketTemplatePublication publication, CancellationToken token)
        {
            UploadCount++;
            return OnPublish!(publication, token);
        }
    }

    private sealed class RecordingRenderer : IWMTemplateRenderer
    {
        private readonly WMTemplateRenderer inner = new(new WatermarkHelper());
        public List<WMTemplateRenderRequest> Requests { get; } = [];
        public Task<byte[]> RenderAsync(WMTemplateRenderRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return inner.RenderAsync(request, cancellationToken);
        }
        public SKBitmap RenderBitmap(WMCanvas canvas, SKBitmap source, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class Accounts : IWMAccountService
    {
        public WMAccountState State { get; } = new(true, "market-test-owner", "创作者", null, null, false, 0, null);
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
