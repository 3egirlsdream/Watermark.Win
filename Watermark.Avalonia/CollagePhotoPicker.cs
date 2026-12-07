using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

internal sealed class CollagePhotoPicker(
    Func<WMTemplateEditorState?> getEditor, Func<bool> canEdit, Func<string, bool, IWMPhotoPicker> picker,
    Action<bool> setBusy, Action<string, bool> notice)
{
    private string? pickedPhotoDirectory;

    public void ReleaseFiles()
    {
        if (pickedPhotoDirectory is not null) WMTemplateStore.TryDeleteDirectory(pickedPhotoDirectory);
        pickedPhotoDirectory = null;
    }

    public void StageLegacyPhotos(WMTemplateEditorState loaded, string? templateDirectory)
    {
        // A legacy package may still contain source photos. Saving replaces that folder with
        // the portable template, so keep session-owned copies for preview, undo and generation.
        if (loaded.Draft.PosterManifest.Kind == WMTemplateKind.Collage && templateDirectory is not null)
        {
            var copies = new Dictionary<string, string>(OperatingSystem.IsWindows()
                ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            foreach (var frame in WMCollageTemplate.Frames(loaded.Draft))
            {
                if (string.IsNullOrWhiteSpace(frame.Path) || copies.ContainsKey(frame.Path) || !File.Exists(frame.Path)) continue;
                var relative = Path.GetRelativePath(templateDirectory, frame.Path);
                if (Path.IsPathRooted(relative) || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
                pickedPhotoDirectory ??= Directory.CreateTempSubdirectory("Litograph-Collage-").FullName;
                var copy = Path.Combine(pickedPhotoDirectory, Guid.NewGuid().ToString("N"), Path.GetFileName(relative));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(frame.Path, copy);
                copies.Add(frame.Path, copy);
            }
            if (copies.Count > 0) loaded.MarkSavedWithResources(copies);
        }
    }

    public async Task AssignFilesAsync(WMTemplateEditorState editor, IReadOnlyList<string> sourcePaths, bool markClean)
    {
        if (editor.Draft.PosterManifest.Kind != WMTemplateKind.Collage || sourcePaths.Count == 0) return;
        var frames = WMCollageTemplate.Frames(editor.Draft).Where(f => !f.IsLocked).ToArray();
        if (frames.Length == 0) return;
        var count = Math.Min(frames.Length, sourcePaths.Count);
        var staged = new List<(WMContainer Frame, string Path)>(count);
        for (var i = 0; i < count; i++)
        {
            var source = sourcePaths[i];
            if (string.IsNullOrWhiteSpace(source) || !File.Exists(source)) continue;
            pickedPhotoDirectory ??= Directory.CreateTempSubdirectory("Litograph-Collage-").FullName;
            var directory = Directory.CreateDirectory(Path.Combine(pickedPhotoDirectory, Guid.NewGuid().ToString("N"))).FullName;
            var copy = Path.Combine(directory, Path.GetFileName(source));
            await Task.Run(() => File.Copy(source, copy, overwrite: true));
            using var codec = WMImageBitmap.OpenCodec(copy);
            if (codec is null) continue;
            staged.Add((frames[staged.Count], copy));
        }
        if (staged.Count == 0 || !ReferenceEquals(editor, getEditor())) return;
        editor.Mutate("填入拼图照片", () =>
        {
            foreach (var (frame, path) in staged)
                WMCollageTemplate.Assign(editor.Draft, frame, path);
        }, WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint, staged.Select(item => item.Frame.ID).ToArray());
        if (markClean) editor.MarkSaved();
    }

    public async Task PickAsync(string? target = null)
    {
        if (!canEdit() || getEditor() is not { IsTransactionActive: false } editor
            || editor.Draft.PosterManifest.Kind != WMTemplateKind.Collage) return;
        var frames = WMCollageTemplate.Frames(editor.Draft).Where(f => !f.IsLocked
            && (target is null ? string.IsNullOrEmpty(f.Path) : f.ID == target)).ToArray();
        if (frames.Length == 0) { notice("请先添加空占位框，或在画布上选择已有照片进行替换。", false); return; }
        setBusy(true);
        try
        {
            await using var selection = new WMNativePhotoSelection(await picker("选择拼图照片", target is null).PickMultipleAsync());
            if (selection.Sources.Count == 0) return;
            if (selection.Sources.Count > frames.Length) { notice($"本次最多可填入 {frames.Length} 张照片。", true); return; }
            var paths = new List<string>();
            foreach (var source in selection.Sources)
            {
                pickedPhotoDirectory ??= Directory.CreateTempSubdirectory("Litograph-Collage-").FullName;
                var directory = Directory.CreateDirectory(Path.Combine(pickedPhotoDirectory, Guid.NewGuid().ToString("N"))).FullName;
                var path = Path.Combine(directory, Path.GetFileName(source.DisplayName));
                await using (var input = await source.OpenReadAsync(default))
                await using (var output = File.Create(path))
                    await input.CopyToAsync(output);
                using var codec = WMImageBitmap.OpenCodec(path) ?? throw new InvalidDataException($"无法读取拼图照片：{source.DisplayName}");
                paths.Add(path);
            }
            if (!ReferenceEquals(editor, getEditor())) return;
            editor.Mutate("填入拼图照片", () =>
            {
                for (var i = 0; i < paths.Count; i++) WMCollageTemplate.Assign(editor.Draft, frames[i], paths[i]);
            }, WMTemplateChangeKind.Resource | WMTemplateChangeKind.Paint, frames.Take(paths.Count).Select(f => f.ID).ToArray());
        }
        catch (Exception ex) { notice(ex.Message, true); }
        finally { setBusy(false); }
    }
}
