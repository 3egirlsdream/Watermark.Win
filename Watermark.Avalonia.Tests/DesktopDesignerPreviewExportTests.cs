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
        await File.WriteAllTextAsync(original, """
            {"ID":"ORIGINAL","Name":"旧模板","LayoutSchemaVersion":1,"CanvasType":1,"CustomWidth":400,"CustomHeight":300,
            "ImageProperties":{"Show":false},"BackgroundColor":"#FF0000FF","Containers":[],"Logos":[],"Lines":[],"Texts":[]}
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
            Execute("导出预览");
            Assert.Equal("旧模板.jpg", (await picker.ExportOptions.Task.WaitAsync(TimeSpan.FromSeconds(10))).SuggestedFileName);

            Execute("打开模板");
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
            Execute("导出预览");
            Assert.Equal("新模板.jpg", (await picker.ExportOptions.Task.WaitAsync(timeout.Token)).SuggestedFileName);
            picker.ExportResult.SetResult(active);
            await ((PickedFile)active).Released.Task.WaitAsync(timeout.Token);
            using var image = SKBitmap.Decode(destination);
            Assert.NotNull(image);
            Assert.Equal((1080, 810), (image.Width, image.Height));
            Assert.InRange(image.GetPixel(image.Width / 2, image.Height / 2).Blue, 250, 255);
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var afterExport = renderer.Metrics;
            Assert.Equal((await renderer.FlushAsync())!.ImageBytes, await File.ReadAllBytesAsync(destination));
            Assert.Equal(afterExport, renderer.Metrics);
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
        var window = new MainWindow(document, defaultTemplatesRoot: root);
        var storage = DispatchProxy.Create<IStorageProvider, Picker>();
        var picker = (Picker)storage;
        typeof(TopLevel).GetField("_storageProvider", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, storage);
        window.Show();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            await RenderedAsync();
            var renderer = (WMNativeDesignerSession)NativeDesignerTestAccess.Field(window, "renderer");
            var scene = new FailOnceScene((IWMDesignSceneSession)NativeDesignerTestAccess.Field(renderer, "scene"));
            NativeDesignerTestAccess.SetField(renderer, "scene", scene);
            var editor = (WMTemplateEditorState)NativeDesignerTestAccess.Field(window, "editor");
            var before = renderer.Metrics!;
            SetBackground("#0000FFFF");
            await RenderedAsync();
            Assert.True(scene.Failed);

            var rejected = await ExportToDestination();
            Assert.Equal(0, rejected.Writes);
            Assert.Equal(existingBytes, await File.ReadAllBytesAsync(destination, timeout.Token));
            Assert.Equal(before.EncodeCount, renderer.Metrics!.EncodeCount);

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
            Assert.Equal(before.DecodeCount, renderer.Metrics!.DecodeCount);
            Assert.Equal(before.EncodeCount + 1, renderer.Metrics.EncodeCount);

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
            Assert.Single(toolbar.MoreMenu.Items.OfType<MenuItem>(), command => Equals(command.Header, "导出预览"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await picker.ExportOptions.Task.WaitAsync(timeout.Token);
            var file = FileAt(destination);
            picker.ExportResult.SetResult(file);
            var picked = (PickedFile)file;
            await picked.Released.Task.WaitAsync(timeout.Token);
            return picked;
        }
    }

    private sealed class FailOnceScene(IWMDesignSceneSession inner)
        : IWMDesignSceneSession, IWMDesignSceneSurfaceSession
    {
        public bool Failed { get; private set; }
        public WMDesignSceneFrame CurrentFrame => inner.CurrentFrame;
        public WMDesignSceneMetricsSnapshot Metrics => inner.Metrics;

        public Task<WMDesignSceneUpdate> UpdateAsync(WMCanvas canvas, WMTemplateChangeSet change,
            WMDesignSceneQuality quality, CancellationToken cancellationToken = default)
        {
            if (Failed) return inner.UpdateAsync(canvas, change, quality, cancellationToken);
            Failed = true;
            return Task.FromException<WMDesignSceneUpdate>(new IOException("测试预览失败"));
        }

        public Task<SKBitmap> CopySurfaceAsync(CancellationToken cancellationToken = default) =>
            ((IWMDesignSceneSurfaceSession)inner).CopySurfaceAsync(cancellationToken);

        public Task<WMDesignRenderResult> FlushAsync(CancellationToken cancellationToken = default) =>
            inner.FlushAsync(cancellationToken);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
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
