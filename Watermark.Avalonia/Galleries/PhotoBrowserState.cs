using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Watermark.Shared.Storage;

namespace Watermark.Avalonia.Galleries;

internal sealed record GalleryColorEdit(long Length, long Modified, string RecipeJson);

internal sealed record PhotoBrowserState(PhotoListOptions Ordering, bool InfoOpen, bool Histogram, Dictionary<string, PhotoNotes> Notes, string[]? CollapsedSections = null, PhotoGridAppearance? Grid = null)
{
    public Dictionary<string, string[]> ExternalChecks { get; init; } = [];
    public string? LastSaveDirectory { get; init; }
    public bool HasSeenStartupTour { get; init; }
    public bool MergePhotos { get; init; }
    public PhotoBrowserViewMode ViewMode { get; init; } = PhotoBrowserViewMode.Grid;
    public double GalleryStripHeight { get; init; } = 108;

    public Dictionary<string, GalleryColorEdit> ColorEdits { get; init; } = new(PhotoGalleryCatalog.Paths);

    public PhotoBrowserState WithColorEdits(IReadOnlyDictionary<string, GalleryColorEdit?> changes)
    {
        var edits = new Dictionary<string, GalleryColorEdit>(ColorEdits, PhotoGalleryCatalog.Paths);
        foreach (var (key, edit) in changes)
        {
            if (edit is null) edits.Remove(key);
            else edits[key] = edit;
        }
        return this with { ColorEdits = edits };
    }

    public PhotoBrowserState SetChecks(string id, string[]? paths)
    {
        var checks = new Dictionary<string, string[]>(ExternalChecks);
        if (paths is null) checks.Remove(id); else checks[id] = paths;
        return this with { ExternalChecks = checks };
    }

    public PhotoListColumnPreferences FileList { get; init; } = new();
    public Dictionary<string, PhotoListColumnPreferences> GalleryLists { get; init; } = [];

    public PhotoListColumnPreferences ListPreferences(string? scope) =>
        scope is null ? FileList : GalleryLists.GetValueOrDefault(scope) ?? new();

    public PhotoBrowserState WithListPreferences(string? scope, Func<PhotoListColumnPreferences, PhotoListColumnPreferences> change)
    {
        if (scope is null) return this with { FileList = change(FileList) };
        var lists = new Dictionary<string, PhotoListColumnPreferences>(GalleryLists)
        {
            [scope] = change(ListPreferences(scope))
        };
        return this with { GalleryLists = lists };
    }

    public string[] TagLibrary { get; init; } = [];
    public static PhotoBrowserState Empty() => new(new(), false, false, new(PhotoGalleryCatalog.Paths));

    public PhotoBrowserState WithNote(string path, PhotoNotes? value)
    {
        var notes = new Dictionary<string, PhotoNotes>(Notes, PhotoGalleryCatalog.Paths);
        if (value is null) notes.Remove(path); else notes[path] = value;
        return this with { Notes = notes, TagLibrary = CollectTags(notes) };
    }

    public PhotoBrowserState RemoveNotes(IEnumerable<string> paths)
    {
        var notes = new Dictionary<string, PhotoNotes>(Notes, PhotoGalleryCatalog.Paths);
        var changed = false;
        var edits = new Dictionary<string, GalleryColorEdit>(ColorEdits, PhotoGalleryCatalog.Paths);
        foreach (var path in paths)
        {
            changed |= notes.Remove(path);
            changed |= edits.Remove(path);
        }
        return changed ? this with { Notes = notes, ColorEdits = edits, TagLibrary = CollectTags(notes) } : this;
    }

    public PhotoBrowserState RemapPhotos(IEnumerable<(string From, string To)> moves, IEnumerable<string> removed, bool keepExisting = false)
    {
        var notes = new Dictionary<string, PhotoNotes>(PhotoGalleryCatalog.Paths);
        var grades = new Dictionary<string, GalleryColorEdit?>(PhotoGalleryCatalog.Paths);
        foreach (var (from, to) in moves)
        {
            if ((!keepExisting || !Notes.ContainsKey(to)) && Notes.TryGetValue(from, out var note)) notes[to] = note;
            if ((!keepExisting || !ColorEdits.ContainsKey(to)) && ColorEdits.TryGetValue(from, out var grade)) grades[to] = grade;
        }
        var result = RemoveNotes(removed);
        if (notes.Count > 0) result = result.CopyNotes(notes);
        if (grades.Count > 0) result = result.WithColorEdits(grades);
        return result;
    }

