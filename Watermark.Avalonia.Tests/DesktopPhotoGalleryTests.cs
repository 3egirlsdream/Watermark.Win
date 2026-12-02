using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopPhotoGalleryTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("litograph-gallery-").FullName;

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
        var paths = new[] { Path.Combine(root, "first.png"), Path.Combine(root, "second.png") };
        using (var sample = new SKBitmap(48, 24))
        {
            sample.Erase(SKColors.SeaGreen);
            using var png = sample.Encode(SKEncodedImageFormat.Png, 90);
            foreach (var path in paths) File.WriteAllBytes(path, png.ToArray());
        }
        await catalog.UpdateAsync(_ => [PhotoGallery.Create("相机") with { Folders = [root], Files = [paths[0]] }]);
        var window = new PhotoWorkspaceWindow(workingRoot: root) { Width = 1200, Height = 780 };
        window.Show();
        try
        {
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            var select = window.GetVisualDescendants().OfType<NativeSelect>().Single(c => AutomationProperties.GetName(c) == "图库");
            var host = (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            await Until(() => select.Items.Count == 1);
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
            Assert.Contains(menu.OfType<MenuItem>(), m => Equals(m.Header, "复制文件路径"));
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
            Quick(paths[0], "重命名…").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => window.GetVisualDescendants().OfType<GalleryNameDialog>().Any());
            var dialog = window.GetVisualDescendants().OfType<GalleryNameDialog>().Single();
            dialog.GetVisualDescendants().OfType<TextBox>().Single().Text = "旅行 照片.png";
            var accept = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "确定");
            accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => Tiles().Any(b => AutomationProperties.GetName(b) == "旅行 照片.png"));
            var renamed = Path.Combine(root, "旅行 照片.png");
            Assert.False(File.Exists(paths[0]));
            Assert.Equal(renamed, Assert.Single((await catalog.ReadAsync())[0].Files));
            Quick(renamed, "制作副本").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => Tiles().Length == 3);
            Assert.True(File.Exists(Path.Combine(root, "旅行 照片 副本.png")));

            Button Quick(string path, string name)
            {
                var open = Tiles().Single(b => AutomationProperties.GetName(b) == Path.GetFileName(path));
                var tile = open.GetVisualAncestors().OfType<Control>().First(c => AutomationProperties.GetAutomationId(c) == "desktop-media-tile");
                tile.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent });
                var quick = tile.ContextMenu!.ItemsView.OfType<MenuItem>().First();
                quick.ApplyTemplate();
                return quick.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
            }
            Button[] Tiles() => strip.GetVisualDescendants().OfType<Button>()
                .Where(b => AutomationProperties.GetAutomationId(b) == "desktop-media-open").ToArray();
        }
        finally { window.Close(); await Until(() => !window.IsVisible); }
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
