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
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopAssetWatermarkHoverTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-asset-wm-hover", Guid.NewGuid().ToString("N"));

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RightClickAppliesOneTemplateToTheCountedPhotos(bool gallery)
    {
        var paths = new[] { "lake-1.png", "lake-2.png", "lake-3.png", "forest.png" }.Select(n => Photo(n, SKColors.Green)).ToArray();
        var data = Path.Combine(root, "resources");
        var template = WatermarkTemplate("批量测试", "#D93025FF");
        await new WMTemplateStore().SaveAsync(template, Path.Combine(data, "Templates"));
        if (gallery)
            await new Galleries.PhotoGalleryCatalog(Path.Combine(root, "Galleries"))
                .UpdateAsync(_ => [Galleries.PhotoGallery.Create("图库") with { Files = paths }]);
        var window = new PhotoWorkspaceWindow(workingRoot: root, libraryRoot: data) { Width = 1280, Height = 820 };
        window.Show();
        try
        {
            var host = Field<WMNativeWorkspaceHost>(window, "host");
            var controller = host.Controller;
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            await WaitForAsync(() => Field<bool>(window, "initialized")
                && Field<WMNativeTemplateLibraryHost>(window, "templateLibrary").Library.Templates.Count == 1);
            if (gallery)
            {
                var tabs = window.GetVisualDescendants().OfType<TabStrip>().Single(t => AutomationProperties.GetName(t) == "图库");
                await WaitForAsync(() => tabs.Items.Count == 2);
                tabs.SelectedIndex = 0;
            }
            else
            {
                await controller.ImportMediaAsync(paths.Select(Source).ToArray());
                await controller.SelectMediaAsync(controller.State.Media.Single(m => m.DisplayName == "lake-3.png").Id);
                await controller.SetAllMediaSelectionAsync(false, controller.SessionGeneration);
            }
            await WaitForAsync(() => strip.VisibleRows.Count == paths.Length && !strip.SelectedVisibleRows.Any());
            Assert.Equal("设置水印", OpenMenu().Header);
            strip.CloseMenus();
            Check("forest.png");
            await WaitForAsync(() => strip.SelectedVisibleRows.Count() == 1);
            FilterByName("lake");
            await WaitForAsync(() => strip.VisibleRows.Count == 3 && !strip.SelectedVisibleRows.Any());
            for (var i = 0; i < 2; i++)
            {
                Check(Path.GetFileName(paths[i]));
                await WaitForAsync(() => strip.SelectedVisibleRows.Count() == i + 1);
                if (i == 0)
                {
                    Assert.Equal("设置水印（已选 1 张）", OpenMenu().Header);
                    strip.CloseMenus();
                }
            }
            var menu = OpenMenu();
            Assert.Equal("设置水印（已选 2 张）", menu.Header);
            var version = controller.State.PreviewVersion;
            menu.Items.OfType<MenuItem>().Single().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            strip.CloseMenus();
            await WaitForAsync(() => controller.State.Media.Count(m => controller.GetMediaTemplateId(m.Id) == template.ID) == 2
                && Field<HashSet<(long, string)>>(window, "assetWatermarkChanges").Count == 0);
            Assert.Equal(new[] { "lake-1.png", "lake-2.png" }, controller.State.Media
                .Where(m => controller.GetMediaTemplateId(m.Id) == template.ID).Select(m => m.DisplayName).Order().ToArray());
            if (gallery) Assert.Equal(2, controller.State.Media.Count);
            else Assert.Equal(version, controller.State.PreviewVersion);
            Assert.True(OpenMenu().Items.OfType<MenuItem>().Single(i => AutomationProperties.GetAutomationId(i) == "desktop-media-watermark-option").IsChecked);
            strip.CloseMenus();
            FilterByName("");
            await WaitForAsync(() => strip.SelectedVisibleRows.Count() == 3);
            var mixed = OpenMenu();
            Assert.Equal("设置水印（已选 3 张）", mixed.Header);
            Assert.False(mixed.Items.OfType<MenuItem>().Single(i => AutomationProperties.GetAutomationId(i) == "desktop-media-watermark-option").IsChecked);
            strip.CloseMenus();

            if (gallery)
            {
                var back = window.GetVisualDescendants().OfType<Button>()
                    .Single(b => AutomationProperties.GetAutomationId(b) == "desktop-return-to-gallery");
                back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitForAsync(() => Field<bool>(window, "galleryMode") && strip.VisibleRows.Count == paths.Length);

                var current = controller.State.CurrentMediaId;
                var background = controller.State.Media.Single(m => m.Id != current);
                var watermarkMenu = OpenPhotoMenu(background.DisplayName).ItemsView.OfType<MenuItem>()
                    .Single(item => AutomationProperties.GetAutomationId(item) == "desktop-media-set-watermark");
                var remove = watermarkMenu.Items.OfType<MenuItem>()
                    .Single(item => Equals(item.Header, "移除水印"));
                Assert.True(remove.IsEnabled);
                remove.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                strip.CloseMenus();
                await WaitForAsync(() => controller.GetMediaTemplateId(background.Id) is null
                    && Field<HashSet<(long, string)>>(window, "assetWatermarkChanges").Count == 0);
                var updatedWatermarkMenu = OpenPhotoMenu(background.DisplayName).ItemsView.OfType<MenuItem>()
                    .Single(item => AutomationProperties.GetAutomationId(item) == "desktop-media-set-watermark");
                Assert.DoesNotContain(updatedWatermarkMenu.Items.OfType<MenuItem>(), item => Equals(item.Header, "移除水印"));
                strip.CloseMenus();
                Assert.True(Field<bool>(window, "galleryMode"));
                Assert.Equal(current, controller.State.CurrentMediaId);
                Assert.Equal(template.ID, controller.GetMediaTemplateId(current!));
                Assert.Equal(3, strip.SelectedVisibleRows.Count());
            }
            else
            {
                await controller.SetAllMediaSelectionAsync(false, controller.SessionGeneration);
                await WaitForAsync(() => !strip.SelectedVisibleRows.Any());
                var single = OpenMenu();
                Assert.Equal("设置水印", single.Header);
                single.Items.OfType<MenuItem>().Single(i => AutomationProperties.GetAutomationId(i) == "desktop-media-watermark-option").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                strip.CloseMenus();
                await WaitForAsync(() => controller.State.TemplateId == template.ID
                    && controller.State.Activity == WMWorkspaceActivity.PreviewReady);
                Assert.Null(controller.GetMediaTemplateId(controller.State.Media.Single(m => m.DisplayName == "forest.png").Id));
            }

            void Check(string name) => strip.GetVisualDescendants().OfType<CheckBox>()
                .Single(c => AutomationProperties.GetName(c) == "选择 " + name).IsChecked = true;

            void FilterByName(string query)
            {
                strip.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "筛选")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                var panel = strip.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen).Child!;
                panel.GetVisualDescendants().OfType<TextBox>().Single(c => AutomationProperties.GetName(c) == "关键词").Text = query;
                panel.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "应用筛选"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }

            MenuItem OpenMenu() => OpenPhotoMenu("lake-3.png").ItemsView.OfType<MenuItem>()
                .Single(m => AutomationProperties.GetAutomationId(m) == "desktop-media-set-watermark");

            ContextMenu OpenPhotoMenu(string name)
            {
                window.UpdateLayout();
                var button = strip.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
                button.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
                return button.ContextMenu!;
            }
        }
        finally { window.Close(); await WaitForAsync(() => !window.IsVisible); }
    }

    [AvaloniaFact]
    public async Task AssetListHoverDoesNotTriggerPreview_OnlyWatermarkSubmenuItemHoverPreviewsAndReusesCache()
    {
        var data = Path.Combine(root, "resources");
        var templatesDir = Path.Combine(data, "Templates");
        var redTemplate = WatermarkTemplate("模板A红", "#D93025FF");
        var blueTemplate = WatermarkTemplate("模板B蓝", "#1A73E8FF");
        await new WMTemplateStore().SaveAsync(redTemplate, templatesDir);
        await new WMTemplateStore().SaveAsync(blueTemplate, templatesDir);

        var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "sessions"), libraryRoot: data)
        {
            Width = 1280,
            Height = 820
        };
        window.Show();
        try
        {
            var host = Field<WMNativeWorkspaceHost>(window, "host");
            var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");
            var hoverPanel = Field<Border>(window, "assetHoverPanel");
            var hoverImage = Field<Image>(window, "assetHoverImage");
            var hoverWatermark = Field<TextBlock>(window, "assetHoverWatermark");
            var hoverLayer = Field<Canvas>(window, "assetHoverLayer");
            var mediaStrip = Assert.Single(window.GetVisualDescendants().OfType<DesktopMediaStrip>());

            await WaitForAsync(() => Field<bool>(window, "initialized") && library.Library.Templates.Count == 2);

            await host.Controller.ImportMediaAsync([Source(Photo("sample.png", SKColors.ForestGreen))]);
            await WaitForAsync(() => host.Controller.State.Media.Count == 1
                && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
            window.UpdateLayout();

            var mediaId = Assert.Single(host.Controller.State.Media).Id;

            // The controller publishes PreviewReady before the queued media strip refresh.
            await WaitForAsync(() =>
            {
                window.UpdateLayout();
                return mediaStrip.GetVisualDescendants().OfType<Control>().Any(c =>
                    AutomationProperties.GetAutomationId(c) == "desktop-media-open");
            });

            // 1. Hovering an item in the asset list (Grid view) must NOT trigger hover preview.
            var gridTile = Assert.Single(mediaStrip.GetVisualDescendants().OfType<Control>(),
                c => AutomationProperties.GetAutomationId(c) == "desktop-media-open");
            window.MouseMove(Center(gridTile, window));
            window.UpdateLayout();
            await Task.Delay(350);
            Assert.False(hoverPanel.IsVisible);
            Assert.Equal(0, host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.MediaHoverPreview));

            // 2. Hovering an item in List view must NOT trigger hover preview either.
            mediaStrip.IsListView = true;
            window.UpdateLayout();
            var listTile = Assert.Single(mediaStrip.GetVisualDescendants().OfType<Control>(),
                c => AutomationProperties.GetAutomationId(c) == "desktop-media-open");
            window.MouseMove(Center(listTile, window));
            window.UpdateLayout();
            await Task.Delay(350);
            Assert.False(hoverPanel.IsVisible);
            Assert.Equal(0, host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.MediaHoverPreview));

            // Switch back to Grid view for context menu test.
            mediaStrip.IsListView = false;
            window.UpdateLayout();
            var tile = Assert.Single(mediaStrip.GetVisualDescendants().OfType<Control>(),
                c => AutomationProperties.GetAutomationId(c) == "desktop-media-open");
            var menu = Assert.IsType<ContextMenu>(tile.ContextMenu);

            // 3. Right-click tile to open context menu and "设置水印" submenu — still no preview until hovering a watermark item.
            var tileCenter = Center(tile, window);
            window.MouseDown(tileCenter, MouseButton.Right);
            window.MouseUp(tileCenter, MouseButton.Right);
            window.UpdateLayout();
            var menuItems = menu.ItemsView.OfType<MenuItem>().ToArray();
            var setWatermark = Assert.Single(menuItems,
                item => AutomationProperties.GetAutomationId(item) == "desktop-media-set-watermark");
            var watermarkItems = setWatermark.Items.OfType<MenuItem>()
                .Where(item => AutomationProperties.GetAutomationId(item) == "desktop-media-watermark-option")
                .ToArray();
            Assert.Equal(2, watermarkItems.Length);
            Assert.False(hoverPanel.IsVisible);

            // Hovering non-watermark items in the context menu must NOT trigger preview.
            foreach (var nonWatermarkItem in menuItems)
            {
                RaiseMouseEnter(nonWatermarkItem);
                await Task.Delay(200);
                Assert.False(hoverPanel.IsVisible);
                RaiseMouseExit(nonWatermarkItem);
            }

            setWatermark.IsSubMenuOpen = true;
            window.UpdateLayout();
            await WaitForAsync(() => watermarkItems.All(item => item.IsEffectivelyVisible && item.Bounds.Width > 0));
            await Task.Delay(250);
            Assert.False(hoverPanel.IsVisible);

            // 4. Hovering the first watermark item previews THAT watermark without mutating session state.
            var redItem = Assert.Single(watermarkItems, item => (string?)item.Header == "模板A红");
            var blueItem = Assert.Single(watermarkItems, item => (string?)item.Header == "模板B蓝");
            var metricsBeforeRed = host.Metrics.Snapshot();

            RaiseMouseEnter(redItem);
            await WaitForAsync(() => hoverPanel.IsVisible && hoverWatermark.Text == "模板A红" && hoverImage.Source is not null);
            Assert.Null(host.Controller.GetMediaTemplateId(mediaId));
            Assert.False(host.Controller.State.HasTransientEdits);
            Assert.Equal(metricsBeforeRed.Calls.GetValueOrDefault(WMWorkspaceMetricStage.MediaHoverPreview) + 1,
                host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.MediaHoverPreview));
            var redSample = SampleCornerPixel(Assert.IsType<global::Avalonia.Media.Imaging.Bitmap>(hoverImage.Source));
            Assert.True(redSample.Red > 180 && redSample.Blue < 80, $"Expected red watermark preview, got {redSample}");
            var redCenter = SampleCenterPixel(Assert.IsType<global::Avalonia.Media.Imaging.Bitmap>(hoverImage.Source));
            Assert.True(redCenter.Green > 100 && redCenter.Red < 80, $"Expected green photo in center, got {redCenter}");

            // Preview card is positioned outside the submenu item when there is horizontal room.
            if (redItem.TranslatePoint(new Point(redItem.Bounds.Width, 0), hoverLayer) is { } redRight)
                Assert.True(Canvas.GetLeft(hoverPanel) >= redRight.X);

            var redPreviewBitmap = hoverImage.Source;

            // 5. Moving to the second watermark item switches the preview to that watermark.
            RaiseMouseExit(redItem);
            Assert.False(hoverPanel.IsVisible);

            RaiseMouseEnter(blueItem);
            await WaitForAsync(() => hoverPanel.IsVisible && hoverWatermark.Text == "模板B蓝" && hoverImage.Source is not null);
            Assert.NotSame(redPreviewBitmap, hoverImage.Source);
            Assert.Null(host.Controller.GetMediaTemplateId(mediaId));
            var blueSample = SampleCornerPixel(Assert.IsType<global::Avalonia.Media.Imaging.Bitmap>(hoverImage.Source));
            Assert.True(blueSample.Blue > 180 && blueSample.Red < 80, $"Expected blue watermark preview, got {blueSample}");

            // 6. Re-hovering the first watermark item hits the preview cache without encoding again.
            var metricsBeforeSecondRed = host.Metrics.Snapshot();
            RaiseMouseExit(blueItem);
            Assert.False(hoverPanel.IsVisible);

            RaiseMouseEnter(redItem);
            await WaitForAsync(() => hoverPanel.IsVisible && hoverWatermark.Text == "模板A红" && hoverImage.Source is not null);
            Assert.Equal(metricsBeforeSecondRed.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode),
                host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));

            // 7. Closing the submenu / context menu hides the preview immediately.
            setWatermark.IsSubMenuOpen = false;
            window.UpdateLayout();
            Assert.False(hoverPanel.IsVisible);

            menu.Close();
            window.UpdateLayout();
            Assert.False(hoverPanel.IsVisible);
        }
        finally
        {
            window.Close();
            await WaitForAsync(() => !window.IsVisible);
        }
    }

    [AvaloniaFact]
    public async Task UnopenedGalleryPhotoPreviewsWatermarkInFullWidthBrowser()
    {
        var path = Photo("gallery.png", SKColors.Green);
        var catalog = new Galleries.PhotoGalleryCatalog(Path.Combine(root, "Galleries"));
        await catalog.UpdateAsync(_ => [Galleries.PhotoGallery.Create("图库") with { Files = [path] }]);
        var libraryRoot = Path.Combine(root, "resources");
        await new WMTemplateStore().SaveAsync(WatermarkTemplate("红色", "#D93025FF"), Path.Combine(libraryRoot, "Templates"));
        var window = new PhotoWorkspaceWindow(workingRoot: root, libraryRoot: libraryRoot);
        window.Show();
        try
        {
            var library = Field<WMNativeTemplateLibraryHost>(window, "templateLibrary");
            var host = Field<WMNativeWorkspaceHost>(window, "host");
            var select = window.GetVisualDescendants().OfType<TabStrip>().Single(c => AutomationProperties.GetName(c) == "图库");
            await WaitForAsync(() => select.Items.Count == 2 && library.Library.Templates.Count == 1);
            select.SelectedIndex = 0;
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            await WaitForAsync(() => strip.GetVisualDescendants().OfType<Button>().Any(b => AutomationProperties.GetName(b) == "gallery.png"));
            var tile = strip.GetVisualDescendants().OfType<Control>().Single(c => AutomationProperties.GetAutomationId(c) == "desktop-media-open");
            tile.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
            var set = tile.ContextMenu!.ItemsView.OfType<MenuItem>().Single(m => Equals(m.Header, "设置水印"));
            set.IsSubMenuOpen = true;
            var option = set.Items.OfType<MenuItem>().Single();
            await WaitForAsync(() => option.IsEffectivelyVisible && option.Bounds.Width > 0);
            RaiseMouseEnter(option);
            await WaitForAsync(() => Field<Border>(window, "assetHoverPanel").IsVisible);
            Assert.Empty(host.Controller.State.Media);
            Assert.True(select.IsEffectivelyVisible);
            tile.ContextMenu.Close();
            Assert.False(Field<Border>(window, "assetHoverPanel").IsVisible);
        }
        finally { window.Close(); await WaitForAsync(() => !window.IsVisible); }
    }

    private static void RaiseMouseEnter(Control target)
    {
        var pointer = new global::Avalonia.Input.Pointer(1, PointerType.Mouse, isPrimary: true);
        var properties = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other);
        target.RaiseEvent(new PointerEventArgs(InputElement.PointerEnteredEvent, target, pointer, target, new Point(4, 4), 0, properties, KeyModifiers.None));
    }

    private static void RaiseMouseExit(Control target)
    {
        var pointer = new global::Avalonia.Input.Pointer(1, PointerType.Mouse, isPrimary: true);
        var properties = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other);
        target.RaiseEvent(new PointerEventArgs(InputElement.PointerExitedEvent, target, pointer, target, new Point(-4, -4), 0, properties, KeyModifiers.None));
    }

    private static SKColor SampleCornerPixel(global::Avalonia.Media.Imaging.Bitmap bitmap) =>
        SamplePixel(bitmap, (decoded) => (2, 2));

    private static SKColor SampleCenterPixel(global::Avalonia.Media.Imaging.Bitmap bitmap) =>
        SamplePixel(bitmap, (decoded) => (decoded.Width / 2, decoded.Height / 2));

    private static SKColor SamplePixel(global::Avalonia.Media.Imaging.Bitmap bitmap, Func<SKBitmap, (int X, int Y)> select)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        stream.Position = 0;
        using var decoded = SKBitmap.Decode(stream);
        Assert.NotNull(decoded);
        var (x, y) = select(decoded);
        return decoded.GetPixel(x, y);
    }

    private static Point Center(Control control, Visual relativeTo) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), relativeTo)!.Value;

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static WMCanvas WatermarkTemplate(string name, string backgroundColor) => new()
    {
        Name = name,
        LayoutSchemaVersion = 2,
        BackgroundColor = backgroundColor,
        ImageProperties = new WMImage { Show = false },
        CanvasSizing = new WMCanvasSizing
        {
            Mode = WMCanvasSizingMode.Fixed,
            ReferenceWidth = 400,
            ReferenceHeight = 300
        }
    };

    private string Photo(string name, SKColor color)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, name);
        using var bitmap = new SKBitmap(240, 80);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, bytes.ToArray());
        return path;
    }

    private static IWMPhotoImportSource Source(string path) =>
        new WMPhotoImportSource(Path.GetFileName(path), _ => Task.FromResult<Stream>(File.OpenRead(path)));

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!condition() && DateTime.UtcNow < until) await Task.Delay(15);
        Assert.True(condition());
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
}
