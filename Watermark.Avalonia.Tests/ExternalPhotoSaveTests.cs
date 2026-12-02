using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class ExternalPhotoSaveTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("wm-cull-copy-").FullName;

    public static IEnumerable<object[]> Matrix =>
        from layout in Enum.GetValues<SaveLayout>()
        from conflict in Enum.GetValues<SaveConflict>()
        select new object[] { (int)layout, (int)conflict };

    [Theory, MemberData(nameof(Matrix))]
    public async Task SaveMatrixPreservesOriginalsAndReturnsPreciselyTheLocalResults(int layoutIndex, int conflictIndex)
    {
        var layout = (SaveLayout)layoutIndex;
        var conflict = (SaveConflict)conflictIndex;
        var (volume, source, photo) = await Fixture();
        var destination = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
        var localFolder = layout switch
        {
            SaveLayout.Folders => Path.Combine(destination, "DCIM", "100TEST"),
            SaveLayout.TakenDate => Path.Combine(destination, "2026-11-29"),
            _ => destination
        };
        var local = Path.Combine(Directory.CreateDirectory(localFolder).FullName, "test.jpg");
        var original = File.ReadAllBytes(photo.File.Path);
        var service = new ExternalPhotoSave(new());
        Task<SaveResult> Run() => service.CopyAsync(source, [photo], new(destination, layout, conflict, null), [volume], null, default);
        var first = await Run();
        Assert.Equal((1, 0, 0), (first.Copied, first.Skipped, first.Failed));
        Assert.Equal(original, File.ReadAllBytes(local));
        var repeat = await Run();
        var skip = conflict is SaveConflict.Smart or SaveConflict.Skip;
        Assert.Equal((skip ? 0 : 1, skip ? 1 : 0, 0), (repeat.Copied, repeat.Skipped, repeat.Failed));
        if (conflict == SaveConflict.Skip) Assert.Empty(repeat.Photos);
        else Assert.Equal(conflict == SaveConflict.Rename ? "test_1.jpg" : "test.jpg", Path.GetFileName(Assert.Single(repeat.Photos).Path));
        File.WriteAllBytes(local, [7, 8]);
        var different = await Run();
        Assert.Equal(conflict == SaveConflict.Skip ? 0 : 1, different.Copied);
        Assert.Equal(conflict == SaveConflict.Overwrite ? original : new byte[] { 7, 8 }, File.ReadAllBytes(local));
        if (conflict is SaveConflict.Smart or SaveConflict.Rename)
        {
            var renamed = Assert.Single(different.Photos);
            Assert.Equal(conflict == SaveConflict.Rename ? "test_2.jpg" : "test_1.jpg", Path.GetFileName(renamed.Path));
            Assert.Equal(original, File.ReadAllBytes(renamed.Path));
            Assert.Equal(photo.Notes, renamed.Notes);
        }
        Assert.Equal(original, File.ReadAllBytes(photo.File.Path));
        Assert.Empty(Directory.GetFiles(destination, "*.tmp", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(7, true), InlineData(12, true), InlineData(13, true)]
    [InlineData(11, false), InlineData(17, false), InlineData(15, false)]
    public void FixedDiskDescriptorsDistinguishUsbSdMmcFromSataNvmeAndVirtual(int bus, bool external)
    {
        var descriptor = new byte[40];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(descriptor.AsSpan(28), bus);
        Assert.Equal(external, WindowsExternalStorage.IsExternalDescriptor(descriptor));
        Assert.False(WindowsExternalStorage.IsExternalDescriptor(descriptor.AsSpan(0, 16)));
    }

    [Fact]
    public void EachScopeMatchesOnlyItsOwnFiles()
    {
        var files = Enumerable.Range(0, 6).Select(i => new CullPhoto(new($"{i}.jpg", 10, 0, null, false),
            new(Rating: i, Favorite: i == 3, Pick: i == 5 ? PhotoPick.Accepted : PhotoPick.Rejected), i == 1)).ToArray();
        foreach (var s in Enum.GetValues<SaveScope>())
        {
            int[] expected = s switch
            {
                SaveScope.Checked => [1], SaveScope.Accepted => [5], SaveScope.Favorite => [3],
                _ => Enumerable.Range(s - SaveScope.OneStar + 1, 5 - (s - SaveScope.OneStar)).ToArray()
            };
            Assert.Equal(expected, files.Where(p => p.Matches(s)).Select(p => p.Notes.Rating));
        }
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task InterruptedWriteCleansPartialTemporaryAndKeepsBothExistingFiles(bool cancel)
    {
        var (volume, source, photo) = await Fixture();
        var output = Directory.CreateDirectory(Path.Combine(root, "output")).FullName;
        var target = Path.Combine(output, "test.jpg");
        File.WriteAllText(target, "original local");
        var before = File.ReadAllBytes(photo.File.Path);
        using var cts = new CancellationTokenSource();
        var service = new ExternalPhotoSave(new(), _ => new InterruptedStream(() =>
        {
            Assert.Single(Directory.GetFiles(output, "*.tmp"));
            if (cancel) { cts.Cancel(); cts.Token.ThrowIfCancellationRequested(); }
            throw new IOException("USB disconnected");
        }));
        var result = await service.CopyAsync(source, [photo], new(output, SaveLayout.Flat, SaveConflict.Overwrite, null), [volume], null, cts.Token);
        Assert.Equal((0, cancel ? 0 : 1, cancel), (result.Copied, result.Failed, result.Canceled));
        Assert.Empty(result.Photos);
        Assert.Equal("original local", File.ReadAllText(target));
        Assert.Equal(before, File.ReadAllBytes(photo.File.Path));
        Assert.Empty(Directory.GetFiles(output, "*.tmp"));
    }

    [Fact]
    public async Task RefusesExternalDestinationsAndDoesNotFollowFolderLinks()
    {
        var (volume, source, photo) = await Fixture();
        var save = new ExternalPhotoSave(new());
        await Assert.ThrowsAsync<IOException>(() => save.CopyAsync(source, [photo],
            new(source.Root, SaveLayout.Flat, SaveConflict.Overwrite, null), [volume], null, default));
        if (!OperatingSystem.IsWindows())
        {
            var output = Directory.CreateDirectory(Path.Combine(root, "local")).FullName;
            Directory.CreateSymbolicLink(Path.Combine(output, "DCIM"), source.Root);
            var result = await save.CopyAsync(source, [photo], new(output, SaveLayout.Folders, SaveConflict.Overwrite, null), [volume], null, default);
            Assert.Equal(1, result.Failed);
            Assert.False(Directory.Exists(Path.Combine(source.Root, "100TEST")));
        }
    }

    private sealed class InterruptedStream(Action interrupt) : MemoryStream
    {
        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            await destination.WriteAsync(new byte[] { 1, 2, 3 }, cancellationToken);
            interrupt();
        }
    }

    private async Task<(ExternalStorageVolume, ExternalGallery, CullPhoto)> Fixture()
    {
        var volume = new ExternalStorageVolume("fake", "USB", Directory.CreateDirectory(Path.Combine(root, "usb")).FullName);
        var source = ExternalGallery.Create(volume, volume.Root);
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(volume.Root, "DCIM", "100TEST")).FullName, "test.jpg");
        WritePhoto(path, jpeg: true);
        var gallery = PhotoGallery.Create("USB") with { External = source };
        var files = await Scan(gallery);
        return (volume, source, new(Assert.Single(files), new(Rating: 5, Favorite: true), true));
    }

    internal static async Task<GalleryFile[]> Scan(PhotoGallery gallery)
    {
        GallerySnapshot? last = null;
        await foreach (var snapshot in GalleryFileLoader.LoadAsync(gallery)) last = snapshot;
        Assert.Empty(last!.Unavailable);
        return last.Files;
    }

    internal static void WritePhoto(string path, bool jpeg)
    {
        using var bitmap = new SKBitmap(48, 32);
        bitmap.Erase(jpeg ? SKColors.Coral : SKColors.Teal);
        using var encoded = bitmap.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 95);
        File.WriteAllBytes(path, encoded.ToArray());
        if (jpeg) DesktopDesignerMouseCreationTests.EmbedRealCameraExif(path);
    }

    public void Dispose() => Directory.Delete(root, true);
}
