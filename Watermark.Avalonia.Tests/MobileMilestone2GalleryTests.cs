using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileMilestone2GalleryTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "litograph-mobile-gallery-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task CatalogMaintainsLocalReferencesAndSharedFolderGrants()
    {
        var catalog = new MobileGalleryCatalog(root);
        var storage = new Storage();
        Assert.Equal("我的图库", Assert.Single(await catalog.ReadAsync()).Name);
        var gallery = await catalog.CreateGalleryAsync("旅行");
        await catalog.RenameGalleryAsync(gallery.Id, "山野");
        var first = Folder("one");
        var second = Folder("two");
        await catalog.AddFolderAsync(gallery.Id, first);
        await catalog.AddFolderAsync(gallery.Id, second);
        await catalog.AddFolderAsync(gallery.Id, first);
        await catalog.AddFolderAsync("default", first);
        var path = await WriteAsync("original.jpg", [1, 2, 3]);
        var stable = new WMPhotoImportSource("original.jpg", _ => throw new InvalidOperationException("must use local reference"), localPath: path);
        var imported = await catalog.ImportPhotosAsync(gallery.Id, [stable, Source("copy.dng", [4, 5]), Source("notes.txt", [1])]);
        Assert.Equal(2, imported.Imported.Length);
        Assert.Equal(path, imported.Imported[0].SourceUriOrPath);
        var copy = imported.Imported[1].SourceUriOrPath;
        Assert.StartsWith(Path.Combine(root, "Imports") + Path.DirectorySeparatorChar, copy);
        var current = Assert.Single(imported.Galleries, item => item.Id == gallery.Id);
        Assert.Equal("山野", current.Name);
        Assert.Equal(2, current.Folders.Length);
        var folderEntry = Entry("scanned", "original.jpg", path);
        var removed = await catalog.RemoveEntriesFromGalleryAsync(gallery.Id, [folderEntry, imported.Imported[1]]);
        current = Assert.Single(removed, item => item.Id == gallery.Id);
        Assert.Contains(folderEntry.EntryId, current.ExcludedEntryIds);
        Assert.Empty(current.ImportedFiles);
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(path));
        Assert.False(File.Exists(copy));
        current = Assert.Single((await catalog.ImportPhotosAsync(gallery.Id, [stable])).Galleries, item => item.Id == gallery.Id);
        Assert.DoesNotContain(imported.Imported[0].EntryId, current.ExcludedEntryIds);
        await catalog.RemoveFolderAsync(gallery.Id, first.RootUriOrPath, storage);
        Assert.Empty(storage.Released);
        var remaining = await catalog.DeleteGalleryAsync(gallery.Id, storage);
        Assert.Equal("default", Assert.Single(remaining).Id);
        Assert.Equal(second.RootUriOrPath, Assert.Single(storage.Released));
        remaining = await catalog.DeleteGalleryAsync("default", storage);
        Assert.Equal("我的图库", Assert.Single(remaining).Name);
        Assert.Contains(first.RootUriOrPath, storage.Released);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task ImportRollbackRemovesCopiesAndExternalInventoryKeepsOfflineIdentity()
    {
        var catalog = new MobileGalleryCatalog(root);
        var failed = new WMPhotoImportSource("broken.jpg", _ => throw new IOException("failed input"));
        await Assert.ThrowsAsync<IOException>(() => catalog.ImportPhotosAsync("default", [Source("ok.jpg", [1]), failed]));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(root, "Imports")));
        Assert.Empty(Assert.Single(await catalog.ReadAsync()).ImportedFiles);

        var volume = External();
        var gallery = await catalog.UpsertExternalGalleryAsync(volume);
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.AddFolderAsync(gallery.Id, Folder("other")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.ImportPhotosAsync(gallery.Id, [Source("image.jpg", [1])]));
        var entry = ExternalEntry("DCIM/A.CR3", "saf://online", 812);
        await catalog.UpdateExternalInventoryAsync(gallery.Id, [entry]);
        await catalog.UpsertExternalGalleryAsync(volume with { IsOnline = false, RootUriOrPath = "saf://moved" });
        var reopened = Assert.Single(await new MobileGalleryCatalog(root).ReadAsync(), item => item.Id == gallery.Id);
        var offline = Assert.Single(MobileGalleryCatalog.GetExternalOfflineEntries(reopened));
        Assert.Equal(entry.RelativePath, offline.RelativePath);
        Assert.Equal(entry.FileSize, offline.FileSize);
        Assert.True(offline.IsExternal);
        Assert.Empty(offline.SourceUriOrPath);
        Assert.Equal(MobilePhotoBrowserStateStore.GetNoteKey(entry), offline.EntryId);
    }

    [Fact]
    public async Task BrowserStatePersistsNotesViewPreferencesAndExternalChecksAcrossMounts()
    {
        var store = new MobilePhotoBrowserStateStore(root);
        var entry = ExternalEntry("DCIM/A.CR3", "saf://mount-one", 812);
        await store.ToggleFavoriteAsync(entry);
        await store.SetRatingAsync(entry, 4);
        await store.ToggleTagAsync(entry, "旅途");
        await store.SaveColorRecipeAsync(entry, """{"exposure":0.7}""");
        await store.SetExternalCheckedAsync(entry, true);
        await store.SetViewOptionsAsync(0, new(PhotoSort.Taken, true, PhotoGroup.Camera));
        var reopened = new MobilePhotoBrowserStateStore(root);
        var moved = entry with { EntryId = "provider-remounted", SourceUriOrPath = "saf://mount-two" };
        var state = await reopened.ReadAsync();
        var note = MobilePhotoBrowserStateStore.GetNote(state, moved);
        Assert.True(note.Favorite);
        Assert.Equal(4, note.Rating);
        Assert.Equal("旅途", Assert.Single(await reopened.GetAllTags()));
        Assert.Equal("""{"exposure":0.7}""", await reopened.GetColorRecipe(moved));
        Assert.Equal("DCIM/A.CR3", Assert.Single(state.ExternalCheckedByVolume["card"]));
        Assert.Equal(0, state.GridColumns);
        Assert.Equal(nameof(PhotoSort.Taken), state.SortField);
        Assert.True(state.SortDescending);
        Assert.Equal(nameof(PhotoGroup.Camera), state.GroupField);
        await reopened.SetExternalCheckedAsync(moved, false);
        Assert.Empty((await store.ReadAsync()).ExternalCheckedByVolume["card"]);
    }

    [Fact]
    public async Task ExternalCopyPreservesCardAndUsesSmartDedupAndRename()
    {
        var cardPath = await WriteAsync("card/A.DNG", [1, 2, 3, 4]);
        var entry = ExternalEntry("DCIM/100/A.DNG", cardPath, 4);
        var catalog = new MobileGalleryCatalog(root);
        var copier = new MobileExternalCopyService(root, catalog, new Storage());
        var state = await new MobilePhotoBrowserStateStore(root).ReadAsync();
        var options = new MobileExternalCopyOptions(MobileExternalCopyScope.Selected, MobileExternalCopyLayout.PreserveFolders,
            MobileExternalCopyConflict.Smart, null, "拷回");
        var first = await copier.CopyAsync([entry], [entry], state, options);
        Assert.Equal(1, first.Copied);
        var destination = Assert.Single(first.Gallery!.ImportedFiles);
        Assert.Equal(Path.Combine(root, "ImportedFromExternal", "拷回", "DCIM", "100", "A.DNG"), destination);
        options = options with { TargetGalleryId = first.Gallery.Id };
        var duplicate = await copier.CopyAsync([entry], [entry], state, options);
        Assert.Equal(1, duplicate.Skipped);
        Assert.Single(duplicate.Gallery!.ImportedFiles);
        var renamed = await copier.CopyAsync([entry], [entry], state, options with { Conflict = MobileExternalCopyConflict.Rename });
        Assert.Equal(1, renamed.Copied);
        Assert.Contains(renamed.Gallery!.ImportedFiles, path => path.EndsWith("A (2).DNG", StringComparison.Ordinal));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(cardPath));
        Assert.Empty(Directory.EnumerateFiles(root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task CancelledExternalCopyRollsBackNewFilesAndPreservesExistingTargetAndCard()
    {
        var path = await WriteAsync("card/one.jpg", [4, 5, 6]);
        var entry = ExternalEntry("one.jpg", path, 3);
        var other = ExternalEntry("two.jpg", path, 3);
        using var cancel = new CancellationTokenSource();
        var storage = new Storage { BeforeCopy = photo => { if (photo == other) cancel.Cancel(); } };
        var catalog = new MobileGalleryCatalog(root);
        var copier = new MobileExternalCopyService(root, catalog, storage);
        var state = await new MobilePhotoBrowserStateStore(root).ReadAsync();
        var previous = await WriteAsync("ImportedFromExternal/测试/keep.jpg", [8]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => copier.CopyAsync([entry, other], [entry, other], state,
            new(MobileExternalCopyScope.All, MobileExternalCopyLayout.Flat, MobileExternalCopyConflict.Smart, null, "测试"), ct: cancel.Token));
        Assert.Equal(previous, Assert.Single(Directory.EnumerateFiles(Path.GetDirectoryName(previous)!)));
        Assert.Empty(Assert.Single(await catalog.ReadAsync()).ImportedFiles);
        Assert.Equal(new byte[] { 4, 5, 6 }, await File.ReadAllBytesAsync(path));
    }

    [AvaloniaFact]
    public async Task EmbeddedRafThumbnailUsesTheSharedIndexAndSurvivesOfflineOnDisk()
    {
        var bytes = Jpeg(720, 480);
        var raw = new byte[128 + bytes.Length];
        "FUJIFILMCCD-RAW "u8.CopyTo(raw);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(84), 128);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(88), (uint)bytes.Length);
        bytes.CopyTo(raw, 128);
        var storage = new Storage { Open = _ => new MemoryStream(raw) };
        var entry = ExternalEntry("DCIM/one.raf", "saf://raf", raw.Length);
        using (var imaging = new MobileThumbnailAndMetadataService(storage, root))
        {
            using var thumb = await imaging.GetThumbnailAsync(entry, 320);
            Assert.NotNull(thumb);
            Assert.Equal(320, thumb.Bitmap.PixelSize.Width);
            Assert.Equal(0, storage.Materializations);
        }
        var cached = Assert.Single(Directory.GetFiles(Path.Combine(root, "mobile-thumbnails"), "*.jpg"));
        var signature = await File.ReadAllBytesAsync(cached);
        Assert.Equal(new byte[] { 0xff, 0xd8 }, signature[..2]);
        using var reopened = new MobileThumbnailAndMetadataService(storage, root);
        using var offline = await reopened.GetThumbnailAsync(entry with { SourceUriOrPath = "" }, 320);
        Assert.NotNull(offline);
        Assert.Equal(1, storage.Opens);
    }

    [AvaloniaFact]
    public async Task ShellRealizesGalleryTabsAndRawBadgesAndRoutesBackThroughOverlays()
    {
        var catalog = new MobileGalleryCatalog(root);
        await catalog.CreateGalleryAsync("旅途");
        var storage = new Storage
        {
            Entries = [Entry("raw", "A.CR3", ""), Entry("jpeg", "Z.jpg", ""), Entry("tiff", "C.tiff", "")],
            Open = _ => new MemoryStream(Jpeg(64, 40))
        };
        await catalog.AddFolderAsync("default", Folder("camera"));
        var (window, shell, _) = OpenShell(catalog, storage);
        try
        {
            await shell.PendingLoad;
            Pump(window);
            Assert.True(FindButton(shell, "我的图库").IsVisible);
            Assert.True(FindButton(shell, "旅途").IsVisible);
            Assert.True(FindButton(shell, "我的收藏").IsVisible);
            var fastList = Assert.Single(shell.GetVisualDescendants().OfType<FastFileList>());
            Assert.Empty(fastList.GetVisualDescendants().OfType<FastFileList.Tile>());
            Assert.Equal(3, fastList.MobileSlotCount);
            var badges = shell.VisibleEntries.Select(entry => fastList.GetMobileTileBadges!(entry.EntryId).FormatBadge).ToArray();
            Assert.Contains("CR3", badges);
            Assert.Contains("TIFF", badges);
            var opened = 0;
            shell.ActionDrawerOpenRequested += () => opened++;
            Click(shell, "切换图库");
            Assert.True(shell.IsLeftDrawerOpen);
            Pump(window);
            var switcher = Assert.Single(shell.GetVisualDescendants().OfType<MobileGallerySwitcherDrawer>());
            var travelRow = FindButton(switcher, "旅途");
            Assert.True(shell.TryHandleBack());
            Assert.False(shell.IsLeftDrawerOpen);
            Click(shell, "切换图库");
            Pump(window);
            Assert.Same(travelRow, FindButton(switcher, "旅途"));
            Assert.True(shell.TryHandleBack());
            // Long-press triggers selection mode (checkboxes are hidden by default in browse mode).
            fastList.TriggerMobileLongPress("raw");
            await WaitAsync(() => shell.SelectedCount == 1);
            Assert.Equal(1, opened);
            Pump(window);
            Assert.False(shell.IsRightDrawerOpen);
            Assert.True(FindButton(shell, "功能抽屉拉手，已选 1 张").IsVisible);
            Click(shell, "功能抽屉拉手，已选 1 张");
            Pump(window);
            Assert.Contains("已选 1 张照片", Labels(shell));
            Assert.True(shell.IsRightDrawerOpen);
            var actionDrawer = Assert.Single(shell.GetVisualDescendants().OfType<MobileActionDrawer>());
            var export = FindButton(actionDrawer, "直接导出");
            Assert.True(shell.TryHandleBack());
            Assert.False(shell.IsRightDrawerOpen);
            await shell.ToggleSelectionAsync(shell.VisibleEntries.Single(entry => entry.DisplayName == "Z.jpg"));
            shell.OpenActionDrawer();
            Pump(window);
            Assert.Same(export, FindButton(actionDrawer, "直接导出"));
            Assert.True(FindButton(actionDrawer, "双图拉幕对比").IsEffectivelyVisible);
            Assert.True(shell.TryHandleBack());
            Assert.True(shell.TryHandleBack());
            Assert.Equal(0, shell.SelectedCount);
            Assert.False(shell.TryHandleBack());

            Click(shell, "筛选与排序");
            Pump(window);
            Assert.Empty(shell.Dialogs.GetVisualDescendants().OfType<NativeSelect>());
            Assert.True(FindButton(shell.Dialogs, "排序：修改日期").IsVisible);
            Assert.True(FindButton(shell.Dialogs, "分组：年").IsVisible);
            Assert.Equal(1, shell.Dialogs.Count);
            Assert.True(shell.TryHandleBack());
            Assert.Equal(0, shell.Dialogs.Count);
            await shell.ApplyFilterAsync(new(Format: MobileGalleryFileFilter.Raw), new(PhotoSort.Name, true));
            Assert.Equal("A.CR3", Assert.Single(shell.VisibleEntries).DisplayName);
            await shell.ApplyFilterAsync(new(), new(PhotoSort.Name, true));
            Assert.Equal(new[] { "Z.jpg", "C.tiff", "A.CR3" }, shell.VisibleEntries.Select(entry => entry.DisplayName));
            // Pinch / multi-size thumbnail columns + strictly 2 views (Thumbnail Grid <-> File List).
            fastList.SetMobileColumnsAnimated(5);
            await WaitAsync(() => !fastList.IsListView && fastList.EffectiveGridColumns == 5);
            fastList.SetMobileColumnsAnimated(2);
            await WaitAsync(() => !fastList.IsListView && fastList.EffectiveGridColumns == 2);
            Click(shell, "视图切换");
            await WaitAsync(() => fastList.IsListView);
            // Compact list row height with zero extraneous horizontal margins.
            var rowBounds = fastList.MobileItemViewportBounds(shell.VisibleEntries[0].EntryId);
            Assert.Equal(0, rowBounds.X, 1);
            Assert.Equal(FastFileList.MobileListRowHeight, rowBounds.Height, 1);
            Assert.InRange(FastFileList.MobileListRowHeight, 48, 58);
            Click(shell, "视图切换");
            await WaitAsync(() => !fastList.IsListView && fastList.EffectiveGridColumns == 2);
            Pump(window);
        }
        finally { await CloseAsync(window, shell); }
    }

    [AvaloniaFact]
    public async Task RepeaterDoesNotRealizeTheFullLibraryAndRestoresExternalSelectionOffline()
    {
        var catalog = new MobileGalleryCatalog(root);
        var card = External();
        var gallery = await catalog.UpsertExternalGalleryAsync(card);
        var entries = Enumerable.Range(0, 1024).Select(index => ExternalEntry($"DCIM/{index:D4}.RAF", "saf://image", 100)).ToArray();
        await catalog.UpdateExternalInventoryAsync(gallery.Id, entries);
        var state = new MobilePhotoBrowserStateStore(root);
        await state.SetActiveGalleryAsync(gallery.Id);
        await state.SetExternalCheckedAsync(entries[10], true);
        await state.SetExternalCheckedAsync(entries[3], true);
        var (window, shell, _) = OpenShell(catalog, new Storage());
        try
        {
            await shell.PendingLoad;
            Pump(window);
            Assert.Equal(1024, shell.VisibleEntries.Count);
            var fastList = Assert.Single(shell.GetVisualDescendants().OfType<FastFileList>());
            // Holistic single-canvas mobile rendering creates zero per-tile Button/CheckBox/Image child nodes.
            Assert.Empty(fastList.GetVisualDescendants().OfType<Button>());
            Assert.Empty(fastList.GetVisualDescendants().OfType<Image>());
            Assert.InRange(fastList.MobileSlotCount, 1, 120);
            Assert.Equal(1, shell.SelectionIndex(shell.VisibleEntries[10]));
            Assert.Equal(2, shell.SelectionIndex(shell.VisibleEntries[3]));
            Assert.Contains(Labels(shell), text => text.Contains("1024 张（离线）", StringComparison.Ordinal));
        }
        finally { await CloseAsync(window, shell); }
    }

    [AvaloniaFact]
    public async Task ViewerNavigatesUpdatesNotesAndRendersExifAndCompareDragsInBothDirections()
    {
        var catalog = new MobileGalleryCatalog(root);
        var storage = new Storage
        {
            Entries = [Entry("a", "A.jpg", "test://a"), Entry("b", "B.jpg", "test://b")],
            Open = _ => new MemoryStream(Jpeg(480, 320))
        };
        await catalog.AddFolderAsync("default", Folder("device"));
        var (window, shell, imaging) = OpenShell(catalog, storage);
        try
        {
            await shell.PendingLoad;
            Pump(window);
            var fastList = Assert.Single(shell.GetVisualDescendants().OfType<FastFileList>());
            fastList.TriggerMobileTap("a");
            Pump(window);
            var viewer = Assert.IsType<MobilePhotoViewerPage>(shell.CurrentPage);
            Assert.Equal("A.jpg", viewer.CurrentEntry.DisplayName);
            Assert.True(viewer.Move(1));
            Assert.False(viewer.Move(1));
            await viewer.PendingImage;
            Pump(window);
            Assert.Contains(Labels(viewer), label => label.Contains("2 / 2", StringComparison.Ordinal));
            Click(viewer, "收藏");
            await WaitAsync(() => shell.GetNote(viewer.CurrentEntry).Favorite);
            var open = viewer.OpenInfoAsync();
            Pump(window);
            var details = Assert.Single(shell.Dialogs.GetVisualDescendants().OfType<MobileExifDetailsSheet>());
            await details.PendingLoad;
            Pump(window);
            Assert.Contains("拍摄设备", Labels(details));
            Assert.Contains("480 × 320", Labels(details));
            Assert.NotNull(await imaging.ComputeHistogramAsync(viewer.CurrentEntry));
            Assert.True(shell.TryHandleBack());
            await open;
            Assert.Equal(0, shell.Dialogs.Count);
            Assert.True(await shell.PopPageAsync());
            await shell.ToggleSelectionAsync(shell.VisibleEntries[0]);
            await shell.ToggleSelectionAsync(shell.VisibleEntries[1]);
            shell.OpenActionDrawer();
            Pump(window);
            Click(shell, "双图拉幕对比");
            var compare = Assert.IsType<MobileComparePage>(shell.CurrentPage);
            await compare.PendingImages;
            Pump(window);
            Assert.Equal(0.5, compare.SplitRatio);
            var handle = FindButton(compare, "拖动对比分割线");
            var origin = handle.TranslatePoint(new(handle.Bounds.Width / 2, handle.Bounds.Height / 2), window)!.Value;
            window.MouseDown(origin, MouseButton.Left);
            window.MouseMove(new global::Avalonia.Point(0, origin.Y));
            window.MouseUp(new global::Avalonia.Point(0, origin.Y), MouseButton.Left);
            Assert.Equal(0.05, compare.SplitRatio);
            Click(compare, "切换拉幕方向");
            Assert.True(compare.IsVertical);
            compare.DragTo(new(20, 2000));
            Assert.Equal(0.95, compare.SplitRatio);
            Assert.Equal("A.jpg", compare.LeftEntry.DisplayName);
            Assert.Equal("B.jpg", compare.RightEntry.DisplayName);
            Click(compare, "保留 A");
            await WaitAsync(() => shell.SelectionIndex(compare.LeftEntry) == 1 && shell.SelectionIndex(compare.RightEntry) == 0);
            Click(compare, "将 A 设为 5 星");
            await WaitAsync(() => shell.GetNote(compare.LeftEntry).Rating == 5);
            Click(compare, "保留 B");
            await WaitAsync(() => shell.SelectionIndex(compare.RightEntry) == 1 && shell.SelectionIndex(compare.LeftEntry) == 0);
            Assert.Equal(0, shell.GetNote(compare.RightEntry).Rating);
        }
        finally { await CloseAsync(window, shell); }
    }

    [AvaloniaFact]
    public async Task TouchSweepAddsInterveningPhotosInOrderWithoutReopeningDrawer()
    {
        var catalog = new MobileGalleryCatalog(root);
        var storage = new Storage
        {
            Entries = Enumerable.Range(0, 6).Select(i => Entry($"photo-{i}", $"{i}.jpg", $"test://{i}")).ToArray(),
            Open = _ => new MemoryStream(Jpeg(80, 60))
        };
        await catalog.AddFolderAsync("default", Folder("device"));
        var (window, shell, _) = OpenShell(catalog, storage);
        try
        {
            await shell.PendingLoad;
            await shell.ApplyFilterAsync(new(), new(PhotoSort.Name, false));
            Pump(window);
            var fastList = Assert.Single(shell.GetVisualDescendants().OfType<FastFileList>());
            fastList.TriggerMobileLongPress("photo-0");
            await WaitAsync(() => shell.SelectedCount == 1);
            Pump(window);
            Assert.False(shell.IsRightDrawerOpen);

            fastList.TriggerMobileSweep(["photo-3", "photo-4", "photo-5"]);
            await WaitAsync(() => shell.SelectedCount == 4);
            Assert.Equal(new[] { 1, 0, 0, 2, 3, 4 }, shell.VisibleEntries.Select(shell.SelectionIndex));
            Assert.False(shell.IsRightDrawerOpen);
        }
        finally { await CloseAsync(window, shell); }
    }

    [AvaloniaFact]
    public async Task SelectingDetectedCardOpensThatCardAndReconnectionOffersSelection()
    {
        var catalog = new MobileGalleryCatalog(root);
        var volume = External();
        var alternate = volume with { Id = "usb", DisplayName = "USB", RootUriOrPath = "test://usb" };
        var storage = new Storage
        {
            Volumes = [alternate with { IsAuthorized = false }, volume with { IsAuthorized = false }],
            PickExternal = selected => selected with { IsAuthorized = true }
        };
        var (window, shell, _) = OpenShell(catalog, storage);
        try
        {
            await shell.PendingLoad;
            Pump(window);
            Click(shell, "切换图库");
            Pump(window);
            Click(shell, volume.DisplayName);
            await WaitAsync(() => !shell.IsLeftDrawerOpen);
            Assert.Equal(volume.Id, storage.RequestedVolume?.Id);
            var gallery = Assert.Single(await catalog.ReadAsync(), record => record.ExternalVolume is not null);
            Assert.Equal(volume.Id, gallery.ExternalVolume?.Id);
            await shell.SwitchGalleryAsync("default");
            storage.ChangeVolumes(volume with { IsOnline = false });
            Pump(window);
            await shell.PendingLoad;
            storage.ChangeVolumes(volume);
            Pump(window);
            await shell.PendingLoad;
            Pump(window);
            Click(shell, "立即选片");
            await WaitAsync(() => Labels(shell).Any(label => label?.StartsWith("外置存储只读", StringComparison.Ordinal) == true));
            Assert.Equal(gallery.Id, (await new MobilePhotoBrowserStateStore(root).ReadAsync()).ActiveGalleryId);
        }
        finally { await CloseAsync(window, shell); }
    }

    [AvaloniaFact]
    public async Task SingleFingerScrollDoesNotTriggerPinchZoomAndTwoFingerPinchWorks()
    {
        var catalog = new MobileGalleryCatalog(root);
        var entries = Enumerable.Range(1, 18).Select(i => Entry($"p{i}", $"IMG_{i:00}.jpg", "")).ToArray();
        var storage = new Storage { Entries = entries, Open = _ => new MemoryStream(Jpeg(64, 48)) };
        await catalog.AddFolderAsync("default", Folder("camera"));
        var (window, shell, _) = OpenShell(catalog, storage);
        try
        {
            await shell.PendingLoad;
            Pump(window);
            var fastList = Assert.Single(shell.GetVisualDescendants().OfType<FastFileList>());
            var scroll = Assert.Single(fastList.GetVisualAncestors().OfType<ScrollViewer>());
            var initialCols = fastList.MobileColumns;
            Assert.Equal(3, initialCols);

            // Simulate single-finger scroll: press on FastFileList, ScrollViewer captures pointer and releases it
            // so FastFileList itself never receives PointerReleased directly.
            Point Root(Point local) => fastList.TranslatePoint(local, window)!.Value;
            var scrollPointer = new Pointer(101, PointerType.Touch, isPrimary: true);
            var leftDown = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            var leftHeld = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other);
            var leftUp = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased);

            fastList.RaiseEvent(new PointerPressedEventArgs(fastList, scrollPointer, window, Root(new Point(120, 300)), 1, leftDown, KeyModifiers.None));
            scrollPointer.Capture(scroll);
            scroll.RaiseEvent(new PointerReleasedEventArgs(scroll, scrollPointer, window, Root(new Point(120, 120)), 2, leftUp, KeyModifiers.None, MouseButton.Left));
            scrollPointer.Capture(null);

            // A subsequent single-finger drag with a fresh touch pointer must NOT trigger pinch zoom.
            var singlePointer = new Pointer(102, PointerType.Touch, isPrimary: true);
            fastList.RaiseEvent(new PointerPressedEventArgs(fastList, singlePointer, window, Root(new Point(160, 260)), 3, leftDown, KeyModifiers.None));
            fastList.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, fastList, singlePointer, window, Root(new Point(280, 420)), 4, leftHeld, KeyModifiers.None));
            fastList.RaiseEvent(new PointerReleasedEventArgs(fastList, singlePointer, window, Root(new Point(280, 420)), 5, leftUp, KeyModifiers.None, MouseButton.Left));
            Assert.Equal(initialCols, fastList.MobileColumns);
            Assert.Equal(1.0, fastList.CurrentPinchScale, 2);

            // A subsequent single-finger tap must still select/open the item.
            string? tapped = null;
            fastList.Selected += id => tapped = id;
            var tapPointer = new Pointer(103, PointerType.Touch, isPrimary: true);
            var tapPoint = Root(fastList.MobileItemViewportBounds("p1").Center);
            fastList.RaiseEvent(new PointerPressedEventArgs(fastList, tapPointer, window, tapPoint, 6, leftDown, KeyModifiers.None));
            fastList.RaiseEvent(new PointerReleasedEventArgs(fastList, tapPointer, window, tapPoint, 7, leftUp, KeyModifiers.None, MouseButton.Left));
            Assert.NotNull(tapped);

            // Genuine two-finger pinch-in must zoom from 3 columns to 4 columns.
            // Also verify capturing the primary pointer before the second finger arrives (long-press / scroll capture transfer)
            // never throws IndexOutOfRangeException or loses the first pointer.
            var p1 = new Pointer(201, PointerType.Touch, isPrimary: true);
            var p2 = new Pointer(202, PointerType.Touch, isPrimary: false);
            fastList.RaiseEvent(new PointerPressedEventArgs(fastList, p1, window, Root(new Point(60, 200)), 8, leftDown, KeyModifiers.None));
            p1.Capture(fastList);
            fastList.RaiseEvent(new PointerPressedEventArgs(fastList, p2, window, Root(new Point(320, 200)), 9, leftDown, KeyModifiers.None));
            fastList.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, fastList, p1, window, Root(new Point(140, 200)), 10, leftHeld, KeyModifiers.None));
            fastList.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, fastList, p2, window, Root(new Point(240, 200)), 11, leftHeld, KeyModifiers.None));
            fastList.RaiseEvent(new PointerReleasedEventArgs(fastList, p2, window, Root(new Point(240, 200)), 12, leftUp, KeyModifiers.None, MouseButton.Left));
            fastList.RaiseEvent(new PointerReleasedEventArgs(fastList, p1, window, Root(new Point(140, 200)), 13, leftUp, KeyModifiers.None, MouseButton.Left));
            Assert.True(fastList.MobileColumns > initialCols);
        }
        finally { await CloseAsync(window, shell); }
    }

    [AvaloniaFact]
    public void PageStageMultiLevelPopResetsCompositorAnchorPoint()
    {
        var previousAnimate = MobileMotion.PageTransitionsEnabled;
        MobileMotion.PageTransitionsEnabled = true;
        var stage = new MobilePageStage();
        var home = new Border { Background = Brushes.White };
        var page1 = new Border { Background = Brushes.LightGray };
        var page2 = new Border { Background = Brushes.LightBlue };
        var window = new Window { Width = 393, Height = 780, Content = stage };
        window.Show();
        try
        {
            stage.Show(home, direction: 0, default);
            Pump(window);
            stage.Show(page1, direction: 1, default, retainUnderlay: true);
            Pump(window);
            stage.Show(page2, direction: 1, default);
            Pump(window);
            stage.Show(page1, direction: -1, default);
            Pump(window);
            stage.Show(home, direction: -1, default);
            Pump(window);

            Assert.Same(home, stage.ActiveChild);
            Assert.True(home.IsVisible);
            var activeSlot = Assert.IsType<Border>(home.Parent);
            Assert.True(activeSlot.IsVisible);
            if (ElementComposition.GetElementVisual(activeSlot) is { } visual)
                Assert.Equal(default, visual.AnchorPoint);
        }
        finally
        {
            MobileMotion.PageTransitionsEnabled = previousAnimate;
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task OrderingSheetUsesFlatButtonsSimplifiedOptionsAndPersistsIgnoreFileFormat()
    {
        var catalog = new MobileGalleryCatalog(root);
        var storage = new Storage
        {
            Entries =
            [
                Entry("b-jpg", "B.jpg", ""),
                Entry("a-cr3", "A.CR3", ""),
                Entry("a-jpg", "A.jpg", ""),
                Entry("c-png", "C.png", "")
            ],
            Open = _ => new MemoryStream(Jpeg(64, 48))
        };
        await catalog.AddFolderAsync("default", Folder("camera"));
        var (window, shell, _) = OpenShell(catalog, storage);
        try
        {
            await shell.PendingLoad;
            Pump(window);
            Assert.Equal(PhotoSort.Modified, shell.CurrentOrdering.Sort);
            Assert.True(shell.CurrentOrdering.Descending);
            Assert.Equal(0, storage.Opens);

            Click(shell, "分组与排序");
            Pump(window);
            Assert.Empty(shell.Dialogs.GetVisualDescendants().OfType<NativeSelect>());
            var buttonNames = shell.Dialogs.GetVisualDescendants().OfType<Button>()
                .Select(b => AutomationProperties.GetName(b) ?? "").ToHashSet(StringComparer.Ordinal);
            Assert.Contains("排序：修改日期", buttonNames);
            Assert.DoesNotContain("排序：拍摄日期", buttonNames);
            Assert.DoesNotContain("排序：创建日期", buttonNames);
            Assert.DoesNotContain("排序：时长", buttonNames);
            Assert.Contains("分组：年", buttonNames);
            Assert.Contains("分组：文件夹", buttonNames);
            Assert.DoesNotContain("分组：日", buttonNames);
            Assert.DoesNotContain("分组：月", buttonNames);
            Assert.DoesNotContain("分组：选片", buttonNames);

            var ignoreToggle = Assert.Single(shell.Dialogs.GetVisualDescendants().OfType<global::Avalonia.Controls.ToggleSwitch>(),
                control => AutomationProperties.GetName(control) == "忽略文件格式");

            Click(shell.Dialogs, "排序：名称");
            Click(shell.Dialogs, "升序");
            Click(shell.Dialogs, "分组：文件类型");
            ignoreToggle.IsChecked = true;
            Click(shell.Dialogs, "应用");
            await WaitAsync(() => shell.Dialogs.Count == 0 && shell.CurrentOrdering.Group == PhotoGroup.Type);
            Pump(window);

            Assert.Equal(PhotoSort.Name, shell.CurrentOrdering.Sort);
            Assert.False(shell.CurrentOrdering.Descending);
            Assert.Equal(PhotoGroup.Type, shell.CurrentOrdering.Group);
            Assert.True(shell.CurrentOrdering.IgnoreFileFormat);
            var fastList = Assert.Single(shell.GetVisualDescendants().OfType<FastFileList>());
            Assert.Equal(shell.CurrentOrdering, fastList.Options);
            // With IgnoreFileFormat=true, A.CR3 and A.jpg stay adjacent in the same name bucket.
            Assert.Equal(new[] { "A.CR3", "A.jpg", "B.jpg", "C.png" }, shell.VisibleEntries.Select(e => e.DisplayName));

            var reopened = await new MobilePhotoBrowserStateStore(root).ReadAsync();
            Assert.Equal(nameof(PhotoSort.Name), reopened.SortField);
            Assert.False(reopened.SortDescending);
            Assert.Equal(nameof(PhotoGroup.Type), reopened.GroupField);
            Assert.True(reopened.IgnoreFileFormat);
        }
        finally { await CloseAsync(window, shell); }
    }

    [AvaloniaFact]
    public async Task SystemAlbumPhotosPageLoadsPreSortedPersistsOrderingAndCachesWithoutExifResorting()
    {
        var catalog = new MobileGalleryCatalog(root);
        var storage = new Storage { Open = _ => new MemoryStream(Jpeg(64, 48)) };
        var year2024 = new DateTimeOffset(2024, 6, 10, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var year2026 = new DateTimeOffset(2026, 6, 12, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        // Provide photos intentionally unsorted (2024 first, 2026 second) to prove first-frame pre-sorting.
        var albumPhotos = Enumerable.Range(0, 24).Select(i =>
        {
            var ext = i % 2 == 0 ? ".jpg" : ".dng";
            var name = $"IMG_{i + 1}{ext}";
            return new MobilePhotoEntry(
                $"mediastore:{i}", name, "Camera/" + name, "content://media/" + i, 1000 + i * 100,
                i < 12 ? year2024 + i * 1000 : year2026 + i * 1000, 0, ext, false, null);
        }).ToArray();
        var library = new StubPhotoLibrary(albumPhotos);
        var (window, shell, imaging) = OpenShell(catalog, storage);
        try
        {
            await shell.PendingLoad;
            var page = new MobileSystemAlbumPhotosPage(shell, imaging, library, "cam", "Camera", "24|mediastore:23");
            shell.PushPage(page);
            await page.PendingLoad;
            Pump(window);

            var fastList = Assert.Single(page.GetVisualDescendants().OfType<FastFileList>());
            Assert.Equal(24, page.VisibleEntries.Count);
            Assert.Equal(PhotoSort.Modified, page.CurrentOrdering.Sort);
            Assert.True(page.CurrentOrdering.Descending);
            Assert.Equal(page.CurrentOrdering, fastList.Options);
            // First frame already sorted newest (2026) first with zero EXIF file opens.
            Assert.All(page.VisibleEntries.Take(12), entry => Assert.True(entry.ModifiedUnixMs >= year2026));
            Assert.Equal("IMG_24.dng", page.VisibleEntries[0].DisplayName);
            Assert.Equal(0, storage.Opens);
            Assert.Equal(1, library.GetPhotosCalls);

            // Group by Year descending via flat buttons: 2026 must precede 2024 with zero EXIF reads.
            Click(page, "分组与排序");
            Pump(window);
            Assert.Empty(shell.Dialogs.GetVisualDescendants().OfType<NativeSelect>());
            var dialogButtons = shell.Dialogs.GetVisualDescendants().OfType<Button>()
                .Select(b => AutomationProperties.GetName(b) ?? "").ToHashSet(StringComparer.Ordinal);
            Assert.DoesNotContain("分组：文件夹", dialogButtons);
            Assert.Contains("分组：年", dialogButtons);

            Click(shell.Dialogs, "分组：年");
            Click(shell.Dialogs, "应用");
            await WaitAsync(() => shell.Dialogs.Count == 0 && page.CurrentOrdering.Group == PhotoGroup.Year);
            Pump(window);

            Assert.Equal(PhotoGroup.Year, fastList.Options.Group);
            Assert.All(page.VisibleEntries.Take(12), entry => Assert.True(entry.ModifiedUnixMs >= year2026));
            Assert.All(page.VisibleEntries.Skip(12), entry => Assert.True(entry.ModifiedUnixMs < year2026));
            Assert.Equal(0, storage.Opens);

            // Switch to Name ascending + Group by Type: DNG precedes JPG, and IMG_2 precedes IMG_10.
            Click(page, "分组与排序");
            Pump(window);
            Click(shell.Dialogs, "排序：名称");
            Click(shell.Dialogs, "升序");
            Click(shell.Dialogs, "分组：文件类型");
            Click(shell.Dialogs, "应用");
            await WaitAsync(() => shell.Dialogs.Count == 0 && page.CurrentOrdering.Group == PhotoGroup.Type);
            Pump(window);

            Assert.All(page.VisibleEntries.Take(12), entry => Assert.Equal(".dng", entry.Extension));
            Assert.Equal("IMG_2.dng", page.VisibleEntries[0].DisplayName);
            Assert.Equal("IMG_10.dng", page.VisibleEntries[4].DisplayName);
            Assert.All(page.VisibleEntries.Skip(12), entry => Assert.Equal(".jpg", entry.Extension));

            // Pop and re-enter the same album: hits memory cache synchronously and preserves persisted ordering.
            await shell.PopPageAsync();
            var reopenedPage = new MobileSystemAlbumPhotosPage(shell, imaging, library, "cam", "Camera", "24|mediastore:23");
            shell.PushPage(reopenedPage);
            await reopenedPage.PendingLoad;
            Pump(window);
            Assert.Equal(1, library.GetPhotosCalls);
            Assert.Equal(PhotoSort.Name, reopenedPage.CurrentOrdering.Sort);
            Assert.Equal(PhotoGroup.Type, reopenedPage.CurrentOrdering.Group);
            Assert.All(reopenedPage.VisibleEntries.Take(12), entry => Assert.Equal(".dng", entry.Extension));

            // Toggle to List view and verify scrolling never mutates TopPadding (no vertical jitter).
            var reopenedList = Assert.Single(reopenedPage.GetVisualDescendants().OfType<FastFileList>());
            Click(reopenedPage, "视图切换");
            Pump(window);
            Assert.True(reopenedList.IsListView);
            var initialTopPadding = reopenedList.TopPadding;
            foreach (var y in new double[] { 10, 24, 180, 360, 120, 4, 0 })
            {
                reopenedList.Offset = new Vector(0, y);
                Pump(window);
                Assert.Equal(initialTopPadding, reopenedList.TopPadding, 2);
            }
        }
        finally { await CloseAsync(window, shell); }
    }

    [Fact]
    public void OrderingEngineHandlesNaturalNamesDescendingGroupsUnknownLastAndLegacyMigration()
    {
        var y2024 = new DateTimeOffset(2024, 3, 1, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var y2026 = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var entries = new[]
        {
            new MobilePhotoEntry("id-10", "IMG_10.jpg", "a/IMG_10.jpg", "", 100, y2024, 0, ".jpg", false, null),
            new MobilePhotoEntry("id-2", "IMG_2.jpg", "a/IMG_2.jpg", "", 200, y2026, 0, ".jpg", false, null),
            new MobilePhotoEntry("id-1", "IMG_1.jpg", "a/IMG_1.jpg", "", 150, 0, 0, ".jpg", false, null)
        };
        var state = new MobilePhotoBrowserStateRecord(null, 3, nameof(PhotoSort.Modified), true, nameof(PhotoGroup.None),
            new Dictionary<string, MobilePhotoNoteRecord>
            {
                ["id-10"] = new(false, 2, []),
                ["id-2"] = new(false, 5, [])
            }, []);

        // Natural name order ascending & descending.
        var nameAsc = MobileGalleryOrdering.BuildSnapshot(entries, state, null, new(), new(PhotoSort.Name, Descending: false), false, null);
        Assert.Equal(["IMG_1.jpg", "IMG_2.jpg", "IMG_10.jpg"], nameAsc.VisibleEntries.Select(e => e.DisplayName));
        var nameDesc = MobileGalleryOrdering.BuildSnapshot(entries, state, null, new(), new(PhotoSort.Name, Descending: true), false, null);
        Assert.Equal(["IMG_10.jpg", "IMG_2.jpg", "IMG_1.jpg"], nameDesc.VisibleEntries.Select(e => e.DisplayName));

        // Year group descending: 2026 -> 2024 -> 未知 (never 2024 first!).
        var yearDesc = MobileGalleryOrdering.BuildSnapshot(entries, state, null, new(), new(PhotoSort.Modified, Descending: true, PhotoGroup.Year), false, null);
        Assert.Equal(["2026", "2024", "未知"], yearDesc.Snapshot.Sections.Select(s => s.Label));
        Assert.Equal(["IMG_2.jpg", "IMG_10.jpg", "IMG_1.jpg"], yearDesc.VisibleEntries.Select(e => e.DisplayName));

        // Year group ascending: 2024 -> 2026 -> 未知.
        var yearAsc = MobileGalleryOrdering.BuildSnapshot(entries, state, null, new(), new(PhotoSort.Modified, Descending: false, PhotoGroup.Year), false, null);
        Assert.Equal(["2024", "2026", "未知"], yearAsc.Snapshot.Sections.Select(s => s.Label));

        // Rating group descending: 5 星 -> 2 星 -> 未评分 (unrated always last!).
        var ratingDesc = MobileGalleryOrdering.BuildSnapshot(entries, state, null, new(), new(PhotoSort.Modified, Descending: true, PhotoGroup.Rating), false, null);
        Assert.Equal(["5 星", "2 星", "未评分"], ratingDesc.Snapshot.Sections.Select(s => s.Label));

        // Legacy desktop/v2.0.27 options migrate smoothly to mobile simplified options without needing metadata.
        var migrated = MobileGalleryOrdering.NormalizeMobileOptions(new(PhotoSort.Taken, true, PhotoGroup.Month));
        Assert.Equal(PhotoSort.Modified, migrated.Sort);
        Assert.Equal(PhotoGroup.Year, migrated.Group);
        Assert.False(MobileGalleryOrdering.NeedsMetadata(migrated));

        // Timestamp normalizer handles both seconds and milliseconds safely.
        Assert.Equal(y2026, MobilePhotoExtensions.NormalizePhotoTimestampMs(y2026));
        Assert.Equal(y2026, MobilePhotoExtensions.NormalizePhotoTimestampMs(y2026 / 1000));
        Assert.Equal(0, MobilePhotoExtensions.NormalizePhotoTimestampMs(123));
    }

    private sealed class StubPhotoLibrary(IReadOnlyList<MobilePhotoEntry> photos) : IMobileSystemPhotoLibrary
    {
        public int GetPhotosCalls { get; private set; }
        public Task<MobilePhotoLibraryAccess> GetAccessAsync(CancellationToken ct = default) => Task.FromResult(MobilePhotoLibraryAccess.Full);
        public Task<MobilePhotoLibraryAccess> RequestAccessAsync(CancellationToken ct = default) => Task.FromResult(MobilePhotoLibraryAccess.Full);
        public Task<IReadOnlyList<MobileSystemAlbum>> GetAlbumsAsync(IProgress<MobilePhotoLibraryProgress>? progress = null, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<MobileSystemAlbum>>([new("cam", "Camera", photos.Count, photos.Take(3).ToArray())]);
        public Task<IReadOnlyList<MobilePhotoEntry>> GetPhotosAsync(string albumId, IProgress<MobilePhotoLibraryProgress>? progress = null, CancellationToken ct = default)
        {
            GetPhotosCalls++;
            return Task.FromResult(photos);
        }
    }

    private (Window Window, MobileGalleryShell Shell, MobileThumbnailAndMetadataService Imaging) OpenShell(MobileGalleryCatalog catalog, Storage storage)
    {
        var preferences = new MobilePhotoBrowserStateStore(root);
        var imaging = new MobileThumbnailAndMetadataService(storage, root);
        var shell = new MobileGalleryShell(catalog, preferences, storage, imaging,
            new MobileExternalCopyService(root, catalog, storage, imaging.ReadMetadataAsync));
        var window = new Window { Width = 393, Height = 780, Content = shell };
        window.Show();
        return (window, shell, imaging);
    }

    private static async Task CloseAsync(Window window, MobileGalleryShell shell)
    {
        window.Content = null;
        window.Close();
        shell.Dispose();
        await shell.PendingDisposal;
    }

    private static void Pump(Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private static IEnumerable<string> Labels(Control root) => root.GetVisualDescendants().OfType<TextBlock>().Select(label => label.Text ?? "");
    private static Button FindButton(Control root, string name) => Assert.Single(root.GetVisualDescendants().OfType<Button>(),
        button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);
    private static void Click(Control root, string name) => FindButton(root, name).RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));

    private async Task<string> WriteAsync(string relative, byte[] bytes)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, bytes);
        return path;
    }

    private static byte[] Jpeg(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Coral);
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    private static IWMPhotoImportSource Source(string name, byte[] bytes) => new WMPhotoImportSource(name, _ => Task.FromResult<Stream>(new MemoryStream(bytes)));
    private static MobileStorageVolume Folder(string id) => new(id, id, "test://folder/" + id, MobileStorageVolumeKind.Internal, false, false, true);
    private static MobileStorageVolume External() => new("card", "SD 卡", "test://card", MobileStorageVolumeKind.SdCard, true, true, true);
    private static MobilePhotoEntry Entry(string id, string name, string path) =>
        new(id, name, name, path, 12, 23, 34, Path.GetExtension(name), false, null);
    private static MobilePhotoEntry ExternalEntry(string relative, string source, long size) =>
        Entry("external:card/" + relative, Path.GetFileName(relative), source) with { IsExternal = true, VolumeId = "card", FileSize = size, RelativePath = relative };

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    internal sealed class Storage : IMobileGalleryStorageService
    {
        public List<string> Released { get; } = [];
        public IReadOnlyList<MobilePhotoEntry> Entries { get; init; } = [];
        public Func<MobilePhotoEntry, Stream>? Open { get; init; }
        public Action<MobilePhotoEntry>? BeforeCopy { get; init; }
        public Func<MobilePhotoEntry, string>? Materialize { get; init; }
        public Func<MobilePhotoEntry, bool>? Delete { get; init; }
        public int Opens;
        public int Materializations;
        public MobileStorageVolume[] Volumes { get; set; } = [];
        public Func<MobileStorageVolume, MobileStorageVolume?>? PickExternal { get; init; }
        public MobileStorageVolume? RequestedVolume { get; private set; }
        public event Action? VolumesChanged;
        public void ChangeVolumes(params MobileStorageVolume[] volumes)
        {
            Volumes = volumes;
            VolumesChanged?.Invoke();
        }
        public Task<IReadOnlyList<MobileStorageVolume>> GetExternalVolumesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<MobileStorageVolume>>(Volumes);
        public Task<MobileStorageVolume?> PickFolderAsync(bool preferExternal, CancellationToken ct = default) => Task.FromResult<MobileStorageVolume?>(null);
        public Task<MobileStorageVolume?> PickExternalFolderAsync(MobileStorageVolume volume, CancellationToken ct = default)
        {
            RequestedVolume = volume;
            return Task.FromResult(PickExternal?.Invoke(volume));
        }
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickPhotosAsync(bool allowMultiple, bool includeRawFiles, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([]);
        public async IAsyncEnumerable<IReadOnlyList<MobilePhotoEntry>> ScanFolderAsync(MobileStorageVolume folder, [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            yield return Entries;
        }
        public Task<Stream> OpenReadAsync(MobilePhotoEntry entry, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Opens);
            return Task.FromResult<Stream>(Open?.Invoke(entry) ?? File.OpenRead(entry.SourceUriOrPath));
        }
        public Task<string> MaterializeLocalReadOnlyPathAsync(MobilePhotoEntry entry, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Materializations);
            return Task.FromResult(Materialize?.Invoke(entry) ?? throw new IOException("materialization disabled by test storage"));
        }
        public async Task<string> CopyToLocalDirectoryAsync(MobilePhotoEntry entry, string localTargetDir, string fileName, CancellationToken ct = default)
        {
            BeforeCopy?.Invoke(entry);
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(localTargetDir);
            var target = Path.Combine(localTargetDir, fileName);
            var temp = target + ".part";
            try
            {
                await using (var input = File.OpenRead(entry.SourceUriOrPath))
                await using (var output = File.Create(temp))
                    await input.CopyToAsync(output, ct);
                ct.ThrowIfCancellationRequested();
                File.Move(temp, target);
                return target;
            }
            finally { File.Delete(temp); }
        }
        public Task<bool> DeleteOriginalAsync(MobilePhotoEntry entry, CancellationToken ct = default) =>
            Task.FromResult(Delete?.Invoke(entry) ?? throw new InvalidOperationException("The gallery must never delete the original."));
        public Task ReleaseFolderAccessAsync(string rootUriOrPath, CancellationToken ct = default)
        { Released.Add(rootUriOrPath); return Task.CompletedTask; }
    }
}


public sealed partial class MobileProfileAccountTests
{
    [AvaloniaFact]
    public async Task MobileMilestone2GalleryTests_V2HostWaitsForConsentAndOpensExistingManagementPages()
    {
        var root = Path.Combine(Path.GetTempPath(), "litograph-mobile-v2-" + Guid.NewGuid().ToString("N"));
        var workspace = new WMNativeWorkspaceHost(Path.Combine(root, "workspaces"));
        var templates = new WMNativeTemplateLibraryHost(Path.Combine(root, "library"));
        var startup = new PrivacyStartup();
        var settings = new Settings { Load = (_, _) => Task.FromResult(new WMAppSettingsState(false, 3, 8, false)) };
        var back = new WMSystemBackDispatcher();
        var app = new MobileV2ApplicationView(new MobileApplicationServices
        {
            Workspace = workspace, Templates = templates, Photos = new ApplicationPicker(),
            Assets = new ApplicationAssets(), OpenAssetPreview = _ => null,
            Accounts = new Accounts(), Marketplace = new ApplicationMarket(), Admin = new Admin(),
            Membership = new Membership(), Settings = settings, Cache = new Cache(), Updates = new Updates(),
            Resources = new ResourceLibrary(), External = new External(), Startup = startup,
            Capabilities = new Capabilities(), Back = back, Storage = new MobileMilestone2GalleryTests.Storage(),
            Diagnostics = new(workspace.Diagnostics, workspace.Traces, new DiagnosticReports())
        }, root, Path.Combine(root, "cache"));
        var host = MobileApplicationHost.ForRoot(_ => Task.FromResult<IMobileApplicationRoot>(app));
        var window = new Window { Width = 393, Height = 780, Content = host };
        window.Show();
        try
        {
            await host.PendingLoad;
            Assert.Same(app, host.ApplicationRoot);
            Assert.Null(app.Shell);
            Assert.Equal(0, startup.Calls);
            await app.Privacy.ChooseAsync(false);
            Assert.True(app.Privacy.RequiresConsent);
            Assert.Null(app.Shell);
            await app.Privacy.ChooseAsync(true);
            await app.Privacy.PendingStartup;
            var gallery = Assert.IsType<MobileGalleryShell>(app.Privacy.ApplicationContent);
            await gallery.PendingLoad;
            Assert.Equal(1, startup.Calls);
            window.UpdateLayout();
            Assert.Empty(gallery.GetVisualDescendants().OfType<MobilePageNavigator>());
            Press(gallery, "设置");
            var hub = Assert.IsType<MobileSettingsPage>(gallery.CurrentPage);
            window.UpdateLayout();
            Press(hub, "个人图标与字体");
            window.UpdateLayout();
            Assert.Single(hub.GetVisualDescendants().OfType<MobileResourcesPage>());
            Assert.True(back.TryDispatch());
            window.UpdateLayout();
            Assert.Empty(hub.GetVisualDescendants().OfType<MobileResourcesPage>());
            Assert.True(await gallery.PopPageAsync());
            Assert.Empty(gallery.GetVisualDescendants().OfType<MobileSettingsPage>());
        }
        finally
        {
            window.Close();
            await host.DisposeAsync();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        static void Press(Control root, string name) => Assert.Single(root.GetVisualDescendants().OfType<Button>(),
            button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name)
            .RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    }
}
