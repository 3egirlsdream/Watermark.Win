using Watermark.MobileUI.Serialization;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Export;

public sealed class MobileExportPreferencesStore(string rootDir)
{
    private readonly MobileAtomicJsonStore<MobileExportPreferencesRecord> store = new(
        Path.Combine(rootDir, "mobile-export-preferences.json"), MobileJsonContext.Default.MobileExportPreferencesRecord,
        () => new("", 92, "default", 4096, nameof(WMExportDestinationKind.PlatformDefault)));

    public Task<MobileExportPreferencesRecord> ReadAsync(CancellationToken ct = default) => store.ReadAsync(ct);
    public Task WriteAsync(MobileExportPreferencesRecord record, CancellationToken ct = default) => store.WriteAsync(record, ct);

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
