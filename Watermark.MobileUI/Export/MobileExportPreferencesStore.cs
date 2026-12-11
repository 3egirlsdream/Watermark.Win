using System.Globalization;
using System.Text.Json;
using Watermark.MobileUI.Serialization;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Watermark.Shared.Storage;

namespace Watermark.MobileUI.Export;

public sealed class MobileExportPreferencesStore
{
    private const string SettingsNs = "mobile_export";
    private readonly string legacyPath;
    private readonly WMSqliteDatabase database;

    public MobileExportPreferencesStore(string rootDir)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDir));
        legacyPath = Path.Combine(fullRoot, "mobile-export-preferences.json");
        database = WMDatabaseRegistry.ForRoot(fullRoot);
    }

    private Task EnsureMigratedAsync(CancellationToken ct = default) =>
        WMLegacyMigrationHelper.RunOnceAsync(
            database,
            "legacy:mobile-export:" + legacyPath,
            legacyPath,
            () => File.Exists(legacyPath),
            (conn, tx) =>
            {
                try
                {
                    var text = File.ReadAllText(legacyPath);
                    var legacy = JsonSerializer.Deserialize(text, MobileJsonContext.Default.MobileExportPreferencesRecord);
                    if (legacy is null) return 0;
                    WriteCore(conn, tx, legacy);
                    return 1;
                }
                catch
                {
                    return 0;
                }
            },
            () => WMLegacyMigrationHelper.TryDeleteWithCompanions(legacyPath),
            ct);

    public async Task<MobileExportPreferencesRecord> ReadAsync(CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.ReadAsync((conn, _) =>
        {
            var prefs = WMSettingsStore.GetNamespace(conn, null, SettingsNs);
            if (prefs.Count == 0)
            {
                return Task.FromResult(new MobileExportPreferencesRecord(
                    "", 92, "default", 4096, nameof(WMExportDestinationKind.PlatformDefault)));
            }
            return Task.FromResult(new MobileExportPreferencesRecord(
                prefs.GetValueOrDefault("format") ?? "",
                int.TryParse(prefs.GetValueOrDefault("jpeg_quality"), CultureInfo.InvariantCulture, out var q) ? q : 92,
                prefs.GetValueOrDefault("size_preset") ?? "default",
                int.TryParse(prefs.GetValueOrDefault("custom_long_edge"), CultureInfo.InvariantCulture, out var edge) ? edge : 4096,
                prefs.GetValueOrDefault("destination_kind") ?? nameof(WMExportDestinationKind.PlatformDefault)));
        }, ct).ConfigureAwait(false);
    }

    public async Task WriteAsync(MobileExportPreferencesRecord record, CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        await database.WriteAsync((conn, tx, _) =>
        {
            WriteCore(conn, tx, record);
            return Task.CompletedTask;
        }, ct).ConfigureAwait(false);
    }

    private static void WriteCore(Microsoft.Data.Sqlite.SqliteConnection conn, Microsoft.Data.Sqlite.SqliteTransaction tx, MobileExportPreferencesRecord record) =>
        WMSettingsStore.SetBatch(conn, tx, SettingsNs,
        [
            new("format", record.Format ?? ""),
            new("jpeg_quality", record.JpegQuality.ToString(CultureInfo.InvariantCulture)),
            new("size_preset", record.SizePreset ?? "default"),
            new("custom_long_edge", record.CustomLongEdge.ToString(CultureInfo.InvariantCulture)),
            new("destination_kind", record.DestinationKind ?? nameof(WMExportDestinationKind.PlatformDefault))
        ]);

    internal static WMExportDraft Apply(MobileExportPreferencesRecord preferences, MobileExportCapabilities capabilities)
    {
        var format = preferences.Format switch
        {
            nameof(WMExportFormat.Jpeg8) => WMExportFormat.Jpeg8,
            nameof(WMExportFormat.Png16) when capabilities.CanPng16 => WMExportFormat.Png16,
            nameof(WMExportFormat.Tiff16) when capabilities.CanTiff16 => WMExportFormat.Tiff16,
            _ => capabilities.RecommendedFormat
        };
        int? edge = preferences.SizePreset switch { "max:3840" => 3840, "max:1920" => 1920, "custom" => -1, _ => null };
        // A folder grant belongs to the active sheet. Restore the preset, and acquire a fresh grant on demand.
        var destination = preferences.DestinationKind == nameof(WMExportDestinationKind.SystemPicker)
            ? WMExportDestinationKind.SystemPicker : WMExportDestinationKind.PlatformDefault;
        return new(format, edge, Math.Clamp(preferences.CustomLongEdge, 320, 16384),
            Math.Clamp(preferences.JpegQuality, 60, 100), destination);
    }

    internal Task SaveDraftAsync(WMExportDraft draft, CancellationToken ct)
    {
        var preset = draft.MaximumLongEdge switch { 3840 => "max:3840", 1920 => "max:1920", -1 => "custom", _ => "default" };
        return WriteAsync(new(draft.Format.ToString(), draft.Quality, preset, draft.CustomMaximumLongEdge,
            draft.Destination.ToString()), ct);
    }
}