    public PhotoBrowserState CopyNotes(IReadOnlyDictionary<string, PhotoNotes> additions)
    {
        var notes = new Dictionary<string, PhotoNotes>(Notes, PhotoGalleryCatalog.Paths);
        foreach (var (path, note) in additions) notes[path] = note;
        return this with { Notes = notes, TagLibrary = CollectTags(notes) };
    }

    public PhotoBrowserState EditNotes(IReadOnlyDictionary<string, PhotoNotes> originals, Func<PhotoNotes, PhotoNotes> edit)
    {
        var notes = new Dictionary<string, PhotoNotes>(Notes, PhotoGalleryCatalog.Paths);
        foreach (var (path, original) in originals)
            notes[path] = edit(notes.GetValueOrDefault(path) ?? original);
        return this with { Notes = notes, TagLibrary = CollectTags(notes) };
    }

    private static string[] CollectTags(IReadOnlyDictionary<string, PhotoNotes> notes) =>
        notes.Values.SelectMany(n => n.Tags).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    public PhotoBrowserState Normalize()
    {
        var options = Ordering ?? new PhotoListOptions();
        var notes = new Dictionary<string, PhotoNotes>(Notes ?? [], PhotoGalleryCatalog.Paths);
        return this with
        {
            Ordering = options with
            {
                Sort = Enum.IsDefined(options.Sort) ? options.Sort : PhotoSort.Added,
                Group = Enum.IsDefined(options.Group) ? options.Group : PhotoGroup.None
            },
            Grid = (Grid ?? new PhotoGridAppearance()).Normalize(),
            ViewMode = Enum.IsDefined(ViewMode) ? ViewMode : PhotoBrowserViewMode.Grid,
            GalleryStripHeight = double.IsFinite(GalleryStripHeight) && GalleryStripHeight > 0
                ? Math.Round(Math.Clamp(GalleryStripHeight, 84, 168))
                : 108,
            FileList = FileList ?? new(),
            GalleryLists = GalleryLists ?? [],
            ExternalChecks = ExternalChecks ?? [],
            ColorEdits = new(ColorEdits ?? [], PhotoGalleryCatalog.Paths),
            Notes = notes,
            TagLibrary = CollectTags(notes)
        };
    }
}

internal sealed record HomeBrowserSummary(
    string[] TagLibrary,
    string[] FavoriteKeys,
    IReadOnlyDictionary<string, string[]> TagKeys,
    bool HasSeenStartupTour);

/// <summary>
/// SQLite-backed desktop photo browser store with incremental diff writes for notes, tags,
/// color edits, external selection checks, and list column preferences.
/// </summary>
internal sealed class DesktopPhotoBrowserStore
{
    private const string SettingsNs = "desktop_browser";
    private readonly string legacyPath;
    private readonly WMSqliteDatabase database;

    public DesktopPhotoBrowserStore(string directoryOrLegacyFilePath)
    {
        var full = Path.GetFullPath(directoryOrLegacyFilePath);
        legacyPath = full.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? full
            : Path.Combine(full, "browser.json");
        database = WMDatabaseRegistry.ForRoot(Path.GetDirectoryName(legacyPath)!);
    }

    private Task EnsureMigratedAsync(CancellationToken ct = default) =>
        WMLegacyMigrationHelper.RunOnceAsync(
            database,
            "legacy:desktop-browser:" + legacyPath,
            legacyPath,
            () => File.Exists(legacyPath),
            (conn, tx) =>
            {
                try
                {
                    var text = File.ReadAllText(legacyPath);
                    var legacy = JsonSerializer.Deserialize(text, PhotoBrowserJson.Default.PhotoBrowserState);
                    if (legacy is null) return 0;
                    var normalized = legacy.Normalize();
                    var current = ReadState(conn, tx);
                    WriteDiff(conn, tx, current, normalized);
                    return 1 + normalized.Notes.Count + normalized.ColorEdits.Count;
                }
                catch
                {
                    return 0;
                }
            },
            () => WMLegacyMigrationHelper.TryDeleteWithCompanions(legacyPath),
            ct);

