using SkiaSharp;
using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeTemplateFileUpdateTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-template-update-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Import_RechecksReplacementPermissionAfterDrainingAReader(bool replaceExisting)
    {
        var helper = new FileReaderHelper(false);
        await using var host = await CreateReadingHostAsync(helper);
        var incoming = Document(); incoming.Name = "incoming"; incoming.Path = Path.Combine(root, "照片.png");
        var external = Path.Combine(root, "external");
        await new WMTemplateStore().SaveAsync(incoming, external);
        var source = Path.Combine(external, incoming.ID, "config.json");
        Assert.False(File.Exists(host.ConfigPath(incoming.ID)));
        // Observe the actual cancellation request to prove that import passed its initial
        // existence check and is waiting for the non-cancelable native reader to drain.
        var cancellation = (CancellationTokenSource)typeof(WMTemplateLibraryService)
            .GetField("workerCancellation", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host.Library)!;
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var observation = cancellation.Token.Register(() => paused.TrySetResult());
        var importing = host.ImportAsync(source, replaceExisting);
        string existingJson;
        try
        {
            await paused.Task.WaitAsync(TimeSpan.FromSeconds(15));
            // Another filesystem owner publishes the same ID while the preview still owns
            // its old file. This must not silently turn an import into an approved replace.
            var existing = Document(); existing.ID = incoming.ID; existing.Name = "existing";
            existing.Path = incoming.Path;
            await host.Store.SaveAsync(existing, host.TemplatesRoot);
            existingJson = await File.ReadAllTextAsync(host.ConfigPath(incoming.ID));
        }
        finally { helper.Release.TrySetResult(); }
        if (replaceExisting) Assert.Equal(incoming.ID, await importing.WaitAsync(TimeSpan.FromSeconds(15)));
        else
        {
            await Assert.ThrowsAsync<IOException>(() => importing);
            Assert.Equal(existingJson, await File.ReadAllTextAsync(host.ConfigPath(incoming.ID)));
        }
        Assert.Equal(replaceExisting ? "incoming" : "existing", (await WMTemplateDocument.LoadAsync(host.ConfigPath(incoming.ID))).Name);
    }

    [Fact]
    public async Task ConfirmedImport_UsesTheIndexedFolderAndTheDocumentShownForConfirmation()
    {
        await using var host = new WMNativeTemplateLibraryHost(root);
        var (local, path) = await AddRenamedTemplateAsync(host);
        var other = Document();
        await host.Store.SaveAsync(other, host.TemplatesRoot);
        var untouched = await File.ReadAllTextAsync(host.ConfigPath(other.ID));
        var incoming = Document();
        incoming.ID = local.ID;
        incoming.Name = "待确认导入的模板";
        var source = Path.Combine(root, "selected.json");
        await File.WriteAllTextAsync(source, Global.CanvasSerialize(incoming));
        var confirmed = 0;
        var imported = await host.ImportWithConfirmationAsync(source, async name =>
        {
            Assert.Equal(incoming.Name, name);
            confirmed++;
            var replacedFile = Document();
            replacedFile.ID = other.ID;
            replacedFile.Name = "后来写入来源文件的模板";
            await File.WriteAllTextAsync(source, Global.CanvasSerialize(replacedFile));
            return true;
        });
        Assert.Equal(1, confirmed);
        Assert.Equal(local.ID, imported);
        Assert.Equal(incoming.Name, (await WMTemplateDocument.LoadAsync(path)).Name);
        Assert.Equal(untouched, await File.ReadAllTextAsync(host.ConfigPath(other.ID)));
        Assert.False(File.Exists(host.ConfigPath(local.ID)));
        Assert.Equal(path, host.Library.Templates.Single(item => item.ID == local.ID).Path);
    }

    [Fact]
    public async Task IndexedImport_RejectsConcurrentEditsAndStillAllowsRetryWithANewConfirmation()
    {
        await using var host = new WMNativeTemplateLibraryHost(root);
        var (local, path) = await AddRenamedTemplateAsync(host);
        var original = await File.ReadAllTextAsync(path);
        var incoming = Document();
        incoming.ID = local.ID;
        incoming.Name = "将要导入";
        var source = Path.Combine(root, "selected.json");
        await File.WriteAllTextAsync(source, Global.CanvasSerialize(incoming));
        Assert.Null(await host.ImportWithConfirmationAsync(source, _ => Task.FromResult(false)));
        Assert.Equal(original, await File.ReadAllTextAsync(path));

        local.Name = "用户同时保存的新配置";
        var newer = Global.CanvasSerialize(local);
        await Assert.ThrowsAsync<IOException>(() => host.ImportWithConfirmationAsync(source, async _ =>
        {
            await File.WriteAllTextAsync(path, newer);
            return true;
        }));
        Assert.Equal(newer, await File.ReadAllTextAsync(path));
        Assert.Equal(local.ID, await host.ImportWithConfirmationAsync(source, _ => Task.FromResult(true)));
        Assert.Equal(incoming.Name, (await WMTemplateDocument.LoadAsync(path)).Name);
        Assert.False(File.Exists(host.ConfigPath(local.ID)));
        Assert.Single(Directory.EnumerateDirectories(host.TemplatesRoot));
    }

    [Fact]
    public async Task IndexedCommands_LeaveAReplacementWithADifferentIdInItsFolder()
    {
        await using var host = new WMNativeTemplateLibraryHost(root);
        var (local, path) = await AddRenamedTemplateAsync(host);
        var indexed = Assert.Single(host.Library.Templates);
        var replacement = Global.CanvasSerialize(Document());
        await File.WriteAllTextAsync(path, replacement);

        var importPath = Path.Combine(root, "selected.json");
        await File.WriteAllTextAsync(importPath, Global.CanvasSerialize(local));
        await Assert.ThrowsAsync<IOException>(() => host.ImportWithConfirmationAsync(importPath,
            _ => throw new InvalidOperationException("A stale index must not offer to overwrite a different template.")));
        await Assert.ThrowsAsync<IOException>(() => host.SaveForEditorAsync(local, path));
        var deletion = await host.Local.DeleteLocalAsync(indexed);
        Assert.False(deletion.IsSuccess);
        Assert.Equal(replacement, await File.ReadAllTextAsync(path));
        Assert.False(Directory.Exists(Path.Combine(root, "Cache", "template-trash")));
    }

    [Fact]
    public async Task ConfirmedImport_FindsAnUnindexedFolderOnDiskAndUpdatesItInPlace()
    {
        await using var host = new WMNativeTemplateLibraryHost(root);
        var local = Document();
        await host.Store.SaveAsync(local, host.TemplatesRoot);
        var originalFolder = Path.Combine(host.TemplatesRoot, local.ID);
        var archivedFolder = Path.Combine(host.TemplatesRoot, "归档目录");
        Directory.Move(originalFolder, archivedFolder);
        var archivedConfig = Path.Combine(archivedFolder, "config.json");
        var original = await File.ReadAllTextAsync(archivedConfig);
        Assert.Empty(host.Library.Templates);

        var incoming = Document();
        incoming.ID = local.ID;
        incoming.Name = "新导入版本";
        var source = Path.Combine(root, "selected.json");
        await File.WriteAllTextAsync(source, Global.CanvasSerialize(incoming));
        Assert.Null(await host.ImportWithConfirmationAsync(source, _ => Task.FromResult(false)));
        Assert.Equal(original, await File.ReadAllTextAsync(archivedConfig));
        Assert.False(Directory.Exists(originalFolder));

        var confirmations = 0;
        var imported = await host.ImportWithConfirmationAsync(source, name =>
        {
            Assert.Equal(incoming.Name, name);
            confirmations++;
            return Task.FromResult(true);
        });
        Assert.Equal(1, confirmations);
        Assert.Equal(local.ID, imported);
        Assert.Equal(incoming.Name, (await WMTemplateDocument.LoadAsync(archivedConfig)).Name);
        Assert.Equal(archivedConfig, Assert.Single(host.Library.Templates).Path);
        Assert.False(Directory.Exists(originalFolder));
    }

    [Fact]
    public async Task ConfirmedImport_PreservesBothFoldersWhenADuplicateAppearsDuringConfirmation()
    {
        await using var host = new WMNativeTemplateLibraryHost(root);
        var local = Document();
        await host.Store.SaveAsync(local, host.TemplatesRoot);
        var standard = host.ConfigPath(local.ID);
        var original = await File.ReadAllTextAsync(standard);
        var duplicateFolder = Path.Combine(host.TemplatesRoot, "新放入的同标识目录");
        var duplicateConfig = Path.Combine(duplicateFolder, "config.json");
        var incoming = Document();
        incoming.ID = local.ID;
        incoming.Name = "即将导入";
        var source = Path.Combine(root, "selected.json");
        await File.WriteAllTextAsync(source, Global.CanvasSerialize(incoming));

        await Assert.ThrowsAsync<IOException>(() => host.ImportWithConfirmationAsync(source, async _ =>
        {
            Directory.CreateDirectory(duplicateFolder);
            await File.WriteAllTextAsync(duplicateConfig, original);
            return true;
        }));
        Assert.Equal(original, await File.ReadAllTextAsync(standard));
        Assert.Equal(original, await File.ReadAllTextAsync(duplicateConfig));
        Assert.Empty(Directory.EnumerateDirectories(host.TemplatesRoot, ".*"));

        Directory.Move(duplicateFolder, Path.Combine(root, "保留在库外的副本"));
        Assert.Equal(local.ID, await host.ImportWithConfirmationAsync(source, _ => Task.FromResult(true)));
        Assert.Equal(incoming.Name, (await WMTemplateDocument.LoadAsync(standard)).Name);
        Assert.Equal(standard, Assert.Single(host.Library.Templates).Path);
    }

    private static async Task<(WMCanvas Canvas, string Path)> AddRenamedTemplateAsync(WMNativeTemplateLibraryHost host)
    {
        var local = Document();
        await host.Store.SaveAsync(local, host.TemplatesRoot);
        var directory = Path.Combine(host.TemplatesRoot, "以前的文件夹名称");
        Directory.Move(Path.Combine(host.TemplatesRoot, local.ID), directory);
        await host.Library.RefreshChangedAsync();
        return (local, Path.Combine(directory, "config.json"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrCanceledUpdate_ResumesTheDemandedPreviewAndPreservesTheDocument(bool cancel)
    {
        var helper = new FileReaderHelper(false);
        await using var host = await CreateReadingHostAsync(helper);
        var id = Assert.Single(host.Library.Templates).ID;
        var config = host.ConfigPath(id);
        var original = await File.ReadAllTextAsync(config);
        using var cancellation = new CancellationTokenSource();
        var invoked = false;
        var update = host.Library.UpdateFilesAsync(_ =>
        {
            Assert.Equal(0, helper.Active);
            invoked = true;
            throw new IOException("expected update failure");
        }, cancellation.Token);
        try
        {
            if (cancel) cancellation.Cancel();
            await host.Library.EnsurePreviewAsync(id);
            Assert.False(update.IsCompleted);
            Assert.Equal(1, helper.Calls);
        }
        finally { helper.Release.TrySetResult(); }
        if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => update);
        else await Assert.ThrowsAsync<IOException>(() => update);
        Assert.Equal(!cancel, invoked);
        await WaitForAsync(() => Assert.Single(host.Library.Templates).Src.Length > 0);
        Assert.Equal(2, helper.Calls);
        Assert.Equal(0, helper.Active);
        Assert.Equal(original, await File.ReadAllTextAsync(config));
        Assert.Equal(1, host.Surfaces.Count);
    }

    [Fact]
    public async Task ConcurrentUpdates_AreSerializedAndCanceledWaitersNeverRun()
    {
        await using var host = new WMNativeTemplateLibraryHost(root);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = new List<int>();
        var first = host.Library.UpdateFilesAsync(async _ => { order.Add(1); entered.SetResult(); await release.Task; order.Add(2); });
        await entered.Task;
        using var canceled = new CancellationTokenSource();
        var waiterRan = false;
        var waiter = host.Library.UpdateFilesAsync(_ => { waiterRan = true; return Task.CompletedTask; }, canceled.Token);
        var second = host.Library.UpdateFilesAsync(_ => { order.Add(3); return Task.CompletedTask; });
        try
        {
            canceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter);
            Assert.False(second.IsCompleted);
            Assert.Equal(new[] { 1 }, order);
        }
        finally { release.TrySetResult(); }
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.False(waiterRan);
        Assert.Equal(new[] { 1, 2, 3 }, order);
    }

    [Fact]
    public async Task DeleteAndUndo_DrainPreviewReadersAndRestoreTheSameDocument()
    {
        var helper = new FileReaderHelper(false);
        await using var host = await CreateReadingHostAsync(helper);
        var id = Assert.Single(host.Library.Templates).ID;
        var config = host.ConfigPath(id);
        var original = await File.ReadAllTextAsync(config);
        var deleting = host.Local.DeleteLocalAsync(id);
        try { Assert.False(deleting.IsCompleted); Assert.True(File.Exists(config)); }
        finally { helper.Release.TrySetResult(); }
        var deleted = await deleting.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(deleted.IsSuccess, deleted.Message);
        Assert.False(File.Exists(config));
        Assert.Empty(host.Library.Templates);
        Assert.Equal(0, host.Surfaces.Count);
        var restored = await host.Local.UndoDeleteLocalAsync(deleted.UndoToken!);
        Assert.True(restored.IsSuccess, restored.Message);
        await host.Library.EnsurePreviewAsync(id);
        await WaitForAsync(() => Assert.Single(host.Library.Templates).Src.Length > 0);
        Assert.Equal(original, await File.ReadAllTextAsync(config));
        Assert.Equal(2, helper.Calls);
        Assert.Equal(0, helper.Active);
    }

    [AvaloniaFact]
    public async Task DesktopSave_UsesTheLibraryOwnedPersistenceCallback()
    {
        var document = Document();
        document.Name = "desktop";
        var called = 0;
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = new MainWindow(document, defaultTemplatesRoot: root, saveTemplate: async (canvas, target) =>
        {
            Assert.Equal(root, target);
            Interlocked.Increment(ref called);
            await new WMTemplateStore().SaveAsync(canvas, target);
        });
        window.TemplateSaved += id => { Assert.Equal(document.ID, id); saved.TrySetResult(); };
        window.Show();
        try
        {
            var button = Assert.Single(window.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "保存");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await saved.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(1, called);
            Assert.Equal("desktop", (await WMTemplateDocument.LoadAsync(Path.Combine(root, document.ID, "config.json"))).Name);
        }
        finally { Assert.True(await window.RequestCloseAsync()); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Save_DrainsThePreviewFileReaderBeforeReplacingTheTemplate(bool containerImage)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "照片.png");
        using var original = new SKBitmap(32, 24);
        original.Erase(SKColors.Coral);
        using (var data = original.Encode(SKEncodedImageFormat.Png, 100)) File.WriteAllBytes(path, data.ToArray());
        var document = Document();
        if (containerImage) document.Children.Add(new WMContainer
        {
            Path = path, PNode = new WMPNode(0, "0"), Style = new WMStyle { Position = WMPosition.Absolute }
        });
        else document.Path = path;
        var helper = new FileReaderHelper(containerImage);
        await using var host = new WMNativeTemplateLibraryHost(root, helper);
        await host.Store.SaveAsync(document, host.TemplatesRoot);
        await host.Library.RefreshChangedAsync();
        await host.Library.EnsurePreviewAsync(document.ID);
        await helper.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var loaded = await WMTemplateDocument.LoadAsync(host.ConfigPath(document.ID));
        loaded.Name = "after";
        Task save;
        try
        {
            save = host.SaveAsync(loaded);
            Assert.False(save.IsCompleted, "Save must retain ownership until the background reader releases the template directory.");
        }
        finally { helper.Release.TrySetResult(); }
        await save.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal("after", (await WMTemplateDocument.LoadAsync(host.ConfigPath(document.ID))).Name);
        Assert.Single(Directory.GetDirectories(host.TemplatesRoot));
        await host.Library.EnsurePreviewAsync(document.ID);
        await helper.LatestCompleted.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await host.DisposeAsync();
        Assert.Equal(2, helper.Calls);
        Assert.Equal(0, helper.Active);
        Assert.Equal(original.Pixels, helper.Pixels);
        Assert.Equal(0, host.Surfaces.Count);
    }

    private async Task<WMNativeTemplateLibraryHost> CreateReadingHostAsync(FileReaderHelper helper)
    {
        Directory.CreateDirectory(root);
        var document = Document();
        document.Path = Path.Combine(root, "照片.png");
        using var bitmap = new SKBitmap(32, 24);
        bitmap.Erase(SKColors.Coral);
        using (var data = bitmap.Encode(SKEncodedImageFormat.Png, 100)) File.WriteAllBytes(document.Path, data.ToArray());
        var host = new WMNativeTemplateLibraryHost(root, helper);
        try
        {
            await host.Store.SaveAsync(document, host.TemplatesRoot);
            await host.Library.RefreshChangedAsync();
            await host.Library.EnsurePreviewAsync(document.ID);
            await helper.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            return host;
        }
        catch { helper.Release.TrySetResult(); await host.DisposeAsync(); throw; }
    }

    private static WMCanvas Document() => new()
    {
        Name = "before", LayoutSchemaVersion = 2, BackgroundColor = "#FFFFFFFF",
        ImageProperties = new WMImage { Show = false },
        CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }
    };

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private sealed class FileReaderHelper(bool containerImage) : IWMWatermarkHelper
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource LatestCompleted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls, Active;
        public SKColor[]? Pixels;

        public async Task<byte[]> GenerationAsync(WMCanvas canvas, WMZipedTemplate? ziped, bool isPreview, bool designMode = false)
        {
            Interlocked.Increment(ref Calls);
            Interlocked.Increment(ref Active);
            try
            {
                var path = containerImage ? ((WMContainer)canvas.Children[0]).Path : canvas.Path;
                using var codec = WMImageBitmap.OpenCodec(path) ?? throw new InvalidDataException(path);
                if (canvas.Name == "before") { Entered.TrySetResult(); await Release.Task; }
                using var pixels = SKBitmap.Decode(codec);
                Pixels = pixels.Pixels;
                using var data = pixels.Encode(SKEncodedImageFormat.Png, 100);
                if (canvas.Name == "after") LatestCompleted.TrySetResult();
                return data.ToArray();
            }
            finally { Interlocked.Decrement(ref Active); }
        }
        public byte[] Generation(WMCanvas canvas, WMZipedTemplate? ziped, bool isPreview, bool designMode = false) => throw new NotSupportedException();
        public Task<WMDesignRenderResult> GenerationDesignPreviewAsync(WMCanvas canvas, WMZipedTemplate? ziped, CancellationToken token = default) => throw new NotSupportedException();
        public Task<byte[]> SplitImages(List<string> images, bool horizon, bool preview) => throw new NotSupportedException();
    }

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
