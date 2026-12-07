using Avalonia.Automation;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SkiaSharp;
using System.Reflection;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeTemplateLibraryTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-native-library", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IdenticalSave_PreservesTheReadyPreviewAndItsLease(bool nativeHost)
    {
        await using var host = new WMNativeTemplateLibraryHost(root);
        var canvas = Template("重复保存");
        await host.Store.SaveAsync(canvas, host.TemplatesRoot);
        File.SetLastWriteTimeUtc(host.ConfigPath(canvas.ID), DateTime.UtcNow.AddDays(-1));
        await host.Library.RefreshChangedAsync();
        await WaitForAsync(() => host.Library.Templates.SingleOrDefault()?.Src is { Length: > 0 });
        var first = Assert.Single(host.Library.Templates);
        var before = host.Metrics.Snapshot();
        var persisted = await File.ReadAllBytesAsync(host.ConfigPath(canvas.ID));
        for (var save = 0; save < 2; save++)
        {
            if (nativeHost) await host.SaveAsync(first.Canvas);
            else
            {
                await host.Library.UpdateFilesAsync(_ => host.Store.SaveAsync(first.Canvas, host.TemplatesRoot));
            }
            await host.Library.EnsurePreviewAsync(canvas.ID);
            await WaitForAsync(() => host.Library.Templates.SingleOrDefault()?.Src is { Length: > 0 });
            var current = Assert.Single(host.Library.Templates);
            Assert.Equal(persisted, await File.ReadAllBytesAsync(host.ConfigPath(canvas.ID)));
            Assert.Same(first.Canvas, current.Canvas);
            Assert.Equal(first.Src, current.Src);
            Assert.Equal(before.Calls, host.Metrics.Snapshot().Calls);
            Assert.Equal(1, host.Surfaces.Count);
            Assert.True(host.Surfaces.TryGet(first.Src, out _));
        }
    }

    [Fact]
    public async Task SameLengthConfigChange_WithPreservedTimestampStillReplacesThePreview()
    {
        await using var host = new WMNativeTemplateLibraryHost(root);
        var canvas = Template("内容变化");
        await host.Store.SaveAsync(canvas, host.TemplatesRoot);
        await host.Library.RefreshChangedAsync();
        await WaitForAsync(() => host.Library.Templates.SingleOrDefault()?.Src is { Length: > 0 });
        var first = Assert.Single(host.Library.Templates);
        var config = host.ConfigPath(canvas.ID);
        var timestamp = File.GetLastWriteTimeUtc(config);
        var json = await File.ReadAllTextAsync(config);
        var changed = json.Replace("#FFFFFFFF", "#102030FF", StringComparison.Ordinal);
        Assert.NotEqual(json, changed); Assert.Equal(json.Length, changed.Length);
        var before = host.Metrics.Snapshot();
        await File.WriteAllTextAsync(config, changed); File.SetLastWriteTimeUtc(config, timestamp);
        await host.Library.RefreshChangedAsync();
        await WaitForAsync(() => host.Library.Templates.SingleOrDefault()?.Src is { Length: > 0 } src && src != first.Src);
        var current = Assert.Single(host.Library.Templates);
        Assert.Equal("#102030FF", current.Canvas.BackgroundColor);
        Assert.Equal(before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay) + 1, host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay));
        Assert.Equal(before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode) + 1, host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));
        Assert.False(host.Surfaces.TryGet(first.Src, out _)); Assert.Equal(1, host.Surfaces.Count);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedLogoChangesRefreshOnlyItsCardAndRestoreTheCachedVariant(bool automatic)
    {
        var previousLogos = Global.AppPath.LogoesFolder;
        var logos = Path.Combine(root, "shared-icons");
        Directory.CreateDirectory(logos);
        Global.AppPath.LogoesFolder = logos + Path.DirectorySeparatorChar;
        try
        {
            await using var host = new WMNativeTemplateLibraryHost(root);
            var template = Template("公共图标");
            var sibling = Template("独立模板");
            var config = host.ConfigPath(template.ID);
            var folder = Path.GetDirectoryName(config)!;
            Directory.CreateDirectory(folder);
            var asset = Path.Combine(logos, automatic ? "fujifilm.png" : "badge.png");
            var red = await File.ReadAllBytesAsync(Photo("red.png", SKColors.Red));
            var blue = await File.ReadAllBytesAsync(Photo("blue.png", SKColors.Blue));
            var size = Math.Max(red.Length, blue.Length);
            Array.Resize(ref red, size);
            Array.Resize(ref blue, size);
            await File.WriteAllBytesAsync(asset, red);
            if (automatic) File.Copy(Photo("green.png", SKColors.Lime), Path.Combine(folder, "fallback.png"));
            template.Children.Add(new WMLogo
            {
                AutoSetLogo = automatic, Path = automatic ? "fallback.png" : "badge.png", Percent = 100,
                Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(0), Top = WMStyleLength.Percent(0),
                    Width = WMStyleLength.Percent(100), Height = WMStyleLength.Percent(100) }
            });
            await File.WriteAllTextAsync(config, Global.CanvasSerialize(template));
            await host.Store.SaveAsync(sibling, host.TemplatesRoot);
            await host.Library.RefreshChangedAsync();
            await WaitForAsync(() => host.Library.Templates.Count == 2 && host.Library.Templates.All(item => item.Src.Length > 0));
            var original = Find(template.ID).Src;
            var unaffected = Find(sibling.ID).Src;
            AssertRgb(original, SKColors.Red);

            var before = host.Metrics.Snapshot();
            var timestamp = File.GetLastWriteTimeUtc(asset);
            await File.WriteAllBytesAsync(asset, blue);
            File.SetLastWriteTimeUtc(asset, timestamp);
            await host.Library.RefreshTemplateAsync(config);
            Assert.NotEqual(original, Find(template.ID).Src);
            await WaitForAsync(() => Find(template.ID).Src.Length > 0);
            var updated = Find(template.ID).Src;
            AssertRgb(updated, SKColors.Blue);
            Assert.Equal(unaffected, Find(sibling.ID).Src);
            Assert.False(host.Surfaces.TryGet(original, out _));
            Assert.Equal(before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay) + 1,
                host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay));

            File.Delete(asset);
            await host.Library.RefreshChangedAsync();
            await WaitForAsync(() => Find(template.ID).Src is { Length: > 0 } src && src != updated);
            var fallback = Find(template.ID).Src;
            AssertRgb(fallback, automatic ? SKColors.Lime : SKColors.White);
            var afterRemoval = host.Metrics.Snapshot();
            await File.WriteAllBytesAsync(asset, blue);
            await host.Library.RefreshChangedAsync();
            await WaitForAsync(() => Find(template.ID).Src is { Length: > 0 } src && src != fallback);
            AssertRgb(Find(template.ID).Src, SKColors.Blue);
            Assert.Equal(unaffected, Find(sibling.ID).Src);
            foreach (var stage in new[] { WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
                Assert.Equal(afterRemoval.Calls.GetValueOrDefault(stage), host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
            Assert.Equal(2, host.Surfaces.Count);

            WMTemplateList Find(string id) => host.Library.Templates.Single(item => item.ID == id);
            void AssertRgb(string url, SKColor expected)
            {
                using var stream = host.Surfaces.OpenRead(url);
                using var image = SKBitmap.Decode(stream);
                var actual = image.GetPixel(image.Width / 2, image.Height / 2);
                Assert.InRange(Math.Abs(actual.Red - expected.Red), 0, 3);
                Assert.InRange(Math.Abs(actual.Green - expected.Green), 0, 3);
                Assert.InRange(Math.Abs(actual.Blue - expected.Blue), 0, 3);
            }
        }
        finally { Global.AppPath.LogoesFolder = previousLogos; }
    }

    [AvaloniaFact]
    public async Task AutomaticBrandChangeCreatesANewPosterAndKeepsPreviousOutputs()
    {
        var previousLogos = Global.AppPath.LogoesFolder;
        var logos = Path.Combine(root, "shared-icons");
        Directory.CreateDirectory(logos);
        Global.AppPath.LogoesFolder = logos + Path.DirectorySeparatorChar;
        try
        {
            var canvas = Template("自动品牌海报");
            canvas.Children.Add(new WMLogo
            {
                AutoSetLogo = true, Path = Photo("fallback.png", SKColors.Lime), Percent = 100,
                Style = new() { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(0), Top = WMStyleLength.Percent(0),
                    Width = WMStyleLength.Percent(100), Height = WMStyleLength.Percent(100) }
            });
            var brand = Path.Combine(logos, "fujifilm.png");
            File.Copy(Photo("red.png", SKColors.Red), brand);
            await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"));
            await host.CreateAsync();
            var edit = WMWorkspaceTemplateEdit.FromCanvas(canvas, null);
            var red = await ApplyAsync();
            Assert.Equal(SKColors.Red, Center(red));
            File.Copy(Photo("blue.png", SKColors.Blue), brand, overwrite: true);
            var blue = await ApplyAsync();
            Assert.NotEqual(red, blue);
            Assert.Equal(SKColors.Blue, Center(blue));
            Assert.Equal(blue, await ApplyAsync());
            File.Delete(brand);
            var fallback = await ApplyAsync();
            Assert.Equal(SKColors.Lime, Center(fallback));
            Assert.Equal(SKColors.Red, Center(red));
            Assert.Equal(SKColors.Blue, Center(blue));
            Assert.Equal(3, host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay));
            Assert.Equal(3, host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));

            async Task<string> ApplyAsync()
            {
                var mediaId = Assert.Single(await host.Controller.ApplyPosterAsync(edit, [], imagesFirst: false));
                return host.Controller.State.Media.Single(item => item.Id == mediaId).Artifact.FilePath;
            }

            static SKColor Center(string path)
            {
                using var bitmap = SKBitmap.Decode(path);
                return bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
            }
        }
        finally { Global.AppPath.LogoesFolder = previousLogos; }
    }

    [AvaloniaFact]
    public async Task WorkbenchAppliesUpdatedResourceAndReplacesOnlyThatCardPreview()
    {
        var document = Template("同路径素材");
        var unaffected = Template("独立模板");
        var data = Path.Combine(root, "resources");
        var templates = Path.Combine(data, "Templates");
        var folder = Path.Combine(templates, "archived-poster");
        Directory.CreateDirectory(folder);
        var asset = Path.Combine(folder, "badge.png");
        var red = await File.ReadAllBytesAsync(Photo("red.png", SKColors.Red));
        var blue = await File.ReadAllBytesAsync(Photo("blue.png", SKColors.Blue));
        var byteCount = Math.Max(red.Length, blue.Length);
        Array.Resize(ref red, byteCount);
        Array.Resize(ref blue, byteCount);
        await File.WriteAllBytesAsync(asset, red);
        document.Children.Add(new WMLogo { Path = "badge.png", Style = new() { Position = WMPosition.Absolute,
            Left = WMStyleLength.Percent(0), Top = WMStyleLength.Percent(0), Width = WMStyleLength.Percent(100),
            Height = WMStyleLength.Percent(100) } });
        var config = Path.Combine(folder, "config.json");
        await File.WriteAllTextAsync(config, Global.CanvasSerialize(document));
        await new WMTemplateStore().SaveAsync(unaffected, templates);
        var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "sessions"), libraryRoot: data);
        window.Show();
        try
        {
            await WaitForAsync(() => NativeDesignerTestAccess.Field(window, "initialized") is true);
            await window.EditGalleryPhotosAsync([Photo("subject.png", SKColors.White)]);
            var library = (WMNativeTemplateLibraryHost)NativeDesignerTestAccess.Field(window, "templateLibrary");
            var workspace = (WMNativeWorkspaceHost)NativeDesignerTestAccess.Field(window, "host");
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板");
            await WaitForAsync(() => library.Library.Templates.Count == 2 && library.Library.Templates.All(item => item.Src.Length > 0));
            var original = Find(document.ID);
            var other = Find(unaffected.ID);
            var before = library.Metrics.Snapshot();
            var stamp = File.GetLastWriteTimeUtc(asset);
            await File.WriteAllBytesAsync(asset, blue);
            File.SetLastWriteTimeUtc(asset, stamp);

            var oldPreview = workspace.Controller.State.PreviewUrl;
            window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == "desktop-titlebar-back")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            DesktopMenuTestAccess.SetWatermark(window, workspace.Controller.State.CurrentMedia!.DisplayName, document.Name);
            await WaitForAsync(() => workspace.Controller.State.TemplateId == document.ID && !workspace.Controller.State.HasTransientEdits &&
                workspace.Controller.State.Activity == WMWorkspaceActivity.PreviewReady && workspace.Controller.State.PreviewUrl != oldPreview);
            using (var bytes = workspace.Surfaces.OpenRead(workspace.Controller.State.PreviewUrl!))
            using (var result = SKBitmap.Decode(bytes))
                Assert.Equal(SKColors.Blue, result.GetPixel(result.Width / 2, result.Height / 2));
            Assert.NotSame(original.Canvas, Find(document.ID).Canvas);
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板");
            await WaitForAsync(() => Find(document.ID).Src is { Length: > 0 } src && src != original.Src);
            var current = Find(document.ID);
            Assert.Equal(config, current.Path);
            Assert.Equal(other.Src, Find(unaffected.ID).Src);
            Assert.False(library.Surfaces.TryGet(original.Src, out _));
            Assert.Equal(2, library.Surfaces.Count);
            using (var content = library.Surfaces.OpenRead(current.Src))
            using (var thumbnail = SKBitmap.Decode(content))
                Assert.True(thumbnail.GetPixel(thumbnail.Width / 2, thumbnail.Height / 2).Blue > 240);
            var after = library.Metrics.Snapshot();
            foreach (var stage in new[] { WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode, WMWorkspaceMetricStage.BlobCreate })
                Assert.Equal(before.Calls.GetValueOrDefault(stage) + 1, after.Calls.GetValueOrDefault(stage));
            var samePackage = await library.Library.RefreshTemplateAsync(config);
            Assert.Same(current.Canvas, samePackage!.Canvas);
            Assert.Single(workspace.Controller.State.Media);
            Assert.Equal(current.Src, Find(document.ID).Src);
            Assert.Equal(after.Calls, library.Metrics.Snapshot().Calls);

            WMTemplateList Find(string id) => library.Library.Templates.Single(item => item.ID == id);
        }
        finally { window.Close(); await WaitForAsync(() => !window.IsVisible); }
    }

    [AvaloniaFact]
    public async Task WorkbenchDesignerSave_GeneratesAndPublishesOneLibraryPreviewAndReleasesThePreviousSurface()
    {
        Assert.False(Global.IsMobile);
        var data = Path.Combine(root, "resources");
        var document = Template("单次预览");
        await new WMTemplateStore().SaveAsync(document, Path.Combine(data, "Templates"));
        var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "sessions"), libraryRoot: data);
        window.Show();
        try
        {
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板");
            await WaitForAsync(() => window.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == "编辑模板 单次预览"));
            var library = (WMNativeTemplateLibraryHost)typeof(PhotoWorkspaceWindow)
                .GetField("templateLibrary", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            await library.Library.EnsurePreviewAsync(document.ID);
            await WaitForAsync(() => Assert.Single(library.Library.Templates).Src.Length > 0);
            var previous = Assert.Single(library.Library.Templates).Src;
            var before = library.Metrics.Snapshot();
            window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "编辑模板 单次预览")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var canvas = (TemplateCanvas)typeof(PhotoWorkspaceWindow)
                .GetField("appliedCanvas", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            await WaitForAsync(() =>
            {
                window.UpdateLayout();
                return canvas is { IsEffectivelyVisible: true, CurrentFrame: not null }
                    && window.GetVisualDescendants().OfType<TextBox>().Any(input => input.IsEffectivelyVisible
                        && input.Bounds.Width > 0 && AutomationProperties.GetName(input) == "背景颜色");
            });
            Assert.Empty(window.GetVisualDescendants().OfType<DesktopTemplateDesigner>());
            var color = window.GetVisualDescendants().OfType<TextBox>().Single(input => AutomationProperties.GetName(input) == "背景颜色");
            color.BringIntoView(); Assert.True(color.Focus()); color.Text = "#102030FF";
            var save = window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "保存模板");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForAsync(() => !canvas.Editor!.IsDirty && !(bool)typeof(PhotoWorkspaceWindow)
                .GetField("editingApplied", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!);
            await library.Library.RefreshChangedAsync();
            await library.Library.EnsurePreviewAsync(document.ID);
            await WaitForAsync(() => Assert.Single(library.Library.Templates) is { Src.Length: > 0 } item
                && item.Canvas.BackgroundColor == "#102030FF");
            var after = library.Metrics.Snapshot();
            Assert.Equal(before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay) + 1, after.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay));
            Assert.Equal(before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode) + 1, after.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));
            Assert.Equal(before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.BlobCreate) + 1, after.Calls.GetValueOrDefault(WMWorkspaceMetricStage.BlobCreate));
            Assert.Equal(1, library.Surfaces.Count);
            Assert.False(library.Surfaces.TryGet(previous, out _));
            var ready = Assert.Single(library.Library.Templates);
            var json = await File.ReadAllBytesAsync(library.ConfigPath(document.ID));
            await WaitForAsync(() => save.IsEffectivelyEnabled);
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForAsync(() => !(bool)typeof(PhotoWorkspaceWindow)
                .GetField("editingApplied", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!);
            await library.Library.RefreshChangedAsync();
            await library.Library.EnsurePreviewAsync(document.ID);
            Assert.Equal(json, await File.ReadAllBytesAsync(library.ConfigPath(document.ID)));
            Assert.Equal(ready.Src, Assert.Single(library.Library.Templates).Src);
            Assert.Equal(after.Calls, library.Metrics.Snapshot().Calls);
            Assert.Equal(1, library.Surfaces.Count);
        }
        finally
        {
            var directEditor = (WMTemplateEditorState?)typeof(PhotoWorkspaceWindow)
                .GetField("directTemplateEditor", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window);
            directEditor?.MarkSaved();
            window.Close(); await WaitForAsync(() => !window.IsVisible);
        }
    }

    [Fact]
    public async Task ClosingLibrary_WaitsForTheCanonicalRenderAndNeverPublishesCanceledBytes()
    {
        var helper = new BlockingHelper(); var host = new WMNativeTemplateLibraryHost(root, helper);
        await host.Store.SaveAsync(Template("关闭中"), host.TemplatesRoot); await host.Library.RefreshChangedAsync();
        await helper.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var closing = host.DisposeAsync().AsTask(); await Task.Delay(20); Assert.False(closing.IsCompleted);
        helper.Complete.TrySetResult([1, 2, 3]); await closing.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, host.Surfaces.Count); Assert.Empty(host.Library.Templates);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => host.Library.RefreshChangedAsync());
    }

    [Fact]
    public async Task CanonicalLibrary_ReusesPreviewAndDiskCache_AndReleasesReplacedSurfaces()
    {
        var host = new WMNativeTemplateLibraryHost(root);
        var canvas = Template("海报");
        Directory.CreateDirectory(root); var photo = Photo("graphic.png", SKColors.Coral);
        canvas.Children.Add(new WMLogo { Path = photo, AutoSetLogo = false, Percent = 20, PNode = new WMPNode(0, "0"),
            Style = new WMStyle { Position = WMPosition.Absolute, Left = WMStyleLength.Percent(20), Top = WMStyleLength.Percent(20), Width = WMStyleLength.Percent(40), Height = WMStyleLength.Percent(40) } });
        await host.Store.SaveAsync(canvas, host.TemplatesRoot);
        var staging = Path.Combine(host.TemplatesRoot, ".in-progress.tmp"); Directory.CreateDirectory(staging);
        File.Copy(host.ConfigPath(canvas.ID), Path.Combine(staging, "config.json"));
        await host.Library.RefreshChangedAsync(); await WaitForAsync(() => host.Library.Templates.SingleOrDefault()?.Src is { Length: > 0 });
        var first = Assert.Single(host.Library.Templates); Assert.Equal(host.ConfigPath(canvas.ID), first.Path);
        var logo = Assert.IsType<WMLogo>(Assert.Single(first.Canvas.Children)); Assert.True(Path.IsPathRooted(logo.Path)); Assert.True(File.Exists(logo.Path));
        var before = host.Metrics.Snapshot(); Assert.Equal(1, before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay)); Assert.Equal(1, before.Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));
        await host.Library.RefreshChangedAsync(); await host.Library.EnsurePreviewAsync(canvas.ID);
        Assert.Equal(first.Src, Assert.Single(host.Library.Templates).Src); Assert.Equal(before.Calls, host.Metrics.Snapshot().Calls); Assert.Equal(1, host.Surfaces.Count);
        canvas.BackgroundColor = "#101010FF"; await host.Store.SaveAsync(canvas, host.TemplatesRoot); await host.Library.RefreshChangedAsync();
        await WaitForAsync(() => host.Library.Templates.SingleOrDefault()?.Src is { Length: > 0 } src && src != first.Src);
        var second = Assert.Single(host.Library.Templates); Assert.Equal(1, host.Surfaces.Count); Assert.False(host.Surfaces.TryGet(first.Src, out _));
        Assert.Equal(2, host.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay));
        await host.DisposeAsync(); Assert.Equal(0, host.Surfaces.Count);
        await using var reopened = new WMNativeTemplateLibraryHost(root); await reopened.Library.RefreshChangedAsync();
        await WaitForAsync(() => reopened.Library.Templates.SingleOrDefault()?.Src is { Length: > 0 });
        Assert.Equal(0, reopened.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Replay));
        Assert.Equal(0, reopened.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Encode));
        Assert.True(reopened.Surfaces.TryGet(Assert.Single(reopened.Library.Templates).Src, out var bytes));
        using var bitmap = SKBitmap.Decode(bytes.ToArray()); Assert.NotNull(bitmap);
    }

    [Fact]
    public async Task Import_UsesAtomicResourceStore_AndDoesNotReplaceAnExistingIdWithoutConsent()
    {
        await using var host = new WMNativeTemplateLibraryHost(root);
        var external = Path.Combine(root, "external"); Directory.CreateDirectory(external);
        var photo = Photo("source.png", SKColors.Blue); var canvas = Template("外部模板");
        canvas.Children.Add(new WMContainer { Path = photo, PNode = new WMPNode(0, "0"), Style = new WMStyle { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(100), Height = WMStyleLength.Percent(100) } });
        await host.Store.SaveAsync(canvas, external);
        var imported = await host.ImportAsync(Path.Combine(external, canvas.ID, "config.json")); Assert.Equal(canvas.ID, imported);
        var loaded = await WMTemplateDocument.LoadAsync(host.ConfigPath(imported));
        var resource = Assert.IsType<WMContainer>(Assert.Single(loaded.Children)).Path;
        Assert.StartsWith(Path.GetFullPath(host.TemplatesRoot), resource, StringComparison.OrdinalIgnoreCase); Assert.True(File.Exists(resource));
        var original = await File.ReadAllTextAsync(host.ConfigPath(imported));
        await Assert.ThrowsAsync<IOException>(() => host.ImportAsync(Path.Combine(external, canvas.ID, "config.json")));
        Assert.Equal(original, await File.ReadAllTextAsync(host.ConfigPath(imported)));
    }

    [Fact]
    public async Task LocalCreationAndRecoverableDeletion_PreserveResourcesAndRefuseConflictingRestores()
    {
        await using var host = new WMNativeTemplateLibraryHost(root);
        var missing = await host.Local.CreateLocalAsync(new("缺少主图", new WMCanvasSizing { Mode = WMCanvasSizingMode.FollowPrimary }, true, null)); Assert.False(missing.IsSuccess);
        var result = await host.Local.CreateLocalAsync(new("固定画布", new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }, false, null)); Assert.True(result.IsSuccess);
        var id = result.TemplateId!; var config = host.ConfigPath(id); var original = await File.ReadAllTextAsync(config);
        var deleted = await host.Local.DeleteLocalAsync(id); Assert.True(deleted.IsSuccess); Assert.False(File.Exists(config));
        Directory.CreateDirectory(Path.GetDirectoryName(config)!); await File.WriteAllTextAsync(config, "replacement");
        Assert.False((await host.Local.UndoDeleteLocalAsync(deleted.UndoToken!)).IsSuccess); Assert.Equal("replacement", await File.ReadAllTextAsync(config));
        File.Delete(config); Directory.Delete(Path.GetDirectoryName(config)!);
        Assert.True((await host.Local.UndoDeleteLocalAsync(deleted.UndoToken!)).IsSuccess); Assert.Equal(original, await File.ReadAllTextAsync(config));
        Assert.False((await host.Local.UndoDeleteLocalAsync(deleted.UndoToken!)).IsSuccess);
        await Assert.ThrowsAsync<ArgumentException>(() => host.Local.DeleteLocalAsync("../outside"));
    }

    [Fact]
    public async Task DocumentLoader_ReportsCorruptConfigurationsAndRejectsEscapingRelativeResources()
    {
        Directory.CreateDirectory(root); var config = Path.Combine(root, "config.json"); await File.WriteAllTextAsync(config, "{}");
        await Assert.ThrowsAsync<InvalidDataException>(() => WMTemplateDocument.LoadAsync(config));
        var canvas = Template("escape"); canvas.Children.Add(new WMLogo { Path = "../outside.png", Style = new WMStyle { Position = WMPosition.Absolute } });
        await File.WriteAllTextAsync(config, Global.CanvasSerialize(canvas)); await Assert.ThrowsAsync<InvalidDataException>(() => WMTemplateDocument.LoadAsync(config));
        Assert.IsType<WMLogo>(canvas.Children[0]).Path = "shared-brand.png";
        await File.WriteAllTextAsync(config, Global.CanvasSerialize(canvas));
        var loaded = await WMTemplateDocument.LoadAsync(config);
        Assert.Equal("shared-brand.png", Assert.IsType<WMLogo>(loaded.Children[0]).Path);
        await File.WriteAllTextAsync(config, Global.CanvasSerialize(canvas).Replace("\"ID\":", "\"id\":", StringComparison.Ordinal));
        Assert.Equal(canvas.ID, (await WMTemplateDocument.LoadAsync(config)).ID);
    }

    [AvaloniaFact]
    public async Task LibraryCards_FilterAndDispatchTheOriginalTemplate_WithCenteredActions()
    {
        var first = new WMTemplateList { ID = "ONE", Canvas = Template("夏天海报"), Src = "" }; var second = new WMTemplateList { ID = "TWO", Canvas = Template("冬季"), Src = "" };
        var controls = new TemplateLibraryControls(); var sidebar = new TemplateLibraryControls(sidebar: true);
        WMTemplateList? edited = null; WMTemplateList? applied = null;
        controls.EditRequested += item => edited = item; sidebar.ApplyRequested += item => applied = item;
        controls.Present([first, second], null, _ => null);
        sidebar.Present([first, second], null, _ => null);
        var window = new Window { Width = 1000, Height = 650, Content = controls }; window.Show();
        try
        {
            var search = Assert.Single(controls.GetVisualDescendants().OfType<TextBox>()); search.Text = "夏天";
            await Task.Delay(20);
            var buttons = controls.GetVisualDescendants().OfType<Button>().ToArray();
            Assert.DoesNotContain(buttons, b => AutomationProperties.GetName(b)?.Contains("冬季") == true);
            var edit = Assert.Single(buttons, b => AutomationProperties.GetName(b) == "编辑模板 夏天海报"); edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.Same(first, edited);
            Assert.All(buttons, b => Assert.Equal(VerticalAlignment.Center, b.VerticalContentAlignment));
            window.Content = sidebar;
            window.UpdateLayout();
            var sidebarSearch = Assert.Single(sidebar.GetVisualDescendants().OfType<TextBox>()); sidebarSearch.Text = "夏天";
            await Task.Delay(20);
            var sidebarButtons = sidebar.GetVisualDescendants().OfType<Button>().ToArray();
            Assert.DoesNotContain(sidebarButtons, b => AutomationProperties.GetName(b)?.Contains("冬季") == true);
            var apply = Assert.Single(sidebarButtons, b => AutomationProperties.GetName(b) == "应用模板 夏天海报"); apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert.Same(first, applied);
            Assert.All(sidebarButtons, b => Assert.Equal(VerticalAlignment.Center, b.VerticalContentAlignment));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ClosingWorkbench_RespectsUnsavedEditorCancellationAndCanCloseAfterSaving()
    {
        var data = Path.Combine(root, "resources");
        await new WMTemplateStore().SaveAsync(Template("关闭保护"), Path.Combine(data, "Templates"));
        var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "sessions"), libraryRoot: data); window.Show();
        try
        {
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板");
            await WaitForAsync(() => window.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == "编辑模板 关闭保护"));
            var edit = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "编辑模板 关闭保护");
            edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var canvas = (TemplateCanvas)typeof(PhotoWorkspaceWindow)
                .GetField("appliedCanvas", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            await WaitForAsync(() => canvas is { IsEffectivelyVisible: true, CurrentFrame: not null, IsHitTestVisible: true });
            Assert.Empty(window.GetVisualDescendants().OfType<DesktopTemplateDesigner>());
            var paletteToggle = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "组件、图层和布局");
            paletteToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForAsync(() => window.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetName(button) == "添加分割线" && button.IsEffectivelyVisible));
            Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "添加分割线")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForAsync(() => canvas.Editor!.IsDirty);
            IEnumerable<DesktopDesignerExitForm> Confirmations() => window.GetVisualDescendants().OfType<DesktopDesignerExitForm>();
            window.Close(); await WaitForAsync(() => Confirmations().Any());
            var confirmation = Assert.Single(Confirmations());
            Assert.Empty(window.OwnedWindows);
            var keepEditing = Assert.Single(confirmation.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "继续编辑");
            keepEditing.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await WaitForAsync(() => !Confirmations().Any());
            Assert.True(window.IsVisible); Assert.True(canvas.IsEffectivelyVisible);
            var save = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "保存模板");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForAsync(() => !canvas.Editor!.IsDirty && !(bool)typeof(PhotoWorkspaceWindow)
                .GetField("editingApplied", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!);
            var config = Directory.GetFiles(Path.Combine(data, "Templates"), "config.json", SearchOption.AllDirectories).Single();
            Assert.True(System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(config))!["Lines"]!.AsArray().Count > 0);
            window.Close();
            await WaitForAsync(() => !window.IsVisible);
        }
        finally { if (window.IsVisible) window.Close(); }
    }

    [AvaloniaFact]
    public async Task DesktopShell_FilmstripSplitterResizesTheMaterialPane()
    {
        var window = new PhotoWorkspaceWindow(workingRoot: root); window.Show();
        try
        {
            await WaitForAsync(() => NativeDesignerTestAccess.Field(window, "initialized") is true);
            await window.EditGalleryPhotosAsync([Photo("layout.png", SKColors.Coral)]);
            await WaitForAsync(() =>
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                return NativeDesignerTestAccess.Field(window, "mediaPaneAnimating") is false;
            });
            window.UpdateLayout();
            var splitter = Assert.Single(window.GetVisualDescendants().OfType<GridSplitter>(),
                control => AutomationProperties.GetAutomationId(control) == "workspace-media-splitter");
            var grid = Assert.IsType<Grid>(splitter.Parent);
            var before = grid.ColumnDefinitions[0].ActualWidth;
            var start = splitter.TranslatePoint(new Rect(splitter.Bounds.Size).Center, window)!.Value;
            var end = start + new Vector(60, 0);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            window.UpdateLayout();
            Assert.InRange(grid.ColumnDefinitions[0].ActualWidth - before, 55, 65);
        }
        finally { window.Close(); await WaitForAsync(() => !window.IsVisible); }
    }

    [AvaloniaFact]
    public async Task DesktopShell_OpensTheTemplateLibraryInTheCurrentWindow()
    {
        var window = new PhotoWorkspaceWindow(workingRoot: root); window.Show();
        try
        {
            Assert.Equal(OperatingSystem.IsWindows() ? "Litograph" : "轻影 / Watermark", window.Title);
            DesktopMenuTestAccess.Invoke(window, "desktop-titlebar-menu-templates", "我的模板");
            await WaitForAsync(() => window.GetVisualDescendants().OfType<TemplateLibraryControls>().Any(control => control.IsEffectivelyVisible));
            Assert.Empty(window.OwnedWindows);
        }
        finally { window.Close(); await WaitForAsync(() => !window.IsVisible); }
    }

    private static WMCanvas Template(string name) => new() { Name = name, LayoutSchemaVersion = 2, BackgroundColor = "#FFFFFFFF", ImageProperties = new WMImage { Show = false }, CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 } };
    private string Photo(string name, SKColor color) { Directory.CreateDirectory(root); var path = Path.Combine(root, name); using var bitmap = new SKBitmap(400, 300); bitmap.Erase(color); using var image = SKImage.FromBitmap(bitmap); using var bytes = image.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, bytes.ToArray()); return path; }
    private static async Task WaitForAsync(Func<bool> condition) { var until = DateTime.UtcNow.AddSeconds(15); while (!condition() && DateTime.UtcNow < until) await Task.Delay(10); Assert.True(condition()); }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
    private sealed class BlockingHelper : IWMWatermarkHelper
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<byte[]> Complete { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<byte[]> GenerationAsync(WMCanvas canvas, WMZipedTemplate? ziped, bool isPreview, bool designMode = false) { Entered.TrySetResult(); return Complete.Task; }
        public byte[] Generation(WMCanvas canvas, WMZipedTemplate? ziped, bool isPreview, bool designMode = false) => throw new NotSupportedException();
        public Task<WMDesignRenderResult> GenerationDesignPreviewAsync(WMCanvas canvas, WMZipedTemplate? ziped, CancellationToken token = default) => throw new NotSupportedException();
        public Task<byte[]> SplitImages(List<string> images, bool horizon, bool preview) => throw new NotSupportedException();
    }
}
