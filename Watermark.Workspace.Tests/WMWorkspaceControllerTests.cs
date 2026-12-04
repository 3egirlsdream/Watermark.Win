using SkiaSharp;
using Watermark.Razor.Components.Mac;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Workspace.Tests;

public sealed partial class WMWorkspaceControllerTests : IDisposable
{
    private readonly List<string> templateDirectories = [];
    private readonly string previewPath = Path.Combine(
        Path.GetTempPath(), $"watermark-controller-preview-{Guid.NewGuid():N}.jpg");

    [Fact]
    public async Task OpeningAnotherSession_ThenApplyingTemplate_KeepsPreviewVersionsIncreasing()
    {
        CreateTemplate("template-a");
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var sessions = new MultiSessionStore(
            Session("first", "first-media"),
            Session("second", "second-media"));
        var renderer = new StrictlyIncreasingRenderCoordinator(previewPath);
        var controller = new WMWorkspaceController(
            sessions,
            renderer,
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);

        Assert.True(await controller.OpenAsync("first"));
        Assert.True(await controller.OpenAsync("second"));
        await controller.ApplyTemplateAsync("template-a");

        Assert.Equal([1L, 2L, 3L], renderer.RequestedVersions);
        Assert.Equal(3, controller.State.PreviewVersion);
        Assert.Equal("template-a", controller.State.TemplateId);
        Assert.Equal(WMWorkspaceActivity.PreviewReady, controller.State.Activity);
        Assert.Null(controller.State.ErrorMessage);
    }

    [Fact]
    public async Task OpeningSessionCreatedFromTemplateCard_PersistsSnapshotBeforeFirstPreview()
    {
        CreateTemplate("template-card");
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var store = new RecordingSessionStore(
            Session("template-card-session", "template-card-media") with
            {
                TemplateId = "template-card"
            });
        var controller = new WMWorkspaceController(
            store,
            new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);

        Assert.True(await controller.OpenAsync("template-card-session"));

        Assert.Null(store.Saved!.TemplateId);
        Assert.Single(store.Saved.Transactions);
        Assert.Equal("template-card", controller.State.TemplateId);
        Assert.True(controller.State.CanUndo);
        Assert.Equal(1, controller.State.PreviewVersion);

        await controller.UndoAsync();

        Assert.Null(controller.State.TemplateId);
    }

    [Fact]
    public async Task TemplateFirstThenSwitchingTemplate_AlwaysRendersOnceFromTheOriginalArtifact()
    {
        CreateTemplate("template-first");
        CreateTemplate("template-replacement");
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var store = new RecordingSessionStore(
            Session("template-switch-session", "original-media") with
            {
                TemplateId = "template-first"
            });
        var compiler = new RecordingRenderPlanCompiler();
        var controller = new WMWorkspaceController(
            store,
            new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!,
            renderPlanCompiler: compiler);

        Assert.True(await controller.OpenAsync("template-switch-session"));
        await controller.CommitTemplateAsync(
            new WMWorkspaceTemplateEdit("template-replacement", null),
            WMApplyScope.Current);

        Assert.Equal("template-replacement", controller.State.TemplateId);
        Assert.NotEmpty(compiler.Plans);
        Assert.All(compiler.Plans, plan =>
        {
            Assert.Equal("original-media", plan.BaseArtifact.Id);
            Assert.Single(
                plan.Steps,
                step => step.Operation.Kind == WMImageOperationKind.Template);
        });
    }

    [Fact]
    public async Task UpdateColorGradeAsync_PreservesNewGradeWhenCompatibilityCopyIsStale()
    {
        var initial = new WMColorRecipe { Name = "mobile" };
        initial.Grade.Exposure = .2f;
        initial.UserAdjustments = new WMColorGradeSettings { Exposure = .2f };
        var session = new WMWorkspaceSession
        {
            Id = "color-session",
            Mode = WMWorkspaceMode.ColorGrade,
            ColorRecipe = initial
        };
        var store = new RecordingSessionStore(session);
        var controller = CreateController(store);

        Assert.True(await controller.OpenAsync(session.Id));

        // JSON/session cloning produces two settings instances. This mirrors a
        // mobile slider editing Grade without also editing UserAdjustments.
        var edited = Clone(controller.State.ColorRecipe!);
        edited.Grade.Exposure = 1.5f;
        Assert.Equal(.2f, edited.UserAdjustments!.Exposure);

        await controller.UpdateColorGradeAsync(edited, createHistoryEntry: false);

        Assert.Equal(1.5f, controller.State.ColorRecipe!.Grade.Exposure);
        Assert.Equal(1.5f, controller.State.ColorRecipe.UserAdjustments!.Exposure);
        Assert.Null(store.Saved);

        await controller.UpdateColorGradeAsync(edited, createHistoryEntry: true);

        Assert.Equal(1.5f, store.Saved!.ColorRecipe!.Grade.Exposure);
        Assert.Equal(1.5f, store.Saved.ColorRecipe.UserAdjustments!.Exposure);
    }

    [Fact]
    public async Task UpdateColorGradeAsync_UsesLatestGradeAcrossConsecutiveCommits()
    {
        var initial = new WMColorRecipe { Name = "mobile" };
        initial.Normalize();
        var store = new RecordingSessionStore(new WMWorkspaceSession
        {
            Id = "consecutive-color-session",
            Mode = WMWorkspaceMode.ColorGrade,
            ColorRecipe = initial
        });
        var controller = CreateController(store);
        Assert.True(await controller.OpenAsync("consecutive-color-session"));

        var first = Clone(controller.State.ColorRecipe!);
        first.Grade.Contrast = 25;
        await controller.UpdateColorGradeAsync(first, createHistoryEntry: true);

        var second = Clone(controller.State.ColorRecipe!);
        second.Grade.Contrast = -30;
        Assert.Equal(25, second.UserAdjustments!.Contrast);
        await controller.UpdateColorGradeAsync(second, createHistoryEntry: true);

        Assert.Equal(-30, controller.State.ColorRecipe!.Grade.Contrast);
        Assert.Equal(-30, controller.State.ColorRecipe.UserAdjustments!.Contrast);
        Assert.Equal(-30, store.Saved!.ColorRecipe!.Grade.Contrast);
    }

    [Fact]
    public async Task FiftyTemporaryColorInputs_PublishOnlyMonotonicLatestStateWithoutSaving()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var initial = Session("rapid-color", "rapid-media") with
        {
            Mode = WMWorkspaceMode.ColorGrade,
            ColorRecipe = new WMColorRecipe { Name = "rapid" }
        };
        var store = new RecordingSessionStore(initial);
        var renderer = new StrictlyIncreasingRenderCoordinator(previewPath);
        var controller = new WMWorkspaceController(
            store,
            renderer,
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await controller.OpenAsync(initial.Id));

        var tasks = new List<Task>();
        for (var value = 1; value <= 50; value++)
        {
            var recipe = Clone(controller.State.ColorRecipe!);
            recipe.Grade.Contrast = value;
            tasks.Add(controller.UpdateColorGradeAsync(recipe, createHistoryEntry: false));
        }
        await Task.WhenAll(tasks);

