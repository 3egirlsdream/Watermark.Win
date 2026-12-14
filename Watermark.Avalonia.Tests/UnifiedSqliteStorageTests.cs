using System.Text.Json;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.MobileUI.Export;
using Watermark.MobileUI.Gallery;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Watermark.Shared.Storage;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class UnifiedSqliteStorageTests : IDisposable
{
    private readonly string root = Path.Combine(
        Path.GetTempPath(), "watermark-unified-sqlite-tests", Guid.NewGuid().ToString("N"));

    public UnifiedSqliteStorageTests()
    {
        Directory.CreateDirectory(root);
    }

    [Fact]
    public async Task SingleDatabase_ConfiguresIncrementalAutoVacuumWalAndReclaimsCachePages()
    {
        var db = WMDatabaseRegistry.ForRoot(root);
        db.EnsureInitialized();

        Assert.True(File.Exists(Path.Combine(root, WMDatabaseRegistry.DatabaseFileName)));
        Assert.Equal(2, db.Read(conn => WMSqliteDatabase.QueryInt64(conn, null, "PRAGMA auto_vacuum;")));
        Assert.Equal("wal", db.Read(conn => WMSqliteDatabase.QueryString(conn, null, "PRAGMA journal_mode;"))?.ToLowerInvariant());
        Assert.Equal(1, db.Read(conn => WMSqliteDatabase.QueryInt64(conn, null, "PRAGMA foreign_keys;")));

        // Seed cache rows and verify ClearTemporaryCacheAsync deletes them without touching user settings.
        WMSettingsStore.SetString(db, "global_config", "DARK_MODE", "True");
        var metadata = new GalleryMetadataIndex(Path.Combine(root, "Cache", "gallery-thumbnails-v1", "metadata-v1.json"));
        var albumCache = new MobileSystemAlbumCache(root);
        await albumCache.WriteAsync([new MobileSystemAlbum("a1", "相机", 12, [])], 123456);
        Assert.Single((await albumCache.ReadAsync()).Albums);

        await db.ClearTemporaryCacheAsync();

        Assert.Empty((await albumCache.ReadAsync()).Albums);
        Assert.Equal("True", WMSettingsStore.GetString(db, "global_config", "DARK_MODE"));
        Assert.NotNull(metadata);
    }

    [Fact]
    public async Task LegacyFiles_MigrateIdempotentlyIntoSingleLitographDbAndDeleteOldFiles()
    {
        var priorBase = Global.AppPath.BasePath;
        var priorPresets = Global.AppPath.PresetsFolder;
        try
        {
            Global.AppPath.BasePath = root + Path.DirectorySeparatorChar;
            Global.AppPath.PresetsFolder = Path.Combine(root, "Presets", "color") + Path.DirectorySeparatorChar;

            // 1. Legacy GlobalConfig + .sys/sys + .sys/date
            var sysDir = Directory.CreateDirectory(Path.Combine(root, "sys")).FullName;
            var dotSysDir = Directory.CreateDirectory(Path.Combine(root, ".sys")).FullName;
            var legacyConfigPath = Path.Combine(sysDir, "config.json");
            var legacyAccountPath = Path.Combine(dotSysDir, "sys");
            var legacyDatePath = Path.Combine(dotSysDir, "date");
            await File.WriteAllTextAsync(legacyConfigPath, """{"MAX_THREAD":"4","SECOND_EXIF":"False","DARK_MODE":"True","AGREE_PRIVATE":"True"}""");
            await File.WriteAllTextAsync(legacyAccountPath, """{"username":"alice@example.com","password":"md5password"}""");
            await File.WriteAllTextAsync(legacyDatePath, "\"2026-12-01T00:00:00Z\"");

            // 2. Legacy color preset JSON (camelCase, matching legacy PresetManager output)
            var presetsDir = Directory.CreateDirectory(Global.AppPath.PresetsFolder).FullName;
            var legacyPresetPath = Path.Combine(presetsDir, "legacy-p1.json");
            await File.WriteAllTextAsync(legacyPresetPath, """{"schemaVersion":6,"id":"legacy-p1","name":"旧版胶片","filmLookId":"fuji-cc"}""");

            // 3. Legacy desktop galleries.json + browser.json + metadata-v1.json
            var galleriesDir = Directory.CreateDirectory(Path.Combine(root, "Galleries")).FullName;
            var photoA = Path.Combine(root, "a.jpg");
            var legacyGalleriesPath = Path.Combine(galleriesDir, "galleries.json");
            await File.WriteAllTextAsync(legacyGalleriesPath, JsonSerializer.Serialize(
                new[] { new PhotoGallery("desk-1", "桌面迁移图库", [], [photoA], []) },
                GalleryJsonContext.Default.PhotoGalleryArray));

            var legacyBrowserPath = Path.Combine(galleriesDir, "browser.json");
            var legacyBrowser = PhotoBrowserState.Empty().WithNote(photoA,
                new PhotoNotes(Favorite: true, Rating: 4, Pick: PhotoPick.Accepted, Title: "海边") { Tags = ["海边", "旅行"] });
            await File.WriteAllTextAsync(legacyBrowserPath, JsonSerializer.Serialize(legacyBrowser, PhotoBrowserJson.Default.PhotoBrowserState));

            var cacheDir = Directory.CreateDirectory(Path.Combine(root, "Cache", "gallery-thumbnails-v1")).FullName;
            var legacyMetaPath = Path.Combine(cacheDir, "metadata-v1.json");
            var sampleMeta = new Dictionary<string, GalleryPhotoMetadata>
            {
                ["thumb-k1"] = new(new WMPhotoMetadata { Model = "X-T5", Width = 6000, Height = 4000 }, new Dictionary<string, string>(), null, "Tokyo", new PhotoNotes(Rating: 5))
            };
            await File.WriteAllTextAsync(legacyMetaPath, JsonSerializer.Serialize(sampleMeta, PhotoBrowserJson.Default.GalleryMetadataEntries));

            // 4. Legacy mobile JSON files
            var legacyMobileGalleriesPath = Path.Combine(root, "mobile-galleries.json");
            await File.WriteAllTextAsync(legacyMobileGalleriesPath, JsonSerializer.Serialize(
                new[] { new MobileGalleryRecord("mob-1", "移动图库", [], [photoA], []) },
                MobileJsonContext.Default.MobileGalleryRecordArray));

            var legacyMobileBrowserPath = Path.Combine(root, "mobile-browser-state.json");
            await File.WriteAllTextAsync(legacyMobileBrowserPath, JsonSerializer.Serialize(
                new MobilePhotoBrowserStateRecord("mob-1", 4, "Name", true, "Day",
                    new() { ["file:" + photoA] = new(true, 5, ["夜景"], "{\"exposure\":0.2}") },
                    new() { ["vol1"] = ["DCIM/1.jpg"] }),
                MobileJsonContext.Default.MobilePhotoBrowserStateRecord));

            var legacyExportPath = Path.Combine(root, "mobile-export-preferences.json");
            await File.WriteAllTextAsync(legacyExportPath, JsonSerializer.Serialize(
                new MobileExportPreferencesRecord("Png16", 95, "max:3840", 4096, "SystemPicker"),
                MobileJsonContext.Default.MobileExportPreferencesRecord));

            var legacyHiddenAlbumsPath = Path.Combine(root, "mobile-system-albums.json");
            await File.WriteAllTextAsync(legacyHiddenAlbumsPath, JsonSerializer.Serialize(
                new MobileSystemAlbumSettingsRecord(["hidden-1", "hidden-2"]),
                MobileJsonContext.Default.MobileSystemAlbumSettingsRecord));

            var legacyAlbumCachePath = Path.Combine(root, "mobile-system-albums-cache.json");
            await File.WriteAllTextAsync(legacyAlbumCachePath, JsonSerializer.Serialize(
                new MobileSystemAlbumCacheRecord(99999, [new MobileSystemAlbumCacheAlbum("alb-1", "相册一", 8, [])]),
                MobileJsonContext.Default.MobileSystemAlbumCacheRecord));

            // 5. Legacy pending membership + diagnostics jsonl
            var legacyPendingPath = Path.Combine(sysDir, "pending-membership.json");
            await File.WriteAllTextAsync(legacyPendingPath, """{"orders":[{"userId":"u1","outTradeNo":"T1001","planId":"year","createdAtUtc":"2026-12-10T00:00:00Z"}]}""");

            var diagDir = Directory.CreateDirectory(Path.Combine(root, "Cache", "diagnostics")).FullName;
            var legacyTracePath = Path.Combine(diagDir, "workspace-trace.jsonl");
            var legacyLogPath = Path.Combine(diagDir, "application-log.jsonl");
            await File.WriteAllTextAsync(legacyTracePath, """{"timestampUtc":"2026-12-10T00:00:00Z","sessionKey":"0123456789ABCDEF","eventName":"preview","elapsedMs":12,"cacheHit":true,"canceled":false}""" + "\n");
            await File.WriteAllTextAsync(legacyLogPath, """{"timestampUtc":"2026-12-10T00:00:00Z","level":1,"category":"Startup","eventName":"boot","message":"ok"}""" + "\n");

            // Execute reads to trigger automatic idempotent migrations
            await GlobalConfig.InitConfig();
            Assert.True(GlobalConfig.DARK_MODE);
            Assert.True(GlobalConfig.AGREE_PRIVATE);
            Assert.False(GlobalConfig.SECOND_EXIF);
            Assert.Equal(("alice@example.com", "md5password"), Global.ReadLocal().ToValueTuple());
            Assert.Equal(2026, Global.ReadDate().Year);

            var recipes = PresetManager.LoadAllRecipes();
            Assert.Contains(recipes, r => r.Id == "legacy-p1" && r.Name == "旧版胶片");

            var deskGalleries = await new PhotoGalleryCatalog(galleriesDir).ReadAsync();
            Assert.Single(deskGalleries, g => g.Id == "desk-1" && g.Name == "桌面迁移图库");

            var deskBrowser = await new DesktopPhotoBrowserStore(galleriesDir).ReadAsync();
            Assert.True(deskBrowser.Notes[photoA].Favorite);
            Assert.Equal(4, deskBrowser.Notes[photoA].Rating);
            Assert.Equal(PhotoPick.Accepted, deskBrowser.Notes[photoA].Pick);
            Assert.Contains("海边", deskBrowser.TagLibrary);

            var metaIndex = new GalleryMetadataIndex(legacyMetaPath);
            await metaIndex.RestoreAsync();
            Assert.Equal(1, metaIndex.Count);

            var mobGalleries = await new MobileGalleryCatalog(root).ReadAsync();
            Assert.Single(mobGalleries, g => g.Id == "mob-1");

            var mobBrowser = await new MobilePhotoBrowserStateStore(root).ReadAsync();
            Assert.Equal("mob-1", mobBrowser.ActiveGalleryId);
            Assert.True(mobBrowser.Notes["file:" + photoA].Favorite);
            Assert.Contains("夜景", await new MobilePhotoBrowserStateStore(root).GetAllTags());

            var exportPrefs = await new MobileExportPreferencesStore(root).ReadAsync();
            Assert.Equal("Png16", exportPrefs.Format);

            var hiddenAlbums = await new MobileSystemAlbumStore(root).ReadHiddenAsync();
            Assert.Equal(["hidden-1", "hidden-2"], hiddenAlbums);

            var albumCache = await new MobileSystemAlbumCache(root).ReadAsync();
            Assert.Equal(99999, albumCache.ScannedAtUnixMs);
            Assert.Single(albumCache.Albums, a => a.Id == "alb-1");

            var pendingOrder = await new WMPendingMembershipStore().GetAsync("u1");
            Assert.NotNull(pendingOrder);
            Assert.Equal("T1001", pendingOrder!.OutTradeNo);

            var traceStore = new WMWorkspaceTraceStore(diagDir);
            Assert.Single(await traceStore.ReadLatestAsync());
            Assert.Single(await traceStore.ReadLatestLogsAsync());

            // Verify every legacy file was deleted after commit
            string[] legacyFiles =
            [
                legacyConfigPath, legacyAccountPath, legacyDatePath, legacyPresetPath,
                legacyGalleriesPath, legacyBrowserPath, legacyMetaPath,
                legacyMobileGalleriesPath, legacyMobileBrowserPath, legacyExportPath,
                legacyHiddenAlbumsPath, legacyAlbumCachePath, legacyPendingPath,
                legacyTracePath, legacyLogPath
            ];
            foreach (var file in legacyFiles)
                Assert.False(File.Exists(file), $"Expected legacy file to be deleted after migration: {file}");

            // Verify only ONE unified litograph.db exists under root
            var dbFiles = Directory.EnumerateFiles(root, "*.db", SearchOption.AllDirectories).ToArray();
            Assert.Single(dbFiles);
            Assert.Equal(Path.Combine(root, WMDatabaseRegistry.DatabaseFileName), dbFiles[0]);
        }
        finally
        {
            WMDatabaseRegistry.Release(root);
            Global.AppPath.BasePath = priorBase;
            Global.AppPath.PresetsFolder = priorPresets;
        }
    }

    [Theory]
    [InlineData("SELECT id, name FROM galleries WHERE scope = 'desktop' ORDER BY sort_order ASC;", "idx_galleries_scope_order")]
    [InlineData("SELECT file_path FROM gallery_files WHERE gallery_id = 'g1' ORDER BY added_order ASC;", "idx_gallery_files_order")]
    [InlineData("SELECT COUNT(1) FROM gallery_files WHERE file_path = '/a.jpg';", "idx_gallery_files_path")]
    [InlineData("SELECT COUNT(1) FROM gallery_folders WHERE folder_path = '/dir';", "idx_gallery_folders_path")]
    [InlineData("SELECT relative_path FROM gallery_external_inventory WHERE gallery_id = 'g1' ORDER BY modified_unix_ms DESC;", "idx_ext_inv_modified")]
    [InlineData("SELECT photo_key FROM photo_notes WHERE scope = 'desktop' AND favorite = 1 ORDER BY updated_at_ms DESC;", "idx_photo_notes_fav")]
    [InlineData("SELECT photo_key FROM photo_notes WHERE scope = 'desktop' AND rating >= 4;", "idx_photo_notes_rating")]
    [InlineData("SELECT photo_key FROM photo_tags WHERE scope = 'desktop' AND tag_normalized = 'travel';", "idx_photo_tags_lookup")]
    [InlineData("SELECT DISTINCT tag_display FROM photo_tags WHERE scope = 'desktop' ORDER BY tag_display COLLATE NOCASE;", "idx_photo_tags_distinct")]
    [InlineData("SELECT id FROM color_presets ORDER BY created_at_ms DESC;", "idx_color_presets_created")]
    [InlineData("SELECT cache_key FROM photo_metadata_cache ORDER BY last_used_order DESC LIMIT 100;", "idx_photo_meta_lru")]
    [InlineData("SELECT resource_path FROM poster_recent_assets ORDER BY last_used_ms DESC LIMIT 24;", "idx_poster_recent_used")]
    [InlineData("SELECT session_id FROM workspace_sessions WHERE root_key = '/r' AND expires_at_ms <= 1000;", "idx_ws_sessions_root_exp")]
    [InlineData("SELECT fingerprint FROM artifact_cache_entries WHERE session_root = '/s' AND is_evictable = 1 ORDER BY last_access_ms ASC;", "idx_artifact_lru")]
    [InlineData("SELECT payload_json FROM diagnostic_traces WHERE root_key = '/d' ORDER BY id DESC LIMIT 50;", "idx_diag_traces_root_id")]
    [InlineData("SELECT payload_json FROM diagnostic_logs WHERE root_key = '/d' AND level = 2 ORDER BY id DESC LIMIT 50;", "idx_diag_logs_root_level")]
    public void ListQueries_UseExpectedIndexesWithoutTableScans(string sql, string expectedIndex)
    {
        var db = WMDatabaseRegistry.ForRoot(root);
        db.EnsureInitialized();

        var plan = db.Read(conn => string.Join(" | ", WMSqliteDatabase.QueryList(
            conn,
            null,
            "EXPLAIN QUERY PLAN " + sql,
            static r => r.GetString(3))));

        Assert.Contains(expectedIndex, plan, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task IOSContainerRelocator_UpdatesMobilePathsAndNoteKeysInSqlite()
    {
        var containersRoot = Path.Combine(root, "Application");
        var oldContainer = Guid.NewGuid().ToString("D");
        var newContainer = Guid.NewGuid().ToString("D");
        var newDocuments = Directory.CreateDirectory(Path.Combine(containersRoot, newContainer, "Documents")).FullName;
        var newAppRoot = Directory.CreateDirectory(Path.Combine(newDocuments, "DFM")).FullName;
        var relativePhoto = Path.Combine("Imports", "abc", "photo.jpg");
        var newPhotoPath = Path.Combine(newAppRoot, relativePhoto);
        Directory.CreateDirectory(Path.GetDirectoryName(newPhotoPath)!);
        await File.WriteAllBytesAsync(newPhotoPath, [1, 2, 3]);

        var oldPhotoPath = Path.Combine(containersRoot, oldContainer, "Documents", "DFM", relativePhoto).Replace('\\', '/');
        var oldExcludedKey = "file:" + Path.Combine(containersRoot, oldContainer, "Documents", "DFM", "Imports", "removed.jpg").Replace('\\', '/');
        var newExcludedKey = "file:" + Path.Combine(newAppRoot, "Imports", "removed.jpg").Replace('\\', '/');
        var normalizedNewPhotoPath = newPhotoPath.Replace('\\', '/');

        // Seed legacy mobile JSON files pointing at the old iOS sandbox container UUID.
        await File.WriteAllTextAsync(Path.Combine(newAppRoot, "mobile-galleries.json"), JsonSerializer.Serialize(
            new[] { new MobileGalleryRecord("default", "我的图库", [], [oldPhotoPath], [oldExcludedKey]) },
            MobileJsonContext.Default.MobileGalleryRecordArray));
        await File.WriteAllTextAsync(Path.Combine(newAppRoot, "mobile-browser-state.json"), JsonSerializer.Serialize(
            new MobilePhotoBrowserStateRecord("default", 3, "Added", false, "None",
                new() { ["file:" + oldPhotoPath] = new(true, 5, ["iOS"], null) }, []),
            MobileJsonContext.Default.MobilePhotoBrowserStateRecord));

        await MobileContainerPathRelocator.RestoreAfterContainerMoveAsync(newAppRoot, newDocuments);

        var galleries = await new MobileGalleryCatalog(newAppRoot).ReadAsync();
        Assert.Equal([normalizedNewPhotoPath], galleries[0].ImportedFiles.Select(p => p.Replace('\\', '/')).ToArray());
        Assert.Equal([newExcludedKey], galleries[0].ExcludedEntryIds.Select(p => p.Replace('\\', '/')).ToArray());

        var browser = await new MobilePhotoBrowserStateStore(newAppRoot).ReadAsync();
        var expectedNoteKey = "file:" + normalizedNewPhotoPath;
        Assert.True(browser.Notes.TryGetValue(expectedNoteKey, out var note));
        Assert.True(note!.Favorite);
        Assert.Equal(5, note.Rating);
        Assert.Contains("iOS", note.Tags);
    }

    [Fact]
    public async Task LegacyV1DatabaseWithoutSortOrderColumn_UpgradesSeamlesslyOnFirstOpen()
    {
        var dbPath = Path.Combine(root, WMDatabaseRegistry.DatabaseFileName);
        WMSqliteDatabase.EnsureProviderInitialized();

        // Simulate an earlier litograph.db created before sort_order was added to photo_tags and external_checked_items.
        using (var raw = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE photo_notes (
                    scope TEXT NOT NULL,
                    photo_key TEXT NOT NULL,
                    favorite INTEGER NOT NULL DEFAULT 0,
                    rating INTEGER NOT NULL DEFAULT 0,
                    color_label TEXT,
                    title TEXT NOT NULL DEFAULT '',
                    description TEXT NOT NULL DEFAULT '',
                    color_recipe_json TEXT,
                    updated_at_ms INTEGER NOT NULL,
                    PRIMARY KEY (scope, photo_key)
                ) WITHOUT ROWID;
                CREATE TABLE photo_tags (
                    scope TEXT NOT NULL,
                    photo_key TEXT NOT NULL,
                    tag_normalized TEXT NOT NULL,
                    tag_display TEXT NOT NULL,
                    PRIMARY KEY (scope, photo_key, tag_normalized)
                ) WITHOUT ROWID;
                CREATE TABLE external_checked_items (
                    scope TEXT NOT NULL,
                    container_id TEXT NOT NULL,
                    relative_path TEXT NOT NULL,
                    PRIMARY KEY (scope, container_id, relative_path)
                ) WITHOUT ROWID;
                CREATE INDEX idx_ext_checked_container ON external_checked_items(scope, container_id);
                INSERT INTO photo_notes VALUES('desktop', '/old.jpg', 1, 5, NULL, 'Old', '', NULL, 100);
                INSERT INTO photo_tags VALUES('desktop', '/old.jpg', 'classic', 'Classic');
                INSERT INTO external_checked_items VALUES('desktop', 'vol1', 'DCIM/1.jpg');
                PRAGMA user_version = 0;
                """;
            cmd.ExecuteNonQuery();
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var browserStore = new DesktopPhotoBrowserStore(root);
        var state = await browserStore.ReadAsync();

        Assert.True(state.Notes.TryGetValue("/old.jpg", out var restored));
        Assert.True(restored!.Favorite);
        Assert.Equal(["Classic"], restored.Tags);
        Assert.Equal(["DCIM/1.jpg"], state.ExternalChecks["vol1"]);

        var db = WMDatabaseRegistry.ForRoot(root);
        Assert.Equal(WMSqliteSchema.CurrentVersion, db.Read(conn => WMSqliteDatabase.QueryInt64(conn, null, "PRAGMA user_version;")));
    }

    [Fact]
    public async Task LegacyV2DatabaseWithPickInColorLabelColumn_MigratesToPickStateAndSupportsColorLabels()
    {
        var dbPath = Path.Combine(root, WMDatabaseRegistry.DatabaseFileName);
        WMSqliteDatabase.EnsureProviderInitialized();

        using (var raw = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE photo_notes (
                    scope TEXT NOT NULL,
                    photo_key TEXT NOT NULL,
                    favorite INTEGER NOT NULL DEFAULT 0,
                    rating INTEGER NOT NULL DEFAULT 0,
                    color_label TEXT,
                    title TEXT NOT NULL DEFAULT '',
                    description TEXT NOT NULL DEFAULT '',
                    color_recipe_json TEXT,
                    updated_at_ms INTEGER NOT NULL,
                    PRIMARY KEY (scope, photo_key)
                ) WITHOUT ROWID;
                INSERT INTO photo_notes VALUES('desktop', '/pick.jpg', 0, 4, 'Accepted', '', '', NULL, 100);
                INSERT INTO photo_notes VALUES('desktop', '/rej.jpg', 0, 1, 'Rejected', '', '', NULL, 100);
                PRAGMA user_version = 2;
                """;
            cmd.ExecuteNonQuery();
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var browserStore = new DesktopPhotoBrowserStore(root);
        var state = await browserStore.ReadAsync();
        Assert.Equal(PhotoPick.Accepted, state.Notes["/pick.jpg"].Pick);
        Assert.Equal(WMPhotoColorLabel.None, state.Notes["/pick.jpg"].ColorLabel);
        Assert.Equal(PhotoPick.Rejected, state.Notes["/rej.jpg"].Pick);
        Assert.Equal(WMPhotoColorLabel.None, state.Notes["/rej.jpg"].ColorLabel);

        await browserStore.UpdateAsync(s => s.WithNote("/pick.jpg", s.Notes["/pick.jpg"] with { ColorLabel = WMPhotoColorLabel.Green }));
        var reloaded = await browserStore.ReadAsync();
        Assert.Equal(PhotoPick.Accepted, reloaded.Notes["/pick.jpg"].Pick);
        Assert.Equal(WMPhotoColorLabel.Green, reloaded.Notes["/pick.jpg"].ColorLabel);
    }

    public void Dispose()
    {
        WMDatabaseRegistry.Release(root);
        try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
        catch { }
    }
}
