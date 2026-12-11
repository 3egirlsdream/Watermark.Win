#nullable enable

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Watermark.Shared.Storage;

namespace Watermark.Razor.Workspace;

/// <summary>
/// Session-local persistent artifact index backed by SQLite with indexed LRU cleanup.
/// Poster and derived media files are owned by the session and remain available for history.
/// </summary>
public sealed partial class WMArtifactCache : IWMArtifactCache
{
    private const int SchemaVersion = 1;
    private const string ArtifactDirectoryName = "artifacts";
    private const string IndexFileName = "cache-index.json";
    private const string LayoutFingerprintPrefix = "__layout__:";
    private static readonly ConcurrentDictionary<string, int> ActiveLeases =
        new(StringComparer.Ordinal);

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
    [JsonSerializable(typeof(CacheIndex))]
    private sealed partial class CacheJsonContext : JsonSerializerContext
    {
    }

    public async Task<WMArtifactCacheEntry?> TryGetAsync(
        string sessionDirectory,
        string fingerprint,
        CancellationToken cancellationToken = default)
    {
        var context = Context(sessionDirectory, fingerprint);
        var db = WMDatabaseRegistry.ForRoot(context.SessionRoot);
        await EnsureLegacyIndexMigratedAsync(db, context, cancellationToken).ConfigureAwait(false);

        var row = await db.ReadAsync((conn, _) => Task.FromResult(WMSqliteDatabase.QuerySingleOrDefault(
            conn,
            null,
            """
            SELECT relative_path, file_length, last_access_ms
            FROM artifact_cache_entries
            WHERE session_root = $root AND fingerprint = $fp;
            """,
            static r => (RelativePath: r.GetString(0), Length: r.GetInt64(1), LastAccessMs: r.GetInt64(2)),
            ("$root", context.SessionRoot),
            ("$fp", fingerprint))), cancellationToken).ConfigureAwait(false);

        if (row == default) return null;
        var path = ResolveIndexedPath(context.SessionRoot, row.RelativePath);
        if (!IsValid(path, row.Length))
        {
            await db.WriteAsync((conn, tx, _) =>
            {
                WMSqliteDatabase.ExecuteNonQuery(
                    conn,
                    tx,
                    "DELETE FROM artifact_cache_entries WHERE session_root = $root AND fingerprint = $fp;",
                    ("$root", context.SessionRoot),
                    ("$fp", fingerprint));
                return Task.CompletedTask;
            }, cancellationToken).ConfigureAwait(false);
            return null;
        }

        var touchedUtc = DateTime.UtcNow;
        var touchedMs = new DateTimeOffset(touchedUtc, TimeSpan.Zero).ToUnixTimeMilliseconds();
        await db.WriteAsync((conn, tx, _) =>
        {
            WMSqliteDatabase.ExecuteNonQuery(
                conn,
                tx,
                "UPDATE artifact_cache_entries SET last_access_ms = $ts WHERE session_root = $root AND fingerprint = $fp;",
                ("$ts", touchedMs),
                ("$root", context.SessionRoot),
                ("$fp", fingerprint));
            return Task.CompletedTask;
        }, cancellationToken).ConfigureAwait(false);

        return new WMArtifactCacheEntry(fingerprint, path, row.Length, touchedUtc);
    }

