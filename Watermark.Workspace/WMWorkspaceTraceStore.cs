#nullable enable

using System.Security.Cryptography;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Watermark.Shared.Models;
using Watermark.Shared.Storage;

namespace Watermark.Razor.Workspace;

public sealed class WMWorkspaceTraceStore : IWMWorkspaceTraceStore
{
    private const int MaximumTraceRows = 4000;
    private const int MaximumLogRows = 8000;
    private const int MaximumReports = 5;
    private static readonly Regex WindowsPathPattern = new(
        @"(?<![A-Za-z0-9])[A-Za-z]:\\(?:[^\s\""'<>|]+\\?)+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex UnixPathPattern = new(
        @"(?<![A-Za-z0-9])/(?:[^\s\""'<>/]+/)+[^\s\""'<>]*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex EmailPattern = new(
        @"\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex SecretPattern = new(
        @"(?i)\b(bearer|token|secret|password|authorization|api[-_]?key|template[-_]?key)\b\s*[:=]?\s*[^\s,;]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex AccountPattern = new(
        @"(?i)\b(user[-_]?id|user[-_]?name|account[-_]?id|account[-_]?name)\b\s*[:=]\s*[^\s,;]+|账号\s*[:：=]\s*[^\s,，;；]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly string directory;
    private readonly string rootKey;
    private readonly string legacyTracePath;
    private readonly string legacyLogPath;
    private readonly WMSqliteDatabase database;

    public WMWorkspaceTraceStore()
        : this(Path.Combine(Global.AppPath.BasePath, "Cache", "diagnostics"))
    {
    }

    public WMWorkspaceTraceStore(string directory)
    {
        this.directory = Path.GetFullPath(directory);
        rootKey = Path.TrimEndingDirectorySeparator(this.directory);
        legacyTracePath = Path.Combine(this.directory, "workspace-trace.jsonl");
        legacyLogPath = Path.Combine(this.directory, "application-log.jsonl");
        database = WMDatabaseRegistry.ForRoot(this.directory);
    }

    public async Task RecordLogAsync(
        WMDiagnosticLogEvent logEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        var safe = Sanitize(logEvent);
        await EnsureLegacyMigratedAsync(cancellationToken).ConfigureAwait(false);
        var json = JsonSerializer.Serialize(safe, WMWorkspaceTraceJsonContext.Default.WMDiagnosticLogEvent);
        var ts = ToUnixMs(safe.TimestampUtc);

        await database.WriteAsync((conn, tx, _) =>
        {
            WMSqliteDatabase.ExecuteNonQuery(
                conn,
                tx,
                """
                INSERT INTO diagnostic_logs(root_key, timestamp_ms, level, category, event_name, payload_json)
                VALUES($root, $ts, $level, $cat, $ev, $json);
                """,
                ("$root", rootKey),
                ("$ts", ts),
                ("$level", (int)safe.Level),
                ("$cat", safe.Category),
                ("$ev", safe.EventName),
                ("$json", json));

            // Indexed ring trim using idx_diag_logs_root_id(root_key, id DESC)
            var count = WMSqliteDatabase.QueryInt64(
                conn,
                tx,
                "SELECT COUNT(1) FROM diagnostic_logs WHERE root_key = $root;",
                ("$root", rootKey));
            if (count > MaximumLogRows)
            {
                WMSqliteDatabase.ExecuteNonQuery(
                    conn,
                    tx,
                    """
                    DELETE FROM diagnostic_logs
                    WHERE root_key = $root AND id <= (
                        SELECT id FROM diagnostic_logs
                        WHERE root_key = $root
                        ORDER BY id DESC
                        LIMIT 1 OFFSET $keep
                    );
                    """,
                    ("$root", rootKey),
                    ("$keep", MaximumLogRows / 2));
            }
            return Task.CompletedTask;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task RecordAsync(
        WMWorkspaceTraceEvent traceEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(traceEvent);
        var safe = Sanitize(traceEvent);
        await EnsureLegacyMigratedAsync(cancellationToken).ConfigureAwait(false);
        var json = JsonSerializer.Serialize(safe, WMWorkspaceTraceJsonContext.Default.WMWorkspaceTraceEvent);
        var ts = ToUnixMs(safe.TimestampUtc);

        await database.WriteAsync((conn, tx, _) =>
        {
            WMSqliteDatabase.ExecuteNonQuery(
                conn,
                tx,
                """
                INSERT INTO diagnostic_traces(root_key, timestamp_ms, event_name, canceled, cache_hit, payload_json)
                VALUES($root, $ts, $ev, $canceled, $hit, $json);
                """,
                ("$root", rootKey),
                ("$ts", ts),
                ("$ev", safe.EventName),
                ("$canceled", safe.Canceled ? 1 : 0),
                ("$hit", safe.CacheHit ? 1 : 0),
                ("$json", json));

            var count = WMSqliteDatabase.QueryInt64(
                conn,
                tx,
                "SELECT COUNT(1) FROM diagnostic_traces WHERE root_key = $root;",
                ("$root", rootKey));
            if (count > MaximumTraceRows)
            {
                WMSqliteDatabase.ExecuteNonQuery(
                    conn,
                    tx,
                    """
                    DELETE FROM diagnostic_traces
                    WHERE root_key = $root AND id <= (
                        SELECT id FROM diagnostic_traces
                        WHERE root_key = $root
                        ORDER BY id DESC
                        LIMIT 1 OFFSET $keep
                    );
                    """,
                    ("$root", rootKey),
                    ("$keep", MaximumTraceRows / 2));
            }
            return Task.CompletedTask;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<WMWorkspaceTraceEvent>> ReadLatestAsync(
        int take = 100,
        CancellationToken cancellationToken = default)
    {
        await EnsureLegacyMigratedAsync(cancellationToken).ConfigureAwait(false);
        var limit = Math.Clamp(take, 1, 500);
        var rows = await database.ReadAsync((conn, _) => Task.FromResult(WMSqliteDatabase.QueryList(
            conn,
            null,
            "SELECT payload_json FROM diagnostic_traces WHERE root_key = $root ORDER BY id DESC LIMIT $limit;",
            static r => r.GetString(0),
            ("$root", rootKey),
            ("$limit", limit))), cancellationToken).ConfigureAwait(false);

        return rows
            .Select(TryDeserialize)
            .Where(item => item is not null)
            .Cast<WMWorkspaceTraceEvent>()
            .ToArray();
    }

    public async Task<IReadOnlyList<WMDiagnosticLogEvent>> ReadLatestLogsAsync(
        int take = 200,
        CancellationToken cancellationToken = default)
    {
        await EnsureLegacyMigratedAsync(cancellationToken).ConfigureAwait(false);
        var limit = Math.Clamp(take, 1, 1000);
        var rows = await database.ReadAsync((conn, _) => Task.FromResult(WMSqliteDatabase.QueryList(
            conn,
            null,
            "SELECT payload_json FROM diagnostic_logs WHERE root_key = $root ORDER BY id DESC LIMIT $limit;",
            static r => r.GetString(0),
            ("$root", rootKey),
            ("$limit", limit))), cancellationToken).ConfigureAwait(false);

        return rows
            .Select(TryDeserializeLog)
            .Where(item => item is not null)
            .Cast<WMDiagnosticLogEvent>()
            .ToArray();
    }

    public async Task<string> CreateReportAsync(
        WMImagingDiagnosticSnapshot? imaging = null,
        CancellationToken cancellationToken = default)
    {
        var latest = await ReadLatestAsync(500, cancellationToken).ConfigureAwait(false);
        var logs = await ReadLatestLogsAsync(1000, cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(directory);
        var generatedAtUtc = DateTime.UtcNow;
        var reportId = Guid.NewGuid().ToString("N");
        var reportPath = Path.Combine(directory, $"litograph-diagnostics-{generatedAtUtc:yyyyMMdd-HHmmss}.json");
        var temporary = reportPath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(
                temporary,
                JsonSerializer.Serialize(new WMDiagnosticReport(
                    2,
                    reportId,
                    generatedAtUtc,
                    new WMDiagnosticRuntime(
                        Assembly.GetEntryAssembly()?.GetName().Version?.ToString()
                            ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString(),
                        RuntimeInformation.OSDescription,
                        RuntimeInformation.FrameworkDescription,
                        RuntimeInformation.ProcessArchitecture.ToString(),
                        RuntimeInformation.OSArchitecture.ToString(),
                        Environment.ProcessorCount,
                        Environment.Is64BitProcess,
                        Environment.WorkingSet,
                        (int)TimeZoneInfo.Local.GetUtcOffset(generatedAtUtc).TotalMinutes),
                    imaging is null ? null : imaging with
                    {
                        Platform = SanitizeText(imaging.Platform, 256) ?? "Unknown",
                        BackendVersion = SanitizeText(imaging.BackendVersion, 512) ?? "Unknown",
                        ErrorMessage = SanitizeText(imaging.ErrorMessage, 1000),
                        Features = imaging.Features.Select(feature => feature with
                        { UnavailableReason = SanitizeText(feature.UnavailableReason, 1000) }).ToArray()
                    },
                    new WMDiagnosticSummary(
                        latest.Count,
                        logs.Count,
                        logs.Count(item => item.Level >= WMDiagnosticLogLevel.Error),
                        logs.Count(item => item.Level == WMDiagnosticLogLevel.Warning),
                        latest.Count(item => item.Canceled),
                        latest.Count(item => item.CacheHit)),
                    logs,
                    latest), WMDiagnosticReportJsonContext.Default.WMDiagnosticReport),
                Encoding.UTF8,
                cancellationToken).ConfigureAwait(false);
            File.Move(temporary, reportPath, true);
            CleanupReports(reportPath);
            return reportPath;
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
        }
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await EnsureLegacyMigratedAsync(cancellationToken).ConfigureAwait(false);
        await database.WriteAsync((conn, tx, _) =>
        {
            WMSqliteDatabase.ExecuteNonQuery(conn, tx, "DELETE FROM diagnostic_traces WHERE root_key = $root;", ("$root", rootKey));
            WMSqliteDatabase.ExecuteNonQuery(conn, tx, "DELETE FROM diagnostic_logs WHERE root_key = $root;", ("$root", rootKey));
            return Task.CompletedTask;
        }, cancellationToken).ConfigureAwait(false);

        TryDelete(legacyTracePath);
        TryDelete(legacyLogPath);
        if (Directory.Exists(directory))
        {
            foreach (var path in Directory.EnumerateFiles(directory, "litograph-diagnostics-*.json"))
                TryDelete(path);
        }
    }

    public static string SessionKey(string sessionId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sessionId ?? string.Empty));
        return Convert.ToHexString(hash.AsSpan(0, 8));
    }

    private async Task EnsureLegacyMigratedAsync(CancellationToken cancellationToken)
    {
        await WMLegacyMigrationHelper.RunOnceAsync(
            database,
            "legacy:diag-trace:" + rootKey,
            legacyTracePath,
            () => File.Exists(legacyTracePath),
            (conn, tx) =>
            {
                var count = 0;
                try
                {
                    foreach (var line in File.ReadLines(legacyTracePath))
                    {
                        var item = TryDeserialize(line);
                        if (item is null) continue;
                        var safe = Sanitize(item);
                        WMSqliteDatabase.ExecuteNonQuery(
                            conn,
                            tx,
                            """
                            INSERT INTO diagnostic_traces(root_key, timestamp_ms, event_name, canceled, cache_hit, payload_json)
                            VALUES($root, $ts, $ev, $canceled, $hit, $json);
                            """,
                            ("$root", rootKey),
                            ("$ts", ToUnixMs(safe.TimestampUtc)),
                            ("$ev", safe.EventName),
                            ("$canceled", safe.Canceled ? 1 : 0),
                            ("$hit", safe.CacheHit ? 1 : 0),
                            ("$json", JsonSerializer.Serialize(safe, WMWorkspaceTraceJsonContext.Default.WMWorkspaceTraceEvent)));
                        count++;
                    }
                }
                catch
                {
                }
                return count;
            },
            () => WMLegacyMigrationHelper.TryDeleteWithCompanions(legacyTracePath),
            cancellationToken).ConfigureAwait(false);

        await WMLegacyMigrationHelper.RunOnceAsync(
            database,
            "legacy:diag-log:" + rootKey,
            legacyLogPath,
            () => File.Exists(legacyLogPath),
            (conn, tx) =>
            {
                var count = 0;
                try
                {
                    foreach (var line in File.ReadLines(legacyLogPath))
                    {
                        var item = TryDeserializeLog(line);
                        if (item is null) continue;
                        var safe = Sanitize(item);
                        WMSqliteDatabase.ExecuteNonQuery(
                            conn,
                            tx,
                            """
                            INSERT INTO diagnostic_logs(root_key, timestamp_ms, level, category, event_name, payload_json)
                            VALUES($root, $ts, $level, $cat, $ev, $json);
                            """,
                            ("$root", rootKey),
                            ("$ts", ToUnixMs(safe.TimestampUtc)),
                            ("$level", (int)safe.Level),
                            ("$cat", safe.Category),
                            ("$ev", safe.EventName),
                            ("$json", JsonSerializer.Serialize(safe, WMWorkspaceTraceJsonContext.Default.WMDiagnosticLogEvent)));
                        count++;
                    }
                }
                catch
                {
                }
                return count;
            },
            () => WMLegacyMigrationHelper.TryDeleteWithCompanions(legacyLogPath),
            cancellationToken).ConfigureAwait(false);
    }

    private static long ToUnixMs(DateTime dt)
    {
        if (dt == default) return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var utc = dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime();
        return new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds();
    }

    private static WMWorkspaceTraceEvent Sanitize(WMWorkspaceTraceEvent value) => value with
    {
        SessionKey = NormalizeSessionKey(value.SessionKey),
        Fingerprint = NormalizeIdentifier(value.Fingerprint, 96),
        JobId = NormalizeIdentifier(value.JobId, 64),
        EventName = NormalizeToken(value.EventName, 64) ?? "unknown",
        ErrorCode = NormalizeErrorCode(value.ErrorCode)
    };

    private static WMDiagnosticLogEvent Sanitize(WMDiagnosticLogEvent value) => value with
    {
        Category = NormalizeToken(value.Category, 96) ?? "Application",
        EventName = NormalizeToken(value.EventName, 96) ?? "event",
        Message = SanitizeText(value.Message, 1000),
        ExceptionType = NormalizeToken(value.ExceptionType, 128),
        ErrorCode = NormalizeErrorCode(value.ErrorCode),
        SessionKey = string.IsNullOrWhiteSpace(value.SessionKey)
            ? null
            : NormalizeSessionKey(value.SessionKey),
        StackTrace = SanitizeText(value.StackTrace, 4000),
        Properties = value.Properties?
            .Take(24)
            .Select(item => new KeyValuePair<string, string>(
                NormalizeToken(item.Key, 64) ?? "property",
                SanitizeText(item.Value, 256) ?? string.Empty))
            .GroupBy(item => item.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.Ordinal)
    };

    private static string? NormalizeToken(string? value, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var safe = new string(value.Where(character => char.IsLetterOrDigit(character)
                                                       || character is '-' or '_' or '.' or ':').ToArray());
        return safe.Length <= maximumLength ? safe : safe[..maximumLength];
    }

    private static string NormalizeSessionKey(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)
            && value.Length == 16
            && value.All(Uri.IsHexDigit))
            return value.ToUpperInvariant();
        return SessionKey(value ?? string.Empty);
    }

    private static string? NormalizeIdentifier(string? value, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = NormalizeToken(value, maximumLength);
        return string.Equals(normalized, value, StringComparison.Ordinal)
            ? normalized
            : SessionKey(value);
    }

    private static string? NormalizeErrorCode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = NormalizeToken(value, 96);
        return string.Equals(normalized, value, StringComparison.Ordinal)
            ? normalized
            : "redacted";
    }

    private static string? SanitizeText(string? value, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var safe = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        safe = WindowsPathPattern.Replace(safe, "[path]");
        safe = UnixPathPattern.Replace(safe, "[path]");
        safe = EmailPattern.Replace(safe, "[account]");
        safe = AccountPattern.Replace(safe, "account=[redacted]");
        safe = SecretPattern.Replace(safe, "$1=[redacted]");
        return safe.Length <= maximumLength ? safe : safe[..maximumLength];
    }

    private static WMWorkspaceTraceEvent? TryDeserialize(string line)
    {
        try { return JsonSerializer.Deserialize(line, WMWorkspaceTraceJsonContext.Default.WMWorkspaceTraceEvent); }
        catch (JsonException) { return null; }
    }

    private static WMDiagnosticLogEvent? TryDeserializeLog(string line)
    {
        try { return JsonSerializer.Deserialize(line, WMWorkspaceTraceJsonContext.Default.WMDiagnosticLogEvent); }
        catch (JsonException) { return null; }
    }

    private void CleanupReports(string currentReport)
    {
        try
        {
            var stale = Directory.EnumerateFiles(directory, "litograph-diagnostics-*.json")
                .Where(path => !string.Equals(path, currentReport, StringComparison.Ordinal))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Skip(MaximumReports - 1)
                .ToArray();
            foreach (var path in stale) TryDelete(path);
        }
        catch { }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(WMWorkspaceTraceEvent))]
[JsonSerializable(typeof(WMDiagnosticLogEvent))]
internal partial class WMWorkspaceTraceJsonContext : JsonSerializerContext
{
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true)]
[JsonSerializable(typeof(WMDiagnosticReport))]
internal partial class WMDiagnosticReportJsonContext : JsonSerializerContext
{
}

internal sealed record WMDiagnosticReport(
    int SchemaVersion,
    string ReportId,
    DateTime GeneratedAtUtc,
    WMDiagnosticRuntime Runtime,
    WMImagingDiagnosticSnapshot? Imaging,
    WMDiagnosticSummary Summary,
    IReadOnlyList<WMDiagnosticLogEvent> Logs,
    IReadOnlyList<WMWorkspaceTraceEvent> WorkspaceEvents);

internal sealed record WMDiagnosticRuntime(
    string? AppVersion,
    string Os,
    string Framework,
    string ProcessArchitecture,
    string OsArchitecture,
    int ProcessorCount,
    bool Is64BitProcess,
    long WorkingSetBytes,
    int UtcOffsetMinutes);

internal sealed record WMDiagnosticSummary(
    int TraceEventCount,
    int LogEventCount,
    int ErrorCount,
    int WarningCount,
    int CanceledCount,
    int CacheHitCount);
