#nullable enable

using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

public sealed class WMColorPresetLibrary : IWMColorPresetLibrary
{
    public IReadOnlyList<WMColorRecipe> Load() =>
        [.. WMFilmLooks.CreatePresets(), .. PresetManager.LoadAllRecipes().Where(preset => !WMFilmLooks.IsBuiltInPreset(preset.Id))];

    public Task SaveAsync(
        WMColorRecipe recipe,
        string? referenceImagePath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (WMFilmLooks.IsBuiltInPreset(recipe.Id)) recipe.Id = Guid.NewGuid().ToString("N");
        return PresetManager.SaveRecipeAsync(recipe, referenceImagePath);
    }

    public bool Delete(string presetId) => !WMFilmLooks.IsBuiltInPreset(presetId) && PresetManager.Delete(presetId);

    public string? GetReferenceThumbnailPath(WMColorRecipe recipe) =>
        PresetManager.GetReferenceThumbnailPath(recipe);
}
