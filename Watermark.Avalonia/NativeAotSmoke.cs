#if WATERMARK_NATIVE_AOT
using System.Runtime.CompilerServices;
using System.Text.Json;
using SkiaSharp;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

internal static class NativeAotSmoke
{
    public static async Task RunAsync(string reportPath)
    {
        Require(!RuntimeFeature.IsDynamicCodeSupported && !JsonSerializer.IsReflectionEnabledByDefault,
            "Native AOT must run with JSON reflection disabled.");
        var root = Path.GetDirectoryName(Path.GetFullPath(reportPath))!;
        var templates = Path.Combine(root, "templates");
        var sessions = Path.Combine(root, "sessions");
        var red = WritePhoto(Path.Combine(root, "red.png"), SKColors.Coral);
        var blue = WritePhoto(Path.Combine(root, "blue.png"), SKColors.RoyalBlue);

        var store = new WMTemplateStore();
        var canvas = new WMCanvas
        {
            Name = "Native AOT smoke",
            Path = red,
            LayoutSchemaVersion = 2,
            BorderThickness = new WMThickness { Bottom = 12 },
            BackgroundColor = "#FFFFFFFF",
            ImageProperties = new WMImage { Show = true },
            CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.FollowPrimary }
        };
        WMPosterAssetSlots.EnsurePrimary(canvas).DefaultAssetId = "default";
        var line = (WMLine)WMControlTree.Add(canvas, typeof(WMLine), null);
        line.Color = "#000000FF";
        line.Thickness = 2;
        line.Style = new WMStyle
        {
            Position = WMPosition.Absolute,
            Left = WMStyleLength.Percent(10),
            Bottom = WMStyleLength.Percent(2),
            Width = WMStyleLength.Percent(80)
        };
        var duplicate = WMControlTree.Duplicate(canvas, line.ID);
        Require(duplicate is WMLine && duplicate.ID != line.ID && canvas.Children.Count == 2,
            "Duplicating an editor layer failed.");
        await store.SaveForEditorAsync(canvas, templates);
        var config = await File.ReadAllTextAsync(Path.Combine(templates, canvas.ID, "config.json"));
        var saved = Global.ReadConfig(config);
        Require(saved.LayoutSchemaVersion == 2 && saved.Children.Count == 2
            && saved.Children.All(child => child is WMLine { Style.Position: WMPosition.Absolute }),
            "The saved V2 template could not be read back.");
        var legacy = Global.ReadConfig("""
            { "ID":"LEGACY", "Name":"Old template", "CanvasType":0,
              "Texts":[], "Logos":[], "Lines":[], "Containers":[] }
            """);
        Require(legacy.ID == "LEGACY", "Legacy template import failed.");

        string id;
        await using (var host = new WMNativeWorkspaceHost(sessions))
        {
            id = await host.CreateAsync();
            await host.Controller.ImportMediaAsync([Source(red), Source(blue)]);
            Require(host.Controller.State.Media.Count == 2, "Source import failed.");
            await host.Controller.CommitTemplateAsync(new(saved.ID, config), WMApplyScope.Selected);
            Require(host.Controller.State.TemplateId == saved.ID && host.Controller.State.PreviewUrl is not null,
                "Applying the template or rendering its preview failed.");
            var color = new WMColorRecipe();
            color.Grade.Exposure = .25f;
            color.Grade.Hsl[WMHslBand.Red].Saturation = 5;
            await host.Controller.UpdateColorGradeAsync(color, true);
            Require(host.Controller.State.CanUndo, "The workspace did not record its edits.");
        }

        await using (var host = new WMNativeWorkspaceHost(sessions))
        {
            Require(await host.OpenAsync(id) && host.Controller.State.TemplateId == saved.ID
                && host.Controller.State.Media.Count == 2 && host.Controller.State.CanUndo,
                "Reopening the workspace lost its template or history.");
            await host.Controller.UndoAsync();
            await host.Controller.RedoAsync();
            var ids = host.Controller.State.Media.Select(media => media.Id).ToArray();
            var request = new WMExportRequest(ids, WMExportFormat.Jpeg8, null, 96, WMExportDestinationKind.SystemPicker)
            {
                DestinationDirectory = Path.Combine(root, "exports")
            };
            var result = await host.Controller.ExportAsync(request);
            Require(result.IsSuccess && result.Items.Count == ids.Length,
                "Batch export failed: " + string.Join(", ", result.Items.Select(item => item.ErrorMessage)));
            foreach (var item in result.Items)
            {
                var path = item.DestinationHandle ?? throw new InvalidOperationException("No export file was written.");
                using var photo = SKBitmap.Decode(path);
                Require(photo is { Width: 480, Height: > 320 }, "The export has invalid dimensions.");
                var bytes = await File.ReadAllBytesAsync(path);
                Require(bytes.AsSpan().IndexOf("ICC_PROFILE\0"u8) >= 0, "The export lost its ICC profile.");
            }
            var diagnostics = await host.Traces.CreateReportAsync();
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(diagnostics));
            Require(document.RootElement.GetProperty("schemaVersion").GetInt32() == 2,
                "Workspace diagnostics could not be exported.");
        }

        await File.WriteAllTextAsync(reportPath, """
            {"nativeAot":true,"jsonReflection":false,"templateRoundTrip":true,"workspaceReopen":true,"batchJpeg":true,"diagnosticReport":true}
            """);
    }

    private static IWMPhotoImportSource Source(string file) =>
        new WMPhotoImportSource(Path.GetFileName(file), _ => Task.FromResult<Stream>(File.OpenRead(file)));

    private static string WritePhoto(string path, SKColor color)
    {
        using var bitmap = new SKBitmap(480, 320);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        using var output = File.Create(path);
        encoded.SaveTo(output);
        return path;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
