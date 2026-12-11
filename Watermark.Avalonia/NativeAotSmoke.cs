#if WATERMARK_NATIVE_AOT
using System.Runtime.CompilerServices;
using System.Text.Json;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Watermark.Shared.Storage;

namespace Watermark.Avalonia;

internal static class NativeAotSmoke
{
    public static async Task RunAsync(string reportPath)
    {
        Require(!RuntimeFeature.IsDynamicCodeSupported && !JsonSerializer.IsReflectionEnabledByDefault,
            "Native AOT must run with JSON reflection disabled.");
        var root = Path.GetDirectoryName(Path.GetFullPath(reportPath))!;
        var appDataRoot = Path.Combine(root, "app-data");
        Directory.CreateDirectory(appDataRoot);
        var priorPaths = CaptureAppPaths();
        ApplyAppPaths(appDataRoot);
        try
        {
        await VerifySqliteStorageAndMigrationAsync(Path.Combine(root, "sqlite-smoke"));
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
            {"nativeAot":true,"jsonReflection":false,"sqliteUnified":true,"sqliteMigration":true,"sqliteIndexed":true,"templateRoundTrip":true,"workspaceReopen":true,"batchJpeg":true,"diagnosticReport":true}
            """);
        }
        finally
        {
            WMDatabaseRegistry.ReleaseAll();
            RestoreAppPaths(priorPaths);
        }
    }

    private sealed record AppPathSnapshot(
        string BasePath,
        string TemplatesFolder,
        string ThumbnailFolder,
        string LogoesFolder,
        string OutputFolder,
        string MarketFolder,
        string FontFolder,
        string PresetsFolder);

    private static AppPathSnapshot CaptureAppPaths()
    {
        var paths = Global.AppPath;
        return new AppPathSnapshot(
            paths.BasePath,
            paths.TemplatesFolder,
            paths.ThumbnailFolder,
            paths.LogoesFolder,
            paths.OutputFolder,
            paths.MarketFolder,
            paths.FontFolder,
            paths.PresetsFolder);
    }

    private static void ApplyAppPaths(string dataRoot)
    {
        string Folder(string name)
        {
            var path = Path.Combine(dataRoot, name);
            Directory.CreateDirectory(path);
            return path + Path.DirectorySeparatorChar;
        }

        var paths = Global.AppPath;
        paths.BasePath = dataRoot + Path.DirectorySeparatorChar;
        paths.TemplatesFolder = Folder("Templates");
        paths.ThumbnailFolder = Folder("Thumbnails");
        paths.LogoesFolder = Folder("Logoes");
        paths.OutputFolder = Folder("Output");
        paths.MarketFolder = Folder("Market");
        paths.FontFolder = Folder("fonts");
        paths.PresetsFolder = Folder(Path.Combine("Presets", "color"));
    }

    private static void RestoreAppPaths(AppPathSnapshot snapshot)
    {
        var paths = Global.AppPath;
        paths.BasePath = snapshot.BasePath;
        paths.TemplatesFolder = snapshot.TemplatesFolder;
        paths.ThumbnailFolder = snapshot.ThumbnailFolder;
        paths.LogoesFolder = snapshot.LogoesFolder;
        paths.OutputFolder = snapshot.OutputFolder;
        paths.MarketFolder = snapshot.MarketFolder;
        paths.FontFolder = snapshot.FontFolder;
        paths.PresetsFolder = snapshot.PresetsFolder;
    }

    private static async Task VerifySqliteStorageAndMigrationAsync(string smokeRoot)
    {
        Directory.CreateDirectory(smokeRoot);
        var priorBase = Global.AppPath.BasePath;
        var priorPresets = Global.AppPath.PresetsFolder;
        try
        {
            Global.AppPath.BasePath = smokeRoot + Path.DirectorySeparatorChar;
            Global.AppPath.PresetsFolder = Path.Combine(smokeRoot, "Presets", "color") + Path.DirectorySeparatorChar;

            // 1. Legacy config.json migration + auto-cleanup
            var sysDir = Directory.CreateDirectory(Path.Combine(smokeRoot, "sys")).FullName;
            var legacyConfig = Path.Combine(sysDir, "config.json");
            await File.WriteAllTextAsync(legacyConfig, """{"MAX_THREAD":"3","SECOND_EXIF":"False","DARK_MODE":"True","AGREE_PRIVATE":"True"}""");
            await GlobalConfig.InitConfig();
            Require(!File.Exists(legacyConfig), "Legacy sys/config.json should be removed after SQLite migration.");
            Require(GlobalConfig.DARK_MODE && GlobalConfig.AGREE_PRIVATE && !GlobalConfig.SECOND_EXIF,
                "GlobalConfig failed to restore values from SQLite.");

            // 2. Legacy galleries.json + browser.json migration into unified litograph.db
            var galleriesDir = Directory.CreateDirectory(Path.Combine(smokeRoot, "Galleries")).FullName;
            var legacyGalleries = Path.Combine(galleriesDir, "galleries.json");
            var sampleGallery = new PhotoGallery("g1", "AOT图库", [], [Path.Combine(smokeRoot, "a.jpg")], []);
            await File.WriteAllTextAsync(legacyGalleries, JsonSerializer.Serialize(new[] { sampleGallery }, GalleryJsonContext.Default.PhotoGalleryArray));

            var catalog = new PhotoGalleryCatalog(galleriesDir);
            var galleries = await catalog.ReadAsync();
            Require(!File.Exists(legacyGalleries) && galleries.Length == 1 && galleries[0].Name == "AOT图库",
                "Desktop gallery migration into SQLite failed.");

            var browserStore = new DesktopPhotoBrowserStore(galleriesDir);
            var updated = await browserStore.UpdateAsync(s => s.WithNote(Path.Combine(smokeRoot, "a.jpg"),
                new PhotoNotes(Favorite: true, Rating: 5, Pick: PhotoPick.Accepted, Title: "AOT") { Tags = ["风景", "胶片"] }));
            Require(updated.TagLibrary.Length == 2, "Desktop browser SQLite tag indexing failed.");

            // 3. PresetManager SQLite round-trip
            var recipe = new WMColorRecipe { Id = "aot-preset", Name = "AOT风格" };
            await PresetManager.SaveRecipeAsync(recipe);
            Require(PresetManager.LoadAllRecipes().Any(r => r.Id == "aot-preset"), "PresetManager SQLite save/load failed.");

            // 4. Verify single database file, auto_vacuum = INCREMENTAL (2), index plan & incremental_vacuum
            var db = WMDatabaseRegistry.Default;
            Require(File.Exists(db.DatabasePath), "Unified litograph.db was not created.");
            var autoVacuum = db.Read(conn => WMSqliteDatabase.QueryInt64(conn, null, "PRAGMA auto_vacuum;"));
            Require(autoVacuum == 2, $"Expected auto_vacuum=2 (INCREMENTAL), got {autoVacuum}.");
            var plan = db.Read(conn => string.Join(" | ", WMSqliteDatabase.QueryList(
                conn,
                null,
                "EXPLAIN QUERY PLAN SELECT photo_key FROM photo_tags WHERE scope = 'desktop' AND tag_normalized = '风景';",
                static r => r.GetString(3))));
            Require(plan.Contains("USING", StringComparison.OrdinalIgnoreCase) && plan.Contains("INDEX", StringComparison.OrdinalIgnoreCase),
                "Expected indexed lookup for photo_tags, got: " + plan);
            await db.RunIncrementalVacuumAsync();
        }
        finally
        {
            WMDatabaseRegistry.Release(smokeRoot);
            Global.AppPath.BasePath = priorBase;
            Global.AppPath.PresetsFolder = priorPresets;
        }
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
