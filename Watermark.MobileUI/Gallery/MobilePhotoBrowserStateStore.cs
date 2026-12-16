using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using Watermark.Shared.Storage;

namespace Watermark.MobileUI.Gallery;

public sealed class MobilePhotoBrowserStateStore
{
    private const string SettingsNs = "mobile_browser";
    private static readonly MobilePhotoNoteRecord EmptyNote = new(false, 0, []);
    private readonly string legacyPath;
    private readonly WMSqliteDatabase database;

    public MobilePhotoBrowserStateStore(string rootDir)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDir));
        legacyPath = Path.Combine(fullRoot, "mobile-browser-state.json");
        database = WMDatabaseRegistry.ForRoot(fullRoot);
    }

    internal Task EnsureMigratedAsync(CancellationToken ct = default) =>
        WMLegacyMigrationHelper.RunOnceAsync(
            database,
            "legacy:mobile-browser:" + legacyPath,
            legacyPath,
            () => File.Exists(legacyPath),
            (conn, tx) =>
            {
                try
                {
                    var text = File.ReadAllText(legacyPath);
                    var legacy = JsonSerializer.Deserialize(text, MobileJsonContext.Default.MobilePhotoBrowserStateRecord);
                    if (legacy is null) return 0;

                    WMSettingsStore.SetBatch(conn, tx, SettingsNs,
                    [
                        new("active_gallery_id", legacy.ActiveGalleryId ?? ""),
                        new("grid_columns", legacy.GridColumns.ToString(CultureInfo.InvariantCulture)),
                        new("sort_field", string.IsNullOrWhiteSpace(legacy.SortField) ? nameof(PhotoSort.Added) : legacy.SortField),
                        new("sort_descending", legacy.SortDescending.ToString()),
                        new("group_field", string.IsNullOrWhiteSpace(legacy.GroupField) ? nameof(PhotoGroup.None) : legacy.GroupField),
                        new("ignore_file_format", legacy.IgnoreFileFormat.ToString())
                    ]);

                    var count = 1;
                    if (legacy.Notes is not null)
                    {
                        foreach (var (key, note) in legacy.Notes)
                        {
                            WMPhotoBrowserRepository.UpsertNote(conn, tx, WMPhotoBrowserRepository.MobileScope, ToRow(key, note));
                            count++;
                        }
                    }
                    if (legacy.ExternalCheckedByVolume is not null)
                    {
                        foreach (var (volume, paths) in legacy.ExternalCheckedByVolume)
                        {
                            WMPhotoBrowserRepository.SetExternalChecks(conn, tx, WMPhotoBrowserRepository.MobileScope, volume, paths);
                            count++;
                        }
                    }
                    return count;
                }
                catch
                {
                    return 0;
                }
            },
            () => WMLegacyMigrationHelper.TryDeleteWithCompanions(legacyPath),
            ct);

    public async Task<MobilePhotoBrowserStateRecord> ReadAsync(CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.ReadAsync((conn, _) => Task.FromResult(ReadSnapshot(conn, null)), ct).ConfigureAwait(false);
    }

    internal async Task<(MobilePhotoBrowserStateRecord State, int ThumbnailColumns, PhotoListOptions AlbumOrdering)> ReadStateAndThumbnailColumnsAsync(CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.ReadAsync((conn, _) =>
        {
            var prefs = WMSettingsStore.GetNamespace(conn, null, SettingsNs);
            var snapshot = ReadSnapshotFromPrefs(conn, null, prefs);
            var raw = prefs.GetValueOrDefault("thumbnail_columns");
            var cols = int.TryParse(raw, CultureInfo.InvariantCulture, out var parsed) ? parsed : 3;
            var albumOrdering = ReadAlbumOrderingFromPrefs(prefs);
            return Task.FromResult((snapshot, Math.Clamp(cols, 2, 8), albumOrdering));
        }, ct).ConfigureAwait(false);
    }

    public async Task<PhotoListOptions> ReadAlbumOrderingAsync(CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.ReadAsync((conn, _) =>
        {
            var prefs = WMSettingsStore.GetNamespace(conn, null, SettingsNs);
            return Task.FromResult(ReadAlbumOrderingFromPrefs(prefs));
        }, ct).ConfigureAwait(false);
    }

    public async Task<PhotoListOptions> SetAlbumOrderingAsync(PhotoListOptions options, CancellationToken ct = default)
    {
        var normalized = MobileGalleryOrdering.NormalizeMobileOptions(options, allowFolderGroup: false);
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        await database.WriteAsync((conn, tx, _) =>
        {
            WMSettingsStore.SetBatch(conn, tx, SettingsNs,
            [
                new("album_sort_field", normalized.Sort.ToString()),
                new("album_sort_descending", normalized.Descending.ToString()),
                new("album_group_field", normalized.Group.ToString()),
                new("album_ignore_file_format", normalized.IgnoreFileFormat.ToString())
            ]);
            return Task.CompletedTask;
        }, ct).ConfigureAwait(false);
        return normalized;
    }

    public static string GetNoteKey(MobilePhotoEntry entry) =>
        entry.IsExternal && entry.VolumeId is { } volume ? MobileGalleryCatalog.ExternalEntryId(volume, entry.RelativePath) : entry.EntryId;

    public static MobilePhotoNoteRecord GetNote(MobilePhotoBrowserStateRecord state, MobilePhotoEntry entry) =>
        state.Notes.GetValueOrDefault(GetNoteKey(entry)) ?? EmptyNote;

    public Task<MobilePhotoBrowserStateRecord> ToggleFavoriteAsync(MobilePhotoEntry entry, CancellationToken ct = default) =>
        UpdateNoteAsync(entry, note => note with { Favorite = !note.Favorite }, ct);

    public Task<MobilePhotoBrowserStateRecord> SetRatingAsync(MobilePhotoEntry entry, int rating, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rating, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rating, 5);
        return UpdateNoteAsync(entry, note => note with { Rating = rating }, ct);
    }

    public Task<MobilePhotoBrowserStateRecord> ToggleTagAsync(MobilePhotoEntry entry, string tag, CancellationToken ct = default)
    {
        tag = tag.Trim();
        if (tag.Length == 0) throw new ArgumentException("请输入标签名称。", nameof(tag));
        return UpdateNoteAsync(entry, note => note with
        {
            Tags = note.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)
                ? note.Tags.Where(value => !StringComparer.OrdinalIgnoreCase.Equals(value, tag)).ToArray() : [.. note.Tags, tag]
        }, ct);
    }

    public Task<MobilePhotoBrowserStateRecord> SaveColorRecipeAsync(MobilePhotoEntry entry, string? json, CancellationToken ct = default) =>
        UpdateNoteAsync(entry, note => note with { ColorRecipeJson = json }, ct);

    public async Task<string?> GetColorRecipe(MobilePhotoEntry entry, CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        var key = GetNoteKey(entry);
        return await database.ReadAsync((conn, _) =>
            Task.FromResult(WMPhotoBrowserRepository.ReadNote(conn, null, WMPhotoBrowserRepository.MobileScope, key)?.ColorRecipeJson), ct).ConfigureAwait(false);
    }

    public async Task<MobilePhotoBrowserStateRecord> SetActiveGalleryAsync(string galleryId, CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.WriteAsync((conn, tx, _) =>
        {
            WMSettingsStore.SetString(conn, tx, SettingsNs, "active_gallery_id", galleryId ?? "");
            return Task.FromResult(ReadSnapshot(conn, tx));
        }, ct).ConfigureAwait(false);
    }

    public async Task<MobilePhotoBrowserStateRecord> SetViewOptionsAsync(int gridColumns, PhotoListOptions options, CancellationToken ct = default)
    {
        if (gridColumns != 0 && gridColumns is < 2 or > 8) throw new ArgumentOutOfRangeException(nameof(gridColumns));
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.WriteAsync((conn, tx, _) =>
        {
            var batch = new List<KeyValuePair<string, string>>(6)
            {
                new("grid_columns", gridColumns.ToString(CultureInfo.InvariantCulture)),
                new("sort_field", options.Sort.ToString()),
                new("sort_descending", options.Descending.ToString()),
                new("group_field", options.Group.ToString()),
                new("ignore_file_format", options.IgnoreFileFormat.ToString())
            };
            if (gridColumns >= 2)
                batch.Add(new("thumbnail_columns", gridColumns.ToString(CultureInfo.InvariantCulture)));
            WMSettingsStore.SetBatch(conn, tx, SettingsNs, batch);
            return Task.FromResult(ReadSnapshot(conn, tx));
        }, ct).ConfigureAwait(false);
    }

    public async Task<int> ReadThumbnailColumnsAsync(CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.ReadAsync((conn, _) =>
        {
            var raw = WMSettingsStore.GetNamespace(conn, null, SettingsNs).GetValueOrDefault("thumbnail_columns");
            var cols = int.TryParse(raw, CultureInfo.InvariantCulture, out var parsed) ? parsed : 3;
            return Task.FromResult(Math.Clamp(cols, 2, 8));
        }, ct).ConfigureAwait(false);
    }

    public async Task<MobilePhotoBrowserStateRecord> SetExternalCheckedAsync(MobilePhotoEntry entry, bool checkedValue, CancellationToken ct = default)
    {
        if (!entry.IsExternal || entry.VolumeId is not { } volume) throw new ArgumentException("请选择外置照片。", nameof(entry));
        var path = MobileGalleryCatalog.NormalizeRelative(entry.RelativePath);
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.WriteAsync((conn, tx, _) =>
        {
            WMPhotoBrowserRepository.SetExternalCheckItem(conn, tx, WMPhotoBrowserRepository.MobileScope, volume, path, checkedValue);
            return Task.FromResult(ReadSnapshot(conn, tx));
        }, ct).ConfigureAwait(false);
    }

    internal async Task<MobilePhotoBrowserStateRecord> SetExternalCheckedAsync(string volume, IEnumerable<string> paths, CancellationToken ct)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        var normalized = paths.Select(MobileGalleryCatalog.NormalizeRelative).Distinct(StringComparer.Ordinal).ToArray();
        return await database.WriteAsync((conn, tx, _) =>
        {
            WMPhotoBrowserRepository.SetExternalChecks(conn, tx, WMPhotoBrowserRepository.MobileScope, volume, normalized);
            return Task.FromResult(ReadSnapshot(conn, tx));
        }, ct).ConfigureAwait(false);
    }

    public async Task<string[]> GetAllTags(CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.ReadAsync((conn, _) =>
            Task.FromResult(WMPhotoBrowserRepository.GetDistinctTags(conn, null, WMPhotoBrowserRepository.MobileScope)), ct).ConfigureAwait(false);
    }

    public static string[] GetAllTags(MobilePhotoBrowserStateRecord state) => state.Notes.Values.SelectMany(note => note.Tags)
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    private Task<MobilePhotoBrowserStateRecord> UpdateNoteAsync(MobilePhotoEntry entry,
        Func<MobilePhotoNoteRecord, MobilePhotoNoteRecord> update, CancellationToken ct) =>
        UpdateNotesAsync([entry], update, ct);

    internal async Task<MobilePhotoBrowserStateRecord> UpdateNotesAsync(IReadOnlyList<MobilePhotoEntry> entries,
        Func<MobilePhotoNoteRecord, MobilePhotoNoteRecord> update, CancellationToken ct)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        var keys = entries.Select(GetNoteKey).Distinct(StringComparer.Ordinal).ToArray();
        return await database.WriteAsync((conn, tx, _) =>
        {
            foreach (var key in keys)
            {
                var currentRow = WMPhotoBrowserRepository.ReadNote(conn, tx, WMPhotoBrowserRepository.MobileScope, key);
                var current = currentRow is null ? EmptyNote : FromRow(currentRow);
                var updated = update(current);
                WMPhotoBrowserRepository.UpsertNote(conn, tx, WMPhotoBrowserRepository.MobileScope, ToRow(key, updated));
            }
            return Task.FromResult(ReadSnapshot(conn, tx));
        }, ct).ConfigureAwait(false);
    }

    private static MobilePhotoBrowserStateRecord ReadSnapshot(SqliteConnection conn, SqliteTransaction? tx) =>
        ReadSnapshotFromPrefs(conn, tx, WMSettingsStore.GetNamespace(conn, tx, SettingsNs));

    private static MobilePhotoBrowserStateRecord ReadSnapshotFromPrefs(SqliteConnection conn, SqliteTransaction? tx,
        Dictionary<string, string> prefs)
    {
        var activeGalleryId = prefs.GetValueOrDefault("active_gallery_id");
        if (string.IsNullOrEmpty(activeGalleryId)) activeGalleryId = null;
        var gridColumns = int.TryParse(prefs.GetValueOrDefault("grid_columns"), CultureInfo.InvariantCulture, out var cols) ? cols : 3;
        var hasSortField = prefs.TryGetValue("sort_field", out var rawSortField) && !string.IsNullOrWhiteSpace(rawSortField);
        var sortField = hasSortField ? rawSortField! : nameof(PhotoSort.Modified);
        var sortDesc = prefs.TryGetValue("sort_descending", out var sortDescRaw) && bool.TryParse(sortDescRaw, out var desc)
            ? desc : !hasSortField;
        var groupField = prefs.GetValueOrDefault("group_field");
        if (string.IsNullOrWhiteSpace(groupField)) groupField = nameof(PhotoGroup.None);
        var ignoreFormat = bool.TryParse(prefs.GetValueOrDefault("ignore_file_format"), out var ignore) && ignore;

        var noteRows = WMPhotoBrowserRepository.ReadAllNotes(conn, tx, WMPhotoBrowserRepository.MobileScope, StringComparer.Ordinal);
        var notes = new Dictionary<string, MobilePhotoNoteRecord>(noteRows.Count, StringComparer.Ordinal);
        foreach (var (key, row) in noteRows)
            notes[key] = FromRow(row);

        var externalChecks = WMPhotoBrowserRepository.ReadAllExternalChecks(conn, tx, WMPhotoBrowserRepository.MobileScope);
        return new MobilePhotoBrowserStateRecord(activeGalleryId, gridColumns, sortField, sortDesc, groupField, notes, externalChecks, ignoreFormat);
    }

    private static PhotoListOptions ReadAlbumOrderingFromPrefs(Dictionary<string, string> prefs)
    {
        var sort = prefs.TryGetValue("album_sort_field", out var rawSort) && Enum.TryParse<PhotoSort>(rawSort, out var parsedSort)
            ? parsedSort
            : MobileGalleryOrdering.DefaultOptions.Sort;
        var desc = prefs.TryGetValue("album_sort_descending", out var rawDesc) && bool.TryParse(rawDesc, out var parsedDesc)
            ? parsedDesc
            : MobileGalleryOrdering.DefaultOptions.Descending;
        var group = prefs.TryGetValue("album_group_field", out var rawGroup) && Enum.TryParse<PhotoGroup>(rawGroup, out var parsedGroup)
            ? parsedGroup
            : MobileGalleryOrdering.DefaultOptions.Group;
        var ignore = prefs.TryGetValue("album_ignore_file_format", out var rawIgnore) && bool.TryParse(rawIgnore, out var parsedIgnore)
            ? parsedIgnore
            : MobileGalleryOrdering.DefaultOptions.IgnoreFileFormat;
        return MobileGalleryOrdering.NormalizeMobileOptions(new PhotoListOptions(sort, desc, group, IgnoreFileFormat: ignore), allowFolderGroup: false);
    }

    private static WMPhotoNoteRow ToRow(string key, MobilePhotoNoteRecord note) =>
        new(key, note.Favorite, note.Rating, null, string.Empty, string.Empty, note.ColorRecipeJson, note.Tags ?? []);

    private static MobilePhotoNoteRecord FromRow(WMPhotoNoteRow row) =>
        new(row.Favorite, row.Rating, row.Tags, row.ColorRecipeJson);
}
