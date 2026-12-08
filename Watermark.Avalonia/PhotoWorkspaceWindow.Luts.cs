using Avalonia.Automation;
using Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private bool galleryLutExportAvailable;

    private MenuItem GalleryLutMenu(string path, Func<bool> current)
    {
        var menu = MoreCommand("LUT", "film-strip");
        AutomationProperties.SetAutomationId(menu, "desktop-media-lut");

        MenuItem? CreateRemoveLut()
        {
            if (GalleryRecipe(path) is null) return null;
            var removeLut = MoreCommand("移除 LUT", "x", () => current() && galleryMode && !ExternalOffline
                && imageTool is null && !openingGalleryPhotos && CanUseAssetCommands(host.Controller.State)
                ? RemoveGalleryLutAsync(path) : Task.CompletedTask);
            ToolTip.SetTip(removeLut, "清除这张照片已保存的调色");
            AutomationProperties.SetAutomationId(removeLut, "desktop-media-remove-lut");
            return removeLut;
        }

        // Load custom recipes when the submenu opens so changes made in another tool are visible.
        menu.SubmenuOpened += async (_, _) => await RunAsync(async () =>
        {
            if (!current()) return;
            var presets = await Task.Run(new WMColorPresetLibrary().Load);
            if (!current() || !menu.IsSubMenuOpen) return;
            var targets = WatermarkTargets(path).Targets.Where(indexedGalleryFiles.ContainsKey).ToArray();
            menu.Items.Clear();
            if (CreateRemoveLut() is { } removeLut)
                menu.Items.Add(removeLut);
            foreach (var group in presets.GroupBy(p => WMFilmLooks.IsBuiltInPreset(p.Id)))
            {
                if (menu.Items.Count != 0) menu.Items.Add(new Separator());
                menu.Items.Add(new MenuItem { Header = group.Key ? "内置风格" : "我的风格", IsEnabled = false });
                foreach (var preset in group)
                {
                    var item = MoreCommand(preset.Name, new FilmPresetIcon(preset.Id), () => current()
                        ? OpenImageToolAsync(true, pathsOverride: targets, presetId: preset.Id) : Task.CompletedTask);
                    menu.Items.Add(item);
                }
            }
        });
        // Avalonia only opens submenus with children.
        if (CreateRemoveLut() is { } initialRemove)
        {
            menu.Items.Add(initialRemove);
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(new MenuItem { Header = "加载风格…", IsEnabled = false });
        return menu;
    }

    private string? GalleryRecipe(string path) => FindGalleryColorEdit(path)?.Edit.RecipeJson;

    private (string Key, GalleryColorEdit Edit)? FindGalleryColorEdit(string path)
    {
        if (!indexedGalleryFiles.TryGetValue(path, out var file)) return null;
        var key = NoteKey(path);
        return browser.ColorEdits.TryGetValue(key, out var edit) &&
            edit.Length == file.Length && edit.Modified == file.Modified ? (key, edit) : null;
    }

    private async Task RemoveGalleryLutAsync(string path)
    {
        if (FindGalleryColorEdit(path) is not { } assignment) return;
        var (key, edit) = assignment;
        var changes = new Dictionary<string, GalleryColorEdit?> { [key] = null };
        UpdateBrowser(state => state.ColorEdits.GetValueOrDefault(key) == edit ? state.WithColorEdits(changes) : state);
        PresentGalleryFiles();
        await browserSave;
    }

    private Dictionary<string, string> BindGalleryColorEdits(DesktopGalleryImageTool tool, string[] paths)
    {
        var files = paths.ToDictionary(p => p, p => (Key: NoteKey(p), File: indexedGalleryFiles[p]), PhotoGalleryCatalog.Paths);
        var saved = new Dictionary<string, string>(PhotoGalleryCatalog.Paths);
        foreach (var path in paths)
            if (GalleryRecipe(path) is { } recipe) saved[path] = recipe;
        tool.ColorAssignmentsChanged += committed =>
        {
            var changes = new Dictionary<string, GalleryColorEdit?>(PhotoGalleryCatalog.Paths);
            foreach (var (path, recipe) in committed)
            {
                if (recipe == saved.GetValueOrDefault(path)) continue;
                var (key, file) = files[path];
                changes[key] = recipe is null ? null : new(file.Length, file.Modified, recipe);
                if (recipe is null) saved.Remove(path); else saved[path] = recipe;
            }
            if (changes.Count > 0) UpdateBrowser(state => state.WithColorEdits(changes));
        };
        return saved;
    }
}