    /// <summary>Fast partial read for initial home screen paint (tags + favorite/tag keys only, deferring full notes &amp; color edits).</summary>
    public async Task<HomeBrowserSummary> ReadHomeSummaryAsync(CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.ReadAsync((conn, _) =>
        {
            var seenTour = bool.TryParse(
                WMSettingsStore.GetString(conn, null, SettingsNs, "has_seen_startup_tour"),
                out var tour) && tour;

            var favoriteKeys = WMSqliteDatabase.QueryList(
                conn,
                null,
                "SELECT photo_key FROM photo_notes WHERE scope = $scope AND favorite != 0;",
                static r => r.GetString(0),
                ("$scope", WMPhotoBrowserRepository.DesktopScope)).ToArray();

            var tagBuckets = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in WMSqliteDatabase.QueryList(
                conn,
                null,
                "SELECT photo_key, tag_display FROM photo_tags WHERE scope = $scope ORDER BY tag_display COLLATE NOCASE, sort_order ASC;",
                static r => (Key: r.GetString(0), Tag: r.GetString(1)),
                ("$scope", WMPhotoBrowserRepository.DesktopScope)))
            {
                if (string.IsNullOrWhiteSpace(row.Tag)) continue;
                if (!tagBuckets.TryGetValue(row.Tag, out var list))
                    tagBuckets[row.Tag] = list = [];
                list.Add(row.Key);
            }

            var tags = tagBuckets.Keys
                .Order(StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
            var tagKeys = new Dictionary<string, string[]>(tagBuckets.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var (tag, list) in tagBuckets)
                tagKeys[tag] = list.Distinct(PhotoGalleryCatalog.Paths).ToArray();

            return Task.FromResult(new HomeBrowserSummary(tags, favoriteKeys, tagKeys, seenTour));
        }, ct).ConfigureAwait(false);
    }

    public async Task<PhotoBrowserState> ReadAsync(CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.ReadAsync((conn, _) => Task.FromResult(ReadState(conn, null)), ct).ConfigureAwait(false);
    }

    public async Task<PhotoBrowserState> UpdateAsync(Func<PhotoBrowserState, PhotoBrowserState> change, CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.WriteAsync((conn, tx, _) =>
        {
            var before = ReadState(conn, tx);
            var after = change(before).Normalize();
            WriteDiff(conn, tx, before, after);
            return Task.FromResult(after);
        }, ct).ConfigureAwait(false);
    }