    public async Task<WMArtifactCacheEntry> CommitAsync(
        string sessionDirectory,
        string fingerprint,
        string filePath,
        long budgetBytes,
        CancellationToken cancellationToken = default)
    {
        var context = Context(sessionDirectory, fingerprint);
        var fullPath = Path.GetFullPath(filePath);
        EnsureInsideSession(context.SessionRoot, fullPath);
        if (!File.Exists(fullPath) || new FileInfo(fullPath).Length <= 0)
            throw new InvalidDataException("不能缓存不存在或为空的产物。");

        var db = WMDatabaseRegistry.ForRoot(context.SessionRoot);
        await EnsureLegacyIndexMigratedAsync(db, context, cancellationToken).ConfigureAwait(false);

        var info = new FileInfo(fullPath);
        var relativePath = Path.GetRelativePath(context.SessionRoot, fullPath);
        var evictable = IsEvictable(context.SessionRoot, fullPath) ? 1 : 0;
        var nowUtc = DateTime.UtcNow;
        var nowMs = new DateTimeOffset(nowUtc, TimeSpan.Zero).ToUnixTimeMilliseconds();

        await db.WriteAsync((conn, tx, _) =>
        {
            WMSqliteDatabase.ExecuteNonQuery(
                conn,
                tx,
                """
                INSERT INTO artifact_cache_entries(session_root, fingerprint, relative_path, file_length, is_evictable, last_access_ms, layout_json)
                VALUES($root, $fp, $rel, $len, $evict, $ts, NULL)
                ON CONFLICT(session_root, fingerprint) DO UPDATE SET
                    relative_path = excluded.relative_path,
                    file_length = excluded.file_length,
                    is_evictable = excluded.is_evictable,
                    last_access_ms = excluded.last_access_ms;
                """,
                ("$root", context.SessionRoot),
                ("$fp", fingerprint),
                ("$rel", relativePath),
                ("$len", info.Length),
                ("$evict", evictable),
                ("$ts", nowMs));

            TrimInTransaction(conn, tx, context, Math.Max(1, budgetBytes), fingerprint);
            return Task.CompletedTask;
        }, cancellationToken).ConfigureAwait(false);

        return new WMArtifactCacheEntry(fingerprint, fullPath, info.Length, nowUtc);
    }

    public IDisposable AcquireLease(string sessionDirectory, string fingerprint)
    {
        var context = Context(sessionDirectory, fingerprint);
        ActiveLeases.AddOrUpdate(context.LeaseKey, 1, (_, count) => checked(count + 1));
        return new ArtifactLease(context.LeaseKey);
    }

    public async Task TrimAsync(
        string sessionDirectory,
        long budgetBytes,
        CancellationToken cancellationToken = default)
    {
        var context = Context(sessionDirectory, "trim");
        var db = WMDatabaseRegistry.ForRoot(context.SessionRoot);
        await EnsureLegacyIndexMigratedAsync(db, context, cancellationToken).ConfigureAwait(false);

        await db.WriteAsync((conn, tx, _) =>
        {
            TrimInTransaction(conn, tx, context, Math.Max(1, budgetBytes), protectedFingerprint: null);
            return Task.CompletedTask;
        }, cancellationToken).ConfigureAwait(false);
    }

