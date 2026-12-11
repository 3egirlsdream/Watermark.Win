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
    public async Task HomeGalleryOverviewUsesWarmTiltedFrostedFoldersWithRealThumbnails()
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
                    Assert.Equal(FrostedFolderTheme.Warm, f.FolderTheme);
                });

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

                // Clicking the home button returns cleanly to the pure folder overview
                var homeButton = window.GetVisualDescendants().OfType<Button>()
                    .Single(b => AutomationProperties.GetAutomationId(b) == "gallery-home");
                homeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitUntilAsync(() => strip.OverviewActive && !status.IsEffectivelyVisible && !tabs.IsEffectivelyVisible);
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
