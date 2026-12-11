using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using Watermark.Shared.Storage;

namespace Watermark.MobileUI.Gallery;

/// <summary>Persists the last album snapshot so the album tab opens without rescanning MediaStore.</summary>
public sealed class MobileSystemAlbumCache
{
    private const string SettingsNs = "mobile_system_album_cache";
    private readonly string legacyPath;
    private readonly WMSqliteDatabase database;

    public MobileSystemAlbumCache(string rootDir)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDir));
        legacyPath = Path.Combine(fullRoot, "mobile-system-albums-cache.json");
        database = WMDatabaseRegistry.ForRoot(fullRoot);
    }

    private Task EnsureMigratedAsync(CancellationToken ct = default) =>
        WMLegacyMigrationHelper.RunOnceAsync(
            database,
            "legacy:mobile-system-album-cache:" + legacyPath,
            legacyPath,
            () => File.Exists(legacyPath),
            (conn, tx) =>
            {
                try
                {
                    var text = File.ReadAllText(legacyPath);
                    var legacy = JsonSerializer.Deserialize(text, MobileJsonContext.Default.MobileSystemAlbumCacheRecord);
                    if (legacy is null) return 0;
                    WriteCore(conn, tx, legacy.Albums ?? [], legacy.ScannedAtUnixMs);
                    return (legacy.Albums?.Length ?? 0) + 1;
                }
                catch
                {
                    return 0;
                }
            },
            () => WMLegacyMigrationHelper.TryDeleteWithCompanions(legacyPath),
            ct);

    public async Task<MobileSystemAlbumCacheRecord> ReadAsync(CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.ReadAsync((conn, _) =>
        {
            var scannedRaw = WMSettingsStore.GetString(conn, null, SettingsNs, "scanned_at_unix_ms");
            var scannedAt = long.TryParse(scannedRaw, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0L;
            var albums = WMSqliteDatabase.QueryList(
                conn,
                null,
                "SELECT album_id, name, photo_count, preview_entries_json FROM mobile_system_album_cache ORDER BY sort_order ASC;",
                static r => new MobileSystemAlbumCacheAlbum(
                    r.GetString(0),
                    r.GetString(1),
                    r.GetInt32(2),
                    JsonSerializer.Deserialize(r.GetString(3), MobileJsonContext.Default.MobilePhotoEntryArray) ?? [])).ToArray();
            return Task.FromResult(new MobileSystemAlbumCacheRecord(scannedAt, albums));
        }, ct).ConfigureAwait(false);
    }

    public async Task WriteAsync(IReadOnlyList<MobileSystemAlbum> albums, long scannedAtUnixMs, CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        var records = albums.Select(album => new MobileSystemAlbumCacheAlbum(
            album.Id, album.Name, album.PhotoCount, [.. album.PreviewEntries])).ToArray();
        await database.WriteAsync((conn, tx, _) =>
        {
            WriteCore(conn, tx, records, scannedAtUnixMs);
            return Task.CompletedTask;
        }, ct).ConfigureAwait(false);
    }

    private static void WriteCore(SqliteConnection conn, SqliteTransaction tx, IReadOnlyList<MobileSystemAlbumCacheAlbum> albums, long scannedAtUnixMs)
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        WMSettingsStore.SetString(conn, tx, SettingsNs, "scanned_at_unix_ms", scannedAtUnixMs.ToString(CultureInfo.InvariantCulture));
        WMSqliteDatabase.ExecuteNonQuery(conn, tx, "DELETE FROM mobile_system_album_cache;");
        if (albums.Count == 0) return;

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO mobile_system_album_cache(album_id, name, photo_count, preview_entries_json, sort_order, updated_at_ms)
            VALUES($id, $name, $count, $previews, $ord, $ts);
            """;
        var pId = cmd.Parameters.Add("$id", SqliteType.Text);
        var pName = cmd.Parameters.Add("$name", SqliteType.Text);
        var pCount = cmd.Parameters.Add("$count", SqliteType.Integer);
        var pPrev = cmd.Parameters.Add("$previews", SqliteType.Text);
        var pOrd = cmd.Parameters.Add("$ord", SqliteType.Integer);
        var pTs = cmd.Parameters.Add("$ts", SqliteType.Integer);
        pTs.Value = nowMs;
        for (var i = 0; i < albums.Count; i++)
        {
            var album = albums[i];
            pId.Value = album.Id;
            pName.Value = album.Name;
            pCount.Value = album.PhotoCount;
            pPrev.Value = JsonSerializer.Serialize(album.PreviewEntries ?? [], MobileJsonContext.Default.MobilePhotoEntryArray);
            pOrd.Value = i;
            cmd.ExecuteNonQuery();
        }
    }

    public static IReadOnlyList<MobileSystemAlbum> ToAlbums(MobileSystemAlbumCacheRecord record) =>
        record.Albums.Select(album => new MobileSystemAlbum(album.Id, album.Name, album.PhotoCount, album.PreviewEntries)).ToArray();

    /// <summary>
    /// Folds MediaStore deltas into a snapshot. Returns null when a change touches an album that was never
    /// scanned, because its real photo count cannot be derived from the delta alone.
    /// </summary>
    public static MobileSystemAlbum[]? Apply(IReadOnlyList<MobileSystemAlbum> albums,
        IReadOnlyList<MobileSystemAlbumChange> changes)
    {
        if (changes.Count == 0) return [.. albums];
        var byId = albums.ToDictionary(album => album.Id, StringComparer.Ordinal);
        if (changes.Any(change => !byId.ContainsKey(change.AlbumId))) return null;
        var names = byId.ToDictionary(pair => pair.Key, pair => pair.Value.Name, StringComparer.Ordinal);
        var counts = byId.ToDictionary(pair => pair.Key, pair => pair.Value.PhotoCount, StringComparer.Ordinal);
        var previews = byId.ToDictionary(pair => pair.Key, pair => pair.Value.PreviewEntries.ToList(), StringComparer.Ordinal);
        foreach (var change in changes)
        {
            names[change.AlbumId] = change.AlbumName;
            if (change.IsNew) counts[change.AlbumId]++;
            var list = previews[change.AlbumId];
            list.RemoveAll(entry => entry.EntryId == change.Entry.EntryId);
            list.Add(change.Entry);
            previews[change.AlbumId] = [.. list.OrderByDescending(entry => entry.ModifiedUnixMs).Take(3)];
        }
        return albums.Select(album =>
            new MobileSystemAlbum(album.Id, names[album.Id], counts[album.Id], previews[album.Id])).ToArray();
    }
}
