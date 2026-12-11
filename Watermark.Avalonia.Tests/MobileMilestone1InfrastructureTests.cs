using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileMilestone1InfrastructureTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"litograph-milestone1-{Guid.NewGuid():N}");

    [Theory]
    [InlineData("photo.JPG", true, false, "JPG")]
    [InlineData("photo.jpeg", true, false, "JPG")]
    [InlineData("photo.png", true, false, "PNG")]
    [InlineData("camera.CR3", true, true, "CR3")]
    [InlineData("camera.arw", true, true, "ARW")]
    [InlineData("camera.dng", true, true, "DNG")]
    [InlineData("camera.nef", true, true, "NEF")]
    [InlineData("camera.raf", true, true, "RAF")]
    [InlineData("camera.orf", true, true, "ORF")]
    [InlineData("camera.pef", true, true, "RAW")]
    [InlineData("photo.jpg.txt", false, false, "")]
    [InlineData("notes", false, false, "")]
    [InlineData(null, false, false, "")]
    public void PhotoFormatsAreRecognized(string? name, bool supported, bool raw, string badge)
    {
        Assert.Equal(supported, MobilePhotoExtensions.IsSupportedPhotoName(name));
        Assert.Equal(raw, MobilePhotoExtensions.IsRawExtension(MobilePhotoExtensions.NormalizeExtension(name)));
        Assert.Equal(badge, MobilePhotoExtensions.GetFormatBadge(name));
    }

    [Fact]
    public async Task ExistingPhysicalFileIsReturnedWithoutCopying()
    {
        Directory.CreateDirectory(directory);
        var local = Path.Combine(directory, "original.dng");
        await File.WriteAllBytesAsync(local, [1, 2, 3]);
        using var cache = new MobileStagingCache(Path.Combine(directory, "staged"));
        var resolved = await cache.GetOrStageAsync(Entry("local", 3) with { SourceUriOrPath = local },
            _ => throw new InvalidOperationException("Physical file must bypass staging."));
        Assert.Equal(local, resolved);
        Assert.Equal(0, cache.GetCurrentSizeBytes());
    }

    [Fact]
    public async Task FingerprintReusesAStagedFileAndChangesWithSourceVersion()
    {
        using var cache = new MobileStagingCache(directory);
        var entry = Entry("one", 3);
        var path = await cache.GetOrStageAsync(entry, _ => Bytes(3));
        Assert.Equal(path, await cache.GetOrStageAsync(entry, _ => throw new InvalidOperationException("Cache miss.")));
        var changed = await cache.GetOrStageAsync(entry with { ModifiedUnixMs = 2 }, _ => Bytes(3));
        Assert.NotEqual(path, changed);
        Assert.Equal(new byte[] { 0, 0, 0 }, await File.ReadAllBytesAsync(path));
        Assert.EndsWith(".dng", path);
        Assert.Equal(32, Path.GetFileNameWithoutExtension(path).Length);
        Assert.Empty(Directory.EnumerateFiles(directory, ".tmp-*"));
    }

    [Fact]
    public async Task ConcurrentRequestsShareOneTransferAndEachWaiterCanCancel()
    {
        using var cache = new MobileStagingCache(directory);
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var opens = 0;
        async Task<Stream> Open(CancellationToken token)
        {
            Interlocked.Increment(ref opens);
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
            return new MemoryStream(new byte[4]);
        }

        var entry = Entry("concurrent", 4);
        var canceled = cache.GetOrStageAsync(entry, Open, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var waiters = Enumerable.Range(0, 12).Select(_ => cache.GetOrStageAsync(entry, Open)).ToArray();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        release.TrySetResult();
        var paths = await Task.WhenAll(waiters).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(paths.Distinct());
        Assert.Equal(1, opens);
        Assert.Single(Directory.EnumerateFiles(directory));
    }

    [Fact]
    public async Task StagingEnforcesBudgetByEvictingLeastRecentlyUsedFile()
    {
        using var cache = new MobileStagingCache(directory, maxBytes: 8);
        var first = await cache.GetOrStageAsync(Entry("first", 4), _ => Bytes(4));
        var second = await cache.GetOrStageAsync(Entry("second", 4), _ => Bytes(4));
        File.SetLastWriteTimeUtc(second, DateTime.UtcNow.AddHours(-2));
        File.SetLastWriteTimeUtc(first, DateTime.UtcNow.AddHours(-1));
        await cache.GetOrStageAsync(Entry("first", 4), _ => throw new InvalidOperationException("Cache miss."));
        var third = await cache.GetOrStageAsync(Entry("third", 4), _ => Bytes(4));
        Assert.True(File.Exists(first));
        Assert.False(File.Exists(second));
        Assert.True(File.Exists(third));
        Assert.Equal(8, cache.GetCurrentSizeBytes());
        await cache.ClearAsync();
        Assert.Equal(0, cache.GetCurrentSizeBytes());
    }

    [Fact]
    public async Task CriticalPressureTrimsToOneQuarterOfTheBudget()
    {
        var pressure = new TestPressure();
        using var cache = new MobileStagingCache(directory, maxBytes: 16, pressure);
        for (var index = 0; index < 4; index++)
            await cache.GetOrStageAsync(Entry($"file-{index}", 4), _ => Bytes(4));

        pressure.Report(MobileMemoryPressureLevel.Critical);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (cache.GetCurrentSizeBytes() > 4) await Task.Delay(10, timeout.Token);
        Assert.Equal(4, cache.GetCurrentSizeBytes());
    }

    [Fact]
    public async Task GalleryRecordsRoundTripWithOnlyGeneratedMetadata()
    {
        var volume = new MobilePersistedVolume("external", "SD", "content://tree", MobileStorageVolumeKind.SdCard, true, true);
        MobileGalleryRecord[] value = [
            new("first", "Gallery", [volume], ["a.jpg"], ["excluded"], volume, [new("IMG_1.CR3", 10, 11, 12)]),
            new("second", "Empty", [], [], [])];
        var json = JsonSerializer.Serialize(value, MobileJsonContext.Default.MobileGalleryRecordArray);
        var roundTripped = JsonSerializer.Deserialize(json, MobileJsonContext.Default.MobileGalleryRecordArray);
        Assert.NotNull(roundTripped);
        Assert.Equal(json, JsonSerializer.Serialize(roundTripped, MobileJsonContext.Default.MobileGalleryRecordArray));

        var catalog = new MobileGalleryCatalog(directory);
        var created = await catalog.CreateGalleryAsync("Gallery");
        Assert.Equal("Gallery", created.Name);
        Assert.True(File.Exists(Path.Combine(directory, "litograph.db")));
    }

    [Fact]
    public async Task BrowserStateRoundTripsWithOnlyGeneratedMetadata()
    {
        var value = new MobilePhotoBrowserStateRecord("gallery", 4, "name", false, "date",
            new() { ["one"] = new(true, 5, ["landscape"], "{}") }, new() { ["external"] = ["one"] });
        var json = JsonSerializer.Serialize(value, MobileJsonContext.Default.MobilePhotoBrowserStateRecord);
        var roundTripped = JsonSerializer.Deserialize(json, MobileJsonContext.Default.MobilePhotoBrowserStateRecord);
        Assert.NotNull(roundTripped);
        Assert.Equal(json, JsonSerializer.Serialize(roundTripped, MobileJsonContext.Default.MobilePhotoBrowserStateRecord));

        var store = new MobilePhotoBrowserStateStore(directory);
        await store.SetActiveGalleryAsync("gallery");
        Assert.Equal("gallery", (await store.ReadAsync()).ActiveGalleryId);
    }

    [Fact]
    public async Task ExportPreferencesRoundTripWithOnlyGeneratedMetadata()
    {
        var value = new MobileExportPreferencesRecord("JPEG", 92, "custom", 2400, "SystemPicker");
        var store = new MobileExportPreferencesStore(directory);
        await store.WriteAsync(value);
        Assert.Equal(value, await store.ReadAsync());
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.WriteAsync(value with { JpegQuality = 80 }, cancel.Token));
        Assert.Equal(value, await store.ReadAsync());
    }

    private static MobilePhotoEntry Entry(string id, long size) =>
        new(id, id + ".dng", id + ".dng", "content://test/" + id, size, 1, 1, ".dng", true, "external");

    private static Task<Stream> Bytes(int count) => Task.FromResult<Stream>(new MemoryStream(new byte[count]));

    private sealed class TestPressure : IMobileMemoryPressureService
    {
        public event Action<MobileMemoryPressureLevel>? PressureChanged;
        public void Report(MobileMemoryPressureLevel level) => PressureChanged?.Invoke(level);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