        Assert.Equal(50, controller.State.ColorRecipe!.Grade.Contrast);
        Assert.Null(store.Saved);
        Assert.Equal(51, controller.State.PreviewVersion);
        Assert.Equal(Enumerable.Range(1, 51).Select(value => (long)value), renderer.RequestedVersions);
    }

    [Fact]
    public async Task OriginalComparison_ReusesItsLeaseAcrossRepeatedPresses_AndReleasesOnClose()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var registry = new TrackingOwnerObjectUrlRegistry(); var controller = ComparisonController(registry);
        Assert.True(await controller.OpenAsync("comparison")); var edited = controller.State.PreviewUrl;
        try
        {
            await controller.SetCompareOriginalAsync(true); var original = controller.State.PreviewUrl;
            Assert.NotEqual(edited, original);
            for (var index = 0; index < 50; index++)
            {
                await controller.SetCompareOriginalAsync(false); Assert.Equal(edited, controller.State.PreviewUrl); Assert.True(registry.IsActive(original));
                await controller.SetCompareOriginalAsync(true); Assert.Equal(original, controller.State.PreviewUrl);
            }
            Assert.Equal(1, registry.PublishCountByPrefix("workspace:original")); Assert.Equal(1, registry.ActiveOwnerCountByPrefix("workspace:original"));
            Assert.Equal(1, registry.PublishCount("workspace:media-preview:comparison-media"));
        }
        finally { await controller.CloseAsync(); }
        Assert.Equal(0, registry.ActiveLeaseCount);
    }

    [Fact]
    public async Task OriginalComparison_ReleaseBeforePublicationCompletes_DoesNotReenableOriginal()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var registry = new BlockingOriginalObjectUrlRegistry(); var controller = ComparisonController(registry);
        Assert.True(await controller.OpenAsync("comparison")); var edited = controller.State.PreviewUrl;
        try
        {
            var pending = controller.SetCompareOriginalAsync(true); await registry.OriginalPublishStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await controller.SetCompareOriginalAsync(false); registry.AllowOriginalPublish.TrySetResult(); await pending;
            Assert.False(controller.State.IsComparingOriginal); Assert.Equal(edited, controller.State.PreviewUrl);
            await controller.SetCompareOriginalAsync(true); Assert.True(controller.State.IsComparingOriginal); Assert.Equal(1, registry.OriginalPublishCount);
        }
        finally { registry.AllowOriginalPublish.TrySetResult(); await controller.CloseAsync(); }
        Assert.Equal(0, registry.ActiveLeaseCount);
    }

    [Fact]
    public async Task OriginalComparison_ConcurrentPressesSharePublication_AndOneCanceledWaiterDoesNotCancelOthers()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var registry = new BlockingOriginalObjectUrlRegistry(); var controller = ComparisonController(registry);
        Assert.True(await controller.OpenAsync("comparison")); using var cancellation = new CancellationTokenSource();
        try
        {
            var first = controller.SetCompareOriginalAsync(true, cancellation.Token); await registry.OriginalPublishStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var others = Enumerable.Range(0, 20).Select(_ => controller.SetCompareOriginalAsync(true)).ToArray();
            cancellation.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            Assert.All(others, task => Assert.False(task.IsCompleted));
            registry.AllowOriginalPublish.TrySetResult(); await Task.WhenAll(others);
            Assert.True(controller.State.IsComparingOriginal); Assert.Equal(1, registry.OriginalPublishCount);
        }
        finally { registry.AllowOriginalPublish.TrySetResult(); await controller.CloseAsync(); }
        Assert.Equal(0, registry.ActiveLeaseCount);
    }

    [Fact]
    public async Task OriginalComparison_CanceledCommand_DoesNotChangeCachedComparisonOrPublish()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var registry = new TrackingOwnerObjectUrlRegistry(); var controller = ComparisonController(registry);
        Assert.True(await controller.OpenAsync("comparison")); using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => controller.SetCompareOriginalAsync(true, cancellation.Token));
            Assert.False(controller.State.IsComparingOriginal); Assert.Equal(0, registry.PublishCountByPrefix("workspace:original"));
            await controller.SetCompareOriginalAsync(true); var original = controller.State.PreviewUrl;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => controller.SetCompareOriginalAsync(false, cancellation.Token));
            Assert.True(controller.State.IsComparingOriginal); Assert.Equal(original, controller.State.PreviewUrl); Assert.Equal(1, registry.PublishCountByPrefix("workspace:original"));
        }
        finally { await controller.CloseAsync(); }
    }

    [Fact]
    public async Task OriginalComparison_NewPreviewRejectsOldPublication()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var registry = new BlockingOriginalObjectUrlRegistry(); var controller = ComparisonController(registry);
        Assert.True(await controller.OpenAsync("comparison"));
        try
        {
            var pending = controller.SetCompareOriginalAsync(true); await registry.OriginalPublishStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await controller.SetModeAsync(WMWorkspaceMode.Collage); var edited = controller.State.PreviewUrl;
            registry.AllowOriginalPublish.TrySetResult(); await pending;
            Assert.False(controller.State.IsComparingOriginal); Assert.Equal(edited, controller.State.PreviewUrl);
        }
        finally { registry.AllowOriginalPublish.TrySetResult(); await controller.CloseAsync(); }
    }

    [Fact]
    public async Task OriginalComparison_RemovingTheLastPhotoRejectsItsPendingPublicationEvenAfterUndo()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var registry = new BlockingOriginalObjectUrlRegistry();
        var controller = ComparisonController(registry);
        Assert.True(await controller.OpenAsync("comparison"));
        Task? pending = null;
        try
        {
            pending = controller.SetCompareOriginalAsync(true);
            await registry.OriginalPublishStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await controller.RemoveMediaAsync(["comparison-media"]);
            await controller.UndoAsync();
            Assert.Equal("comparison-media", controller.State.CurrentMediaId);
            var restored = controller.State.PreviewUrl;
            Assert.NotNull(restored);

            registry.AllowOriginalPublish.TrySetResult();
            await pending;
            Assert.Equal(restored, controller.State.PreviewUrl);
            Assert.False(controller.State.IsComparingOriginal);
            await controller.SetCompareOriginalAsync(true);
            Assert.True(controller.State.IsComparingOriginal);
            Assert.Equal(2, registry.OriginalPublishCount);
        }
        finally
        {
            registry.AllowOriginalPublish.TrySetResult();
            if (pending is not null) await pending;
            await controller.CloseAsync();
        }
        Assert.Equal(0, registry.ActiveLeaseCount);
    }

    [Fact]
    public async Task OriginalComparison_SessionSwitchDrainsPublication_AndDoesNotOverwriteNewSession()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var registry = new BlockingOriginalObjectUrlRegistry();
        var controller = new WMWorkspaceController(new MultiSessionStore(Session("comparison", "comparison-media"), Session("second", "second-media")),
            new StrictlyIncreasingRenderCoordinator(previewPath), registry, CreatePreviewService(), null!, null!);
        Assert.True(await controller.OpenAsync("comparison"));
        try
        {
            var pending = controller.SetCompareOriginalAsync(true); await registry.OriginalPublishStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var switchSession = controller.OpenAsync("second"); Assert.False(switchSession.IsCompleted);
            registry.AllowOriginalPublish.TrySetResult(); await pending; Assert.True(await switchSession);
            Assert.Equal("second", controller.State.SessionId); Assert.False(controller.State.IsComparingOriginal);
        }
        finally { registry.AllowOriginalPublish.TrySetResult(); await controller.CloseAsync(); }
        Assert.Equal(0, registry.ActiveLeaseCount);
    }

    [Fact]
    public async Task OriginalComparison_MissingSourceCanRetryAfterItBecomesAvailable()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var registry = new TrackingOwnerObjectUrlRegistry(); var controller = ComparisonController(registry);
        Assert.True(await controller.OpenAsync("comparison"));
        try
        {
            File.Delete(previewPath); await controller.SetCompareOriginalAsync(true);
            Assert.False(controller.State.IsComparingOriginal); Assert.Equal(0, registry.PublishCountByPrefix("workspace:original"));
            await File.WriteAllBytesAsync(previewPath, [1, 2, 3]); await controller.SetCompareOriginalAsync(true);
            Assert.True(controller.State.IsComparingOriginal); Assert.Equal(1, registry.PublishCountByPrefix("workspace:original"));
        }
        finally { await controller.CloseAsync(); }
    }

    [Fact]
    public async Task OriginalComparison_CropEntryRejectsLateOriginalPublication()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var registry = new BlockingOriginalObjectUrlRegistry(); var controller = ComparisonController(registry);
        Assert.True(await controller.OpenAsync("comparison"));
        try
        {
            var pending = controller.SetCompareOriginalAsync(true); await registry.OriginalPublishStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await controller.BeginCropEditAsync(); registry.AllowOriginalPublish.TrySetResult(); await pending;
            Assert.Equal(WMWorkspaceMode.Crop, controller.State.Mode); Assert.False(controller.State.IsComparingOriginal);
            Assert.True(controller.State.HasTransientEdits);
        }
        finally { registry.AllowOriginalPublish.TrySetResult(); await controller.CloseAsync(); }
    }

    [Fact]
    public async Task OriginalComparison_PresentationChangeKeepsSourceLeaseAliveAndReusable()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var registry = new TrackingOwnerObjectUrlRegistry(); var controller = ComparisonController(registry);
        Assert.True(await controller.OpenAsync("comparison"));
        try
        {
            await controller.SetCompareOriginalAsync(true); var original = controller.State.PreviewUrl;
            await controller.SetCompareOriginalAsync(false); await controller.SetModeAsync(WMWorkspaceMode.Collage);
            Assert.True(registry.IsActive(original)); await controller.SetCompareOriginalAsync(true);
            Assert.Equal(original, controller.State.PreviewUrl); Assert.Equal(1, registry.PublishCountByPrefix("workspace:original"));
        }
        finally { await controller.CloseAsync(); }
        Assert.Equal(0, registry.ActiveLeaseCount);
    }

    [Fact]
    public async Task OriginalComparison_PendingSourceIsSharedAcrossPresentationVersions_AndOnlyLatestIntentDisplaysIt()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var registry = new BlockingOriginalObjectUrlRegistry(); var controller = ComparisonController(registry);
        Assert.True(await controller.OpenAsync("comparison"));
        try
        {
            var oldIntent = controller.SetCompareOriginalAsync(true); await registry.OriginalPublishStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await controller.SetModeAsync(WMWorkspaceMode.Collage); var latestIntent = controller.SetCompareOriginalAsync(true);
            registry.AllowOriginalPublish.TrySetResult(); await Task.WhenAll(oldIntent, latestIntent);
            Assert.Equal(WMWorkspaceMode.Collage, controller.State.Mode); Assert.True(controller.State.IsComparingOriginal); Assert.Equal(1, registry.OriginalPublishCount);
        }
        finally { registry.AllowOriginalPublish.TrySetResult(); await controller.CloseAsync(); }
        Assert.Equal(0, registry.ActiveLeaseCount);
    }

    private WMWorkspaceController ComparisonController(IWMObjectUrlRegistry registry) => new(
        new RecordingSessionStore(Session("comparison", "comparison-media")), new StrictlyIncreasingRenderCoordinator(previewPath),
        registry, CreatePreviewService(), null!, null!);

    [Fact]
    public async Task CloseAsync_WaitsForInFlightOriginalPublication_AndLeavesNoLease()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var registry = new BlockingOriginalObjectUrlRegistry();
        var controller = new WMWorkspaceController(
            new RecordingSessionStore(Session("close-publication", "close-media")),
            new StrictlyIncreasingRenderCoordinator(previewPath),
            registry,
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await controller.OpenAsync("close-publication"));

        var compareTask = controller.SetCompareOriginalAsync(true);
        await registry.OriginalPublishStarted.Task;
        var closeTask = controller.CloseAsync();

        Assert.False(closeTask.IsCompleted);
        registry.AllowOriginalPublish.SetResult();
        await Task.WhenAll(compareTask, closeTask);

        Assert.Equal(0, registry.ActiveLeaseCount);
    }

    [Fact]
    public async Task MediaPreviewUrls_ArePublishedOncePerMedia_ReusedAndReleasedOnClose()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var registry = new TrackingOwnerObjectUrlRegistry();
        var controller = new WMWorkspaceController(
            new RecordingSessionStore(SessionWithTwoMedia("media-preview-session")),
            new StrictlyIncreasingRenderCoordinator(previewPath),
            registry,
            CreatePreviewService(),
            null!,
            null!);

        Assert.True(await controller.OpenAsync("media-preview-session"));

        Assert.StartsWith("blob:", controller.GetMediaPreviewUrl("media-1"), StringComparison.Ordinal);
        Assert.StartsWith("blob:", controller.GetMediaPreviewUrl("media-2"), StringComparison.Ordinal);
        Assert.Equal(1, registry.PublishCount("workspace:media-preview:media-1"));
        Assert.Equal(1, registry.PublishCount("workspace:media-preview:media-2"));

        await controller.SetModeAsync(WMWorkspaceMode.Collage);

        Assert.Equal(1, registry.PublishCount("workspace:media-preview:media-1"));
        Assert.Equal(1, registry.PublishCount("workspace:media-preview:media-2"));

        await controller.CloseAsync();

        Assert.Equal(0, registry.ActiveLeaseCount);
        Assert.Null(controller.GetMediaPreviewUrl("media-1"));
        Assert.Null(controller.GetMediaPreviewUrl("media-2"));
    }

    [Fact]
    public async Task PreviewArtifactLease_IsReplacedAndReleasedWhenControllerCloses()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var cache = new TrackingArtifactCache();
        var controller = new WMWorkspaceController(
            new RecordingSessionStore(Session("artifact-lease", "artifact-media")),
            new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!,
            artifactCache: cache);

        Assert.True(await controller.OpenAsync("artifact-lease"));
        Assert.Equal(1, cache.ActiveLeaseCount);

        var recipe = new WMColorRecipe { Name = "temporary" };
        recipe.Grade.Contrast = 12;
        await controller.UpdateColorGradeAsync(recipe, createHistoryEntry: false);

        Assert.Equal(1, cache.ActiveLeaseCount);
        Assert.Equal(2, cache.AcquireCount);

        await controller.CloseAsync();

        Assert.Equal(0, cache.ActiveLeaseCount);
    }

    [Fact]
    public async Task CurrentAndSelectedScopes_KeepIndependentTemplateAndColorState()
    {
        CreateTemplate("template-a");
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var initial = SessionWithTwoMedia("scoped-session");
        var store = new RecordingSessionStore(initial);
        var controller = new WMWorkspaceController(
            store,
            new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await controller.OpenAsync(initial.Id));

        await controller.ToggleMediaSelectionAsync("media-2");
        await controller.ApplyTemplateAsync("template-a", WMApplyScope.Selected);
        await controller.SelectMediaAsync("media-2");

        Assert.Null(controller.State.TemplateId);
        Assert.Equal("template-a", store.Saved!.TemplateIdsByMediaId["media-1"]);
        Assert.False(store.Saved.Media.Single(item => item.Id == "media-2").IsSelected);

        var recipe = new WMColorRecipe { Name = "selected-only" };
        recipe.Grade.Exposure = 1.25f;
        await controller.UpdateColorGradeAsync(recipe, true, WMApplyScope.Selected);
        Assert.Null(controller.State.ColorRecipe);

        await controller.SelectMediaAsync("media-1");
        Assert.Equal("template-a", controller.State.TemplateId);
        Assert.Equal(1.25f, controller.State.ColorRecipe!.Grade.Exposure);
    }

    [Fact]
    public async Task BatchExport_PreservesSuccessfulItems_WhenOneDestinationFails()
    {
        var exportRoot = Path.Combine(Path.GetTempPath(), $"watermark-batch-export-{Guid.NewGuid():N}");
        try
        {
            var previews = Path.Combine(exportRoot, "session", "previews");
            Directory.CreateDirectory(previews);
            var firstPath = Path.Combine(previews, "first.png");
            var secondPath = Path.Combine(previews, "second.png");
            WriteImage(firstPath, SKColors.CornflowerBlue);
            WriteImage(secondPath, SKColors.IndianRed);
            var initial = SessionForPaths("batch-export", firstPath, secondPath);
            var store = new RecordingSessionStore(initial);
            var scheduler = new WMProcessingScheduler();
            var renderer = new WMTemplateRenderer(new WatermarkHelper());
            var profiles = new TestExecutionProfileProvider();
            var exportService = new WMFullResolutionRenderService(
                new WMFastJpegExportService(
                    renderer,
                    new WMColorGradeOperationProcessor(scheduler),
                    scheduler),
                profiles);
            var sink = new FailingSecondExportSink();
            var controller = new WMWorkspaceController(
                store,
                new StrictlyIncreasingRenderCoordinator(firstPath),
                new NoopObjectUrlRegistry(),
                CreatePreviewService(profiles),
                exportService,
                sink);
            Assert.True(await controller.OpenAsync(initial.Id));

            var result = await controller.ExportAsync(new WMExportRequest(
                ["media-1", "media-2"],
                WMExportFormat.Jpeg8,
                1920,
                92,
                WMExportDestinationKind.SystemPicker)
            {
                DestinationDirectory = exportRoot
            });

            Assert.Equal(2, result.Items.Count);
            Assert.Equal(WMExportItemStatus.Succeeded, result.Items[0].Status);
            Assert.Equal(WMExportItemStatus.Failed, result.Items[1].Status);
            Assert.True(File.Exists(result.Items[0].RenderedPath));
            Assert.Contains("模拟保存失败", result.Items[1].ErrorMessage);
            Assert.Equal(WMWorkspaceActivity.Completed, controller.State.Activity);
            Assert.Equal(2, sink.DestinationDirectories.Count);
            Assert.All(sink.DestinationDirectories, directory => Assert.Equal(exportRoot, directory));
        }
        finally
        {
            try { if (Directory.Exists(exportRoot)) Directory.Delete(exportRoot, true); } catch { }
        }
    }

    [Fact]
    public async Task MultiFrameResult_BecomesStableArtifact_AndUndoRedoSwitchesCurrentArtifact()
    {
        var root = Path.Combine(Path.GetTempPath(), $"watermark-multiframe-controller-{Guid.NewGuid():N}");
        try
        {
            var previewDirectory = Path.Combine(root, "session", "previews");
            Directory.CreateDirectory(previewDirectory);
            var paths = Enumerable.Range(1, 3)
                .Select(index => Path.Combine(previewDirectory, $"frame-{index}.png"))
                .ToArray();
            WriteImage(paths[0], SKColors.Navy);
            WriteImage(paths[1], SKColors.DarkBlue);
            WriteImage(paths[2], SKColors.MidnightBlue);
            WMWorkspaceMedia CreateMedia(int index) => new()
            {
                Id = $"media-{index + 1}",
                DisplayName = $"frame-{index + 1}.png",
                OriginalReference = paths[index],
                Artifact = new WMImageArtifact
                {
                    Id = $"artifact-{index + 1}",
                    FilePath = paths[index],
                    PreviewPath = paths[index],
                    ContentHash = $"artifact-{index + 1}",
                    Width = 32,
                    Height = 24
                }
            };
            var media = Enumerable.Range(0, 3).Select(CreateMedia).ToArray();
            var initial = new WMWorkspaceSession
            {
                Id = "multi-frame-session",
                Mode = WMWorkspaceMode.MultiFrame,
                Media = media,
                Artifacts = media.Select(item => item.Artifact).ToArray(),
                CurrentArtifactIdsByMediaId = media.ToDictionary(
                    item => item.Id, item => item.Artifact.Id, StringComparer.Ordinal),
                SelectedMediaIds = media.Select(item => item.Id).ToArray(),
                CurrentMediaId = media[0].Id
            };
            var store = new RecordingSessionStore(initial);
            var profiles = new TestExecutionProfileProvider();
            var engine = new RecordingStackEngine();
            var controller = new WMWorkspaceController(
                store,
                new StrictlyIncreasingRenderCoordinator(paths[0]),
                new NoopObjectUrlRegistry(),
                CreatePreviewService(profiles),
                null!,
                null!,
                imagingCapabilities: new AvailableImagingCapabilityProvider(),
                imageStackEngine: engine,
                executionProfiles: profiles);
            Assert.True(await controller.OpenAsync(initial.Id));

            await controller.UpdateMultiFrameDraftAsync(
                controller.State.MultiFrameTool.Draft with
                {
                    Advanced = new WMMultiFrameAdvancedDraft(
                        WMAlignmentMode.Stars,
                        WMReductionMode.SigmaClippedMean,
                        AutomaticReduction: false,
                        SigmaLow: 2.1,
                        SigmaHigh: 3.4,
                        SigmaIterations: 4,
                        ReferenceMediaId: media[1].Id)
                });
            await controller.ExecuteMultiFrameAsync(
                cancellationToken: CancellationToken.None);

            var output = Assert.Single(engine.Outputs);
            var settings = Assert.Single(engine.Settings);
            Assert.Equal(WMAlignmentMode.Stars, settings.Alignment);
            Assert.Equal(WMReductionMode.SigmaClippedMean, settings.Reduction);
            Assert.False(settings.AutomaticReduction);
            Assert.Equal(2.1, settings.SigmaLow);
            Assert.Equal(3.4, settings.SigmaHigh);
            Assert.Equal(4, settings.SigmaIterations);
            Assert.Equal(media[1].Artifact.Id, settings.ReferenceArtifactId);
            Assert.Equal(output.Id, controller.State.CurrentMedia!.Artifact.Id);
            Assert.Contains(store.Saved!.Artifacts, item => item.Id == output.Id);
            Assert.Equal(output.Id, store.Saved.CurrentArtifactIdsByMediaId[media[0].Id]);
            var transaction = Assert.Single(store.Saved.Transactions);
            var selection = System.Text.Json.JsonSerializer.Deserialize<WMWorkspaceMultiFrameSelection>(
                Assert.Single(transaction.EffectiveOperations).ParametersJson);
            Assert.Equal(media[0].Id, selection!.TargetMediaId);

            await controller.UndoAsync();
            Assert.Equal(media[0].Artifact.Id, controller.State.CurrentMedia!.Artifact.Id);

            await controller.RedoAsync();
            Assert.Equal(output.Id, controller.State.CurrentMedia!.Artifact.Id);
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    [Theory]
    [InlineData(WMFrameRole.Dark)]
    [InlineData(null)]
    public async Task GalleryStack_RestoresFormerTargetAndReusesBothMasters(WMFrameRole? role)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.CreateSubdirectory("sources").FullName, "frame.png");
            WriteImage(path, SKColors.Navy);
            var media = Enumerable.Range(1, 3).Select(i => new WMWorkspaceMedia
            {
                Id = $"frame-{i}", DisplayName = $"frame-{i}.png", OriginalReference = path,
                Artifact = new() { Id = $"source-{i}", FilePath = path, Width = 32, Height = 24 }
            }).ToArray();
            var store = new RecordingSessionStore(new WMWorkspaceSession
                { Id = "gallery-stack", Mode = WMWorkspaceMode.MultiFrame, Media = media, CurrentMediaId = media[0].Id });
            var engine = new RecordingStackEngine();
            var controller = new WMWorkspaceController(store, new StrictlyIncreasingRenderCoordinator(path),
                new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!, imageStackEngine: engine);
            Assert.True(await controller.OpenAsync("gallery-stack"));
            var allLights = controller.State.MultiFrameTool.Draft;
            var changed = allLights with { Roles = new Dictionary<string, WMFrameRole?>(allLights.Roles) { [media[0].Id] = role } };
            async Task Generate(WMMultiFrameDraft draft)
            {
                await controller.UpdateMultiFrameDraftAsync(draft);
                await controller.CommitMultiFrameDraftAsync();
                await controller.ExecuteMultiFrameAsync(useOriginalFrames: true);
            }
            await Generate(allLights);
            var firstMaster = Assert.Single(engine.Outputs).Id;
            await controller.UpdateMultiFrameDraftAsync(changed);
            await controller.CommitMultiFrameDraftAsync();
            Assert.False(controller.State.HasTransientEdits);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                controller.ExportGalleryStarTrailMasterAsync(media[0].Id, false, CancellationToken.None));
            await Generate(changed);
            Assert.Equal(media[1].Id, controller.GetGalleryStarTrailMasterId());
            var secondMaster = controller.State.CurrentMedia!.Artifact.Id;
            Assert.NotEqual(firstMaster, secondMaster);
            await controller.SelectMediaAsync(media[0].Id);
            Assert.Equal(media[0].Artifact.Id, controller.State.CurrentMedia!.Artifact.Id);
            await controller.UndoAsync();
            Assert.Equal(firstMaster, controller.State.CurrentMedia!.Artifact.Id);
            await controller.RedoAsync();
            Assert.Equal(media[0].Artifact.Id, controller.State.CurrentMedia!.Artifact.Id);
            await Generate(allLights with { Roles = allLights.Roles.Reverse().ToDictionary() });
            Assert.Equal(firstMaster, controller.State.CurrentMedia!.Artifact.Id);
            Assert.Equal(media[1].Artifact.Id, store.Saved!.CurrentArtifactIdsByMediaId[media[1].Id]);
            await Generate(changed);
            Assert.Equal(secondMaster, controller.State.CurrentMedia!.Artifact.Id);
            Assert.Equal(2, engine.Outputs.Count);
            await controller.CloseAsync();
        }
        finally { root.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MultiFrameJob_RejectsLateProgressAfterCancellationOrCompletion_AndCanceledBackendOutput(bool cancel)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-stack-cancel-" + Guid.NewGuid().ToString("N")); templateDirectories.Add(root); Directory.CreateDirectory(root);
        var path = Path.Combine(root, "previews", "source.png"); Directory.CreateDirectory(Path.GetDirectoryName(path)!); WriteImage(path, SKColors.Navy);
        var media = Enumerable.Range(0, 2).Select(index => new WMWorkspaceMedia { Id = "frame-" + index, DisplayName = "frame-" + index + ".png", OriginalReference = path,
            Artifact = new WMImageArtifact { Id = "image-" + index, FilePath = path, PreviewPath = path, Width = 32, Height = 24, ContentHash = "image-" + index } }).ToArray();
        var session = new WMWorkspaceSession { Id = "late-stack", Mode = WMWorkspaceMode.MultiFrame, Media = media, CurrentMediaId = media[0].Id,
            Artifacts = media.Select(item => item.Artifact).ToArray(), CurrentArtifactIdsByMediaId = media.ToDictionary(item => item.Id, item => item.Artifact.Id), SelectedMediaIds = media.Select(item => item.Id).ToArray() };
        var engine = new LateProgressStackEngine(); var profiles = new TestExecutionProfileProvider();
        var store = new RecordingSessionStore(session);
        var controller = new WMWorkspaceController(store, new StrictlyIncreasingRenderCoordinator(path), new NoopObjectUrlRegistry(),
            CreatePreviewService(profiles), null!, null!, imagingCapabilities: new AvailableImagingCapabilityProvider(), imageStackEngine: engine, executionProfiles: profiles);
        Assert.True(await controller.OpenAsync(session.Id));
        try
        {
            var before = controller.State; var run = controller.ExecuteMultiFrameAsync(); await engine.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            engine.Progress!.Report(new(1, 2, "有效进度", WMOperationStage.Queued)); await WaitUntilAsync(() => controller.State.Message == "有效进度");
            if (cancel) await controller.CancelActiveJobAsync(); engine.Release.TrySetResult();
            if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run); else await run;
            var settled = controller.State; engine.Progress.Report(new(1, 1, "不应显示的过期进度", WMOperationStage.Completed));
            await Task.Delay(150); Assert.Equal(settled.Message, controller.State.Message); Assert.Equal(settled.Activity, controller.State.Activity); Assert.False(controller.State.CanCancel);
            Assert.Equal(cancel ? before.HistoryCursor : before.HistoryCursor + 1, controller.State.HistoryCursor);
            Assert.Equal(cancel ? WMWorkspaceJobStatus.Canceled : WMWorkspaceJobStatus.Completed, controller.State.ActiveJob.Status);
            Assert.Equal(settled.ActiveJob.Status, store.Saved!.ActiveJobCheckpoint!.Status);
            if (cancel)
            {
                Assert.Empty(store.Saved.ActiveJobCheckpoint.StableArtifactIds);
                Assert.Empty(Directory.GetFiles(Path.Combine(root, "artifacts", "multi-frame")));
            }
            if (cancel) Assert.Equal(before.CurrentMedia!.Artifact.Id, controller.State.CurrentMedia!.Artifact.Id);
        }
        finally { engine.Release.TrySetResult(); await controller.CloseAsync(); }
    }

    [Fact]
    public async Task MultiFramePreview_IsLatestWins_AndCanceledResultCannotPublish()
    {
        var root = Path.Combine(Path.GetTempPath(), $"watermark-multiframe-preview-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            var firstPath = Path.Combine(root, "frame-1.png");
            var secondPath = Path.Combine(root, "frame-2.png");
            WriteImage(firstPath, SKColors.Navy);
            WriteImage(secondPath, SKColors.DarkBlue);
            var initial = SessionForPaths("multi-preview-latest", firstPath, secondPath) with
            {
                Mode = WMWorkspaceMode.MultiFrame,
                MultiFrameConfiguration = new WMMultiFrameDraft(
                    WMStackMode.StarTrail,
                    new Dictionary<string, WMFrameRole?>
                    {
                        ["media-1"] = WMFrameRole.Light,
                        ["media-2"] = WMFrameRole.Light
                    },
                    NormalizeExposure: false,
                    RepairHotPixels: true,
                    AutoCrop: false)
            };
            var profiles = new TestExecutionProfileProvider();
            var urls = new TrackingOwnerObjectUrlRegistry();
            var engine = new LatestWinsStackEngine();
            var controller = new WMWorkspaceController(
                new RecordingSessionStore(initial),
                new StrictlyIncreasingRenderCoordinator(firstPath),
                urls,
                CreatePreviewService(profiles),
                null!,
                null!,
                imagingCapabilities: new AvailableImagingCapabilityProvider(),
                imageStackEngine: engine,
                executionProfiles: profiles);
            Assert.True(await controller.OpenAsync(initial.Id));
            var publishedBeforePreview = urls.PublishCountByPrefix("workspace:preview:");

            var first = controller.PreviewMultiFrameAsync(CancellationToken.None);
            await engine.FirstStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            var second = controller.PreviewMultiFrameAsync(CancellationToken.None);
            await Task.WhenAll(first, second);

            Assert.Equal(2, engine.CallCount);
            Assert.Equal(1, engine.CanceledCount);
            Assert.Equal(publishedBeforePreview + 1, urls.PublishCountByPrefix("workspace:preview:"));
            Assert.Equal("preview-output-2", controller.State.PreviewPresentation.BaseFingerprint);
            Assert.Equal(WMWorkspaceActivity.PreviewReady, controller.State.Activity);
            Assert.False(controller.State.MultiFrameTool.IsBusy);
            await controller.CloseAsync();
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public async Task ReopenedSession_RestoresPersistentHistoryAndTemplateSnapshots()
    {
        CreateTemplate("template-history-a");
        CreateTemplate("template-history-b");
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var store = new MultiSessionStore(Session("persistent-history", "history-media"));
        var first = new WMWorkspaceController(
            store,
            new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await first.OpenAsync("persistent-history"));
        await first.ApplyTemplateAsync("template-history-a");
        await first.ApplyTemplateAsync("template-history-b");
        await first.CloseAsync();

        foreach (var directory in templateDirectories.ToArray())
            if (Directory.Exists(directory)) Directory.Delete(directory, true);

        var reopened = new WMWorkspaceController(
            store,
            new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await reopened.OpenAsync("persistent-history"));
        Assert.Equal("template-history-b", reopened.State.TemplateId);
        Assert.True(reopened.State.CanUndo);

        await reopened.UndoAsync();

        Assert.Equal("template-history-a", reopened.State.TemplateId);
        Assert.Null(reopened.State.ErrorMessage);
    }

    [Fact]
    public async Task ApplyingTemplate_CopiesReferencedResourcesIntoSessionSnapshot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"watermark-template-snapshot-{Guid.NewGuid():N}");
        var previewDirectory = Path.Combine(root, "session", "previews");
        Directory.CreateDirectory(previewDirectory);
        var sourcePath = Path.Combine(previewDirectory, "source.png");
        WriteImage(sourcePath, SKColors.CadetBlue);
        const string templateId = "template-with-resource";
        var templateDirectory = Path.Combine(Global.AppPath.TemplatesFolder, templateId);
        Directory.CreateDirectory(templateDirectory);
        templateDirectories.Add(templateDirectory);
        var originalResource = Path.Combine(templateDirectory, "badge.png");
        WriteImage(originalResource, SKColors.Gold);
        var container = new WMContainer();
        container.Controls.Add(new WMLogo { Path = "badge.png" });
        var canvas = new WMCanvas { ID = templateId, Name = templateId, Children = [container] };
        await File.WriteAllTextAsync(
            Path.Combine(templateDirectory, "config.json"),
            Global.CanvasSerialize(canvas));

        try
        {
            var store = new RecordingSessionStore(SessionForPaths(
                "resource-snapshot", sourcePath, sourcePath) with
            {
                Media = [SessionForPaths("resource-snapshot", sourcePath, sourcePath).Media[0]],
                SelectedMediaIds = ["media-1"]
            });
            var controller = new WMWorkspaceController(
                store,
                new StrictlyIncreasingRenderCoordinator(sourcePath),
                new NoopObjectUrlRegistry(),
                CreatePreviewService(),
                null!,
                null!);
            Assert.True(await controller.OpenAsync("resource-snapshot"));

            await controller.ApplyTemplateAsync(templateId);

            var operation = Assert.Single(Assert.Single(store.Saved!.Transactions).EffectiveOperations);
            var selection = System.Text.Json.JsonSerializer
                .Deserialize<WMWorkspaceTemplateSelection>(operation.ParametersJson)!;
            var snappedCanvas = Global.ReadConfig(selection.CanvasJson!);
            var snappedLogo = Assert.Single(Global.EnumerateControls(snappedCanvas).OfType<WMLogo>());
            Assert.StartsWith(Path.Combine(root, "session", "snapshots"), snappedLogo.Path);
            Assert.True(File.Exists(snappedLogo.Path));

            Directory.Delete(templateDirectory, true);
            Assert.True(File.Exists(snappedLogo.Path));
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public async Task PreviewTemplate_IsTransientAndDoesNotSaveManifest()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var store = new RecordingSessionStore(Session("template-preview", "media-preview"));
        var controller = new WMWorkspaceController(store, new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!);
        Assert.True(await controller.OpenAsync("template-preview"));

        await controller.PreviewTemplateAsync(
            new WMWorkspaceTemplateEdit("draft-template", Global.CanvasSerialize(new WMCanvas())),
            WMApplyScope.Current);

        Assert.True(controller.State.HasTransientEdits);
        Assert.Equal("draft-template", controller.State.TemplateId);
        Assert.Null(store.Saved);
    }

    [Fact]
    public async Task SwitchingTemplate_InvalidatesPreviousLayoutUntilLatestPreviewPublishes()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var renderer = new BlockingSecondRenderCoordinator(previewPath);
        var controller = new WMWorkspaceController(
            new RecordingSessionStore(Session("template-layout-switch", "template-layout-media")),
            renderer,
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await controller.OpenAsync("template-layout-switch"));
        Assert.NotNull(controller.State.TemplateLayout);
        Assert.Equal(10, controller.State.TemplateLayout!.CanvasWidth);

        var canvas = new WMCanvas { ID = "template-layout-next", Name = "next" };
        var switching = controller.PreviewTemplateAsync(
            new WMWorkspaceTemplateEdit(canvas.ID, Global.CanvasSerialize(canvas)),
            WMApplyScope.Current);
        await renderer.SecondPreviewQueued.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(canvas.ID, controller.State.TemplateEdit?.TemplateId);
        Assert.Equal(WMWorkspaceActivity.Previewing, controller.State.Activity);
        Assert.Null(controller.State.TemplateLayout);

        renderer.ReleaseSecondPreview();
        await switching;

        Assert.NotNull(controller.State.TemplateLayout);
        Assert.Equal(20, controller.State.TemplateLayout!.CanvasWidth);
        Assert.Equal(10, controller.State.TemplateLayout.CanvasHeight);
    }

    [Fact]
    public async Task PreviewTemplateWithoutCanvasJson_ResolvesSnapshotBeforeRendering()
    {
        const string templateId = "preview-template-without-snapshot";
        CreateTemplate(templateId);
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var store = new RecordingSessionStore(Session("template-preview-fallback", "media-preview-fallback"));
        var controller = new WMWorkspaceController(
            store,
            new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await controller.OpenAsync("template-preview-fallback"));

        await controller.PreviewTemplateAsync(
            new WMWorkspaceTemplateEdit(templateId, null),
            WMApplyScope.Current);

        Assert.Equal(templateId, controller.State.TemplateId);
        Assert.Equal(templateId, controller.State.TemplateEdit?.TemplateId);
        Assert.False(string.IsNullOrWhiteSpace(controller.State.TemplateEdit?.CanvasJson));
        Assert.Equal(templateId, Global.ReadConfig(controller.State.TemplateEdit!.CanvasJson!).ID);
        Assert.True(controller.State.HasTransientEdits);
        Assert.Null(controller.State.ErrorMessage);
        Assert.Null(store.Saved);
    }

    [Fact]
    public async Task PreviewLegacyTemplateWithoutCanvasJson_UsesV2CompatibilitySnapshotOnFirstRender()
    {
        const string templateId = "legacy-preview-template";
        var legacy = new WMCanvas
        {
            ID = templateId,
            Name = templateId,
            CustomWidth = 1080,
            CustomHeight = 864
        };
        var root = new WMContainer { WidthPercent = 55, HeightPercent = 13 };
        root.Controls.Add(new WMText { ID = "legacy-text", FontSize = 28 });
        legacy.Children.Add(root);
        var templateDirectory = Path.Combine(Global.AppPath.TemplatesFolder, templateId);
        Directory.CreateDirectory(templateDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(templateDirectory, "config.json"),
            Global.CanvasSerialize(legacy));
        templateDirectories.Add(templateDirectory);

        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var renderer = new StrictlyIncreasingRenderCoordinator(previewPath);
        var compiler = new RecordingRenderPlanCompiler();
        var controller = new WMWorkspaceController(
            new RecordingSessionStore(Session("legacy-template-preview", "legacy-template-media")),
            renderer,
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!,
            renderPlanCompiler: compiler);
        Assert.True(await controller.OpenAsync("legacy-template-preview"));

        await controller.PreviewTemplateAsync(
            new WMWorkspaceTemplateEdit(templateId, null),
            WMApplyScope.Current);

        var snapshot = Global.ReadConfig(controller.State.TemplateEdit!.CanvasJson!);
        Assert.Equal(WMLayoutMigration.V2SchemaVersion, snapshot.LayoutSchemaVersion);
        var snapshotText = Assert.IsType<WMText>(WMControlTree.Find(snapshot, "legacy-text"));
        var expectedText = Assert.IsType<WMText>(
            WMControlTree.Find(WMTemplateEditorState.Create(legacy).Draft, "legacy-text"));
        Assert.Equal(expectedText.FontSize, snapshotText.FontSize, 10);

        var templateStep = Assert.Single(
            compiler.Plans[^1].Steps,
            step => step.Operation.Kind == WMImageOperationKind.Template);
        using var parameters = System.Text.Json.JsonDocument.Parse(templateStep.Operation.ParametersJson);
        var canvasJson = parameters.RootElement
            .GetProperty(nameof(WMTemplateOperationSettings.CanvasJson))
            .GetString();
        Assert.Equal(
            WMLayoutMigration.V2SchemaVersion,
            Global.ReadConfig(canvasJson!).LayoutSchemaVersion);
        Assert.Equal(2, renderer.RequestedVersions.Count);
    }

    [Fact]
    public async Task PreviewTemplate_OverridesExplicitNoTemplateProjectionInRenderPlan()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var initial = Session("template-preview-projection", "media-preview-projection");
        var committedOperation = WMImageOperation.Create(
            WMImageOperationKind.Template,
            [initial.Media[0].Artifact.Id],
            ["no-template-output"],
            new WMWorkspaceTemplateSelection(null, null));
        var committedTransaction = new WMWorkspaceTransaction
        {
            Id = "committed-template-transaction",
            Label = "应用模板",
            Assignments =
            [
                new WMWorkspaceOperationAssignment(
                    [initial.Media[0].Id],
                    [committedOperation])
            ],
            CreatedAtUtc = DateTime.UnixEpoch
        };
        initial = initial with
        {
            Transactions = [committedTransaction],
            HistoryCursor = 1,
            Operations = [committedOperation],
            TemplateIdsByMediaId = new Dictionary<string, string?>
            {
                [initial.Media[0].Id] = null
            }
        };
        var compiler = new RecordingRenderPlanCompiler();
        var controller = new WMWorkspaceController(
            new RecordingSessionStore(initial),
            new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!,
            renderPlanCompiler: compiler);
        Assert.True(await controller.OpenAsync(initial.Id));
        var previewCanvas = new WMCanvas { ID = "preview-template", Name = "preview-template" };

        await controller.PreviewTemplateAsync(
            new WMWorkspaceTemplateEdit(previewCanvas.ID, Global.CanvasSerialize(previewCanvas)),
            WMApplyScope.Current);

        var templateStep = Assert.Single(
            compiler.Plans[^1].Steps,
            step => step.Operation.Kind == WMImageOperationKind.Template);
        using var parameters = System.Text.Json.JsonDocument.Parse(templateStep.Operation.ParametersJson);
        var canvasJson = parameters.RootElement.GetProperty(nameof(WMTemplateOperationSettings.CanvasJson)).GetString();
        Assert.Equal(previewCanvas.ID, Global.ReadConfig(canvasJson!).ID);
    }

    [Fact]
    public async Task DiscardTransientTemplate_RestoresCommittedProjection()
    {
        CreateTemplate("committed-template");
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var store = new RecordingSessionStore(Session("discard-template", "media-discard"));
        var controller = new WMWorkspaceController(store, new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!);
        Assert.True(await controller.OpenAsync("discard-template"));
        await controller.ApplyTemplateAsync("committed-template", WMApplyScope.Current);
        var committed = store.Saved;
        await controller.PreviewTemplateAsync(
            new WMWorkspaceTemplateEdit("temporary-template", Global.CanvasSerialize(new WMCanvas())),
            WMApplyScope.Current);

        await controller.DiscardTransientEditsAsync();

        Assert.False(controller.State.HasTransientEdits);
        Assert.Equal("committed-template", controller.State.TemplateId);
        Assert.Same(committed, store.Saved);
    }

    [Fact]
    public async Task CommitTemplate_RecordsExplicitMediaAssignment()
    {
        CreateTemplate("assigned-template");
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var store = new RecordingSessionStore(SessionWithTwoMedia("assigned-session"));
        var controller = new WMWorkspaceController(store, new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!);
        Assert.True(await controller.OpenAsync("assigned-session"));
        await controller.ToggleMediaSelectionAsync("media-2");

        await controller.ApplyTemplateAsync("assigned-template", WMApplyScope.Selected);

        var transaction = Assert.Single(store.Saved!.Transactions);
        var assignment = Assert.Single(transaction.Assignments);
        Assert.Equal(["media-1"], assignment.MediaIds);
        Assert.Single(assignment.Operations);
        Assert.Empty(transaction.Operations);
    }

    [Fact]
    public async Task RemoveMedia_UndoAndRedoProjectsActiveCatalog()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var store = new MultiSessionStore(SessionWithTwoMedia("remove-session"));
        var controller = new WMWorkspaceController(store, new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!);
        Assert.True(await controller.OpenAsync("remove-session"));

        await controller.RemoveMediaAsync(["media-2"]);
        Assert.Equal(["media-1"], controller.State.Media.Select(item => item.Id));
        await controller.UndoAsync();
        Assert.Equal(["media-1", "media-2"], controller.State.Media.Select(item => item.Id));
        await controller.RedoAsync();
        Assert.Equal(["media-1"], controller.State.Media.Select(item => item.Id));
    }

    [Fact]
    public async Task RemovingCurrentMedia_SelectsRemainingMedia()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var initial = SessionWithTwoMedia("remove-current") with { CurrentMediaId = "media-2" };
        var store = new RecordingSessionStore(initial);
        var controller = new WMWorkspaceController(store, new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!);
        Assert.True(await controller.OpenAsync(initial.Id));

        await controller.RemoveMediaAsync(["media-2"]);

        Assert.Equal("media-1", controller.State.CurrentMediaId);
        Assert.Equal(["media-1", "media-2"], store.Saved!.MediaCatalog.Select(item => item.Id));
        Assert.Equal(["media-1"], store.Saved.ActiveMediaIds);
    }

    [Fact]
    public async Task SetHistoryCursor_JumpsWithoutCreatingTransaction()
    {
        CreateTemplate("cursor-a");
        CreateTemplate("cursor-b");
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var store = new RecordingSessionStore(Session("cursor-session", "cursor-media"));
        var controller = new WMWorkspaceController(store, new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!);
        Assert.True(await controller.OpenAsync("cursor-session"));
        await controller.ApplyTemplateAsync("cursor-a");
        await controller.ApplyTemplateAsync("cursor-b");

        await controller.SetHistoryCursorAsync(1);

        Assert.Equal("cursor-a", controller.State.TemplateId);
        Assert.Equal(2, store.Saved!.Transactions.Count);
        Assert.Equal(1, store.Saved.HistoryCursor);
    }

    [Fact]
    public async Task NewCommitAfterUndo_TruncatesRedoBranch()
    {
        CreateTemplate("branch-a");
        CreateTemplate("branch-b");
        CreateTemplate("branch-c");
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var store = new RecordingSessionStore(Session("branch-session", "branch-media"));
        var controller = new WMWorkspaceController(store, new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!);
        Assert.True(await controller.OpenAsync("branch-session"));
        await controller.ApplyTemplateAsync("branch-a");
        await controller.ApplyTemplateAsync("branch-b");
        await controller.UndoAsync();

        await controller.ApplyTemplateAsync("branch-c");

        Assert.Equal(2, store.Saved!.Transactions.Count);
        Assert.Equal(2, store.Saved.HistoryCursor);
        Assert.Equal("branch-c", controller.State.TemplateId);
        Assert.False(controller.State.CanRedo);
    }

    [Fact]
    public async Task CreateDerivedMedia_IsOneUndoableStructuralTransaction()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var store = new RecordingSessionStore(SessionWithTwoMedia("derived-session"));
        var derivedProcessor = new RecordingDerivedProcessor(previewPath);
        var controller = new WMWorkspaceController(store, new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!,
            derivedMediaProcessor: derivedProcessor);
        Assert.True(await controller.OpenAsync("derived-session"));

        var derivedId = await controller.CreateDerivedMediaAsync(new WMDerivedMediaRequest(
            WMDerivedMediaKind.Collage,
            ["media-1", "media-2"],
            "创建拼图",
            new WMCollageSettings(["media-1", "media-2"], WMCollageDirection.Horizontal),
            "拼图.png",
            true));

        Assert.Equal(derivedId, controller.State.CurrentMediaId);
        Assert.Single(store.Saved!.Transactions);
        Assert.Equal([derivedId], store.Saved.Transactions[0].AddedMediaIds);
        await controller.UndoAsync();
        Assert.DoesNotContain(controller.State.Media, item => item.Id == derivedId);
        Assert.Contains(store.Saved.Artifacts, item => item.Id == derivedProcessor.ArtifactId);
    }

    [Fact]
    public async Task CreateDerivedMedia_CancelPersistsCheckpointAndRejectsLateProcessorOutput()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var store = new RecordingSessionStore(SessionWithTwoMedia("cancel-derived"));
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var processor = new RecordingDerivedProcessor(previewPath, async token =>
        {
            entered.TrySetResult(token);
            // Image backends can finish native work after the caller cancels.
            await finish.Task;
        });
        var controller = new WMWorkspaceController(store, new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!, derivedMediaProcessor: processor);
        Assert.True(await controller.OpenAsync("cancel-derived"));
        var before = controller.State;

        var generating = controller.ExecuteCollageAsync();
        var token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            Assert.True(controller.State.CollageTool.IsBusy);
            Assert.Equal(WMWorkspaceJobStatus.Running, store.Saved!.ActiveJobCheckpoint!.Status);
            await controller.CancelActiveJobAsync();
            Assert.True(token.IsCancellationRequested);
        }
        finally { finish.TrySetResult(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => generating);

        Assert.Equal(WMWorkspaceJobStatus.Canceled, store.Saved!.ActiveJobCheckpoint!.Status);
        Assert.Empty(store.Saved.ActiveJobCheckpoint.StableArtifactIds);
        Assert.DoesNotContain(store.Saved.Artifacts, artifact => artifact.Id == processor.ArtifactId);
        Assert.Equal(before.History, controller.State.History);
        Assert.Equal(before.CurrentMediaId, controller.State.CurrentMediaId);
        Assert.Equal(before.PreviewUrl, controller.State.PreviewUrl);
        Assert.False(controller.State.CollageTool.IsBusy);
        Assert.False(controller.State.CanCancel);
    }

    [Fact]
    public async Task ApplyPoster_CancelRejectsLateOutputAndReleasesStagedPhotos()
    {
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var processor = new TestPosterProcessor(async token =>
        {
            entered.SetResult(token);
            // A native backend may return after cancellation.
            await finish.Task;
            return previewPath;
        });
        var (controller, store, id, edit) = await OpenPosterWorkspaceAsync(processor);
        var releases = 0;
        var photo = new WMPhotoImportSource("photo.png", _ => Task.FromResult<Stream>(File.OpenRead(previewPath)),
            disposeAsync: () => { releases++; return ValueTask.CompletedTask; });
        try
        {
            var initial = controller.State;
            var generating = controller.ApplyPosterAsync(edit, [photo], imagesFirst: false);
            var token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            try
            {
                Assert.Equal(1, releases);
                await controller.CancelActiveJobAsync();
                Assert.True(token.IsCancellationRequested);
            }
            finally { finish.TrySetResult(); }
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => generating);

            Assert.Equal(initial.History, controller.State.History);
            Assert.Empty(controller.State.Media);
            Assert.False(controller.State.CanCancel);
            Assert.False(controller.State.CollageTool.IsBusy);
            var persisted = await store.OpenAsync(id);
            Assert.Equal(WMWorkspaceJobStatus.Canceled, persisted.Session!.ActiveJobCheckpoint!.Status);
            Assert.Empty(persisted.Session.Artifacts);
            Assert.Empty(persisted.Session.MediaCatalog);
            Assert.Empty(Directory.EnumerateFiles(Path.Combine(store.GetSessionDirectory(id), "sources")));
        }
        finally { await controller.CloseAsync(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplyPoster_InvalidOutputPersistsFailureAndCanBeRetried(bool empty)
    {
        var calls = 0;
        var processor = new TestPosterProcessor(_ => Task.FromResult(++calls == 1
            ? empty ? null : previewPath + ".missing"
            : previewPath));
        var (controller, store, id, edit) = await OpenPosterWorkspaceAsync(processor);
        try
        {
            if (empty)
                await Assert.ThrowsAsync<InvalidOperationException>(() => controller.ApplyPosterAsync(edit, [], imagesFirst: false));
            else
                await Assert.ThrowsAsync<FileNotFoundException>(() => controller.ApplyPosterAsync(edit, [], imagesFirst: false));

            var persisted = await store.OpenAsync(id);
            Assert.Equal(WMWorkspaceJobStatus.Failed, persisted.Session!.ActiveJobCheckpoint!.Status);
            Assert.Equal(WMWorkspaceJobStatus.Failed, controller.State.ActiveJob.Status);
            Assert.False(controller.State.CanCancel);
            Assert.Empty(controller.State.History);

            var result = Assert.Single(await controller.ApplyPosterAsync(edit, [], imagesFirst: false));
            Assert.Equal(result, controller.State.CurrentMediaId);
            persisted = await store.OpenAsync(id);
            Assert.Equal(WMWorkspaceJobStatus.Completed, persisted.Session!.ActiveJobCheckpoint!.Status);
            Assert.Single(persisted.Session.Transactions);
        }
        finally { await controller.CloseAsync(); }
    }

    [Fact]
    public async Task ApplyPoster_CancellationAfterPublicationKeepsTheCompletedManifest()
    {
        var processor = new TestPosterProcessor(_ => Task.FromResult<string?>(previewPath));
        var (controller, store, id, edit) = await OpenPosterWorkspaceAsync(processor);
        using var token = new CancellationTokenSource();
        controller.Changed += state => { if (state.ActiveJob.Status == WMWorkspaceJobStatus.Completed) token.Cancel(); };
        try
        {
            var result = Assert.Single(await controller.ApplyPosterAsync(edit, [], imagesFirst: false, token.Token));
            Assert.True(token.IsCancellationRequested);
            Assert.Equal(result, controller.State.CurrentMediaId);
            var reopened = await store.OpenAsync(id);
            Assert.Equal(WMWorkspaceJobStatus.Completed, reopened.Session!.ActiveJobCheckpoint!.Status);
            Assert.Equal(result, Assert.Single(reopened.Session.Media).Id);
            Assert.Single(reopened.Session.Transactions);
        }
        finally { await controller.CloseAsync(); }
    }

    private async Task<(WMWorkspaceController Controller, WMWorkspaceSessionStore Store, string Id, WMWorkspaceTemplateEdit Edit)>
        OpenPosterWorkspaceAsync(IWMPosterApplicationProcessor processor)
    {
        var root = Path.Combine(Path.GetTempPath(), $"watermark-poster-command-{Guid.NewGuid():N}");
        templateDirectories.Add(root);
        WriteImage(previewPath, SKColors.Blue);
        var paths = new TestExecutionProfileProvider();
        var importer = new WMImageImportService(new WMLocalSourceStager(), new WMMetadataExtractorReader(), new WMWorkspacePerformanceCounters());
        var store = new WMWorkspaceSessionStore(importer, paths, root);
        var id = await store.CreateEmptyAsync();
        var controller = new WMWorkspaceController(store, new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!, executionProfiles: paths,
            imageImporter: importer, posterApplicationProcessor: processor);
        Assert.True(await controller.OpenAsync(id));
        var canvas = new WMCanvas
        {
            LayoutSchemaVersion = 2,
            CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 80, ReferenceHeight = 80 },
            ImageProperties = new() { Show = false }
        };
        var owner = new WMContainer { Style = new() { Position = WMPosition.Absolute } };
        canvas.Children.Add(owner);
        WMPosterAssetSlots.Ensure(canvas, owner).Purpose = WMPosterAssetPurpose.Photo;
        return (controller, store, id, WMWorkspaceTemplateEdit.FromCanvas(canvas));
    }

    private sealed class TestPosterProcessor(Func<CancellationToken, Task<string?>> chooseOutput) : IWMPosterApplicationProcessor
    {
        public async Task<IReadOnlyList<WMDerivedMediaOutput>> ExecuteAsync(WMPosterApplicationPlan plan,
            IReadOnlyDictionary<string, WMImageArtifact> artifacts, string sessionDirectory, CancellationToken token)
        {
            var file = await chooseOutput(token);
            if (file is null) return [];
            var output = Assert.Single(plan.Outputs);
            var id = Guid.NewGuid().ToString("N");
            var operation = WMImageOperation.Create(WMImageOperationKind.Template, artifacts.Keys.ToArray(), [id], output);
            return [new(new WMImageArtifact { Id = id, FilePath = file, Width = 80, Height = 80 }, operation, output.SuggestedFileName)];
        }
    }

    [Fact]
    public async Task DiscardTransientColor_RestoresCommittedRecipeWithoutSaving()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var committed = new WMColorRecipe { Name = "committed" };
        committed.Grade.Exposure = .5f;
        var store = new RecordingSessionStore(Session("discard-color", "color-media") with { ColorRecipe = committed });
        var controller = new WMWorkspaceController(store, new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!);
        Assert.True(await controller.OpenAsync("discard-color"));
        var draft = Clone(controller.State.ColorRecipe!);
        draft.Grade.Exposure = 2;
        await controller.UpdateColorGradeAsync(draft, false);

        await controller.DiscardTransientEditsAsync();

        Assert.Equal(.5f, controller.State.ColorRecipe!.Grade.Exposure);
        Assert.False(controller.State.HasTransientEdits);
        Assert.Null(store.Saved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscardDebouncedColor_CannotRenderOrRestoreTheRetiredDraftAfterNavigation(bool navigate)
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var committed = new WMColorRecipe { Name = "committed", Grade = new() { Exposure = .5f } };
        var initial = Session("discard-debounce", "media") with { Mode = WMWorkspaceMode.ColorGrade, ColorRecipe = committed };
        var store = new RecordingSessionStore(initial); var renderer = new StrictlyIncreasingRenderCoordinator(previewPath);
        var controller = new WMWorkspaceController(store, renderer, new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!);
        try
        {
            Assert.True(await controller.OpenAsync(initial.Id));
            await controller.UpdateColorDraftAsync(new WMColorRecipe { Name = "retired", Grade = new() { Exposure = 2 } });
            Assert.True(controller.State.HasTransientEdits);
            await controller.DiscardTransientEditsAsync();
            if (navigate) await controller.SetModeAsync(WMWorkspaceMode.Template);
            var renders = renderer.RequestedVersions.Count; var history = controller.State.History.Count;
            // Drain the real owned debounce task, so no wall-clock retry can hide late work.
            var drain = (Task)typeof(WMWorkspaceController).GetMethod("AwaitOwnedTasksAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(controller, null)!;
            await drain.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(controller.State.HasTransientEdits); Assert.Null(controller.State.TransientEditMode);
            Assert.Equal(.5f, controller.State.ColorGradeTool.Draft.Grade.Exposure);
            Assert.Equal(renders, renderer.RequestedVersions.Count); Assert.Equal(history, controller.State.History.Count);
            Assert.Equal(navigate ? WMWorkspaceMode.Template : WMWorkspaceMode.ColorGrade, controller.State.Mode);
        }
        finally { await controller.CloseAsync(); }
    }

    [Fact]
    public async Task SwitchingMedia_KeepsUnappliedColorDraftWithoutCommittingIt()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var initial = SessionWithTwoMedia("color-draft-switch") with
        {
            Mode = WMWorkspaceMode.ColorGrade
        };
        var store = new RecordingSessionStore(initial);
        var controller = new WMWorkspaceController(
            store,
            new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await controller.OpenAsync(initial.Id));
        var draft = Clone(controller.State.ColorGradeTool.Draft);
        draft.Grade.Exposure = 1.75f;
        await controller.UpdateColorGradeAsync(draft, createHistoryEntry: false, WMApplyScope.Current);

        await controller.SelectMediaAsync("media-2");

        Assert.Equal("media-2", controller.State.CurrentMediaId);
        Assert.Equal(1.75f, controller.State.ColorGradeTool.Draft.Grade.Exposure);
        Assert.Equal(1.75f, controller.State.ColorRecipe!.Grade.Exposure);
        Assert.True(controller.State.HasTransientEdits);
        Assert.Equal(WMWorkspaceMode.ColorGrade, controller.State.TransientEditMode);
        Assert.Empty(store.Saved!.ColorRecipesByMediaId);
        Assert.Empty(store.Saved.Transactions);

        await controller.CommitColorDraftAsync(WMApplyScope.Current);

        Assert.False(store.Saved.ColorRecipesByMediaId.ContainsKey("media-1"));
        Assert.Equal(1.75f, store.Saved.ColorRecipesByMediaId["media-2"]!.Grade.Exposure);
        Assert.Equal(["media-2"], Assert.Single(store.Saved.Transactions).Assignments.Single().MediaIds);
    }

    [Fact]
    public async Task RepeatedMediaSwitches_SupersedeBlockedUnappliedColorPreview()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var renderer = new BlockingSecondRenderCoordinator(previewPath);
        var initial = SessionWithTwoMedia("color-draft-latest-switch") with
        {
            Mode = WMWorkspaceMode.ColorGrade
        };
        var store = new RecordingSessionStore(initial);
        var controller = new WMWorkspaceController(
            store,
            renderer,
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await controller.OpenAsync(initial.Id));
        var draft = Clone(controller.State.ColorGradeTool.Draft);
        draft.Grade.Shadows = 35;
        await controller.UpdateColorDraftAsync(draft);
        await renderer.SecondPreviewQueued.WaitAsync(TimeSpan.FromSeconds(3));

        await controller.SelectMediaAsync("media-2");
        await controller.SelectMediaAsync("media-1");

        Assert.Equal("media-1", controller.State.CurrentMediaId);
        Assert.Equal(35, controller.State.ColorGradeTool.Draft.Grade.Shadows);
        Assert.True(controller.State.HasTransientEdits);
        Assert.Empty(store.Saved!.Transactions);
        Assert.Empty(store.Saved.ColorRecipesByMediaId);

        renderer.ReleaseSecondPreview();
        await controller.CloseAsync();
    }

    [Fact]
    public async Task HistoryProjection_TracksAppliedAndRedoItems()
    {
        CreateTemplate("history-a");
        CreateTemplate("history-b");
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var controller = new WMWorkspaceController(
            new RecordingSessionStore(Session("history-projection", "history-media")),
            new StrictlyIncreasingRenderCoordinator(previewPath), new NoopObjectUrlRegistry(),
            CreatePreviewService(), null!, null!);
        Assert.True(await controller.OpenAsync("history-projection"));
        await controller.ApplyTemplateAsync("history-a");
        await controller.ApplyTemplateAsync("history-b");
        await controller.UndoAsync();

        Assert.Equal(2, controller.State.History.Count);
        Assert.True(controller.State.History[0].IsApplied);
        Assert.False(controller.State.History[1].IsApplied);
        Assert.Equal(1, controller.State.HistoryCursor);
    }

    [Fact]
    public async Task ModeSwitch_UpdatesSessionWithoutQueueingImageRender()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var coordinator = new StrictlyIncreasingRenderCoordinator(previewPath);
        var controller = new WMWorkspaceController(
            new RecordingSessionStore(Session("mode-switch", "media")),
            coordinator,
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await controller.OpenAsync("mode-switch"));
        var renderCount = coordinator.RequestedVersions.Count;

        await controller.SetModeAsync(WMWorkspaceMode.ColorGrade);

        Assert.Equal(WMWorkspaceMode.ColorGrade, controller.State.Mode);
        Assert.Equal(renderCount, coordinator.RequestedVersions.Count);
    }

    [Fact]
    public async Task MissingOcio_BlocksColorModeAndEditsWithoutBlockingOtherModes()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var controller = new WMWorkspaceController(
            new RecordingSessionStore(Session("ocio-unavailable", "media")),
            new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!,
            colorEngine: new WMUnsupportedColorEngine("ABI 4 OCIO capability is missing"));
        Assert.True(await controller.OpenAsync("ocio-unavailable"));

        await controller.SetModeAsync(WMWorkspaceMode.ColorGrade);

        Assert.NotEqual(WMWorkspaceMode.ColorGrade, controller.State.Mode);
        Assert.Contains("OpenColorIO 2.5.2", controller.State.ErrorMessage);
        await Assert.ThrowsAsync<PlatformNotSupportedException>(() =>
            controller.UpdateColorGradeAsync(new WMColorRecipe(), createHistoryEntry: false));

        await controller.SetModeAsync(WMWorkspaceMode.Template);
        Assert.Equal(WMWorkspaceMode.Template, controller.State.Mode);
    }

    [Fact]
    public async Task WebGlDrafts_DoNotQueueCpuPreview_AndOnlyLastProgramPublishes()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var coordinator = new StrictlyIncreasingRenderCoordinator(previewPath);
        var compiler = new ImmediateColorPipelineCompiler();
        var controller = new WMWorkspaceController(
            new RecordingSessionStore(Session("gpu-drafts", "media") with
                { Mode = WMWorkspaceMode.ColorGrade }),
            coordinator,
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!,
            colorPipelineCompiler: compiler);
        Assert.True(await controller.OpenAsync("gpu-drafts"));
        await controller.SetColorPreviewCapabilityAsync(new WMColorPreviewCapability(
            true,
            Max3DTextureSize: 4096,
            PipelineVersion: WMColorPipelineVersion.Current,
            Validated: true,
            Renderer: "test"));
        var renderCount = coordinator.RequestedVersions.Count;

        for (var index = 0; index < 50; index++)
        {
            var recipe = new WMColorRecipe { Name = "draft" };
            recipe.Grade.Exposure = index / 10f;
            await controller.UpdateColorDraftAsync(recipe);
        }
        await WaitUntilAsync(() =>
            controller.State.PreviewPresentation.ColorProgram?.ProgramFingerprint == "program-49");

        Assert.Equal(renderCount, coordinator.RequestedVersions.Count);
        Assert.Equal(50, compiler.Count);
        Assert.Equal("program-49", controller.State.PreviewPresentation.ColorProgram?.ProgramFingerprint);
        Assert.False(controller.State.PreviewPresentation.IsSettled);
    }

    [Fact]
    public async Task WebGlMediaSwitch_KeepsDraftAndLoadsTheSelectedMediaBase()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var compiler = new ImmediateColorPipelineCompiler();
        var controller = new WMWorkspaceController(
            new RecordingSessionStore(SessionWithTwoMedia("gpu-media-switch") with
                { Mode = WMWorkspaceMode.ColorGrade }),
            new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!,
            colorPipelineCompiler: compiler);
        Assert.True(await controller.OpenAsync("gpu-media-switch"));
        await controller.SetColorPreviewCapabilityAsync(new WMColorPreviewCapability(
            true,
            Max3DTextureSize: 4096,
            PipelineVersion: WMColorPipelineVersion.Current,
            Validated: true,
            Renderer: "test"));
        var draft = Clone(controller.State.ColorGradeTool.Draft);
        draft.Grade.Exposure = 1.25f;
        await controller.UpdateColorDraftAsync(draft);
        await WaitUntilAsync(() =>
            controller.State.PreviewPresentation.ColorProgram is not null);
        var firstBaseFingerprint = controller.State.PreviewPresentation.BaseFingerprint;
        var firstBaseUrl = controller.State.PreviewPresentation.BaseUrl;

        await controller.SelectMediaAsync("media-2");
        await WaitUntilAsync(() =>
            controller.State.CurrentMediaId == "media-2"
            && controller.State.Activity == WMWorkspaceActivity.PreviewReady
            && controller.State.PreviewPresentation.BaseFingerprint != firstBaseFingerprint);

        Assert.Equal(1.25f, controller.State.ColorGradeTool.Draft.Grade.Exposure);
        Assert.NotEqual(firstBaseFingerprint, controller.State.PreviewPresentation.BaseFingerprint);
        Assert.NotEqual(firstBaseUrl, controller.State.PreviewPresentation.BaseUrl);
        Assert.Equal(string.Empty, controller.State.Message);
        Assert.False(controller.State.CanCancel);
    }

    [Theory]
    [InlineData(WMInteractivePreviewBackend.WebGl2)]
    [InlineData(WMInteractivePreviewBackend.NativeOpenGl)]
    public async Task GpuDrafts_CancelSupersededCompilerAndIgnoreItsLateFailure(WMInteractivePreviewBackend backend)
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var coordinator = new StrictlyIncreasingRenderCoordinator(previewPath); var compiler = new ControlledColorPipelineCompiler();
        var controller = new WMWorkspaceController(new RecordingSessionStore(Session("gpu-cancel", "media") with { Mode = WMWorkspaceMode.ColorGrade }),
            coordinator, new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!, colorPipelineCompiler: compiler);
        Assert.True(await controller.OpenAsync("gpu-cancel"));
        await controller.SetColorPreviewCapabilityAsync(new(true, Validated: true, Backend: backend));
        var count = coordinator.RequestedVersions.Count; var fallbacks = new List<string?>();
        controller.Changed += state => { if (state.HasTransientEdits && state.PreviewPresentation.Backend == WMInteractivePreviewBackend.CpuSkia) fallbacks.Add(state.PreviewPresentation.FallbackReason); };
        try
        {
            await controller.UpdateColorDraftAsync(new() { Grade = new() { Exposure = .5f } });
            await WaitUntilAsync(() => compiler.Calls.Count == 1);
            await controller.UpdateColorDraftAsync(new() { Grade = new() { Exposure = 1.5f } });
            await WaitUntilAsync(() => compiler.Calls.Count == 2); Assert.True(compiler.Calls[0].Token.IsCancellationRequested);
            compiler.Calls[1].Result.SetResult(ControlledColorPipelineCompiler.Program("latest"));
            await WaitUntilAsync(() => controller.State.PreviewPresentation.ColorProgram?.ProgramFingerprint == "latest");
            Assert.Equal(backend, controller.State.PreviewPresentation.Backend);
            compiler.Calls[0].Result.SetException(new IOException("superseded shader failure"));
            await controller.CloseAsync(); // Drain the old task so its failure cannot escape the assertions.
            Assert.Empty(fallbacks); Assert.Equal(count, coordinator.RequestedVersions.Count);
        }
        finally
        {
            foreach (var call in compiler.Calls) call.Result.TrySetResult(ControlledColorPipelineCompiler.Program("late"));
            await controller.CloseAsync();
        }
    }

    [Fact]
    public async Task MultiFrameAndCollageDrafts_CancelRestoreCommittedConfigurationWithoutRendering()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var initial = SessionWithTwoMedia("configuration-cancel") with
        {
            Mode = WMWorkspaceMode.MultiFrame,
            MultiFrameConfiguration = new WMMultiFrameDraft(
                WMStackMode.StarTrail,
                new Dictionary<string, WMFrameRole?>
                {
                    ["media-1"] = WMFrameRole.Light,
                    ["media-2"] = WMFrameRole.Dark
                },
                NormalizeExposure: true,
                RepairHotPixels: true,
                AutoCrop: false),
            CollageConfiguration = new WMCollageDraft(
                ["media-2", "media-1"],
                WMCollageDirection.Vertical)
        };
        var store = new RecordingSessionStore(initial);
        var coordinator = new StrictlyIncreasingRenderCoordinator(previewPath);
        var controller = new WMWorkspaceController(
            store,
            coordinator,
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await controller.OpenAsync(initial.Id));
        var renderCount = coordinator.RequestedVersions.Count;

        await controller.UpdateMultiFrameDraftAsync(
            controller.State.MultiFrameTool.Draft with { NormalizeExposure = false });
        Assert.True(controller.State.HasTransientEdits);
        Assert.Equal(WMWorkspaceMode.MultiFrame, controller.State.TransientEditMode);
        Assert.False(controller.State.MultiFrameTool.Draft.NormalizeExposure);

        await controller.DiscardTransientEditsAsync();

        Assert.True(controller.State.MultiFrameTool.Draft.NormalizeExposure);
        Assert.False(controller.State.HasTransientEdits);
        Assert.Null(controller.State.TransientEditMode);
        Assert.Equal(renderCount, coordinator.RequestedVersions.Count);
        Assert.Null(store.Saved);

        await controller.SetModeAsync(WMWorkspaceMode.Collage);
        await controller.UpdateCollageDraftAsync(
            new WMCollageDraft(["media-1"], WMCollageDirection.Horizontal));
        Assert.True(controller.State.HasTransientEdits);
        Assert.Equal(WMWorkspaceMode.Collage, controller.State.TransientEditMode);

        await controller.DiscardTransientEditsAsync();

        Assert.Equal(["media-2", "media-1"], controller.State.CollageTool.Draft.OrderedMediaIds);
        Assert.Equal(WMCollageDirection.Vertical, controller.State.CollageTool.Draft.Direction);
        Assert.False(controller.State.HasTransientEdits);
        Assert.Equal(renderCount, coordinator.RequestedVersions.Count);
    }

    [Fact]
    public async Task ApplyingMultiFrameAndCollageDrafts_PersistsConfigurationWithoutHistoryOrRendering()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var initial = SessionWithTwoMedia("configuration-apply") with
        {
            Mode = WMWorkspaceMode.MultiFrame
        };
        var store = new MultiSessionStore(initial);
        var coordinator = new StrictlyIncreasingRenderCoordinator(previewPath);
        var controller = new WMWorkspaceController(
            store,
            coordinator,
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await controller.OpenAsync(initial.Id));
        var renderCount = coordinator.RequestedVersions.Count;

        var multiFrameDraft = new WMMultiFrameDraft(
            WMStackMode.StaticSky,
            new Dictionary<string, WMFrameRole?>
            {
                ["media-1"] = WMFrameRole.Light,
                ["media-2"] = WMFrameRole.Light
            },
            NormalizeExposure: false,
            RepairHotPixels: false,
            AutoCrop: true);
        await controller.UpdateMultiFrameDraftAsync(multiFrameDraft);
        await controller.CommitMultiFrameDraftAsync();
        await controller.SetModeAsync(WMWorkspaceMode.Collage);
        var collageDraft = new WMCollageDraft(
            ["media-2", "media-1"],
            WMCollageDirection.Vertical);
        await controller.UpdateCollageDraftAsync(collageDraft);
        await controller.CommitCollageDraftAsync();

        Assert.False(controller.State.HasTransientEdits);
        Assert.Null(controller.State.TransientEditMode);
        Assert.False(controller.State.CanUndo);
        Assert.Empty(controller.State.History);
        Assert.Equal(renderCount, coordinator.RequestedVersions.Count);
        await controller.CloseAsync();

        var persisted = (await store.OpenAsync(initial.Id)).Session!;
        var reopened = new WMWorkspaceController(
            new RecordingSessionStore(persisted),
            new StrictlyIncreasingRenderCoordinator(previewPath),
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await reopened.OpenAsync(initial.Id));

        Assert.Equal(WMStackMode.StaticSky, reopened.State.MultiFrameTool.Draft.Mode);
        Assert.False(reopened.State.MultiFrameTool.Draft.NormalizeExposure);
        Assert.True(reopened.State.MultiFrameTool.Draft.AutoCrop);
        Assert.Equal(["media-2", "media-1"], reopened.State.CollageTool.Draft.OrderedMediaIds);
        Assert.Equal(WMCollageDirection.Vertical, reopened.State.CollageTool.Draft.Direction);
        Assert.False(reopened.State.CanUndo);
        Assert.Empty(reopened.State.History);
        await reopened.CloseAsync();
    }

    [Fact]
    public async Task CropDraft_IsCurrentOnly_RenderFreeUntilCommit_AndUndoable()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var initial = SessionWithTwoMedia("crop-controller");
        initial = initial with
        {
            Media = initial.Media.Select(item => item with
            {
                Artifact = item.Artifact with { Width = 100, Height = 100 }
            }).ToArray()
        };
        var store = new RecordingSessionStore(initial);
        var coordinator = new StrictlyIncreasingRenderCoordinator(previewPath);
        var controller = new WMWorkspaceController(
            store,
            coordinator,
            new NoopObjectUrlRegistry(),
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await controller.OpenAsync("crop-controller"));
        var rendersAfterOpen = coordinator.RequestedVersions.Count;

        await controller.BeginCropEditAsync();
        for (var index = 0; index < 12; index++)
        {
            await controller.UpdateCropDraftAsync(new WMCropSettings
            {
                CenterX = .5 + index * .001,
                CenterY = .5,
                VisibleWidth = .8,
                VisibleHeight = .8,
                AspectPreset = WMCropAspectPreset.Free
            });
        }
        await controller.SelectMediaAsync("media-2");

        Assert.Equal("media-1", controller.State.CurrentMediaId);
        Assert.Equal(rendersAfterOpen, coordinator.RequestedVersions.Count);
        Assert.True(controller.State.HasTransientEdits);
        Assert.Equal(WMWorkspaceMode.Crop, controller.State.TransientEditMode);

        await controller.CommitCropDraftAsync();

        Assert.Equal(rendersAfterOpen + 1, coordinator.RequestedVersions.Count);
        var transaction = Assert.Single(store.Saved!.Transactions);
        Assert.Equal("裁切图片", transaction.Label);
        Assert.Equal(["media-1"], Assert.Single(transaction.Assignments).MediaIds);
        Assert.True(store.Saved.CropSettingsByMediaId.ContainsKey("media-1"));
        Assert.False(store.Saved.CropSettingsByMediaId.ContainsKey("media-2"));

        var rendersAfterCommit = coordinator.RequestedVersions.Count;
        await controller.BeginCropEditAsync();
        await controller.CommitCropDraftAsync();
        Assert.Single(store.Saved.Transactions);
        Assert.Equal(rendersAfterCommit, coordinator.RequestedVersions.Count);

        await controller.BeginCropEditAsync();
        await controller.UpdateCropDraftAsync(WMCropSettings.Identity);
        await controller.CommitCropDraftAsync();
        Assert.Equal(2, store.Saved.Transactions.Count);
        Assert.True(WMCropPlanner.IsIdentity(store.Saved.CropSettingsByMediaId["media-1"]));

        await controller.UndoAsync();
        Assert.False(WMCropPlanner.IsIdentity(controller.State.CropTool.Committed));
        await controller.RedoAsync();
        Assert.True(WMCropPlanner.IsIdentity(controller.State.CropTool.Committed));

        // Changing only identity preset metadata must not add history or render.
        var rendersAfterReset = coordinator.RequestedVersions.Count;
        await controller.BeginCropEditAsync();
        await controller.UpdateCropDraftAsync(WMCropSettings.Identity with
        {
            AspectPreset = WMCropAspectPreset.Free
        });
        await controller.CommitCropDraftAsync();
        Assert.Equal(2, store.Saved.Transactions.Count);
        Assert.Equal(rendersAfterReset, coordinator.RequestedVersions.Count);
    }

    [Fact]
    public async Task CropThenTemplatePreview_KeepsPublishedImageUrlAliveForDesktopEditor()
    {
        const string templateId = "crop-template-url-regression";
        CreateTemplate(templateId);
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var initial = Session("crop-template-url", "crop-template-media");
        initial = initial with
        {
            Media = initial.Media.Select(item => item with
            {
                Artifact = item.Artifact with { Width = 100, Height = 100 }
            }).ToArray()
        };
        var urls = new TrackingOwnerObjectUrlRegistry();
        var controller = new WMWorkspaceController(
            new RecordingSessionStore(initial),
            new StrictlyIncreasingRenderCoordinator(previewPath, includeTemplateLayout: true),
            urls,
            CreatePreviewService(),
            null!,
            null!);
        Assert.True(await controller.OpenAsync(initial.Id));

        await controller.BeginCropEditAsync();
        await controller.UpdateCropDraftAsync(new WMCropSettings
        {
            CenterX = .55,
            CenterY = .5,
            VisibleWidth = .8,
            VisibleHeight = .8,
            AspectPreset = WMCropAspectPreset.Free
        });
        await controller.CommitCropDraftAsync();
        var cropUrl = controller.State.PreviewUrl;

        await controller.PreviewTemplateAsync(
            new WMWorkspaceTemplateEdit(templateId, null),
            WMApplyScope.Current);

        Assert.NotNull(controller.State.TemplateLayout);
        Assert.NotEqual(cropUrl, controller.State.PreviewUrl);
        Assert.True(urls.IsActive(controller.State.PreviewUrl));
        Assert.Equal(2, urls.ActiveOwnerCountByPrefix("workspace:preview:"));

        await controller.CloseAsync();
        Assert.Equal(0, urls.ActiveLeaseCount);
    }

    [Fact]
    public async Task ReferenceImport_PublicationRemainsPendingUntilCommittedPreviewIsReady()
    {
        await File.WriteAllBytesAsync(previewPath,[1,2,3]);var renderer=new BlockingSecondRenderCoordinator(previewPath);var urls=new TrackingOwnerObjectUrlRegistry();
        var controller=new WMWorkspaceController(new MultiSessionStore(Session("reference-publication","media") with{Mode=WMWorkspaceMode.ColorGrade}),renderer,urls,CreatePreviewService(),null!,null!,colorReferenceService:new ImmediateReferenceService(previewPath));
        Assert.True(await controller.OpenAsync("reference-publication"));await using var source=new WMPhotoImportSource("reference.png",_=>Task.FromResult<Stream>(new MemoryStream([1])));
        var importing=controller.ImportColorReferenceAsync(source);
        try
        {
            await renderer.SecondPreviewQueued.WaitAsync(TimeSpan.FromSeconds(5));Assert.NotNull(controller.State.ColorGradeTool.Reference.PreviewUrl);Assert.True(controller.State.ColorGradeTool.ReferenceImportPending);Assert.False(importing.IsCompleted);
            renderer.ReleaseSecondPreview();await importing;Assert.False(controller.State.ColorGradeTool.ReferenceImportPending);Assert.Equal(WMWorkspaceActivity.PreviewReady,controller.State.Activity);Assert.True(urls.IsActive(controller.State.PreviewUrl));
        }
        finally{if(renderer.SecondPreviewQueued.IsCompletedSuccessfully && !importing.IsCompleted)renderer.ReleaseSecondPreview();await controller.CloseAsync();}
    }

    [Theory]
    [InlineData("replace")]
    [InlineData("clear")]
    [InlineData("edit")]
    [InlineData("discard")]
    [InlineData("close")]
    public async Task ReferenceImport_LateIgnoringCancellationCannotOverwriteNewerWork(string action)
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var service = new GatedReferenceService(previewPath); var urls = new TrackingOwnerObjectUrlRegistry();
        var controller = new WMWorkspaceController(new MultiSessionStore(Session("reference", "media") with { Mode = WMWorkspaceMode.ColorGrade }, Session("next", "next-media")),
            new StrictlyIncreasingRenderCoordinator(previewPath), urls, CreatePreviewService(), null!, null!, colorReferenceService: service);
        Assert.True(await controller.OpenAsync("reference"));
        await using var firstSource = new WMPhotoImportSource("old.png", _ => Task.FromResult<Stream>(new MemoryStream([1])));
        var first = controller.ImportColorReferenceDraftAsync(firstSource); Assert.True(controller.State.ColorGradeTool.IsBusy); Assert.True(controller.State.ColorGradeTool.ReferenceImportPending); Assert.Single(service.Requests);
        Task<bool>? opening = null;
        if (action == "replace")
        {
            await using var newerSource = new WMPhotoImportSource("new.png", _ => Task.FromResult<Stream>(new MemoryStream([2])));
            var newer = controller.ImportColorReferenceDraftAsync(newerSource); Assert.True(service.Requests[0].Token.IsCancellationRequested);
            // The old completion must not clear the newer request's busy state.
            service.Requests[0].Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            Assert.True(controller.State.ColorGradeTool.IsBusy); Assert.True(controller.State.ColorGradeTool.ReferenceImportPending); service.Requests[1].Release.SetResult(); await newer;
        }
        else
        {
            if (action == "clear") await controller.ClearColorReferenceDraftAsync();
            if (action == "edit") await controller.UpdateColorDraftAsync(new WMColorRecipe { Name = "manual", Grade = new() { Exposure = 1.5f } });
            if (action == "discard") await controller.DiscardTransientEditsAsync();
            if (action == "close") { opening = controller.OpenAsync("next"); Assert.False(opening.IsCompleted); }
            Assert.True(service.Requests[0].Token.IsCancellationRequested);
            service.Requests[0].Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        }
        if (opening is not null) Assert.True(await opening);
        Assert.False(controller.State.ColorGradeTool.IsBusy); Assert.False(controller.State.ColorGradeTool.ReferenceImportPending);
        if (action == "replace")
        {
            Assert.Equal("new.png", controller.State.ColorGradeTool.Reference.DisplayName); Assert.Equal("new.png", controller.State.ColorGradeTool.Draft.ReferenceProfile!.SourceName);
            Assert.True(urls.IsActive(controller.State.ColorGradeTool.Reference.PreviewUrl)); Assert.Equal(1, urls.ActiveOwnerCountByPrefix("workspace:color-reference:"));
            Assert.Equal(1, urls.PublishCountByPrefix("workspace:color-reference:"));
        }
        else
        {
            Assert.Null(controller.State.ColorGradeTool.Reference.PreviewUrl); Assert.Null(controller.State.ColorGradeTool.Draft.ReferenceProfile);
            Assert.Equal(0, urls.PublishCountByPrefix("workspace:color-reference:"));
            if (action == "edit") Assert.Equal(1.5f, controller.State.ColorGradeTool.Draft.Grade.Exposure);
            if (action == "close") { Assert.Equal("next", controller.State.SessionId); Assert.False(controller.State.HasTransientEdits); }
        }
        Assert.Equal(0, controller.State.HistoryCursor); await controller.CloseAsync(); Assert.Equal(0, urls.ActiveLeaseCount);
    }

    [Fact]
    public async Task CanceledColorDraft_DoesNotChangeDraftOrBeginPreview()
    {
        var controller = CreateController(new RecordingSessionStore(new WMWorkspaceSession { Id = "cancel-color", Mode = WMWorkspaceMode.ColorGrade }));
        Assert.True(await controller.OpenAsync("cancel-color")); var before = controller.State;
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => controller.UpdateColorDraftAsync(new WMColorRecipe { Name = "late" }, cancellation.Token));
        Assert.Same(before, controller.State); await controller.CloseAsync();
    }

    [Fact]
    public async Task ReferencePublication_KeepsDisplayedLeaseUntilReplacementAndReleasesOnlyStaleCandidate()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]); var urls = new GatedReferenceRegistry();
        var controller = new WMWorkspaceController(new RecordingSessionStore(Session("publication", "media") with { Mode = WMWorkspaceMode.ColorGrade }),
            new StrictlyIncreasingRenderCoordinator(previewPath), urls, CreatePreviewService(), null!, null!, colorReferenceService: new ImmediateReferenceService(previewPath));
        await controller.OpenAsync("publication");
        await using var firstSource = new WMPhotoImportSource("first.png", _ => Task.FromResult<Stream>(new MemoryStream([1])));
        await using var secondSource = new WMPhotoImportSource("second.png", _ => Task.FromResult<Stream>(new MemoryStream([2])));
        await using var thirdSource = new WMPhotoImportSource("third.png", _ => Task.FromResult<Stream>(new MemoryStream([3])));
        await controller.ImportColorReferenceDraftAsync(firstSource); var original = controller.State.ColorGradeTool.Reference.PreviewUrl;
        urls.HoldNext = true; var second = controller.ImportColorReferenceDraftAsync(secondSource); await urls.Entered.Task;
        Assert.Equal(original, controller.State.ColorGradeTool.Reference.PreviewUrl); Assert.True(urls.Inner.IsActive(original));
        await controller.ImportColorReferenceDraftAsync(thirdSource); var latest = controller.State.ColorGradeTool.Reference.PreviewUrl;
        Assert.NotEqual(original, latest); Assert.False(urls.Inner.IsActive(original)); Assert.True(urls.Inner.IsActive(latest));
        urls.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        Assert.Equal(latest, controller.State.ColorGradeTool.Reference.PreviewUrl); Assert.True(urls.Inner.IsActive(latest)); Assert.Equal(1, urls.Inner.ActiveOwnerCountByPrefix("workspace:color-reference:"));
        Assert.Equal("third.png", controller.State.ColorGradeTool.Draft.ReferenceProfile!.SourceName); await controller.CloseAsync(); Assert.Equal(0, urls.ActiveLeaseCount);
    }

    [Fact]
    public async Task PresetSave_CloseCancelsAndDrainsIgnoringLibraryWithoutSelectingPresetInNextSession()
    {
        var library = new GatedPresetLibrary();
        var controller = new WMWorkspaceController(new MultiSessionStore(new WMWorkspaceSession { Id = "save", Mode = WMWorkspaceMode.ColorGrade }, new WMWorkspaceSession { Id = "next" }),
            new NoopRenderCoordinator(), new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!, colorPresetLibrary: library);
        await controller.OpenAsync("save"); var saving = controller.SaveColorPresetAsync("old preset"); await library.Entered.Task;
        var opening = controller.OpenAsync("next"); Assert.True(library.Token.IsCancellationRequested); Assert.False(opening.IsCompleted);
        library.Release.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => saving); Assert.True(await opening);
        Assert.Null(controller.State.ColorGradeTool.SelectedPresetId); Assert.Equal("next", controller.State.SessionId); await controller.CloseAsync();
    }

    [Fact]
    public async Task ClearReference_CloseDrainsReleaseAndRejectsCommitIntoNextSession()
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]); var urls = new GatedReleaseRegistry();
        var controller = new WMWorkspaceController(new MultiSessionStore(Session("clear", "media") with { Mode = WMWorkspaceMode.ColorGrade }, Session("next", "next-media")),
            new StrictlyIncreasingRenderCoordinator(previewPath), urls, CreatePreviewService(), null!, null!, colorReferenceService: new ImmediateReferenceService(previewPath));
        await controller.OpenAsync("clear"); await using var source = new WMPhotoImportSource("ref.png", _ => Task.FromResult<Stream>(new MemoryStream([1])));
        await controller.ImportColorReferenceDraftAsync(source); var clearing = controller.ClearColorReferenceAsync(); await urls.Entered.Task;
        var opening = controller.OpenAsync("next"); Assert.False(opening.IsCompleted); urls.Release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => clearing); Assert.True(await opening);
        Assert.Equal("next", controller.State.SessionId); Assert.False(controller.State.HasTransientEdits); Assert.Equal(0, controller.State.HistoryCursor); Assert.Null(controller.State.ColorGradeTool.Draft.ReferenceProfile);
        await controller.CloseAsync(); Assert.Equal(0, urls.ActiveLeaseCount);
    }

    private sealed class GatedReleaseRegistry : IWMObjectUrlRegistry
    {
        private readonly TrackingOwnerObjectUrlRegistry inner = new();
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ActiveLeaseCount => inner.ActiveLeaseCount;
        public ValueTask<WMObjectUrlLease?> PublishAsync(string ownerKey, long ownerVersion, Stream content, string mimeType, CancellationToken cancellationToken = default) => inner.PublishAsync(ownerKey, ownerVersion, content, mimeType, cancellationToken);
        public async ValueTask ReleaseAsync(WMObjectUrlLease lease) { if (lease.OwnerKey.StartsWith("workspace:color-reference:")) { Entered.TrySetResult(); await Release.Task; } await inner.ReleaseAsync(lease); }
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private sealed class ImmediateReferenceService(string path) : IWMColorReferenceService
    {
        public Task<WMColorReferenceImport> ImportAsync(string sessionId, IWMPhotoImportSource source, CancellationToken cancellationToken = default) =>
            Task.FromResult(new WMColorReferenceImport(source.DisplayName, path, new() { SourceName = source.DisplayName }));
    }
    private sealed class GatedReferenceRegistry : IWMObjectUrlRegistry
    {
        public TrackingOwnerObjectUrlRegistry Inner { get; } = new(); public bool HoldNext;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ActiveLeaseCount => Inner.ActiveLeaseCount;
        public async ValueTask<WMObjectUrlLease?> PublishAsync(string ownerKey, long ownerVersion, Stream content, string mimeType, CancellationToken cancellationToken = default)
        {
            var lease = await Inner.PublishAsync(ownerKey, ownerVersion, content, mimeType, CancellationToken.None);
            if (ownerKey.StartsWith("workspace:color-reference:") && HoldNext) { HoldNext = false; Entered.TrySetResult(); await Release.Task; }
            return lease;
        }
        public ValueTask ReleaseAsync(WMObjectUrlLease lease) => Inner.ReleaseAsync(lease);
        public ValueTask DisposeAsync() => Inner.DisposeAsync();
    }
    private sealed class GatedPresetLibrary : IWMColorPresetLibrary
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously); public CancellationToken Token;
        public IReadOnlyList<WMColorRecipe> Load() => [];
        public async Task SaveAsync(WMColorRecipe recipe, string? referenceImagePath, CancellationToken cancellationToken = default) { Token = cancellationToken; Entered.TrySetResult(); await Release.Task; }
        public bool Delete(string id) => false;
        public string? GetReferenceThumbnailPath(WMColorRecipe recipe) => null;
    }

    private sealed class GatedReferenceService(string path) : IWMColorReferenceService
    {
        public List<(CancellationToken Token, TaskCompletionSource Release)> Requests { get; } = [];
        public async Task<WMColorReferenceImport> ImportAsync(string sessionId, IWMPhotoImportSource source, CancellationToken cancellationToken = default)
        {
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); Requests.Add((cancellationToken, release));
            await release.Task; // Deliberately ignore cancellation, as some platform decoders do.
            return new(source.DisplayName, path, new WMColorReferenceProfile { SourceName = source.DisplayName });
        }
    }

    [Theory]
    [InlineData("preview", true)]
    [InlineData("preview", false)]
    [InlineData("commit", true)]
    [InlineData("commit", false)]
    [InlineData("discard", true)]
    [InlineData("discard", false)]
    public async Task TemplateCommands_RejectOldGenerationOrMediaBeforeChangingAnyState(string command, bool reopen)
    {
        await File.WriteAllBytesAsync(previewPath, [1, 2, 3]);
        var controller = new WMWorkspaceController(new MultiSessionStore(SessionWithTwoMedia("owned")), new StrictlyIncreasingRenderCoordinator(previewPath), new NoopObjectUrlRegistry(), CreatePreviewService(), null!, null!);
        await controller.OpenAsync("owned"); var generation = controller.State.SessionGeneration; var mediaId = controller.State.CurrentMediaId;
        if (reopen) await controller.OpenAsync("owned"); else await controller.SelectMediaAsync("media-2");
        var before = controller.State;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => command switch
        {
            "preview" => controller.PreviewTemplateAsync(new(null, null), WMApplyScope.Current, default, generation, mediaId),
            "commit" => controller.CommitTemplateAsync(new(null, null), WMApplyScope.Current, default, generation, mediaId),
            _ => controller.DiscardTransientEditsAsync(default, generation, mediaId)
        });
        Assert.Same(before, controller.State); Assert.Equal(0, controller.State.HistoryCursor); await controller.CloseAsync();
    }

    private static WMWorkspaceController CreateController(RecordingSessionStore store)
    {
        var profiles = new TestExecutionProfileProvider();
        var previewService = CreatePreviewService(profiles);
        var scheduler = new WMProcessingScheduler();
        var colorProcessor = new WMColorGradeOperationProcessor(scheduler);
        var templateRenderer = new WMTemplateRenderer(new WatermarkHelper());
        var exportService = new WMFullResolutionRenderService(
            new WMFastJpegExportService(templateRenderer, colorProcessor, scheduler),
            profiles);
        return new WMWorkspaceController(
            store,
            new NoopRenderCoordinator(),
            new NoopObjectUrlRegistry(),
            previewService,
            exportService,
            null!);
    }

    private static WMWorkspacePreviewService CreatePreviewService(
        IWMExecutionProfileProvider? profiles = null)
    {
        var scheduler = new WMProcessingScheduler();
        var templateRenderer = new WMTemplateRenderer(new WatermarkHelper());
        return new WMWorkspacePreviewService(
            templateRenderer,
            new WMColorGradeOperationProcessor(scheduler),
            scheduler,
            profiles ?? new TestExecutionProfileProvider(),
            new WMWorkspacePerformanceCounters());
    }

    private WMWorkspaceSession Session(string id, string mediaId) => new()
    {
        Id = id,
        CurrentMediaId = mediaId,
        Media =
        [
            new WMWorkspaceMedia
            {
                Id = mediaId,
                DisplayName = $"{mediaId}.jpg",
                OriginalReference = previewPath,
                Artifact = new WMImageArtifact
                {
                    Id = mediaId,
                    FilePath = previewPath,
                    PreviewPath = previewPath,
                    ContentHash = mediaId,
                    Width = 10,
                    Height = 10
                }
            }
        ]
    };

    private WMWorkspaceSession SessionWithTwoMedia(string id)
    {
        var first = Session(id, "media-1");
        var second = first.Media[0] with
        {
            Id = "media-2",
            DisplayName = "media-2.jpg",
            Artifact = first.Media[0].Artifact with { Id = "artifact-2", ContentHash = "media-2" }
        };
        return first with
        {
            Media = [first.Media[0], second],
            SelectedMediaIds = ["media-1", "media-2"]
        };
    }

    private static WMWorkspaceSession SessionForPaths(string id, string firstPath, string secondPath)
    {
        WMWorkspaceMedia Media(string mediaId, string artifactId, string path) => new()
        {
            Id = mediaId,
            DisplayName = $"{mediaId}.png",
            OriginalReference = path,
            Artifact = new WMImageArtifact
            {
                Id = artifactId,
                FilePath = path,
                PreviewPath = path,
                ContentHash = artifactId,
                Width = 32,
                Height = 24
            }
        };
        return new WMWorkspaceSession
        {
            Id = id,
            Media = [Media("media-1", "artifact-1", firstPath), Media("media-2", "artifact-2", secondPath)],
            SelectedMediaIds = ["media-1", "media-2"],
            CurrentMediaId = "media-1"
        };
    }

    private static void WriteImage(string path, SKColor color)
    {
        using var bitmap = new SKBitmap(32, 24);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    public void Dispose()
    {
        try { File.Delete(previewPath); } catch { }
        foreach (var directory in templateDirectories)
            try { if (Directory.Exists(directory)) Directory.Delete(directory, true); } catch { }
    }

    private void CreateTemplate(string id)
    {
        var directory = Path.Combine(Global.AppPath.TemplatesFolder, id);
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, "config.json"),
            Global.CanvasSerialize(new WMCanvas { ID = id, Name = id }));
        templateDirectories.Add(directory);
    }

    private static WMColorRecipe Clone(WMColorRecipe recipe) =>
        System.Text.Json.JsonSerializer.Deserialize<WMColorRecipe>(
            System.Text.Json.JsonSerializer.Serialize(recipe))!;

    private sealed class RecordingSessionStore(WMWorkspaceSession opened) : IWMWorkspaceSessionStore
    {
        public WMWorkspaceSession? Saved { get; private set; }

        public IDisposable AcquireLease(string sessionId) => NoopLease.Instance;
        public string GetSessionDirectory(string sessionId) => Path.GetTempPath();

        public Task<string> CreateAsync(WMWorkspaceCreateRequest request, CancellationToken token = default) =>
            throw new NotSupportedException();
        public Task<string> CreateAsync(
            WMWorkspaceMode mode,
            IReadOnlyList<IWMPhotoImportSource> sources,
            string? templateId = null,
            CancellationToken token = default,
            string? returnPath = null) => throw new NotSupportedException();

        public Task<WMWorkspaceOpenResult> OpenAsync(string sessionId, CancellationToken token = default) =>
            Task.FromResult(WMWorkspaceOpenResult.Opened(opened));
        public Task<WMWorkspaceOpenResult> RecoverAsync(
            string sessionId,
            WMWorkspaceRecoveryAction action,
            IReadOnlyList<string> affectedIds,
            CancellationToken token = default) => OpenAsync(sessionId, token);

        public Task SaveAsync(WMWorkspaceSession session, CancellationToken token = default)
        {
            Saved = session;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string sessionId) => Task.CompletedTask;
        public Task<IReadOnlyList<WMWorkspaceSession>> ListRecentAsync(int take = 5, CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<WMWorkspaceSession>>([]);
        public Task CleanupExpiredAsync(CancellationToken token = default) => Task.CompletedTask;
    }

    private sealed class MultiSessionStore(params WMWorkspaceSession[] initial) : IWMWorkspaceSessionStore
    {
        private readonly Dictionary<string, WMWorkspaceSession> sessions =
            initial.ToDictionary(session => session.Id, StringComparer.Ordinal);

        public IDisposable AcquireLease(string sessionId) => NoopLease.Instance;
        public string GetSessionDirectory(string sessionId) => Path.GetTempPath();

        public Task<string> CreateAsync(WMWorkspaceCreateRequest request, CancellationToken token = default) =>
            throw new NotSupportedException();
        public Task<string> CreateAsync(
            WMWorkspaceMode mode,
            IReadOnlyList<IWMPhotoImportSource> sources,
            string? templateId = null,
            CancellationToken token = default,
            string? returnPath = null) => throw new NotSupportedException();

        public Task<WMWorkspaceOpenResult> OpenAsync(string sessionId, CancellationToken token = default)
        {
            var value = sessions.GetValueOrDefault(sessionId);
            return Task.FromResult(value is null
                ? new WMWorkspaceOpenResult(WMWorkspaceOpenStatus.Missing, null, [])
                : WMWorkspaceOpenResult.Opened(value));
        }
        public Task<WMWorkspaceOpenResult> RecoverAsync(
            string sessionId,
            WMWorkspaceRecoveryAction action,
            IReadOnlyList<string> affectedIds,
            CancellationToken token = default) => OpenAsync(sessionId, token);

        public Task SaveAsync(WMWorkspaceSession session, CancellationToken token = default)
        {
            sessions[session.Id] = session;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string sessionId)
        {
            sessions.Remove(sessionId);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<WMWorkspaceSession>> ListRecentAsync(
            int take = 5,
            CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<WMWorkspaceSession>>(sessions.Values.Take(take).ToArray());

        public Task CleanupExpiredAsync(CancellationToken token = default) => Task.CompletedTask;
    }

    private sealed class StrictlyIncreasingRenderCoordinator(
        string previewPath,
        bool includeTemplateLayout = false)
        : IWMWorkspaceRenderCoordinator
    {
        private long currentVersion;
        private WMWorkspacePreview? current;

        public event Action<WMWorkspacePreview>? PreviewPublished;
        public List<long> RequestedVersions { get; } = [];

        public WMWorkspacePreviewTicket QueuePreview(
            WMWorkspaceRenderRequest request,
            CancellationToken token = default)
        {
            RequestedVersions.Add(request.Version);
            if (request.Version <= currentVersion)
                throw new ArgumentOutOfRangeException(nameof(request), "预览版本必须递增。");
            currentVersion = request.Version;
            current = new WMWorkspacePreview(
                request.Version,
                request.Fingerprint,
                previewPath,
                "image/jpeg",
                10,
                10,
                TemplateLayout: includeTemplateLayout
                    ? new WMTemplateLayoutSnapshot(
                        10,
                        10,
                        new WMDesignViewport(0, 0, 10, 10),
                        [])
                    : null);
            PreviewPublished?.Invoke(current);
            var completion = Task.FromResult(current);
            return new WMWorkspacePreviewTicket(
                request.SessionId, request.Epoch, request.Version, request.Fingerprint, completion);
        }

        public Task<WMWorkspacePreview> FlushAsync(
            WMWorkspacePreviewTicket ticket,
            CancellationToken token = default) => ticket.Completion.WaitAsync(token);

        public void CancelPreview() { }
    }

    private sealed class BlockingSecondRenderCoordinator(string previewPath)
        : IWMWorkspaceRenderCoordinator
    {
        private readonly TaskCompletionSource<bool> secondPreviewQueued =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<WMWorkspacePreview> secondPreviewCompletion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private WMWorkspacePreview? pendingSecondPreview;
        private int requestCount;

        public event Action<WMWorkspacePreview>? PreviewPublished;
        public Task SecondPreviewQueued => secondPreviewQueued.Task;

        public WMWorkspacePreviewTicket QueuePreview(
            WMWorkspaceRenderRequest request,
            CancellationToken token = default)
        {
            var index = Interlocked.Increment(ref requestCount);
            var preview = new WMWorkspacePreview(
                request.Version,
                request.Fingerprint,
                previewPath,
                "image/jpeg",
                index == 1 ? 10 : 20,
                10,
                TemplateLayout: new WMTemplateLayoutSnapshot(
                    index == 1 ? 10 : 20,
                    10,
                    new WMDesignViewport(0, 0, index == 1 ? 10 : 20, 10),
                    []));
            Task<WMWorkspacePreview> completion;
            if (index == 2)
            {
                pendingSecondPreview = preview;
                secondPreviewQueued.TrySetResult(true);
                completion = secondPreviewCompletion.Task;
            }
            else
            {
                PreviewPublished?.Invoke(preview);
                completion = Task.FromResult(preview);
            }
            return new WMWorkspacePreviewTicket(
                request.SessionId,
                request.Epoch,
                request.Version,
                request.Fingerprint,
                completion);
        }

        public Task<WMWorkspacePreview> FlushAsync(
            WMWorkspacePreviewTicket ticket,
            CancellationToken token = default) => ticket.Completion.WaitAsync(token);

        public void ReleaseSecondPreview()
        {
            var preview = pendingSecondPreview
                          ?? throw new InvalidOperationException("第二次预览尚未排队。");
            PreviewPublished?.Invoke(preview);
            secondPreviewCompletion.TrySetResult(preview);
        }

        public void CancelPreview() { }
    }

    private sealed class RecordingRenderPlanCompiler : IWMRenderPlanCompiler
    {
        private readonly WMRenderPlanCompiler inner = new();

        public List<WMCompiledRenderPlan> Plans { get; } = [];

        public async Task<WMCompiledRenderPlan> CompileAsync(
            WMWorkspaceSession session,
            string mediaId,
            WMRenderTarget target,
            CancellationToken token)
        {
            var plan = await inner.CompileAsync(session, mediaId, target, token);
            Plans.Add(plan);
            return plan;
        }
    }

    private sealed class NoopRenderCoordinator : IWMWorkspaceRenderCoordinator
    {
        public event Action<WMWorkspacePreview>? PreviewPublished
        {
            add { }
            remove { }
        }
        public WMWorkspacePreviewTicket QueuePreview(WMWorkspaceRenderRequest request, CancellationToken token = default) =>
            throw new InvalidOperationException("The test session has no media and must not queue a preview.");
        public Task<WMWorkspacePreview> FlushAsync(WMWorkspacePreviewTicket ticket, CancellationToken token = default) =>
            throw new NotSupportedException();
        public void CancelPreview() { }
    }

    private sealed class RecordingDerivedProcessor(string outputPath, Func<CancellationToken, Task>? beforeReturn = null) : IWMDerivedMediaProcessor
    {
        public string ArtifactId { get; } = "derived-artifact";

        public async Task<WMDerivedMediaOutput> ExecuteAsync(
            WMDerivedMediaRequest request,
            IReadOnlyList<WMImageArtifact> inputs,
            string sessionDirectory,
            CancellationToken cancellationToken = default)
        {
            if (beforeReturn is not null) await beforeReturn(cancellationToken);
            var operation = WMImageOperation.Create(
                WMImageOperationKind.Collage,
                inputs.Select(item => item.Id),
                [ArtifactId],
                request.Collage);
            var artifact = new WMImageArtifact
            {
                Id = ArtifactId,
                FilePath = outputPath,
                PreviewPath = outputPath,
                ParentArtifactIds = inputs.Select(item => item.Id).ToArray(),
                SourceOperation = WMImageOperationKind.Collage,
                OperationId = operation.Id
            };
            return new WMDerivedMediaOutput(artifact, operation, "拼图.png");
        }
    }

    private sealed class ControlledColorPipelineCompiler : IWMColorPipelineCompiler
    {
        public sealed record Call(CancellationToken Token)
        { public TaskCompletionSource<WMColorPipelineProgram> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously); }
        public List<Call> Calls { get; } = [];
        public Task<WMColorPipelineProgram> CompileAsync(WMImageArtifact target, WMColorRecipe recipe, CancellationToken token)
        { var call = new Call(token); Calls.Add(call); return call.Result.Task; }
        public static WMColorPipelineProgram Program(string key) => new(WMColorPipelineVersion.Current, key,
            new("#version 300 es\nprecision highp float;out vec4 result;void main(){result=vec4(0);}", "test", [], []));
    }

    private sealed class ImmediateColorPipelineCompiler : IWMColorPipelineCompiler
    {
        private int count;
        public int Count => count;

        public Task<WMColorPipelineProgram> CompileAsync(
            WMImageArtifact target,
            WMColorRecipe recipe,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var current = Interlocked.Increment(ref count);
            return Task.FromResult(new WMColorPipelineProgram(
                WMColorPipelineVersion.Current,
                $"program-{current - 1}",
                new WMColorGpuProgram(
                    "#version 300 es\nprecision highp float; out vec4 wm_result; void main(){wm_result=vec4(0.0);}",
                    "test-identity",
                    [],
                    [])));
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var timeout = DateTime.UtcNow.AddSeconds(3);
        while (!condition())
        {
            if (DateTime.UtcNow >= timeout) throw new TimeoutException("等待控制器状态超时。");
            await Task.Delay(10);
        }
    }

    private sealed class NoopObjectUrlRegistry : IWMObjectUrlRegistry
    {
        private long generation;
        public int ActiveLeaseCount { get; private set; }

        public ValueTask<WMObjectUrlLease?> PublishAsync(
            string ownerKey,
            long ownerVersion,
            Stream content,
            string mimeType,
            CancellationToken cancellationToken = default)
        {
            ActiveLeaseCount = 1;
            var next = Interlocked.Increment(ref generation);
            return ValueTask.FromResult<WMObjectUrlLease?>(
                new WMObjectUrlLease(ownerKey, ownerVersion, $"blob:{next}", next));
        }

        public ValueTask ReleaseAsync(WMObjectUrlLease lease)
        {
            ActiveLeaseCount = 0;
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            ActiveLeaseCount = 0;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class BlockingOriginalObjectUrlRegistry : IWMObjectUrlRegistry
    {
        private readonly object gate = new();
        private readonly Dictionary<string, WMObjectUrlLease> leases = new(StringComparer.Ordinal);
        private long generation;
        private int originalPublishCount;
        public int OriginalPublishCount => Volatile.Read(ref originalPublishCount);

        public TaskCompletionSource OriginalPublishStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllowOriginalPublish { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ActiveLeaseCount
        {
            get { lock (gate) return leases.Count; }
        }

        public async ValueTask<WMObjectUrlLease?> PublishAsync(
            string ownerKey,
            long ownerVersion,
            Stream content,
            string mimeType,
            CancellationToken cancellationToken = default)
        {
            if (ownerKey.StartsWith("workspace:original:", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref originalPublishCount);
                OriginalPublishStarted.TrySetResult();
                // Deliberately do not observe cancellation: CloseAsync must own
                // and await every publication, not merely request cancellation.
                await AllowOriginalPublish.Task;
            }

            var next = Interlocked.Increment(ref generation);
            var lease = new WMObjectUrlLease(ownerKey, ownerVersion, $"blob:{next}", next);
            lock (gate) leases[ownerKey] = lease;
            return lease;
        }

        public ValueTask ReleaseAsync(WMObjectUrlLease lease)
        {
            lock (gate)
            {
                if (leases.TryGetValue(lease.OwnerKey, out var current) && current == lease)
                    leases.Remove(lease.OwnerKey);
            }
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            lock (gate) leases.Clear();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class TrackingOwnerObjectUrlRegistry : IWMObjectUrlRegistry
    {
        private readonly object gate = new();
        private readonly Dictionary<string, WMObjectUrlLease> leases = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> publishCounts = new(StringComparer.Ordinal);
        private long generation;

        public int ActiveLeaseCount
        {
            get { lock (gate) return leases.Count; }
        }

        public int PublishCount(string ownerKey)
        {
            lock (gate) return publishCounts.GetValueOrDefault(ownerKey);
        }

        public int PublishCountByPrefix(string ownerPrefix)
        {
            lock (gate)
                return publishCounts
                    .Where(pair => pair.Key.StartsWith(ownerPrefix, StringComparison.Ordinal))
                    .Sum(pair => pair.Value);
        }

        public int ActiveOwnerCountByPrefix(string ownerPrefix)
        {
            lock (gate)
                return leases.Keys.Count(key => key.StartsWith(ownerPrefix, StringComparison.Ordinal));
        }

        public bool IsActive(string? url)
        {
            lock (gate)
                return url is not null && leases.Values.Any(lease => lease.Url == url);
        }

        public ValueTask<WMObjectUrlLease?> PublishAsync(
            string ownerKey,
            long ownerVersion,
            Stream content,
            string mimeType,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var next = Interlocked.Increment(ref generation);
            var lease = new WMObjectUrlLease(ownerKey, ownerVersion, $"blob:{next}", next);
            lock (gate)
            {
                leases[ownerKey] = lease;
                publishCounts[ownerKey] = publishCounts.GetValueOrDefault(ownerKey) + 1;
            }
            return ValueTask.FromResult<WMObjectUrlLease?>(lease);
        }

        public ValueTask ReleaseAsync(WMObjectUrlLease lease)
        {
            lock (gate)
            {
                if (leases.TryGetValue(lease.OwnerKey, out var current) && current == lease)
                    leases.Remove(lease.OwnerKey);
            }
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            lock (gate) leases.Clear();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FailingSecondExportSink : IWMExportSink
    {
        public List<string?> DestinationDirectories { get; } = [];

        public Task<string> SaveAsync(
            string renderedPath,
            string suggestedFileName,
            WMExportFormat format,
            WMExportDestinationKind destination,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (suggestedFileName.StartsWith("media-2", StringComparison.Ordinal))
                throw new IOException("模拟保存失败");
            return Task.FromResult($"saved:{suggestedFileName}");
        }

        public Task<string> SaveAsync(
            string renderedPath,
            string suggestedFileName,
            WMExportFormat format,
            WMExportDestinationKind destination,
            string? destinationDirectory,
            CancellationToken cancellationToken = default)
        {
            DestinationDirectories.Add(destinationDirectory);
            return SaveAsync(renderedPath, suggestedFileName, format, destination, cancellationToken);
        }
    }

    private sealed class TrackingArtifactCache : IWMArtifactCache
    {
        private int activeLeaseCount;
        public int AcquireCount { get; private set; }
        public int ActiveLeaseCount => Volatile.Read(ref activeLeaseCount);

        public Task<WMArtifactCacheEntry?> TryGetAsync(
            string sessionDirectory,
            string fingerprint,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<WMArtifactCacheEntry?>(null);

        public Task<WMArtifactCacheEntry> CommitAsync(
            string sessionDirectory,
            string fingerprint,
            string filePath,
            long budgetBytes,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IDisposable AcquireLease(string sessionDirectory, string fingerprint)
        {
            AcquireCount++;
            Interlocked.Increment(ref activeLeaseCount);
            return new CallbackLease(() => Interlocked.Decrement(ref activeLeaseCount));
        }

        public Task TrimAsync(
            string sessionDirectory,
            long budgetBytes,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class CallbackLease(Action release) : IDisposable
    {
        private Action? callback = release;

        public void Dispose() => Interlocked.Exchange(ref callback, null)?.Invoke();
    }

    private sealed class NoopLease : IDisposable
    {
        public static readonly NoopLease Instance = new();
        public void Dispose() { }
    }

    private sealed class TestExecutionProfileProvider : IWMExecutionProfileProvider
    {
        public WMOperationExecutionOptions GetInteractiveProfile() => new()
        {
            MaxConcurrentImages = 1,
            MaxPixelWorkers = 1,
            PreviewMaxEdge = 1600
        };

        public WMImagingCapabilities GetImagingCapabilities() => WMImagingCapabilities.MobileDisabled;
    }

    private sealed class AvailableImagingCapabilityProvider : IWMImagingCapabilityProvider
    {
        public WMImagingCapabilities Current { get; } = WMImagingCapabilities.DesktopManaged;

        public WMImagingCapabilityStatus Probe(
            WMImagingFeature feature,
            long requiredDiskBytes = 0) => new(
                feature,
                true,
                true,
                true,
                long.MaxValue,
                long.MaxValue,
                null);
    }

    private sealed class RecordingStackEngine : IWMImageStackEngine
    {
        public List<WMImageArtifact> Outputs { get; } = [];
        public List<WMMultiFrameStackSettings> Settings { get; } = [];

        public Task<WMOperationResult> ExecuteAsync(
            WMOperationRequest request,
            WMMultiFrameStackSettings settings,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Settings.Add(settings);
            Directory.CreateDirectory(request.WorkingDirectory);
            var outputId = $"stack-output-{Outputs.Count + 1}";
            var outputPath = Path.Combine(request.WorkingDirectory, outputId + ".png");
            WriteImage(outputPath, SKColors.SteelBlue);
            var operation = WMImageOperation.Create(
                WMImageOperationKind.MultiFrameStack,
                request.Inputs.Select(item => item.Id),
                Array.Empty<string>(),
                settings);
            var output = new WMImageArtifact
            {
                Id = outputId,
                FilePath = outputPath,
                ContentHash = outputId,
                HighPrecision = new() { FilePath = Path.ChangeExtension(outputPath, ".wm16") },
                ParentArtifactIds = request.Inputs.Select(item => item.Id).ToArray(),
                SourceOperation = WMImageOperationKind.MultiFrameStack,
                OperationId = operation.Id,
                Width = 32,
                Height = 24
            };
            File.WriteAllBytes(output.HighPrecision.FilePath, [1]);
            operation = operation with { OutputArtifactIds = [output.Id] };
            Outputs.Add(output);
            return Task.FromResult(new WMOperationResult([output], operation));
        }
    }

    private sealed class LateProgressStackEngine : IWMImageStackEngine
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IProgress<WMOperationProgress>? Progress { get; private set; }
        public async Task<WMOperationResult> ExecuteAsync(WMOperationRequest request, WMMultiFrameStackSettings settings, CancellationToken token = default)
        {
            Progress = request.Progress; Entered.TrySetResult(); await Release.Task;
            // Native work may finish despite cancellation. The controller must reject this output itself.
            return await new RecordingStackEngine().ExecuteAsync(request, settings, CancellationToken.None);
        }
    }

    private sealed class LatestWinsStackEngine : IWMImageStackEngine
    {
        private int callCount;
        private int canceledCount;

        public int CallCount => Volatile.Read(ref callCount);
        public int CanceledCount => Volatile.Read(ref canceledCount);
        public TaskCompletionSource FirstStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<WMOperationResult> ExecuteAsync(
            WMOperationRequest request,
            WMMultiFrameStackSettings settings,
            CancellationToken cancellationToken = default)
        {
            var call = Interlocked.Increment(ref callCount);
            if (call == 1)
            {
                FirstStarted.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref canceledCount);
                    throw;
                }
            }

            Directory.CreateDirectory(request.WorkingDirectory);
            var outputPath = Path.Combine(request.WorkingDirectory, $"preview-output-{call}.png");
            WriteImage(outputPath, SKColors.SteelBlue);
            var output = new WMImageArtifact
            {
                Id = $"preview-output-{call}",
                FilePath = outputPath,
                ContentHash = $"preview-output-{call}",
                Width = 32,
                Height = 24
            };
            var operation = WMImageOperation.Create(
                WMImageOperationKind.MultiFrameStack,
                request.Inputs.Select(item => item.Id),
                [output.Id],
                settings);
            return new WMOperationResult([output], operation);
        }
    }
}
