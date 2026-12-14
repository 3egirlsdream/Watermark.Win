using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopPhotoMergeWorkflowTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("litograph-merge-ui-").FullName;

    private static byte[] CreateJpeg(int width, int height, SKColor color)
    {
        using var bmp = new SKBitmap(width, height);
        bmp.Erase(color);
        using var data = bmp.Encode(SKEncodedImageFormat.Jpeg, 85);
        return data.ToArray();
    }

    [AvaloniaFact]
    public async Task StatusBarMergeToggleDefaultsOffAndMergesPairsAndSquareSubAlbums()
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "shoot")).FullName;
        var wideJpg = CreateJpeg(160, 80, SKColors.SteelBlue);
        var tallJpg = CreateJpeg(80, 160, SKColors.Coral);

        var pairJpg = Path.Combine(folder, "DSC0001.JPG");
        var pairRaw = Path.Combine(folder, "DSC0001.ARW");
        File.WriteAllBytes(pairJpg, wideJpg);
        File.WriteAllBytes(pairRaw, wideJpg);

        var burstPaths = new[]
        {
            Path.Combine(folder, "DSC0010.JPG"),
            Path.Combine(folder, "DSC0011.JPG"),
            Path.Combine(folder, "DSC0012.JPG"),
            Path.Combine(folder, "DSC0013.JPG")
        };
        foreach (var p in burstPaths) File.WriteAllBytes(p, tallJpg);

        var galleryDir = Path.Combine(root, "Galleries");
        var gallery = PhotoGallery.Create("合并测试") with { Folders = [folder] };
        await new PhotoGalleryCatalog(galleryDir).UpdateAsync(_ => [gallery]);

        // Pre-populate metadata index so burst detection works deterministically without relying on camera MakerNotes.
        var metadataCachePath = Path.Combine(root, "Cache", WMCacheMaintenanceService.GalleryThumbnailsFolder, "metadata-v1.json");
        Directory.CreateDirectory(Path.GetDirectoryName(metadataCachePath)!);
        var metadata = new GalleryMetadataIndex(metadataCachePath);
        const long t0 = 1_700_000_000_000;
        SeedMetadata(metadata, pairJpg, new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4", Width = 160, Height = 80, TakenAtUnixMs = t0 - 60_000, SchemaVersion = WMMetadataExtractorReader.CurrentSchemaVersion });
        SeedMetadata(metadata, pairRaw, new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4", Width = 160, Height = 80, TakenAtUnixMs = t0 - 60_000, SchemaVersion = WMMetadataExtractorReader.CurrentSchemaVersion });
        for (var i = 0; i < burstPaths.Length; i++)
        {
            SeedMetadata(metadata, burstPaths[i], new WMPhotoMetadata
            {
                Make = "Sony",
                Model = "ILCE-7M4",
                Width = 80,
                Height = 160,
                TakenAtUnixMs = t0 + i * 200,
                DriveMode = "Continuous",
                SequenceNumber = (i + 1).ToString(),
                SchemaVersion = WMMetadataExtractorReader.CurrentSchemaVersion
            });
        }
        await metadata.PersistAsync(CancellationToken.None);

        var window = new PhotoWorkspaceWindow(workingRoot: root) { Width = 1120, Height = 700 };
        window.Show();
        try
        {
            var tabs = Named<TabStrip>(window, "图库");
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var fileList = (FastFileList)strip.Scroller.Content!;
            var load = typeof(PhotoWorkspaceWindow).GetField("galleryLoad", BindingFlags.NonPublic | BindingFlags.Instance)!;

            await Until(() => tabs.Items.OfType<GalleryTab>().Any(t => t.Id == gallery.Id));
            tabs.SelectedItem = tabs.Items.OfType<GalleryTab>().Single(t => t.Id == gallery.Id);
            await Until(() => strip.VisibleRows.Count == 6 && load.GetValue(window) is null);

            // Default is unmerged!
            Assert.False(strip.MergePhotos);
            var mergeBtn = ById<Button>(window, "desktop-media-merge");
            Assert.True(mergeBtn.IsEffectivelyVisible);

            // Turn merge display ON
            Click(mergeBtn);
            await Until(() => strip.MergePhotos && strip.VisibleRows.Count == 2);

            var pairRow = Assert.Single(strip.VisibleRows, r => r.IsRawJpgPair);
            Assert.Equal(["ARW", "JPG"], pairRow.TypeBadges);

            var subRow = Assert.Single(strip.VisibleRows, r => r.IsSubAlbum);
            Assert.Equal(4, subRow.MergeGroup!.ShotCount);
            Assert.Equal(3, subRow.MergeGroup.CoverRows.Length);

            // Verify SubAlbum renders as a square (1:1) in BOTH waterfall (Compact=true) and compact grid (Compact=false)
            foreach (var compactWaterfall in new[] { true, false })
            {
                strip.SetAppearance(new PhotoGridAppearance(Size: 140, Compact: compactWaterfall, NameOutside: false));
                window.UpdateLayout();
                await Until(() => fileList.GetVisualDescendants().OfType<FastFileList.Tile>().Any(t => t.MediaId == subRow.Id && t.Bounds.Width > 0));
                var subTile = fileList.GetVisualDescendants().OfType<FastFileList.Tile>().Single(t => t.MediaId == subRow.Id);
                Assert.True(Math.Abs(subTile.Bounds.Width - subTile.Bounds.Height) <= 1.5,
                    $"SubAlbum tile must be square (1:1) when Compact={compactWaterfall}, got {subTile.Bounds.Width}x{subTile.Bounds.Height}");
            }
        }
        finally
        {
            window.Close();
            await Until(() => !window.IsVisible);
        }
    }

    [AvaloniaFact]
    public async Task LocalSubAlbumKeepSupportsLogicalAndPhysicalRemovalAndAutoReturnsWhenOneRemains()
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "local-sub")).FullName;
        var jpgBytes = CreateJpeg(120, 90, SKColors.DarkCyan);
        var burstPaths = Enumerable.Range(1, 3).Select(i => Path.Combine(folder, $"DSC010{i}.JPG")).ToArray();
        var fillerPaths = Enumerable.Range(1, 60).Select(i => Path.Combine(folder, $"SINGLE_{i:000}.JPG")).ToArray();
        foreach (var p in burstPaths.Concat(fillerPaths)) File.WriteAllBytes(p, jpgBytes);

        var galleryDir = Path.Combine(root, "Galleries");
        var gallery = PhotoGallery.Create("本地子相册") with { Folders = [folder] };
        await new PhotoGalleryCatalog(galleryDir).UpdateAsync(_ => [gallery]);

        var metadataCachePath = Path.Combine(root, "Cache", WMCacheMaintenanceService.GalleryThumbnailsFolder, "metadata-v1.json");
        Directory.CreateDirectory(Path.GetDirectoryName(metadataCachePath)!);
        var metadata = new GalleryMetadataIndex(metadataCachePath);
        const long t0 = 1_700_000_000_000;
        for (var i = 0; i < fillerPaths.Length; i++)
            SeedMetadata(metadata, fillerPaths[i], new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4", Width = 120, Height = 90, TakenAtUnixMs = t0 + i * 10_000, SchemaVersion = WMMetadataExtractorReader.CurrentSchemaVersion });
        for (var i = 0; i < burstPaths.Length; i++)
            SeedMetadata(metadata, burstPaths[i], new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4", Width = 120, Height = 90, TakenAtUnixMs = t0 + 900_000 + i * 150, DriveMode = "Continuous", SequenceNumber = (i + 1).ToString(), SchemaVersion = WMMetadataExtractorReader.CurrentSchemaVersion });
        await metadata.PersistAsync(CancellationToken.None);

        var trashed = new List<string>();
        var window = new PhotoWorkspaceWindow(workingRoot: root)
        {
            Width = 1080,
            Height = 620,
            MoveOriginalToTrash = p =>
            {
                trashed.Add(p);
                if (File.Exists(p)) File.Delete(p);
            }
        };
        window.Show();
        try
        {
            var tabs = Named<TabStrip>(window, "图库");
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var fileList = (FastFileList)strip.Scroller.Content!;
            var load = typeof(PhotoWorkspaceWindow).GetField("galleryLoad", BindingFlags.NonPublic | BindingFlags.Instance)!;

            await Until(() => tabs.Items.OfType<GalleryTab>().Any(t => t.Id == gallery.Id));
            tabs.SelectedItem = tabs.Items.OfType<GalleryTab>().Single(t => t.Id == gallery.Id);
            await Until(() => strip.VisibleRows.Count == 63 && load.GetValue(window) is null);

            Click(ById<Button>(window, "desktop-media-merge"));
            await Until(() => strip.VisibleRows.Count == 61);
            var subRow = Assert.Single(strip.VisibleRows, r => r.IsSubAlbum);

            // Scroll to the sub-album near the bottom, verify back-button restores exact scroll & focus
            strip.Scroller.Offset = new Vector(0, Math.Max(0, strip.Scroller.Extent.Height - strip.Scroller.Viewport.Height));
            window.UpdateLayout();
            FastFileList.Tile? subTile = null;
            await Until(() =>
            {
                window.UpdateLayout();
                subTile = fileList.GetVisualDescendants().OfType<FastFileList.Tile>().FirstOrDefault(t => t.MediaId == subRow.Id && t.Bounds.Height > 0);
                return subTile is not null;
            });
            var savedOffset = strip.Scroller.Offset.Y;
            var savedY = subTile!.TranslatePoint(default, fileList)!.Value.Y;

            // Single-click enters sub-album!
            Click(subTile);
            await Until(() => strip.SubAlbumActive && strip.VisibleRows.Count == 3);

            var backBtn = ById<Button>(window, "desktop-titlebar-nav-back");
            Assert.True(backBtn.IsEffectivelyVisible);
            Assert.Equal("返回上一级", AutomationProperties.GetName(backBtn));
            Assert.True(ById<Border>(window, "sub-album-bar").IsEffectivelyVisible);

            // Clicking back button right of traffic lights returns with exact scroll position & current highlight!
            Click(backBtn);
            await Until(() => !strip.SubAlbumActive && strip.VisibleRows.Count == 61);
            window.UpdateLayout();
            Assert.Equal(savedOffset, strip.Scroller.Offset.Y, 1.5);
            var restoredTile = Assert.Single(fileList.GetVisualDescendants().OfType<FastFileList.Tile>(), t => t.MediaId == subRow.Id);
            Assert.Equal(savedY, restoredTile.TranslatePoint(default, fileList)!.Value.Y, 1.5);
            Assert.Contains("current", restoredTile.Classes);

            // Re-enter sub-album, check 1 photo, keep with physical trash enabled -> auto-returns to parent!
            Click(restoredTile);
            await Until(() => strip.SubAlbumActive && strip.VisibleRows.Count == 3);
            window.UpdateLayout();

            var keepTile = fileList.GetVisualDescendants().OfType<FastFileList.Tile>().Single(t => t.MediaId == burstPaths[0]);
            keepTile.Check.IsChecked = true;
            var keepBtn = ById<Button>(window, "sub-album-keep");
            await Until(() => keepBtn.IsEnabled);

            Click(keepBtn);
            CheckBox? trashCheck = null;
            Button? acceptBtn = null;
            await Until(() =>
            {
                trashCheck = window.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == "sub-album-keep-trash-checkbox");
                acceptBtn = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => AutomationProperties.GetAutomationId(b) == "sub-album-keep-accept");
                return trashCheck is not null && acceptBtn is not null;
            });
            trashCheck!.IsChecked = true;
            Click(acceptBtn!);

            // Auto-returns to parent since only 1 photo remains!
            await Until(() => !strip.SubAlbumActive && strip.VisibleRows.Count == 61 && !strip.VisibleRows.Any(r => r.IsSubAlbum));
            Assert.Equal(2, trashed.Count);
            Assert.Contains(burstPaths[1], trashed);
            Assert.Contains(burstPaths[2], trashed);
            Assert.True(File.Exists(burstPaths[0]));
            Assert.False(File.Exists(burstPaths[1]));
            Assert.False(File.Exists(burstPaths[2]));
        }
        finally
        {
            window.Close();
            await Until(() => !window.IsVisible);
        }
    }

    [AvaloniaFact]
    public async Task ScrolledAndSizedSubAlbumLoadsAllCoverThumbnailsAfterSettling()
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "scroll-sub")).FullName;
        var jpgBytes = CreateJpeg(120, 90, SKColors.SteelBlue);
        var fillerPaths = Enumerable.Range(1, 60).Select(i => Path.Combine(folder, $"SINGLE_{i:000}.JPG")).ToArray();
        var burstPaths = Enumerable.Range(1, 3).Select(i => Path.Combine(folder, $"BURST_{i:000}.JPG")).ToArray();
        foreach (var p in fillerPaths.Concat(burstPaths)) File.WriteAllBytes(p, jpgBytes);

        var gallery = PhotoGallery.Create("连拍滚动") with { Folders = [folder] };
        await new PhotoGalleryCatalog(Path.Combine(root, "Galleries")).UpdateAsync(_ => [gallery]);

        var metadataCachePath = Path.Combine(root, "Cache", WMCacheMaintenanceService.GalleryThumbnailsFolder, "metadata-v1.json");
        Directory.CreateDirectory(Path.GetDirectoryName(metadataCachePath)!);
        var metadata = new GalleryMetadataIndex(metadataCachePath);
        const long t0 = 1_700_000_000_000;
        for (var i = 0; i < fillerPaths.Length; i++)
            SeedMetadata(metadata, fillerPaths[i], new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4", Width = 120, Height = 90, TakenAtUnixMs = t0 + i * 10_000, SchemaVersion = WMMetadataExtractorReader.CurrentSchemaVersion });
        for (var i = 0; i < burstPaths.Length; i++)
            SeedMetadata(metadata, burstPaths[i], new WMPhotoMetadata { Make = "Sony", Model = "ILCE-7M4", Width = 120, Height = 90, TakenAtUnixMs = t0 + 900_000 + i * 150, DriveMode = "Continuous", SequenceNumber = (i + 1).ToString(), SchemaVersion = WMMetadataExtractorReader.CurrentSchemaVersion });
        await metadata.PersistAsync(CancellationToken.None);

        var window = new PhotoWorkspaceWindow(workingRoot: root) { Width = 1080, Height = 620 };
        window.Show();
        try
        {
            var tabs = Named<TabStrip>(window, "图库");
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var fileList = (FastFileList)strip.Scroller.Content!;
            var load = typeof(PhotoWorkspaceWindow).GetField("galleryLoad", BindingFlags.NonPublic | BindingFlags.Instance)!;

            await Until(() => tabs.Items.OfType<GalleryTab>().Any(t => t.Id == gallery.Id));
            tabs.SelectedItem = tabs.Items.OfType<GalleryTab>().Single(t => t.Id == gallery.Id);
            await Until(() => strip.VisibleRows.Count == 63 && load.GetValue(window) is null);

            Click(ById<Button>(window, "desktop-media-merge"));
            await Until(() => strip.VisibleRows.Count == 61);
            var subRow = Assert.Single(strip.VisibleRows, r => r.IsSubAlbum);

            // Scroll the sub-album into view while viewportIdle is active (cold cover cache),
            // then wait for scroll settle and verify all 3 cover bitmaps decode and populate.
            strip.Scroller.Offset = new Vector(0, Math.Max(0, strip.Scroller.Extent.Height - strip.Scroller.Viewport.Height));
            window.UpdateLayout();
            FastFileList.Tile? subTile = null;
            await Until(() =>
            {
                window.UpdateLayout();
                subTile = fileList.GetVisualDescendants().OfType<FastFileList.Tile>().FirstOrDefault(t => t.MediaId == subRow.Id);
                return subTile is not null && subTile.CoverPixels[0] is not null && subTile.CoverPixels[1] is not null && subTile.CoverPixels[2] is not null;
            });

            // Also verify sizing gesture (zoom drag -> release) upgrades missing cover resolution after release.
            fileList.PreviewSize(220);
            fileList.SetThumbnailPixels(320);
            window.UpdateLayout();
            strip.Scroller.Offset = new Vector(0, Math.Max(0, strip.Scroller.Extent.Height - strip.Scroller.Viewport.Height));
            window.UpdateLayout();
            fileList.CommitSizePreview();
            window.UpdateLayout();
            strip.Scroller.Offset = new Vector(0, Math.Max(0, strip.Scroller.Extent.Height - strip.Scroller.Viewport.Height));
            window.UpdateLayout();
            await Until(() =>
            {
                window.UpdateLayout();
                var tile = fileList.GetVisualDescendants().OfType<FastFileList.Tile>().FirstOrDefault(t => t.MediaId == subRow.Id);
                return tile is not null && tile.CoverPixels[0] is not null && tile.CoverPixels[1] is not null && tile.CoverPixels[2] is not null;
            });
        }
        finally
        {
            window.Close();
            await Until(() => !window.IsVisible);
        }
    }

    [AvaloniaFact]
    public async Task ExternalStorageSubAlbumKeepExcludesReadOnlyWithoutTouchingDisk()
    {
        var extRoot = Directory.CreateDirectory(Path.Combine(root, "SDCARD")).FullName;
        var jpgBytes = CreateJpeg(120, 90, SKColors.DarkOrange);
        var burstPaths = Enumerable.Range(1, 3).Select(i => Path.Combine(extRoot, $"DSCF000{i}.JPG")).ToArray();
        foreach (var p in burstPaths) File.WriteAllBytes(p, jpgBytes);

        var volume = new ExternalStorageVolume("sd-test-01", "SONY_SD", extRoot);
        var extGallery = PhotoGallery.Create("SONY_SD") with { External = ExternalGallery.Create(volume, extRoot) };
        var galleryDir = Path.Combine(root, "Galleries");
        await new PhotoGalleryCatalog(galleryDir).UpdateAsync(_ => [extGallery]);

        var metadataCachePath = Path.Combine(root, "Cache", WMCacheMaintenanceService.GalleryThumbnailsFolder, "metadata-v1.json");
        Directory.CreateDirectory(Path.GetDirectoryName(metadataCachePath)!);
        var metadata = new GalleryMetadataIndex(metadataCachePath);
        const long t0 = 1_700_000_000_000;
        for (var i = 0; i < burstPaths.Length; i++)
            SeedMetadata(metadata, burstPaths[i], new WMPhotoMetadata
            {
                Make = "Fujifilm",
                Model = "X-T5",
                Width = 120,
                Height = 90,
                TakenAtUnixMs = t0 + i * 100,
                BracketMode = "FilmSimulation",
                FilmSimulation = $"Sim{i}",
                SchemaVersion = WMMetadataExtractorReader.CurrentSchemaVersion
            });
        await metadata.PersistAsync(CancellationToken.None);

        var trashed = new List<string>();
        var window = new PhotoWorkspaceWindow(
            workingRoot: root,
            externalStorage: new FakeExternalStorage([volume]))
        {
            Width = 1080,
            Height = 640,
            MoveOriginalToTrash = p => trashed.Add(p)
        };
        window.Show();
        try
        {
            var tabs = Named<TabStrip>(window, "图库");
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var fileList = (FastFileList)strip.Scroller.Content!;
            var load = typeof(PhotoWorkspaceWindow).GetField("galleryLoad", BindingFlags.NonPublic | BindingFlags.Instance)!;

            await Until(() => tabs.Items.OfType<GalleryTab>().Any(t => t.Id == extGallery.Id));
            tabs.SelectedItem = tabs.Items.OfType<GalleryTab>().Single(t => t.Id == extGallery.Id);
            await Until(() => strip.VisibleRows.Count == 3 && load.GetValue(window) is null);

            Click(ById<Button>(window, "desktop-media-merge"));
            await Until(() => strip.VisibleRows.Count == 1 && strip.VisibleRows[0].IsSubAlbum);

            var subTile = fileList.GetVisualDescendants().OfType<FastFileList.Tile>().Single();
            var saveExtBtn = Named<Button>(window, "保存到电脑…");
            Assert.True(saveExtBtn.IsVisible);

            Click(subTile);
            await Until(() => strip.SubAlbumActive && strip.VisibleRows.Count == 3);

            // Entering sub-album covers/replaces "保存到电脑…" with "保留照片"
            Assert.False(saveExtBtn.IsVisible);
            var keepBtn = ById<Button>(window, "sub-album-keep");
            Assert.True(keepBtn.IsVisible);

            var keepTile = fileList.GetVisualDescendants().OfType<FastFileList.Tile>().Single(t => t.MediaId == burstPaths[0]);
            keepTile.Check.IsChecked = true;
            await Until(() => keepBtn.IsEnabled);

            Click(keepBtn);
            Button? acceptBtn = null;
            await Until(() =>
            {
                acceptBtn = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => AutomationProperties.GetAutomationId(b) == "sub-album-keep-accept");
                return acceptBtn is not null;
            });
            // External storage MUST NOT offer physical trash checkbox!
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<CheckBox>(),
                c => AutomationProperties.GetAutomationId(c) == "sub-album-keep-trash-checkbox");

            Click(acceptBtn!);
            await Until(() => !strip.SubAlbumActive && strip.VisibleRows.Count == 1 && !strip.VisibleRows[0].IsSubAlbum);

            // Exiting sub-album restores "保存到电脑…" and hides "保留照片"
            Assert.True(saveExtBtn.IsVisible);
            Assert.False(keepBtn.IsVisible);

            // External disk files remain 100% untouched!
            Assert.Empty(trashed);
            Assert.All(burstPaths, p => Assert.True(File.Exists(p)));
            Assert.Equal(burstPaths[0], strip.VisibleRows[0].Id);
        }
        finally
        {
            window.Close();
            await Until(() => !window.IsVisible);
        }
    }

    private sealed class FakeExternalStorage(IReadOnlyList<ExternalStorageVolume> volumes) : IExternalStorageService
    {
        public IReadOnlyList<ExternalStorageVolume> GetVolumes() => volumes;
    }

    private static void SeedMetadata(GalleryMetadataIndex index, string path, WMPhotoMetadata photo)
    {
        var info = new FileInfo(path);
        var file = new GalleryFile(path, info.Length, info.LastWriteTimeUtc.Ticks, Path.GetDirectoryName(path), false, info.CreationTimeUtc.Ticks);
        var entriesField = typeof(GalleryMetadataIndex).GetField("entries", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var dirtyField = typeof(GalleryMetadataIndex).GetField("dirtyKeys", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var revisionField = typeof(GalleryMetadataIndex).GetField("revision", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var entryType = typeof(GalleryMetadataIndex).GetNestedType("Entry", BindingFlags.NonPublic)!;
        var entry = Activator.CreateInstance(entryType)!;
        entryType.GetField("Summary")!.SetValue(entry, GalleryPhotoMetadata.From(photo, new Dictionary<string, string>()));
        entryType.GetField("LastUse")!.SetValue(entry, 1L);
        var entries = entriesField.GetValue(index)!;
        entries.GetType().GetMethod("TryAdd")!.Invoke(entries, [file.Row.ThumbnailKey!, entry]);
        var dirty = dirtyField.GetValue(index)!;
        dirty.GetType().GetProperty("Item")!.SetValue(dirty, (byte)1, [file.Row.ThumbnailKey!]);
        revisionField.SetValue(index, 1L + (long)revisionField.GetValue(index)!);
    }

    private static T Named<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetName(c) == name);

    private static T ById<T>(Visual root, string id) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetAutomationId(c) == id);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task Until(Func<bool> condition, int timeoutMs = 6000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
                throw new TimeoutException("Condition was not satisfied in time.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(15);
            Dispatcher.UIThread.RunJobs();
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch { }
    }
}
