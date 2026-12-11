#nullable enable

using System.Text.Json;
using System.Collections.Concurrent;
using Watermark.Shared.Models;
using Watermark.Shared.Storage;

namespace Watermark.Razor.Workspace;

public sealed class WMWorkspaceSessionStore : IWMWorkspaceSessionStore
{
    private const string ManifestFileName = "manifest.json";
    private const string LastGoodManifestFileName = "manifest.lastgood.bak";
    private static readonly WMWorkspaceSessionJsonContext Json = WMWorkspaceSessionJsonContext.Default;
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> ManifestLocks =
        new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, int> ActiveSessionLeases =
        new(StringComparer.Ordinal);

    private readonly WMImageImportService importer;
    private readonly IWMExecutionProfileProvider executionProfiles;
    private readonly string root;
    private readonly string rootKey;
    private readonly WMSqliteDatabase database;
    private readonly bool watermarkOnly;

    public WMWorkspaceSessionStore(
        WMImageImportService importer,
        IWMExecutionProfileProvider executionProfiles)
        : this(importer, executionProfiles, Path.Combine(Global.AppPath.BasePath, "Cache", "editing-sessions"))
    {
    }

    public WMWorkspaceSessionStore(
        WMImageImportService importer,
        IWMExecutionProfileProvider executionProfiles,
        string root,
        bool watermarkOnly = false)
    {
        this.importer = importer;
        this.executionProfiles = executionProfiles;
        this.root = Path.GetFullPath(root);
        rootKey = Path.TrimEndingDirectorySeparator(this.root);
        database = WMDatabaseRegistry.ForRoot(this.root);
        this.watermarkOnly = watermarkOnly;
        Directory.CreateDirectory(this.root);
    }

    public IDisposable AcquireLease(string sessionId)
    {
        ValidateSessionId(sessionId);
        var path = ManifestPath(sessionId);
        ActiveSessionLeases.AddOrUpdate(path, 1, (_, count) => checked(count + 1));
        return new SessionLease(path);
    }

    public string GetSessionDirectory(string sessionId)
    {
        ValidateSessionId(sessionId);
        return SessionDirectory(sessionId);
    }

    public async Task<string> CreateEmptyAsync(
        WMWorkspaceMode mode = WMWorkspaceMode.Template,
        string? returnPath = null,
        CancellationToken token = default)
    {
        if (mode == WMWorkspaceMode.TemplateDesign)
            throw new ArgumentException("模板设计会话必须通过模板设计入口创建。", nameof(mode));

        await CleanupExpiredAsync(token).ConfigureAwait(false);
        var id = Guid.NewGuid().ToString("N");
        var directory = SessionDirectory(id);
        Directory.CreateDirectory(directory);
        try
        {
            var now = DateTime.UtcNow;
            var session = new WMWorkspaceSession
            {
                Id = id,
                Mode = mode,
                ReturnPath = string.IsNullOrWhiteSpace(returnPath)
                    ? null
                    : WMReturnUrl.Normalize(returnPath, "/mac"),
                Media = [],
                MediaCatalog = [],
                ActiveMediaIds = [],
                Artifacts = [],
                CurrentArtifactIdsByMediaId = new Dictionary<string, string>(StringComparer.Ordinal),
                SelectedMediaIds = [],
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                ExpiresAtUtc = now.AddHours(24)
            };
            await SaveAsync(session, token).ConfigureAwait(false);
            return id;
        }
        catch
        {
            TryDeleteDirectory(directory);
            throw;
        }
    }

    public async Task<string> CreateAsync(WMWorkspaceCreateRequest request, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Mode != WMWorkspaceMode.TemplateDesign && request.SourcePaths.Count == 0)
            throw new ArgumentException("工作台至少需要一张图片。", nameof(request));
        foreach (var source in request.SourcePaths)
            if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
                throw new FileNotFoundException("导入的图片不存在。", source);

