using System.Text.Json;
using SkiaSharp;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class FilmLookPresetTests
{
    [Theory]
    [InlineData(WMFilmLooks.ClassicChrome, 44978, 26429, 12763, 11040, 25690, 44632)]
    [InlineData(WMFilmLooks.ClassicNeg, 52453, 25695, 7394, 5011, 25480, 48479)]
    public void FujiLut_UsesUpstreamRgbNodesAndSurvivesSavingACustomRecipe(string id,
        int warmR, int warmG, int warmB, int coolR, int coolG, int coolB)
    {
        var library = new WMColorPresetLibrary();
        var preset = new WMColorRecipe { Id = id, FilmLookId = id };
        Assert.DoesNotContain(library.Load(), item => item.Id == id);
        Assert.False(library.Delete(id));
        var copy = WMColorRecipeSnapshot.Copy(preset)!;
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Grade.Exposure = 1;
        var json = JsonSerializer.Serialize(copy, WMImageJsonContext.Default.WMColorRecipe);
        var restored = JsonSerializer.Deserialize(json, WMImageJsonContext.Default.WMColorRecipe)!;
        Assert.Equal(id, restored.FilmLookId);
        Assert.False(WMFilmLooks.IsBuiltInPreset(restored.Id));
        Assert.Equal(0f, preset.Grade.Exposure);
        var lut = WMFilmLooks.ResolveLut(restored.FilmLookId, null)!;
        // FujiLUT apply_recipe() sampled at (24,12,4)/32 and (4,12,24)/32.
        AssertNode(lut, 24, 12, 4, warmR, warmG, warmB);
        AssertNode(lut, 4, 12, 24, coolR, coolG, coolB);
        var reference = WMColorLut3D.Identity();
        var combined = WMFilmLooks.ResolveLut(id, reference)!;
        AssertNode(combined, 24, 12, 4, warmR, warmG, warmB);
        Assert.Same(combined, WMFilmLooks.ResolveLut(id, reference));
        Assert.Same(reference, WMFilmLooks.ResolveLut(null, reference));
    }

    [Fact]
    public void AllTenPhotoSimulationsShipWithDistinct65PointGrids()
    {
        var presets = WMFilmLooks.CreatePresets();
        Assert.Equal(10, presets.Length);
        Assert.Equal(10, presets.Select(p => p.Name).Distinct().Count());
        foreach (var preset in presets)
        {
            Assert.True(WMFilmLooks.IsBuiltInPreset(preset.FilmLookId));
            Assert.Contains("ProPhoto RGB", WMFilmLooks.InputSpaceNote(preset.FilmLookId));
            var lut = WMFilmLooks.ResolveLut(preset.FilmLookId, null)!;
            Assert.Equal(65, lut.Size);
            Assert.Equal(65 * 65 * 65 * 3, lut.Values.Length);
        }
        AssertNode(WMFilmLooks.ResolveLut("fujifilm-classic-chrome-v1", null)!, 24, 12, 4, 50477, 25247, 9366);
        AssertNode(WMFilmLooks.ResolveLut("fujifilm-classic-neg-v1", null)!, 4, 12, 24, 20168, 32094, 51075);
    }

    [Theory]
    [InlineData("fujifilm-provia-v1", "STD", "PROVIA / 标准")]
    [InlineData("fujifilm-velvia-v1", "V", "Velvia / 鲜艳")]
    [InlineData("fujifilm-astia-v1", "S", "ASTIA / 柔和")]
    [InlineData("fujifilm-classic-chrome-v1", "CC", "CLASSIC CHROME / 经典正片")]
    [InlineData("fujifilm-classic-neg-v1", "NC", "CLASSIC Neg. / 经典负片")]
    [InlineData("fujifilm-reala-ace-v1", "RA", "REALA ACE")]
    [InlineData("fujifilm-pro-neg-std-v1", "NS", "PRO Neg. Std")]
    [InlineData("fujifilm-eterna-v1", "E", "ETERNA / 电影")]
    [InlineData("fujifilm-eterna-bb-v1", "EB", "ETERNA BLEACH BYPASS / 漂白")]
    [InlineData("fujifilm-acros-v1", "A", "ACROS")]
    public void PresetsUseCameraIndicatorAndFilmName(string id, string code, string name)
    {
        var preset = Assert.Single(WMFilmLooks.CreatePresets(), item => item.Id == id);
        Assert.Equal(code, WMFilmLooks.GetPresetAbbreviation(id));
        Assert.Equal($"{code} · {name}", preset.DisplayName);
        Assert.Equal(preset.DisplayName, preset.Name);
    }

    [Theory]
    [InlineData("fujifilm-classic-chrome-v1", "Classic Chrome", "CC · CLASSIC CHROME / 经典正片")]
    [InlineData(WMFilmLooks.ClassicChrome, "Classic Chrome", "CC · CLASSIC CHROME / 经典正片")]
    [InlineData(WMFilmLooks.ClassicNeg, "Classic Neg", "NC · CLASSIC Neg. / 经典负片")]
    [InlineData("fujifilm-classic-neg-v1", "NEG 复古负片", "NC · CLASSIC Neg. / 经典负片")]
    [InlineData("fujifilm-eterna-v1", "CIN 柔调电影", "E · ETERNA / 电影")]
    public void SavedBuiltInsDisplayCurrentLabelsAndCustomCopiesKeepTheirNames(string id, string oldName, string label)
    {
        var recipe = new WMColorRecipe { Id = id, FilmLookId = id, Name = oldName };
        var json = JsonSerializer.Serialize(recipe, WMImageJsonContext.Default.WMColorRecipe);
        var restored = JsonSerializer.Deserialize(json, WMImageJsonContext.Default.WMColorRecipe)!;
        Assert.Equal(label, restored.DisplayName);
        Assert.Equal(oldName, restored.Name);
        Assert.Equal(json, JsonSerializer.Serialize(restored, WMImageJsonContext.Default.WMColorRecipe));
        restored.Id = "custom-copy";
        Assert.Equal(oldName, restored.DisplayName);
    }

    private static void AssertNode(WMColorLut3D lut, int r, int g, int b, int red, int green, int blue)
    {
        WMColorLutApplier.Sample(lut, r / 32f, g / 32f, b / 32f, out var x, out var y, out var z);
        Assert.Equal(red, (int)MathF.Round(x * 65535));
        Assert.Equal(green, (int)MathF.Round(y * 65535));
        Assert.Equal(blue, (int)MathF.Round(z * 65535));
    }

    [Theory]
    [InlineData("fujifilm-classic-chrome-v1", 196, 98, 36)]
    [InlineData("fujifilm-classic-neg-v1", 205, 88, 17)]
    public async Task GalleryPreset_PreviewsThenExportsTheAppliedLook(string id, int red, int green, int blue)
    {
        if (!new WMOcioColorEngine().Capability.IsAvailable) return;
        var root = Directory.CreateTempSubdirectory("wm-film-look-");
        try
        {
            // 8-bit approximation of the warm asymmetric LUT sample above.
            var source = Path.Combine(root.FullName, "source.png");
            using (var bitmap = new SKBitmap(64, 48))
            {
                bitmap.Erase(new SKColor(191, 96, 32));
                using var image = SKImage.FromBitmap(bitmap);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(source, data.ToArray());
            }

            await using var host = new WMNativeWorkspaceHost(Path.Combine(root.FullName, "sessions"));
            var session = await host.Sessions.CreateEmptyAsync(mode: WMWorkspaceMode.ColorGrade);
            Assert.True(await host.OpenAsync(session));
            var controller = host.Controller;
            await host.GalleryPhotos.ImportAsync([source], controller.State.SessionGeneration);
            var version = controller.State.PreviewVersion;
            await controller.PreviewColorPresetAsync(id);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (controller.State.PreviewVersion == version || controller.State.Activity != WMWorkspaceActivity.PreviewReady)
                await Task.Delay(10, timeout.Token);
            var media = Assert.Single(controller.State.Media);
            Assert.False(controller.HasAppliedColorGrade(media.Id));
            using var previewStream = host.Surfaces.OpenRead(controller.State.PreviewUrl!);
            using var preview = SKBitmap.Decode(previewStream);
            AssertColor(preview);
            await controller.CommitColorDraftAsync(WMApplyScope.Current);
            Assert.True(controller.HasAppliedColorGrade(media.Id));
            var request = new WMExportRequest([media.Id], WMExportFormat.Png16, null, 100, WMExportDestinationKind.SystemPicker)
                { DestinationDirectory = Path.Combine(root.FullName, "exports") };
            var result = await controller.ExportAsync(request);
            Assert.True(result.IsSuccess, controller.State.ErrorMessage);
            using var exported = SKBitmap.Decode(Assert.Single(result.Items).DestinationHandle);
            AssertColor(exported);

            void AssertColor(SKBitmap bitmap)
            {
                var color = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
                Assert.InRange(Math.Abs(red - color.Red), 0, 3);
                Assert.InRange(Math.Abs(green - color.Green), 0, 3);
                Assert.InRange(Math.Abs(blue - color.Blue), 0, 3);
            }
        }
        finally { root.Delete(true); }
    }
}
