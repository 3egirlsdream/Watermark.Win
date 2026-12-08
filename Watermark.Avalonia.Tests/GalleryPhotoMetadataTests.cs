using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Shared.Models;
using Xunit;
using static Watermark.Shared.Models.WMPhotoMetadataField;

namespace Watermark.Avalonia.Tests;

public sealed class GalleryPhotoMetadataTests
{
    [AvaloniaFact]
    public async Task SavingFromGalleryMenuUpdatesTheOriginalAndRefreshesOpenDetails()
    {
        var root = Directory.CreateTempSubdirectory();
        var photo = Path.Combine(root.FullName, "target.jpg");
        var raw = Path.Combine(root.FullName, "unsupported.dng");
        using (var bitmap = new SKBitmap(30, 20))
        using (var image = SKImage.FromBitmap(bitmap))
        using (var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 95))
            File.WriteAllBytes(photo, encoded.ToArray());
        File.WriteAllBytes(raw, [1, 2, 3]);
        var catalog = new PhotoGalleryCatalog(Path.Combine(root.FullName, "Galleries"));
        await catalog.UpdateAsync(_ => [PhotoGallery.Create("元数据测试") with { Files = [photo, raw] }]);

        var window = new PhotoWorkspaceWindow(workingRoot: root.FullName) { Width = 1440, Height = 850 };
        window.Show();
        try
        {
            var tabStrip = window.GetVisualDescendants().OfType<TabStrip>()
                .Single(item => AutomationProperties.GetName(item) == "图库");
            await WaitUntil(() => tabStrip.Items.OfType<GalleryTab>().Any(tab => tab.Name == "元数据测试"));
            tabStrip.SelectedItem = tabStrip.Items.OfType<GalleryTab>().Single(tab => tab.Name == "元数据测试");
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            await WaitUntil(() => strip.VisibleRows.Count == 2);
            MenuItem[] FileActions(string path) => strip.CreateMediaCommands!(path).OfType<MenuItem>()
                .Single(item => Equals(item.Header, "文件操作")).Items.OfType<MenuItem>().ToArray();
            Assert.DoesNotContain(FileActions(raw), item => Equals(item.Header, "编辑照片元数据…"));

            var commands = strip.CreateMediaCommands!(photo).OfType<MenuItem>().ToArray();
            commands.Single(item => Equals(item.Header, "详细信息")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitUntil(() => Find<Button>(window, "desktop-photo-metadata-edit").IsEffectivelyVisible);

            FileActions(photo).Single(item => Equals(item.Header, "编辑照片元数据…")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitUntil(() => window.GetVisualDescendants().OfType<GalleryPhotoMetadataDialog>().Any());
            window.UpdateLayout();
            await WaitUntil(() => window.GetVisualDescendants().OfType<TextBox>()
                .Any(input => AutomationProperties.GetAutomationId(input) == "gallery-metadata-Model"));
            var model = Find<TextBox>(window, "gallery-metadata-Model");
            model.Text = "新相机型号";
            var save = Find<Button>(window, "gallery-metadata-save");
            await WaitUntil(() => save.IsEnabled);
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            await WaitUntil(() => window.GetVisualDescendants().OfType<PhotoDetailsPanel>().Single()
                .GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "新相机型号"));
            Assert.Equal("新相机型号", WMPhotoMetadataEditor.Open(photo).Fields[Model]);
            Assert.Equal(2, strip.VisibleRows.Count);
            Assert.Single(root.GetFiles("*.jpg"));
        }
        finally
        {
            foreach (var dialog in window.GetVisualDescendants().OfType<GalleryPhotoMetadataDialog>()) dialog.RequestClose();
            window.Close();
            await WaitUntil(() => !window.IsVisible);
            root.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task PrefillingFromSourceRequiresSaveAndClearsFieldsMissingInSource()
    {
        var window = new Window { Width = 900, Height = 700 };
        var background = new Grid();
        var target = new WMPhotoMetadataEdit("target.jpg", new Dictionary<WMPhotoMetadataField, string>
        {
            [Make] = "Target", [Model] = "Original", [Iso] = "200"
        }, 100, DateTime.UtcNow);
        IReadOnlyDictionary<WMPhotoMetadataField, string>? saved = null;
        await using var dialog = new GalleryPhotoMetadataDialog(window, background, target,
            () => Task.FromResult<(string, IReadOnlyDictionary<WMPhotoMetadataField, string>)?>(("source.jpg",
                new Dictionary<WMPhotoMetadataField, string> { [Make] = "Source", [Iso] = "200", [Artist] = "Maker" })),
            changes => saved = changes);
        window.Content = new Grid { Children = { background, dialog } };
        window.Show();
        try
        {
            var model = Find<TextBox>(window, "gallery-metadata-Model");
            Assert.Equal("Original", model.Text);
            var save = Find<Button>(window, "gallery-metadata-save");
            Find<Button>(window, "gallery-metadata-copy").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => Find<TextBox>(window, "gallery-metadata-Make").Text == "Source" && save.IsEnabled);
            Assert.Equal("", model.Text);
            Assert.Null(saved);

            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(await dialog.Result.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.NotNull(saved);
            Assert.Equal("Source", saved[Make]);
            Assert.Equal("", saved[Model]);
            Assert.Equal("Maker", saved[Artist]);
            Assert.False(saved.ContainsKey(Iso));
        }
        finally { window.Close(); }
    }

    private static T Find<T>(Window window, string id) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static async Task WaitUntil(Func<bool> condition)
    {
        var timeout = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < timeout) await Task.Delay(15);
        Assert.True(condition());
    }
}
