using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class NativeRecoveryTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-native-recovery", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task StaleRecoveryCannotDiscardAnotherBrokenSessionWithTheSameActions()
    {
        await using var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions"));
        var first = await OpenBrokenAsync();
        var previous = host.Controller.State.Recovery!;
        var second = await OpenBrokenAsync();
        var current = host.Controller.State.Recovery!;
        Assert.Equal(previous.Status, current.Status);
        var request = Request(host, WMWorkspaceRecoveryAction.DiscardSession);
        Assert.Empty(request.AffectedIds);
        Assert.Null(await host.RecoverIfCurrentAsync(request, previous));
        Assert.Same(current, host.Controller.State.Recovery);
        Assert.Equal(second, host.Controller.State.SessionId);
        Assert.NotNull(await ((WMWorkspaceSessionStore)host.Sessions).ReadRawManifestJsonForTestingAsync(first));
        Assert.NotNull(await ((WMWorkspaceSessionStore)host.Sessions).ReadRawManifestJsonForTestingAsync(second));

        async Task<string> OpenBrokenAsync()
        {
            var id = await host.CreateAsync();
            await ((WMWorkspaceSessionStore)host.Sessions).CorruptManifestForTestingAsync(id, "{broken", clearBackup: true);
            Assert.False(await host.OpenAsync(id));
            return id;
        }
    }

    [AvaloniaFact]
    public void RecoveryActionsIgnoreDisabledAndReplacedButtonsWithIdenticalAffectedIds()
    {
        var card = new WorkspaceRecoveryControls(desktopStyle: true);
        var window = new Window { Content = card };
        var messages = new List<WMWorkspaceRecoveryRequest>();
        card.RecoveryRequested += messages.Add;
        var issue = new WMWorkspaceRecoveryIssue(WMWorkspaceOpenStatus.MissingMedia, "缺少素材。", ["PHOTO"],
            [WMWorkspaceRecoveryAction.RemoveAffectedMedia]);
        var first = new WMWorkspaceOpenResult(issue.Status, null, [issue]);
        var replacement = first with { Issues = [issue with { Message = "另一会话缺少同名素材。" }] };
        try
        {
            card.Present(first, false);
            window.Show();
            window.UpdateLayout();
            var stale = Button(card, "移除缺失素材并继续");
            card.Present(first, true);
            Click(stale);
            Assert.Empty(messages);
            card.Present(replacement, false);
            window.UpdateLayout();
            Click(stale);
            Assert.Empty(messages);
            Click(Button(card, "移除缺失素材并继续"));
            var request = Assert.Single(messages);
            Assert.Equal(WMWorkspaceRecoveryAction.RemoveAffectedMedia, request.Action);
            Assert.Equal(new[] { "PHOTO" }, request.AffectedIds);
        }
        finally { window.Close(); }
    }

    [Fact]
    public async Task MissingMedia_IsListedAndRecoveredWithoutRestoringBrokenMediaThroughUndo()
    {
        await using var host = await HostAsync(); var id = host.Controller.State.SessionId!;
        var missing = host.Controller.State.Media[0]; File.Delete(missing.Artifact.FilePath);
        Assert.False(await host.OpenAsync(id)); Assert.Equal(WMWorkspaceOpenStatus.MissingMedia, host.Controller.State.Recovery!.Status);
        var recent = Assert.Single(await host.Sessions.ListRecentEntriesAsync()); Assert.Equal(id, recent.Id); Assert.True(recent.RequiresRecovery);
        Assert.Equal(WMWorkspaceOpenStatus.MissingMedia, recent.Status);
        var request = Request(host, WMWorkspaceRecoveryAction.RemoveAffectedMedia);
        Assert.True(await host.RecoverAsync(request)); Assert.Null(host.Controller.State.Recovery);
        Assert.Single(host.Controller.State.Media); Assert.DoesNotContain(host.Controller.State.Media, media => media.Id == missing.Id);
        await host.Controller.UndoAsync(); await host.Controller.RedoAsync();
        Assert.DoesNotContain(host.Controller.State.Media, media => media.Id == missing.Id);
        Assert.True(await host.OpenAsync(id)); Assert.Single(host.Controller.State.Media);
        Assert.True(File.Exists(Path.Combine(root, "red.png")));
        Assert.Contains(await host.Traces.ReadLatestLogsAsync(), log => log.EventName == "workspace-open-recovery-required");
    }

    private static WMCanvas RecoveryCanvas(string id, string background) => new()
    {
        ID = id, Name = id, BackgroundColor = background, LayoutSchemaVersion = 2,
        CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 240, ReferenceHeight = 180 },
        ImageProperties = new() { Show = false }
    };

    [AvaloniaFact]
    public async Task WorkbenchMediaRecovery_RestoresTheSurvivingPhotoWithItsWatermark()
    {
        var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "sessions"), libraryRoot: Path.Combine(root, "library"));
        var host = WorkbenchHost(window);
        var controller = host.Controller;
        window.Show();
        try
        {
            await WaitAsync(() => WorkbenchInitialized(window));
            await controller.ImportMediaAsync([Photo("red.png", SKColors.Coral), Photo("blue.png", SKColors.RoyalBlue)]);
            var media = controller.State.Media.ToArray();
            var id = controller.State.SessionId!;
            await controller.SelectMediaAsync(media[1].Id);
            var watermark = WMWorkspaceTemplateEdit.FromCanvas(RecoveryCanvas("RECOVERY-WATERMARK", "#FF406080"));
            await controller.CommitTemplateAsync(watermark, WMApplyScope.Current);
            var applied = PreviewBytes();
            var stages = host.Metrics.Snapshot().Calls;

            File.Delete(media[0].Artifact.FilePath);
            Assert.False(await host.OpenAsync(id));
            var card = Assert.Single(window.GetVisualDescendants().OfType<WorkspaceRecoveryControls>());
            await WaitAsync(() => card.IsEffectivelyVisible && card.GetVisualDescendants().OfType<Button>().Any(button =>
                button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "移除缺失素材并继续"));
            Click(Button(card, "移除缺失素材并继续"));
            await WaitAsync(() => controller.State.Recovery is null && controller.State.Activity == WMWorkspaceActivity.PreviewReady);

            var recovered = controller.State;
            Assert.Equal(id, recovered.SessionId);
            Assert.Equal(media[1].Id, Assert.Single(recovered.Media).Id);
            Assert.Equal(media[1].Id, recovered.CurrentMediaId);
            Assert.Empty(recovered.History);
            Assert.Equal("RECOVERY-WATERMARK", recovered.TemplateId);
            Assert.Equal(applied, PreviewBytes());
            var persisted = (await host.Sessions.OpenAsync(id)).Session!;
            Assert.Equal(recovered.TemplateId, persisted.WatermarksByMediaId![media[1].Id].TemplateId);
            foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
                Assert.Equal(stages.GetValueOrDefault(stage), host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
            Assert.True(File.Exists(Path.Combine(root, "red.png")));
            Assert.True(File.Exists(Path.Combine(root, "blue.png")));
        }
        finally { window.Close(); await WaitAsync(() => !window.IsVisible); }

        byte[] PreviewBytes()
        {
            using var stream = host.Surfaces.OpenRead(controller.State.PreviewUrl!)!;
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingTemplateResources_RemoveTheEffectAndKeepSourceMedia(bool font)
    {
        await using var host = await HostAsync();
        var template = new WMCanvas { LayoutSchemaVersion = 2, ImageProperties = new WMImage { Show = true }, CanvasSizing = new WMCanvasSizing { Mode = WMCanvasSizingMode.FollowPrimary } };
        WMPosterAssetSlots.EnsurePrimary(template);
        if (font)
        {
            var path = Path.Combine(root, "font.ttf"); await File.WriteAllBytesAsync(path, [0, 1, 2, 3]);
            template.Children.Add(new WMText { FontFamily = path, FontSize = 2, Exifs = [new WMExifConfigInfo { Prefix = "Photo" }], Style = new WMStyle { Position = WMPosition.Absolute } });
        }
        else template.Children.Add(new WMLogo { Path = Path.Combine(root, "red.png"), Style = new WMStyle { Position = WMPosition.Absolute, Width = WMStyleLength.Percent(20) } });
        await host.Controller.CommitTemplateAsync(new(template.ID, Global.CanvasSerialize(template)), WMApplyScope.Selected);
        var snapshot = Global.ReadConfig(host.Controller.State.TemplateEdit!.CanvasJson!);
        var resource = font ? ((WMText)snapshot.Children[0]).FontFamily : ((WMLogo)snapshot.Children[0]).Path;
        File.Delete(resource!);
        var id = host.Controller.State.SessionId!; Assert.False(await host.OpenAsync(id));
        Assert.Equal(WMWorkspaceOpenStatus.MissingTemplateResource, host.Controller.State.Recovery!.Status);
        Assert.True(await host.RecoverAsync(Request(host, WMWorkspaceRecoveryAction.RemoveTemplateOperation)));
        Assert.Null(host.Controller.State.TemplateId); Assert.Equal(2, host.Controller.State.Media.Count);
        await host.Controller.UndoAsync(); await host.Controller.RedoAsync();
        Assert.Null(host.Controller.State.TemplateId); Assert.True(await host.OpenAsync(id));
    }
    [Fact]
    public async Task CorruptManifest_UsesTheExistingLastGoodBackupAndAcknowledgesRecovery()
    {
        await using var host = await HostAsync(); var id = host.Controller.State.SessionId!;
        await host.Controller.SetModeAsync(WMWorkspaceMode.MultiFrame);
        var sessionsStore = (WMWorkspaceSessionStore)host.Sessions;
        await sessionsStore.CorruptManifestForTestingAsync(id, "{broken");
        Assert.True(await host.OpenAsync(id));
        Assert.Contains(host.Controller.State.Recovery!.Issues, issue => issue.Status == WMWorkspaceOpenStatus.CorruptManifest);
        Assert.Equal(2, host.Controller.State.Media.Count);
        Assert.True(await host.RecoverAsync(Request(host, WMWorkspaceRecoveryAction.RestoreBackup)));
        Assert.Null(host.Controller.State.Recovery); Assert.NotNull(JsonNode.Parse((await sessionsStore.ReadRawManifestJsonForTestingAsync(id))!));
    }
    [Fact]
    public async Task FutureVersion_RemainsListedAndIsNeverModifiedOrDiscardedByOpening()
    {
        await using var host = await HostAsync(); var id = host.Controller.State.SessionId!;
        var sessionsStore = (WMWorkspaceSessionStore)host.Sessions;
        var json = JsonNode.Parse((await sessionsStore.ReadRawManifestJsonForTestingAsync(id))!)!; json["schemaVersion"] = WMWorkspaceSession.CurrentSchemaVersion + 1;
        var content = json.ToJsonString(); await sessionsStore.CorruptManifestForTestingAsync(id, content);
        Assert.False(await host.OpenAsync(id)); Assert.Equal(WMWorkspaceOpenStatus.UnsupportedVersion, host.Controller.State.Recovery!.Status);
        Assert.Empty(Assert.Single(host.Controller.State.Recovery.Issues).AvailableActions);
        var recent = Assert.Single(await host.Sessions.ListRecentEntriesAsync()); Assert.Equal(WMWorkspaceOpenStatus.UnsupportedVersion, recent.Status);
        Assert.Equal(content, await sessionsStore.ReadRawManifestJsonForTestingAsync(id));
        Directory.CreateDirectory(Path.Combine(root, "sessions", ".diagnostics"));
        Directory.SetCreationTimeUtc(Path.Combine(root, "sessions", ".diagnostics"), DateTime.UtcNow.AddDays(-2));
        await host.Sessions.CleanupExpiredAsync(); Assert.True(Directory.Exists(Path.Combine(root, "sessions", ".diagnostics")));
    }
    [AvaloniaFact]
    public async Task Workbench_ShowsPersistentRecoveryAndRequiresConfirmationBeforeDiscardingOnlyThatSession()
    {
        var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "sessions")); window.Show();
        var host = (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        try
        {
            await WaitAsync(() => typeof(PhotoWorkspaceWindow).GetField("initialized", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window) is true);
            await host.Controller.ImportMediaAsync([Photo("red.png", SKColors.Red)]);
            var id = host.Controller.State.SessionId!;
            var sessionsStore = (WMWorkspaceSessionStore)host.Sessions;
            await sessionsStore.CorruptManifestForTestingAsync(id, "{broken", clearBackup: true);
            Assert.False(await host.OpenAsync(id));
            await WaitAsync(() => window.GetVisualDescendants().OfType<WorkspaceRecoveryControls>().Single().IsVisible);
            var recovery = window.GetVisualDescendants().OfType<WorkspaceRecoveryControls>().Single();
            window.UpdateLayout();
            var imports = window.GetVisualDescendants().OfType<Button>().Where(button => AutomationProperties.GetName(button) == "导入图片").ToArray();
            Assert.NotEmpty(imports);
            Assert.All(imports, button => Assert.False(button.IsEffectivelyEnabled));
            Assert.True(recovery.IsEffectivelyVisible);
            Click(Button(recovery, "放弃这个会话"));
            var confirm = await RecoveryConfirmation(window);
            Assert.Equal("放弃这个会话", confirm.GetVisualDescendants().OfType<FKDialogTitleBar>().Single().Title);
            Click(Button(confirm, "取消"));
            await WaitAsync(() => recovery.IsEnabled);
            Assert.NotNull(await ((WMWorkspaceSessionStore)host.Sessions).ReadRawManifestJsonForTestingAsync(id));
            Click(Button(recovery, "放弃这个会话"));
            Click(Button(await RecoveryConfirmation(window), "确定"));
            await WaitAsync(() => host.Controller.State.SessionId != id && host.Controller.State.Recovery is null && !recovery.IsVisible);
            Assert.False(Directory.Exists(Path.Combine(root, "sessions", id))); Assert.True(File.Exists(Path.Combine(root, "red.png")));
        }
        finally { DismissRecoveryConfirmation(window); window.Close(); await WaitAsync(() => !window.IsVisible); }
    }
    [AvaloniaFact]
    public async Task Workbench_RemembersCloseRequestedWhileConfirmedRecoveryFinishes()
    {
        var sessions = Path.Combine(root, "sessions");
        var window = new PhotoWorkspaceWindow(workingRoot: sessions);
        window.Show();
        var host = (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        string? discardedSession = null;
        var queued = 0;
        try
        {
            await WaitAsync(() => typeof(PhotoWorkspaceWindow).GetField("initialized", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window) is true);
            await host.Controller.ImportMediaAsync([Photo("red.png", SKColors.Red)]);
            var id = host.Controller.State.SessionId!;
            discardedSession = id;
            await ((WMWorkspaceSessionStore)host.Sessions).CorruptManifestForTestingAsync(id, "{broken", clearBackup: true);
            Assert.False(await host.OpenAsync(id));
            var recovery = window.GetVisualDescendants().OfType<WorkspaceRecoveryControls>().Single();
            await WaitAsync(() => recovery.IsVisible);
            window.UpdateLayout();
            Click(Button(recovery, "放弃这个会话"));
            var confirmation = await RecoveryConfirmation(window);
            host.Controller.Changed += CloseAsSessionIsCleared;
            Click(Assert.Single(confirmation.GetVisualDescendants().OfType<Button>(), item => item.Content as string == "确定"));
            await WaitAsync(() => !window.IsVisible);
            Assert.Equal(1, queued);
            Assert.False(Directory.Exists(Path.Combine(sessions, id)));
            Assert.True(File.Exists(Path.Combine(root, "red.png")));
            Assert.Equal(1, await ((WMWorkspaceSessionStore)host.Sessions).CountSessionsForTestingAsync());
        }
        finally
        {
            DismissRecoveryConfirmation(window);
            host.Controller.Changed -= CloseAsSessionIsCleared;
            if (window.IsVisible) { window.Close(); await WaitAsync(() => !window.IsVisible); }
        }

        void CloseAsSessionIsCleared(WMWorkspaceState state)
        {
            if (state.SessionId is { } current && current != discardedSession && state.Recovery is null
                && Interlocked.Exchange(ref queued, 1) == 0)
                Dispatcher.UIThread.Post(window.Close, DispatcherPriority.Send);
        }
    }

    [AvaloniaFact]
    public void RecentSessions_ExposesMissingAndUnsupportedSessionsWithCenteredActions()
    {
        var entries = new[] { new WMWorkspaceRecentEntry("missing", "photo.jpg", DateTime.UtcNow, 1, WMWorkspaceOpenStatus.MissingMedia, true),
            new WMWorkspaceRecentEntry("newer", "需要恢复的工作台", DateTime.UtcNow, 0, WMWorkspaceOpenStatus.UnsupportedVersion, true) };
        var window = new WorkspaceSessionsWindow(entries, null); window.Show();
        try
        {
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
            Assert.Contains("需要恢复 · 部分素材或稳定产物缺失", texts); Assert.Contains("需要升级应用后打开", texts);
            Assert.Equal(2, window.GetVisualDescendants().OfType<ListBoxItem>().Count());
            Assert.All(window.GetVisualDescendants().OfType<Button>(), button => Assert.Equal(global::Avalonia.Layout.VerticalAlignment.Center, button.VerticalContentAlignment));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void RecentSessions_EmptyListCanBeDismissedWithoutOpeningASession()
    {
        var window = new WorkspaceSessionsWindow(Array.Empty<WMWorkspaceRecentEntry>(), null);
        window.Show();
        try
        {
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "暂无最近工作台");
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), button => button.Content as string == "打开");
            Click(Assert.Single(window.GetVisualDescendants().OfType<FKDialogTitleBar>()).CloseButton);
            Assert.False(window.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task StartupResume_OpensLegacyPhotoSessionWithoutReplayingCropOrHistory()
    {
        var sessionsRoot = Path.Combine(root, "sessions");
        string savedId;
        string? currentMedia;
        int savedCursor;
        int savedHistory;
        WMCropSettings savedCrop;
        await using (var previous = await HostAsync())
        {
            await previous.Controller.BeginCropEditAsync();
            await previous.Controller.UpdateCropDraftAsync(WMCropSettings.Identity with { VisibleWidth = .6 });
            await previous.Controller.CommitCropDraftAsync();
            var state = previous.Controller.State;
            savedId = state.SessionId!;
            currentMedia = state.CurrentMediaId;
            savedCursor = state.HistoryCursor;
            savedHistory = state.History.Count;
            savedCrop = state.CropTool.Committed;
            Assert.True(state.CanUndo);

            var draft = await previous.Sessions.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.TemplateDesign, [], "startup-draft"));
            var future = await previous.Sessions.CreateEmptyAsync();
            var prevStore = (WMWorkspaceSessionStore)previous.Sessions;
            var manifest = JsonNode.Parse((await prevStore.ReadRawManifestJsonForTestingAsync(future))!)!;
            manifest["schemaVersion"] = WMWorkspaceSession.CurrentSchemaVersion + 1;
            await prevStore.CorruptManifestForTestingAsync(future, manifest.ToJsonString());
            var now = DateTime.UtcNow;
            await prevStore.SetTimestampsForTestingAsync(savedId, now.AddMinutes(-2), now.AddHours(24));
            await prevStore.SetTimestampsForTestingAsync(draft, now.AddMinutes(-1), now.AddHours(24));
            await prevStore.SetTimestampsForTestingAsync(future, now, now.AddHours(24));
        }

        var window = new PhotoWorkspaceWindow(workingRoot: sessionsRoot);
        var host = WorkbenchHost(window);
        window.Show();
        try
        {
            await WaitAsync(() => WorkbenchInitialized(window));
            var state = host.Controller.State;
            Assert.NotNull(state.SessionId);
            Assert.NotEqual(savedId, state.SessionId);
            Assert.Empty(state.Media);
            Assert.Empty(state.History);
            Assert.False(state.CanUndo);
            Assert.False(state.CanRedo);
            Assert.False(state.HasTransientEdits);
            Assert.Null(state.Recovery);
            var persisted = (await host.Sessions.OpenAsync(savedId)).Session!;
            Assert.Equal(savedCursor, persisted.HistoryCursor);
            Assert.Equal(savedHistory, persisted.Transactions.Count);
            Assert.Equal(savedCrop, persisted.CropSettingsByMediaId[currentMedia!]);
        }
        finally { window.Close(); await WaitAsync(() => !window.IsVisible); }
    }

    [AvaloniaFact]
    public async Task StartupResume_CreatesOneEmptyWorkbenchWhenOnlyAnUnreadableSessionExists()
    {
        var sessionsRoot = Path.Combine(root, "sessions");
        string future;
        string contents;
        await using (var previous = new WMNativeWorkspaceHost(sessionsRoot))
        {
            future = await previous.Sessions.CreateEmptyAsync();
            var prevStore = (WMWorkspaceSessionStore)previous.Sessions;
            var manifest = JsonNode.Parse((await prevStore.ReadRawManifestJsonForTestingAsync(future))!)!;
            manifest["schemaVersion"] = WMWorkspaceSession.CurrentSchemaVersion + 1;
            contents = manifest.ToJsonString();
            await prevStore.CorruptManifestForTestingAsync(future, contents);
        }

        var window = new PhotoWorkspaceWindow(workingRoot: sessionsRoot);
        window.Show();
        try
        {
            await WaitAsync(() => WorkbenchInitialized(window));
            var state = WorkbenchHost(window).Controller.State;
            Assert.NotNull(state.SessionId);
            Assert.NotEqual(future, state.SessionId);
            Assert.Empty(state.Media);
            Assert.Empty(state.History);
            Assert.Null(state.Recovery);
            var sessionsStore = (WMWorkspaceSessionStore)WorkbenchHost(window).Sessions;
            Assert.Equal(contents, await sessionsStore.ReadRawManifestJsonForTestingAsync(future));
            Assert.Equal(2, await sessionsStore.CountSessionsForTestingAsync());
        }
        finally { window.Close(); await WaitAsync(() => !window.IsVisible); }
    }

    [AvaloniaFact]
    public async Task StartupCleanBlank_StartsFreshAndRequiresAGallerySelectionToExport()
    {
        var sessionsRoot = Path.Combine(root, "sessions");
        await using (var previous = await HostAsync())
        {
            Assert.NotNull(previous.Controller.State.SessionId);
        }

        var window = new PhotoWorkspaceWindow(workingRoot: sessionsRoot, libraryRoot: Path.Combine(root, "library"))
        { Width = 1100, Height = 650 };
        window.Show();
        try
        {
            await WaitAsync(() => WorkbenchInitialized(window));
            var host = WorkbenchHost(window);
            Assert.Empty(host.Controller.State.Media);
            await window.OpenExportDialogAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(window.OwnedWindows);
            var toast = Assert.Single(window.GetVisualDescendants().OfType<NativeToast>(), item => item.IsEffectivelyVisible);
            Assert.Contains(toast.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == "请先选择要导出的图片。");
        }
        finally { window.Close(); await WaitAsync(() => !window.IsVisible); }
    }

    private static WMNativeWorkspaceHost WorkbenchHost(PhotoWorkspaceWindow window) =>
        (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static bool WorkbenchInitialized(PhotoWorkspaceWindow window) =>
        typeof(PhotoWorkspaceWindow).GetField("initialized", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window) is true;

    private async Task<WMNativeWorkspaceHost> HostAsync()
    {
        var host = new WMNativeWorkspaceHost(Path.Combine(root, "sessions")); await host.CreateAsync();
        await host.Controller.ImportMediaAsync([Photo("red.png", SKColors.Red), Photo("blue.png", SKColors.Blue)]); return host;
    }
    private IWMPhotoImportSource Photo(string name, SKColor color)
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, name); using var bitmap = new SKBitmap(120, 80); bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap); using var data = image.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, data.ToArray());
        return new WMPhotoImportSource(name, _ => Task.FromResult<Stream>(File.OpenRead(path)));
    }
    private string Manifest(string id) => Path.Combine(root, "sessions", id, "manifest.json");
    private static WMWorkspaceRecoveryRequest Request(WMNativeWorkspaceHost host, WMWorkspaceRecoveryAction action) =>
        new(action, host.Controller.State.Recovery!.Issues.First(issue => issue.AvailableActions.Contains(action)).AffectedIds);
    private static async Task<DesktopConfirmDialog> RecoveryConfirmation(PhotoWorkspaceWindow window)
    {
        await WaitAsync(() => window.GetVisualDescendants().OfType<DesktopConfirmDialog>().Any(dialog => dialog.IsOpen));
        window.UpdateLayout();
        return Assert.Single(window.GetVisualDescendants().OfType<DesktopConfirmDialog>());
    }

    private static void DismissRecoveryConfirmation(PhotoWorkspaceWindow window)
    {
        window.UpdateLayout();
        foreach (var dialog in window.GetVisualDescendants().OfType<DesktopConfirmDialog>().Where(dialog => dialog.IsOpen).ToArray())
            Click(Button(dialog, "取消"));
    }

    private static Button Button(Control root, string name) => Assert.Single(root.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name);
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    private static async Task WaitAsync(Func<bool> condition)
    { var deadline = DateTime.UtcNow.AddSeconds(15); while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10); Assert.True(condition()); }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
