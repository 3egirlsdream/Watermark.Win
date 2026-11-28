using System.Text.Json;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMRenderPlanCompilerTests
{
    [Fact]
    public async Task InteractiveBase_OmitsTerminalColor_WhileSettledAndExportShareGraph()
    {
        var session = CreateSession(WMWorkspaceMode.ColorGrade);
        var compiler = new WMRenderPlanCompiler();

        var interactive = await compiler.CompileAsync(
            session, "media", WMRenderTarget.InteractiveBase(), CancellationToken.None);
        var settled = await compiler.CompileAsync(
            session, "media", WMRenderTarget.SettledPreview(), CancellationToken.None);
        var export = await compiler.CompileAsync(
            session,
            "media",
            new WMRenderTarget(WMRenderPurpose.Export, null, WMExportFormat.Jpeg8, 92, true),
            CancellationToken.None);

        Assert.Equal([WMImageOperationKind.Template],
            interactive.Steps.Select(step => step.Operation.Kind));
        Assert.Equal([WMImageOperationKind.Template, WMImageOperationKind.ColorGrade],
            settled.Steps.Select(step => step.Operation.Kind));
        Assert.Equal(settled.GraphFingerprint, export.GraphFingerprint);
    }

    [Fact]
    public async Task UiMode_DoesNotParticipateInGraphFingerprint()
    {
        var compiler = new WMRenderPlanCompiler();
        var session = CreateSession(WMWorkspaceMode.Template);
        var template = await compiler.CompileAsync(
            session,
            "media",
            WMRenderTarget.SettledPreview(),
            CancellationToken.None);
        var collage = await compiler.CompileAsync(
            session with { Mode = WMWorkspaceMode.Collage },
            "media",
            WMRenderTarget.SettledPreview(),
            CancellationToken.None);

        Assert.Equal(template.GraphFingerprint, collage.GraphFingerprint);
        Assert.Equal(
            template.Steps.Select(step => step.Operation.ParametersJson),
            collage.Steps.Select(step => step.Operation.ParametersJson));
    }

    [Fact]
    public async Task ColorInputFingerprint_TracksUpstreamPixelsAndIsSharedByGpuPreviewCpuPreviewAndExport()
    {
        var compiler = new WMRenderPlanCompiler(); var session = CreateSession(WMWorkspaceMode.ColorGrade);
        var baseline = await compiler.CompileAsync(session, "media", WMRenderTarget.SettledPreview(), CancellationToken.None);
        var changedGrade = session with { ColorRecipesByMediaId = new Dictionary<string, WMColorRecipe?> { ["media"] = new() { Grade = new() { Exposure = 2 } } } };
        var grade = await compiler.CompileAsync(changedGrade, "media", WMRenderTarget.SettledPreview(), CancellationToken.None);
        Assert.NotEqual(baseline.GraphFingerprint, grade.GraphFingerprint); Assert.Equal(baseline.ColorInputFingerprint, grade.ColorInputFingerprint);
        var cropped = changedGrade with { CropSettingsByMediaId = new Dictionary<string, WMCropSettings> { ["media"] = new() { FlipHorizontal = true } } };
        var gpu = await compiler.CompileAsync(cropped, "media", WMRenderTarget.InteractiveBase(), CancellationToken.None);
        var cpu = await compiler.CompileAsync(cropped, "media", WMRenderTarget.SettledPreview(), CancellationToken.None);
        var export = await compiler.CompileAsync(cropped, "media", new(WMRenderPurpose.Export, null, WMExportFormat.Jpeg8, 92, true), CancellationToken.None);
        Assert.NotEqual(baseline.ColorInputFingerprint, cpu.ColorInputFingerprint);
        Assert.Equal(gpu.GraphFingerprint, cpu.ColorInputFingerprint); Assert.Equal(gpu.GraphFingerprint, export.ColorInputFingerprint);
        Assert.Equal(cpu.ColorInputFingerprint, cpu.ColorInputArtifact.ContentHash); Assert.Equal(cpu.ColorInputFingerprint, cpu.ToRenderPlan().ColorInputArtifact.ContentHash);
        Assert.Equal("source-content", cpu.BaseArtifact.ContentHash); // Metadata/source identity stays attached to the original artifact.
    }

    [Fact]
    public async Task PhotoBrandContentChangesTheSharedPreviewAndExportFingerprint()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-render-plan-brand", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var previous = Global.AppPath.LogoesFolder;
        Global.AppPath.LogoesFolder = root + Path.DirectorySeparatorChar;
        try
        {
            var canvas = new WMCanvas { Name = "品牌模板", LayoutSchemaVersion = 2 };
            canvas.Children.Add(new WMLogo { AutoSetLogo = true, Path = "", Percent = 10,
                Style = new() { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(10), Height = WMStyleLength.Percent(10) } });
            var session = CreateSession(WMWorkspaceMode.Template, canvas, new Dictionary<string, string> { ["Make"] = "Test Camera" });
            var brand = Path.Combine(root, "test camera.png");
            await File.WriteAllBytesAsync(brand, [1, 2, 3]);
            var stamp = File.GetLastWriteTimeUtc(brand);
            var compiler = new WMRenderPlanCompiler();
            var first = await CompileAsync(WMRenderTarget.SettledPreview());
            await File.WriteAllBytesAsync(Path.Combine(root, "fujifilm.png"), [9, 9, 9]);
            Assert.Equal(first.GraphFingerprint, (await CompileAsync(WMRenderTarget.SettledPreview())).GraphFingerprint);

            await File.WriteAllBytesAsync(brand, [4, 5, 6]);
            File.SetLastWriteTimeUtc(brand, stamp);
            var preview = await CompileAsync(WMRenderTarget.SettledPreview());
            var export = await CompileAsync(new(WMRenderPurpose.Export, null, WMExportFormat.Jpeg8, 92, true));
            Assert.NotEqual(first.GraphFingerprint, preview.GraphFingerprint);
            Assert.NotEqual(first.ColorInputFingerprint, preview.ColorInputFingerprint);
            Assert.Equal(preview.GraphFingerprint, export.GraphFingerprint);
            Assert.Equal(preview.ColorInputFingerprint, export.ColorInputFingerprint);
            Assert.Equal(first.BaseArtifact.Id, preview.BaseArtifact.Id);

            Task<WMCompiledRenderPlan> CompileAsync(WMRenderTarget target) =>
                compiler.CompileAsync(session, "media", target, CancellationToken.None);
        }
        finally
        {
            Global.AppPath.LogoesFolder = previous;
            Directory.Delete(root, recursive: true);
        }
    }

    private static WMWorkspaceSession CreateSession(WMWorkspaceMode mode, WMCanvas? canvas = null,
        IReadOnlyDictionary<string, string>? exif = null)
    {
        var artifact = new WMImageArtifact
        {
            Id = "artifact",
            FilePath = "/tmp/source.jpg",
            PreviewPath = "/tmp/source-preview.jpg",
            ContentHash = "source-content",
            Width = 1200,
            Height = 800,
            Exif = exif ?? new Dictionary<string, string>()
        };
        var media = new WMWorkspaceMedia
        {
            Id = "media",
            DisplayName = "source.jpg",
            OriginalReference = artifact.FilePath,
            Artifact = artifact
        };
        canvas ??= new WMCanvas { ID = "template", Name = "template" };
        var template = WMImageOperation.Create(
            WMImageOperationKind.Template,
            [artifact.Id],
            ["template-output"],
            new WMWorkspaceTemplateSelection(canvas.ID, Global.CanvasSerialize(canvas)));
        var recipe = new WMColorRecipe { Name = "grade" };
        recipe.Grade.Exposure = .75f;
        var color = WMImageOperation.Create(
            WMImageOperationKind.ColorGrade,
            [artifact.Id],
            ["color-output"],
            recipe);
        var transaction = new WMWorkspaceTransaction
        {
            Id = "transaction",
            Label = "edits",
            Assignments = [new WMWorkspaceOperationAssignment([media.Id], [template, color])],
            CreatedAtUtc = DateTime.UnixEpoch
        };
        return new WMWorkspaceSession
        {
            Id = "session",
            Mode = mode,
            Media = [media],
            MediaCatalog = [media],
            ActiveMediaIds = [media.Id],
            CurrentMediaId = media.Id,
            Transactions = [transaction],
            HistoryCursor = 1,
            Operations = [template, color],
            TemplateIdsByMediaId = new Dictionary<string, string?> { [media.Id] = canvas.ID },
            ColorRecipesByMediaId = new Dictionary<string, WMColorRecipe?> { [media.Id] = recipe }
        };
    }
}
