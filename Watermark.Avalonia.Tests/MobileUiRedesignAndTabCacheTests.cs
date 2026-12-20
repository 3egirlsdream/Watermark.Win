using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Studios;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Storage = Watermark.Avalonia.Tests.MobileMilestone2GalleryTests.Storage;

namespace Watermark.Avalonia.Tests;

public sealed class MobileUiRedesignAndTabCacheTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"litograph-ui-tab-{Guid.NewGuid():N}");

    [AvaloniaFact]
    public async Task HomeBottomDock_IncludesMarketTab_RetainsFeedAndHandlesBack()
    {
        var photos = CreatePhotos(1);
        var searchCalls = 0;
        var offer = new WMZipedTemplate
        {
            WatermarkId = "mkt-home-1",
            Name = "首页市场海报",
            Src = "https://example.test/mkt-home-1.png",
            Visible = true
        };
        await using var fixture = await OpenGalleryAsync(photos, (q, _) =>
        {
            searchCalls++;
            return new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded, [offer]);
        });
        var shell = fixture.Shell;
        var window = fixture.Window;

        var photosTab = FindButton(shell, "当前图库");
        var albumsTab = FindButton(shell, "图库列表");
        var marketTab = FindButton(shell, "模板市场");
        var settingsTab = FindButton(shell, "设置");
        Assert.NotNull(photosTab);
        Assert.NotNull(albumsTab);
        Assert.NotNull(marketTab);
        Assert.NotNull(settingsTab);
        Assert.True(marketTab!.IsEnabled);

        Click(marketTab);
        await UntilAsync(window, () => searchCalls > 0 && shell.GetVisualDescendants().OfType<MobileTemplatesPage>().Any(p => p.IsEffectivelyVisible));
        var marketPage = Assert.Single(shell.GetVisualDescendants().OfType<MobileTemplatesPage>());
        Assert.Equal(MobileTemplateTab.Market, marketPage.Tab);
        var fastList = Assert.Single(marketPage.GetVisualDescendants().OfType<MobileTemplateFastList>());
        Assert.True(fastList.BottomPadding >= 80);
        Assert.Null(FindButton(marketPage, "返回上一页"));
        Assert.Contains(marketPage.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "模板市场");

        var callsAfterFirstLoad = searchCalls;
        Click(FindButton(shell, "当前图库")!);
        Pump(window);
        Assert.False(marketPage.IsEffectivelyVisible);

        Click(FindButton(shell, "模板市场")!);
        Pump(window);
        Assert.True(marketPage.IsEffectivelyVisible);
        Assert.Same(marketPage, Assert.Single(shell.GetVisualDescendants().OfType<MobileTemplatesPage>()));
        Assert.Equal(callsAfterFirstLoad, searchCalls);

        Assert.True(shell.TryHandleBack());
        Pump(window);
        Assert.False(marketPage.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task RedesignedNewTemplateForm_AlignsNameRowAndRatioChipsSyncWithSelect()
    {
        var libDir = Path.Combine(root, "new-form-lib");
        await using var library = new WMNativeTemplateLibraryHost(libDir);
        using var form = new MobileNewTemplateForm(library, new EmptyPicker());
        var window = new Window { Width = 390, Height = 844, Content = form };
        window.Show();
        try
        {
            Pump(window);
            var label = ControlById(form, "new-template-name-label");
            var input = ControlById(form, "new-template-name-input");
            var labelCenterY = label.TranslatePoint(new Point(0, label.Bounds.Height / 2), window)!.Value.Y;
            var inputCenterY = input.TranslatePoint(new Point(0, input.Bounds.Height / 2), window)!.Value.Y;
            Assert.InRange(Math.Abs(labelCenterY - inputCenterY), 0, 2.0);

            var mode = form.GetVisualDescendants().OfType<NativeSelect>().Single(s => AutomationProperties.GetName(s) == "画布策略");
            var ratio = form.GetVisualDescendants().OfType<NativeSelect>().Single(s => AutomationProperties.GetName(s) == "画布比例");
            mode.SelectedIndex = 1;
            Pump(window);

            Click(FindButton(form, "比例 9:16")!);
            Pump(window);
            Assert.Equal("9:16", ratio.SelectedItem);

            var cancel = ControlById(form, "new-template-cancel");
            var create = ControlById(form, "new-template-create");
            Assert.True(create.Bounds.Width > cancel.Bounds.Width);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task StudioTabs_WatermarkAndColorAndLinearCollage_RetainControlInstancesAcrossSwitches()
    {
        var photos = CreatePhotos(2);
        await using var fixture = await OpenGalleryAsync(photos);
        var window = fixture.Window;
        var shell = fixture.Shell;

        // 1. Watermark studio tab retention
        foreach (var p in photos.Take(1)) await shell.ToggleSelectionAsync(p);
        Click(shell, "加水印");
        var watermark = await OpenPageAsync<MobileWatermarkStudioPage>(fixture);
        Click(watermark, "画布");
        Pump(window);
        var canvasControl = watermark.GetVisualDescendants().OfType<TextBox>().First(s => AutomationProperties.GetName(s) == "画布比例");
        Click(watermark, "元素");
        Pump(window);
        Click(watermark, "图层");
        Pump(window);
        var layerTree = Assert.Single(watermark.GetVisualDescendants().OfType<DesignerLayerTree>());
        Click(watermark, "添加");
        Pump(window);
        Click(watermark, "画布");
        Pump(window);
        Assert.Same(canvasControl, watermark.GetVisualDescendants().OfType<TextBox>().First(s => AutomationProperties.GetName(s) == "画布比例"));
        Click(watermark, "图层");
        Pump(window);
        Assert.Same(layerTree, Assert.Single(watermark.GetVisualDescendants().OfType<DesignerLayerTree>()));
        Assert.True(await shell.PopPageAsync());
        await watermark.PendingDisposal;

        // 2. Color studio tab retention + in-place HSL & Curve updates
        Click(shell, "调色");
        var color = await OpenPageAsync<MobileColorStudioPage>(fixture);
        Click(color, "光影");
        Pump(window);
        var exposureSlider = NamedSlider(color, "曝光");
        Click(color, "HSL");
        Pump(window);
        var hueSlider = NamedSlider(color, "色相");
        color.SelectBand(WMHslBand.Blue);
        Pump(window);
        Assert.Same(hueSlider, NamedSlider(color, "色相"));
        Click(color, "曲线");
        Pump(window);
        var curveEditor = Assert.Single(color.GetVisualDescendants().OfType<ColorCurveEditor>());
        color.SelectCurveChannel(1);
        Pump(window);
        Assert.Same(curveEditor, Assert.Single(color.GetVisualDescendants().OfType<ColorCurveEditor>()));
        Click(color, "光影");
        Pump(window);
        Assert.Same(exposureSlider, NamedSlider(color, "曝光"));
        Assert.True(await shell.PopPageAsync());
        await color.PendingDisposal;

        // 3. Collage linear mode tab retention
        await shell.ToggleSelectionAsync(photos[1]);
        Click(shell, "拼图");
        var collage = await OpenPageAsync<MobileCollageStudioPage>(fixture);
        await collage.SetLinearModeAsync(true);
        Pump(window);
        Click(collage, "样式");
        Pump(window);
        var gapSlider = NamedSlider(collage, "照片间距");
        Click(collage, "排序");
        Pump(window);
        Click(collage, "样式");
        Pump(window);
        Assert.Same(gapSlider, NamedSlider(collage, "照片间距"));
        Assert.True(await shell.PopPageAsync());
        await collage.PendingDisposal;
    }

    private MobilePhotoEntry[] CreatePhotos(int count)
    {
        Directory.CreateDirectory(root);
        return Enumerable.Range(0, count).Select(index =>
        {
            var name = $"ui-{index + 1}.jpg";
            var path = Path.Combine(root, name);
            using var bitmap = new SKBitmap(180, 120);
            bitmap.Erase(new SKColor((byte)(40 + index * 50), 90, 160));
            using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 92);
            File.WriteAllBytes(path, data.ToArray());
            return new MobilePhotoEntry(name, name, name, path, data.Size, 1, 1, ".jpg", false, null);
        }).ToArray();
    }

    private async Task<Fixture> OpenGalleryAsync(MobilePhotoEntry[] photos,
        Func<WMTemplateMarketplaceQuery, CancellationToken, WMTemplateMarketplacePageResult>? search = null)
    {
        var storage = new Storage { Entries = photos, Materialize = p => p.SourceUriOrPath };
        var catalog = new MobileGalleryCatalog(root);
        await catalog.AddFolderAsync("default", new("local", "测试相册", root, MobileStorageVolumeKind.Internal, false, true, true));
        var services = MobileProfileAccountTests.Milestone4Services(root, storage, new NoopSink(),
            search is null ? null : q => search(q, CancellationToken.None));
        var app = new MobileV2ApplicationView(services, root, Path.Combine(root, "cache"));
        var window = new Window { Width = 393, Height = 850, Content = app };
        window.Show();
        await app.Privacy.ChooseAsync(true);
        await app.Privacy.PendingStartup;
        var shell = Assert.IsType<MobileGalleryShell>(app.Shell);
        await shell.PendingLoad;
        Pump(window);
        return new(window, app, shell);
    }

    private static async Task<T> OpenPageAsync<T>(Fixture fixture) where T : MobileStudioPage
    {
        await UntilAsync(fixture.Window, () => fixture.Shell.CurrentPage is T);
        var page = Assert.IsType<T>(fixture.Shell.CurrentPage);
        await page.Initialization;
        Pump(fixture.Window);
        return page;
    }

    private static Slider NamedSlider(Control root, string name) =>
        Assert.Single(root.GetVisualDescendants().OfType<Slider>(), s => AutomationProperties.GetName(s) == name);

    private static Control ControlById(Control root, string id) =>
        root.GetVisualDescendants().OfType<Control>().Single(c => AutomationProperties.GetAutomationId(c) == id);

    private static Button? FindButton(Control root, string name) =>
        root.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);

    private static void Click(Control root, string name)
    {
        var button = FindButton(root, name);
        Assert.True(button is { IsEffectivelyEnabled: true }, name);
        Click(button);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static async Task UntilAsync(Window window, Func<bool> done)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            Pump(window);
            if (done()) return;
            await Task.Delay(10);
        }
        Assert.True(done());
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(root))
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private sealed record Fixture(Window Window, MobileV2ApplicationView App, MobileGalleryShell Shell) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Window.Content = null;
            Window.Close();
            await App.DisposeAsync();
        }
    }

    private sealed class EmptyPicker : IWMPhotoPicker
    {
        public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token = default, WMPhotoPickerPresentation presentation = WMPhotoPickerPresentation.SystemPhotoPicker) =>
            Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([]);
    }

    private sealed class NoopSink : IWMExportSink
    {
        public Task<string> SaveAsync(string path, string name, WMExportFormat format, WMExportDestinationKind destination, CancellationToken token = default) =>
            Task.FromResult(path);
    }
}
