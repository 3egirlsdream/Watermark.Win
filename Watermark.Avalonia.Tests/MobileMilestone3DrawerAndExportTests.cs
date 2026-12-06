using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.MobileUI;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Storage = Watermark.Avalonia.Tests.MobileMilestone2GalleryTests.Storage;

namespace Watermark.Avalonia.Tests;

public sealed class MobileMilestone3DrawerAndExportTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "litograph-m3-" + Guid.NewGuid().ToString("N"));

    [AvaloniaFact]
    public async Task DrawerShowsTheLocalAndExternalActionMatrix()
    {
        using var imaging = new MobileThumbnailAndMetadataService(new Storage { Open = _ => new MemoryStream(Jpeg()) }, root);
        var tasks = new List<Task>();
        var router = new RecordingRouter();
        var closed = 0;
        using var drawer = new MobileActionDrawer(imaging, router, () => closed++, work => tasks.Add(work()));
        var window = Open(drawer);
        var local = Photo("local.jpg");
        var external = Photo("card.CR3") with { IsExternal = true, VolumeId = "sd" };
        try
        {
            Present([local]);
            foreach (var label in new[] { "加水印", "拼图", "调色", "直接导出" }) Assert.True(ByName(drawer, label).IsEnabled);
            var star = ByName(drawer, "星轨合成");
            Assert.False(star.IsEnabled);
            Assert.Equal(0.45, star.Opacity);
            Assert.Contains(star.GetVisualDescendants().OfType<TextBlock>(),
                text => text.IsEffectivelyVisible && text.Text == "至少选择 2 张照片");
            Assert.Null(Find(drawer, "双图拉幕对比"));
            Assert.Null(Find(drawer, "拷回本地图库"));
            Assert.NotNull(ByName(drawer, "移出图库（不删原片）"));
            Assert.NotNull(ByName(drawer, "删除原片…"));

            Present([local, Photo("second.png")]);
            Assert.True(ByName(drawer, "星轨合成").IsEnabled);
            Click(drawer, "双图拉幕对比");
            Assert.Equal("compare", router.Action);
            Assert.Equal(1, closed);

            Present([external], removable: true);
            Assert.True(ByName(drawer, "拷回本地图库").IsEnabled);
            Assert.Null(Find(drawer, "移出图库（不删原片）"));
            Assert.Null(Find(drawer, "删除原片…"));

            Present([external, external with { EntryId = "two" }], removable: true, offline: true);
            foreach (var label in new[] { "加水印", "拼图", "调色", "星轨合成", "直接导出", "拷回本地图库" })
                Assert.False(ByName(drawer, label).IsEnabled);
            Assert.Null(Find(drawer, "双图拉幕对比"));
            Assert.Contains(ByName(drawer, "加水印").GetVisualDescendants().OfType<TextBlock>(),
                text => text.IsEffectivelyVisible && text.Text == "外置存储已离线");
        }
        finally
        {
            drawer.Dispose();
            window.Close();
            foreach (var task in tasks)
                try { await task; } catch (OperationCanceledException) { }
        }

        void Present(MobilePhotoEntry[] photos, bool removable = false, bool offline = false)
        {
            drawer.Present(new(photos, "test", removable, offline));
            Pump(window);
        }
    }

    [AvaloniaFact]
    public async Task FirstCheckOpensDrawerAndBackSwipeAndViewerPreserveTheSelection()
    {
        var catalog = new MobileGalleryCatalog(root);
        var notes = new MobilePhotoBrowserStateStore(root);
        var entries = new[] { Photo("a.jpg"), Photo("b.jpg") };
        var storage = new Storage { Entries = entries, Open = _ => new MemoryStream(Jpeg()) };
        await catalog.AddFolderAsync("default", new("local", "照片", root, MobileStorageVolumeKind.Internal, false, false, true));
        var imaging = new MobileThumbnailAndMetadataService(storage, root);
        var back = new WMSystemBackDispatcher();
        var router = new RecordingRouter();
        var shell = new MobileGalleryShell(catalog, notes, storage, imaging,
            new MobileExternalCopyService(root, catalog, storage, imaging.ReadMetadataAsync), back, router: router);
        var window = Open(shell, 393, 780);
        try
        {
            await shell.PendingLoad;
            await shell.ToggleSelectionAsync(entries[0]);
            Pump(window);
            Assert.False(shell.IsRightDrawerOpen);
            Assert.Equal(1, shell.SelectedCount);
            Click(shell, "功能抽屉拉手，已选 1 张");
            Assert.True(shell.IsRightDrawerOpen);
            Assert.True(back.TryDispatch());
            Assert.False(shell.IsRightDrawerOpen);
            Pump(window);
            Assert.Equal(1, shell.SelectedCount);
            Click(shell, "功能抽屉拉手，已选 1 张");
            Assert.True(shell.IsRightDrawerOpen);
            Pump(window);
            await Task.Delay(260);
            Pump(window);
            var drawer = Assert.IsType<MobileActionDrawer>(shell.RightDrawerHost.Content);
            Assert.True(drawer.Bounds.Width > 300);
            var start = drawer.TranslatePoint(new Point(24, 26), window)!.Value;
            SwipeDown(start, 48);
            Assert.True(shell.IsRightDrawerOpen);
            await Task.Delay(260);
            SwipeDown(start, 110);
            Assert.False(shell.IsRightDrawerOpen);
            Assert.Equal(1, shell.SelectedCount);

            var viewer = new MobilePhotoViewerPage(shell, imaging, entries, 1);
            shell.PushPage(viewer);
            Pump(window);
            Click(viewer, "功能菜单");
            Assert.True(shell.IsRightDrawerOpen);
            Pump(window);
            Click(shell, "直接导出");
            Assert.Equal(entries[1], Assert.Single(router.Context!.Entries));
            Assert.Equal(1, shell.SelectionIndex(entries[0]));
            Assert.Equal(0, shell.SelectionIndex(entries[1]));
            Assert.Same(viewer, shell.CurrentPage);
        }
        finally
        {
            window.Content = null;
            window.Close();
            shell.Dispose();
            await shell.PendingDisposal;
        }

        void SwipeDown(Point start, double delta)
        {
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(new(start.X, start.Y + delta));
            window.MouseUp(new(start.X, start.Y + delta), MouseButton.Left);
        }
    }

    [AvaloniaFact]
    public async Task ManagementSheetPersistsBatchNotesAndSeparatesRemovalFromConfirmedDeletion()
    {
        var catalog = new MobileGalleryCatalog(root);
        var prefs = new MobilePhotoBrowserStateStore(root);
        var sources = new[] { "a.jpg", "b.jpg" }.Select(name =>
            new WMPhotoImportSource(name, _ => Task.FromResult<Stream>(new MemoryStream(Jpeg())))).ToArray();
        var imported = (await catalog.ImportPhotosAsync("default", sources)).Imported;
        var deleteAttempts = 0;
        var storage = new Storage { Delete = entry => { deleteAttempts++; File.Delete(entry.SourceUriOrPath); return true; } };
        var imaging = new MobileThumbnailAndMetadataService(storage, root);
        var shell = new MobileGalleryShell(catalog, prefs, storage, imaging, new MobileExternalCopyService(root, catalog, storage));
        var window = Open(shell);
        try
        {
            await shell.PendingLoad;
            await shell.ToggleSelectionAsync(imported[0]);
            await shell.ToggleSelectionAsync(imported[1]);
            shell.OpenActionDrawer();
            Pump(window);
            Click(shell, "评分与标签");
            Pump(window);
            var selectors = shell.Dialogs.GetVisualDescendants().OfType<Controls.NativeSelect>().ToArray();
            selectors.Single(select => AutomationProperties.GetName(select) == "批量星级").SelectedIndex = 5;
            selectors.Single(select => AutomationProperties.GetName(select) == "批量收藏").SelectedIndex = 1;
            Assert.Single(shell.Dialogs.GetVisualDescendants().OfType<TextBox>()).Text = "旅途，夜景";
            Click(shell.Dialogs, "保存");
            await UntilAsync(window, () => imported.All(entry => shell.GetNote(entry).Rating == 4));
            var saved = await prefs.ReadAsync();
            foreach (var entry in imported)
            {
                var note = MobilePhotoBrowserStateStore.GetNote(saved, entry);
                Assert.Equal(4, note.Rating);
                Assert.True(note.Favorite);
                Assert.Equal(new[] { "旅途", "夜景" }, note.Tags);
            }

            shell.OpenActionDrawer();
            Pump(window);
            Click(shell, "删除原片…");
            Pump(window);
            Assert.Equal(0, deleteAttempts);
            Click(shell.Dialogs, "取消");
            Assert.All(imported, entry => Assert.True(File.Exists(entry.SourceUriOrPath)));
            await shell.ToggleSelectionAsync(imported[1]);
            shell.OpenActionDrawer();
            Pump(window);
            Click(shell, "移出图库（不删原片）");
            Pump(window);
            Click(shell.Dialogs, "移出图库");
            await UntilAsync(window, () => shell.VisibleEntries.Count == 1);
            Assert.True(File.Exists(imported[0].SourceUriOrPath));
            Assert.Equal(0, deleteAttempts);

            await shell.ToggleSelectionAsync(imported[1]);
            shell.OpenActionDrawer();
            Pump(window);
            Click(shell, "删除原片…");
            Pump(window);
            Click(shell.Dialogs, "删除原片");
            await UntilAsync(window, () => shell.VisibleEntries.Count == 0);
            Assert.False(File.Exists(imported[1].SourceUriOrPath));
            Assert.True(File.Exists(imported[0].SourceUriOrPath));
            Assert.Equal(1, deleteAttempts);
        }
        finally
        {
            window.Content = null;
            window.Close();
            shell.Dispose();
            await shell.PendingDisposal;
        }
    }

    [AvaloniaFact]
    public async Task GalleryExportProducesRealJpegWithExifAndIccThenClearsPrivateSession()
    {
        var source = await WritePhotoAsync("source.jpg");
        var storage = new Storage { Materialize = entry => entry.SourceUriOrPath };
        var sink = new BatchSink(root);
        var adapter = new GalleryDirectMobileExportAdapter([source], storage, sink, root, new(root));
        string published;
        await using (adapter)
        {
            await adapter.InitializeAsync();
            var folder = adapter.TemporaryWorkspaceRoot;
            Assert.StartsWith(Path.Combine(root, "ephemeral", "direct-export-"), folder);
            Assert.True(Directory.Exists(folder));
            Assert.Equal(1, storage.Materializations);
            var result = Assert.Single(await adapter.StartExportAsync(false));
            Assert.Equal(WMExportItemStatus.Succeeded, result.Status);
            published = Assert.IsType<string>(result.DestinationHandle);
            using var bitmap = SKBitmap.Decode(published);
            Assert.Equal(64, bitmap.Width);
            var bytes = await File.ReadAllBytesAsync(published);
            Assert.True(bytes.AsSpan().IndexOf("M3 Test Camera"u8) >= 0);
            Assert.True(bytes.AsSpan().IndexOf("ICC_PROFILE"u8) >= 0);
        }
        Assert.True(File.Exists(published));
        Assert.True(File.Exists(source.SourceUriOrPath));
        Assert.False(Directory.Exists(adapter.TemporaryWorkspaceRoot));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(root, "ephemeral")));
        Assert.Empty(Directory.EnumerateFiles(root, "manifest.json", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task PreferencesRoundTripWithSourceGeneratedJson()
    {
        if (Environment.GetEnvironmentVariable("LITOGRAPH_REQUIRE_JSON_REFLECTION_OFF") == "1")
            Assert.False(JsonSerializer.IsReflectionEnabledByDefault);
        var saved = new MobileExportPreferencesRecord("Png16", 86, "custom", 5220, "SystemPicker");
        await new MobileExportPreferencesStore(root).WriteAsync(saved);
        Assert.Equal(saved, await new MobileExportPreferencesStore(root).ReadAsync());
    }

    [AvaloniaFact]
    public async Task SheetChangesSettingsPicksFolderCancelsRetriesAndShares()
    {
        var entries = new[] { await WritePhotoAsync("a.jpg"), await WritePhotoAsync("b.jpg") };
        var sink = new BatchSink(root);
        var share = new RecordingShare();
        var storage = new Storage { Materialize = entry => entry.SourceUriOrPath };
        var adapter = new GalleryDirectMobileExportAdapter(entries, storage, sink, root, new(root));
        var back = new WMSystemBackDispatcher();
        using var overlays = new MobileOverlayHost();
        var page = new TextBlock { Text = "图库" };
        var window = Open(new Grid { Children = { page, overlays } }, 820, 840);
        var operation = MobileExportSheet.ShowAsync(overlays, adapter, share, back, null, null);
        try
        {
            await UntilAsync(window, () => Find(overlays, "开始导出 (2 张)")?.IsEffectivelyEnabled == true);
            var sheet = Assert.Single(overlays.GetVisualDescendants().OfType<MobileExportSheet>());
            Assert.Equal(520, sheet.Width);
            Assert.Equal(adapter.Snapshot.Capabilities.CanPng16, ByName(sheet, "PNG 16").IsEnabled);
            Assert.Equal(adapter.Snapshot.Capabilities.CanTiff16, ByName(sheet, "TIFF 16").IsEnabled);
            if (adapter.Snapshot.Capabilities.CanPng16)
            {
                Click(sheet, "PNG 16");
                await WaitForSettings();
                Assert.Equal(WMExportFormat.Png16, adapter.Snapshot.Draft.Format);
            }
            if (adapter.Snapshot.Capabilities.CanTiff16)
            {
                Click(sheet, "TIFF 16");
                await WaitForSettings();
                Assert.Equal(WMExportFormat.Tiff16, adapter.Snapshot.Draft.Format);
                Assert.False(ByName(sheet, "系统相册").IsEnabled);
            }
            Click(sheet, "JPEG");
            await WaitForSettings();
            Assert.Equal(WMExportFormat.Jpeg8, adapter.Snapshot.Draft.Format);
            var slider = Assert.Single(sheet.GetVisualDescendants().OfType<Slider>(), input => AutomationProperties.GetName(input) == "JPEG 品质");
            slider.Value = 84;
            await WaitForSettings();
            Assert.Equal(84, adapter.Snapshot.Draft.Quality);
            Assert.Contains("84%", Labels(sheet));

            Click(sheet, "4K");
            await WaitForSettings();
            Assert.Equal(3840, adapter.Snapshot.Draft.MaximumLongEdge);
            Click(sheet, "1080p");
            await WaitForSettings();
            Assert.Equal(1920, adapter.Snapshot.Draft.MaximumLongEdge);
            Click(sheet, "自定义");
            await WaitForSettings();
            Assert.Equal(-1, adapter.Snapshot.Draft.MaximumLongEdge);
            Assert.Equal(100, Assert.Single(sheet.GetVisualDescendants().OfType<MobileNumericField>()).Step);
            Click(sheet, "原尺寸");
            await WaitForSettings();
            Assert.Null(adapter.Snapshot.Draft.MaximumLongEdge);
            Click(sheet, "指定文件夹");
            await WaitForSettings();
            Assert.Equal(1, sink.Picks);
            Assert.Equal("旅途", adapter.Snapshot.BatchDirectoryName);
            Assert.Contains("目录：旅途", Labels(sheet));

            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            sink.BeforeSave = (_, ct) => { started.TrySetResult(); return Task.Delay(Timeout.Infinite, ct); };
            Click(sheet, "开始导出 (2 张)");
            await started.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await UntilAsync(window, () => Find(sheet, "取消导出")?.IsEffectivelyEnabled == true);
            Assert.Null(Find(sheet, "关闭导出"));
            Assert.True(back.TryDispatch());
            Assert.Equal(1, overlays.Count);
            Click(sheet, "取消导出");
            await UntilAsync(window, () => !adapter.Snapshot.IsBusy && Find(sheet, "开始导出 (2 张)")?.IsEffectivelyEnabled == true);

            sink.BeforeSave = (name, _) => name == "b.jpg" ? Task.FromException(new IOException("提供方磁盘写入失败")) : Task.CompletedTask;
            Click(sheet, "待导出清单（已选 2 / 共 2 张）");
            Click(sheet, "开始导出 (2 张)");
            await UntilAsync(window, () => Find(sheet, "重试失败项 (1)")?.IsEffectivelyEnabled == true);
            Assert.Contains("提供方磁盘写入失败", Labels(sheet));
            Assert.Equal(1, adapter.Snapshot.SucceededCount);
            Assert.Equal(1, adapter.Snapshot.FailedCount);

            sink.BeforeSave = null;
            Click(sheet, "重试失败项 (1)");
            await UntilAsync(window, () => adapter.Snapshot.SucceededCount == 2 && Find(sheet, "系统分享")?.IsEffectivelyEnabled == true);
            Assert.Equal(new[] { "a.jpg", "a.jpg", "b.jpg", "b.jpg" }, sink.Attempts);
            Assert.Null(Find(sheet, "重试失败项 (1)"));
            Click(sheet, "系统分享");
            await UntilAsync(window, () => share.Paths.Count == 2 && ByName(sheet, "完成").IsEffectivelyEnabled);
            Assert.All(share.Paths, path => Assert.True(File.Exists(path)));
            Click(sheet, "完成");
            await operation;
            Assert.True(page.IsAttachedToVisualTree());
            Assert.False(Directory.Exists(adapter.TemporaryWorkspaceRoot));
            Assert.Equal(1, sink.Clears);
        }
        finally
        {
            overlays.Dispose();
            await operation;
            window.Close();
        }

        Task WaitForSettings() => UntilAsync(window, () => Find(overlays, "关闭导出")?.IsEffectivelyEnabled == true);
    }

    [AvaloniaFact]
    public async Task WatermarkAndColorAdaptersApplyPendingEditsAndFilterTheRealWorkspace()
    {
        var sink = new BatchSink(root);
        var entries = new[] { await WritePhotoAsync("a.jpg"), await WritePhotoAsync("b.jpg") };
        var prefs = new MobileExportPreferencesStore(root);
        await using var host = await OpenWorkspaceAsync(WMWorkspaceMode.Template, sink, entries);
        var controller = host.Controller;
        var pending = true;
        var template = new WMCanvas { Name = "水印测试", LayoutSchemaVersion = 2 };
        var edit = WMWorkspaceTemplateEdit.FromCanvas(template);
        await using (var watermark = new WatermarkMobileExportAdapter(host, sink, prefs, () => pending, async () =>
        {
            await controller.CommitTemplateAsync(edit, WMApplyScope.Current);
            pending = false;
            return true;
        }))
        {
            await watermark.InitializeAsync();
            Assert.Equal(MobileExportScenarioKind.Watermark, watermark.Snapshot.Kind);
            Assert.True(watermark.Snapshot.HasUnappliedEdits);
            Assert.True(await watermark.ApplyUnappliedEditsAsync());
            Assert.False(watermark.Snapshot.HasUnappliedEdits);
            Assert.Single(watermark.Snapshot.Items, item => item.HasEffect);
            await watermark.SelectEffectItemsOnlyAsync();
            Assert.Equal(1, watermark.Snapshot.SelectedCount);
            Assert.Equal(WMExportItemStatus.Succeeded, Assert.Single(await watermark.StartExportAsync(false)).Status);
        }

        await using var colorHost = await OpenWorkspaceAsync(WMWorkspaceMode.ColorGrade, sink, entries);
        var colorController = colorHost.Controller;
        var grade = new WMColorRecipe { Name = "色彩测试", Grade = new WMColorGradeSettings { Exposure = 0.4f } };
        await colorController.UpdateColorGradeAsync(grade, createHistoryEntry: false, WMApplyScope.Current);
        var applied = 0;
        await using var color = new ColorGradeMobileExportAdapter(colorHost, sink, prefs, async () =>
        {
            applied++;
            await colorController.CommitColorDraftAsync(WMApplyScope.Current);
            return true;
        });
        await color.InitializeAsync();
        Assert.Equal("仅已调色", color.Snapshot.Capabilities.EffectFilterLabel);
        Assert.True(color.Snapshot.HasUnappliedEdits);
        Assert.True(await color.ApplyUnappliedEditsAsync());
        Assert.Equal(1, applied);
        await color.SelectEffectItemsOnlyAsync();
        Assert.Equal(1, color.Snapshot.SelectedCount);
        Assert.Single(color.Snapshot.Items, item => item.HasEffect);
        Assert.Equal(WMExportItemStatus.Succeeded, Assert.Single(await color.StartExportAsync(false)).Status);
    }

    [AvaloniaFact]
    public async Task CollageAdapterExportsTheCanvasAndTheSelectedDerivedMedia()
    {
        var entries = new[] { await WritePhotoAsync("a.jpg"), await WritePhotoAsync("b.jpg") };
        var sink = new BatchSink(root);
        await using var host = await OpenWorkspaceAsync(WMWorkspaceMode.Collage, sink, entries);
        var prefs = new MobileExportPreferencesStore(root);
        var canvas = new WMCanvas { Name = "海报", LayoutSchemaVersion = 2,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 320, ReferenceHeight = 320 } };
        var canvasCalls = 0;
        await using (var poster = new CollageMobileExportAdapter(host, sink, prefs, () => { canvasCalls++; return canvas; }))
        {
            await poster.InitializeAsync();
            Assert.Equal(canvas.ID, Assert.Single(poster.Snapshot.Items).Id);
            Assert.False(poster.Snapshot.Capabilities.SupportsBatchSelection);
            await poster.UpdateDraftAsync(poster.Snapshot.Draft with { MaximumLongEdge = -1, CustomMaximumLongEdge = 320 });
            var result = Assert.Single(await poster.StartExportAsync(false));
            Assert.Equal(WMExportItemStatus.Succeeded, result.Status);
            Assert.True(File.Exists(result.DestinationHandle));
            Assert.True(canvasCalls > 1);
        }
        var derivedId = await host.Controller.ExecuteCollageAsync();
        await using var strip = new CollageMobileExportAdapter(host, sink, prefs, derivedId);
        await strip.InitializeAsync();
        Assert.Equal(derivedId, Assert.Single(strip.Snapshot.Items).Id);
        var exported = Assert.Single(await strip.StartExportAsync(false));
        Assert.Equal(derivedId, exported.MediaId);
        Assert.Equal(WMExportItemStatus.Succeeded, exported.Status);
    }

    [AvaloniaFact]
    public async Task StarTrailAdapterBuildsTheMasterOnceAndReusesItForAnotherExport()
    {
        var entries = new[] { await WritePhotoAsync("a.jpg"), await WritePhotoAsync("b.jpg") };
        var sink = new BatchSink(root);
        await using var host = await OpenWorkspaceAsync(WMWorkspaceMode.MultiFrame, sink, entries);
        var commits = 0;
        await using var adapter = new StarTrailMobileExportAdapter(host, sink, new(root), async ct =>
        {
            commits++;
            await host.Controller.ExecuteMultiFrameAsync(useOriginalFrames: true, cancellationToken: ct);
        });
        await adapter.InitializeAsync();
        Assert.Equal(MobileExportScenarioKind.StarTrail, adapter.Snapshot.Kind);
        Assert.Equal(1, adapter.Snapshot.SelectedCount);
        Assert.Null(host.Controller.GetGalleryStarTrailMasterId());
        Assert.Equal(WMExportItemStatus.Succeeded, Assert.Single(await adapter.StartExportAsync(false)).Status);
        var master = host.Controller.GetGalleryStarTrailExportMedia().Media!.Artifact.HighPrecision!.FilePath;
        Assert.True(File.Exists(master));
        Assert.Equal(WMExportItemStatus.Succeeded, Assert.Single(await adapter.StartExportAsync(false)).Status);
        Assert.Equal(master, host.Controller.GetGalleryStarTrailExportMedia().Media!.Artifact.HighPrecision!.FilePath);
        Assert.Equal(1, commits);
    }

    private async Task<WMNativeWorkspaceHost> OpenWorkspaceAsync(WMWorkspaceMode mode, BatchSink sink, params MobilePhotoEntry[] photos)
    {
        var host = new WMNativeWorkspaceHost(Path.Combine(root, Guid.NewGuid().ToString("N")), sink);
        try
        {
            var session = await host.Sessions.CreateAsync(new WMWorkspaceCreateRequest(mode, photos.Select(photo => photo.SourceUriOrPath).ToArray()));
            Assert.True(await host.OpenAsync(session));
            return host;
        }
        catch { await host.DisposeAsync(); throw; }
    }

    private static Window Open(Control content, int width = 420, int height = 780)
    {
        var window = new Window { Width = width, Height = height, Content = content };
        window.Show();
        Pump(window);
        return window;
    }

    private static void Pump(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static async Task UntilAsync(Window window, Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            Pump(window);
            if (condition()) return;
            await Task.Delay(10, timeout.Token);
        }
    }

    private static IEnumerable<string?> Labels(Control root) => root.GetVisualDescendants().OfType<TextBlock>()
        .Where(text => text.IsEffectivelyVisible).Select(text => text.Text);
    private static Button? Find(Control root, string name) => root.GetVisualDescendants().OfType<Button>()
        .SingleOrDefault(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);
    private static Button ByName(Control root, string name) => Assert.IsType<Button>(Find(root, name));
    private static void Click(Control root, string name)
    {
        var button = ByName(root, name);
        Assert.True(button.IsEffectivelyEnabled, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private MobilePhotoEntry Photo(string name) => new(name, name, name, Path.Combine(root, name), 0, 1, 1, Path.GetExtension(name), false, null);
    private async Task<MobilePhotoEntry> WritePhotoAsync(string name)
    {
        Directory.CreateDirectory(root);
        var photo = Photo(name);
        var bytes = JpegMetadataHelper.AddExifMetadata(Jpeg(), new WMPhotoMetadata { Make = "M3 Test Camera" }, 64, 48);
        await File.WriteAllBytesAsync(photo.SourceUriOrPath, bytes);
        return photo with { FileSize = bytes.Length };
    }

    private static byte[] Jpeg()
    {
        using var bitmap = new SKBitmap(64, 48);
        bitmap.Erase(SKColors.Coral);
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 92);
        return data.ToArray();
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }



    private sealed class BatchSink(string root) : IMobileBatchExportSink
    {
        private readonly WMLocalExportSink local = new();
        public string? ActiveBatchDirectoryDisplayName { get; private set; }
        public int Picks { get; private set; }
        public int Clears { get; private set; }
        public List<string> Attempts { get; } = [];
        public Func<string, CancellationToken, Task>? BeforeSave { get; set; }

        public Task<bool> PickBatchDirectoryAsync(CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            Picks++;
            ActiveBatchDirectoryDisplayName = "旅途";
            return Task.FromResult(true);
        }

        public void ClearBatchDirectory()
        {
            Clears++;
            ActiveBatchDirectoryDisplayName = null;
        }

        public async Task<string> SaveAsync(string renderedPath, string suggestedFileName, WMExportFormat format,
            WMExportDestinationKind destination, CancellationToken cancellationToken = default)
        {
            Attempts.Add(suggestedFileName);
            if (BeforeSave is { } action) await action(suggestedFileName, cancellationToken);
            return await local.SaveAsync(renderedPath, suggestedFileName, format, WMExportDestinationKind.SystemPicker,
                Path.Combine(root, "published"), cancellationToken);
        }
    }

    private sealed class RecordingShare : IMobileShareService
    {
        public IReadOnlyList<string> Paths { get; private set; } = [];
        public Task<bool> ShareFilesAsync(IReadOnlyList<string> filePaths, CancellationToken ct = default)
        { Paths = filePaths.ToArray(); return Task.FromResult(true); }
    }

    private sealed class RecordingRouter : IMobileStudioRouter
    {
        public string? Action { get; private set; }
        public MobileStudioLaunchContext? Context { get; private set; }
        public Task LaunchCompareAsync(MobilePhotoEntry left, MobilePhotoEntry right, CancellationToken ct = default)
        { Action = "compare"; return Task.CompletedTask; }
        public Task LaunchDirectExportAsync(MobileStudioLaunchContext context, CancellationToken ct = default)
        { Context = context; return Task.CompletedTask; }
        public Task LaunchFeatureAsync(MobileStudioFeature feature, MobileStudioLaunchContext context, CancellationToken ct = default) => Task.CompletedTask;
        public Task LaunchExternalCopyAsync(MobileStudioLaunchContext context, CancellationToken ct = default) => Task.CompletedTask;
        public Task LaunchExifDetailsAsync(MobilePhotoEntry entry, CancellationToken ct = default) => Task.CompletedTask;
        public Task LaunchRatingAndTagsAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct = default) => Task.CompletedTask;
        public Task RemoveFromGalleryAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteOriginalsAsync(IReadOnlyList<MobilePhotoEntry> entries, CancellationToken ct = default) => Task.CompletedTask;
    }
}
