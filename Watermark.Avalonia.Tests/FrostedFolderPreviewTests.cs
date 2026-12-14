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
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class FrostedFolderPreviewTests
{
    [AvaloniaFact]
    public void PreviewWindowRendersAllThemesModesExpandAndModal()
    {
        var dumpDir = Environment.GetEnvironmentVariable("WM_DUMP_FOLDER_SNAPSHOTS");
        if (!string.IsNullOrWhiteSpace(dumpDir))
            Directory.CreateDirectory(dumpDir);

        var window = new FrostedFolderPreviewWindow();
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var controls = window.GetVisualDescendants().OfType<FrostedFolderControl>().ToList();
            Assert.Equal(6, controls.Count);
            Assert.All(controls, c => Assert.Equal(3, c.Item?.Cards.Count));

            // 1. Default warm flat rest state
            using var restFrame = Capture(window, dumpDir, "01-warm-flat-rest.png");
            Assert.NotNull(restFrame);

            // 2. Expanded state (ForceHover) visibly changes pixels above folder top
            window.ToggleForceHover();
            window.SnapAllAnimations();
            Dispatcher.UIThread.RunJobs();
            using var expandedFrame = Capture(window, dumpDir, "02-warm-flat-expanded.png");
            Assert.True(CountChangedPixels(restFrame, expandedFrame) > 5000,
                "Expected expanded cards and tilted frosted flap to visibly change the rendered pixels.");

            // 3. Tilted 3D perspective mode (expanded)
            window.SetViewMode(FrostedFolderViewMode.Tilted);
            window.SnapAllAnimations();
            Dispatcher.UIThread.RunJobs();
            using var tiltedFrame = Capture(window, dumpDir, "03-warm-tilted-expanded.png");
            Assert.True(CountChangedPixels(expandedFrame, tiltedFrame) > 5000,
                "Expected switching to tilted 3D mode to visibly transform the folders.");

            // 4. Dark theme
            window.SetTheme(FrostedFolderTheme.Dark);
            window.SnapAllAnimations();
            Dispatcher.UIThread.RunJobs();
            using var darkFrame = Capture(window, dumpDir, "04-dark-tilted-expanded.png");
            Assert.True(CountChangedPixels(tiltedFrame, darkFrame) > 20000,
                "Expected dark theme switch to update canvas and frosted glass palette.");

            // 5. Light theme + click to open modal preview
            window.SetTheme(FrostedFolderTheme.Light);
            window.SetViewMode(FrostedFolderViewMode.Flat);
            window.ToggleForceHover(); // collapse back
            window.SelectAndOpenFolder(controls[0].Item!);
            window.SnapAllAnimations();
            Dispatcher.UIThread.RunJobs();
            using var modalFrame = Capture(window, dumpDir, "05-light-modal-open.png");
            Assert.NotNull(modalFrame);
            Assert.True(controls[0].IsSelected);

            // 6. Escape closes modal cleanly
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.SnapAllAnimations();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, controls.Count(c => c.IsSelected));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task HomeGalleryOverviewUsesLightTiltedFrostedFoldersWithRealThumbnails()
    {
        var dumpDir = Environment.GetEnvironmentVariable("WM_DUMP_FOLDER_SNAPSHOTS");
        if (!string.IsNullOrWhiteSpace(dumpDir))
            Directory.CreateDirectory(dumpDir);

        var root = Path.Combine(Path.GetTempPath(), "watermark-home-frosted-folders", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var data = Path.Combine(root, "resources");
            var photosDir = Path.Combine(root, "photos");
            Directory.CreateDirectory(photosDir);

            var p1 = WriteTestPhoto(Path.Combine(photosDir, "sunset.jpg"), SKColor.Parse("#D9532F"), SKColor.Parse("#F2B84B"));
            var p2 = WriteTestPhoto(Path.Combine(photosDir, "coast.jpg"), SKColor.Parse("#0EA5E9"), SKColor.Parse("#FDE68A"));
            var p3 = WriteTestPhoto(Path.Combine(photosDir, "pine.jpg"), SKColor.Parse("#1E3A2F"), SKColor.Parse("#86EFAC"));
            var p4 = WriteTestPhoto(Path.Combine(photosDir, "arch.jpg"), SKColor.Parse("#3B82F6"), SKColor.Parse("#FDE2E4"));

            var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
            await catalog.UpdateAsync(_ =>
            [
                PhotoGallery.Create("旅拍精选") with { Folders = [photosDir] },
                PhotoGallery.Create("建筑与光影") with { Files = [p4] },
                PhotoGallery.Create("待整理素材")
            ]);

            var browserStore = new DesktopPhotoBrowserStore(Path.Combine(root, "Galleries"));
            await browserStore.UpdateAsync(state => state
                .WithNote(p1, new PhotoNotes(Favorite: true, 5, PhotoPick.None, "", "") { Tags = ["精选"] })
                .WithNote(p2, new PhotoNotes(Favorite: true, 4, PhotoPick.None, "", "") { Tags = ["精选"] })
                .WithNote(p4, new PhotoNotes(Favorite: false, 0, PhotoPick.None, "", "") { Tags = ["建筑"] }));

            var window = new PhotoWorkspaceWindow(workingRoot: root, libraryRoot: data) { Width = 1280, Height = 820 };
            window.Show();
            try
            {
                // 3 galleries + 1 Favorites ("我的收藏") + 2 Tags ("精选", "建筑") = 6 pure folders
                await WaitUntilAsync(() => window.GetVisualDescendants().OfType<FrostedFolderControl>().Count() == 6);
                var folders = window.GetVisualDescendants().OfType<FrostedFolderControl>().ToList();
                Assert.All(folders, f =>
                {
                    Assert.Equal(FrostedFolderViewMode.Tilted, f.ViewMode);
                    Assert.Equal(FrostedFolderTheme.Light, f.FolderTheme);
                });

                // At default 1280px width, 5 folders fit on the first row and the 6th wraps cleanly to row 2.
                window.UpdateLayout();
                var folderButtons = folders.Select(f => f.FindAncestorOfType<Button>()!).ToList();
                var row1Y = folderButtons[0].TranslatePoint(default, window)!.Value.Y;
                for (var idx = 1; idx < 5; idx++)
                    Assert.InRange(Math.Abs(folderButtons[idx].TranslatePoint(default, window)!.Value.Y - row1Y), 0, 2);
                Assert.True(folderButtons[5].TranslatePoint(default, window)!.Value.Y > row1Y + 120,
                    "Expected 5 folders per row at default 1280px width so the 6th folder wraps to row 2.");

                // Pure home chrome: enabled immediately, while status bar, file list header, and tab toolbar are hidden
                var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
                Assert.True(strip.OverviewActive);
                Assert.True(strip.IsEffectivelyEnabled);
                Assert.All(folders, f => Assert.True(f.IsEffectivelyEnabled));
                var createBtn = window.GetVisualDescendants().OfType<Button>()
                    .Single(b => AutomationProperties.GetAutomationId(b) == "gallery-overview-create");
                Assert.True(createBtn.IsEffectivelyEnabled);
                var status = window.GetVisualDescendants().OfType<Control>()
                    .Single(c => AutomationProperties.GetAutomationId(c) == "desktop-media-status");
                Assert.False(status.IsEffectivelyVisible);
                var tabs = window.GetVisualDescendants().OfType<global::Avalonia.Controls.Primitives.TabStrip>()
                    .Single(c => AutomationProperties.GetName(c) == "图库");
                Assert.False(tabs.IsEffectivelyVisible);

                // Wait for real thumbnails to arrive via shared galleryThumbnails pipeline (including favorites & tags)
                await WaitUntilAsync(() =>
                {
                    var current = window.GetVisualDescendants().OfType<FrostedFolderControl>().ToList();
                    var fav = current.FirstOrDefault(f => f.Item?.Name == "我的收藏");
                    var tag = current.FirstOrDefault(f => f.Item?.Name == "精选");
                    return current.Count == 6
                        && current[0].Item?.Cards.Count(c => c.Bitmap is not null) == 3
                        && current[1].Item?.Cards.Count(c => c.Bitmap is not null) == 1
                        && fav?.Item?.Cards.Count(c => c.Bitmap is not null) == 2
                        && tag?.Item?.Cards.Count(c => c.Bitmap is not null) == 2;
                });

                folders = window.GetVisualDescendants().OfType<FrostedFolderControl>().ToList();

                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                using var homeRest = CaptureWindow(window, dumpDir, "06-home-pure-rest.png");

                // Simulate hover on the first gallery folder and verify expanded cards render visibly
                folders[0].ForceHover = true;
                folders[0].SnapAnimationsToTarget();
                Dispatcher.UIThread.RunJobs();
                using var homeHover = CaptureWindow(window, dumpDir, "07-home-pure-hover.png");
                Assert.True(CountChangedPixels(homeRest, homeHover) > 1500);

                // Clicking the accessible Button opens the gallery cleanly and restores toolbar + status bar
                var openButton = window.GetVisualDescendants().OfType<Button>()
                    .Single(b => AutomationProperties.GetName(b) == "打开图库 旅拍精选");
                openButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntilAsync(() => !strip.OverviewActive && status.IsEffectivelyVisible && tabs.IsEffectivelyVisible);

                // Clicking the unified titlebar back button returns cleanly to the pure folder overview
                var homeButton = window.GetVisualDescendants().OfType<Button>()
                    .Single(b => AutomationProperties.GetAutomationId(b) == "desktop-titlebar-nav-back");
                Assert.True(homeButton.IsEffectivelyVisible);
                Assert.Equal("返回图库首页", AutomationProperties.GetName(homeButton));
                homeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntilAsync(() => strip.OverviewActive && !status.IsEffectivelyVisible && !tabs.IsEffectivelyVisible);
                Assert.False(homeButton.IsEffectivelyVisible);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private sealed class MockExternalDevices(params ExternalStorageVolume[] connected) : IExternalStorageService
    {
        public IReadOnlyList<ExternalStorageVolume> GetVolumes() => connected;
    }

    [AvaloniaFact]
    public async Task HomeGalleryOverviewAdaptsMultiExternalDisksFilterSearchAndFiveColumnGrid()
    {
        var dumpDir = Environment.GetEnvironmentVariable("WM_DUMP_FOLDER_SNAPSHOTS");
        if (!string.IsNullOrWhiteSpace(dumpDir))
            Directory.CreateDirectory(dumpDir);

        var root = Path.Combine(Path.GetTempPath(), "watermark-home-multi-disk", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var data = Path.Combine(root, "resources");
            var photosDir = Path.Combine(root, "photos");
            var nightDir = Path.Combine(root, "night");
            Directory.CreateDirectory(photosDir);
            Directory.CreateDirectory(nightDir);

            var p1 = WriteTestPhoto(Path.Combine(photosDir, "sunset.jpg"), SKColor.Parse("#F59E0B"), SKColor.Parse("#EF4444"));
            var p2 = WriteTestPhoto(Path.Combine(photosDir, "coast.jpg"), SKColor.Parse("#0EA5E9"), SKColor.Parse("#38BDF8"));
            var p3 = WriteTestPhoto(Path.Combine(nightDir, "stars.jpg"), SKColor.Parse("#1E1B4B"), SKColor.Parse("#4338CA"));
            var p4 = WriteTestPhoto(Path.Combine(photosDir, "forest.jpg"), SKColor.Parse("#065F46"), SKColor.Parse("#34D399"));

            var sd1 = new ExternalStorageVolume("SD-01", "SONY SD · 128GB", Directory.CreateDirectory(Path.Combine(root, "vol-sd1")).FullName);
            var sd2 = new ExternalStorageVolume("CF-02", "CFexpress · 512GB", Directory.CreateDirectory(Path.Combine(root, "vol-cf2")).FullName);
            var ssd3 = new ExternalStorageVolume("SSD-03", "SanDisk SSD · 2TB", Directory.CreateDirectory(Path.Combine(root, "vol-ssd3")).FullName);
            var offlineVol = new ExternalStorageVolume("OFF-99", "External", Path.Combine(root, "missing-drive"));

            var catalog = new PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
            await catalog.UpdateAsync(_ =>
            [
                PhotoGallery.Create("我的图库") with { Folders = [photosDir], Files = [p1] },
                PhotoGallery.Create("测试") with { Files = [p2, p3, p4] },
                PhotoGallery.Create("星轨") with { Folders = [nightDir] },
                PhotoGallery.Create("相机测试照片") with
                {
                    External = new ExternalGallery(offlineVol, "",
                        Enumerable.Range(1, 20).Select(i => new ExternalFile($"DCIM/IMG_{i:0000}.JPG", 1024, 0, 0)).ToArray())
                }
            ]);

            var browserStore = new DesktopPhotoBrowserStore(Path.Combine(root, "Galleries"));
            await browserStore.UpdateAsync(state => state
                .WithNote(p1, new PhotoNotes(Favorite: true, 5, PhotoPick.None, "", "") { Tags = ["人像"] })
                .WithNote(p2, new PhotoNotes(Favorite: true, 4, PhotoPick.None, "", "") { Tags = ["人像"] })
                .WithNote(p3, new PhotoNotes(Favorite: false, 0, PhotoPick.None, "", "") { Tags = ["星空"] }));

            // Scenario 1: Single external disk fits cleanly inside workflow Card 1 (no redundant multi-disk deck)
            var singleWindow = new PhotoWorkspaceWindow(workingRoot: root, libraryRoot: data,
                externalStorage: new MockExternalDevices(sd1)) { Width = 1280, Height = 850 };
            singleWindow.Show();
            try
            {
                await WaitUntilAsync(() => singleWindow.GetVisualDescendants().OfType<FrostedFolderControl>().Count() == 7
                    && singleWindow.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == sd1.Name));
                await WaitUntilAsync(() => singleWindow.GetVisualDescendants().OfType<FrostedFolderControl>()
                    .First(f => f.Item?.Name == "我的图库").Item?.Cards.Count(c => c.Bitmap is not null) >= 2);
                Dispatcher.UIThread.RunJobs();
                singleWindow.UpdateLayout();

                // Verify 5 folders on row 1 at default 1280x850
                var singleFolders = singleWindow.GetVisualDescendants().OfType<FrostedFolderControl>()
                    .Select(f => f.FindAncestorOfType<Button>()!).ToList();
                var y0 = singleFolders[0].TranslatePoint(default, singleWindow)!.Value.Y;
                for (var i = 1; i < 5; i++)
                    Assert.InRange(Math.Abs(singleFolders[i].TranslatePoint(default, singleWindow)!.Value.Y - y0), 0, 2);
                Assert.True(singleFolders[5].TranslatePoint(default, singleWindow)!.Value.Y > y0 + 120);

                // Single disk exposes both whole-drive and folder-picker buttons inside Card 1
                Assert.Single(singleWindow.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == sd1.Name);
                Assert.Single(singleWindow.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == $"选择「{sd1.Name}」中的文件夹");
                Assert.Empty(singleWindow.GetVisualDescendants().OfType<Border>()
                    .Where(b => AutomationProperties.GetAutomationId(b)?.StartsWith("external-volume-card-") == true));

                using var singleSnap = CaptureWindow(singleWindow, dumpDir, "08-home-cool-single-disk.png");
                Assert.NotNull(singleSnap);

                // Verify category filter & search
                var filterExternal = singleWindow.GetVisualDescendants().OfType<Button>()
                    .Single(b => AutomationProperties.GetAutomationId(b) == "overview-filter-external");
                filterExternal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntilAsync(() => singleWindow.GetVisualDescendants().OfType<FrostedFolderControl>().Count() == 1);

                var filterAll = singleWindow.GetVisualDescendants().OfType<Button>()
                    .Single(b => AutomationProperties.GetAutomationId(b) == "overview-filter-all");
                filterAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntilAsync(() => singleWindow.GetVisualDescendants().OfType<FrostedFolderControl>().Count() == 7);

                var searchBox = singleWindow.GetVisualDescendants().OfType<TextBox>()
                    .Single(t => AutomationProperties.GetAutomationId(t) == "gallery-overview-search");
                var searchShell = singleWindow.GetVisualDescendants().OfType<Border>()
                    .Single(b => AutomationProperties.GetAutomationId(b) == "gallery-overview-search-shell");
                Assert.True(searchBox.Focus());
                singleWindow.UpdateLayout();
                var innerBorder = searchBox.GetVisualDescendants().OfType<Border>()
                    .Single(b => b.Name == "PART_BorderElement");
                Assert.Equal(new Thickness(0), innerBorder.BorderThickness);
                Assert.Equal(0, Assert.IsAssignableFrom<global::Avalonia.Media.ISolidColorBrush>(innerBorder.Background).Color.A);
                Assert.Null(searchBox.FocusAdorner);
                Assert.Equal(new Thickness(1), searchShell.BorderThickness);
                Assert.Equal(global::Avalonia.Media.Color.Parse("#8C2463D4"), Assert.IsAssignableFrom<global::Avalonia.Media.ISolidColorBrush>(searchShell.BorderBrush).Color);

                searchBox.Text = "星轨";
                await WaitUntilAsync(() => singleWindow.GetVisualDescendants().OfType<FrostedFolderControl>().Count() == 1);
                searchBox.Text = "";
                await WaitUntilAsync(() => singleWindow.GetVisualDescendants().OfType<FrostedFolderControl>().Count() == 7);
            }
            finally
            {
                singleWindow.Close();
            }

            // Scenario 2: Multiple external disks (3 connected) show hub summary in Card 1 + adaptive multi-disk deck below
            var multiWindow = new PhotoWorkspaceWindow(workingRoot: root, libraryRoot: data,
                externalStorage: new MockExternalDevices(sd1, sd2, ssd3)) { Width = 1280, Height = 850 };
            multiWindow.Show();
            try
            {
                await WaitUntilAsync(() => multiWindow.GetVisualDescendants().OfType<FrostedFolderControl>().Count() == 7
                    && multiWindow.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == ssd3.Name));
                await WaitUntilAsync(() => multiWindow.GetVisualDescendants().OfType<FrostedFolderControl>()
                    .First(f => f.Item?.Name == "我的图库").Item?.Cards.Count(c => c.Bitmap is not null) >= 2);
                Dispatcher.UIThread.RunJobs();
                multiWindow.UpdateLayout();

                foreach (var vol in new[] { sd1, sd2, ssd3 })
                {
                    Assert.Single(multiWindow.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == vol.Name);
                    Assert.Single(multiWindow.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == $"选择「{vol.Name}」中的文件夹");
                }

                var deckCards = multiWindow.GetVisualDescendants().OfType<Border>()
                    .Where(b => AutomationProperties.GetAutomationId(b)?.StartsWith("external-volume-card-") == true).ToList();
                Assert.Equal(3, deckCards.Count);

                using var multiSnap = CaptureWindow(multiWindow, dumpDir, "09-home-cool-multi-disk.png");
                Assert.NotNull(multiSnap);
            }
            finally
            {
                multiWindow.Close();
            }
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static string WriteTestPhoto(string path, SKColor top, SKColor bottom)
    {
        using var surface = SKSurface.Create(new SKImageInfo(320, 400, SKColorType.Rgba8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        using (var bg = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new(0, 0), new(320, 400), [top, bottom], SKShaderTileMode.Clamp)
        })
            c.DrawRect(0, 0, 320, 400, bg);
        using (var accent = new SKPaint { Color = SKColors.White.WithAlpha(210), IsAntialias = true })
            c.DrawCircle(160, 170, 68, accent);
        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, 88);
        using var fs = File.Create(path);
        data.SaveTo(fs);
        return path;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 8000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition()) return;
            await Task.Delay(25);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "Timed out waiting for home gallery overview condition.");
    }

    private static SKBitmap CaptureWindow(Window window, string? dumpDir, string fileName)
    {
        using var target = window.CaptureRenderedFrame()!;
        using var ms = new MemoryStream();
        target.Save(ms);
        var bytes = ms.ToArray();
        if (!string.IsNullOrWhiteSpace(dumpDir))
            File.WriteAllBytes(Path.Combine(dumpDir, fileName), bytes);
        return SKBitmap.Decode(bytes);
    }

    private static SKBitmap Capture(FrostedFolderPreviewWindow window, string? dumpDir, string fileName)
    {
        using var target = window.CaptureRenderedFrame()!;
        using var ms = new MemoryStream();
        target.Save(ms);
        var bytes = ms.ToArray();
        if (!string.IsNullOrWhiteSpace(dumpDir))
            File.WriteAllBytes(Path.Combine(dumpDir, fileName), bytes);
        return SKBitmap.Decode(bytes);
    }

    private static int CountChangedPixels(SKBitmap a, SKBitmap b)
    {
        var w = Math.Min(a.Width, b.Width);
        var h = Math.Min(a.Height, b.Height);
        var changed = 0;
        for (var y = 0; y < h; y += 2)
        {
            for (var x = 0; x < w; x += 2)
            {
                var ca = a.GetPixel(x, y);
                var cb = b.GetPixel(x, y);
                if (Math.Abs(ca.Red - cb.Red) + Math.Abs(ca.Green - cb.Green) + Math.Abs(ca.Blue - cb.Blue) > 12)
                    changed++;
            }
        }
        return changed;
    }
}
