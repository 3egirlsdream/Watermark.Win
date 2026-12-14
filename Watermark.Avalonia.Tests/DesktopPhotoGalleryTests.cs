using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopPhotoGalleryTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("litograph-gallery-").FullName;

    [AvaloniaTheory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    public async Task ReturningFromPhotoEditorRestoresTheGalleryViewport(bool list, bool waterfall, bool fileChanged)
    {
        const int photoCount = 420;
        var folder = Directory.CreateDirectory(Path.Combine(root, "photos"));
        var paths = Enumerable.Range(0, photoCount).Select(i => Path.Combine(folder.FullName, $"photo-{i:000}.png")).ToArray();
        using (var bitmap = new SKBitmap(96, 72))
        using (var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 90))
        {
            var pixels = encoded.ToArray();
            foreach (var path in paths) File.WriteAllBytes(path, pixels);
        }

        var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        await catalog.UpdateAsync(_ => [PhotoGallery.Create("照片") with { Files = paths, AddedOrder = paths }]);
        var window = new PhotoWorkspaceWindow(workingRoot: root) { Width = 1080, Height = 680 };
        window.Show();
        try
        {
            var tabs = Named<TabStrip>(window, "图库");
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var scroller = strip.Scroller;
            var fileList = (FastFileList)scroller.Content!;
            var load = typeof(PhotoWorkspaceWindow).GetField("galleryLoad", BindingFlags.NonPublic | BindingFlags.Instance)!;
            await Until(() => tabs.Items.Count == 2);
            tabs.SelectedIndex = 0;
            await Until(() => strip.VisibleRows.Count == photoCount && load.GetValue(window) is null);

            strip.IsListView = list;
            strip.SetAppearance(new(120, Compact: waterfall));
            window.UpdateLayout();
            var bottom = scroller.Extent.Height - scroller.Viewport.Height;
            Assert.True(bottom > scroller.Viewport.Height);
            scroller.Offset = new Vector(0, Math.Round(bottom * .8));
            FastFileList.Tile? target = null;
            await Until(() =>
            {
                window.UpdateLayout();
                target = fileList.GetVisualDescendants().OfType<FastFileList.Tile>().FirstOrDefault(tile =>
                    tile.Index >= 256 && tile.Opacity > 0 && tile.Bounds.Height > 0 &&
                    tile.TranslatePoint(default, fileList) is { } origin &&
                    origin.Y >= 40 && origin.Y + tile.Bounds.Height <= fileList.Bounds.Height);
                return target is not null;
            });
            var photo = Assert.IsType<FastFileList.Tile>(target);
            var photoId = photo.MediaId;
            Assert.Equal(strip.VisibleRows[photo.Index].Id, photoId);
            var savedY = photo.TranslatePoint(default, fileList)!.Value.Y;
            var savedOffset = scroller.Offset.Y;
            Assert.True(savedOffset > scroller.Viewport.Height);
            var savedWidth = fileList.Viewport.Width;
            var savedRows = strip.VisibleRows;
            var point = photo.TranslatePoint(new Point(photo.Bounds.Width / 2, photo.Bounds.Height / 2), window)!.Value;
            for (var click = 0; click < 2; click++)
            {
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
            }
            var viewer = window.GetVisualDescendants().OfType<DesktopPhotoViewerOverlay>().Single();
            await Until(() => viewer.IsVisible);
            var editFromViewer = viewer.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "photo-viewer-edit-watermark");
            Click(editFromViewer);
            var back = window.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "desktop-titlebar-nav-back");
            await Until(() => back.IsEffectivelyVisible && back.IsEffectivelyEnabled
                && AutomationProperties.GetName(back) == "返回图库" && !tabs.IsEffectivelyVisible);
            window.UpdateLayout();

            scroller.Offset = default;
            Click(Named<Button>(window, "收起素材库"));
            await Until(() => !strip.IsEffectivelyVisible);
            var resize = !list && !waterfall;
            if (resize) window.Width = 920;
            if (fileChanged) File.SetLastWriteTimeUtc(paths[0], File.GetLastWriteTimeUtc(paths[0]).AddMinutes(1));
            Click(back);
            window.UpdateLayout();
            AssertRestored();
            await Until(() => tabs.IsEffectivelyVisible && load.GetValue(window) is null);
            window.UpdateLayout();
            AssertRestored();
            if (fileChanged)
                Assert.NotEqual(savedRows[0].ThumbnailKey, strip.VisibleRows[0].ThumbnailKey);
            else
                Assert.True(ReferenceEquals(savedRows, strip.VisibleRows), "Returning to an unchanged gallery should reuse the visible list.");
            if (resize) Assert.True(fileList.Viewport.Width < savedWidth);

            void AssertRestored()
            {
                if (!resize) Assert.Equal(savedOffset, scroller.Offset.Y, 1);
                var restored = Assert.Single(fileList.GetVisualDescendants().OfType<FastFileList.Tile>(), tile => tile.MediaId == photoId);
                Assert.Equal(savedY, restored.TranslatePoint(default, fileList)!.Value.Y, 1);
                Assert.Contains("current", restored.Classes);
            }
        }
        finally { await CloseGalleryWindowAsync(window); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartupTourOpensGalleryPhotosForWatermarkDesign(bool folderContainsPhoto)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "来源")).FullName;
        var path = Path.Combine(folderContainsPhoto ? folder : root, "底图.png");
        using (var bitmap = new SKBitmap(160, 120))
        using (var png = bitmap.Encode(SKEncodedImageFormat.Png, 90)) File.WriteAllBytes(path, png.ToArray());
        var folderPicks = 0;
        var filePicks = 0;
        var resources = Path.Combine(root, "resources");
        var template = new WMCanvas { Name = "图库水印", LayoutSchemaVersion = 2, Path = path };
        if (folderContainsPhoto)
        {
            WMPosterAssetSlots.EnsurePrimary(template);
            await new WMTemplateStore().SaveAsync(template, Path.Combine(resources, "Templates"));
        }
        var window = new PhotoWorkspaceWindow(workingRoot: root, libraryRoot: resources,
            galleryFolderPicker: () => Task.FromResult(++folderPicks == 1 ? Array.Empty<string>() : [folder]),
            photoPickerFactory: (_, _) => new PathPicker(++filePicks == 1 ? null : path))
            { ShowStartupTour = true };
        window.Show();
        try
        {
            var tour = window.GetVisualDescendants().OfType<DesktopTourOverlay>().Single();
            var primary = tour.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "tour-primary-action");
            Task AtStep(string id) => Until(() => tour.CurrentStepId == id && primary.IsEffectivelyEnabled);
            await AtStep("gallery");
            Click(primary);
            await AtStep("folder");
            Click(primary);
            await Until(() => folderPicks == 1 && primary.IsEffectivelyEnabled);
            Assert.Equal("folder", tour.CurrentStepId);
            Click(Named<Button>(window, "添加来源文件夹"));
            await AtStep("gallery-import");
            if (folderContainsPhoto) await Until(() => AutomationProperties.GetName(primary) == "使用图库照片");
            else
            {
                Click(primary);
                await Until(() => filePicks == 1 && primary.IsEffectivelyEnabled);
                Assert.Equal("gallery-import", tour.CurrentStepId);
            }
            Click(primary);
            await AtStep("watermark");
            Assert.Equal(folderContainsPhoto ? 0 : 2, filePicks);
            var gallery = Assert.Single(await new PhotoGalleryCatalog(Path.Combine(root, "Galleries")).ReadAsync());
            Assert.Equal(folder, Assert.Single(gallery.Folders));
            Assert.Equal(folderContainsPhoto ? Array.Empty<string>() : [path], gallery.Files);
            if (folderContainsPhoto)
            {
                var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
                var menu = strip.CreateMediaCommands!(path).OfType<MenuItem>().Single(item => Equals(item.Header, "设置水印"));
                Click(menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, template.Name)));
                var host = (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
                await Until(() => host.Controller.State.TemplateId == template.ID);
            }
            else Click(primary);
            await AtStep("edit");
            Click(primary);
            await AtStep("design");
            if (folderContainsPhoto)
            {
                var canvas = window.GetVisualDescendants().OfType<TemplateCanvas>().Single(c => c.IsEffectivelyVisible);
                await Until(() => canvas.Editor?.Draft.Name == template.Name);
            }
            Click(primary);
            var palette = window.GetVisualDescendants().OfType<TemplateComponentPalette>().Single();
            await Until(() => !tour.IsActive && palette.IsExpanded);
            Assert.True(File.Exists(path));
        }
        finally { await CloseGalleryWindowAsync(window); }
    }

    [AvaloniaFact]
    public async Task SkippingStartupTourPersistsAcrossLaunches()
    {
        var first = new PhotoWorkspaceWindow(workingRoot: root) { ShowStartupTour = true };
        first.Show();
        try
        {
            var tour = first.GetVisualDescendants().OfType<DesktopTourOverlay>().Single();
            await Until(() => tour.CurrentStepId == "gallery");
            Click(Named<Button>(tour, "跳过引导"));
            Assert.False(tour.IsActive);
        }
        finally { await CloseGalleryWindowAsync(first); }

        var next = new PhotoWorkspaceWindow(workingRoot: root) { ShowStartupTour = true };
        next.Show();
        try
        {
            await Until(() => Named<Button>(next, "新建图库").IsEffectivelyEnabled);
            Assert.False(next.GetVisualDescendants().OfType<DesktopTourOverlay>().Single().IsActive);
        }
        finally { await CloseGalleryWindowAsync(next); }
    }

    [AvaloniaFact]
    public async Task BoxSelectionComparesFirstTwoVisiblePhotosAndWipesWithoutReloading()
    {
        var paths = new[] { "A.png", "B.png", "C.png" }.Select(name => Path.Combine(root, name)).ToArray();
        var colors = new[] { SKColors.Red, SKColors.Blue, SKColors.Green };
        for (var i = 0; i < paths.Length; i++)
        {
            using var sample = new SKBitmap(i == 0 ? 200 : 80, 100);
            sample.Erase(colors[i]);
            using var png = sample.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(paths[i], png.ToArray());
        }
        var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        await catalog.UpdateAsync(_ => [PhotoGallery.Create("对比") with { Files = paths, AddedOrder = paths }]);
        var window = new PhotoWorkspaceWindow(workingRoot: root) { Width = 1200, Height = 780 };
        window.Show();
        PhotoComparisonWindow? comparison = null;
        try
        {
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var host = (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            await Until(() => Named<TabStrip>(window, "图库").Items.Count == 2);
            Named<TabStrip>(window, "图库").SelectedIndex = 0;
            await Until(() => strip.VisibleRows.Count == 3 && strip.CreateMediaCommands!(paths[0]).Count > 0);
            window.UpdateLayout();
            var before = host.Metrics.Snapshot();
            Assert.DoesNotContain(strip.CreateMediaCommands!(paths[0]).OfType<MenuItem>(), m => Equals(m.Header, "对比照片"));

            var first = Named<Button>(strip, "A.png");
            var last = Named<Button>(strip, "C.png");
            var from = first.TranslatePoint(new Point(15, 30), window)!.Value;
            var to = last.TranslatePoint(new Point(25, 65), window)!.Value;
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, MouseButton.Left);
            Assert.Equal(paths, strip.SelectedVisibleRows.Select(row => row.Id));

            // The context tile is third, even when the menu was opened on it.
            last.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
            var menu = last.ContextMenu!;
            var command = menu.ItemsView.OfType<MenuItem>().Single(m => Equals(m.Header, "对比照片"));
            Assert.True(command.IsEnabled);
            Click(command);
            menu.Close();
            await Until(() => window.OwnedWindows.OfType<PhotoComparisonWindow>().Any());
            comparison = window.OwnedWindows.OfType<PhotoComparisonWindow>().Single();
            var left = Named<Image>(comparison, "图 1 · A.png");
            var right = Named<Image>(comparison, "图 2 · B.png");
            await Until(() => left.Source is not null && right.Source is not null);
            Assert.True(comparison.CanMaximize && comparison.CanResize);
            if (OperatingSystem.IsWindows()) Assert.True(Named<Button>(comparison, "最大化窗口").IsEnabled);
            Assert.Empty(host.Controller.State.Media);
            var loaded = host.Metrics.Snapshot();
            Assert.Equal(2, loaded.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode) - before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
            var leftPixels = left.Source;
            var rightPixels = right.Source;
            var stage = (Grid)left.Parent!.Parent!;
            AssertColors(.25, SKColors.Red, .75, SKColors.Blue);
            ClickMode("重叠对比");
            AssertColors(.44, SKColors.Red, .56, SKColors.Blue);
            var grip = Named<Grid>(comparison, "调整照片对比分界线");
            var center = grip.TranslatePoint(new Point(grip.Bounds.Width / 2, grip.Bounds.Height / 2), comparison)!.Value;
            var moved = center + new Vector(stage.Bounds.Width * .25, 0);
            Assert.True(comparison.InputHitTest(center) is Visual hit && hit.GetSelfAndVisualAncestors().Contains(grip),
                $"Divider at {center}, bounds {grip.Bounds}, hit {comparison.InputHitTest(center)}");
            comparison.MouseDown(center, MouseButton.Left);
            comparison.MouseMove(moved, RawInputModifiers.LeftMouseButton);
            comparison.MouseUp(moved, MouseButton.Left);
            Assert.InRange(((global::Avalonia.Media.RectangleGeometry)((Border)left.Parent!).Clip!).Rect.Width / stage.Bounds.Width, .74, .76);
            AssertColors(.56, SKColors.Red, .65, SKColors.Red);
            // B is portrait. Its empty right margin must never reveal photo A.
            Assert.NotEqual(SKColors.Red, Pixel(.90));
            comparison.Width = 920;
            comparison.Height = 580;
            ClickMode("左右分屏");
            AssertColors(.25, SKColors.Red, .75, SKColors.Blue);
            ClickMode("重叠对比");
            AssertColors(.56, SKColors.Red, .65, SKColors.Red);
            Assert.Same(leftPixels, left.Source);
            Assert.Same(rightPixels, right.Source);
            Assert.Equal(loaded.Calls.OrderBy(p => p.Key), host.Metrics.Snapshot().Calls.OrderBy(p => p.Key));

            void ClickMode(string mode)
            {
                Click(comparison.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, mode)));
                comparison.UpdateLayout();
            }
            void AssertColors(double x1, SKColor c1, double x2, SKColor c2)
            {
                Assert.Equal(c1, Pixel(x1));
                Assert.Equal(c2, Pixel(x2));
            }
            SKColor Pixel(double fraction)
            {
                comparison.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                using var target = comparison.CaptureRenderedFrame()!;
                using var stream = new MemoryStream();
                target.Save(stream);
                using var bitmap = SKBitmap.Decode(stream.ToArray());
                var pos = stage.TranslatePoint(new Point(stage.Bounds.Width * fraction, stage.Bounds.Height / 2), comparison)!.Value;
                return bitmap.GetPixel((int)(pos.X * comparison.RenderScaling), (int)(pos.Y * comparison.RenderScaling));
            }
        }
        finally
        {
            comparison?.Close();
            await CloseGalleryWindowAsync(window);
        }
    }

    [Fact]
    public async Task FolderCollectionsDeduplicateImportsAndKeepRemovalsAfterRestart()
    {
        var catalog = new PhotoGalleryCatalog(root);
        var first = Directory.CreateDirectory(Path.Combine(root, "one")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(root, "two")).FullName;
        var a = Path.Combine(first, "same.jpg");
        var b = Path.Combine(second, "same.jpg");
        File.WriteAllBytes(a, []); File.WriteAllBytes(b, []);
        File.WriteAllText(Path.Combine(second, "notes.txt"), "");
        var gallery = PhotoGallery.Create("跨目录") with { Folders = [first, second], Files = [a] };
        await catalog.UpdateAsync(_ => [gallery, PhotoGallery.Create("空图库")]);
        var restored = await new PhotoGalleryCatalog(root).ReadAsync();
        var result = await LastSnapshot(restored[0]);
        Assert.Equal(new[] { a, b }.Order(), result.Files.Select(f => f.Path).Order());
        Assert.Equal(first, result.Files.Single(f => f.Path == a).SourceFolder);
        Assert.True(result.Files.Single(f => f.Path == a).Imported);
        Assert.Equal(second, result.Files.Single(f => f.Path == b).SourceFolder);
        Assert.False(result.Files.Single(f => f.Path == b).Imported);
        Assert.Empty((await LastSnapshot(restored[1])).Files);
        await catalog.UpdateAsync(all => [PhotoGalleryCatalog.RemoveFiles(all[0], [a]), all[1]]);
        Assert.True(File.Exists(a));
        Assert.Equal(b, Assert.Single((await LastSnapshot((await catalog.ReadAsync())[0])).Files).Path);
        var missing = Path.Combine(root, "offline");
        var readded = PhotoGalleryCatalog.AddFiles((await catalog.ReadAsync())[0], [a]);
        var snapshot = await LastSnapshot(readded with { Folders = [.. readded.Folders, missing] });
        Assert.Equal(2, snapshot.Files.Length);
        Assert.Equal(missing, Assert.Single(snapshot.Unavailable));
    }

    [Fact]
    public async Task LocalFoldersLoadSubdirectoriesSamplePreviewsAndExcludeNestedRemovals()
    {
        var pictures = Directory.CreateDirectory(Path.Combine(root, "Pictures")).FullName;
        var dcim = Directory.CreateDirectory(Path.Combine(root, "DCIM")).FullName;
        var siblingPrefix = Directory.CreateDirectory(Path.Combine(root, "DCIM2")).FullName;
        var sony = Directory.CreateDirectory(Path.Combine(dcim, "100MSDCF")).FullName;
        var fuji = Directory.CreateDirectory(Path.Combine(dcim, "101_FUJI", "Day1")).FullName;
        var hiddenDot = Directory.CreateDirectory(Path.Combine(dcim, ".hidden")).FullName;

        var topPhoto = Path.Combine(pictures, "top.jpg");
        var sonyPhoto = Path.Combine(sony, "DSC00001.ARW");
        var fujiPhoto = Path.Combine(fuji, "DSCF0002.JPG");
        var hiddenPhoto = Path.Combine(hiddenDot, "ignored.jpg");
        var appleDouble = Path.Combine(sony, "._DSC00001.ARW");
        var siblingPhoto = Path.Combine(siblingPrefix, "outside.jpg");
        foreach (var path in new[] { topPhoto, sonyPhoto, fujiPhoto, hiddenPhoto, appleDouble, siblingPhoto })
            File.WriteAllBytes(path, []);

        var gallery = PhotoGallery.Create("我的图库") with { Folders = [pictures, dcim] };
        var snapshot = await LastSnapshot(gallery);
        Assert.Empty(snapshot.Unavailable);
        Assert.Equal(new[] { topPhoto, sonyPhoto, fujiPhoto }.Order(), snapshot.Files.Select(f => f.Path).Order());
        Assert.Equal(pictures, snapshot.Files.Single(f => f.Path == topPhoto).SourceFolder);
        Assert.Equal(dcim, snapshot.Files.Single(f => f.Path == sonyPhoto).SourceFolder);
        Assert.Equal(dcim, snapshot.Files.Single(f => f.Path == fujiPhoto).SourceFolder);

        var dcimOnly = PhotoGallery.Create("相机") with { Folders = [dcim] };
        var samples = GalleryFileLoader.SamplePreviewFiles(dcimOnly, 3, offline: false);
        Assert.Equal(new[] { sonyPhoto, fujiPhoto }.Order(), samples.Select(f => f.Path).Order());

        Assert.True(PhotoGalleryCatalog.ContainsFolder(gallery, sony));
        Assert.True(PhotoGalleryCatalog.ContainsFolder(gallery, fuji));
        Assert.False(PhotoGalleryCatalog.ContainsFolder(gallery, siblingPrefix));

        var afterRemoval = PhotoGalleryCatalog.RemoveFiles(gallery, [sonyPhoto]);
        Assert.Contains(sonyPhoto, afterRemoval.Excluded);
        var reloaded = await LastSnapshot(afterRemoval);
        Assert.Equal(new[] { topPhoto, fujiPhoto }.Order(), reloaded.Files.Select(f => f.Path).Order());
    }

    [Fact]
    public async Task VirtualPickerImportSurvivesRestartAndConcurrentGalleryWrites()
    {
        var catalog = new PhotoGalleryCatalog(root);
        var anotherWindow = new PhotoGalleryCatalog(root);
        var opens = 0;
        await using var source = new WMPhotoImportSource("cloud.png", _ =>
        {
            opens++;
            return Task.FromResult<Stream>(new MemoryStream([1, 2, 3]));
        });
        await Task.WhenAll(catalog.ImportAsync("default", [source]),
            anotherWindow.UpdateAsync(all => [.. all, PhotoGallery.Create("旅行")]));
        var restored = await new PhotoGalleryCatalog(root).ReadAsync();
        Assert.Equal(2, restored.Length);
        var file = Assert.Single(restored.Single(g => g.Id == "default").Files);
        Assert.Equal("cloud.png", Path.GetFileName(file));
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(file));
        Assert.Equal(1, opens);
    }

    [Fact]
    public async Task SwitchingLargeFolderCancelsQueuedSnapshots()
    {
        for (int i = 0; i < 530; i++) File.WriteAllBytes(Path.Combine(root, $"{i}.png"), []);
        using var cancellation = new CancellationTokenSource();
        await using var enumerator = GalleryFileLoader.LoadAsync(PhotoGallery.Create("a") with { Folders = [root] }, cancellation.Token)
            .GetAsyncEnumerator();
        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal(256, enumerator.Current.Files.Length);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await enumerator.MoveNextAsync());
    }

    [AvaloniaFact]
    public async Task OpensGalleryOnDemandThenEditsOnlyRequestedOriginalOnce()
    {
        var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        var folder = Directory.CreateDirectory(Path.Combine(root, "photos")).FullName;
        var paths = new[] { Path.Combine(folder, "first.png"), Path.Combine(folder, "second.png") };
        using (var sample = new SKBitmap(48, 24))
        {
            sample.Erase(SKColors.SeaGreen);
            using var png = sample.Encode(SKEncodedImageFormat.Png, 90);
            foreach (var path in paths) File.WriteAllBytes(path, png.ToArray());
        }
        var camera = PhotoGallery.Create("相机") with { Folders = [folder], Files = [paths[0]] };
        var favorites = PhotoGallery.Create("收藏") with { Files = [paths[1]] };
        await catalog.UpdateAsync(_ => [camera, favorites]);
        var window = new PhotoWorkspaceWindow(workingRoot: root) { Width = 1200, Height = 780 };
        window.Show();
        try
        {
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var select = window.GetVisualDescendants().OfType<TabStrip>().Single(c => AutomationProperties.GetName(c) == "图库");
            var host = (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            await Until(() => select.Items.Count == 3);
            window.UpdateLayout();
            Assert.Null(select.SelectedItem);
            var galleryCard = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "打开图库 相机");
            Assert.Empty(Tiles());
            Assert.InRange(strip.Bounds.Width, window.ClientSize.Width - 3, window.ClientSize.Width);
            galleryCard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => Tiles().Length == 2);
            Assert.Empty(host.Controller.State.Media);
            var first = Tiles().Single(b => AutomationProperties.GetName(b) == "first.png");
            first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Empty(host.Controller.State.Media);
            var menu = strip.CreateMediaCommands!(paths[0]);
            var fileActions = menu.OfType<MenuItem>().Single(m => Equals(m.Header, "文件操作"));
            Assert.Contains(fileActions.Items.OfType<MenuItem>(), m => Equals(m.Header, "复制文件路径"));
            Assert.Contains(menu.OfType<MenuItem>(), m => Equals(m.Header, "设置水印"));
            var edit = menu.OfType<MenuItem>().Single(m => Equals(m.Header, "水印编辑"));
            edit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(() => host.Controller.State.Media.Count == 1 && !select.IsEffectivelyVisible);
            window.UpdateLayout();
            Assert.InRange(strip.Bounds.Width, 180, 520);
            Assert.Equal(2, Tiles().Length);
            Assert.Equal(paths[0], Assert.Single(host.Controller.State.Media).OriginalReference);
            var decodes = host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode);
            var back = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "返回图库");
            back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => select.IsEffectivelyVisible && Tiles().Length == 2);
            var again = strip.CreateMediaCommands(paths[0]).OfType<MenuItem>().Single(m => Equals(m.Header, "水印编辑"));
            again.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(() => !select.IsEffectivelyVisible);
            Assert.Single(host.Controller.State.Media);
            Assert.Equal(decodes, host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));

            back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => select.IsEffectivelyVisible && Tiles().Length == 2);
            Click(Quick(OpenContextMenu(paths[0]), "重命名"));
            await Until(() => window.GetVisualDescendants().OfType<GalleryNameDialog>().Any());
            var dialog = window.GetVisualDescendants().OfType<GalleryNameDialog>().Single();
            dialog.GetVisualDescendants().OfType<TextBox>().Single().Text = "旅行 照片.png";
            var accept = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "确定");
            accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => Tiles().Any(b => AutomationProperties.GetName(b) == "旅行 照片.png"));
            var renamed = Path.Combine(folder, "旅行 照片.png");
            Assert.False(File.Exists(paths[0]));
            Assert.Equal(renamed, Assert.Single((await catalog.ReadAsync())[0].Files));
            var duplicate = strip.CreateMediaCommands(renamed).OfType<MenuItem>()
                .Single(m => Equals(m.Header, "文件操作")).Items.OfType<MenuItem>()
                .Single(m => Equals(m.Header, "制作副本"));
            duplicate.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(() => Tiles().Length == 3);
            Assert.True(File.Exists(Path.Combine(folder, "旅行 照片 副本.png")));

            var original = File.ReadAllBytes(paths[1]);
            var contextMenu = OpenContextMenu(paths[1]);
            var commands = contextMenu.ItemsView.OfType<MenuItem>().ToArray();
            if (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows())
                Assert.Contains(commands, m => AutomationProperties.GetAutomationId(m) == "desktop-media-trash");
            Assert.DoesNotContain(commands, m => Equals(m.Header, "从图库移除"));
            var remove = Quick(contextMenu, "移除");
            Assert.Equal("从当前图库移除，保留原始文件", ToolTip.GetTip(remove));
            Click(remove);
            await Until(() => Tiles().Length == 2 && Tiles().All(b => AutomationProperties.GetName(b) != "second.png"));
            Assert.Equal(original, File.ReadAllBytes(paths[1]));
            var restored = await catalog.ReadAsync();
            Assert.Contains(paths[1], restored.Single(g => g.Id == camera.Id).Excluded);
            Assert.Equal(paths[1], Assert.Single((await LastSnapshot(restored.Single(g => g.Id == favorites.Id))).Files).Path);

            ContextMenu OpenContextMenu(string path)
            {
                var open = Tiles().Single(b => AutomationProperties.GetName(b) == Path.GetFileName(path));
                open.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
                return open.ContextMenu!;
            }
            Button Quick(ContextMenu context, string name)
            {
                var quick = context.ItemsView.OfType<MenuItem>().First();
                quick.ApplyTemplate();
                var buttons = quick.GetVisualDescendants().OfType<Button>().ToArray();
                var primary = OperatingSystem.IsMacOS() ? "快速查看" : "打开";
                Assert.Equal(new[] { primary, "复制", "重命名", "移除" }, buttons.Select(AutomationProperties.GetName));
                Assert.All(buttons, b => Assert.DoesNotContain("danger", b.Classes));
                return buttons.Single(b => AutomationProperties.GetName(b) == name);
            }
            Button[] Tiles() => strip.GetVisualDescendants().OfType<Button>()
                .Where(b => AutomationProperties.GetAutomationId(b) == "desktop-media-open").ToArray();
        }
        finally { window.Close(); await Until(() => !window.IsVisible); }
    }

    [AvaloniaFact]
    public async Task TrashQuickActionConfirmsSelectionAndOnlyForgetsRecycledOriginals()
    {
        var files = new[] { "one.png", "two.png", "three.png", "unchecked.png" }.Select(name => Path.Combine(root, name)).ToArray();
        using (var image = new SKBitmap(8, 8))
        using (var png = image.Encode(SKEncodedImageFormat.Png, 90))
            foreach (var path in files) File.WriteAllBytes(path, png.ToArray());

        var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        var gallery = PhotoGalleryCatalog.AddFiles(PhotoGallery.Create("原图"), files);
        var other = PhotoGalleryCatalog.AddFiles(PhotoGallery.Create("另一图库"), files);
        await catalog.UpdateAsync(_ => [gallery, other]);
        var trash = Directory.CreateDirectory(Path.Combine(root, "trash")).FullName;
        var window = new PhotoWorkspaceWindow(workingRoot: root)
        {
            MoveOriginalToTrash = path =>
            {
                if (path == files[1]) throw new IOException("测试文件正在使用");
                File.Move(path, Path.Combine(trash, Path.GetFileName(path)));
            }
        };
        window.Show();
        try
        {
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var tabs = Named<TabStrip>(window, "图库");
            await Until(() => tabs.Items.Count == 3);
            tabs.SelectedIndex = 0;
            await Until(() => strip.VisibleRows.Count == files.Length);
            window.UpdateLayout();
            var quick = OpenQuickActions(files[0]);
            Assert.DoesNotContain("danger", Named<Button>(quick, "移除").Classes);
            var trashItem = TrashItem(files[0]);
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS()) { Assert.Null(trashItem); return; }
            Assert.NotNull(trashItem);
            Assert.Contains("menu-danger", trashItem!.Classes);
            Assert.Equal($"移到{GalleryFileActions.TrashName}", trashItem.Header);
            Assert.Equal($"将原始文件移到{GalleryFileActions.TrashName}", ToolTip.GetTip(trashItem));
            Click(trashItem);
            var dialog = await Confirmation("one.png");
            Click(Named<Button>(dialog, "取消"));
            await Until(() => !dialog.IsOpen);
            Assert.All(files, path => Assert.True(File.Exists(path)));
            Assert.Empty(Directory.EnumerateFiles(trash));

            foreach (var path in files.Take(3))
                Tile(path).Check.IsChecked = true;
            quick = OpenQuickActions(files[3]);
            Assert.True(Named<Button>(quick, "全部移除").IsEnabled);
            var deleteAll = TrashItem(files[3]);
            Assert.NotNull(deleteAll);
            Assert.Contains("menu-danger", deleteAll!.Classes);
            Assert.Equal($"移到{GalleryFileActions.TrashName}（3 项）", deleteAll.Header);
            Click(deleteAll);
            Click(Named<Button>(await Confirmation("3 个原始文件"), "确定"));
            await Until(() => strip.VisibleRows.Count == 2);
            foreach (var path in new[] { files[0], files[2] })
            {
                Assert.True(File.Exists(Path.Combine(trash, Path.GetFileName(path))));
                Assert.False(File.Exists(path));
            }
            var remaining = new[] { files[1], files[3] };
            Assert.All(remaining, path => Assert.True(File.Exists(path)));
            foreach (var saved in await catalog.ReadAsync())
            {
                Assert.Equal(remaining, saved.Files);
                Assert.Equal(remaining, saved.AddedOrder);
            }
            foreach (var path in remaining) Tile(path).Check.IsChecked = true;
            Click(Named<Button>(OpenQuickActions(files[1]), "全部移除"));
            await Until(() => strip.VisibleRows.Count == 0);
            Assert.All(remaining, path => Assert.True(File.Exists(path)));
            Assert.Equal(remaining, (await catalog.ReadAsync()).Single(g => g.Id == other.Id).Files);

            MenuItem? TrashItem(string path) => strip.CreateMediaCommands!(path).OfType<MenuItem>()
                .SingleOrDefault(m => AutomationProperties.GetAutomationId(m) == "desktop-media-trash");

            FastFileList.Tile Tile(string path) => Assert.IsType<FastFileList.Tile>(Named<Button>(strip, Path.GetFileName(path)));
            MenuItem OpenQuickActions(string path)
            {
                var tile = Tile(path);
                tile.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
                var quick = tile.ContextMenu!.ItemsView.OfType<MenuItem>().First();
                quick.ApplyTemplate();
                return quick;
            }
            async Task<DesktopConfirmDialog> Confirmation(string expected)
            {
                await Until(() => window.GetVisualDescendants().OfType<DesktopConfirmDialog>().Any(d => d.IsOpen));
                window.UpdateLayout();
                var confirm = window.GetVisualDescendants().OfType<DesktopConfirmDialog>().Single(d => d.IsOpen);
                Assert.Contains(confirm.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains(expected) == true);
                return confirm;
            }
        }
        finally { await CloseGalleryWindowAsync(window); }
    }

    [AvaloniaFact]
    public async Task ManagerEditsAnotherGalleryAndTracksBothSourcesInGridAndList()
    {
        var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        var folder = Directory.CreateDirectory(Path.Combine(root, "旅行原片")).FullName;
        var path = Path.Combine(folder, "photo.png");
        using (var image = new SKBitmap(16, 16))
        using (var png = image.Encode(SKEncodedImageFormat.Png, 90))
            File.WriteAllBytes(path, png.ToArray());
        var first = PhotoGallery.Create("工作");
        var second = PhotoGallery.Create("旅行") with { Folders = [folder] };
        await catalog.UpdateAsync(_ => [first, second]);
        var window = new PhotoWorkspaceWindow(workingRoot: root, photoPickerFactory: (_, _) => new PathPicker(path));
        window.Show();
        try
        {
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var switcher = Named<TabStrip>(window, "图库");
            await Until(() => switcher.Items.Count == 3);
            switcher.SelectedIndex = 0;
            Click(OpenFileMenuItem(window, "管理图库"));
            var manager = Overlay(window);
            var galleryList = Named<ListBox>(manager, "图库列表");
            galleryList.SelectedIndex = 1;
            var imports = Named<ListBox>(manager, "单独导入的图片");
            Assert.Empty(imports.Items);
            Click(Named<Button>(manager, "导入图片"));
            await Until(() => imports.Items.Count == 1);
            Assert.Equal(path, imports.Items[0]);
            Assert.Equal(first.Id, Assert.IsType<GalleryTab>(switcher.SelectedItem).Id);
            Click(Named<Button>(manager, "打开图库"));
            await Until(() => switcher.SelectedIndex == 1 && Tiles().Length == 1);
            foreach (var list in new[] { false, true })
            {
                strip.IsListView = list;
                window.UpdateLayout();
                var tile = Assert.Single(Tiles());
                Assert.Contains(folder, AutomationProperties.GetHelpText(tile));
                Assert.Contains(path, AutomationProperties.GetHelpText(tile));
                var row = Assert.IsType<FastFileList.Tile>(tile);
                Assert.Equal("文件夹 + 导入", row.SourceText);
                Assert.True(row.ShowsSourceBadge(grid: !list));
            }

            var command = strip.CreateMediaCommands!(path).OfType<MenuItem>()
                .Single(m => Equals(m.Header, "文件操作")).Items.OfType<MenuItem>()
                .Single(m => Equals(m.Header, "查看图库来源…"));
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            manager = Overlay(window);
            imports = Named<ListBox>(manager, "单独导入的图片");
            Assert.Equal(folder, Named<ListBox>(manager, "来源文件夹").SelectedItem);
            Assert.Equal(path, imports.SelectedItem);
            Click(Named<Button>(manager, "移除导入记录"));
            await Until(() => imports.Items.Count == 0);
            Click(Named<Button>(manager, "完成"));
            await Until(() => Tiles().Any(b => AutomationProperties.GetHelpText(b)?.Contains("来源文件夹") == true &&
                !AutomationProperties.GetHelpText(b)!.Contains("导入图片")));
            Assert.True(File.Exists(path));
            var restored = await new PhotoGalleryCatalog(Path.Combine(root, "Galleries")).ReadAsync();
            Assert.Empty(restored.Single(g => g.Id == first.Id).Files);
            var remaining = Assert.Single((await LastSnapshot(restored.Single(g => g.Id == second.Id))).Files);
            Assert.Equal(folder, remaining.SourceFolder);
            Assert.False(remaining.Imported);

            Button[] Tiles() => strip.GetVisualDescendants().OfType<Button>()
                .Where(b => AutomationProperties.GetAutomationId(b) == "desktop-media-open").ToArray();
        }
        finally { await CloseGalleryWindowAsync(window); }
    }

    [AvaloniaFact]
    public async Task OverviewImportRequiresDestinationAndManagerCanRemoveOnlyTheFolder()
    {
        var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        var folder = Directory.CreateDirectory(Path.Combine(root, "相机")).FullName;
        var path = Path.Combine(folder, "local.jpg");
        File.WriteAllBytes(path, []);
        var a = PhotoGallery.Create("甲");
        var b = PhotoGallery.Create("乙") with { Folders = [folder] };
        await catalog.UpdateAsync(_ => [a, b]);
        var window = new PhotoWorkspaceWindow(workingRoot: root, photoPickerFactory: (_, _) => new PathPicker(path));
        window.Show();
        try
        {
            var switcher = Named<TabStrip>(window, "图库");
            await Until(() => switcher.Items.Count == 3);
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            Click(strip.ImportButton);
            var chooser = window.GetVisualDescendants().OfType<GalleryDestinationDialog>().Single();
            Assert.Null(Named<NativeSelect>(chooser, "目标图库").SelectedItem);
            Click(Named<Button>(chooser, "取消"));
            await Until(() => !window.GetVisualDescendants().OfType<GalleryDestinationDialog>().Any());
            Assert.All(await catalog.ReadAsync(), g => Assert.Empty(g.Files));
            Click(strip.ImportButton);
            chooser = window.GetVisualDescendants().OfType<GalleryDestinationDialog>().Single();
            Named<NativeSelect>(chooser, "目标图库").SelectedIndex = 1;
            Click(Named<Button>(chooser, "选择"));
            await Until(() => switcher.SelectedIndex == 1);
            Click(OpenFileMenuItem(window, "管理图库"));
            var manager = Overlay(window);
            var folders = Named<ListBox>(manager, "来源文件夹");
            folders.SelectedIndex = 0;
            Click(Named<Button>(manager, "移除文件夹"));
            await Until(() => folders.Items.Count == 0);
            var restored = await catalog.ReadAsync();
            Assert.Empty(restored[0].Files);
            var file = Assert.Single((await LastSnapshot(restored[1])).Files);
            Assert.True(file.Imported);
            Assert.Null(file.SourceFolder);
            Assert.Equal(path, file.Path);

            // Deleting a different gallery keeps the currently open gallery and its file.
            Named<ListBox>(manager, "图库列表").SelectedIndex = 0;
            Click(Named<Button>(manager, "删除图库"));
            window.UpdateLayout();
            var confirmation = manager.GetVisualDescendants().OfType<DesktopConfirmDialog>().Single();
            Click(Named<Button>(confirmation, "确定"));
            await Until(() => switcher.Items.Count == 2);
            Assert.Equal(b.Id, Assert.IsType<GalleryTab>(switcher.SelectedItem).Id);
            Click(Named<Button>(manager, "完成"));
            Assert.True(File.Exists(path));
        }
        finally { await CloseGalleryWindowAsync(window); }
    }

    [AvaloniaFact]
    public async Task CompactTagsKeepAddNextToLastGalleryAndRefreshTheCurrentView()
    {
        var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        var folder = Directory.CreateDirectory(Path.Combine(root, "photos")).FullName;
        var gallery = PhotoGallery.Create("旅行") with { Folders = [folder] };
        await catalog.UpdateAsync(_ => [gallery]);
        var window = new PhotoWorkspaceWindow(workingRoot: root);
        window.Show();
        try
        {
            var tabs = Named<TabStrip>(window, "图库");
            var refresh = Named<Button>(window, "刷新");
            var add = Named<Button>(window, "新建图库");
            await Until(() => refresh.IsEffectivelyEnabled && tabs.Items.Count == 2);

            await catalog.UpdateAsync(all => [.. all, PhotoGallery.Create("工作")]);
            Click(refresh);
            await Until(() => tabs.Items.Count == 3);
            Assert.Null(tabs.SelectedItem);

            tabs.SelectedIndex = 0;
            await Until(() => !Named<Button>(window, "打开图库 旅行").IsEffectivelyVisible && tabs.IsEffectivelyVisible);
            AssertTagLayout();
            using var bitmap = new SKBitmap(8, 8);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 90);
            File.WriteAllBytes(Path.Combine(folder, "new.png"), png.ToArray());
            Click(refresh);
            await Until(() => window.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "new.png"));
            Assert.Equal(gallery.Id, Assert.IsType<GalleryTab>(tabs.SelectedItem).Id);
            Assert.True(tabs.IsEffectivelyVisible);
            AssertTagLayout();

            void AssertTagLayout()
            {
                window.UpdateLayout();
                var last = Assert.IsType<TabStripItem>(tabs.ContainerFromIndex(tabs.Items.Count - 1));
                var lastRight = last.TranslatePoint(new Point(last.Bounds.Width, 0), window)!.Value.X;
                var addLeft = add.TranslatePoint(default, window)!.Value.X;
                Assert.InRange(addLeft - lastRight, 0, 6);
                Assert.Equal(24, last.Bounds.Height);
                var row = tabs.GetVisualAncestors().OfType<Border>().First();
                Assert.InRange(row.Bounds.Height, 24, 32);
            }
        }
        finally { await CloseGalleryWindowAsync(window); }
    }

    [AvaloniaFact]
    public async Task OverflowTabsScrollAndSwitchFilesWhileTheAddButtonStaysPinned()
    {
        var path = Path.Combine(root, "last.png");
        using (var bitmap = new SKBitmap(8, 8))
        using (var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 90)) File.WriteAllBytes(path, encoded.ToArray());
        var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        var galleries = Enumerable.Range(1, 24).Select(i => PhotoGallery.Create($"旅行相册 {i:00}")).ToArray();
        galleries[^1] = galleries[^1] with { Files = [path] };
        await catalog.UpdateAsync(_ => galleries);
        var window = new PhotoWorkspaceWindow(workingRoot: root) { Width = 900 };
        window.Show();
        try
        {
            var tabs = Named<TabStrip>(window, "图库");
            var add = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "gallery-add-tab");
            var load = typeof(PhotoWorkspaceWindow).GetField("galleryLoad", BindingFlags.NonPublic | BindingFlags.Instance)!;
            await Until(() => tabs.Items.Count == galleries.Length + 1);
            // Open the first gallery so the gallery tab toolbar is visible (home overview hides the tab bar).
            tabs.SelectedIndex = 0;
            await Until(() => tabs.IsEffectivelyVisible && tabs.IsEffectivelyEnabled && load.GetValue(window) is null && tabs.GetVisualDescendants().OfType<ScrollViewer>().Any());
            var scroll = tabs.GetVisualDescendants().OfType<ScrollViewer>().Single();
            await Until(() => scroll.Extent.Width > scroll.Viewport.Width);
            window.UpdateLayout();
            var addX = add.TranslatePoint(default, window)!.Value.X;
            var import = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "gallery-import");
            Assert.True(addX + add.Bounds.Width <= import.TranslatePoint(default, window)!.Value.X);
            scroll.Offset = new Vector(scroll.Extent.Width, 0);
            window.UpdateLayout();
            var last = Assert.IsType<TabStripItem>(tabs.ContainerFromIndex(galleries.Length - 1));
            Assert.True(scroll.Offset.X > 0);
            var center = last.TranslatePoint(new Point(last.Bounds.Width / 2, last.Bounds.Height / 2), window)!.Value;
            var favorites = Assert.IsType<TabStripItem>(tabs.ContainerFromIndex(galleries.Length));
            var lastRight = favorites.TranslatePoint(new Point(favorites.Bounds.Width, 0), window)!.Value.X;
            Assert.InRange(addX - lastRight, 0, 6);
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            await Until(() => tabs.SelectedIndex == galleries.Length - 1 && window.GetVisualDescendants().OfType<Button>()
                .Any(b => AutomationProperties.GetName(b) == "last.png"));
            Assert.Equal(addX, add.TranslatePoint(default, window)!.Value.X);
            Assert.True(scroll.Offset.X > 0);

            tabs.SelectedIndex = 0;
            await Until(() => scroll.Offset.X < 1);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "last.png");
            Click(add);
            var dialog = window.GetVisualDescendants().OfType<GalleryNameDialog>().Single(d => d.IsOpen);
            Named<TextBox>(dialog, "名称").Text = "新相册";
            Click(Named<Button>(dialog, "确定"));
            await Until(() => tabs.SelectedIndex == galleries.Length && scroll.Offset.X > 0);
            window.UpdateLayout();
            var selected = tabs.ContainerFromIndex(tabs.SelectedIndex)!;
            var rightEdge = selected.TranslatePoint(new Point(selected.Bounds.Width, 0), scroll)!.Value.X;
            Assert.InRange(rightEdge, 1, scroll.Bounds.Width + 1);

        }
        finally { await CloseGalleryWindowAsync(window); }
    }

    [AvaloniaFact]
    public async Task CreateGallerySavesNameAndOnlyConfirmedFolders()
    {
        var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        var first = Directory.CreateDirectory(Path.Combine(root, "旅行")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(root, "相机")).FullName;
        var photo = Path.Combine(second, "湖边.png");
        using (var bitmap = new SKBitmap(8, 8))
        using (var png = bitmap.Encode(SKEncodedImageFormat.Png, 90)) File.WriteAllBytes(photo, png.ToArray());
        var window = new PhotoWorkspaceWindow(workingRoot: root,
            galleryFolderPicker: () => Task.FromResult(new[] { first, second, second + Path.DirectorySeparatorChar }));
        window.Show();
        try
        {
            var tabs = Named<TabStrip>(window, "图库");
            var add = Named<Button>(window, "新建图库");
            await Until(() => add.IsEffectivelyEnabled && tabs.Items.Count == 2);
            Click(add);
            var dialog = window.GetVisualDescendants().OfType<GalleryNameDialog>().Single();
            Click(Named<Button>(dialog, "添加文件夹"));
            Assert.Equal(2, Named<ListBox>(dialog, "来源文件夹").Items.Count);
            Assert.False(Named<Button>(dialog, "确定").IsEnabled);
            window.UpdateLayout();
            Click(Named<Button>(dialog, "关闭"));
            await Until(() => !window.GetVisualDescendants().OfType<GalleryNameDialog>().Any());
            Assert.Empty(Assert.Single(await catalog.ReadAsync()).Folders);

            Click(add);
            dialog = window.GetVisualDescendants().OfType<GalleryNameDialog>().Single();
            var folders = Named<ListBox>(dialog, "来源文件夹");
            Assert.Empty(folders.Items);
            Named<TextBox>(dialog, "名称").Text = "  周末  ";
            Click(Named<Button>(dialog, "添加文件夹"));
            Click(Named<Button>(dialog, "添加文件夹"));
            Assert.Equal(new[] { first, second }, folders.Items.Cast<string>());
            folders.SelectedIndex = 0;
            Click(Named<Button>(dialog, "移除文件夹"));
            Click(Named<Button>(dialog, "确定"));
            await Until(() => tabs.SelectedItem?.ToString() == "周末" && window.GetVisualDescendants().OfType<Button>()
                .Any(b => AutomationProperties.GetName(b) == "湖边.png"));
            var created = (await catalog.ReadAsync()).Single(g => g.Name == "周末");
            Assert.Equal(second, Assert.Single(created.Folders));
            Assert.Empty(created.Files);
        }
        finally { await CloseGalleryWindowAsync(window); }
    }

    [AvaloniaFact]
    public async Task ToolbarImportsIntoTheActiveEmptyGalleryAndStaysInTheBrowser()
    {
        var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        await catalog.UpdateAsync(_ => [PhotoGallery.Create("甲"), PhotoGallery.Create("乙")]);
        var path = Path.Combine(root, "imported.png");
        using (var bitmap = new SKBitmap(8, 8))
        using (var png = bitmap.Encode(SKEncodedImageFormat.Png, 90)) File.WriteAllBytes(path, png.ToArray());
        var window = new PhotoWorkspaceWindow(workingRoot: root, photoPickerFactory: (_, _) => new PathPicker(path));
        window.Show();
        try
        {
            var tabs = Named<TabStrip>(window, "图库");
            var import = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "gallery-import");
            await Until(() => tabs.Items.Count == 3);
            Assert.Equal("导入图片", AutomationProperties.GetName(import));
            Assert.False(import.IsEffectivelyEnabled);
            tabs.SelectedIndex = 1;
            await Until(() => import.IsEffectivelyEnabled);
            Click(import);
            await Until(() => window.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "imported.png"));
            Assert.True(tabs.IsEffectivelyVisible);
            Assert.Equal(1, tabs.SelectedIndex);
            var saved = await catalog.ReadAsync();
            Assert.Empty(saved[0].Files);
            Assert.Equal(path, Assert.Single(saved[1].Files));
        }
        finally { await CloseGalleryWindowAsync(window); }
    }

    [AvaloniaFact]
    public async Task ManagerCreatesAndRenamesWithoutOpeningAnyGallery()
    {
        var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        await catalog.UpdateAsync(_ => []);
        var window = new PhotoWorkspaceWindow(workingRoot: root);
        window.Show();
        try
        {
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(),
                b => AutomationProperties.GetName(b) == "管理图库");
            var manage = OpenFileMenuItem(window, "管理图库");
            await Until(() => manage.IsEffectivelyEnabled);
            Click(manage);
            var manager = Overlay(window);
            var list = Named<ListBox>(manager, "图库列表");
            Assert.Empty(list.Items);
            Click(Named<Button>(manager, "新建图库"));
            SaveName("旅行");
            await Until(() => list.SelectedItem?.ToString() == "旅行");
            Click(Named<Button>(manager, "重命名"));
            SaveName("冬季旅行");
            await Until(() => list.SelectedItem?.ToString() == "冬季旅行");
            Assert.Null(Named<TabStrip>(window, "图库").SelectedItem);
            Assert.Equal("冬季旅行", Assert.Single(await catalog.ReadAsync()).Name);
            Click(Named<Button>(manager, "完成"));

            await Until(() => !manager.IsEffectivelyVisible);
            Click(window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "gallery-add-tab"));
            SaveName("工作");
            await Until(() => Named<TabStrip>(window, "图库").SelectedItem?.ToString() == "工作");
            Assert.Equal(new[] { "冬季旅行", "工作" }, (await catalog.ReadAsync()).Select(g => g.Name));

            void SaveName(string value)
            {
                window.UpdateLayout();
                var name = window.GetVisualDescendants().OfType<GalleryNameDialog>().Single(d => d.IsOpen);
                Named<TextBox>(name, "名称").Text = value;
                Click(Named<Button>(name, "确定"));
            }
        }
        finally { await CloseGalleryWindowAsync(window); }
    }

    [AvaloniaFact]
    public async Task EditingAGalleryKeepsStreamOnlyImportsAndReusesTheirWorkspaceMedia()
    {
        var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        var first = Path.Combine(root, "first.png");
        var cloudFile = Path.Combine(root, "cloud.png");
        using (var bitmap = new SKBitmap(24, 24))
        using (var png = bitmap.Encode(SKEncodedImageFormat.Png, 90))
        {
            File.WriteAllBytes(first, png.ToArray());
            File.WriteAllBytes(cloudFile, png.ToArray());
        }
        await catalog.UpdateAsync(_ => [PhotoGallery.Create("相机") with { Files = [first] }]);
        var picker = new PathPicker(cloudFile, virtualFile: true);
        var window = new PhotoWorkspaceWindow(workingRoot: root, photoPickerFactory: (_, _) => picker);
        window.Show();
        try
        {
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var select = Named<TabStrip>(window, "图库");
            await Until(() => select.Items.Count == 2);
            select.SelectedIndex = 0;
            await Until(() => strip.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "first.png"));
            var edit = strip.CreateMediaCommands!(first).OfType<MenuItem>().Single(m => Equals(m.Header, "水印编辑"));
            edit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(() => !select.IsEffectivelyVisible && strip.IsEffectivelyEnabled);
            Click(strip.ImportButton);
            await Until(() => strip.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "cloud.png"));
            var saved = (await catalog.ReadAsync())[0];
            var managed = Assert.Single(saved.Files, f => Path.GetFileName(f) == "cloud.png");
            Assert.NotEqual(cloudFile, managed);
            Assert.Equal(await File.ReadAllBytesAsync(cloudFile), await File.ReadAllBytesAsync(managed));
            Assert.Equal(1, picker.Opens);
            var host = (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            var decodes = host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode);
            Click(Named<Button>(strip, "cloud.png"));
            await Until(() => host.Controller.State.Media.Single(m => m.Id == host.Controller.State.CurrentMediaId).DisplayName == "cloud.png");
            Assert.Equal(2, host.Controller.State.Media.Count);
            Assert.Equal(decodes, host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
        }
        finally { await CloseGalleryWindowAsync(window); }
    }

    [Fact]
    public async Task FinalBatchIncludesSourcesDiscoveredAfterAnEntireBatchOfImports()
    {
        var paths = Enumerable.Range(0, 256).Select(i => Path.Combine(root, $"{i}.png")).ToArray();
        foreach (var path in paths) File.WriteAllBytes(path, []);
        var gallery = PhotoGallery.Create("导入重叠") with { Files = paths, Folders = [root] };
        var snapshots = new List<GallerySnapshot>();
        await foreach (var snapshot in GalleryFileLoader.LoadAsync(gallery)) snapshots.Add(snapshot);
        Assert.Equal(paths.Length, snapshots[0].Files.Length);
        Assert.All(snapshots[0].Files, f => Assert.Null(f.SourceFolder));
        Assert.Equal(paths.Length, snapshots[^1].Files.Length);
        Assert.All(snapshots[^1].Files, f => { Assert.True(f.Imported); Assert.Equal(root, f.SourceFolder); });
    }

    [AvaloniaFact]
    public async Task GalleryTabContextMenuOpensManagerForTargetAndOneClickDetachReleasesAllResources()
    {
        var galleriesRoot = Path.Combine(root, "Galleries");
        var catalog = new PhotoGalleryCatalog(galleriesRoot);
        var folderA = Directory.CreateDirectory(Path.Combine(root, "album-a")).FullName;
        var folderB = Directory.CreateDirectory(Path.Combine(root, "album-b")).FullName;
        var fileA = Path.Combine(folderA, "a.png");
        var fileB = Path.Combine(folderB, "b.png");
        var cloudSource = Path.Combine(root, "cloud-import.png");
        using (var bitmap = new SKBitmap(32, 24))
        {
            bitmap.Erase(SKColors.SteelBlue);
            using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 90);
            var bytes = encoded.ToArray();
            File.WriteAllBytes(fileA, bytes);
            File.WriteAllBytes(fileB, bytes);
            File.WriteAllBytes(cloudSource, bytes);
        }

        var galleryA = PhotoGallery.Create("旅行相册") with { Folders = [folderA] };
        var galleryB = PhotoGallery.Create("工作相册") with { Folders = [folderB] };
        await catalog.UpdateAsync(_ => [galleryA, galleryB]);
        await using var virtualSource = new WMPhotoImportSource("cloud.png", _ => Task.FromResult<Stream>(File.OpenRead(cloudSource)));
        var (_, importedPaths) = await catalog.ImportAsync(galleryA.Id, [virtualSource]);
        var managedImport = Assert.Single(importedPaths);
        Assert.True(File.Exists(managedImport));

        var window = new PhotoWorkspaceWindow(workingRoot: root);
        window.Show();
        try
        {
            var tabs = Named<TabStrip>(window, "图库");
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var host = (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            var thumbCache = (NativePreviewBitmapCache)typeof(PhotoWorkspaceWindow).GetField("galleryThumbnails", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            var metadataCache = (GalleryMetadataIndex)typeof(PhotoWorkspaceWindow).GetField("photoMetadata", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;

            await Until(() => tabs.Items.Count == 3);
            tabs.SelectedIndex = 0;
            await Until(() => tabs.IsEffectivelyVisible && tabs.ContainerFromIndex(1) is TabStripItem && thumbCache.Count >= 2);

            // Right-clicking an inactive tab opens its context menu without switching the active tab,
            // and clicking "编辑" opens the gallery maintenance dialog pre-selected to that gallery.
            var tabB = Assert.IsType<TabStripItem>(tabs.ContainerFromIndex(1));
            var menuB = OpenTabMenu(tabB);
            Assert.Equal(new[] { "编辑", "一键解除图库" }, menuB.ItemsView.OfType<MenuItem>().Select(m => m.Header as string));
            Assert.Equal(0, tabs.SelectedIndex);
            Click(menuB.ItemsView.OfType<MenuItem>().Single(m => Equals(m.Header, "编辑")));
            await Until(() => window.GetVisualDescendants().OfType<Control>().Any(c => AutomationProperties.GetAutomationId(c) == "gallery-manager-overlay"));
            var manager = Overlay(window);
            var list = Named<ListBox>(manager, "图库列表");
            Assert.Equal(galleryB.Id, Assert.IsType<PhotoGallery>(list.SelectedItem).Id);
            Click(Named<Button>(manager, "完成"));
            await Until(() => !window.GetVisualDescendants().OfType<Control>().Any(c => AutomationProperties.GetAutomationId(c) == "gallery-manager-overlay"));

            // Load metadata and import a photo from gallery A into the watermark workspace, then return to gallery.
            strip.CreateMediaCommands!(fileA).OfType<MenuItem>().Single(m => Equals(m.Header, "详细信息")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(() => metadataCache.Count > 0);
            strip.CreateMediaCommands!(fileA).OfType<MenuItem>().Single(m => Equals(m.Header, "水印编辑")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Until(() => host.Controller.State.Media.Count == 1 && !tabs.IsEffectivelyVisible);
            Click(Named<Button>(window, "返回图库"));
            await Until(() => tabs.IsEffectivelyVisible && thumbCache.Count > 0);

            // One-click detach on active gallery A immediately removes it and frees every resource.
            var tabA = Assert.IsType<TabStripItem>(tabs.ContainerFromIndex(0));
            var menuA = OpenTabMenu(tabA);
            Click(menuA.ItemsView.OfType<MenuItem>().Single(m => Equals(m.Header, "一键解除图库")));
            await Until(() => tabs.Items.Count == 2 && host.Controller.State.Media.Count == 0);
            window.UpdateLayout();

            Assert.DoesNotContain(window.GetVisualDescendants().OfType<DesktopConfirmDialog>(), d => d.IsOpen);
            Assert.Null(tabs.SelectedItem);
            Assert.Equal(galleryB.Id, Assert.Single(tabs.Items.OfType<GalleryTab>(), t => t.Kind == GalleryTabKind.Gallery).Id);
            // Detached gallery A's thumbnails must be released; only remaining gallery B's overview preview may populate.
            var infoA = new FileInfo(fileA);
            var keyA = $"{infoA.FullName}|{infoA.Length}|{infoA.LastWriteTimeUtc.Ticks}";
            Assert.Null(thumbCache.TryAcquireCachedPhoto(keyA, 160));
            Assert.InRange(thumbCache.Count, 0, 1);
            Assert.Equal(0, metadataCache.Count);
            Assert.Empty(host.Controller.State.Media);
            Assert.False(File.Exists(managedImport));
            Assert.True(File.Exists(fileA));
            Assert.Equal(galleryB.Id, Assert.Single(await catalog.ReadAsync()).Id);

            // Re-add a second gallery, open gallery B, then one-click detach the inactive gallery without disturbing B.
            var extra = PhotoGallery.Create("临时相册") with { Folders = [folderA] };
            await catalog.UpdateAsync(all => [.. all, extra]);
            Click(Named<Button>(window, "刷新"));
            await Until(() => tabs.Items.Count == 3);
            tabs.SelectedIndex = 1;
            await Until(() => thumbCache.Count >= 1);
            tabs.SelectedIndex = 0;
            await Until(() => strip.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "b.png") && thumbCache.Count >= 2);
            var inactiveTab = Assert.IsType<TabStripItem>(tabs.ContainerFromIndex(1));
            var inactiveMenu = OpenTabMenu(inactiveTab);
            Click(inactiveMenu.ItemsView.OfType<MenuItem>().Single(m => Equals(m.Header, "一键解除图库")));
            await Until(() => tabs.Items.Count == 2);
            Assert.Equal(galleryB.Id, Assert.IsType<GalleryTab>(tabs.SelectedItem).Id);
            Assert.Equal(1, thumbCache.Count);
            Assert.Contains(strip.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "b.png");
            Assert.True(File.Exists(fileA));

            static ContextMenu OpenTabMenu(TabStripItem item)
            {
                item.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
                Assert.NotNull(item.ContextMenu);
                Assert.True(item.ContextMenu!.IsOpen);
                return item.ContextMenu;
            }
        }
        finally { await CloseGalleryWindowAsync(window); }
    }

    private static Control Overlay(Window window) => window.GetVisualDescendants().OfType<Control>()
        .Single(c => AutomationProperties.GetAutomationId(c) == "gallery-manager-overlay");

    private static T Named<T>(Control scope, string name) where T : Control => scope.GetVisualDescendants().OfType<T>()
        .Single(c => AutomationProperties.GetName(c) == name || c is Button { Content: string label } && label == name);

    private static MenuItem OpenFileMenuItem(Window window, string name)
    {
        var file = Named<Button>(window, "文件");
        var menu = file.ContextMenu!;
        if (!menu.IsOpen) Click(file);
        Assert.True(menu.IsOpen);
        return menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, name));
    }

    private static void Click(Control control) =>
        control.RaiseEvent(new RoutedEventArgs(control is MenuItem ? MenuItem.ClickEvent : Button.ClickEvent));

    private static async Task CloseGalleryWindowAsync(Window window)
    {
        foreach (var dialog in window.GetVisualDescendants().OfType<DesktopConfirmDialog>().ToArray()) dialog.RequestClose();
        foreach (var dialog in window.GetVisualDescendants().OfType<DesktopModalDialog<string>>().Reverse().ToArray())
            dialog.RequestClose();
        foreach (var dialog in window.GetVisualDescendants().OfType<GalleryDestinationDialog>().ToArray()) dialog.RequestClose();
        await Until(() => !window.GetVisualDescendants().OfType<DesktopModalDialog<string>>().Any()
            && !window.GetVisualDescendants().OfType<GalleryDestinationDialog>().Any());
        window.Close();
        await Until(() => !window.IsVisible);
    }

    private sealed class PathPicker(string? path, bool virtualFile = false) : IWMPhotoPicker
    {
        public int Opens { get; private set; }
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token = default,
            WMPhotoPickerPresentation presentation = default) =>
            Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>(path is null ? [] : [new WMPhotoImportSource(Path.GetFileName(path),
                _ => { Opens++; return Task.FromResult<Stream>(File.OpenRead(path)); }, localPath: virtualFile ? null : path)]);
    }

    private static async Task<GallerySnapshot> LastSnapshot(PhotoGallery gallery)
    {
        GallerySnapshot? last = null;
        await foreach (var snapshot in GalleryFileLoader.LoadAsync(gallery)) last = snapshot;
        return Assert.IsType<GallerySnapshot>(last);
    }

    private static async Task Until(Func<bool> condition)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        while (!condition()) await Task.Delay(15, deadline.Token);
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
