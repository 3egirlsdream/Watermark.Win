using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Export;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

[Collection("Cube preset storage")]
public sealed class GalleryLutWorkflowTests
{
    [AvaloniaFact]
    public async Task ContextMenuAppliesCheckedPhotosAndRestoresOnePhotoForEditing()
    {
        var root = Directory.CreateTempSubdirectory("wm-gallery-lut-");
        var prior = Global.AppPath.PresetsFolder;
        Global.AppPath.PresetsFolder = Path.Combine(root.FullName, "Presets");
        var paths = new[] { "one.png", "two.png", "three.png" }.Select(f => Path.Combine(root.FullName, f)).ToArray();
        using var bitmap = new SKBitmap(48, 32);
        bitmap.Erase(SKColors.Coral);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        foreach (var path in paths) File.WriteAllBytes(path, data.ToArray());
        var catalog = new PhotoGalleryCatalog(Path.Combine(root.FullName, "Galleries"));
        await catalog.UpdateAsync(_ => [PhotoGallery.Create("测试") with { Files = paths }]);
        var custom = WMFilmLooks.CreatePresets().First();
        custom.Id = "my-provia";
        custom.Name = "我的 PROVIA";
        custom.Grade.Exposure = .5f;
        await new WMColorPresetLibrary().SaveAsync(custom, null);
        var window = new PhotoWorkspaceWindow(workingRoot: root.FullName) { Width = 1100, Height = 720 };
        try
        {
            window.Show();
            await Wait(() => Buttons(window, "打开图库 测试").Any());
            Click(Buttons(window, "打开图库 测试").Single());
            await Wait(() => Buttons(window, "one.png").Any());
            var gallery = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single(s => s.IsEffectivelyVisible);
            FastFileList.Tile Tile(string name) => Assert.IsType<FastFileList.Tile>(Buttons(gallery, name).Single());
            foreach (var name in new[] { "one.png", "two.png" })
                Tile(name).Check.IsChecked = true;
            await Wait(() => gallery.SelectedVisibleRows.Count() == 2);
            var target = Tile("three.png");
            target.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
            var lut = target.ContextMenu!.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "LUT"));
            lut.IsSubMenuOpen = true;
            await Wait(() => lut.Items.OfType<MenuItem>().Any(m => Equals(m.Header, custom.Name)));
            var choices = lut.Items.OfType<MenuItem>().Where(m => m.IsEnabled).ToArray();
            Assert.Equal(11, choices.Length);
            await Wait(() => choices.All(choice => choice.Icon is Control { Bounds.Width: > 0 }));
            var drawings = new HashSet<string>();
            foreach (var choice in choices)
            {
                var icon = Assert.IsType<FilmPresetIcon>(choice.Icon);
                Assert.False(icon.IsHitTestVisible);
                Assert.Equal(choice.Header, AutomationProperties.GetName(choice));
                using var iconBitmap = new RenderTargetBitmap(PixelSize.FromSize(icon.Bounds.Size, 1));
                iconBitmap.Render(icon);
                using var png = new MemoryStream();
                iconBitmap.Save(png);
                Assert.True(drawings.Add(Convert.ToBase64String(png.ToArray())), $"重复的菜单标识：{choice.Header}");
            }
            var labels = WMFilmLooks.CreatePresets().Select(p => p.Name).ToArray();
            Assert.All(labels, name => Assert.Contains(choices, choice => Equals(choice.Header, name)));
            choices.Single(m => Equals(m.Header, custom.Name)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            DesktopGalleryImageTool? Tool() => window.GetVisualDescendants().OfType<DesktopGalleryImageTool>().SingleOrDefault();
            await Wait(() => Tool()?.Host.Controller.GetGalleryColorAssignments().Count == 2 && Tool()?.CanOpenExport == true);
            var tool = Tool()!;
            var selector = tool.GetVisualDescendants().OfType<NativeSelect>().Single(c => AutomationProperties.GetName(c) == "调色风格");
            Assert.All(labels, name => Assert.Contains(selector.Items, item => item?.ToString() == name));
            Assert.Equal(new[] { "one.png", "two.png" }, tool.Host.Controller.State.Media.Select(m => m.DisplayName).Order().ToArray());
            Assert.Contains(tool.GetVisualDescendants().OfType<TextBlock>(), t => t.IsVisible && t.Text?.Contains("ProPhoto RGB") == true);
            await tool.MoveHistoryAsync(false);
            Assert.Empty(tool.Host.Controller.GetGalleryColorAssignments());
            await tool.MoveHistoryAsync(true);
            Assert.Equal(2, tool.Host.Controller.GetGalleryColorAssignments().Count);

            async Task Back()
            {
                var back = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "desktop-return-to-gallery");
                Click(back);
                await Wait(() => Tool() is null && gallery.GetVisualAncestors().Contains(window) && Buttons(gallery, "one.png").Any());
            }
            await Back();
            Click(Buttons(gallery, "one.png").Single());
            await Wait(() => Tool()?.CanOpenExport == true);
            var editor = Tool()!;
            Assert.Equal("one.png", Assert.Single(editor.Host.Controller.State.Media).DisplayName);
            var draft = editor.Host.Controller.State.ColorGradeTool.Draft;
            Assert.Equal(custom.Id, draft.Id);
            Assert.Equal(.5f, draft.Grade.Exposure);
            var exposure = editor.GetVisualDescendants().OfType<Slider>().Single(c => AutomationProperties.GetName(c) == "曝光");
            exposure.Value = 1;
            await Wait(() => editor.Host.Controller.State.HasTransientEdits);
            Click(editor.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "color-apply"));
            await Wait(() => !editor.Host.Controller.State.HasTransientEdits && editor.CanOpenExport);
            await Back();
            Click(Buttons(window, "导出").Single());
            await Wait(() => window.OwnedWindows.OfType<DesktopExportDialog>().Any(d => d.IsVisible));
            var export = window.OwnedWindows.OfType<DesktopExportDialog>().Single();
            Assert.Equal("导出调色图片", export.Title);
            Assert.Contains(export.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "导出 2 张调色图片");
            var restored = Tool()!.Host.Controller;
            foreach (var media in restored.State.Media)
            {
                await restored.SelectMediaAsync(media.Id);
                Assert.Equal(media.DisplayName == "one.png" ? 1f : .5f, restored.State.ColorGradeTool.Draft.Grade.Exposure);
            }
            export.Close();
            await Back();

            var removed = Tile("one.png");
            removed.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
            var lutMenu = removed.ContextMenu!.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "LUT"));
            var remove = lutMenu.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "移除 LUT"));
            Assert.True(remove.IsEnabled);
            remove.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            gallery.CloseMenus();

            var store = new AtomicGalleryJson<PhotoBrowserState>(Path.Combine(root.FullName, "Galleries", "browser.json"),
                PhotoBrowserJson.Default.PhotoBrowserState, PhotoBrowserState.Empty);
            using var saveTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while ((await store.ReadAsync()).ColorEdits.ContainsKey(paths[0])) await Task.Delay(15, saveTimeout.Token);
            Assert.Equal(paths[1], Assert.Single((await store.ReadAsync()).ColorEdits).Key);
            Assert.True(File.Exists(paths[0]));
            Assert.Null(Tool());
            Assert.Empty(Buttons(window, "返回图库"));

            removed = Tile("one.png");
            removed.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
            var updatedLutMenu = removed.ContextMenu!.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "LUT"));
            Assert.DoesNotContain(updatedLutMenu.Items.OfType<MenuItem>(), m => Equals(m.Header, "移除 LUT"));
            gallery.CloseMenus();
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.OfType<DesktopExportDialog>().ToArray()) dialog.Close();
            window.Close();
            await Wait(() => !window.IsVisible);
            Global.AppPath.PresetsFolder = prior;
            root.Delete(true);
        }
    }

    private static IEnumerable<Button> Buttons(Control root, string name) => root.GetVisualDescendants().OfType<Button>()
        .Where(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == name);
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Wait(Func<bool> predicate)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!predicate()) await Task.Delay(15, deadline.Token);
    }
}