    private static PhotoBrowserState ReadState(SqliteConnection conn, SqliteTransaction? tx)
    {
        var prefs = WMSettingsStore.GetNamespace(conn, tx, SettingsNs);
        var ordering = TryDeserialize(prefs.GetValueOrDefault("ordering_json"), PhotoBrowserJson.Default.PhotoListOptions)
            ?? new PhotoListOptions();
        var infoOpen = bool.TryParse(prefs.GetValueOrDefault("info_open"), out var io) && io;
        var histogram = bool.TryParse(prefs.GetValueOrDefault("histogram"), out var hist) && hist;
        var collapsed = TryDeserialize(prefs.GetValueOrDefault("collapsed_sections_json"), PhotoBrowserJson.Default.StringArray);
        var grid = TryDeserialize(prefs.GetValueOrDefault("grid_json"), PhotoBrowserJson.Default.PhotoGridAppearance);
        var lastSaveDir = prefs.GetValueOrDefault("last_save_directory");
        var seenTour = bool.TryParse(prefs.GetValueOrDefault("has_seen_startup_tour"), out var tour) && tour;
        var mergePhotos = bool.TryParse(prefs.GetValueOrDefault("merge_photos"), out var mp) && mp;
        var viewMode = Enum.TryParse<PhotoBrowserViewMode>(prefs.GetValueOrDefault("view_mode"), out var vm)
            ? vm : PhotoBrowserViewMode.Grid;
        var stripHeight = double.TryParse(prefs.GetValueOrDefault("gallery_strip_height"), CultureInfo.InvariantCulture, out var sh)
            ? sh : 108;
        var fileList = TryDeserialize(prefs.GetValueOrDefault("file_list_json"), PhotoBrowserJson.Default.PhotoListColumnPreferences)
            ?? new PhotoListColumnPreferences();

        var noteRows = WMPhotoBrowserRepository.ReadAllNotes(conn, tx, WMPhotoBrowserRepository.DesktopScope, PhotoGalleryCatalog.Paths);
        var notes = new Dictionary<string, PhotoNotes>(noteRows.Count, PhotoGalleryCatalog.Paths);
        foreach (var (key, row) in noteRows)
        {
            var pick = Enum.TryParse<PhotoPick>(row.PickState, out var parsedPick)
                ? parsedPick
                : Enum.TryParse<PhotoPick>(row.ColorLabel, out var legacyPick) ? legacyPick : PhotoPick.None;
            var colorLabel = WMXmpMetadata.ParseColorLabel(row.ColorLabel);
            notes[key] = new PhotoNotes(row.Favorite, row.Rating, pick, row.Title, row.Description)
            {
                ColorLabel = colorLabel,
                Tags = row.Tags
            };
        }

        var colorRows = WMPhotoBrowserRepository.ReadAllColorEdits(conn, tx, WMPhotoBrowserRepository.DesktopScope, PhotoGalleryCatalog.Paths);
        var colorEdits = new Dictionary<string, GalleryColorEdit>(colorRows.Count, PhotoGalleryCatalog.Paths);
        foreach (var (key, row) in colorRows)
            colorEdits[key] = new GalleryColorEdit(row.FileLength, row.FileModified, row.RecipeJson);

        var externalChecks = WMPhotoBrowserRepository.ReadAllExternalChecks(conn, tx, WMPhotoBrowserRepository.DesktopScope);
        var listRows = WMPhotoBrowserRepository.ReadAllListPreferences(conn, tx);
        var galleryLists = new Dictionary<string, PhotoListColumnPreferences>(listRows.Count, StringComparer.Ordinal);
        foreach (var (scope, json) in listRows)
        {
            if (TryDeserialize(json, PhotoBrowserJson.Default.PhotoListColumnPreferences) is { } parsed)
                galleryLists[scope] = parsed;
        }

        var tags = WMPhotoBrowserRepository.GetDistinctTags(conn, tx, WMPhotoBrowserRepository.DesktopScope);

        return new PhotoBrowserState(ordering, infoOpen, histogram, notes, collapsed, grid)
        {
            ExternalChecks = externalChecks,
            LastSaveDirectory = string.IsNullOrEmpty(lastSaveDir) ? null : lastSaveDir,
            HasSeenStartupTour = seenTour,
            MergePhotos = mergePhotos,
            ViewMode = viewMode,
            GalleryStripHeight = stripHeight,
            ColorEdits = colorEdits,
            FileList = fileList,
            GalleryLists = galleryLists,
            TagLibrary = tags
        }.Normalize();
    }

