using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class ExternalGalleryWindowTests(ITestOutputHelper testLog)
{
    private sealed class Devices(params ExternalStorageVolume[] connected) : IExternalStorageService
    {
        public ExternalStorageVolume[] Connected = connected;
        public IReadOnlyList<ExternalStorageVolume> GetVolumes() => Volatile.Read(ref Connected);
    }

    [AvaloniaFact]
    public async Task SelectSaveReopenAndReleaseThroughDesktopWindow()
    {
        var local = Directory.CreateTempSubdirectory("wm-external-window-").FullName;
        var physical = Environment.GetEnvironmentVariable("WM_TEST_FKF_EXFAT") == "1";
        PhotoWorkspaceWindow? window = null;
        string? fixture = null;
        try
        {
            ExternalStorageVolume volume;
            IExternalStorageService devices;
            if (physical)
            {
                devices = new ExternalStorageService();
                var found = devices.GetVolumes();
                testLog.WriteLine("检测到的物理外置卷 " + string.Join(", ", found.Select(v => $"{v.Root} ({v.Id})")));
                volume = Assert.Single(found, v => v.Root == "/Volumes/FKF_EXFAT");
                Assert.Equal("1DB99297-C4C4-37FA-8B31-556931556CBD", volume.Id);
                Assert.Equal("9C73DD57-D262-459D-98B5-8A04D4219590", Assert.Single(found, v => v.Root == "/Volumes/External").Id);
                Assert.DoesNotContain(found, v => v.Root is "/" or "/Volumes/Recovery" or "/Volumes/Octopus" || v.Root.Contains("Simulator"));
            }
            else
            {
                volume = new("USB-001", "相机卡", Directory.CreateDirectory(Path.Combine(local, "USB")).FullName);
                devices = new Devices(volume);
            }
            var newFolder = Path.Combine(volume.Root, "_wm_external_cull_test_" + Guid.NewGuid().ToString("N"));
            Assert.False(Directory.Exists(newFolder));
            fixture = Directory.CreateDirectory(newFolder).FullName;
            var a = Directory.CreateDirectory(Path.Combine(fixture, "DCIM", "100TEST"));
            var b = Directory.CreateDirectory(Path.Combine(fixture, "DCIM", "101TEST"));
            var jpeg = Path.Combine(a.FullName, "camera.jpg");
            var png = Path.Combine(b.FullName, "scene.png");
            ExternalPhotoSaveTests.WritePhoto(jpeg, true);
            ExternalPhotoSaveTests.WritePhoto(png, false);
            File.SetLastWriteTime(png, new DateTime(2024, 7, 9, 12, 0, 0));
            File.Copy(png, Path.Combine(b.FullName, "leave.png"));
            var before = Hashes(fixture);
            var output = Directory.CreateDirectory(Path.Combine(local, "saved")).FullName;
            var catalog = new PhotoGalleryCatalog(Path.Combine(local, "Galleries"));
            PhotoWorkspaceWindow Open()
            {
                var w = new PhotoWorkspaceWindow(workingRoot: local, externalStorage: devices,
                    externalFolderPicker: (_, title) => Task.FromResult<string?>(title.Contains("本地") ? output : fixture)) { Width = 1500, Height = 880 };
                w.Show();
                return w;
            }
            window = Open();
            await Until(() => window.GetVisualDescendants().OfType<Button>().Any(c => AutomationProperties.GetName(c) == volume.Name));
            // Choose the card subfolder through the overview; never browse the other partition.
            Click(Named<Button>(window, $"选择「{volume.Name}」中的文件夹"));
            var strip = Desc<DesktopMediaStrip>(window);
            var save = Named<Button>(window, "保存到电脑…");
            await Until(() => save.IsEffectivelyEnabled && strip.VisibleRows.Count == 3);
            Assert.All(strip.VisibleRows, r => Assert.StartsWith(fixture, r.Id));
            Assert.Empty(Field<WMNativeWorkspaceHost>(window, "host").Controller.State.Media);
            Assert.False(Directory.Exists(Path.Combine(local, "Galleries", "Imports")));
            var menu = strip.CreateMediaCommands!(jpeg).OfType<MenuItem>().ToArray();
            var fileActions = menu.Single(m => Equals(m.Header, "文件操作")).Items.OfType<MenuItem>().ToArray();
            var openItems = OperatingSystem.IsMacOS() || OperatingSystem.IsWindows()
                ? menu.Single(m => Equals(m.Header, "打开方式")).Items.OfType<MenuItem>().ToArray()
                : menu;
            Assert.Contains(menu, m => Equals(m.Header, "水印编辑"));
            Assert.Contains(menu, m => Equals(m.Header, "详细信息"));
            Assert.Contains(openItems, m => Equals(m.Header, "用默认应用打开"));
            Assert.Contains(fileActions, m => Equals(m.Header, "复制文件路径"));
            Assert.DoesNotContain(menu, m => Equals(m.Header, "对比照片"));
            Assert.DoesNotContain(menu, m => AutomationProperties.GetAutomationId(m) == "desktop-media-trash");
            Assert.DoesNotContain(fileActions, m => m.Header is "制作副本" or "移动到文件夹…" or "重命名");
            Assert.False(strip.ImportButton.IsEnabled);
            Named<CheckBox>(strip, "选择 camera.jpg").IsChecked = true;
            Named<CheckBox>(strip, "选择 scene.png").IsChecked = true;
            Assert.Contains(strip.CreateMediaCommands!(jpeg).OfType<MenuItem>(), m => Equals(m.Header, "对比照片"));
            var tile = Named<Button>(strip, "camera.jpg");
            tile.Focus();
            PhotoNotes? Marks(string path) => strip.VisibleRows.First(r => r.Id == path).Facts?.Notes;
            async Task KeyMark(Key key, Func<PhotoNotes?, bool> matches)
            {
                window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
                window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
                await Until(() => matches(Marks(jpeg)) && matches(Marks(png)));
            }
            await KeyMark(Key.X, n => n?.Pick == PhotoPick.Rejected);
            await KeyMark(Key.U, n => n?.Pick == PhotoPick.None);
            await KeyMark(Key.P, n => n?.Pick == PhotoPick.Accepted);
            await KeyMark(Key.F, n => n?.Favorite == true);
            foreach (var stars in new[] { 1, 2, 3, 4, 0, 5 }) await KeyMark(Key.D0 + stars, n => n?.Rating == stars);
            Click(strip.CreateMediaCommands!(jpeg).OfType<MenuItem>().Single(m => Equals(m.Header, "详细信息")));
            var panel = Desc<PhotoDetailsPanel>(window);
            await Until(() => panel.GetVisualDescendants().OfType<TextBox>().Any(t => AutomationProperties.GetName(t) == "标题" && t.IsEffectivelyVisible));
            var title = Named<TextBox>(panel, "标题");
            title.Focus();
            window.KeyPress(Key.X, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.X, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.Equal(PhotoPick.Accepted, Marks(jpeg)?.Pick);
            title.Text = "海岸";
            var description = Named<TextBox>(panel, "描述");
            description.Text = "保留此片";
            var tag = Named<TextBox>(panel, "添加标签");
            tag.Text = "行程";
            tag.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            await Until(() => Marks(jpeg)?.HasTag("行程") == true);
            var originalGallery = (await catalog.ReadAsync()).Single(g => g.External is not null);
            Assert.Equal(3, originalGallery.External!.Inventory.Length);
            Assert.All(originalGallery.External.Inventory, f => Assert.False(Path.IsPathRooted(f.RelativePath)));
            await Close(window);
            window = Open();
            var tabs = Desc<GalleryTabStrip>(window);
            await Until(() => tabs.Items.OfType<GalleryTab>().Any(t => t.Id == originalGallery.Id));
            tabs.SelectedItem = tabs.Items.OfType<GalleryTab>().Single(t => t.Id == originalGallery.Id);
            strip = Desc<DesktopMediaStrip>(window);
            save = Named<Button>(window, "保存到电脑…");
            await Until(() => save.IsEffectivelyEnabled && strip.SelectedVisibleRows.Count() == 2);
            Assert.Equal(5, Marks(jpeg)?.Rating);
            Assert.Equal("海岸", Marks(jpeg)?.Title);
            Assert.Equal("保留此片", Marks(jpeg)?.Description);

            var unrelated = Path.Combine(output, "unrelated.png");
            File.WriteAllText(unrelated, "already here");
            for (var i = 0; i < 4; i++)
            {
                Click(save);
                var dialog = Desc<ExternalSaveDialog>(window);
                await Until(() => dialog.GetVisualDescendants().OfType<NativeSelect>().Any());
                Assert.True(Named<ToggleButton>(dialog, "导出范围：当前勾选").IsChecked);
                if (i == 0) Click(Named<Button>(dialog, "选择电脑目录"));
                Named<NativeSelect>(dialog, "目录组织方式").SelectedIndex = i switch { 1 => 1, 2 => 2, _ => 0 };
                if (i == 3)
                {
                    dialog.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
                    Named<TextBox>(dialog, "新图库名称").Text = "本次选片";
                }
                var confirm = Named<Button>(dialog, "保存");
                Assert.True(confirm.IsEnabled);
                Click(confirm);
                await Until(() => !window.GetVisualDescendants().OfType<ExternalSaveDialog>().Any());
                if (i < 3) await Until(() => window.GetVisualDescendants().OfType<Button>().Any(c => AutomationProperties.GetName(c) == "打开目标目录" && c.IsEffectivelyVisible));
            }
            await Until(() => tabs.SelectedItem?.ToString() == "本次选片" && strip.VisibleRows.Count == 2);
            await Until(() => window.GetVisualDescendants().OfType<TextBlock>()
                .Any(t => t.IsEffectivelyVisible && t.Text == "保存完成 · 成功 0 · 跳过 2 · 失败 0"));
            var all = await catalog.ReadAsync();
            Assert.Contains(all, g => g.Id == originalGallery.Id);
            var imported = all.Single(g => g.Name == "本次选片");
            Assert.Null(imported.External);
            Assert.Equal(new[] { "camera.jpg", "scene.png" }, imported.Files.Select(Path.GetFileName).Order());
            var localNote = Marks(imported.Files.Single(p => p.EndsWith(".jpg")));
            Assert.Equal((true, 5, PhotoPick.Accepted, "海岸", "保留此片"), (localNote!.Favorite, localNote.Rating, localNote.Pick, localNote.Title, localNote.Description));
            Assert.Equal(["行程"], localNote.Tags);
            foreach (var relative in new[] { "camera.jpg", "2026-11-29/camera.jpg", "DCIM/100TEST/camera.jpg" })
                Assert.Equal(File.ReadAllBytes(jpeg), File.ReadAllBytes(Path.Combine(output, relative)));
            foreach (var relative in new[] { "scene.png", "2024-07-09/scene.png", "DCIM/101TEST/scene.png" })
                Assert.Equal(File.ReadAllBytes(png), File.ReadAllBytes(Path.Combine(output, relative)));
            Assert.Equal(7, Directory.GetFiles(output, "*", SearchOption.AllDirectories)
                .Count(f => !f.EndsWith(".xmp", StringComparison.OrdinalIgnoreCase)));
            tabs.SelectedItem = tabs.Items.OfType<GalleryTab>().Single(t => t.Id == originalGallery.Id);
            await Until(() => strip.SelectedVisibleRows.Count() == 2 && save.IsEnabled);
            var commands = tabs.CreateTabCommands!((GalleryTab)tabs.SelectedItem!);
            Click(commands.OfType<MenuItem>().Single(m => Equals(m.Header, "一键解除图库")));
            await Until(() => !tabs.Items.OfType<GalleryTab>().Any(t => t.Id == originalGallery.Id));
            var state = Field<PhotoBrowserState>(window, "browser");
            Assert.DoesNotContain(originalGallery.Id, state.ExternalChecks.Keys);
            Assert.DoesNotContain(state.Notes.Keys, k => k.StartsWith(originalGallery.External.NotePrefix, StringComparison.Ordinal));
            Assert.True(state.Notes.ContainsKey(imported.Files[0]));
            foreach (var f in originalGallery.External.OfflineFiles())
            {
                Assert.Null(Field<NativePreviewBitmapCache>(window, "galleryThumbnails").TryAcquireCachedPhoto(f.Row.ThumbnailKey!, strip.ThumbnailPixels));
                Assert.Null(Field<GalleryMetadataIndex>(window, "photoMetadata").Cached(f));
            }
            Assert.DoesNotContain(await catalog.ReadAsync(), g => g.Id == originalGallery.Id);
            var after = Hashes(fixture);
            Assert.Equal(before, after);
            if (physical)
                foreach (var (name, hash) in after) testLog.WriteLine($"原片 SHA-256 前后一致　{name}　{hash}");
        }
        finally
        {
            try { if (window is { IsVisible: true }) await Close(window); }
            finally
            {
                try
                {
                    if (fixture is not null && Directory.Exists(fixture))
                    {
                        if (physical) Assert.Contains(new ExternalStorageService().GetVolumes(),
                            v => v.Root == "/Volumes/FKF_EXFAT" && v.Id == "1DB99297-C4C4-37FA-8B31-556931556CBD");
                        Directory.Delete(fixture, true);
                    }
                    Assert.False(Directory.Exists(fixture));
                }
                finally
                {
                    Directory.Delete(local, true);
                    Assert.False(Directory.Exists(local));
                    if (physical) testLog.WriteLine($"清理核对　{fixture}　{local}");
                }
            }
        }
    }

    [AvaloniaFact]
    public async Task OfflineRestartAndChangedMountRestoreRelativeChecksNotesAndThumbnails()
    {
        var root = Directory.CreateTempSubdirectory("wm-remount-");
        PhotoWorkspaceWindow? window = null;
        try
        {
            var first = new ExternalStorageVolume("unique", "旅行", root.CreateSubdirectory("E").FullName);
            var devices = new Devices();
            var path = Path.Combine(first.Root, "photo.png");
            ExternalPhotoSaveTests.WritePhoto(path, false);
            var second = first with { Root = Path.Combine(root.FullName, "F") };
            PhotoWorkspaceWindow Open()
            {
                var w = new PhotoWorkspaceWindow(workingRoot: root.FullName, externalStorage: devices);
                w.Show();
                return w;
            }
            window = Open();
            await Until(() => Field<bool>(window, "initialized") && Field<Task?>(window, "volumeRefresh") is null);
            // Exercise one real timer tick for device insertion. Subsequent changes can be delivered immediately.
            devices.Connected = [first];
            await Until(() => window.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "立即选片"));
            Click(Named<Button>(window, "立即选片"));
            var strip = Desc<DesktopMediaStrip>(window);
            var save = Named<Button>(window, "保存到电脑…");
            await Until(() => strip.VisibleRows.Count == 1 && save.IsEnabled);
            Named<CheckBox>(strip, "选择 photo.png").IsChecked = true;
            Named<Button>(strip, "photo.png").Focus();
            window.KeyPress(Key.P, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.P, RawInputModifiers.None, PhysicalKey.None, null);
            await Until(() => strip.VisibleRows.Single().Facts?.Notes?.Pick == PhotoPick.Accepted);
            // The old mount still holds a valid decodable photo. A stale path read would succeed.
            devices.Connected = [new("other", first.Name, first.Root)];
            await window.RefreshVolumesAsync(force: true);
            await Until(() => strip.VisibleRows.SingleOrDefault()?.Offline == true);
            Assert.False(save.IsEnabled);
            Assert.False(strip.CreateMediaCommands!(path).OfType<MenuItem>().Single(m => Equals(m.Header, "水印编辑")).IsEnabled);
            Assert.True(Named<Button>(window, "手动定位目录").IsEffectivelyVisible);
            await Close(window);
            window = Open();
            var tabs = Desc<GalleryTabStrip>(window);
            await Until(() => tabs.Items.OfType<GalleryTab>().Any(t => t.External && t.Offline));
            tabs.SelectedItem = tabs.Items.OfType<GalleryTab>().Single(t => t.External);
            strip = Desc<DesktopMediaStrip>(window);
            await Until(() => strip.SelectedVisibleRows.Count() == 1);
            Assert.True(strip.VisibleRows.Single().Offline);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text?.Contains("未连接，请重新连接后继续选片与保存") == true);
            Assert.Equal(PhotoPick.Accepted, strip.VisibleRows.Single().Facts?.Notes?.Pick);
            window.UpdateLayout();
            Assert.Equal(0, Field<NativePreviewBitmapCache>(window, "galleryThumbnails").DecodeCount);
            Assert.Equal(0, Field<GalleryMetadataIndex>(window, "photoMetadata").Count);
            Directory.Move(first.Root, second.Root);
            devices.Connected = [second];
            await window.RefreshVolumesAsync(force: true);
            await Until(() => strip.SelectedVisibleRows.SingleOrDefault()?.Id == Path.Combine(second.Root, "photo.png") && !strip.VisibleRows.Single().Offline);
            Assert.Equal(PhotoPick.Accepted, strip.SelectedVisibleRows.Single().Facts?.Notes?.Pick);
            await Until(() => Field<NativePreviewBitmapCache>(window, "galleryThumbnails").DecodeCount > 0);
            Assert.True(Named<Button>(window, "保存到电脑…").IsEnabled);
        }
        finally { try { if (window is { IsVisible: true }) await Close(window); } finally { root.Delete(true); } }
    }

    [AvaloniaFact]
    public async Task CreateDialogCanUseACameraFolderAndDetachKeepsSharedLocalNotes()
    {
        var root = Directory.CreateTempSubdirectory("wm-camera-dialog-");
        PhotoWorkspaceWindow? window = null;
        try
        {
            var volume = new ExternalStorageVolume("card", "卡一", root.CreateSubdirectory("USB").FullName);
            var subfolder = Directory.CreateDirectory(Path.Combine(volume.Root, "DCIM")).FullName;
            var path = Path.Combine(subfolder, "sample.png");
            ExternalPhotoSaveTests.WritePhoto(path, false);
            var config = Path.Combine(root.FullName, "Galleries");
            var catalog = new PhotoGalleryCatalog(config);
            var local = PhotoGalleryCatalog.AddFiles(PhotoGallery.Create("共享来源"), [path]);
            await catalog.UpdateAsync(_ => [local]);
            var store = new DesktopPhotoBrowserStore(config);
            await store.UpdateAsync(b => b.WithNote(path, new(Rating: 3, Title: "已有记录")));
            var picked = root.FullName;
            window = new PhotoWorkspaceWindow(workingRoot: root.FullName, externalStorage: new Devices(volume),
                externalFolderPicker: (_, _) => Task.FromResult<string?>(picked));
            window.Show();
            await Until(() => window.GetVisualDescendants().OfType<Button>().Any(c => AutomationProperties.GetName(c) == volume.Name));
            Click(Named<Button>(window, "新建图库"));
            var create = Desc<GalleryNameDialog>(window);
            var source = Named<NativeSelect>(create, "图库来源");
            source.SelectedIndex = 1;
            Click(Named<Button>(create, "选择盘内文件夹…"));
            Assert.False(Named<Button>(create, "确定").IsEnabled);
            picked = subfolder;
            Click(Named<Button>(create, "选择盘内文件夹…"));
            Assert.Equal("DCIM", Named<TextBox>(create, "名称").Text);
            Click(Named<Button>(create, "确定"));
            var strip = Desc<DesktopMediaStrip>(window);
            await Until(() => Named<Button>(window, "保存到电脑…").IsEffectivelyEnabled && strip.VisibleRows.Count == 1);
            var tabs = Desc<GalleryTabStrip>(window);
            var external = Assert.Single(await catalog.ReadAsync(), g => g.External is not null);
            Assert.Equal("DCIM", external.External!.Subfolder);
            Assert.Equal("已有记录", strip.VisibleRows[0].Facts?.Notes?.Title);
            var commands = tabs.CreateTabCommands!((GalleryTab)tabs.SelectedItem!);
            Click(commands.OfType<MenuItem>().Single(m => Equals(m.Header, "一键解除图库")));
            await Until(() => tabs.Items.OfType<GalleryTab>().All(t => !t.External));
            var notes = (await store.ReadAsync()).Notes;
            Assert.Equal("已有记录", notes[path].Title);
            Assert.DoesNotContain(notes.Keys, k => k.StartsWith(external.External.NotePrefix, StringComparison.Ordinal));
            Assert.True(File.Exists(path));
        }
        finally { try { if (window is { IsVisible: true }) await Close(window); } finally { root.Delete(true); } }
    }

    [Fact]
    public async Task ScanCameraTreeSkipsSystemFoldersAndTreatsRawAndJpegSeparately()
    {
        var root = Directory.CreateTempSubdirectory("wm-camera-");
        try
        {
            foreach (var folder in new[] { "System Volume Information", "$RECYCLE.BIN", ".Spotlight-V100", ".Trashes", ".fseventsd", ".TemporaryItems" })
                File.WriteAllBytes(Path.Combine(root.CreateSubdirectory(folder).FullName, "hidden.jpg"), []);
            foreach (var name in new[] { "shot.jpg", "shot.arw", ".hidden.png", "other.txt" })
                File.WriteAllBytes(Path.Combine(root.CreateSubdirectory("DCIM/100TEST").FullName, name), []);
            var source = ExternalGallery.Create(new("UUID", "相机", root.FullName), root.FullName);
            var files = await ExternalPhotoSaveTests.Scan(PhotoGallery.Create("盘") with { External = source });
            Assert.Equal(["shot.arw", "shot.jpg"], files.Select(f => Path.GetFileName(f.Path)).Order());
            var output = Directory.CreateTempSubdirectory("wm-single-raw-");
            try
            {
                var raw = files.Single(f => f.Path.EndsWith(".arw", StringComparison.Ordinal));
                var result = await new ExternalPhotoSave(new()).CopyAsync(source, [new CullPhoto(raw, new(), true)],
                    new(output.FullName, SaveLayout.Flat, SaveConflict.Smart, null), [source.Volume], null, default);
                Assert.Equal((1, 0, 0), (result.Copied, result.Skipped, result.Failed));
                Assert.Equal("shot.arw", Assert.Single(output.GetFiles()).Name);
                Assert.True(File.Exists(Path.ChangeExtension(raw.Path, ".jpg")));
            }
            finally { output.Delete(true); }
            var legacy = JsonSerializer.Deserialize("""[{"Id":"old","Name":"旧图库","Folders":[],"Files":[],"Excluded":[]}]""", GalleryJsonContext.Default.PhotoGalleryArray);
            Assert.Null(Assert.Single(legacy!).External);
        }
        finally { root.Delete(true); }
    }

    [AvaloniaFact]
    public async Task CreateDialogSupportsMultipleExternalFoldersAcrossRemountAndFolderLayoutSave()
    {
        var root = Directory.CreateTempSubdirectory("wm-multi-external-");
        PhotoWorkspaceWindow? window = null;
        try
        {
            var firstRoot = root.CreateSubdirectory("DriveA").FullName;
            var secondRoot = Path.Combine(root.FullName, "DriveB");
            var day1 = Directory.CreateDirectory(Path.Combine(firstRoot, "Trip", "Day1")).FullName;
            var day2 = Directory.CreateDirectory(Path.Combine(firstRoot, "Trip", "Day2")).FullName;
            var day3 = Directory.CreateDirectory(Path.Combine(firstRoot, "Trip", "Day3")).FullName;
            var photo1 = Path.Combine(day1, "a.jpg");
            var photo2 = Path.Combine(day2, "b.png");
            var photo3 = Path.Combine(day3, "c.png");
            ExternalPhotoSaveTests.WritePhoto(photo1, true);
            ExternalPhotoSaveTests.WritePhoto(photo2, false);
            ExternalPhotoSaveTests.WritePhoto(photo3, false);

            var volume = new ExternalStorageVolume("multi-vol", "旅拍卡", firstRoot);
            var devices = new Devices(volume);
            var output = Directory.CreateDirectory(Path.Combine(root.FullName, "LocalOut")).FullName;
            string[][] picks = [[day1, day2], [day3]];
            var pickIndex = 0;

            window = new PhotoWorkspaceWindow(
                workingRoot: root.FullName,
                externalStorage: devices,
                externalFolderPicker: (_, _) => Task.FromResult<string?>(output),
                externalFoldersPicker: (_, _) => Task.FromResult(picks[pickIndex++]));
            window.Show();
            await Until(() => window.GetVisualDescendants().OfType<Button>().Any(c => AutomationProperties.GetName(c) == volume.Name));

            Click(Named<Button>(window, "新建图库"));
            var create = Desc<GalleryNameDialog>(window);
            Named<NativeSelect>(create, "图库来源").SelectedIndex = 1;
            // First pick selects two folders at once; second pick appends a third; then remove Day3.
            Click(Named<Button>(create, "选择盘内文件夹…"));
            await Until(() => create.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "移除 Day2"));
            Click(Named<Button>(create, "选择盘内文件夹…"));
            await Until(() => create.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "移除 Day3"));
            Click(Named<Button>(create, "移除 Day3"));
            await Until(() => !create.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "移除 Day3"));
            Assert.Equal("Day1 等 2 个文件夹", Named<TextBox>(create, "名称").Text);
            Click(Named<Button>(create, "确定"));

            var strip = Desc<DesktopMediaStrip>(window);
            var save = Named<Button>(window, "保存到电脑…");
            await Until(() => save.IsEffectivelyEnabled && strip.VisibleRows.Count == 2);
            Assert.Equal(["a.jpg", "b.png"], strip.VisibleRows.Select(r => r.DisplayName).Order());

            Named<CheckBox>(strip, "选择 a.jpg").IsChecked = true;
            Named<CheckBox>(strip, "选择 b.png").IsChecked = true;
            Named<Button>(strip, "a.jpg").Focus();
            window.KeyPress(Key.P, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.P, RawInputModifiers.None, PhysicalKey.None, null);
            await Until(() => strip.VisibleRows.All(r => r.Facts?.Notes?.Pick == PhotoPick.Accepted));

            // Disconnect, move mount point to DriveB, and reconnect: both folders and checks must restore.
            devices.Connected = [];
            await window.RefreshVolumesAsync(force: true);
            await Until(() => strip.VisibleRows.Count == 2 && strip.VisibleRows.All(r => r.Offline));
            Directory.Move(firstRoot, secondRoot);
            devices.Connected = [volume with { Root = secondRoot }];
            await window.RefreshVolumesAsync(force: true);
            await Until(() => strip.VisibleRows.Count == 2 && strip.VisibleRows.All(r => !r.Offline && r.Id.StartsWith(secondRoot)));
            Assert.Equal(2, strip.SelectedVisibleRows.Count());
            Assert.All(strip.VisibleRows, r => Assert.Equal(PhotoPick.Accepted, r.Facts?.Notes?.Pick));

            // Save preserving relative folder layout + sync-create local gallery.
            Click(save);
            var dialog = Desc<ExternalSaveDialog>(window);
            await Until(() => dialog.GetVisualDescendants().OfType<NativeSelect>().Any());
            Click(Named<Button>(dialog, "选择电脑目录"));
            Named<NativeSelect>(dialog, "目录组织方式").SelectedIndex = 2;
            dialog.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
            Named<TextBox>(dialog, "新图库名称").Text = "多目录成片";
            Click(Named<Button>(dialog, "保存"));
            await Until(() => !window.GetVisualDescendants().OfType<ExternalSaveDialog>().Any());
            var tabs = Desc<GalleryTabStrip>(window);
            await Until(() => tabs.SelectedItem?.ToString() == "多目录成片" && strip.VisibleRows.Count == 2);
            Assert.True(File.Exists(Path.Combine(output, "Trip", "Day1", "a.jpg")));
            Assert.True(File.Exists(Path.Combine(output, "Trip", "Day2", "b.png")));
            Assert.False(File.Exists(Path.Combine(output, "Trip", "Day3", "c.png")));
        }
        finally { try { if (window is { IsVisible: true }) await Close(window); } finally { root.Delete(true); } }
    }

    [AvaloniaFact]
    public async Task SaveDialogSupportsMultiSelectConditionsAndMatchModes()
    {
        var root = Directory.CreateTempSubdirectory("wm-multi-scope-");
        PhotoWorkspaceWindow? window = null;
        try
        {
            var cardRoot = root.CreateSubdirectory("Card").FullName;
            var pChecked = Path.Combine(cardRoot, "01_checked.jpg");
            var pStar5Red = Path.Combine(cardRoot, "02_star5_red.jpg");
            var pStar4Blue = Path.Combine(cardRoot, "03_star4_blue.jpg");
            var pFavGreen = Path.Combine(cardRoot, "04_fav_green.jpg");
            var pPlain = Path.Combine(cardRoot, "05_plain.jpg");
            foreach (var p in new[] { pChecked, pStar5Red, pStar4Blue, pFavGreen, pPlain })
                ExternalPhotoSaveTests.WritePhoto(p, jpeg: true);

            var volume = new ExternalStorageVolume("multi-scope-vol", "选片卡", cardRoot);
            var devices = new Devices(volume);
            var outAny = Directory.CreateDirectory(Path.Combine(root.FullName, "OutAny")).FullName;
            var outAll = Directory.CreateDirectory(Path.Combine(root.FullName, "OutAll")).FullName;
            var outputTarget = outAny;

            window = new PhotoWorkspaceWindow(
                workingRoot: root.FullName,
                externalStorage: devices,
                externalFolderPicker: (_, _) => Task.FromResult<string?>(outputTarget)) { Width = 1500, Height = 880 };
            window.Show();
            await Until(() => window.GetVisualDescendants().OfType<Button>().Any(c => AutomationProperties.GetName(c) == volume.Name));
            Click(Named<Button>(window, volume.Name));

            var strip = Desc<DesktopMediaStrip>(window);
            var save = Named<Button>(window, "保存到电脑…");
            await Until(() => save.IsEffectivelyEnabled && strip.VisibleRows.Count == 5);

            // Prepare distinct metadata across the 5 photos
            PhotoNotes? Marks(string path) => strip.VisibleRows.First(r => r.Id == path).Facts?.Notes;
            async Task ApplyKeys(string fileName, string path, Key[] keys, Func<PhotoNotes?, bool> done)
            {
                var box = Named<CheckBox>(strip, $"选择 {fileName}");
                box.IsChecked = true;
                Named<Button>(strip, fileName).Focus();
                foreach (var k in keys)
                {
                    window.KeyPress(k, RawInputModifiers.None, PhysicalKey.None, null);
                    window.KeyRelease(k, RawInputModifiers.None, PhysicalKey.None, null);
                }
                await Until(() => done(Marks(path)));
                box.IsChecked = false;
            }

            await ApplyKeys("02_star5_red.jpg", pStar5Red, [Key.P, Key.D5, Key.D6],
                n => n is { Pick: PhotoPick.Accepted, Rating: 5, ColorLabel: WMPhotoColorLabel.Red });
            await ApplyKeys("03_star4_blue.jpg", pStar4Blue, [Key.P, Key.D4, Key.D9],
                n => n is { Pick: PhotoPick.Accepted, Rating: 4, ColorLabel: WMPhotoColorLabel.Blue });
            await ApplyKeys("04_fav_green.jpg", pFavGreen, [Key.X, Key.F, Key.D8],
                n => n is { Pick: PhotoPick.Rejected, Favorite: true, ColorLabel: WMPhotoColorLabel.Green });

            // Leave only 01_checked.jpg checked
            Named<CheckBox>(strip, "选择 01_checked.jpg").IsChecked = true;
            await Until(() => strip.SelectedVisibleRows.Count() == 1);

            // 1) Multi-select in default "满足任一" (Union) mode: 当前勾选 + 5 星 + 绿色 -> 3 photos
            Click(save);
            var dialog = Desc<ExternalSaveDialog>(window);
            await Until(() => dialog.GetVisualDescendants().OfType<ToggleButton>().Any());
            Assert.True(Named<ToggleButton>(dialog, "导出范围：当前勾选").IsChecked);
            Click(Named<ToggleButton>(dialog, "导出范围：星级：5 星"));
            Click(Named<ToggleButton>(dialog, "导出范围：颜色：绿色"));
            Click(Named<Button>(dialog, "选择电脑目录"));
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "3 张");
            Click(Named<Button>(dialog, "保存"));
            await Until(() => !window.GetVisualDescendants().OfType<ExternalSaveDialog>().Any());
            Assert.Equal(["01_checked.jpg", "02_star5_red.jpg", "04_fav_green.jpg"],
                Directory.GetFiles(outAny, "*.jpg").Select(Path.GetFileName).Order());

            // 2) Clear validation + "同时满足" (Intersection) mode: 已选 AND (4 星 OR 5 星) AND 蓝色 -> 1 photo
            outputTarget = outAll;
            Click(save);
            dialog = Desc<ExternalSaveDialog>(window);
            await Until(() => dialog.GetVisualDescendants().OfType<ToggleButton>().Any());
            Click(Named<Button>(dialog, "清空导出范围"));
            Assert.False(Named<Button>(dialog, "保存").IsEnabled);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "请至少选择一个导出条件。");

            Click(Named<ToggleButton>(dialog, "导出范围：标记：已选"));
            Click(Named<ToggleButton>(dialog, "导出范围：星级：4 星"));
            Click(Named<ToggleButton>(dialog, "导出范围：星级：5 星"));
            Click(Named<ToggleButton>(dialog, "导出范围：颜色：蓝色"));
            Click(Named<ToggleButton>(dialog, "匹配方式：同时满足"));
            Click(Named<Button>(dialog, "选择电脑目录"));
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "1 张");
            Assert.True(Named<Button>(dialog, "保存").IsEnabled);
            Click(Named<Button>(dialog, "保存"));
            await Until(() => !window.GetVisualDescendants().OfType<ExternalSaveDialog>().Any());
            Assert.Equal(["03_star4_blue.jpg"], Directory.GetFiles(outAll, "*.jpg").Select(Path.GetFileName).Order());
        }
        finally { try { if (window is { IsVisible: true }) await Close(window); } finally { root.Delete(true); } }
    }

    private static KeyValuePair<string, string>[] Hashes(string folder) =>
        Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order().Select(path =>
            KeyValuePair.Create(Path.GetRelativePath(folder, path), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))).ToArray();
    private static T Desc<T>(Control c) where T : Control => c.GetVisualDescendants().OfType<T>().Single();
    private static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(o)!;
    private static T Named<T>(Control c, string name) where T : Control => c.GetVisualDescendants().OfType<T>()
        .Single(x => AutomationProperties.GetName(x) == name || x is Button { Content: string text } && text == name);
    private static void Click(Control c) => c.RaiseEvent(new RoutedEventArgs(c is MenuItem ? MenuItem.ClickEvent : Button.ClickEvent));
    private static async Task Close(Window window)
    {
        foreach (var dialog in window.GetVisualDescendants().OfType<ExternalSaveDialog>()) dialog.RequestClose();
        await Until(() => Field<ExternalSaveDialog?>(window, "externalDialog") is null);
        window.Close();
        await Until(() => !window.IsVisible);
    }
    private static async Task Until(Func<bool> condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string? detail = null)
    {
        var end = DateTime.UtcNow.AddSeconds(15);
        while (!condition()) { Assert.True(DateTime.UtcNow < end, detail); await Task.Delay(20); }
    }
}
