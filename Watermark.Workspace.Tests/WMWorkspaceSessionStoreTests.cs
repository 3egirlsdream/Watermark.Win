using SkiaSharp;
using System.Text.Json.Nodes;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed class WMWorkspaceSessionStoreTests : IDisposable
{
    private readonly string root = Path.Combine(
        Path.GetTempPath(), "watermark-workspace-store-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task CreateEmpty_OpensDesktopWorkspaceWithoutChangingRegularCreateValidation()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());

        var id = await store.CreateEmptyAsync(WMWorkspaceMode.Template, "/mac");
        var session = Opened(await store.OpenAsync(id));

        Assert.Equal(WMWorkspaceMode.Template, session.Mode);
        Assert.Equal("/mac", session.ReturnPath);
        Assert.Empty(session.Media);
        Assert.Empty(session.Artifacts);
        await Assert.ThrowsAsync<ArgumentException>(() => store.CreateAsync(
            new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [])));
    }

    [Fact]
    public async Task Save_WithConcurrentManifestReaders_PublishesEveryRevisionWithoutSharingViolations()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var id = await store.CreateEmptyAsync(WMWorkspaceMode.MultiFrame, "/windows");
        var initial = Opened(await store.OpenAsync(id));
        var current = initial with { Revision = initial.Revision + 1, ReturnPath = new string('x', 2_000_000) };
        await store.SaveAsync(current);
        var readerStore = CreateStore(new WMWorkspacePerformanceCounters());
        var reads = Enumerable.Range(0, 6).Select(async _ =>
        {
            for (var i = 0; i < 30; i++)
            {
                var snapshot = Opened(await readerStore.OpenAsync(id));
                Assert.Equal(2_000_000, snapshot.ReturnPath!.Length);
            }
        }).ToArray();
        try
        {
            for (var i = 0; i < 15; i++)
            {
                current = current with { Revision = current.Revision + 1 };
                await store.SaveAsync(current);
            }
        }
        finally { await Task.WhenAll(reads); }
        Assert.Equal(current.Revision, Opened(await store.OpenAsync(id)).Revision);
    }

    [Fact]
    public async Task Create_StagesAndDecodesSourceExactlyOnce()
    {
        var metrics = new WMWorkspacePerformanceCounters();
        var store = CreateStore(metrics);
        var source = CreateImage("source.png", 1800, 1200);

        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(
            WMWorkspaceMode.Template, [source]));
        var session = Opened(await store.OpenAsync(id));

        Assert.Single(session.Media);
        Assert.Single(session.Artifacts);
        Assert.Equal(
            session.Media[0].Artifact.Id,
            session.CurrentArtifactIdsByMediaId[session.Media[0].Id]);
        Assert.NotEqual(source, session.Media[0].Artifact.FilePath);
        Assert.True(File.Exists(session.Media[0].Artifact.PreviewPath));
        var snapshot = metrics.Snapshot();
        Assert.Equal(1, snapshot.Calls[WMWorkspaceMetricStage.Decode]);
        Assert.Equal(1, snapshot.Calls[WMWorkspaceMetricStage.Scale]);
        Assert.Equal(1, snapshot.Calls[WMWorkspaceMetricStage.Encode]);
        Assert.Empty(Directory.EnumerateFiles(
            Path.Combine(root, id), "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task StreamPickerImport_OpensOnceAndStagesDirectlyIntoSession()
    {
        var metrics = new WMWorkspacePerformanceCounters();
        var store = CreateStore(metrics);
        var source = CreateImage("stream-source.png", 640, 480);
        var bytes = await File.ReadAllBytesAsync(source);
        var openCalls = 0;
        var picked = new WMPhotoImportSource(
            "picked.png",
            _ =>
            {
                Interlocked.Increment(ref openCalls);
                return Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
            });

        var id = await store.CreateAsync(WMWorkspaceMode.Template, [picked]);
        var session = Opened(await store.OpenAsync(id));

        Assert.Equal(1, openCalls);
        Assert.Single(Directory.EnumerateFiles(Path.Combine(root, id, "sources")));
        Assert.Equal(1, metrics.Snapshot().Calls[WMWorkspaceMetricStage.Decode]);
    }

    [Fact]
    public async Task StreamPickerImport_PersistsInitialTemplateAndTemplateLibraryReturnPath()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("template-first.png", 640, 480);
        var bytes = await File.ReadAllBytesAsync(source);
        var picked = new WMPhotoImportSource(
            "template-first.png",
            _ => Task.FromResult<Stream>(new MemoryStream(bytes, writable: false)));

        var id = await store.CreateAsync(
            WMWorkspaceMode.Template,
            [picked],
            "template-1",
            CancellationToken.None,
            "/templates?tab=local");
        var session = Opened(await store.OpenAsync(id));

        Assert.Equal("template-1", session.TemplateId);
        Assert.Equal("/templates?tab=local", session.ReturnPath);
        Assert.Single(session.Media);
        Assert.Empty(session.Transactions);
        Assert.Equal(
            session.Media[0].Artifact.Id,
            session.CurrentArtifactIdsByMediaId[session.Media[0].Id]);
    }

    [Fact]
    public async Task TemplateDesign_ReturnPathIsSanitizedAndPersistsForRecovery()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());

        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(
            WMWorkspaceMode.TemplateDesign,
            [],
            "template-1",
            "/templates?tab=favorites"));
        var restored = Opened(await store.OpenAsync(id));

        Assert.Equal("/templates?tab=favorites", restored.ReturnPath);

        var unsafeId = await store.CreateAsync(new WMWorkspaceCreateRequest(
            WMWorkspaceMode.TemplateDesign,
            [],
            "template-2",
            "https://example.com/templates"));
        var sanitized = Opened(await store.OpenAsync(unsafeId));

        Assert.Equal("/create", sanitized.ReturnPath);
    }

    [Fact]
    public async Task CorruptedManifest_ReturnsRecoveryFailureInsteadOfThrowing()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("corrupt.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(
            WMWorkspaceMode.ColorGrade, [source]));
        await File.WriteAllTextAsync(Path.Combine(root, id, "manifest.json"), "{broken");

        var result = await store.OpenAsync(id);

        Assert.Equal(WMWorkspaceOpenStatus.CorruptManifest, result.Status);
        Assert.Null(result.Session);
    }

    [Fact]
    public async Task CleanupExpired_RemovesOnlyOldSessionDirectory()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("expiry.png", 320, 240);
        var oldId = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var activeId = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        File.SetLastWriteTimeUtc(Path.Combine(root, oldId, "manifest.json"), DateTime.UtcNow.AddHours(-25));

        await store.CleanupExpiredAsync();

        Assert.False(Directory.Exists(Path.Combine(root, oldId)));
        Assert.True(Directory.Exists(Path.Combine(root, activeId)));
    }

    [Fact]
    public async Task CleanupExpired_DoesNotRemoveActivelyLeasedSession()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("leased-expiry.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var manifest = Path.Combine(root, id, "manifest.json");
        File.SetLastWriteTimeUtc(manifest, DateTime.UtcNow.AddHours(-25));

        using (store.AcquireLease(id))
        {
            await store.CleanupExpiredAsync();
            Assert.True(Directory.Exists(Path.Combine(root, id)));
        }

        await store.CleanupExpiredAsync();
        Assert.False(Directory.Exists(Path.Combine(root, id)));
    }

    [Fact]
    public async Task OlderRevision_CannotOverwriteNewerManifest()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("revision.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var opened = Opened(await store.OpenAsync(id));
        var newer = opened with { Revision = 2, Mode = WMWorkspaceMode.ColorGrade };
        await store.SaveAsync(newer);

        var stale = opened with { Revision = 1, Mode = WMWorkspaceMode.MultiFrame };
        await Assert.ThrowsAsync<WMStaleSessionRevisionException>(() => store.SaveAsync(stale));

        var restored = Opened(await store.OpenAsync(id));
        Assert.Equal(2, restored.Revision);
        Assert.Equal(WMWorkspaceMode.ColorGrade, restored.Mode);
    }

    [Fact]
    public async Task StableDerivedArtifact_AndCurrentMapping_SurviveProcessRestore()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("artifact-graph.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.MultiFrame, [source]));
        var opened = Opened(await store.OpenAsync(id));
        var derivedPath = Path.Combine(root, id, "artifacts", "derived.png");
        Directory.CreateDirectory(Path.GetDirectoryName(derivedPath)!);
        File.Copy(opened.Media[0].Artifact.PreviewPath!, derivedPath);
        var derived = opened.Media[0].Artifact with
        {
            Id = "derived-artifact",
            FilePath = derivedPath,
            PreviewPath = null,
            ParentArtifactIds = [opened.Media[0].Artifact.Id],
            SourceOperation = WMImageOperationKind.MultiFrameStack
        };
        var updated = opened with
        {
            Revision = opened.Revision + 1,
            Artifacts = opened.Artifacts.Append(derived).ToArray(),
            CurrentArtifactIdsByMediaId = new Dictionary<string, string>
            {
                [opened.Media[0].Id] = derived.Id
            }
        };

        await store.SaveAsync(updated);
        var restored = Opened(await CreateStore(new WMWorkspacePerformanceCounters()).OpenAsync(id));

        Assert.Contains(restored.Artifacts, item => item.Id == derived.Id);
        Assert.Equal(derived.Id, restored.CurrentArtifactIdsByMediaId[opened.Media[0].Id]);
    }

    [Fact]
    public async Task SeparateStoreInstance_CannotOverwriteSameOrNewerRevision()
    {
        var firstStore = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("cross-instance-revision.png", 320, 240);
        var id = await firstStore.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var opened = Opened(await firstStore.OpenAsync(id));
        await firstStore.SaveAsync(opened with { Revision = 2, Mode = WMWorkspaceMode.ColorGrade });

        var secondStore = CreateStore(new WMWorkspacePerformanceCounters());
        await Assert.ThrowsAsync<WMStaleSessionRevisionException>(() => secondStore.SaveAsync(
            opened with { Revision = 2, Mode = WMWorkspaceMode.MultiFrame }));
        await Assert.ThrowsAsync<WMStaleSessionRevisionException>(() => secondStore.SaveAsync(
            opened with { Revision = 1, Mode = WMWorkspaceMode.MultiFrame }));

        var restored = Opened(await secondStore.OpenAsync(id));
        Assert.Equal(2, restored.Revision);
        Assert.Equal(WMWorkspaceMode.ColorGrade, restored.Mode);
    }

    [Fact]
    public async Task V1Manifest_MigratesOnceAndKeepsBackup()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("migration.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var manifestPath = Path.Combine(root, id, "manifest.json");
        var json = JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))!.AsObject();
        json["schemaVersion"] = 1;
        json.Remove("selectedMediaIds");
        await File.WriteAllTextAsync(manifestPath, json.ToJsonString());

        var migrated = Opened(await store.OpenAsync(id));

        Assert.Equal(WMWorkspaceSession.CurrentSchemaVersion, migrated.SchemaVersion);
        Assert.Equal(migrated.Media.Select(item => item.Id), migrated.SelectedMediaIds);
        var backup = Path.Combine(root, id, "manifest.v1.bak");
        Assert.True(File.Exists(backup));
        var backupWriteTime = File.GetLastWriteTimeUtc(backup);

        var reopened = Opened(await store.OpenAsync(id));
        Assert.Equal(WMWorkspaceSession.CurrentSchemaVersion, reopened.SchemaVersion);
        Assert.Equal(backupWriteTime, File.GetLastWriteTimeUtc(backup));
    }

    [Fact]
    public async Task TemplateDraft_PersistsHistoryAndDirtyStateInManifestV4()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(
            WMWorkspaceMode.TemplateDesign,
            [],
            "template-a"));
        var opened = Opened(await store.OpenAsync(id));
        var editor = WMTemplateEditorState.Create(new WMCanvas
        {
            ID = "template-a",
            Name = "original"
        });
        editor.Mutate("rename", () => editor.Draft.Name = "draft");
        Assert.True(editor.TryExportDraftState(out var editorDraft));
        var updated = opened with
        {
            Revision = opened.Revision + 1,
            TemplateDraft = new WMWorkspaceTemplateDraft(
                "template-a",
                Global.CanvasSerialize(new WMCanvas { ID = "template-a", Name = "original" }),
                editorDraft!,
                DateTime.UtcNow)
        };

        await store.SaveAsync(updated);
        var restored = Opened(await store.OpenAsync(id));

        Assert.NotNull(restored.TemplateDraft);
        var restoredEditor = WMTemplateEditorState.Restore(
            new WMCanvas { ID = "template-a", Name = "original" },
            restored.TemplateDraft!.EditorState);
        Assert.Equal("draft", restoredEditor.Draft.Name);
        Assert.True(restoredEditor.IsDirty);
    }

    [Fact]
    public async Task Create_WritesCurrentCatalogAndActiveProjection()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("v3-create.png", 320, 240);

        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var session = Opened(await store.OpenAsync(id));

        Assert.Equal(WMWorkspaceSession.CurrentSchemaVersion, session.SchemaVersion);
        Assert.Equal(session.Media.Select(item => item.Id), session.MediaCatalog.Select(item => item.Id));
        Assert.Equal(session.Media.Select(item => item.Id), session.ActiveMediaIds);
    }

    [Fact]
    public async Task V2Manifest_MigratesCatalogAndKeepsV2Backup()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("v2-migration.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var manifestPath = Path.Combine(root, id, "manifest.json");
        var json = JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))!.AsObject();
        json["schemaVersion"] = 2;
        json.Remove("mediaCatalog");
        json.Remove("activeMediaIds");
        await File.WriteAllTextAsync(manifestPath, json.ToJsonString());

        var migrated = Opened(await store.OpenAsync(id));

        Assert.Equal(WMWorkspaceSession.CurrentSchemaVersion, migrated.SchemaVersion);
        Assert.Equal(migrated.Media.Select(item => item.Id), migrated.MediaCatalog.Select(item => item.Id));
        Assert.Equal(migrated.Media.Select(item => item.Id), migrated.ActiveMediaIds);
        Assert.True(File.Exists(Path.Combine(root, id, "manifest.v2.bak")));
    }

    [Fact]
    public async Task V2LegacyTransaction_GainsExplicitAssignmentTargets()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("v2-transaction.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.ColorGrade, [source]));
        var opened = Opened(await store.OpenAsync(id));
        var operation = WMImageOperation.Create(
            WMImageOperationKind.ColorGrade,
            [opened.Media[0].Artifact.Id],
            ["legacy-output"],
            new WMColorRecipe());
        var legacy = opened with
        {
            SchemaVersion = 2,
            MediaCatalog = [],
            ActiveMediaIds = [],
            Transactions =
            [
                new WMWorkspaceTransaction
                {
                    Id = "legacy-transaction",
                    Label = "旧调色",
                    Operations = [operation],
                    CreatedAtUtc = DateTime.UtcNow
                }
            ],
            HistoryCursor = 1
        };
        var manifestPath = Path.Combine(root, id, "manifest.json");
        await File.WriteAllTextAsync(manifestPath, System.Text.Json.JsonSerializer.Serialize(legacy));

        var migrated = Opened(await store.OpenAsync(id));

        var assignment = Assert.Single(Assert.Single(migrated.Transactions).Assignments);
        Assert.Equal(migrated.ActiveMediaIds, assignment.MediaIds);
        Assert.Equal(operation.Id, Assert.Single(assignment.Operations).Id);
        Assert.Empty(migrated.Transactions[0].Operations);
    }

    [Fact]
    public async Task InactiveCatalogMedia_SurvivesSaveAndRestore()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("inactive.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var opened = Opened(await store.OpenAsync(id));
        var updated = opened with
        {
            Revision = opened.Revision + 1,
            ActiveMediaIds = [],
            Media = [],
            SelectedMediaIds = [],
            CurrentMediaId = null
        };

        await store.SaveAsync(updated);
        var restored = Opened(await store.OpenAsync(id));

        Assert.Empty(restored.Media);
        Assert.Empty(restored.ActiveMediaIds);
        Assert.Single(restored.MediaCatalog);
        Assert.Single(restored.Artifacts);
    }

    [Fact]
    public async Task ExplicitEmptySelection_StaysEmptyDespiteSelectedFlagsInTheMediaCatalog()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("unselected.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var opened = Opened(await store.OpenAsync(id));
        var media = Assert.Single(opened.Media);
        Assert.True(media.IsSelected);

        await store.SaveAsync(opened with { Revision = opened.Revision + 1, SelectedMediaIds = [] });
        var json = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root, id, "manifest.json")))!;
        Assert.Empty(json["selectedMediaIds"]!.AsArray());
        var reopened = Opened(await store.OpenAsync(id));
        Assert.Empty(reopened.SelectedMediaIds);
        Assert.False(Assert.Single(reopened.Media).IsSelected);
        Assert.True(Assert.Single(reopened.MediaCatalog).IsSelected);
        Assert.Equal(media.Id, reopened.CurrentMediaId);
    }

    [Fact]
    public async Task MissingSelectionProperty_UsesCompatibilityMediaFlagsBeforeCatalogFlags()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var first = CreateImage("compat-first.png", 320, 240);
        var second = CreateImage("compat-second.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [first, second]));
        var opened = Opened(await store.OpenAsync(id));
        var path = Path.Combine(root, id, "manifest.json");
        var json = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        json.Remove("selectedMediaIds");
        json["media"]![0]!["isSelected"] = false;
        await File.WriteAllTextAsync(path, json.ToJsonString());

        var reopened = Opened(await store.OpenAsync(id));
        Assert.Equal(opened.Media[1].Id, Assert.Single(reopened.SelectedMediaIds));
        Assert.False(reopened.Media[0].IsSelected);
        Assert.True(reopened.Media[1].IsSelected);
        Assert.All(reopened.MediaCatalog, item => Assert.True(item.IsSelected));
    }

    [Fact]
    public async Task AtomicSave_LeavesNoTemporaryManifestFiles()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("atomic-v3.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var opened = Opened(await store.OpenAsync(id));

        await store.SaveAsync(opened with { Revision = opened.Revision + 1, Mode = WMWorkspaceMode.ColorGrade });

        Assert.Empty(Directory.EnumerateFiles(Path.Combine(root, id), "manifest*.tmp", SearchOption.TopDirectoryOnly));
        Assert.Equal(WMWorkspaceMode.ColorGrade, Opened(await store.OpenAsync(id)).Mode);
    }

    [Fact]
    public async Task V3Manifest_MigratesRequiredFeaturesAndKeepsV3Backup()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("v3-migration.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.MultiFrame, [source]));
        var manifestPath = Path.Combine(root, id, "manifest.json");
        var json = JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))!.AsObject();
        json["schemaVersion"] = 3;
        json.Remove("requiredFeatures");
        json.Remove("activeJobCheckpoint");
        await File.WriteAllTextAsync(manifestPath, json.ToJsonString());

        var migrated = Opened(await store.OpenAsync(id));

        Assert.Equal(WMWorkspaceSession.CurrentSchemaVersion, migrated.SchemaVersion);
        Assert.Empty(migrated.RequiredFeatures);
        Assert.Null(migrated.ActiveJobCheckpoint);
        Assert.True(File.Exists(Path.Combine(root, id, "manifest.v3.bak")));
    }

    [Fact]
    public async Task CorruptedPrimary_RestoresLastGoodBackupWithoutLosingFiles()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("backup-recovery.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var opened = Opened(await store.OpenAsync(id));
        await store.SaveAsync(opened with { Revision = 1, Mode = WMWorkspaceMode.ColorGrade });
        var manifestPath = Path.Combine(root, id, "manifest.json");
        await File.WriteAllTextAsync(manifestPath, "{broken");

        var recovered = await store.OpenAsync(id);

        Assert.Equal(WMWorkspaceOpenStatus.Opened, recovered.Status);
        Assert.NotNull(recovered.Session);
        Assert.Contains(recovered.Issues, issue => issue.Status == WMWorkspaceOpenStatus.CorruptManifest);
        Assert.Equal(WMWorkspaceMode.Template, recovered.Session!.Mode);
        Assert.NotNull(JsonNode.Parse(await File.ReadAllTextAsync(manifestPath)));
    }

    [Fact]
    public async Task NewerManifestVersion_IsPreservedAndReportedUnsupported()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("future-version.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var manifestPath = Path.Combine(root, id, "manifest.json");
        var json = JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))!.AsObject();
        json["schemaVersion"] = WMWorkspaceSession.CurrentSchemaVersion + 1;
        var futureContent = json.ToJsonString();
        await File.WriteAllTextAsync(manifestPath, futureContent);

        var result = await store.OpenAsync(id);

        Assert.Equal(WMWorkspaceOpenStatus.UnsupportedVersion, result.Status);
        Assert.Null(result.Session);
        Assert.Equal(futureContent, await File.ReadAllTextAsync(manifestPath));
    }

    [Fact]
    public async Task MissingMedia_CanBeRemovedThroughExplicitRecoveryAction()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var first = CreateImage("missing-first.png", 320, 240);
        var second = CreateImage("missing-second.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [first, second]));
        var opened = Opened(await store.OpenAsync(id));
        var missing = opened.Media[0];
        File.Delete(missing.Artifact.FilePath);
        if (missing.Artifact.PreviewPath is { Length: > 0 } preview) File.Delete(preview);

        var failedOpen = await store.OpenAsync(id);
        Assert.Equal(WMWorkspaceOpenStatus.MissingMedia, failedOpen.Status);
        var affected = Assert.Single(failedOpen.Issues).AffectedIds;

        var recovered = await store.RecoverAsync(
            id,
            WMWorkspaceRecoveryAction.RemoveAffectedMedia,
            affected);

        var session = Opened(recovered);
        Assert.DoesNotContain(session.MediaCatalog, media => media.Id == missing.Id);
        Assert.Single(session.Media);
    }

    [Fact]
    public async Task MediaRecovery_KeepsTheBoundaryBetweenAppliedAndUndoneEdits()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var first = CreateImage("history-missing.png", 320, 240);
        var second = CreateImage("history-survivor.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [first, second]));
        var session = Opened(await store.OpenAsync(id));
        var missing = session.Media[0];
        var survivor = session.Media[1];
        var removed = Crop(missing, .9);
        var applied = Crop(survivor, .8);
        var undone = Crop(survivor, .6);
        var history = new[] { Transaction(missing, removed), Transaction(survivor, applied), Transaction(survivor, undone) };
        await store.SaveAsync(session with
        {
            Revision = session.Revision + 1,
            Transactions = history,
            Operations = [removed, applied],
            HistoryCursor = 2
        });
        File.Delete(missing.Artifact.FilePath);
        var issue = Assert.Single((await store.OpenAsync(id)).Issues);
        var recovered = Opened(await store.RecoverAsync(id, WMWorkspaceRecoveryAction.RemoveAffectedMedia, issue.AffectedIds));

        Assert.Equal(survivor.Id, Assert.Single(recovered.Media).Id);
        Assert.Equal(1, recovered.HistoryCursor);
        Assert.Equal(history.Skip(1).Select(transaction => transaction.Id), recovered.Transactions.Select(transaction => transaction.Id));
        Assert.Equal(applied.Id, Assert.Single(recovered.Operations).Id);
        Assert.Equal(.8, recovered.CropSettingsByMediaId[survivor.Id].VisibleWidth);
        Assert.True(File.Exists(first));
        Assert.True(File.Exists(second));
    }

    [Fact]
    public async Task TemplateRecovery_RemovesOnlyDamagedEffectsAcrossAppliedAndRedoHistory()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var first = CreateImage("template-photo-one.png", 320, 240);
        var second = CreateImage("template-photo-two.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [first, second]));
        var session = Opened(await store.OpenAsync(id));
        var photo = session.Media[0];
        var other = session.Media[1];
        var healthy = Template(other, "healthy-template");
        var damaged = Template(photo, "damaged-template", "snapshots/templates/missing/resources/default.png");
        var undone = Crop(other, .6);
        var damagedRedo = Template(other, "damaged-redo-template", "snapshots/templates/missing-redo/resources/default.png");
        var history = new[] { Transaction(other, healthy), Transaction(photo, damaged), Transaction(other, undone), Transaction(other, damagedRedo) };
        await store.SaveAsync(session with
        {
            Revision = session.Revision + 1,
            Transactions = history,
            Operations = [healthy, damaged],
            HistoryCursor = 2
        });

        var open = await store.OpenAsync(id);
        Assert.Equal(WMWorkspaceOpenStatus.MissingTemplateResource, open.Status);
        var issue = Assert.Single(open.Issues);
        Assert.Equal(new[] { damaged.Id, damagedRedo.Id }, issue.AffectedIds);
        var recovered = Opened(await store.RecoverAsync(id, WMWorkspaceRecoveryAction.RemoveTemplateOperation, [.. issue.AffectedIds, healthy.Id]));
        Assert.Equal(1, recovered.HistoryCursor);
        Assert.Equal(new[] { history[0].Id, history[2].Id }, recovered.Transactions.Select(transaction => transaction.Id));
        Assert.Equal(healthy.Id, Assert.Single(recovered.Operations).Id);
        Assert.Equal("healthy-template", recovered.TemplateIdsByMediaId[other.Id]);
        Assert.DoesNotContain(photo.Id, recovered.TemplateIdsByMediaId.Keys);
        Assert.Empty(recovered.CropSettingsByMediaId);
        Assert.Equal(2, recovered.Media.Count);
    }

    [Fact]
    public async Task UnsupportedTemplateSnapshotReportsLayoutIssueAndPreservesManifest()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("unsupported-template.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var session = Opened(await store.OpenAsync(id));
        var media = Assert.Single(session.Media);
        var canvas = JsonNode.Parse(Global.CanvasSerialize(new WMCanvas()))!.AsObject();
        canvas["LayoutSchemaVersion"] = WMLayoutMigration.CurrentSchemaVersion + 1;
        var operation = WMImageOperation.Create(WMImageOperationKind.Template, [media.Artifact.Id], [],
            new WMWorkspaceTemplateSelection("unsupported", canvas.ToJsonString()));
        await store.SaveAsync(session with
        {
            Revision = session.Revision + 1,
            Transactions = [Transaction(media, operation)],
            Operations = [operation],
            HistoryCursor = 1
        });
        var path = Path.Combine(root, id, "manifest.json");
        var saved = await File.ReadAllTextAsync(path);

        var result = await store.OpenAsync(id);

        Assert.Equal(WMWorkspaceOpenStatus.MissingTemplateResource, result.Status);
        var issue = Assert.Single(result.Issues);
        Assert.Contains("模板布局版本", issue.Message);
        Assert.Equal([operation.Id], issue.AffectedIds);
        Assert.Equal(saved, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task RecoveryRequest_DoesNotRemoveMediaRestoredSinceTheIssueWasShown()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("restored-before-recovery.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var session = Opened(await store.OpenAsync(id));
        var media = Assert.Single(session.Media);
        File.Delete(media.Artifact.FilePath);
        var issue = Assert.Single((await store.OpenAsync(id)).Issues);
        File.Copy(source, media.Artifact.FilePath);

        var recovered = Opened(await store.RecoverAsync(id, WMWorkspaceRecoveryAction.RemoveAffectedMedia, issue.AffectedIds));
        Assert.Equal(session.Revision, recovered.Revision);
        Assert.Equal(media.Id, Assert.Single(recovered.Media).Id);
    }

    private static WMImageOperation Crop(WMWorkspaceMedia media, double width) => WMImageOperation.Create(
        WMImageOperationKind.Crop, [media.Artifact.Id], [], WMCropSettings.Identity with { VisibleWidth = width });

    private static WMImageOperation Template(WMWorkspaceMedia media, string id, string? defaultPrimary = null) => WMImageOperation.Create(
        WMImageOperationKind.Template, [media.Artifact.Id], [], new WMWorkspaceTemplateSelection(id, Global.CanvasSerialize(new WMCanvas()), defaultPrimary));

    private static WMWorkspaceTransaction Transaction(WMWorkspaceMedia media, WMImageOperation operation) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Label = operation.Kind.ToString(),
        Assignments = [new WMWorkspaceOperationAssignment([media.Id], [operation])]
    };

    [Fact]
    public async Task RunningJob_IsProjectedAsInterruptedAndRetryableAfterOpen()
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("interrupted-job.png", 320, 240);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.MultiFrame, [source]));
        var opened = Opened(await store.OpenAsync(id));
        var now = DateTime.UtcNow;
        await store.SaveAsync(opened with
        {
            Revision = opened.Revision + 1,
            ActiveJobCheckpoint = new WMWorkspaceJobCheckpoint(
                "job-1",
                WMWorkspaceJobKind.MultiFrame,
                WMWorkspaceJobStatus.Running,
                "{}",
                [],
                now,
                now)
        });

        var restored = Opened(await store.OpenAsync(id));

        Assert.Equal(WMWorkspaceJobStatus.Interrupted, restored.ActiveJobCheckpoint?.Status);
        Assert.NotNull(restored.ActiveJobCheckpoint?.ErrorMessage);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("escape")]
    [InlineData("absolute")]
    public async Task DefaultPrimarySnapshot_MissingOrUnsafeResourceUsesExistingRecovery(string resourceKind)
    {
        var store = CreateStore(new WMWorkspacePerformanceCounters());
        var source = CreateImage("primary-recovery.png", 32, 24);
        var id = await store.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.Template, [source]));
        var session = Opened(await store.OpenAsync(id));
        var resource = resourceKind switch
        {
            "escape" => "../primary-recovery.png",
            "absolute" => source,
            _ => "snapshots/templates/missing/resources/default.png"
        };
        var operation = WMImageOperation.Create(WMImageOperationKind.Template,
            [session.Media[0].Artifact.Id], [Guid.NewGuid().ToString("N")],
            new WMWorkspaceTemplateSelection("template", Global.CanvasSerialize(new WMCanvas()), resource));
        await store.SaveAsync(session with { Revision = session.Revision + 1, Operations = [operation] });
        var result = await store.OpenAsync(id);
        Assert.Equal(WMWorkspaceOpenStatus.MissingTemplateResource, result.Status);
        Assert.Contains(operation.Id, Assert.Single(result.Issues).AffectedIds);
        var recovered = Opened(await store.RecoverAsync(id, WMWorkspaceRecoveryAction.RemoveTemplateOperation, [operation.Id]));
        Assert.DoesNotContain(recovered.Operations, item => item.Kind == WMImageOperationKind.Template);
        Assert.True(File.Exists(source));
    }

    private WMWorkspaceSessionStore CreateStore(IWMWorkspacePerformanceCounters metrics)
    {
        var capabilities = new WMStaticImagingCapabilities(WMImagingCapabilities.MobileDisabled);
        var profiles = new TestExecutionProfileProvider(capabilities);
        var importer = new WMImageImportService(
            new WMLocalSourceStager(copyLocalSources: true),
            new WMMetadataExtractorReader(),
            metrics);
        return new WMWorkspaceSessionStore(importer, profiles, root);
    }

    private static WMWorkspaceSession Opened(WMWorkspaceOpenResult result)
    {
        Assert.Equal(WMWorkspaceOpenStatus.Opened, result.Status);
        return Assert.IsType<WMWorkspaceSession>(result.Session);
    }

    private string CreateImage(string name, int width, int height)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, name);
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
        return path;
    }

    public void Dispose()
    {
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
    }

    private sealed class TestExecutionProfileProvider(IWMImagingCapabilities capabilities)
        : IWMExecutionProfileProvider
    {
        public WMOperationExecutionOptions GetInteractiveProfile() => new()
        {
            MaxConcurrentImages = 1,
            PreviewMaxEdge = 1600,
            PreviewDecodeConcurrency = 1
        };

        public WMImagingCapabilities GetImagingCapabilities() => capabilities.Current;
    }
}