    internal static void DeleteSessionEntries(string sessionDirectory)
    {
        if (string.IsNullOrWhiteSpace(sessionDirectory)) return;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sessionDirectory));
        var db = WMDatabaseRegistry.ForRoot(root);
        db.Write((conn, tx) =>
        {
            WMSqliteDatabase.ExecuteNonQuery(
                conn,
                tx,
                "DELETE FROM artifact_cache_entries WHERE session_root = $root;",
                ("$root", root));
        });
    }

    internal static string? TryReadLayoutJson(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath)) return null;
        var fullImagePath = Path.GetFullPath(imagePath);
        var (sessionRoot, relativePath) = ResolveLayoutKey(fullImagePath);
        var db = WMDatabaseRegistry.ForRoot(sessionRoot);
        var layoutFp = LayoutFingerprintPrefix + relativePath;

        var legacyLayoutFile = fullImagePath + ".layout.json";
        if (File.Exists(legacyLayoutFile))
        {
            WMLegacyMigrationHelper.RunOnce(
                db,
                "legacy:layout:" + fullImagePath,
                legacyLayoutFile,
                () => File.Exists(legacyLayoutFile),
                (conn, tx) =>
                {
                    try
                    {
                        var json = File.ReadAllText(legacyLayoutFile);
                        if (string.IsNullOrWhiteSpace(json)) return 0;
                        UpsertLayoutRow(conn, tx, sessionRoot, layoutFp, relativePath, json);
                        return 1;
                    }
                    catch
                    {
                        return 0;
                    }
                },
                () => WMLegacyMigrationHelper.TryDeleteFile(legacyLayoutFile));
        }

        return db.Read(conn => WMSqliteDatabase.QueryString(
            conn,
            null,
            """
            SELECT layout_json FROM artifact_cache_entries
            WHERE session_root = $root AND fingerprint = $fp AND layout_json IS NOT NULL;
            """,
            ("$root", sessionRoot),
            ("$fp", layoutFp)));
    }

    internal static Task SaveLayoutJsonAsync(string imagePath, string layoutJson, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        var fullImagePath = Path.GetFullPath(imagePath);
        var (sessionRoot, relativePath) = ResolveLayoutKey(fullImagePath);
        var db = WMDatabaseRegistry.ForRoot(sessionRoot);
        var layoutFp = LayoutFingerprintPrefix + relativePath;
        return db.WriteAsync((conn, tx, _) =>
        {
            UpsertLayoutRow(conn, tx, sessionRoot, layoutFp, relativePath, layoutJson);
            return Task.CompletedTask;
        }, cancellationToken);
    }

    internal static void DeleteLayoutJson(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath)) return;
        var fullImagePath = Path.GetFullPath(imagePath);
        var (sessionRoot, relativePath) = ResolveLayoutKey(fullImagePath);
        var db = WMDatabaseRegistry.ForRoot(sessionRoot);
        var layoutFp = LayoutFingerprintPrefix + relativePath;
        db.Write((conn, tx) =>
        {
            WMSqliteDatabase.ExecuteNonQuery(
                conn,
                tx,
                "DELETE FROM artifact_cache_entries WHERE session_root = $root AND fingerprint = $fp;",
                ("$root", sessionRoot),
                ("$fp", layoutFp));
        });
        WMLegacyMigrationHelper.TryDeleteFile(fullImagePath + ".layout.json");
    }

    private static void UpsertLayoutRow(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        Microsoft.Data.Sqlite.SqliteTransaction tx,
        string sessionRoot,
        string layoutFingerprint,
        string relativePath,
        string layoutJson)
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        WMSqliteDatabase.ExecuteNonQuery(
            conn,
            tx,
            """
            INSERT INTO artifact_cache_entries(session_root, fingerprint, relative_path, file_length, is_evictable, last_access_ms, layout_json)
            VALUES($root, $fp, $rel, 0, 0, $ts, $json)
            ON CONFLICT(session_root, fingerprint) DO UPDATE SET
                relative_path = excluded.relative_path,
                last_access_ms = excluded.last_access_ms,
                layout_json = excluded.layout_json;
            """,
            ("$root", sessionRoot),
            ("$fp", layoutFingerprint),
            ("$rel", relativePath),
            ("$ts", nowMs),
            ("$json", layoutJson));
    }

    private static (string SessionRoot, string RelativePath) ResolveLayoutKey(string fullImagePath)
    {
        var dir = Path.GetDirectoryName(fullImagePath) ?? fullImagePath;
        var parent = Path.GetDirectoryName(dir);
        if (parent is not null && string.Equals(Path.GetFileName(dir), ArtifactDirectoryName, StringComparison.OrdinalIgnoreCase))
        {
            var root = Path.TrimEndingDirectorySeparator(parent);
            return (root, Path.GetRelativePath(root, fullImagePath));
        }
        var grandParent = parent is null ? null : Path.GetDirectoryName(parent);
        if (grandParent is not null && string.Equals(Path.GetFileName(parent), ArtifactDirectoryName, StringComparison.OrdinalIgnoreCase))
        {
            var root = Path.TrimEndingDirectorySeparator(grandParent);
            return (root, Path.GetRelativePath(root, fullImagePath));
        }
        var normalizedDir = Path.TrimEndingDirectorySeparator(dir);
        return (normalizedDir, Path.GetFileName(fullImagePath));
    }

    private static void TrimInTransaction(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        Microsoft.Data.Sqlite.SqliteTransaction tx,
        CacheContext context,
        long budgetBytes,
        string? protectedFingerprint)
    {
        // Indexed LRU scan: uses idx_artifact_lru(session_root, is_evictable, last_access_ms ASC)
        var candidates = WMSqliteDatabase.QueryList(
            conn,
            tx,
            """
            SELECT fingerprint, relative_path, file_length
            FROM artifact_cache_entries
            WHERE session_root = $root AND is_evictable = 1
            ORDER BY last_access_ms ASC;
            """,
            static r => (Fingerprint: r.GetString(0), RelativePath: r.GetString(1), Length: r.GetInt64(2)),
            ("$root", context.SessionRoot));

        var valid = new List<(string Fingerprint, string RelativePath, string Path, long Length)>(candidates.Count);
        long total = 0;

        foreach (var item in candidates)
        {
            var path = ResolveIndexedPath(context.SessionRoot, item.RelativePath);
            if (!IsValid(path, item.Length))
            {
                DeleteEntryAndLayout(conn, tx, context.SessionRoot, item.Fingerprint, item.RelativePath);
                continue;
            }
            valid.Add((item.Fingerprint, item.RelativePath, path, item.Length));
            total += item.Length;
        }

        foreach (var item in valid)
        {
            if (total <= budgetBytes) break;
            if (string.Equals(item.Fingerprint, protectedFingerprint, StringComparison.Ordinal)
                || ActiveLeases.ContainsKey(LeaseKey(context.SessionRoot, item.Fingerprint)))
                continue;

            if (!TryDelete(item.Path)) continue;
            DeleteEntryAndLayout(conn, tx, context.SessionRoot, item.Fingerprint, item.RelativePath);
            total -= item.Length;
        }
    }

    private static void DeleteEntryAndLayout(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        Microsoft.Data.Sqlite.SqliteTransaction tx,
        string sessionRoot,
        string fingerprint,
        string relativePath)
    {
        WMSqliteDatabase.ExecuteNonQuery(
            conn,
            tx,
            "DELETE FROM artifact_cache_entries WHERE session_root = $root AND fingerprint IN ($fp, $layoutFp);",
            ("$root", sessionRoot),
            ("$fp", fingerprint),
            ("$layoutFp", LayoutFingerprintPrefix + relativePath));
    }

    private static Task EnsureLegacyIndexMigratedAsync(
        WMSqliteDatabase db,
        CacheContext context,
        CancellationToken cancellationToken)
    {
        var indexPath = Path.Combine(context.SessionRoot, ArtifactDirectoryName, IndexFileName);
        return WMLegacyMigrationHelper.RunOnceAsync(
            db,
            "legacy:artifact-cache:" + context.SessionRoot,
            indexPath,
            () => File.Exists(indexPath),
            (conn, tx) =>
            {
                try
                {
                    var text = File.ReadAllText(indexPath);
                    var index = JsonSerializer.Deserialize(text, CacheJsonContext.Default.CacheIndex);
                    if (index is not { Version: SchemaVersion, Entries: not null }) return 0;
                    var count = 0;
                    foreach (var (fp, entry) in index.Entries)
                    {
                        if (string.IsNullOrWhiteSpace(fp) || string.IsNullOrWhiteSpace(entry.RelativePath)) continue;
                        var fullPath = ResolveIndexedPath(context.SessionRoot, entry.RelativePath);
                        var evictable = IsEvictable(context.SessionRoot, fullPath) ? 1 : 0;
                        var ts = new DateTimeOffset(
                            entry.LastAccessUtc.Kind == DateTimeKind.Utc ? entry.LastAccessUtc : entry.LastAccessUtc.ToUniversalTime(),
                            TimeSpan.Zero).ToUnixTimeMilliseconds();
                        WMSqliteDatabase.ExecuteNonQuery(
                            conn,
                            tx,
                            """
                            INSERT OR IGNORE INTO artifact_cache_entries(session_root, fingerprint, relative_path, file_length, is_evictable, last_access_ms, layout_json)
                            VALUES($root, $fp, $rel, $len, $evict, $ts, NULL);
                            """,
                            ("$root", context.SessionRoot),
                            ("$fp", fp),
                            ("$rel", entry.RelativePath),
                            ("$len", entry.Length),
                            ("$evict", evictable),
                            ("$ts", ts));
                        count++;
                    }
                    return count;
                }
                catch
                {
                    return 0;
                }
            },
            () => WMLegacyMigrationHelper.TryDeleteWithCompanions(indexPath),
            cancellationToken);
    }

    internal static string GetPosterOutputDirectory(string sessionRoot) =>
        Path.Combine(sessionRoot, ArtifactDirectoryName, "poster");

    internal static string GetDerivedMediaOutputDirectory(string sessionRoot) =>
        Path.Combine(sessionRoot, ArtifactDirectoryName, "derived");

    private static bool IsEvictable(string sessionRoot, string fullPath)
    {
        var directory = Path.GetDirectoryName(fullPath);
        return !string.Equals(directory, GetPosterOutputDirectory(sessionRoot), StringComparison.OrdinalIgnoreCase)
               && !string.Equals(directory, GetDerivedMediaOutputDirectory(sessionRoot), StringComparison.OrdinalIgnoreCase);
    }

    private static CacheContext Context(string sessionDirectory, string fingerprint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sessionDirectory));
        return new CacheContext(root, LeaseKey(root, fingerprint));
    }

    private static string ResolveIndexedPath(string sessionRoot, string relativePath)
    {
        var path = Path.GetFullPath(Path.Combine(sessionRoot, relativePath));
        EnsureInsideSession(sessionRoot, path);
        return path;
    }

    private static void EnsureInsideSession(string sessionRoot, string path)
    {
        var relative = Path.GetRelativePath(sessionRoot, path);
        if (relative == ".."
            || relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            || Path.IsPathRooted(relative))
            throw new InvalidDataException("缓存路径越出了当前会话。");
    }

    private static bool IsValid(string path, long expectedLength)
    {
        try
        {
            return expectedLength > 0
                   && File.Exists(path)
                   && new FileInfo(path).Length == expectedLength;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            if (!path.EndsWith(".layout.json", StringComparison.OrdinalIgnoreCase))
            {
                var layoutPath = path + ".layout.json";
                if (File.Exists(layoutPath)) File.Delete(layoutPath);
            }
            return !File.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    private static string LeaseKey(string sessionRoot, string fingerprint) =>
        $"{sessionRoot}\n{fingerprint}";

    private sealed class ArtifactLease(string key) : IDisposable
    {
        private string? activeKey = key;

        public void Dispose()
        {
            var value = Interlocked.Exchange(ref activeKey, null);
            if (value is null) return;
            while (ActiveLeases.TryGetValue(value, out var count))
            {
                if (count <= 1)
                {
                    if (((ICollection<KeyValuePair<string, int>>)ActiveLeases)
                        .Remove(new KeyValuePair<string, int>(value, count))) return;
                }
                else if (ActiveLeases.TryUpdate(value, count - 1, count))
                {
                    return;
                }
            }
        }
    }

    private sealed record StoredEntry(
        string RelativePath,
        long Length,
        DateTime LastAccessUtc);

    private sealed record CacheContext(
        string SessionRoot,
        string LeaseKey);

    private sealed class CacheIndex
    {
        public int Version { get; set; } = SchemaVersion;
        public Dictionary<string, StoredEntry> Entries { get; set; } =
            new(StringComparer.Ordinal);
    }
}
