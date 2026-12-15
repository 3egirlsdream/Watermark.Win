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
using Watermark.MobileUI;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Studios;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Storage = Watermark.Avalonia.Tests.MobileMilestone2GalleryTests.Storage;

namespace Watermark.Avalonia.Tests;

public sealed class MobileMilestone5ColorAndStarTrailTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"litograph-m5-{Guid.NewGuid():N}");

    [AvaloniaFact]
    public async Task ColorDrawerRouteEditsComparesSyncsExportsAndRestoresRecipes()
    {
        var photos = Photos(2);
        var store = new MobilePhotoBrowserStateStore(root);
        await using var fixture = await OpenAsync(photos);
        await SelectAndOpenDrawer(fixture, photos);
        Click(fixture.Shell, "调色");
        var page = await OpenPageAsync<MobileColorStudioPage>(fixture);
        var session = Assert.IsType<MobileEphemeralWorkspace>(page.Session);
        var controller = session.Host.Controller;
        Assert.Equal(WMWorkspaceMode.ColorGrade, controller.State.Mode);
        Assert.Equal(2, controller.State.Media.Count);
        await UntilAsync(fixture.Window, () => page.HasPreview);

        var window = fixture.Window;
        var cursor = controller.State.HistoryCursor;
        Click(page, "光影");
        Pump(window);
        var slider = NamedSlider(page, "曝光");
        Drag(window, slider);
        await UntilAsync(window, () => !page.IsBusy && controller.State.HistoryCursor > cursor);
        Assert.Equal(cursor + 1, controller.State.HistoryCursor);
        var exposure = controller.State.ColorGradeTool.Draft.Grade.Exposure;
        Assert.InRange(exposure, .5, 5);
        Click(page, "撤销");
        await UntilAsync(window, () => !page.IsBusy && controller.State.HistoryCursor == cursor);
        Assert.Equal(0, controller.State.ColorGradeTool.Draft.Grade.Exposure);
        Click(page, "重做");
        await UntilAsync(window, () => !page.IsBusy && controller.State.HistoryCursor == cursor + 1);
        Assert.Equal(exposure, controller.State.ColorGradeTool.Draft.Grade.Exposure);

        Click(page, "色彩");
        Pump(window);
        Drag(window, NamedSlider(page, "色温"));
        await UntilAsync(window, () => !page.IsBusy && controller.State.HistoryCursor == cursor + 2);
        var temperature = controller.State.ColorGradeTool.Draft.Grade.Temperature;
        Assert.InRange(temperature, 10, 100);
        await page.MoveColorHistoryAsync(false);
        Assert.Equal(0, controller.State.ColorGradeTool.Draft.Grade.Temperature);
        await page.MoveColorHistoryAsync(true);
        Assert.Equal(temperature, controller.State.ColorGradeTool.Draft.Grade.Temperature);

        Click(page, "HSL");
        Pump(window);
        Click(page, "蓝 HSL");
        Pump(window);
        Assert.Equal(WMHslBand.Blue, page.SelectedBand);
        Drag(window, NamedSlider(page, "色相"));
        await UntilAsync(window, () => !page.IsBusy && controller.State.ColorGradeTool.Draft.Grade.Hsl[WMHslBand.Blue].Hue > 0);
        Assert.Equal(0, controller.State.ColorGradeTool.Draft.Grade.Hsl[WMHslBand.Red].Hue);

        Click(page, "胶片/LUT");
        Pump(window);
        var looks = WMFilmLooks.CreatePresets();
        Click(page, looks[0].Name);
        await UntilAsync(window, () => !page.IsBusy && controller.State.ColorGradeTool.Draft.FilmLookId == looks[0].FilmLookId);
        Click(page, "曲线");
        Pump(window);
        Click(page, "R");
        Pump(window);
        Assert.Equal("R", page.SelectedCurveChannel);
        var curve = Assert.Single(page.GetVisualDescendants().OfType<ColorCurveEditor>());
        var plot = curve.PlotBounds;
        // Verify curve plot fits comfortably inside the mobile panel without clipping bottom controls.
        Assert.True(curve.Bounds.Height >= 140, $"Curve height too small: {curve.Bounds.Height}");
        Assert.True(plot.Bottom <= curve.Bounds.Height - 16, $"Curve plot clipped at bottom: plot.Bottom={plot.Bottom}, bounds.Height={curve.Bounds.Height}");
        var center = curve.TranslatePoint(plot.Center, window)!.Value;
        var beforeCurve = controller.State.HistoryCursor;
        window.MouseDown(center, MouseButton.Left);
        window.MouseMove(center - new Vector(0, 14));
        window.MouseUp(center - new Vector(0, 14), MouseButton.Left);
        await UntilAsync(window, () => !page.IsBusy && controller.State.HistoryCursor == beforeCurve + 1);
        Assert.Contains(controller.State.ColorGradeTool.Draft.Grade.RedCurve, point => point.X == .5f && point.Y > .5f);
        Click(page, "重置当前通道");
        await UntilAsync(window, () => !page.IsBusy && controller.State.HistoryCursor == beforeCurve + 2);
        Assert.All(controller.State.ColorGradeTool.Draft.Grade.RedCurve, point => Assert.Equal(point.X, point.Y));

        Click(page, "参考图");
        Pump(window);
        Click(page, "选择参考图");
        await UntilAsync(window, () => fixture.Shell.Dialogs.Count == 1);
        Click(fixture.Shell.Dialogs, photos[1].DisplayName);
        await UntilAsync(window, () => !page.IsBusy && controller.State.ColorGradeTool.Draft.ReferenceProfile is not null);
        Assert.Equal(exposure, controller.State.ColorGradeTool.Draft.Grade.Exposure);
        Assert.NotNull(controller.State.ColorGradeTool.Reference.PreviewUrl);
        Assert.NotNull(Find(page, "清除参考图"));

        var preview = Assert.Single(page.GetVisualDescendants().OfType<MobileWorkspacePreview>());
        var point = preview.TranslatePoint(new Point(preview.Bounds.Width / 2, preview.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseMove(point + new Vector(14, 0));
        await Task.Delay(240);
        Assert.False(controller.State.IsComparingOriginal);
        window.MouseUp(point + new Vector(14, 0), MouseButton.Left);
        window.MouseDown(point, MouseButton.Left);
        await UntilAsync(window, () => controller.State.IsComparingOriginal);
        window.MouseUp(point, MouseButton.Left);
        await UntilAsync(window, () => !controller.State.IsComparingOriginal);
        Click(page, "直方图");

        Click(page, "同步到全部 (2)");
        await UntilAsync(window, () => !page.IsBusy && controller.GetGalleryColorAssignments().Count == 2);
        foreach (var media in controller.State.Media.ToArray())
        {
            await page.SelectPhotoAsync(media.Id);
            Assert.Equal(exposure, controller.State.ColorGradeTool.Draft.Grade.Exposure);
        }

        await ExportAsync(fixture, page, "导出调色", expectedNew: 1, jpeg: true);
        Click(page, "预设");
        Pump(window);
        Click(page, "保存配方到图库");
        await UntilAsync(window, () => !page.IsBusy);
        Assert.All(await Task.WhenAll(photos.Select(photo => store.GetColorRecipe(photo))), json => Assert.NotNull(json));
        Assert.True(await fixture.Shell.PopPageAsync());
        Assert.False(Directory.Exists(session.DirectoryPath));

        await SelectAndOpenDrawer(fixture, photos);
        Click(fixture.Shell, "调色");
        var restored = await OpenPageAsync<MobileColorStudioPage>(fixture);
        var restoredController = restored.Session!.Host.Controller;
        Assert.Equal(exposure, restoredController.State.ColorGradeTool.Draft.Grade.Exposure);
        Assert.Equal(looks[0].FilmLookId, restoredController.State.ColorGradeTool.Draft.FilmLookId);
        Assert.NotNull(restoredController.State.ColorGradeTool.Draft.ReferenceProfile);
        Assert.False(Find(restored, "撤销")!.IsEnabled);
        Click(restored, "光影");
        Pump(window);
        Drag(window, NamedSlider(restored, "曝光"), .67);
        await UntilAsync(window, () => !restored.IsBusy);
        var leaving = fixture.Shell.PopPageAsync();
        await UntilAsync(window, () => fixture.Shell.Dialogs.Count == 1);
        Click(fixture.Shell.Dialogs, "保存配方到图库");
        Assert.True(await leaving);
        Assert.False(Directory.Exists(restored.Session.DirectoryPath));
        Assert.Empty(await fixture.Services.Workspace.Sessions.ListRecentEntriesAsync());
    }

    [AvaloniaFact]
    public async Task StarTrailRejectsSingleFrameAtTheDrawerAndAtThePage()
    {
        var photos = Photos(1);
        await using var fixture = await OpenAsync(photos);
        await SelectAndOpenDrawer(fixture, photos);
        Assert.False(Find(fixture.Shell, "星轨合成")!.IsEnabled);
        var direct = new MobileStarTrailStudioPage(fixture.Services, fixture.Shell, new(root), root,
            new(photos, "default", false, false));
        fixture.Shell.PushPage(direct);
        await UntilAsync(fixture.Window, () => !ReferenceEquals(fixture.Shell.CurrentPage, direct));
        Assert.Null(direct.Session);
        Assert.False(Directory.Exists(Path.Combine(root, "ephemeral")));
    }

    [AvaloniaFact]
    public async Task StarTrailDrawerRouteEditsFramesCancelsPreviewAndReusesTheExportMaster()
    {
        var photos = Photos(5);
        await using var fixture = await OpenAsync(photos);
        await SelectAndOpenDrawer(fixture, photos.Take(4));
        Click(fixture.Shell, "星轨合成");
        var page = await OpenPageAsync<MobileStarTrailStudioPage>(fixture);
        var session = Assert.IsType<MobileEphemeralWorkspace>(page.Session);
        var controller = session.Host.Controller;
        var window = fixture.Window;
        Assert.Equal((4, 0, 0), page.FrameCounts);
        Assert.Equal(new[] { "最大值", "变亮", "稳健平均" }, page.AvailableAlgorithms);
        var frames = controller.State.Media.ToArray();
        Click(page, $"{frames[2].DisplayName} 亮场");
        Pump(window);
        Assert.Equal((3, 1, 0), page.FrameCounts);
        Click(page, $"{frames[3].DisplayName} 亮场");
        Pump(window);
        Click(page, $"{frames[3].DisplayName} 暗场");
        Assert.Equal((2, 1, 1), page.FrameCounts);
        Click(page, "叠加设置");
        Pump(window);
        Click(page, "静态星空");
        Pump(window);
        Assert.Equal(WMStackMode.StaticSky, controller.State.MultiFrameTool.Draft.Mode);
        Assert.Equal(WMAlignmentMode.Stars, controller.State.MultiFrameTool.Draft.Advanced!.Alignment);
        Assert.Equal(new[] { "自动", "Winsorized 平均", "Sigma-Clipped 平均" }, page.AvailableAlgorithms);
        Assert.False(Find(page, "导出星轨")!.IsEnabled);
        Click(page, "星轨合成");
        Pump(window);
        Assert.Equal(WMAlignmentMode.None, controller.State.MultiFrameTool.Draft.Advanced!.Alignment);
        var algorithm = Assert.Single(page.GetVisualDescendants().OfType<NativeSelect>());
        algorithm.SelectedIndex = 1;
        Assert.Equal(WMReductionMode.Lighten, controller.State.MultiFrameTool.Draft.Advanced!.Reduction);
        var repair = Assert.Single(page.GetVisualDescendants().OfType<ToggleSwitch>(),
            item => AutomationProperties.GetName(item) == "暗场降噪与坏点修复");
        repair.IsChecked = false;
        Assert.True(controller.State.MultiFrameTool.Draft.SkipDarkFrames);
        Assert.False(controller.State.MultiFrameTool.Draft.RepairHotPixels);
        Assert.Equal((2, 1, 1), page.FrameCounts);
        repair.IsChecked = true;
        Click(page, "帧清单");
        Pump(window);
        Click(page, $"预览 {frames[2].DisplayName}");
        await UntilAsync(window, () => !page.IsBusy && controller.State.CurrentMediaId == frames[2].Id);
        Click(page, "增补帧");
        await UntilAsync(window, () => Find(fixture.Shell.Dialogs, photos[4].DisplayName) is not null);
        Assert.Null(Find(fixture.Shell.Dialogs, photos[0].DisplayName));
        Click(fixture.Shell.Dialogs, photos[4].DisplayName);
        Click(fixture.Shell.Dialogs, "添加所选");
        await UntilAsync(window, () => !page.IsBusy && page.FrameCounts == (3, 1, 1));

        Click(page, "操作");
        Pump(window);
        var previewUrl = controller.State.PreviewUrl;
        var first = page.UpdatePreviewAsync();
        var cancel = Find(page, "取消");
        Assert.NotNull(cancel);
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await first;
        Assert.False(controller.State.MultiFrameTool.IsBusy);
        Assert.NotEqual("多帧预览已更新", controller.State.Message);
        await page.UpdatePreviewAsync();
        await UntilAsync(window, () => page.HasPreview && page.DisplayedPreviewUrl != previewUrl);
        Assert.Equal("多帧预览已更新", controller.State.Message);
        Assert.Equal(100, controller.State.Progress);

        Assert.Null(controller.GetGalleryStarTrailMasterId());
        await ExportAsync(fixture, page, "导出星轨", expectedNew: 1);
        var masterId = Assert.IsType<string>(controller.GetGalleryStarTrailMasterId());
        var masterPath = controller.GetGalleryStarTrailExportMedia().Media!.Artifact.HighPrecision!.FilePath;
        Assert.True(File.Exists(masterPath));
        var masterWrite = File.GetLastWriteTimeUtc(masterPath);
        await ExportAsync(fixture, page, "导出星轨", expectedNew: 1);
        Assert.Equal(masterId, controller.GetGalleryStarTrailMasterId());
        Assert.Equal(masterWrite, File.GetLastWriteTimeUtc(masterPath));
        Assert.True(await fixture.Shell.PopPageAsync());
        Assert.False(Directory.Exists(session.DirectoryPath));
        Assert.Empty(await fixture.Services.Workspace.Sessions.ListRecentEntriesAsync());
    }

    [AvaloniaFact]
    public async Task BackDuringExportConfirmsCancellationAndDrainsTheStudio()
    {
        var photos = Photos(2);
        await using var fixture = await OpenAsync(photos);
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Sink.BeforeSave = async token =>
        {
            using var registration = token.Register(() => cancelled.TrySetResult());
            writing.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        };
        await SelectAndOpenDrawer(fixture, photos);
        Click(fixture.Shell, "星轨合成");
        var page = await OpenPageAsync<MobileStarTrailStudioPage>(fixture);
        var directory = page.Session!.DirectoryPath;

        Click(page, "导出星轨");
        await UntilAsync(fixture.Window, () => Find(fixture.Shell.Dialogs, "开始导出 (1 张)") is { IsEffectivelyEnabled: true });
        Click(fixture.Shell.Dialogs, "开始导出 (1 张)");
        await writing.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(fixture.Shell.TryHandleBack());
        await UntilAsync(fixture.Window, () => fixture.Shell.Dialogs.Count == 2);
        Click(fixture.Shell.Dialogs, "取消");
        Assert.False(cancelled.Task.IsCompleted);
        Assert.Same(page, fixture.Shell.CurrentPage);
        await Task.Yield();
        Pump(fixture.Window);

        Assert.True(fixture.Shell.TryHandleBack());
        await UntilAsync(fixture.Window, () => fixture.Shell.Dialogs.Count == 2);
        Click(fixture.Shell.Dialogs, "取消导出并返回");
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await UntilAsync(fixture.Window, () => fixture.Shell.Dialogs.Count == 0 && !ReferenceEquals(page, fixture.Shell.CurrentPage));
        Assert.False(Directory.Exists(directory));
        Assert.Empty(fixture.Sink.Outputs);
    }

    private static Slider NamedSlider(Control page, string label) =>
        Assert.Single(page.GetVisualDescendants().OfType<Slider>(), item => AutomationProperties.GetName(item) == label);

    private static void Drag(Window window, Slider slider, double final = .82)
    {
        var point = slider.TranslatePoint(new Point(0, slider.Bounds.Height / 2), window)!.Value;
        var width = slider.Bounds.Width;
        Assert.True(width > 44);
        window.MouseDown(point + new Vector(width * .5, 0), MouseButton.Left);
        window.MouseMove(point + new Vector(width * .6, 0));
        window.MouseMove(point + new Vector(width * .74, 0));
        window.MouseMove(point + new Vector(width * final, 0));
        window.MouseUp(point + new Vector(width * final, 0), MouseButton.Left);
    }

    private MobilePhotoEntry[] Photos(int count)
    {
        Directory.CreateDirectory(root);
        return Enumerable.Range(0, count).Select(index =>
        {
            var name = $"frame-{index + 1}.jpg";
            var path = Path.Combine(root, name);
            using var bitmap = new SKBitmap(240, 164);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(new SKColor((byte)(25 + index * 7), 39, 72));
            using var paint = new SKPaint { IsAntialias = true, Color = new SKColor(230, 223, 190) };
            for (var i = 0; i < 30; i++) canvas.DrawCircle((i * 47 + index) % 240, (i * 29 + index) % 164, 2.3f, paint);
            using var bytes = bitmap.Encode(SKEncodedImageFormat.Jpeg, 94);
            File.WriteAllBytes(path, bytes.ToArray());
            return new MobilePhotoEntry(name, name, name, path, bytes.Size, 1, 1, ".jpg", false, null);
        }).ToArray();
    }

    private async Task<Fixture> OpenAsync(MobilePhotoEntry[] photos)
    {
        var storage = new Storage { Entries = photos, Materialize = photo => photo.SourceUriOrPath };
        var catalog = new MobileGalleryCatalog(root);
        await catalog.AddFolderAsync("default", new("local", "测试相册", root, MobileStorageVolumeKind.Internal, false, true, true));
        var sink = new FileSink(root);
        var services = MobileProfileAccountTests.Milestone4Services(root, storage, sink);
        var app = new MobileV2ApplicationView(services, root, Path.Combine(root, "cache"));
        var window = new Window { Width = 393, Height = 850, Content = app };
        window.Show();
        await app.Privacy.ChooseAsync(true);
        await app.Privacy.PendingStartup;
        var shell = Assert.IsType<MobileGalleryShell>(app.Shell);
        await shell.PendingLoad;
        return new(window, app, shell, services, sink);
    }

    private static async Task<T> OpenPageAsync<T>(Fixture fixture) where T : MobileStudioPage
    {
        await UntilAsync(fixture.Window, () => fixture.Shell.CurrentPage is T);
        var page = Assert.IsType<T>(fixture.Shell.CurrentPage);
        await page.Initialization;
        Pump(fixture.Window);
        Assert.False(page.IsBusy);
        return page;
    }

    private static async Task SelectAndOpenDrawer(Fixture fixture, IEnumerable<MobilePhotoEntry> photos)
    {
        if (fixture.Shell.SelectedCount == 0)
            foreach (var photo in photos) await fixture.Shell.ToggleSelectionAsync(photo);
        fixture.Shell.OpenActionDrawer();
        await UntilAsync(fixture.Window, () => fixture.Shell.IsRightDrawerOpen);
    }

    private static async Task ExportAsync(Fixture fixture, MobileStudioPage page, string buttonName, int expectedNew, bool jpeg = false)
    {
        var before = fixture.Sink.Outputs.Count;
        Click(page, buttonName);
        await UntilAsync(fixture.Window, () => fixture.Shell.Dialogs.GetVisualDescendants().OfType<MobileExportSheet>().Any());
        var sheet = Assert.Single(fixture.Shell.Dialogs.GetVisualDescendants().OfType<MobileExportSheet>());
        await UntilAsync(fixture.Window, () => Start() is { IsEffectivelyEnabled: true });
        if (jpeg)
        {
            Click(sheet, "JPEG");
            Click(sheet, "待导出清单（已选 2 / 共 2 张）");
            await UntilAsync(fixture.Window, () => sheet.GetVisualDescendants().OfType<CheckBox>().Any(item => item.IsEffectivelyEnabled));
            var choice = sheet.GetVisualDescendants().OfType<CheckBox>().First(item => item.IsEffectivelyEnabled);
            choice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await UntilAsync(fixture.Window, () => Find(sheet, "开始导出 (1 张)") is { IsEffectivelyEnabled: true });
        }
        await UntilAsync(fixture.Window, () => Start() is { IsEffectivelyEnabled: true });
        Start()!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await UntilAsync(fixture.Window, () => Find(sheet, "完成") is { IsEffectivelyEnabled: true });
        Assert.Equal(before + expectedNew, fixture.Sink.Outputs.Count);
        foreach (var (file, format) in fixture.Sink.Outputs.Skip(before))
        {
            if (jpeg) Assert.Equal(WMExportFormat.Jpeg8, format);
            using var decoded = SKBitmap.Decode(file);
            Assert.NotNull(decoded);
        }
        Click(sheet, "完成");
        await UntilAsync(fixture.Window, () => fixture.Shell.Dialogs.Count == 0 && !page.IsBusy);

        Button? Start() => sheet.GetVisualDescendants().OfType<Button>().FirstOrDefault(button =>
            button.IsEffectivelyVisible && AutomationProperties.GetName(button)?.StartsWith("开始导出", StringComparison.Ordinal) == true);
    }

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static async Task UntilAsync(Window window, Func<bool> done)
    {
        var timeout = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        do
        {
            Pump(window);
            if (done()) return;
            await Task.Delay(10);
        } while (DateTime.UtcNow < timeout);
        Assert.True(done(), string.Join(" | ", window.GetVisualDescendants().OfType<TextBlock>()
            .Where(block => block.IsEffectivelyVisible).Select(block => block.Text)));
    }

    private static Button? Find(Control control, string name) => control.GetVisualDescendants().OfType<Button>()
        .FirstOrDefault(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name);

    private static void Click(Control control, string name)
    {
        var button = Find(control, name);
        Assert.True(button is { IsEffectivelyEnabled: true }, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private sealed record Fixture(Window Window, MobileV2ApplicationView App, MobileGalleryShell Shell,
        MobileApplicationServices Services, FileSink Sink) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Window.Content = null;
            Window.Close();
            await App.DisposeAsync();
        }
    }

    private sealed class FileSink(string root) : IWMExportSink
    {
        public List<(string File, WMExportFormat Format)> Outputs { get; } = [];
        public Func<CancellationToken, Task>? BeforeSave { get; set; }

        public async Task<string> SaveAsync(string path, string name, WMExportFormat format,
            WMExportDestinationKind destination, CancellationToken token = default)
        {
            if (BeforeSave is not null) await BeforeSave(token);
            var directory = Directory.CreateDirectory(Path.Combine(root, "exports"));
            var copy = Path.Combine(directory.FullName, $"{Guid.NewGuid():N}-{name}");
            await using var input = File.OpenRead(path);
            await using var output = File.Create(copy);
            await input.CopyToAsync(output, token);
            Outputs.Add((copy, format));
            return copy;
        }
    }
}
