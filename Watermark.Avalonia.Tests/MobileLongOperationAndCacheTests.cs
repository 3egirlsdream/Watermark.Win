using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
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
using Storage = Watermark.Avalonia.Tests.MobileMilestone2GalleryTests.Storage;

namespace Watermark.Avalonia.Tests;

public sealed class MobileLongOperationAndCacheTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private readonly string root = Path.Combine(Path.GetTempPath(), "litograph-m6-" + Guid.NewGuid().ToString("N"));

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManagementSettingsMeasuresAndClearsOnlyTheInjectedStagingCache(bool available)
    {
        using var staging = new MobileStagingCache(Path.Combine(root, "gallery-staging"));
        var original = Path.Combine(root, "original.jpg");
        Directory.CreateDirectory(root);
        await File.WriteAllBytesAsync(original, [1, 2, 3]);
        var entry = ExternalEntry("original");
        var staged = await staging.GetOrStageAsync(entry, _ => Task.FromResult<Stream>(File.OpenRead(original)));
        var preview = Path.Combine(root, "Cache", "template-previews", "preview.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(preview)!);
        await File.WriteAllBytesAsync(preview, [4]);

        await using var fixture = await OpenAsync([], new WMLocalExportSink(), staging: available ? staging : null);
        Click(fixture.Shell, "管理与设置");
        var hub = Assert.IsType<MobileManagementHubPage>(fixture.Shell.CurrentPage);
        fixture.Window.UpdateLayout();
        Click(hub, "设置");
        var settings = Assert.IsType<MobileSettingsPage>(hub.Navigation.CurrentPage);
        await settings.PendingLoad;
        await hub.Maintenance.PendingAction;
        fixture.Window.UpdateLayout();

        if (!available)
        {
            Assert.Null(Find(settings, "清理外置暂存"));
            return;
        }

        Assert.Contains(Find(settings, "清理外置暂存")!.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "3 B");
        Click(settings, "清理临时缓存");
        await settings.PendingAction;
        Assert.False(File.Exists(preview));
        Assert.True(File.Exists(staged));
        Assert.Equal(3L, staging.GetCurrentSizeBytes());

        Click(settings, "清理外置暂存");
        await settings.PendingAction;
        fixture.Window.UpdateLayout();
        Assert.Contains(Find(settings, "清理外置暂存")!.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == "0 B");
        Assert.False(File.Exists(staged));
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(original));
    }

    [Fact]
    public async Task ClearAndTrimPreserveActiveReaderAndWriterAndIgnoreUnrelatedFiles()
    {
        using var staging = new MobileStagingCache(Path.Combine(root, "gallery-staging"));
        var readingEntry = ExternalEntry("reading");
        var old = await staging.GetOrStageAsync(ExternalEntry("old"), _ => BytesAsync());
        var unrelated = Path.Combine(Path.GetDirectoryName(old)!, "unrelated.jpg");
        await File.WriteAllBytesAsync(unrelated, [9]);
        using var reader = await staging.AcquireReadOnlyPathAsync(readingEntry, _ => BytesAsync());
        using var secondReader = await staging.AcquireReadOnlyPathAsync(readingEntry, _ => throw new InvalidOperationException("Cache miss."));
        using var stream = File.OpenRead(reader.Path);
        var started = Signal();
        var finish = Signal();
        var writing = ExternalEntry("writing");
        var write = staging.AcquireReadOnlyPathAsync(writing, _ => Task.FromResult<Stream>(new PausedStream(started, finish)));
        try
        {
            await started.Task.WaitAsync(Timeout);
            using var cancelWaiter = new CancellationTokenSource();
            var waiter = staging.AcquireReadOnlyPathAsync(writing, _ => throw new InvalidOperationException("Duplicate staging write."),
                cancelWaiter.Token);
            cancelWaiter.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter.WaitAsync(Timeout));
            var partial = Assert.Single(Directory.EnumerateFiles(Path.GetDirectoryName(old)!, ".tmp-*"));
            await staging.ClearAsync();
            Assert.True(File.Exists(partial));
            Assert.False(File.Exists(old));
            Assert.Equal(3L, staging.GetCurrentSizeBytes());
            Assert.Equal(1, stream.ReadByte());
            reader.Dispose();
            await staging.TrimAsync(0);
            Assert.True(File.Exists(secondReader.Path));
        }
        finally { finish.TrySetResult(); }

        using var written = await write.WaitAsync(Timeout);
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(written.Path));
        await staging.ClearAsync();
        Assert.Equal(6L, staging.GetCurrentSizeBytes());
        stream.Dispose();
        secondReader.Dispose();
        written.Dispose();
        await staging.ClearAsync();
        Assert.Equal(0L, staging.GetCurrentSizeBytes());
        Assert.Equal(new byte[] { 9 }, await File.ReadAllBytesAsync(unrelated));
    }

    [AvaloniaFact]
    public async Task ForegroundWindowTracksOverlappingWorkAndIsClearedAfterFailure()
    {
        var screen = new MobileForegroundScreen();
        var firstWindow = false;
        var secondWindow = false;
        void FirstWindow(bool value) => firstWindow = value;
        screen.SetWindow(FirstWindow);
        var runner = new MobileLongOperation((_, _) => screen.Begin());
        using var cancellation = new CancellationTokenSource();
        var entered = Signal();
        var finish = Signal();
        var first = runner.RunAsync("first", async token =>
        {
            entered.SetResult();
            await Task.Delay(System.Threading.Timeout.Infinite, token);
        }, cancellation.Token);
        await entered.Task.WaitAsync(Timeout);
        Assert.True(firstWindow);
        var overlapping = Signal();
        var second = runner.RunAsync("second", async _ =>
        {
            overlapping.SetResult();
            await finish.Task.WaitAsync(Timeout);
            throw new IOException("Export failed");
        }, CancellationToken.None);
        await overlapping.Task.WaitAsync(Timeout);
        screen.ClearWindow(FirstWindow);
        Assert.False(firstWindow);
        screen.SetWindow(value => secondWindow = value);
        screen.ClearWindow(FirstWindow);
        Assert.True(secondWindow);

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(Timeout));
        Assert.True(secondWindow);
        finish.SetResult();
        await Assert.ThrowsAsync<IOException>(() => second.WaitAsync(Timeout));
        Assert.False(secondWindow);
    }

    [AvaloniaTheory]
    [InlineData("direct", "cancel")]
    [InlineData("direct", "close")]
    [InlineData("direct", "complete")]
    [InlineData("workshop", "expire")]
    public async Task ExportProtectionLastsThroughActualRenderingAndPublishing(string route, string stop)
    {
        var entries = CreatePhotos(1);
        var platform = new TestPlatform();
        var sink = new BlockingSink(Path.Combine(root, "exported"));
        await using var fixture = await OpenAsync(entries, sink, platform.Operation);
        await fixture.Shell.ToggleSelectionAsync(entries[0]);
        if (route == "direct") await ClickWhenReadyAsync(fixture, fixture.Shell, "直接导出");
        else
        {
            await ClickWhenReadyAsync(fixture, fixture.Shell, "调色");
            await UntilAsync(fixture, () => fixture.Shell.CurrentPage is MobileColorStudioPage);
            var page = Assert.IsType<MobileColorStudioPage>(fixture.Shell.CurrentPage);
            await page.Initialization.WaitAsync(Timeout);
            await ClickWhenReadyAsync(fixture, page, "导出调色");
        }

        await UntilAsync(fixture, () => Find(fixture.Shell.Dialogs, "开始导出 (1 张)") is { IsEffectivelyEnabled: true });
        Assert.Empty(platform.Names);
        Click(fixture.Shell.Dialogs, "开始导出 (1 张)");
        await sink.Entered.Task.WaitAsync(Timeout);
        Assert.Equal(new[] { "Litograph.Export" }, platform.Names);
        Assert.Equal(1, platform.Active);
        if (stop == "complete")
        {
            sink.Complete.SetResult();
            await UntilAsync(fixture, () => Find(fixture.Shell.Dialogs, "完成") is { IsEffectivelyEnabled: true });
            Assert.True(File.Exists(sink.PublishedPath));
        }
        else if (stop == "expire")
        {
            platform.Expire!();
            platform.Expire!();
            Assert.Equal(0, platform.Active);
        }
        else if (stop == "close") fixture.View.Dispose();
        else
        {
            await UntilAsync(fixture, () => Find(fixture.Shell.Dialogs, "取消导出") is { IsEffectivelyEnabled: true });
            Click(fixture.Shell.Dialogs, "取消导出");
        }

        if (stop != "complete") await sink.Canceled.Task.WaitAsync(Timeout);
        await UntilAsync(fixture, () => platform.Active == 0);
        Assert.Equal(1, platform.Released);
        Assert.True(sink.Rendered);
    }

    [AvaloniaFact]
    public async Task StarTrailExpiresDuringFrameDecodingAndCanComputeAgain()
    {
        var entries = CreatePhotos(5, 960);
        var platform = new TestPlatform();
        await using var fixture = await OpenAsync(entries, new WMLocalExportSink(), platform.Operation);
        foreach (var entry in entries) await fixture.Shell.ToggleSelectionAsync(entry);
        fixture.Shell.OpenActionDrawer();
        await ClickWhenReadyAsync(fixture, fixture.Shell, "星轨合成");
        await UntilAsync(fixture, () => fixture.Shell.CurrentPage is MobileStarTrailStudioPage);
        var page = Assert.IsType<MobileStarTrailStudioPage>(fixture.Shell.CurrentPage);
        await page.Initialization.WaitAsync(Timeout);
        Assert.Empty(platform.Names);
        var controller = page.Session!.Host.Controller;
        var activeDuringDecode = 0;
        void OnDecode(WMWorkspaceState state)
        {
            if (!state.MultiFrameTool.IsBusy || state.Stage != WMOperationStage.Decoding || activeDuringDecode != 0) return;
            activeDuringDecode = platform.Active;
            platform.Expire?.Invoke();
        }
        controller.Changed += OnDecode;
        try { await page.UpdatePreviewAsync().WaitAsync(Timeout); }
        finally { controller.Changed -= OnDecode; }

        Assert.Equal(1, activeDuringDecode);
        Assert.Equal("多帧预览已取消", controller.State.Message);
        Assert.Equal(1, platform.Released);
        Assert.Equal(0, platform.Active);

        await page.UpdatePreviewAsync().WaitAsync(Timeout);
        Assert.Equal("多帧预览已更新", controller.State.Message);
        Assert.Equal(new[] { "Litograph.StarTrail", "Litograph.StarTrail" }, platform.Names);
        Assert.Equal(2, platform.Released);
    }

    private async Task<Fixture> OpenAsync(MobilePhotoEntry[] entries, IWMExportSink sink,
        MobileLongOperation? operation = null, MobileStagingCache? staging = null)
    {
        var storage = new Storage { Entries = entries, Materialize = entry => entry.SourceUriOrPath };
        var catalog = new MobileGalleryCatalog(root);
        await catalog.AddFolderAsync("default", new("local", "测试相册", root, MobileStorageVolumeKind.Internal, false, true, true));
        var services = MobileProfileAccountTests.Milestone4Services(root, storage, sink);
        var cache = new WMCacheMaintenanceService(services.Workspace.Sessions, new APIHelper(),
            pathConfiguration: new WMAppPath { BasePath = root, MarketFolder = Path.Combine(root, "market"), LogoesFolder = Path.Combine(root, "logos") });
        var view = new MobileV2ApplicationView(services with { Cache = cache, LongOperation = operation, StagingCache = staging }, root, root);
        var window = new Window { Width = 393, Height = 850, Content = view };
        window.Show();
        await view.Privacy.ChooseAsync(true);
        await view.Privacy.PendingStartup.WaitAsync(Timeout);
        var shell = Assert.IsType<MobileGalleryShell>(view.Shell);
        await shell.PendingLoad.WaitAsync(Timeout);
        return new(window, view, shell);
    }

    private MobilePhotoEntry[] CreatePhotos(int count, int edge = 64)
    {
        Directory.CreateDirectory(root);
        return Enumerable.Range(0, count).Select(index =>
        {
            using var bitmap = new SKBitmap(edge, edge);
            bitmap.Erase(new SKColor((byte)(35 + index * 10), 50, 80));
            using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
            var name = $"frame-{index}.jpg";
            var path = Path.Combine(root, name);
            File.WriteAllBytes(path, data.ToArray());
            return new MobilePhotoEntry(name, name, name, path, data.Size, 1, 1, ".jpg", false, null);
        }).ToArray();
    }

    private static MobilePhotoEntry ExternalEntry(string id) =>
        new(id, id + ".jpg", id + ".jpg", $"content://test/{id}", 3, 1, 1, ".jpg", true, "external");

    private static Task<Stream> BytesAsync() => Task.FromResult<Stream>(new MemoryStream([1, 2, 3]));
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static Button? Find(Control parent, string name) => parent.GetVisualDescendants().OfType<Button>()
        .FirstOrDefault(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);

    private static void Click(Control parent, string name)
    {
        var button = Find(parent, name);
        Assert.True(button is { IsEffectivelyEnabled: true }, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task UntilAsync(Fixture fixture, Func<bool> done)
    {
        using var timeout = new CancellationTokenSource(Timeout);
        while (true)
        {
            Dispatcher.UIThread.RunJobs();
            fixture.Window.UpdateLayout();
            if (done()) return;
            await Task.Delay(10, timeout.Token);
        }
    }

    private static async Task ClickWhenReadyAsync(Fixture fixture, Control parent, string name)
    {
        await UntilAsync(fixture, () => Find(parent, name) is { IsEffectivelyEnabled: true });
        Click(parent, name);
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private sealed record Fixture(Window Window, MobileV2ApplicationView View, MobileGalleryShell Shell) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Window.Content = null;
            Window.Close();
            await View.DisposeAsync();
        }
    }

    private sealed class TestPlatform
    {
        public List<string> Names { get; } = [];
        public int Active { get; private set; }
        public int Released { get; private set; }
        public Action? Expire { get; private set; }
        public MobileLongOperation Operation => new((name, expire) =>
        {
            Assert.True(Dispatcher.UIThread.CheckAccess());
            Names.Add(name);
            Expire = expire;
            Active++;
            return () =>
            {
                Assert.True(Dispatcher.UIThread.CheckAccess());
                Active--;
                Released++;
            };
        });
    }

    private sealed class BlockingSink(string outputDirectory) : IWMExportSink
    {
        public TaskCompletionSource Entered { get; } = Signal();
        public TaskCompletionSource Canceled { get; } = Signal();
        public TaskCompletionSource Complete { get; } = Signal();
        public bool Rendered { get; private set; }
        public string? PublishedPath { get; private set; }

        public async Task<string> SaveAsync(string path, string name, WMExportFormat format,
            WMExportDestinationKind destination, CancellationToken token = default)
        {
            using (var bitmap = SKBitmap.Decode(path)) Rendered = bitmap is not null;
            Entered.SetResult();
            try
            {
                await Complete.Task.WaitAsync(Timeout, token);
                PublishedPath = await new WMLocalExportSink().SaveAsync(path, name, format,
                    WMExportDestinationKind.SystemPicker, outputDirectory, token);
                return PublishedPath;
            }
            catch (OperationCanceledException)
            {
                Canceled.SetResult();
                throw;
            }
        }
    }

    private sealed class PausedStream(TaskCompletionSource started, TaskCompletionSource finish)
        : MemoryStream(new byte[] { 1, 2, 3 })
    {
        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            await destination.WriteAsync(new byte[] { (byte)ReadByte() }, cancellationToken);
            await destination.FlushAsync(cancellationToken);
            started.SetResult();
            await finish.Task.WaitAsync(Timeout);
            await base.CopyToAsync(destination, bufferSize, cancellationToken);
        }
    }
}
