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
        var imported = 0;
        var skipped = 0;
        var failed = 0;
        (string File, string Message)? firstFailure = null;
        var cancelled = false;
        foreach (var path in configs)
        {
            if (closed || closing) return;
            try
            {
                var id = await templateLibrary.ImportWithConfirmationAsync(path, name => Dispatcher.UIThread.InvokeAsync(
                    () => closed || closing ? Task.FromResult(false) : ConfirmAsync("替换模板", $"替换本机“{name}”？")));
                if (id is null) skipped++;
                else imported++;
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                skipped++;
            }
            catch (Exception ex)
            {
                failed++;
                firstFailure ??= (Path.GetFileName(path), ex.Message);
            }
        }

        if (closed || closing) return;
        if (imported > 0) RefreshLibrary();
        if (configs.Length == 1)
        {
            if (firstFailure is { } failure) ShowToast(failure.Message, true);
            else if (imported == 1) ShowToast("模板已导入");
            else if (cancelled) ShowToast("已取消");
            return;
        }

        var summary = $"已导入 {imported} 个模板";
        if (skipped > 0) summary += $"，跳过 {skipped} 个";
        if (firstFailure is { } initial)
            ShowToast($"{summary}，失败 {failed} 个。首个失败文件为“{initial.File}”。{initial.Message}", true);
        else if (imported > 0) ShowToast(summary + "。");
    }
}
