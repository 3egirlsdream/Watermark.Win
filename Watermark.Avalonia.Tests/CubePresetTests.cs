using System.Text;
using SkiaSharp;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

[CollectionDefinition("Cube preset storage", DisableParallelization = true)]
public sealed class CubePresetStorageCollection { }

[Collection("Cube preset storage")]
public sealed class CubePresetTests
{
    [Theory]
    [InlineData("# Input: Apple Log (BT.2020)", "色彩空间不匹配")]
    [InlineData("#Gamma:F-Log2C to ETERNA\n#Gamut:F-Gamut C to BT.709", "F-Log2C / F-Gamut C")]
    [InlineData("# Input: sRGB", "输入色彩空间为 sRGB")]
    [InlineData("# Artist: Test", "未声明输入色彩空间")]
    public async Task ImportedLooksDescribeTheirInputSpace(string header, string expected)
    {
        if (!new WMOcioColorEngine().Capability.IsAvailable) return;
        var root = Directory.CreateTempSubdirectory("wm-lut-input-");
        var prior = Global.AppPath.PresetsFolder;
        try
        {
            Global.AppPath.PresetsFolder = root.FullName;
            using var cube = new MemoryStream(Encoding.UTF8.GetBytes(header + "\nLUT_1D_SIZE 2\n0 0 0\n1 1 1\n"));
            var look = await WMCubePresets.ImportAsync("input.cube", cube);
            Assert.Contains(expected, WMFilmLooks.InputSpaceNote(look));
        }
        finally { Global.AppPath.PresetsFolder = prior; root.Delete(true); }
    }

    [Fact]
    public async Task ImportPublishesOnePortablePresetAndSupportsReopenedExport()
    {
        if (!new WMOcioColorEngine().Capability.IsAvailable) return;
        var directory = Directory.CreateTempSubdirectory("轻影-cube-");
        var previous = Global.AppPath.PresetsFolder;
        try
        {
            Global.AppPath.PresetsFolder = Path.Combine(directory.FullName, "风格库");
            var library = new WMColorPresetLibrary();
            var cube = Path.Combine(directory.FullName, "暖色.CUBE");
            // Per-channel domains halve red and blue and leave green unchanged.
            await File.WriteAllTextAsync(cube, """
                TITLE "RGB domains"
                LUT_1D_SIZE 2
                DOMAIN_MIN 0 0 0
                DOMAIN_MAX 2 1 2
                0 0 0
                1 1 1
                """);
            var imagePath = Path.Combine(directory.FullName, "photo.png");
            using (var bitmap = new SKBitmap(32, 32))
            {
                bitmap.Erase(new SKColor(128, 64, 192));
                using var image = SKImage.FromBitmap(bitmap);
                using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(imagePath, png.ToArray());
            }

            string session, media, preset;
            var workspace = Path.Combine(directory.FullName, "sessions");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            await using (var host = new WMNativeWorkspaceHost(workspace))
            {
                session = await host.Sessions.CreateEmptyAsync(mode: WMWorkspaceMode.ColorGrade);
                Assert.True(await host.OpenAsync(session));
                var controller = host.Controller;
                await host.GalleryPhotos.ImportAsync([imagePath], controller.State.SessionGeneration);
                media = Assert.Single(controller.State.Media).Id;
                var version = controller.State.PreviewVersion;
                await using (var source = File.OpenRead(cube))
                    await controller.ImportCubePresetAsync(Path.GetFileName(cube), source, timeout.Token);
                preset = controller.State.ColorGradeTool.SelectedPresetId!;
                Assert.StartsWith("cube-v1-", preset);
                Assert.False(controller.HasAppliedColorGrade(media));
                await using (var duplicate = File.OpenRead(cube))
                    Assert.Equal(preset, await library.ImportCubeAsync("other.cube", duplicate, timeout.Token));
                Assert.Equal("暖色", Assert.Single(library.Load(), look => look.Id == preset).Name);
                File.Delete(cube);
                while (controller.State.PreviewVersion == version || controller.State.Activity != WMWorkspaceActivity.PreviewReady)
                    await Task.Delay(10, timeout.Token);
                using var previewStream = host.Surfaces.OpenRead(controller.State.PreviewUrl!);
                using var preview = SKBitmap.Decode(previewStream);
                AssertColor(preview);
                await controller.CommitColorDraftAsync(WMApplyScope.Current);
                Assert.True(library.Delete(preset));
            }

            await using var restored = new WMNativeWorkspaceHost(workspace);
            Assert.True(await restored.OpenAsync(session));
            Assert.True(restored.Controller.HasAppliedColorGrade(media));
            var result = await restored.Controller.ExportAsync(new WMExportRequest(
                [media], WMExportFormat.Png16, null, 100, WMExportDestinationKind.SystemPicker)
                { DestinationDirectory = Path.Combine(directory.FullName, "exports") });
            Assert.True(result.IsSuccess, restored.Controller.State.ErrorMessage);
            using var exported = SKBitmap.Decode(Assert.Single(result.Items).DestinationHandle);
            AssertColor(exported);

            using var invalid = new MemoryStream(Encoding.UTF8.GetBytes("LUT_3D_SIZE 3\n0 0 0\n"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => library.ImportCubeAsync("invalid.cube", invalid, timeout.Token));
            Assert.DoesNotContain(library.Load(), recipe => recipe.FilmLookId?.StartsWith("cube-v1-") == true);
            Assert.Single(Directory.GetFiles(Path.Combine(Global.AppPath.PresetsFolder, "CubeLuts")));
        }
        finally
        {
            Global.AppPath.PresetsFolder = previous;
            directory.Delete(true);
        }
    }

    private static void AssertColor(SKBitmap bitmap)
    {
        var actual = bitmap.GetPixel(16, 16);
        Assert.InRange((int)actual.Red, 62, 66);
        Assert.InRange((int)actual.Green, 62, 66);
        Assert.InRange((int)actual.Blue, 94, 98);
    }
}