    private static void WriteDiff(SqliteConnection conn, SqliteTransaction tx, PhotoBrowserState before, PhotoBrowserState after)
    {
        var settings = new List<KeyValuePair<string, string>>(11)
        {
            new("ordering_json", JsonSerializer.Serialize(after.Ordering, PhotoBrowserJson.Default.PhotoListOptions)),
            new("info_open", after.InfoOpen.ToString()),
            new("histogram", after.Histogram.ToString()),
            new("collapsed_sections_json", after.CollapsedSections is null ? "" : JsonSerializer.Serialize(after.CollapsedSections, PhotoBrowserJson.Default.StringArray)),
            new("grid_json", JsonSerializer.Serialize(after.Grid ?? new PhotoGridAppearance(), PhotoBrowserJson.Default.PhotoGridAppearance)),
            new("last_save_directory", after.LastSaveDirectory ?? ""),
            new("has_seen_startup_tour", after.HasSeenStartupTour.ToString()),
            new("merge_photos", after.MergePhotos.ToString()),
            new("view_mode", after.ViewMode.ToString()),
            new("gallery_strip_height", after.GalleryStripHeight.ToString(CultureInfo.InvariantCulture)),
            new("file_list_json", JsonSerializer.Serialize(after.FileList, PhotoBrowserJson.Default.PhotoListColumnPreferences))
        };
        WMSettingsStore.SetBatch(conn, tx, SettingsNs, settings);

        // Incremental notes diff
        foreach (var oldKey in before.Notes.Keys)
        {
            if (!after.Notes.ContainsKey(oldKey))
                WMPhotoBrowserRepository.DeleteNote(conn, tx, WMPhotoBrowserRepository.DesktopScope, oldKey);
        }
        foreach (var (key, note) in after.Notes)
        {
            var nextRow = ToNoteRow(key, note);
            if (!before.Notes.TryGetValue(key, out var prev) || !WMPhotoBrowserRepository.NoteEquals(ToNoteRow(key, prev), nextRow))
                WMPhotoBrowserRepository.UpsertNote(conn, tx, WMPhotoBrowserRepository.DesktopScope, nextRow);
        }

        // Incremental color edits diff
        foreach (var oldKey in before.ColorEdits.Keys)
        {
            if (!after.ColorEdits.ContainsKey(oldKey))
                WMPhotoBrowserRepository.DeleteColorEdit(conn, tx, WMPhotoBrowserRepository.DesktopScope, oldKey);
        }
        foreach (var (key, edit) in after.ColorEdits)
        {
            if (!before.ColorEdits.TryGetValue(key, out var prev) || prev != edit)
            {
                WMPhotoBrowserRepository.UpsertColorEdit(
                    conn,
                    tx,
                    WMPhotoBrowserRepository.DesktopScope,
                    new WMPhotoColorEditRow(key, edit.Length, edit.Modified, edit.RecipeJson));
            }
        }

        // Incremental external checks diff
        foreach (var oldId in before.ExternalChecks.Keys)
        {
            if (!after.ExternalChecks.ContainsKey(oldId))
                WMPhotoBrowserRepository.SetExternalChecks(conn, tx, WMPhotoBrowserRepository.DesktopScope, oldId, null);
        }
        foreach (var (id, paths) in after.ExternalChecks)
        {
            if (!before.ExternalChecks.TryGetValue(id, out var prev) || !prev.SequenceEqual(paths, StringComparer.Ordinal))
                WMPhotoBrowserRepository.SetExternalChecks(conn, tx, WMPhotoBrowserRepository.DesktopScope, id, paths);
        }

        // Incremental gallery list column preferences diff
        foreach (var oldScope in before.GalleryLists.Keys)
        {
            if (!after.GalleryLists.ContainsKey(oldScope))
                WMPhotoBrowserRepository.DeleteListPreference(conn, tx, oldScope);
        }
        foreach (var (scope, pref) in after.GalleryLists)
        {
            var json = JsonSerializer.Serialize(pref, PhotoBrowserJson.Default.PhotoListColumnPreferences);
            if (!before.GalleryLists.TryGetValue(scope, out var prev)
                || JsonSerializer.Serialize(prev, PhotoBrowserJson.Default.PhotoListColumnPreferences) != json)
            {
                WMPhotoBrowserRepository.UpsertListPreference(conn, tx, scope, json);
            }
        }
    }

    private static WMPhotoNoteRow ToNoteRow(string key, PhotoNotes note) =>
        new(
            key,
            note.Favorite,
            note.Rating,
            WMXmpMetadata.ToXmpLabel(note.ColorLabel),
            note.Title ?? string.Empty,
            note.Description ?? string.Empty,
            null,
            note.Tags ?? [],
            note.Pick == PhotoPick.None ? null : note.Pick.ToString());

    private static T? TryDeserialize<T>(string? json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize(json, typeInfo); }
        catch (JsonException) { return null; }
    }
}

[JsonSerializable(typeof(PhotoBrowserState))]
[JsonSerializable(typeof(PhotoListOptions))]
[JsonSerializable(typeof(PhotoGridAppearance))]
[JsonSerializable(typeof(PhotoListColumnPreferences))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(GalleryPhotoMetadata))]
[JsonSerializable(typeof(Dictionary<string, GalleryPhotoMetadata>), TypeInfoPropertyName = "GalleryMetadataEntries")]
internal partial class PhotoBrowserJson : JsonSerializerContext;
