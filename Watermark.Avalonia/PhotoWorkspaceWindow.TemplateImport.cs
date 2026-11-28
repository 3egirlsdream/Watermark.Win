using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private void ConfigureTemplateDrop()
    {
        DragDrop.SetAllowDrop(templatePage, true);
        templatePage.AddHandler(DragDrop.DragEnterEvent, UpdateTemplateDropEffect);
        templatePage.AddHandler(DragDrop.DragOverEvent, UpdateTemplateDropEffect);
        templatePage.AddHandler(DragDrop.DropEvent, OnTemplateDrop);
    }

    private void UpdateTemplateDropEffect(object? sender, DragEventArgs e)
    {
        e.DragEffects = (e.DragEffects & DragDropEffects.Copy) != 0 && initialized && !closed && !closing
            && !importingTemplate && !deletingTemplate && restoringTemplates.Count == 0
            && templatePage.IsEffectivelyVisible && templatePage.IsEffectivelyEnabled && e.DataTransfer.Contains(DataFormat.File)
            ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private async void OnTemplateDrop(object? sender, DragEventArgs e)
    {
        UpdateTemplateDropEffect(sender, e);
        if (e.DragEffects == DragDropEffects.None) return;
        e.DragEffects = DragDropEffects.None;
        await RunAsync(() => ImportTemplatesAsync(() =>
        {
            // Consume the native transfer synchronously. Import uses only paths after this event returns.
            var items = e.DataTransfer.TryGetFiles();
            if (items is not { Length: > 0 }) return Task.FromResult<string[]>([]);
            try
            {
                var paths = items.Select(GetDroppedTemplatePath).OfType<string>()
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (paths.Length > 0) e.DragEffects = DragDropEffects.Copy;
                return Task.FromResult(paths);
            }
            finally { NativePhotoPicker.ReleaseStorageItems(items); }
        }));
    }

    private static string? GetDroppedTemplatePath(IStorageItem item)
    {
        var path = item.TryGetLocalPath();
        if (path is null) return null;
        if (item is IStorageFile && string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase)) return path;
        if (item is not IStorageFolder) return null;
        var config = Path.Combine(path, "config.json");
        return File.Exists(config) ? config : null;
    }

    private Task ImportTemplateAsync() => ImportTemplatesAsync(async () =>
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "导入模板 config.json", FileTypeFilter = [new FilePickerFileType("模板") { Patterns = ["*.json"] }]
        });
        try { return files.FirstOrDefault()?.TryGetLocalPath() is { } path ? [path] : []; }
        finally { NativePhotoPicker.ReleaseStorageItems(files); }
    });

    private async Task ImportTemplatesAsync(Func<Task<string[]>> getConfigs)
    {
        if (importingTemplate || closed || closing) return;
        importingTemplate = true;
        try
        {
            var configs = await getConfigs();
            if (configs.Length == 0 || closed || closing) return;
            await (templateImport = ImportTemplatePathsAsync(configs));
        }
        finally
        {
            templateImport = null;
            importingTemplate = false;
        }
    }

    private async Task ImportTemplatePathsAsync(string[] configs)
    {
        foreach (var path in configs)
        {
            if (closed || closing) return;
            await RunAsync(async () =>
            {
                var imported = await templateLibrary.ImportWithConfirmationAsync(path, name => Dispatcher.UIThread.InvokeAsync(
                    () => closed || closing ? Task.FromResult(false) : ConfirmAsync("替换模板", $"替换本机“{name}”？")));
                if (imported is null || closed || closing) return;
                RefreshLibrary();
                ShowToast("模板已导入");
            });
        }
    }
}
