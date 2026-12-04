using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopDesignerPreviewExportTests
{
    [AvaloniaFact]
    public async Task PreviewExport_AnOldPickerCannotOverwriteAFileWithTheReplacementTemplate()
    {
        var root = Path.Combine(Path.GetTempPath(), "wm-preview-picker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var original = Path.Combine(root, "original.json");
        var replacement = Path.Combine(root, "replacement.json");
        var destination = Path.Combine(root, "existing.jpg");
        var existingBytes = new byte[] { 11, 42, 99 };
        await File.WriteAllBytesAsync(destination, existingBytes);
        // A legacy Normal template still uses the native preview save picker.
        // Legacy Split opens the collage export dialog after migration.
        using (var bitmap = new SKBitmap(400, 300))
        {
            bitmap.Erase(SKColors.Red);
            using var image = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
            await File.WriteAllBytesAsync(Path.Combine(root, "default.jpg"), image.ToArray());
        }
        await File.WriteAllTextAsync(original, """
            {"ID":"ORIGINAL","Name":"旧模板","LayoutSchemaVersion":1,"CanvasType":0,
            "ImageProperties":{"Show":true},"BackgroundColor":"#FF0000FF","Containers":[],"Logos":[],"Lines":[],"Texts":[]}
            """);
        var next = new WMCanvas
        {
            ID = "REPLACEMENT", Name = "新模板", LayoutSchemaVersion = 2,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 },
            ImageProperties = new() { Show = false }, BackgroundColor = "#0000FFFF"
        };
        await File.WriteAllTextAsync(replacement, Global.CanvasSerialize(next));
        var originalBytes = await File.ReadAllBytesAsync(original);
        var window = new MainWindow(await WMTemplateDocument.LoadAsync(original), original);
        var storage = DispatchProxy.Create<IStorageProvider, Picker>();
        var picker = (Picker)storage;
        picker.Opened = FileAt(replacement);
        typeof(TopLevel).GetField("_storageProvider", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, storage);
        window.Show();
        var stale = FileAt(destination);
        try
        {
            await RenderedAsync();
            Assert.Equal("ORIGINAL", Editor().Draft.ID);
            Assert.Equal(2, Editor().Draft.LayoutSchemaVersion);
            Execute("导出当前预览");
            Assert.Equal("旧模板.jpg", (await picker.ExportOptions.Task.WaitAsync(TimeSpan.FromSeconds(10))).SuggestedFileName);

            Execute("打开模板 config.json");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (Editor().Draft.ID != next.ID) await Task.Delay(10, timeout.Token);
            await RenderedAsync();
            picker.ExportResult.SetResult(stale);
            await ((PickedFile)stale).Released.Task.WaitAsync(timeout.Token);

            Assert.Equal(existingBytes, await File.ReadAllBytesAsync(destination));
            Assert.Equal(0, ((PickedFile)stale).Writes);
            Assert.Equal(originalBytes, await File.ReadAllBytesAsync(original));

            picker.ResetExport();
            var active = FileAt(destination);
            Execute("导出当前预览");
            Assert.Equal("新模板.jpg", (await picker.ExportOptions.Task.WaitAsync(timeout.Token)).SuggestedFileName);
            picker.ExportResult.SetResult(active);
            await ((PickedFile)active).Released.Task.WaitAsync(timeout.Token);
            using var image = SKBitmap.Decode(destination);
            Assert.NotNull(image);
            Assert.Equal((400, 300), (image.Width, image.Height));
            Assert.InRange(image.GetPixel(image.Width / 2, image.Height / 2).Blue, 250, 255);
            var expected = await new WMTemplateRenderer(new WatermarkHelper()).RenderAsync(
                new WMTemplateRenderRequest(Editor().Draft, Format: SKEncodedImageFormat.Jpeg, Quality: Global.Quality));
            Assert.Equal(expected, await File.ReadAllBytesAsync(destination));
        }
        finally
        {
            picker.ExportResult.TrySetResult(null);
            await window.Designer.DisposeAsync();
            window.Close();
            Directory.Delete(root, true);
        }

        WMTemplateEditorState Editor() => (WMTemplateEditorState)NativeDesignerTestAccess.Field(window, "editor");
        Task RenderedAsync() => ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).WaitAsync(TimeSpan.FromSeconds(15));
        void Execute(string label)
        {
            var toolbar = (DesignerToolbar)NativeDesignerTestAccess.Field(window, "toolbar");
            Assert.Single(toolbar.MoreMenu.Items.OfType<MenuItem>(), command => Equals(command.Header, label))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
    }

    [AvaloniaFact]
    public async Task PreviewExport_LeavesTheDestinationUntouchedWhenRenderingTheLatestDraftFails()
    {
        var root = Path.Combine(Path.GetTempPath(), "wm-preview-failure-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var destination = Path.Combine(root, "existing.jpg");
        var existingBytes = new byte[] { 11, 42, 99 };
        await File.WriteAllBytesAsync(destination, existingBytes);
        var document = new WMCanvas
        {
            ID = "PREVIEW-FAILURE", Name = "预览失败恢复", LayoutSchemaVersion = 2,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 },
            ImageProperties = new() { Show = false }, BackgroundColor = "#FF0000FF"
        };
        var renderer = new FailFirstExport();
        var window = new MainWindow(document, defaultTemplatesRoot: root, exportRenderer: renderer);
        var storage = DispatchProxy.Create<IStorageProvider, Picker>();
        var picker = (Picker)storage;
        typeof(TopLevel).GetField("_storageProvider", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, storage);
        window.Show();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            await RenderedAsync();
            var editor = (WMTemplateEditorState)NativeDesignerTestAccess.Field(window, "editor");
            SetBackground("#0000FFFF");
            await RenderedAsync();

            var rejected = await ExportToDestination();
            Assert.Equal(0, rejected.Writes);
            Assert.Equal(existingBytes, await File.ReadAllBytesAsync(destination, timeout.Token));
            Assert.Equal(1, renderer.Attempts);

            var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.TemplateSaved += _ => saved.TrySetResult();
            var save = Assert.Single(window.GetVisualDescendants().OfType<Button>(), button =>
                global::Avalonia.Automation.AutomationProperties.GetName(button) == "保存");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await saved.Task.WaitAsync(timeout.Token);
            var savedTemplate = await WMTemplateDocument.LoadAsync(Path.Combine(root, document.ID, "config.json"));
            Assert.Equal("#0000FFFF", savedTemplate.BackgroundColor);

            picker.ResetExport();
            SetBackground("#00FF00FF");
            await RenderedAsync();
            var exported = await ExportToDestination();
            Assert.Equal(1, exported.Writes);
            using var image = SKBitmap.Decode(destination);
            Assert.NotNull(image);
            var sample = image.GetPixel(image.Width / 2, image.Height / 2);
            Assert.True(sample.Green > 240 && sample.Red < 15 && sample.Blue < 15);
            Assert.Equal(2, renderer.Attempts);

            void SetBackground(string color) => editor.Mutate("画布背景", () => editor.Draft.BackgroundColor = color,
                WMTemplateChangeKind.Paint);
        }
        finally
        {
            picker.ExportResult.TrySetResult(null);
            await window.Designer.DisposeAsync();
            window.Close();
            Directory.Delete(root, true);
        }

        Task RenderedAsync() => ((Task)NativeDesignerTestAccess.Field(window, "renderTask")).WaitAsync(timeout.Token);

        async Task<PickedFile> ExportToDestination()
        {
            var toolbar = (DesignerToolbar)NativeDesignerTestAccess.Field(window, "toolbar");
            Assert.Single(toolbar.MoreMenu.Items.OfType<MenuItem>(), command => Equals(command.Header, "导出当前预览"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await picker.ExportOptions.Task.WaitAsync(timeout.Token);
            var file = FileAt(destination);
            picker.ExportResult.SetResult(file);
            var picked = (PickedFile)file;
            await picked.Released.Task.WaitAsync(timeout.Token);
            return picked;
        }
    }

    private sealed class FailFirstExport : IWMTemplateRenderer
    {
        private readonly WMTemplateRenderer inner = new(new WatermarkHelper());
        public int Attempts { get; private set; }

        public Task<byte[]> RenderAsync(WMTemplateRenderRequest request, CancellationToken cancellationToken = default) =>
            ++Attempts == 1 ? Task.FromException<byte[]>(new IOException("测试导出失败"))
                : inner.RenderAsync(request, cancellationToken);

        public SKBitmap RenderBitmap(WMCanvas canvas, SKBitmap source, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    internal static async Task AssertCanonicalExportAsync(DesktopTemplateDesigner designer, WMCanvas draft)
    {
        var destination = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".jpg");
        try
        {
            var before = designer.DesignEngine.GetMetrics();
            var canonical = await new WMTemplateRenderer(new WatermarkHelper()).RenderAsync(
                new WMTemplateRenderRequest(draft, Format: SKEncodedImageFormat.Jpeg, Quality: Global.Quality));
            await ExportToAsync(designer, destination);
            Assert.Equal(canonical, await File.ReadAllBytesAsync(destination));
            Assert.Equal(before, designer.DesignEngine.GetMetrics());
        }
        finally { File.Delete(destination); }
    }

    internal static async Task ExportToAsync(DesktopTemplateDesigner designer, string destination)
    {
        var window = Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(designer));
        var storage = DispatchProxy.Create<IStorageProvider, Picker>();
        typeof(TopLevel).GetField("_storageProvider", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, storage);
        var picker = (Picker)storage;
        var toolbar = (DesignerToolbar)NativeDesignerTestAccess.Field(designer, "toolbar");
        Assert.Single(toolbar.MoreMenu.Items.OfType<MenuItem>(), item => Equals(item.Header, "导出当前预览"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await picker.ExportOptions.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var file = FileAt(destination);
        picker.ExportResult.SetResult(file);
        await ((PickedFile)file).Released.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    internal static IStorageFile FileAt(string path)
    {
        var file = DispatchProxy.Create<IStorageFile, PickedFile>();
        ((PickedFile)file).Location = path;
        return file;
    }

    public class Picker : DispatchProxy
    {
        public IStorageFile? Opened { get; set; }
        public Func<Task<IReadOnlyList<IStorageFile>>>? Open { get; set; }
        public TaskCompletionSource<FilePickerSaveOptions> ExportOptions { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<IStorageFile?> ExportResult { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ResetExport()
        {
            ExportOptions = new(TaskCreationOptions.RunContinuationsAsynchronously);
            ExportResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            return method?.Name switch
            {
                nameof(IStorageProvider.OpenFilePickerAsync) => Open?.Invoke() ?? Task.FromResult<IReadOnlyList<IStorageFile>>([Opened!]),
                nameof(IStorageProvider.SaveFilePickerAsync) => SelectExport((FilePickerSaveOptions)args![0]!),
                _ => throw new InvalidOperationException(method?.Name)
            };
        }

        private Task<IStorageFile?> SelectExport(FilePickerSaveOptions options)
        {
            ExportOptions.SetResult(options);
            return ExportResult.Task;
        }
    }

    public class PickedFile : DispatchProxy
    {
        public string Location { get; set; } = string.Empty;
        public int Writes { get; private set; }
        public int PathReads { get; private set; }
        public TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            switch (method?.Name)
            {
                case "get_Path": PathReads++; return new Uri(Location);
                case nameof(IStorageFile.OpenWriteAsync):
                    Writes++;
                    return Task.FromResult<Stream>(File.OpenWrite(Location));
                case nameof(IDisposable.Dispose):
                    Released.TrySetResult();
                    return null;
                default: throw new InvalidOperationException(method?.Name);
            }
        }
    }
}