        await CleanupExpiredAsync(token).ConfigureAwait(false);
        var id = Guid.NewGuid().ToString("N");
        var directory = SessionDirectory(id);
        Directory.CreateDirectory(directory);
        try
        {
            var media = await importer.ImportAsync(
                request.SourcePaths,
                directory,
                executionProfiles.GetInteractiveProfile(),
                cancellationToken: token).ConfigureAwait(false);
            var now = DateTime.UtcNow;
            var session = new WMWorkspaceSession
            {
                Id = id,
                Mode = request.Mode,
                ReturnPath = string.IsNullOrWhiteSpace(request.ReturnPath)
                    ? null
                    : WMReturnUrl.Normalize(request.ReturnPath, "/create"),
                TemplateId = request.TemplateId,
                Media = media,
                MediaCatalog = media,
                ActiveMediaIds = media.Select(item => item.Id).ToArray(),
                Artifacts = media.Select(item => item.Artifact).ToArray(),
                CurrentArtifactIdsByMediaId = media.ToDictionary(
                    item => item.Id, item => item.Artifact.Id, StringComparer.Ordinal),
                SelectedMediaIds = media.Select(item => item.Id).ToArray(),
                CurrentMediaId = media.FirstOrDefault()?.Id,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                ExpiresAtUtc = now.AddHours(24)
            };
            await SaveAsync(session, token).ConfigureAwait(false);
            return id;
        }
        catch
        {
            TryDeleteDirectory(directory);
            throw;
        }
    }

    public async Task<string> CreateAsync(
        WMWorkspaceMode mode,
        IReadOnlyList<IWMPhotoImportSource> sources,
        string? templateId = null,
        CancellationToken token = default,
        string? returnPath = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        if (mode != WMWorkspaceMode.TemplateDesign && sources.Count == 0)
            throw new ArgumentException("工作台至少需要一张图片。", nameof(sources));
        await CleanupExpiredAsync(token).ConfigureAwait(false);
        var id = Guid.NewGuid().ToString("N");
        var directory = SessionDirectory(id);
        Directory.CreateDirectory(directory);
        try
        {
            var media = await importer.ImportAsync(
                sources,
                directory,
                executionProfiles.GetInteractiveProfile(),
                cancellationToken: token).ConfigureAwait(false);
            var now = DateTime.UtcNow;
            var session = new WMWorkspaceSession
            {
                Id = id,
                Mode = mode,
                ReturnPath = string.IsNullOrWhiteSpace(returnPath)
                    ? null
                    : WMReturnUrl.Normalize(returnPath, "/create"),
                TemplateId = templateId,
                Media = media,
                MediaCatalog = media,
                ActiveMediaIds = media.Select(item => item.Id).ToArray(),
                Artifacts = media.Select(item => item.Artifact).ToArray(),
                CurrentArtifactIdsByMediaId = media.ToDictionary(
                    item => item.Id, item => item.Artifact.Id, StringComparer.Ordinal),
                SelectedMediaIds = media.Select(item => item.Id).ToArray(),
                CurrentMediaId = media.FirstOrDefault()?.Id,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                ExpiresAtUtc = now.AddHours(24)
            };
            await SaveAsync(session, token).ConfigureAwait(false);
            return id;
        }
        catch
        {
            TryDeleteDirectory(directory);
            throw;
        }
    }

    public async Task<WMWorkspaceOpenResult> OpenAsync(
        string sessionId,
        CancellationToken token = default)
    {
        ValidateSessionId(sessionId);
        var path = ManifestPath(sessionId);
        await EnsureLegacySessionMigratedAsync(sessionId, token).ConfigureAwait(false);

        WMWorkspaceSession? session;
        var restoredBackup = false;
        try
        {
            var manifestLock = ManifestLocks.GetOrAdd(path, _ => new SemaphoreSlim(1, 1));
            await manifestLock.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var stored = await ReadStoredRowAsync(sessionId, token).ConfigureAwait(false);
                if (stored is null)
                    return new WMWorkspaceOpenResult(WMWorkspaceOpenStatus.Missing, null, []);

                session = DeserializeSession(stored.ManifestJson);
                if (session is null)
                {
                    (session, restoredBackup) = await TryRestoreBackupFromRowAsync(sessionId, stored, token).ConfigureAwait(false);
                    if (session is null)
                        return new WMWorkspaceOpenResult(
                            WMWorkspaceOpenStatus.CorruptManifest,
                            null,
                            [new WMWorkspaceRecoveryIssue(
                                WMWorkspaceOpenStatus.CorruptManifest,
                                "编辑会话清单已损坏，且没有可用备份。",
                                [],
                                [WMWorkspaceRecoveryAction.DiscardSession])]);
                }
            }
            finally { manifestLock.Release(); }
            if (session.SchemaVersion > WMWorkspaceSession.CurrentSchemaVersion)
                return new WMWorkspaceOpenResult(
                    WMWorkspaceOpenStatus.UnsupportedVersion,
                    null,
                    [new WMWorkspaceRecoveryIssue(
                        WMWorkspaceOpenStatus.UnsupportedVersion,
                        $"该会话由更高版本创建（v{session.SchemaVersion}）。",
                        [],
                        [])]);
            if (session.SchemaVersion < WMWorkspaceSession.CurrentSchemaVersion)
                session = await MigrateLegacyAsync(session, path, token).ConfigureAwait(false);
            session = NormalizeSessionGraph(session);
            if (watermarkOnly && session.WatermarksByMediaId is null)
                session = WMWorkspaceController.MaterializeAtCursor(session, session.HistoryCursor);

            if (session.ActiveJobCheckpoint?.Status is WMWorkspaceJobStatus.Preparing or WMWorkspaceJobStatus.Running)
            {
                session = session with
                {
                    ActiveJobCheckpoint = session.ActiveJobCheckpoint with
                    {
                        Status = WMWorkspaceJobStatus.Interrupted,
                        UpdatedAtUtc = DateTime.UtcNow,
                        ErrorMessage = "任务因应用退出而中断，可从最后一个稳定产物重新执行。"
                    }
                };
            }

            var referencedArtifacts = watermarkOnly
                ? session.Media.Select(media => media.Artifact)
                : session.MediaCatalog.Select(media => media.Artifact).Concat(session.Artifacts);
            var missingArtifactIds = referencedArtifacts
                .DistinctBy(item => item.Id, StringComparer.Ordinal)
                .Where(item => !File.Exists(item.FilePath)
                               || item.PreviewPath is { Length: > 0 } preview && !File.Exists(preview)
                               || item.HighPrecision is { FilePath.Length: > 0 } highPrecision
                               && !File.Exists(highPrecision.FilePath))
                .Select(item => item.Id)
                .ToArray();
            if (missingArtifactIds.Length > 0)
                return new WMWorkspaceOpenResult(
                    WMWorkspaceOpenStatus.MissingMedia,
                    session,
                    [new WMWorkspaceRecoveryIssue(
                        WMWorkspaceOpenStatus.MissingMedia,
                        "会话中的部分素材或稳定产物已丢失。",
                        missingArtifactIds,
                        [WMWorkspaceRecoveryAction.RemoveAffectedMedia,
                         WMWorkspaceRecoveryAction.DiscardSession])]);

            var templateIssues = FindTemplateResourceIssues(session);
            if (templateIssues.Count > 0)
                return new WMWorkspaceOpenResult(
                    WMWorkspaceOpenStatus.MissingTemplateResource,
                    session,
                    templateIssues);

            var issues = restoredBackup
                ? new[]
                {
                    new WMWorkspaceRecoveryIssue(
                        WMWorkspaceOpenStatus.CorruptManifest,
                        "已从最后一个有效备份恢复会话。",
                        [],
                        [WMWorkspaceRecoveryAction.RestoreBackup])
                }
                : [];
            return new WMWorkspaceOpenResult(WMWorkspaceOpenStatus.Opened, session, issues);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new WMWorkspaceOpenResult(
                WMWorkspaceOpenStatus.CorruptManifest,
                null,
                [new WMWorkspaceRecoveryIssue(
                    WMWorkspaceOpenStatus.CorruptManifest,
                    ex.Message,
                    [],
                    [WMWorkspaceRecoveryAction.DiscardSession])]);
        }
    }

    public async Task<WMWorkspaceOpenResult> RecoverAsync(
        string sessionId,
        WMWorkspaceRecoveryAction action,
        IReadOnlyList<string> affectedIds,
        CancellationToken token = default)
    {
        ValidateSessionId(sessionId);
        ArgumentNullException.ThrowIfNull(affectedIds);
        if (action == WMWorkspaceRecoveryAction.DiscardSession)
        {
            await DeleteAsync(sessionId).ConfigureAwait(false);
            return new WMWorkspaceOpenResult(WMWorkspaceOpenStatus.Missing, null, []);
        }

        var opened = await OpenAsync(sessionId, token).ConfigureAwait(false);
        var source = opened.Session;
        if (source is null) return opened;
        var affected = affectedIds.ToHashSet(StringComparer.Ordinal);
        if (action == WMWorkspaceRecoveryAction.RemoveAffectedMedia)
        {
            foreach (var media in source.MediaCatalog.Where(media => affectedIds.Contains(media.Id, StringComparer.Ordinal)))
            {
                affected.Add(media.Artifact.Id);
                if (source.CurrentArtifactIdsByMediaId.TryGetValue(media.Id, out var currentArtifactId)) affected.Add(currentArtifactId);
            }
        }
        affected.IntersectWith(opened.Issues.Where(issue => issue.AvailableActions.Contains(action))
            .SelectMany(issue => issue.AffectedIds));
        if (affected.Count == 0) return opened;
        WMWorkspaceSession recovered;
        if (action == WMWorkspaceRecoveryAction.RemoveAffectedMedia)
        {
            var removedMediaIds = source.MediaCatalog
                .Where(media => affected.Contains(media.Artifact.Id)
                                || affected.Contains(media.Id)
                                || affected.Contains(source.CurrentArtifactIdsByMediaId
                                    .GetValueOrDefault(media.Id, string.Empty)))
                .Select(media => media.Id)
                .ToHashSet(StringComparer.Ordinal);
            var catalog = source.MediaCatalog.Where(media => !removedMediaIds.Contains(media.Id)).ToArray();
            var catalogArtifactIds = catalog.Select(media => media.Artifact.Id).ToHashSet(StringComparer.Ordinal);
            var removedArtifactIds = source.MediaCatalog.Where(media => removedMediaIds.Contains(media.Id))
                .Select(media => media.Artifact.Id).Concat(affected).ToHashSet(StringComparer.Ordinal);
            bool MissingOutput(WMImageOperation operation) => operation.OutputArtifactIds.Any(affected.Contains);

            var history = RewriteHistory(source, transaction => RemoveMediaFromTransaction(transaction, removedMediaIds, MissingOutput));
            recovered = history with
            {
                Revision = checked(source.Revision + 1),
                MediaCatalog = catalog,
                Media = source.Media.Where(media => !removedMediaIds.Contains(media.Id)).ToArray(),
                ActiveMediaIds = source.ActiveMediaIds.Where(id => !removedMediaIds.Contains(id)).ToArray(),
                SelectedMediaIds = source.SelectedMediaIds.Where(id => !removedMediaIds.Contains(id)).ToArray(),
                CurrentMediaId = removedMediaIds.Contains(source.CurrentMediaId ?? string.Empty)
                    ? catalog.FirstOrDefault()?.Id
                    : source.CurrentMediaId,
                Artifacts = source.Artifacts.Where(artifact =>
                    !affected.Contains(artifact.Id) || catalogArtifactIds.Contains(artifact.Id)).ToArray(),
                Operations = history.Operations.Where(operation => !MissingOutput(operation)
                    && (operation.InputArtifactIds.Count == 0 || operation.InputArtifactIds.Any(id => !removedArtifactIds.Contains(id)))).ToArray(),
                WatermarksByMediaId = source.WatermarksByMediaId?.Where(item => !removedMediaIds.Contains(item.Key))
                    .ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal),
                ActiveJobCheckpoint = null
            };
        }
        else if (action == WMWorkspaceRecoveryAction.RemoveTemplateOperation)
        {
            bool DamagedTemplate(WMImageOperation operation) => operation.Kind == WMImageOperationKind.Template && affected.Contains(operation.Id);
            var history = RewriteHistory(source, transaction => RemoveOperationsFromTransaction(transaction, DamagedTemplate));
            recovered = history with
            {
                Revision = checked(source.Revision + 1),
                Operations = history.Operations.Where(operation => !DamagedTemplate(operation)).ToArray(),
                TemplateId = source.Operations.Any(DamagedTemplate) ? null : source.TemplateId,
                WatermarksByMediaId = source.WatermarksByMediaId?.ToDictionary(item => item.Key,
                    item => affected.Contains(WatermarkResourceId(item.Key)) ? new WMWorkspaceTemplateSelection(null, null) : item.Value,
                    StringComparer.Ordinal)
            };
        }
        else
        {
            return opened;
        }

        await SaveAsync(WMWorkspaceController.MaterializeAtCursor(recovered, recovered.HistoryCursor), token).ConfigureAwait(false);
        return await OpenAsync(sessionId, token).ConfigureAwait(false);
    }

    public async Task SaveAsync(WMWorkspaceSession session, CancellationToken token = default)
    {
        ValidateSessionId(session.Id);
        await EnsureLegacySessionMigratedAsync(session.Id, token).ConfigureAwait(false);
        var path = ManifestPath(session.Id);
        var saveLock = ManifestLocks.GetOrAdd(path, _ => new SemaphoreSlim(1, 1));
        await saveLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var stored = await ReadStoredRowAsync(session.Id, token).ConfigureAwait(false);
            var persisted = stored is null ? null : DeserializeSession(stored.ManifestJson);
            if (persisted is { SchemaVersion: >= WMWorkspaceSession.CurrentSchemaVersion }
                && session.Revision <= persisted.Revision)
                throw new WMStaleSessionRevisionException(session.Id, session.Revision, persisted.Revision);

            await SaveCoreAsync(NormalizeSessionGraph(session), token).ConfigureAwait(false);
        }
        finally
        {
            saveLock.Release();
        }
    }

    internal Func<string, Exception?>? SaveFailureInjectorForTesting { get; set; }

    private async Task SaveCoreAsync(WMWorkspaceSession session, CancellationToken token)
    {
        if (SaveFailureInjectorForTesting?.Invoke(session.Id) is { } injected)
            throw injected;

        var directory = SessionDirectory(session.Id);
        Directory.CreateDirectory(directory);
        var nowUtc = DateTime.UtcNow;
        var persisted = session with
        {
            UpdatedAtUtc = nowUtc,
            ExpiresAtUtc = nowUtc.AddHours(24)
        };
        var json = JsonSerializer.Serialize(persisted, Json.WMWorkspaceSession);
        var updatedMs = new DateTimeOffset(nowUtc, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var expiresMs = new DateTimeOffset(persisted.ExpiresAtUtc, TimeSpan.Zero).ToUnixTimeMilliseconds();

        await database.WriteAsync((conn, tx, _) =>
        {
            WMSqliteDatabase.ExecuteNonQuery(
                conn,
                tx,
                """
                INSERT INTO workspace_sessions(session_id, root_key, mode, template_id, expires_at_ms, updated_at_ms, manifest_json, last_good_json)
                VALUES($id, $root, $mode, $tpl, $exp, $upd, $json, NULL)
                ON CONFLICT(session_id) DO UPDATE SET
                    root_key = excluded.root_key,
                    mode = excluded.mode,
                    template_id = excluded.template_id,
                    expires_at_ms = excluded.expires_at_ms,
                    updated_at_ms = excluded.updated_at_ms,
                    last_good_json = workspace_sessions.manifest_json,
                    manifest_json = excluded.manifest_json;
                """,
                ("$id", persisted.Id),
                ("$root", rootKey),
                ("$mode", (int)persisted.Mode),
                ("$tpl", persisted.TemplateId),
                ("$exp", expiresMs),
                ("$upd", updatedMs),
                ("$json", json));
            return Task.CompletedTask;
        }, token).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string sessionId)
    {
        ValidateSessionId(sessionId);
        var path = ManifestPath(sessionId);
        var sessionLock = ManifestLocks.GetOrAdd(path, _ => new SemaphoreSlim(1, 1));
        await sessionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await database.WriteAsync((conn, tx, _) =>
            {
                WMSqliteDatabase.ExecuteNonQuery(
                    conn,
                    tx,
                    "DELETE FROM workspace_sessions WHERE session_id = $id;",
                    ("$id", sessionId));
                return Task.CompletedTask;
            }).ConfigureAwait(false);
            WMArtifactCache.DeleteSessionEntries(SessionDirectory(sessionId));
            TryDeleteDirectory(SessionDirectory(sessionId));
        }
        finally { sessionLock.Release(); }
    }

    public async Task<WMWorkspaceSession?> FindTemplateDesignAsync(string templateId, CancellationToken token = default)
    {
        await CleanupExpiredAsync(token).ConfigureAwait(false);
        var ids = await database.ReadAsync((conn, _) => Task.FromResult(WMSqliteDatabase.QueryList(
            conn,
            null,
            """
            SELECT session_id FROM workspace_sessions
            WHERE root_key = $root AND mode = $mode AND template_id = $tpl
            ORDER BY updated_at_ms DESC;
            """,
            static r => r.GetString(0),
            ("$root", rootKey),
            ("$mode", (int)WMWorkspaceMode.TemplateDesign),
            ("$tpl", templateId))), token).ConfigureAwait(false);

        foreach (var id in ids)
        {
            token.ThrowIfCancellationRequested();
            var opened = await OpenAsync(id, token).ConfigureAwait(false);
            if (opened.IsOpened && opened.Session is { Mode: WMWorkspaceMode.TemplateDesign } candidate && candidate.TemplateId == templateId)
                return candidate;
        }
        return null;
    }

    public async Task<IReadOnlyList<WMWorkspaceSession>> ListRecentAsync(
        int take = 5,
        CancellationToken token = default)
    {
        await CleanupExpiredAsync(token).ConfigureAwait(false);
        var limit = Math.Clamp(take, 1, 20);
        var ids = await database.ReadAsync((conn, _) => Task.FromResult(WMSqliteDatabase.QueryList(
            conn,
            null,
            """
            SELECT session_id FROM workspace_sessions
            WHERE root_key = $root
            ORDER BY updated_at_ms DESC;
            """,
            static r => r.GetString(0),
            ("$root", rootKey))), token).ConfigureAwait(false);

        var sessions = new List<WMWorkspaceSession>();
        foreach (var id in ids)
        {
            token.ThrowIfCancellationRequested();
            var opened = await OpenAsync(id, token).ConfigureAwait(false);
            if (opened.IsOpened) sessions.Add(opened.Session!);
            if (sessions.Count >= limit) break;
        }
        return sessions;
    }

    public async Task<IReadOnlyList<WMWorkspaceRecentEntry>> ListRecentEntriesAsync(int take = 20, CancellationToken token = default)
    {
        await CleanupExpiredAsync(token).ConfigureAwait(false);
        var limit = Math.Clamp(take, 1, 20);
        var rows = await database.ReadAsync((conn, _) => Task.FromResult(WMSqliteDatabase.QueryList(
            conn,
            null,
            """
            SELECT session_id, updated_at_ms FROM workspace_sessions
            WHERE root_key = $root
            ORDER BY updated_at_ms DESC;
            """,
            static r => (Id: r.GetString(0), UpdatedMs: r.GetInt64(1)),
            ("$root", rootKey))), token).ConfigureAwait(false);

        var entries = new List<WMWorkspaceRecentEntry>();
        foreach (var (id, updatedMs) in rows)
        {
            token.ThrowIfCancellationRequested();
            var result = await OpenAsync(id, token).ConfigureAwait(false);
            if (result.Status == WMWorkspaceOpenStatus.Missing) continue;
            var updatedUtc = DateTimeOffset.FromUnixTimeMilliseconds(updatedMs).UtcDateTime;
            entries.Add(WMWorkspaceRecentEntry.FromResult(id, result, updatedUtc));
            if (entries.Count >= limit) break;
        }
        return entries;
    }

    public async Task CleanupExpiredAsync(CancellationToken token = default)
    {
        await EnsureAllLegacySessionsMigratedAsync(token).ConfigureAwait(false);

        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var expiredIds = await database.ReadAsync((conn, _) => Task.FromResult(WMSqliteDatabase.QueryList(
            conn,
            null,
            "SELECT session_id FROM workspace_sessions WHERE root_key = $root AND expires_at_ms <= $now;",
            static r => r.GetString(0),
            ("$root", rootKey),
            ("$now", nowMs))), token).ConfigureAwait(false);

        var removable = expiredIds
            .Where(id => !ActiveSessionLeases.ContainsKey(ManifestPath(id)))
            .ToArray();

        if (removable.Length > 0)
        {
            await database.WriteAsync((conn, tx, _) =>
            {
                foreach (var id in removable)
                {
                    WMSqliteDatabase.ExecuteNonQuery(
                        conn,
                        tx,
                        "DELETE FROM workspace_sessions WHERE session_id = $id;",
                        ("$id", id));
                }
                return Task.CompletedTask;
            }, token).ConfigureAwait(false);

            foreach (var id in removable)
            {
                WMArtifactCache.DeleteSessionEntries(SessionDirectory(id));
                TryDeleteDirectory(SessionDirectory(id));
            }
        }

        if (!Directory.Exists(root)) return;
        var activeInDb = (await database.ReadAsync((conn, _) => Task.FromResult(WMSqliteDatabase.QueryList(
            conn,
            null,
            "SELECT session_id FROM workspace_sessions WHERE root_key = $root;",
            static r => r.GetString(0),
            ("$root", rootKey))), token).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);

        foreach (var directory in new DirectoryInfo(root).EnumerateDirectories())
        {
            if (!IsSessionId(directory.Name)) continue;
            token.ThrowIfCancellationRequested();
            try
            {
                if (!activeInDb.Contains(directory.Name)
                    && !ActiveSessionLeases.ContainsKey(ManifestPath(directory.Name))
                    && directory.CreationTimeUtc < DateTime.UtcNow.AddHours(-24))
                {
                    TryDeleteDirectory(directory.FullName);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private sealed class SessionLease(string manifestPath) : IDisposable
    {
        private string? path = manifestPath;

        public void Dispose()
        {
            var current = Interlocked.Exchange(ref path, null);
            if (current is null) return;
            while (ActiveSessionLeases.TryGetValue(current, out var count))
            {
                if (count <= 1)
                {
                    if (((ICollection<KeyValuePair<string, int>>)ActiveSessionLeases)
                        .Remove(new KeyValuePair<string, int>(current, count))) return;
                }
                else if (ActiveSessionLeases.TryUpdate(current, count - 1, count))
                {
                    return;
                }
            }
        }
    }

    private string SessionDirectory(string id) => Path.Combine(root, id);
    private string ManifestPath(string id) => Path.Combine(SessionDirectory(id), ManifestFileName);

    private static void ValidateSessionId(string id)
    {
        if (!IsSessionId(id))
            throw new ArgumentException("工作台会话 ID 无效。", nameof(id));
    }
    private static bool IsSessionId(string id) => !string.IsNullOrWhiteSpace(id) && id.Length <= 64
        && id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
    }

    private async Task<WMWorkspaceSession> MigrateLegacyAsync(
        WMWorkspaceSession session,
        string manifestPath,
        CancellationToken token)
    {
        var sessionLock = ManifestLocks.GetOrAdd(manifestPath, _ => new SemaphoreSlim(1, 1));
        await sessionLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var stored = await ReadStoredRowAsync(session.Id, token).ConfigureAwait(false);
            var current = stored is null ? null : DeserializeSession(stored.ManifestJson);
            if (current is { SchemaVersion: WMWorkspaceSession.CurrentSchemaVersion }) return current;

            var baselineOperations = session.SchemaVersion == 1
                ? new List<WMImageOperation>()
                : session.Operations.ToList();
            var catalog = session.MediaCatalog.Count > 0 ? session.MediaCatalog : session.Media;
            var activeMediaIds = catalog.Select(item => item.Id).ToArray();
            var inputArtifactIds = catalog.Select(item => item.Artifact.Id).ToArray();
            if (session.SchemaVersion == 1 && !string.IsNullOrWhiteSpace(session.TemplateId))
            {
                var configPath = Path.Combine(
                    Global.AppPath.TemplatesFolder, session.TemplateId, "config.json");
                if (File.Exists(configPath))
                {
                    var canvasJson = await File.ReadAllTextAsync(configPath, token).ConfigureAwait(false);
                    baselineOperations.Add(WMImageOperation.Create(
                        WMImageOperationKind.Template,
                        inputArtifactIds,
                        inputArtifactIds.Select(_ => Guid.NewGuid().ToString("N")),
                        new WMWorkspaceTemplateSelection(session.TemplateId, canvasJson),
                        WMWorkspaceOperationJsonContext.Default.WMWorkspaceTemplateSelection));
                }
            }
            if (session.SchemaVersion == 1 && session.ColorRecipe is not null)
            {
                baselineOperations.Add(WMImageOperation.Create(
                    WMImageOperationKind.ColorGrade,
                    inputArtifactIds,
                    inputArtifactIds.Select(_ => Guid.NewGuid().ToString("N")),
                    session.ColorRecipe,
                    WMImageJsonContext.Default.WMColorRecipe));
            }
            baselineOperations = UpgradeColorOperations(baselineOperations).ToList();
            var migratedTransactions = session.SchemaVersion == 1
                ? []
                : UpgradeColorTransactions(NormalizeTransactions(session.Transactions, activeMediaIds));
            var hasLegacyColor = session.ColorRecipe is not null
                || session.ColorRecipesByMediaId.Values.Any(recipe => recipe is not null)
                || baselineOperations.Any(operation => operation.Kind == WMImageOperationKind.ColorGrade)
                || migratedTransactions.Any(transaction => transaction.EffectiveOperations.Any(
                    operation => operation.Kind == WMImageOperationKind.ColorGrade));
            var migratedRecipe = UpgradeRecipe(session.ColorRecipe);
            var migratedRecipeOverrides = session.ColorRecipesByMediaId.ToDictionary(
                pair => pair.Key,
                pair => UpgradeRecipe(pair.Value),
                StringComparer.Ordinal);
            var migrated = session with
            {
                SchemaVersion = WMWorkspaceSession.CurrentSchemaVersion,
                Revision = Math.Max(0, session.Revision),
                Media = catalog,
                MediaCatalog = catalog,
                ActiveMediaIds = activeMediaIds,
                SelectedMediaIds = session.SelectedMediaIds.Count > 0
                    ? session.SelectedMediaIds.Where(activeMediaIds.Contains).ToArray()
                    : catalog.Where(item => item.IsSelected).Select(item => item.Id).ToArray(),
                Artifacts = catalog.Select(item => item.Artifact)
                    .Concat(session.Artifacts)
                    .GroupBy(item => item.Id, StringComparer.Ordinal)
                    .Select(group => group.Last())
                    .ToArray(),
                CurrentArtifactIdsByMediaId = catalog.ToDictionary(
                    item => item.Id,
                    item => !hasLegacyColor
                            && session.CurrentArtifactIdsByMediaId.TryGetValue(item.Id, out var currentArtifactId)
                        ? currentArtifactId
                        : item.Artifact.Id,
                    StringComparer.Ordinal),
                Operations = baselineOperations,
                Transactions = migratedTransactions,
                ColorRecipe = migratedRecipe,
                ColorRecipesByMediaId = migratedRecipeOverrides,
                HistoryCursor = session.SchemaVersion == 1
                    ? 0
                    : Math.Clamp(session.HistoryCursor, 0, session.Transactions.Count),
                RequiredFeatures = session.RequiredFeatures
                    .Distinct()
                    .ToArray(),
                ActiveJobCheckpoint = session.ActiveJobCheckpoint
            };
            migrated = NormalizeSessionGraph(migrated);
            await SaveCoreAsync(migrated, token).ConfigureAwait(false);
            return migrated;
        }
        finally
        {
            sessionLock.Release();
        }
    }

    private sealed record StoredSessionRow(string ManifestJson, string? LastGoodJson);

    private Task<StoredSessionRow?> ReadStoredRowAsync(string sessionId, CancellationToken token) =>
        database.ReadAsync((conn, _) => Task.FromResult(WMSqliteDatabase.QuerySingleOrDefault(
            conn,
            null,
            "SELECT manifest_json, last_good_json FROM workspace_sessions WHERE session_id = $id;",
            static r => new StoredSessionRow(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1)),
            ("$id", sessionId))), token);

    private static WMWorkspaceSession? DeserializeSession(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var deserialized = JsonSerializer.Deserialize(json, Json.WMWorkspaceSession);
            return deserialized is null ? null : CoalesceDeserializedDefaults(deserialized);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<(WMWorkspaceSession? Session, bool Restored)> TryRestoreBackupFromRowAsync(
        string sessionId,
        StoredSessionRow row,
        CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(row.LastGoodJson)) return (null, false);
        var backup = DeserializeSession(row.LastGoodJson);
        if (backup is null || backup.SchemaVersion > WMWorkspaceSession.CurrentSchemaVersion) return (null, false);
        await database.WriteAsync((conn, tx, _) =>
        {
            WMSqliteDatabase.ExecuteNonQuery(
                conn,
                tx,
                "UPDATE workspace_sessions SET manifest_json = $json WHERE session_id = $id;",
                ("$json", row.LastGoodJson),
                ("$id", sessionId));
            return Task.CompletedTask;
        }, token).ConfigureAwait(false);
        return (backup, true);
    }

    private async Task EnsureAllLegacySessionsMigratedAsync(CancellationToken token)
    {
        if (!Directory.Exists(root)) return;
        foreach (var directory in new DirectoryInfo(root).EnumerateDirectories())
        {
            if (!IsSessionId(directory.Name)) continue;
            token.ThrowIfCancellationRequested();
            if (File.Exists(Path.Combine(directory.FullName, ManifestFileName))
                || File.Exists(Path.Combine(directory.FullName, LastGoodManifestFileName)))
            {
                await EnsureLegacySessionMigratedAsync(directory.Name, token).ConfigureAwait(false);
            }
        }
    }

    private async Task EnsureLegacySessionMigratedAsync(string sessionId, CancellationToken token)
    {
        var directory = SessionDirectory(sessionId);
        var manifestPath = Path.Combine(directory, ManifestFileName);
        var lastGoodPath = Path.Combine(directory, LastGoodManifestFileName);
        string[] legacyBackups =
        [
            lastGoodPath,
            Path.Combine(directory, "manifest.v4.bak"),
            Path.Combine(directory, "manifest.v3.bak"),
            Path.Combine(directory, "manifest.v2.bak"),
            Path.Combine(directory, "manifest.v1.bak")
        ];

        if (!File.Exists(manifestPath) && !legacyBackups.Any(File.Exists)) return;

        string? manifestText = null;
        string? lastGoodText = null;
        var updatedUtc = DateTime.UtcNow;
        if (File.Exists(manifestPath))
        {
            manifestText = await File.ReadAllTextAsync(manifestPath, token).ConfigureAwait(false);
            updatedUtc = File.GetLastWriteTimeUtc(manifestPath);
        }
        foreach (var candidate in legacyBackups)
        {
            if (!File.Exists(candidate)) continue;
            var candidateText = await File.ReadAllTextAsync(candidate, token).ConfigureAwait(false);
            if (DeserializeSession(candidateText) is not null)
            {
                lastGoodText = candidateText;
                if (manifestText is null)
                    updatedUtc = File.GetLastWriteTimeUtc(candidate);
                break;
            }
        }

        var parsed = DeserializeSession(manifestText) ?? DeserializeSession(lastGoodText);
        var mode = (int)(parsed?.Mode ?? WMWorkspaceMode.Template);
        var templateId = parsed?.TemplateId;
        var updatedMs = new DateTimeOffset(updatedUtc.Kind == DateTimeKind.Utc ? updatedUtc : updatedUtc.ToUniversalTime(), TimeSpan.Zero).ToUnixTimeMilliseconds();
        var expiresMs = new DateTimeOffset(updatedUtc.AddHours(24), TimeSpan.Zero).ToUnixTimeMilliseconds();
        var effectiveManifest = manifestText ?? lastGoodText ?? string.Empty;

        await database.WriteAsync((conn, tx, _) =>
        {
            WMSqliteDatabase.ExecuteNonQuery(
                conn,
                tx,
                """
                INSERT INTO workspace_sessions(session_id, root_key, mode, template_id, expires_at_ms, updated_at_ms, manifest_json, last_good_json)
                VALUES($id, $root, $mode, $tpl, $exp, $upd, $manifest, $backup)
                ON CONFLICT(session_id) DO UPDATE SET
                    root_key = excluded.root_key,
                    mode = excluded.mode,
                    template_id = excluded.template_id,
                    expires_at_ms = excluded.expires_at_ms,
                    updated_at_ms = excluded.updated_at_ms,
                    manifest_json = excluded.manifest_json,
                    last_good_json = COALESCE(excluded.last_good_json, workspace_sessions.last_good_json);
                """,
                ("$id", sessionId),
                ("$root", rootKey),
                ("$mode", mode),
                ("$tpl", templateId),
                ("$exp", expiresMs),
                ("$upd", updatedMs),
                ("$manifest", effectiveManifest),
                ("$backup", lastGoodText));
            return Task.CompletedTask;
        }, token).ConfigureAwait(false);

        WMLegacyMigrationHelper.TryDeleteFile(manifestPath);
        foreach (var candidate in legacyBackups)
            WMLegacyMigrationHelper.TryDeleteFile(candidate);
    }

    internal async Task CorruptManifestForTestingAsync(string sessionId, string rawPayload, bool clearBackup = false, CancellationToken token = default)
    {
        ValidateSessionId(sessionId);
        await database.WriteAsync((conn, tx, _) =>
        {
            WMSqliteDatabase.ExecuteNonQuery(
                conn,
                tx,
                clearBackup
                    ? "UPDATE workspace_sessions SET manifest_json = $raw, last_good_json = NULL WHERE session_id = $id;"
                    : "UPDATE workspace_sessions SET manifest_json = $raw WHERE session_id = $id;",
                ("$raw", rawPayload),
                ("$id", sessionId));
            return Task.CompletedTask;
        }, token).ConfigureAwait(false);
    }

    internal Task<long> CountSessionsForTestingAsync(CancellationToken token = default) =>
        database.ReadAsync((conn, _) => Task.FromResult(WMSqliteDatabase.QueryInt64(
            conn,
            null,
            "SELECT COUNT(1) FROM workspace_sessions WHERE root_key = $root;",
            ("$root", rootKey))), token);

    internal async Task SetTimestampsForTestingAsync(string sessionId, DateTime updatedUtc, DateTime expiresUtc, CancellationToken token = default)
    {
        ValidateSessionId(sessionId);
        var updatedMs = new DateTimeOffset(updatedUtc.ToUniversalTime(), TimeSpan.Zero).ToUnixTimeMilliseconds();
        var expiresMs = new DateTimeOffset(expiresUtc.ToUniversalTime(), TimeSpan.Zero).ToUnixTimeMilliseconds();
        await database.WriteAsync((conn, tx, _) =>
        {
            WMSqliteDatabase.ExecuteNonQuery(
                conn,
                tx,
                "UPDATE workspace_sessions SET updated_at_ms = $upd, expires_at_ms = $exp WHERE session_id = $id;",
                ("$upd", updatedMs),
                ("$exp", expiresMs),
                ("$id", sessionId));
            return Task.CompletedTask;
        }, token).ConfigureAwait(false);
    }

    internal Task<string?> ReadRawManifestJsonForTestingAsync(string sessionId, CancellationToken token = default) =>
        database.ReadAsync((conn, _) => Task.FromResult(WMSqliteDatabase.QueryString(
            conn,
            null,
            "SELECT manifest_json FROM workspace_sessions WHERE session_id = $id;",
            ("$id", sessionId))), token);

    private static WMWorkspaceSession CoalesceDeserializedDefaults(WMWorkspaceSession session)
        => session with
        {
            TemplateIdsByMediaId = session.TemplateIdsByMediaId ?? new Dictionary<string, string?>(),
            ColorRecipesByMediaId = session.ColorRecipesByMediaId ?? new Dictionary<string, WMColorRecipe?>(),
            CropSettingsByMediaId = session.CropSettingsByMediaId ?? new Dictionary<string, WMCropSettings>(),
            Media = session.Media ?? [],
            MediaCatalog = session.MediaCatalog ?? [],
            ActiveMediaIds = session.ActiveMediaIds ?? [],
            Artifacts = session.Artifacts ?? [],
            CurrentArtifactIdsByMediaId = session.CurrentArtifactIdsByMediaId ?? new Dictionary<string, string>(),
            Operations = session.Operations ?? [],
            Transactions = session.Transactions ?? [],
            RequiredFeatures = session.RequiredFeatures ?? []
        };

    private IReadOnlyList<WMWorkspaceRecoveryIssue> FindTemplateResourceIssues(WMWorkspaceSession session)
    {
        var missing = new HashSet<string>(StringComparer.Ordinal);
        var unsupported = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var templates = watermarkOnly
            ? session.Media.Where(media => session.WatermarksByMediaId?.ContainsKey(media.Id) != true)
                .Select(media => WMWorkspaceController.GetEffectiveLegacyTemplateOperation(session, media))
                .OfType<WMImageOperation>()
            : session.Operations.Concat(session.Transactions.SelectMany(transaction => transaction.EffectiveOperations))
                .Where(operation => operation.Kind == WMImageOperationKind.Template);
        foreach (var operation in templates.DistinctBy(operation => operation.Id, StringComparer.Ordinal))
        {
            try
            {
                var selection = JsonSerializer.Deserialize(operation.ParametersJson, Json.WMWorkspaceTemplateSelection);
                if (HasMissingTemplateResources(session, selection)) missing.Add(operation.Id);
            }
            catch (NotSupportedException ex)
            {
                AddUnsupported(ex.Message, operation.Id);
            }
            catch
            {
                missing.Add(operation.Id);
            }
        }
        if (session.WatermarksByMediaId is { } watermarks)
        {
            foreach (var media in session.Media)
            {
                if (!watermarks.TryGetValue(media.Id, out var selection)) continue;
                try
                {
                    if (selection?.TemplateId is { Length: > 0 } && string.IsNullOrWhiteSpace(selection.CanvasJson)
                        || HasMissingTemplateResources(session, selection))
                        missing.Add(WatermarkResourceId(media.Id));
                }
                catch (NotSupportedException ex)
                {
                    AddUnsupported(ex.Message, WatermarkResourceId(media.Id));
                }
                catch
                {
                    missing.Add(WatermarkResourceId(media.Id));
                }
            }
        }
        var issues = unsupported.Select(issue => ResourceIssue(issue.Key, issue.Value)).ToList();
        if (missing.Count > 0) issues.Add(ResourceIssue("已应用模板的资源快照不完整。", missing.ToArray()));
        return issues;

        void AddUnsupported(string message, string id)
        {
            if (!unsupported.TryGetValue(message, out var ids)) unsupported[message] = ids = [];
            ids.Add(id);
        }

        static WMWorkspaceRecoveryIssue ResourceIssue(string message, IReadOnlyList<string> ids) => new(
            WMWorkspaceOpenStatus.MissingTemplateResource,
            message,
            ids,
            [WMWorkspaceRecoveryAction.RemoveTemplateOperation, WMWorkspaceRecoveryAction.DiscardSession]);
    }

    private static string WatermarkResourceId(string mediaId) => $"watermark:{mediaId}";

    private static bool HasMissingTemplateResources(WMWorkspaceSession session, WMWorkspaceTemplateSelection? selection)
    {
        if (string.IsNullOrWhiteSpace(selection?.CanvasJson)) return false;
        var canvas = Global.ReadConfig(selection.CanvasJson);
        var defaultPath = WMTemplateSnapshotService.ResolveDefaultPrimaryPath(session, selection.DefaultPrimaryResource);
        if (!string.IsNullOrWhiteSpace(defaultPath) && !File.Exists(defaultPath)) return true;
        foreach (var control in Global.EnumerateControls(canvas))
        {
            var path = control switch
            {
                WMLogo logo => logo.Path,
                WMContainer container => container.Path,
                _ => null
            };
            if (!string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && !File.Exists(path))
                return true;
        }
        return Watermark.Editor.WMTemplateFontReferences.Enumerate(canvas).Select(reference => reference.Read())
            .Any(path => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && !File.Exists(path));
    }

    private static WMWorkspaceSession RewriteHistory(
        WMWorkspaceSession source, Func<WMWorkspaceTransaction, WMWorkspaceTransaction> rewrite)
    {
        var transactions = new List<WMWorkspaceTransaction>(source.Transactions.Count);
        var cursor = 0;
        for (var index = 0; index < source.Transactions.Count; index++)
        {
            var transaction = rewrite(source.Transactions[index]);
            if (!HasTransactionEffect(transaction)) continue;
            transactions.Add(transaction);
            if (index < source.HistoryCursor) cursor++;
        }

        // Once a transaction disappears, its old projection must not become a legacy baseline operation.
        var removedOperations = source.Transactions.SelectMany(transaction => transaction.EffectiveOperations)
            .Select(operation => operation.Id).ToHashSet(StringComparer.Ordinal);
        removedOperations.ExceptWith(transactions.Take(cursor).SelectMany(transaction => transaction.EffectiveOperations)
            .Select(operation => operation.Id));

        return source with
        {
            HistoryCursor = cursor,
            Transactions = transactions.ToArray(),
            Operations = source.Operations.Where(operation => !removedOperations.Contains(operation.Id)).ToArray()
        };
    }

    private static WMWorkspaceTransaction RemoveMediaFromTransaction(
        WMWorkspaceTransaction transaction,
        IReadOnlySet<string> removedMediaIds, Func<WMImageOperation, bool> removeOperation) =>
        transaction with
        {
            Assignments = transaction.Assignments
                .Select(assignment => assignment with
                {
                    MediaIds = assignment.MediaIds.Where(id => !removedMediaIds.Contains(id)).ToArray(),
                    Operations = assignment.Operations.Where(operation => !removeOperation(operation)).ToArray()
                })
                .Where(assignment => assignment.MediaIds.Count > 0 && assignment.Operations.Count > 0)
                .ToArray(),
            Operations = transaction.Operations.Where(operation => !removeOperation(operation)).ToArray(),
            AddedMediaIds = transaction.AddedMediaIds.Where(id => !removedMediaIds.Contains(id)).ToArray(),
            RemovedMediaIds = transaction.RemovedMediaIds.Where(id => !removedMediaIds.Contains(id)).ToArray()
        };

    private static WMWorkspaceTransaction RemoveOperationsFromTransaction(
        WMWorkspaceTransaction transaction, Func<WMImageOperation, bool> removeOperation) =>
        transaction with
        {
            Assignments = transaction.Assignments
                .Select(assignment => assignment with
                {
                    Operations = assignment.Operations
                        .Where(operation => !removeOperation(operation))
                        .ToArray()
                })
                .Where(assignment => assignment.Operations.Count > 0)
                .ToArray(),
            Operations = transaction.Operations
                .Where(operation => !removeOperation(operation))
                .ToArray()
        };

    private static bool HasTransactionEffect(WMWorkspaceTransaction transaction) =>
        transaction.Assignments.Any(assignment => assignment.Operations.Count > 0)
        || transaction.Operations.Count > 0
        || transaction.AddedMediaIds.Count > 0
        || transaction.RemovedMediaIds.Count > 0;

    private static IReadOnlyList<WMWorkspaceTransaction> NormalizeTransactions(
        IReadOnlyList<WMWorkspaceTransaction> transactions,
        IReadOnlyList<string> fallbackMediaIds) =>
        transactions.Select(transaction => transaction.Assignments.Count > 0
            ? transaction with { Operations = [] }
            : transaction with
            {
                Assignments = transaction.Operations.Count == 0
                    ? []
                    : [new WMWorkspaceOperationAssignment(fallbackMediaIds, transaction.Operations)],
                Operations = []
            }).ToArray();

    private static WMWorkspaceSession NormalizeSessionGraph(WMWorkspaceSession session)
    {
        var catalog = session.MediaCatalog
            .Concat(session.Media)
            .GroupBy(item => item.Id, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();
        var catalogIds = catalog.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var activeIds = session.SchemaVersion >= WMWorkspaceSession.CurrentSchemaVersion
            ? session.ActiveMediaIds.Where(catalogIds.Contains).Distinct(StringComparer.Ordinal).ToArray()
            : session.Media.Select(item => item.Id).Where(catalogIds.Contains).Distinct(StringComparer.Ordinal).ToArray();
        var activeSet = activeIds.ToHashSet(StringComparer.Ordinal);
        // The catalog records the original media flags. Read compatibility flags
        // only when the saved selection property is absent.
        var selection = session.HasExplicitMediaSelection
            ? session.SelectedMediaIds
            : (session.Media.Count > 0 ? session.Media : catalog).Where(item => item.IsSelected).Select(item => item.Id);
        var selected = selection.Where(activeSet.Contains).Distinct(StringComparer.Ordinal).ToArray();
        var selectedSet = selected.ToHashSet(StringComparer.Ordinal);
        var activeMedia = catalog.Where(item => activeSet.Contains(item.Id))
            .Select(item => item with { IsSelected = selectedSet.Contains(item.Id) })
            .ToArray();
        var currentMediaId = activeSet.Contains(session.CurrentMediaId ?? string.Empty)
            ? session.CurrentMediaId
            : activeMedia.FirstOrDefault()?.Id;
        var normalized = session with
        {
            SchemaVersion = WMWorkspaceSession.CurrentSchemaVersion,
            MediaCatalog = catalog,
            ActiveMediaIds = activeIds,
            Media = activeMedia,
            SelectedMediaIds = selected,
            CurrentMediaId = currentMediaId,
            Transactions = NormalizeTransactions(session.Transactions, activeIds),
            HistoryCursor = Math.Clamp(session.HistoryCursor, 0, session.Transactions.Count),
            RequiredFeatures = session.RequiredFeatures.Distinct().ToArray()
        };
        return NormalizeArtifactGraph(normalized);
    }

    private static WMWorkspaceSession NormalizeArtifactGraph(WMWorkspaceSession session)
    {
        var artifacts = session.MediaCatalog.Select(item => item.Artifact)
            .Concat(session.Artifacts)
            .GroupBy(item => item.Id, StringComparer.Ordinal)
            .Select(group => group.Last())
            .ToArray();
        var artifactIds = artifacts.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var current = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var media in session.MediaCatalog)
        {
            current[media.Id] = session.CurrentArtifactIdsByMediaId.TryGetValue(media.Id, out var artifactId)
                                && artifactIds.Contains(artifactId)
                ? artifactId
                : media.Artifact.Id;
        }
        return session with
        {
            Artifacts = artifacts,
            CurrentArtifactIdsByMediaId = current
        };
    }

    private static WMColorRecipe? UpgradeRecipe(WMColorRecipe? recipe)
    {
        if (recipe is null) return null;
        var upgraded = WMColorRecipeSnapshot.Copy(recipe)!;
        upgraded.UpgradeToCurrentSchema();
        return upgraded;
    }

    private static IReadOnlyList<WMImageOperation> UpgradeColorOperations(
        IEnumerable<WMImageOperation> operations) => operations.Select(operation =>
    {
        if (operation.Kind != WMImageOperationKind.ColorGrade) return operation;
        try
        {
            var recipe = JsonSerializer.Deserialize(operation.ParametersJson, Json.WMColorRecipe);
            recipe = UpgradeRecipe(recipe);
            return recipe is null
                ? operation
                : operation with { ParametersJson = JsonSerializer.Serialize(recipe, Json.WMColorRecipe) };
        }
        catch (JsonException)
        {
            return operation;
        }
    }).ToArray();

    private static IReadOnlyList<WMWorkspaceTransaction> UpgradeColorTransactions(
        IReadOnlyList<WMWorkspaceTransaction> transactions) => transactions.Select(transaction => transaction with
    {
        Assignments = transaction.Assignments.Select(assignment => assignment with
        {
            Operations = UpgradeColorOperations(assignment.Operations)
        }).ToArray(),
        Operations = UpgradeColorOperations(transaction.Operations)
    }).ToArray();
}

public sealed class WMStaleSessionRevisionException(
    string sessionId,
    long attemptedRevision,
    long persistedRevision)
    : InvalidOperationException(
        $"会话 {sessionId} 的修订 {attemptedRevision} 已过期；当前持久化修订为 {persistedRevision}。")
{
    public string SessionId { get; } = sessionId;
    public long AttemptedRevision { get; } = attemptedRevision;
    public long PersistedRevision { get; } = persistedRevision;
}
