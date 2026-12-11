using System.Text.Json;
using Watermark.MobileUI.Serialization;
using Watermark.Shared.Storage;

namespace Watermark.MobileUI.Gallery;

/// <summary>Persists which system albums the user chose not to show in the album tab.</summary>
public sealed class MobileSystemAlbumStore
{
    private readonly string legacyPath;
    private readonly WMSqliteDatabase database;

    public MobileSystemAlbumStore(string rootDir)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDir));
        legacyPath = Path.Combine(fullRoot, "mobile-system-albums.json");
        database = WMDatabaseRegistry.ForRoot(fullRoot);
    }

    private Task EnsureMigratedAsync(CancellationToken ct = default) =>
        WMLegacyMigrationHelper.RunOnceAsync(
            database,
            "legacy:mobile-system-albums:" + legacyPath,
            legacyPath,
            () => File.Exists(legacyPath),
            (conn, tx) =>
            {
                try
                {
                    var text = File.ReadAllText(legacyPath);
                    var legacy = JsonSerializer.Deserialize(text, MobileJsonContext.Default.MobileSystemAlbumSettingsRecord);
                    if (legacy?.HiddenAlbumIds is null || legacy.HiddenAlbumIds.Length == 0) return 0;
                    var count = 0;
                    foreach (var id in legacy.HiddenAlbumIds)
                    {
                        if (string.IsNullOrWhiteSpace(id)) continue;
                        WMSqliteDatabase.ExecuteNonQuery(
                            conn,
                            tx,
                            "INSERT OR IGNORE INTO mobile_hidden_system_albums(album_id) VALUES($id);",
                            ("$id", id));
                        count++;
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

    public async Task<string[]> ReadHiddenAsync(CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.ReadAsync((conn, _) => Task.FromResult(WMSqliteDatabase.QueryList(
            conn,
            null,
            "SELECT album_id FROM mobile_hidden_system_albums ORDER BY album_id ASC;",
            static r => r.GetString(0)).ToArray()), ct).ConfigureAwait(false);
    }

    public async Task<string[]> SetHiddenAsync(string albumId, bool hidden, CancellationToken ct = default)
    {
        await EnsureMigratedAsync(ct).ConfigureAwait(false);
        return await database.WriteAsync((conn, tx, _) =>
        {
            if (hidden)
            {
                WMSqliteDatabase.ExecuteNonQuery(
                    conn,
                    tx,
                    "INSERT OR IGNORE INTO mobile_hidden_system_albums(album_id) VALUES($id);",
                    ("$id", albumId));
            }
            else
            {
                WMSqliteDatabase.ExecuteNonQuery(
                    conn,
                    tx,
                    "DELETE FROM mobile_hidden_system_albums WHERE album_id = $id;",
                    ("$id", albumId));
            }
            return Task.FromResult(WMSqliteDatabase.QueryList(
                conn,
                tx,
                "SELECT album_id FROM mobile_hidden_system_albums ORDER BY album_id ASC;",
                static r => r.GetString(0)).ToArray());
        }, ct).ConfigureAwait(false);
    }
}
