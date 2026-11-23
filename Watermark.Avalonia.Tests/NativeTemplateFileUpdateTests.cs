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
