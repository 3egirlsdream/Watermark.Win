using Microsoft.JSInterop;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMTemplateLibraryFingerprintTests
{
    [Fact]
    public async Task ConfigTimestampChange_RetainsReadyPreviewWithoutRenderingOrPublishing()
    {
        await using var fixture = await Fixture.CreateAsync();
        var first = Assert.Single(fixture.Library.Templates);
        var before = fixture.Metrics.Snapshot();
        File.SetLastWriteTimeUtc(fixture.Config, DateTime.UtcNow.AddDays(-1));
        await fixture.Library.RefreshChangedAsync();
        await fixture.Library.EnsurePreviewAsync(first.ID);
        var current = Assert.Single(fixture.Library.Templates);
        Assert.Same(first.Canvas, current.Canvas);
        Assert.Equal(first.Src, current.Src);
        Assert.Equal(before.Calls, fixture.Metrics.Snapshot().Calls);
        Assert.Equal(1, fixture.Urls.ActiveLeaseCount);
        Assert.Empty(fixture.Backend.Revoked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ContentOrResourceChange_ReplacesExactlyOnePreview(bool resource)
    {
        await using var fixture = await Fixture.CreateAsync();
        var first = Assert.Single(fixture.Library.Templates);
        var before = fixture.Metrics.Snapshot();
        if (resource)
        {
            var asset = Path.Combine(Path.GetDirectoryName(fixture.Config)!, "asset.bin");
            await File.WriteAllBytesAsync(asset, [4, 5, 6]);
            File.SetLastWriteTimeUtc(asset, DateTime.UtcNow.AddDays(-1));
        }
        else
        {
            var timestamp = File.GetLastWriteTimeUtc(fixture.Config);
            var text = await File.ReadAllTextAsync(fixture.Config);
            var changed = text.Replace("#FFFFFFFF", "#102030FF", StringComparison.Ordinal);
            Assert.NotEqual(text, changed); Assert.Equal(text.Length, changed.Length);
            await File.WriteAllTextAsync(fixture.Config, changed);
            File.SetLastWriteTimeUtc(fixture.Config, timestamp);
        }
        await fixture.Library.RefreshChangedAsync();
        await UntilAsync(() => Assert.Single(fixture.Library.Templates).Src is { Length: > 0 } src && src != first.Src);
        var after = fixture.Metrics.Snapshot();
        foreach (var stage in new[] { WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode, WMWorkspaceMetricStage.BlobCreate })
            Assert.Equal(before.Calls.GetValueOrDefault(stage) + 1, after.Calls.GetValueOrDefault(stage));
        Assert.Equal(1, fixture.Urls.ActiveLeaseCount);
        Assert.Equal(first.Src, Assert.Single(fixture.Backend.Revoked));
        if (!resource) Assert.Equal("#102030FF", Assert.Single(fixture.Library.Templates).Canvas.BackgroundColor);
    }

    [Fact]
    public async Task ResourceWithPreservedFileLengthAndTimestampReplacesItsPreview()
    {
        await using var fixture = await Fixture.CreateAsync();
        var first = Assert.Single(fixture.Library.Templates);
        var asset = Path.Combine(Path.GetDirectoryName(fixture.Config)!, "asset.bin");
        var timestamp = File.GetLastWriteTimeUtc(asset);
        var before = fixture.Metrics.Snapshot();

        await File.WriteAllBytesAsync(asset, [4, 5, 6]);
        File.SetLastWriteTimeUtc(asset, timestamp);
        await fixture.Library.RefreshChangedAsync();
        Assert.NotSame(first.Canvas, Assert.Single(fixture.Library.Templates).Canvas);
        await UntilAsync(() => Assert.Single(fixture.Library.Templates).Src is { Length: > 0 } src && src != first.Src);

        var ready = Assert.Single(fixture.Library.Templates);
        var after = fixture.Metrics.Snapshot();
        foreach (var stage in new[] { WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode, WMWorkspaceMetricStage.BlobCreate })
            Assert.Equal(before.Calls.GetValueOrDefault(stage) + 1, after.Calls.GetValueOrDefault(stage));
        File.SetLastWriteTimeUtc(asset, timestamp.AddDays(-1));
        await fixture.Library.RefreshChangedAsync();
        Assert.Equal(ready.Src, Assert.Single(fixture.Library.Templates).Src);
        Assert.Equal(after.Calls, fixture.Metrics.Snapshot().Calls);
        Assert.Equal(first.Src, Assert.Single(fixture.Backend.Revoked));
    }

    [Fact]
    public async Task UnchangedRefresh_RetriesFailedPreviewWithoutAnExplicitInvalidation()
    {
        await using var fixture = await Fixture.CreateAsync(failFirst: true);
        Assert.Empty(Assert.Single(fixture.Library.Templates).Src);
        Assert.Equal(1, fixture.Helper.Calls);
        await fixture.Library.RefreshChangedAsync();
        await UntilAsync(() => Assert.Single(fixture.Library.Templates).Src.Length > 0);
        Assert.Equal(2, fixture.Helper.Calls);
        Assert.Equal(1, fixture.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));
        Assert.Equal(1, fixture.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.BlobCreate));
        Assert.Equal(1, fixture.Urls.ActiveLeaseCount);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.True(condition());
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-library-fingerprint", Guid.NewGuid().ToString("N"));
        public CountingHelper Helper { get; }
        public RecordingBackend Backend { get; } = new();
        public WMWorkspacePerformanceCounters Metrics { get; } = new();
        public WMObjectUrlRegistry Urls { get; }
        public WMTemplateLibraryService Library { get; }
        public string Config => Path.Combine(root, "Templates", "fingerprint", "config.json");

        private Fixture(bool failFirst)
        {
            Helper = new CountingHelper(failFirst);
            Urls = new WMObjectUrlRegistry(Backend, Metrics);
            Library = new WMTemplateLibraryService(Helper, Urls, Metrics, Path.Combine(root, "Templates"), Path.Combine(root, "Cache"));
        }

        public static async Task<Fixture> CreateAsync(bool failFirst = false)
        {
            Assert.False(Global.IsMobile);
            var fixture = new Fixture(failFirst);
            Directory.CreateDirectory(Path.GetDirectoryName(fixture.Config)!);
            var canvas = new WMCanvas { ID = "fingerprint", Name = "Fingerprint", LayoutSchemaVersion = 2,
                BackgroundColor = "#FFFFFFFF", ImageProperties = new WMImage { Show = false },
                CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 } };
            await File.WriteAllTextAsync(fixture.Config, Global.CanvasSerialize(canvas));
            await File.WriteAllBytesAsync(Path.Combine(Path.GetDirectoryName(fixture.Config)!, "asset.bin"), [1, 2, 3]);
            await fixture.Library.RefreshChangedAsync();
            if (!failFirst) await UntilAsync(() => fixture.Library.Templates.SingleOrDefault()?.Src is { Length: > 0 });
            return fixture;
        }

        public async ValueTask DisposeAsync()
        {
            await Library.DisposeAsync(); await Urls.DisposeAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private sealed class CountingHelper(bool failFirst) : IWMWatermarkHelper
    {
        private int calls;
        public int Calls => Volatile.Read(ref calls);
        public Task<byte[]> GenerationAsync(WMCanvas canvas, WMZipedTemplate? ziped, bool preview, bool designMode = false)
            => Interlocked.Increment(ref calls) == 1 && failFirst
                ? Task.FromException<byte[]>(new IOException("Synthetic preview failure"))
                : Task.FromResult<byte[]>([1, 2, 3]);
        public byte[] Generation(WMCanvas canvas, WMZipedTemplate? ziped, bool preview, bool designMode = false) => throw new NotSupportedException();
        public Task<WMDesignRenderResult> GenerationDesignPreviewAsync(WMCanvas canvas, WMZipedTemplate? ziped, CancellationToken token = default) => throw new NotSupportedException();
        public Task<byte[]> SplitImages(List<string> images, bool horizon, bool preview) => throw new NotSupportedException();
    }

    private sealed class RecordingBackend : IJSRuntime
    {
        private int next;
        public List<string> Revoked { get; } = [];
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken token, object?[]? args)
        {
            if (identifier == "watermarkObjectUrls.createFromStream") return ValueTask.FromResult((TValue)(object)$"blob:fingerprint-{Interlocked.Increment(ref next)}");
            if (identifier == "watermarkObjectUrls.revoke") { Revoked.Add((string)args![0]!); return ValueTask.FromResult(default(TValue)!); }
            throw new InvalidOperationException(identifier);
        }
    }
}
