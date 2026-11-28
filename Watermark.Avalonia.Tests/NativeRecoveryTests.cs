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
        Assert.True(File.Exists(Manifest(first)));
        Assert.True(File.Exists(Manifest(second)));

        async Task<string> OpenBrokenAsync()
        {
            var id = await host.CreateAsync();
            await File.WriteAllTextAsync(Manifest(id), "{broken");
            var backup = Path.Combine(root, "sessions", id, "manifest.lastgood.bak");
            if (File.Exists(backup)) File.Delete(backup);
            Assert.False(await host.OpenAsync(id));
            return id;
        }
    }

    [AvaloniaTheory]
    [InlineData("wide")]
    [InlineData("narrow")]
    [InlineData("busy")]
    [InlineData("mixed")]
    [InlineData("unsupported")]
    public void RecoveryCardMatchesOriginalWebViewPlacementAndWrap(string scenario)
    {
        using var reference = JsonDocument.Parse(typeof(NativeRecoveryTests).Assembly
            .GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopRecoveryBrowserBaseline.json")!);
        var baseline = reference.RootElement.GetProperty("cases").GetProperty(scenario);
        var messages = baseline.GetProperty("messages").EnumerateArray().ToArray();
        var buttons = baseline.GetProperty("buttons").EnumerateArray().ToArray();
        var issues = new List<WMWorkspaceRecoveryIssue>();
        if (scenario != "unsupported")
            issues.Add(new(WMWorkspaceOpenStatus.MissingMedia, messages[0].GetProperty("text").GetString()!, ["PHOTO"],
                [WMWorkspaceRecoveryAction.RemoveAffectedMedia, WMWorkspaceRecoveryAction.DiscardSession]));
        if (scenario == "mixed")
            issues.Add(new(WMWorkspaceOpenStatus.MissingTemplateResource, messages[1].GetProperty("text").GetString()!, ["ASSET"],
                [WMWorkspaceRecoveryAction.RemoveTemplateOperation]));
        var result = new WMWorkspaceOpenResult(scenario == "unsupported" ? WMWorkspaceOpenStatus.UnsupportedVersion : WMWorkspaceOpenStatus.MissingMedia, null, issues);
        var card = new WorkspaceRecoveryControls(desktopStyle: true);
        var stage = new Grid { UseLayoutRounding = false, Children = { card } };
        var window = new Window { Width = baseline.GetProperty("width").GetDouble(), Height = 460, Content = stage };
        try
        {
            card.Present(result, scenario == "busy");
            window.Show();
            window.UpdateLayout();
            var content = Assert.IsType<Grid>(Assert.IsType<ScrollViewer>(card.Child).Content);
            var iconFrame = Assert.IsType<Border>(content.Children[0]);
            var icon = Assert.IsType<PhosphorIcon>(iconFrame.Child);
            var copy = Assert.IsAssignableFrom<StackPanel>(content.Children[1]);
            Check(card, baseline.GetProperty("card"), "card");
            Check(iconFrame, baseline.GetProperty("iconBox"), "icon frame");
            Check(icon, baseline.GetProperty("icon"), "Phosphor icon");
            Assert.Equal(global::Avalonia.Media.Color.Parse("#BE123C"), Assert.IsAssignableFrom<ISolidColorBrush>(icon.DisabledForeground).Color);
            var labels = copy.Children.OfType<TextBlock>().ToArray();
            Check(labels[0], baseline.GetProperty("titleLine"), "title");
            Assert.Equal(messages.Length + 1, labels.Length);
            for (var i = 0; i < messages.Length; i++)
            {
                Assert.Equal(messages[i].GetProperty("text").GetString(), labels[i + 1].Text);
                Check(labels[i + 1], messages[i].GetProperty("rect"), "message");
            }
            var actions = copy.Children.OfType<WrapPanel>().ToArray();
            Assert.Equal(issues.Count, actions.Length);
            for (var i = 0; i < actions.Length; i++) Check(actions[i], baseline.GetProperty("actions")[i], "action group");
            var commands = actions.SelectMany(action => action.Children.OfType<Button>()).ToArray();
            Assert.Equal(buttons.Length, commands.Length);
            for (var i = 0; i < commands.Length; i++)
            {
                var button = commands[i];
                var expected = buttons[i];
                var text = Assert.IsAssignableFrom<TextBlock>(button.Content);
                Assert.Equal(expected.GetProperty("label").GetString(), text.Text);
                Assert.Equal(expected.GetProperty("disabled").GetBoolean(), !button.IsEffectivelyEnabled);
                Assert.Equal(expected.GetProperty("opacity").GetDouble(), button.Opacity);
                Check(button, expected.GetProperty("rect"), "button");
                Assert.Equal(expected.GetProperty("labelWidth").GetDouble(), text.Bounds.Width, 1);
                var center = text.TranslatePoint(new Point(text.Bounds.Width / 2, text.Bounds.Height / 2), button)!.Value;
                Assert.Equal(button.Bounds.Height / 2, center.Y, 2);
                Assert.Equal(button.Bounds.Width / 2, center.X, 2);
            }
        }
        finally { window.Close(); }

        void Check(Control control, JsonElement expected, string part)
        {
            var point = control.TranslatePoint(default, stage)!.Value;
            var actual = new[] { point.X, point.Y, control.Bounds.Width, control.Bounds.Height };
            for (var i = 0; i < actual.Length; i++)
                Assert.True(Math.Abs(expected[i].GetDouble() - actual[i]) < .08,
                    $"{scenario} {part}[{i}]: browser {expected[i].GetDouble()}, Avalonia {actual[i]}");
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

    [AvaloniaFact]
    public async Task WorkbenchMediaRecovery_RestoresTheSurvivingPhotoAtItsSavedCursor()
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
            await CropAsync(.9);
            await controller.SelectMediaAsync(media[1].Id);
            await CropAsync(.8);
            var applied = PreviewBytes();
            await CropAsync(.6);
            var later = PreviewBytes();
            Assert.False(applied.SequenceEqual(later));
            await controller.UndoAsync();
            var before = controller.State;
            Assert.Equal(applied, PreviewBytes());
            Assert.Equal(3, before.HistoryCursor);
            Assert.True(before.CanRedo);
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
            Assert.Equal(2, recovered.HistoryCursor);
            Assert.True(recovered.CanRedo);
            Assert.Equal(before.History.Where((_, index) => index != 1).Select(item => item.TransactionId), recovered.History.Select(item => item.TransactionId));
            Assert.Equal(applied, PreviewBytes());
            var persisted = (await host.Sessions.OpenAsync(id)).Session!;
            Assert.Equal(recovered.HistoryCursor, persisted.HistoryCursor);
            Assert.Equal(before.CropTool.Committed, persisted.CropSettingsByMediaId[media[1].Id]);

            await controller.RedoAsync();
            Assert.Equal(later, PreviewBytes());
            await controller.UndoAsync();
            Assert.Equal(applied, PreviewBytes());
            Assert.Single(controller.State.Media);
            foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
                Assert.Equal(stages.GetValueOrDefault(stage), host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
            Assert.True(File.Exists(Path.Combine(root, "red.png")));
            Assert.True(File.Exists(Path.Combine(root, "blue.png")));
        }
        finally { window.Close(); await WaitAsync(() => !window.IsVisible); }

        async Task CropAsync(double width)
        {
            await controller.BeginCropEditAsync();
            await controller.UpdateCropDraftAsync(WMCropSettings.Identity with { VisibleWidth = width });
            await controller.CommitCropDraftAsync();
        }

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
        await File.WriteAllTextAsync(Manifest(id), "{broken");
        Assert.True(await host.OpenAsync(id));
        Assert.Contains(host.Controller.State.Recovery!.Issues, issue => issue.Status == WMWorkspaceOpenStatus.CorruptManifest);
        Assert.Equal(2, host.Controller.State.Media.Count);
        Assert.True(await host.RecoverAsync(Request(host, WMWorkspaceRecoveryAction.RestoreBackup)));
        Assert.Null(host.Controller.State.Recovery); Assert.NotNull(JsonNode.Parse(await File.ReadAllTextAsync(Manifest(id))));
    }
    [Fact]
    public async Task FutureVersion_RemainsListedAndIsNeverModifiedOrDiscardedByOpening()
    {
        await using var host = await HostAsync(); var id = host.Controller.State.SessionId!;
        var json = JsonNode.Parse(await File.ReadAllTextAsync(Manifest(id)))!; json["schemaVersion"] = WMWorkspaceSession.CurrentSchemaVersion + 1;
        var content = json.ToJsonString(); await File.WriteAllTextAsync(Manifest(id), content);
        Assert.False(await host.OpenAsync(id)); Assert.Equal(WMWorkspaceOpenStatus.UnsupportedVersion, host.Controller.State.Recovery!.Status);
        Assert.Empty(Assert.Single(host.Controller.State.Recovery.Issues).AvailableActions);
        var recent = Assert.Single(await host.Sessions.ListRecentEntriesAsync()); Assert.Equal(WMWorkspaceOpenStatus.UnsupportedVersion, recent.Status);
        Assert.Equal(content, await File.ReadAllTextAsync(Manifest(id)));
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
            var id = host.Controller.State.SessionId!; await File.WriteAllTextAsync(Manifest(id), "{broken");
            var backup = Path.Combine(root, "sessions", id, "manifest.lastgood.bak"); if (File.Exists(backup)) File.Delete(backup);
            Assert.False(await host.OpenAsync(id));
            await WaitAsync(() => window.GetVisualDescendants().OfType<WorkspaceRecoveryControls>().Single().IsVisible);
            var recovery = window.GetVisualDescendants().OfType<WorkspaceRecoveryControls>().Single();
            window.UpdateLayout();
            Assert.False(Button(window, "导入图片").IsEffectivelyEnabled); Assert.True(Button(window, "更多").IsEnabled);
            Click(Button(recovery, "放弃这个会话")); await WaitAsync(() => window.OwnedWindows.Any());
            var confirm = Assert.Single(window.OwnedWindows); Assert.Equal("放弃这个会话", confirm.Title);
            Click(Assert.Single(confirm.GetVisualDescendants().OfType<Button>(), item => item.Content as string == "取消"));
            await WaitAsync(() => recovery.IsEnabled); Assert.True(File.Exists(Manifest(id)));
            Click(Button(recovery, "放弃这个会话")); await WaitAsync(() => window.OwnedWindows.Any());
            Click(Assert.Single(window.OwnedWindows.Single().GetVisualDescendants().OfType<Button>(), item => item.Content as string == "确定"));
            await WaitAsync(() => host.Controller.State.SessionId != id && host.Controller.State.Recovery is null && !recovery.IsVisible);
            Assert.False(Directory.Exists(Path.Combine(root, "sessions", id))); Assert.True(File.Exists(Path.Combine(root, "red.png")));
        }
        finally { window.Close(); await WaitAsync(() => !window.IsVisible); }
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
            await File.WriteAllTextAsync(Manifest(id), "{broken");
            var backup = Path.Combine(sessions, id, "manifest.lastgood.bak");
            if (File.Exists(backup)) File.Delete(backup);
            Assert.False(await host.OpenAsync(id));
            var recovery = window.GetVisualDescendants().OfType<WorkspaceRecoveryControls>().Single();
            await WaitAsync(() => recovery.IsVisible);
            window.UpdateLayout();
            Click(Button(recovery, "放弃这个会话"));
            await WaitAsync(() => window.OwnedWindows.Any());
            host.Controller.Changed += CloseAsSessionIsCleared;
            var confirmation = Assert.Single(window.OwnedWindows);
            Click(Assert.Single(confirmation.GetVisualDescendants().OfType<Button>(), item => item.Content as string == "确定"));
            await WaitAsync(() => !window.IsVisible);
            Assert.Equal(1, queued);
            Assert.False(Directory.Exists(Path.Combine(sessions, id)));
            Assert.True(File.Exists(Path.Combine(root, "red.png")));
            Assert.Single(Directory.EnumerateFiles(sessions, "manifest.json", SearchOption.AllDirectories));
        }
        finally
        {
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
    public async Task OpeningBrokenRecentSessionFromLibrary_RevealsTheWorkbenchRecoveryCard()
    {
        var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "sessions")); window.Show();
        var host = (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        try
        {
            await WaitAsync(() => typeof(PhotoWorkspaceWindow).GetField("initialized", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window) is true);
            await host.Controller.ImportMediaAsync([Photo("red.png", SKColors.Red)]);
            var id = host.Controller.State.SessionId!;
            var artifact = host.Controller.State.Media[0].Artifact.FilePath;
            var originalBytes = await File.ReadAllBytesAsync(artifact);
            File.Delete(artifact);
            Click(window.GetVisualDescendants().OfType<Button>().First(button => AutomationProperties.GetName(button) == "我的模板" && button.IsEffectivelyVisible));
            var more = Button(window, "更多");
            var recent = Assert.Single(more.ContextMenu!.Items.OfType<MenuItem>(), item => item.Header as string == "最近工作台");
            await OpenCurrentAsync();
            await WaitAsync(() => window.GetVisualDescendants().OfType<WorkspaceRecoveryControls>().Any(control => control.IsEffectivelyVisible));
            Assert.Equal(id, host.Controller.State.SessionId); Assert.Equal(WMWorkspaceOpenStatus.MissingMedia, host.Controller.State.Recovery!.Status);

            await File.WriteAllBytesAsync(artifact, originalBytes);
            await OpenCurrentAsync();
            await WaitAsync(() => host.Controller.State.Recovery is null && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
            Assert.Equal(id, host.Controller.State.SessionId);
            Assert.Single(host.Controller.State.Media);

            async Task OpenCurrentAsync()
            {
                recent.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await WaitAsync(() => window.OwnedWindows.Any());
                var sessions = window.OwnedWindows.Single(); window.UpdateLayout(); sessions.UpdateLayout();
                var list = sessions.GetVisualDescendants().OfType<ListBox>().Single();
                list.SelectedItem = list.Items.OfType<ListBoxItem>().Single(item => item.Tag as string == id);
                Click(Assert.Single(sessions.GetVisualDescendants().OfType<Button>(), button => button.Content as string == "打开"));
                await WaitAsync(() => !window.OwnedWindows.Any() && NativeDesignerTestAccess.Field(window, "switchingWorkspace") is false);
            }
        }
        finally { window.Close(); await WaitAsync(() => !window.IsVisible); }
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
    public async Task RecentSessions_OpensOneDialogAndCancelsWithoutChangingTheCurrentSession()
    {
        var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "sessions"));
        window.Show();
        var host = (WMNativeWorkspaceHost)typeof(PhotoWorkspaceWindow).GetField("host", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        try
        {
            await WaitAsync(() => typeof(PhotoWorkspaceWindow).GetField("initialized", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window) is true);
            await host.Controller.ImportMediaAsync([Photo("red.png", SKColors.Red)]);
            var previous = host.Controller.State.SessionId;
            await host.CreateAsync();
            var initial = host.Controller.State;
            var more = Button(window, "更多");
            var recent = Assert.Single(more.ContextMenu!.Items.OfType<MenuItem>(), item => item.Header as string == "最近工作台");
            var create = Assert.Single(more.ContextMenu.Items.OfType<MenuItem>(), item => item.Header as string == "新建工作台");
            Invoke(recent);
            Invoke(recent);
            Invoke(create);
            await WaitAsync(() => window.OwnedWindows.Any());
            var dialog = Assert.IsType<WorkspaceSessionsWindow>(Assert.Single(window.OwnedWindows));
            dialog.UpdateLayout();
            Assert.Equal(window.ClientSize, dialog.ClientSize);
            var list = Assert.Single(dialog.GetVisualDescendants().OfType<ListBox>());
            var blank = list.TranslatePoint(new Point(50, list.Bounds.Height - 10), dialog)!.Value;
            for (var press = 0; press < 2; press++)
            {
                dialog.MouseDown(blank, MouseButton.Left);
                dialog.MouseUp(blank, MouseButton.Left);
            }
            Assert.True(dialog.IsVisible);
            Assert.True(Assert.IsType<ListBoxItem>(list.SelectedItem).Focus());
            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await WaitAsync(() => !window.OwnedWindows.Any() && ReferenceEquals(more, window.FocusManager!.GetFocusedElement()));
            Assert.Equal(initial.SessionId, host.Controller.State.SessionId);
            Assert.Equal(initial.SessionGeneration, host.Controller.State.SessionGeneration);

            Invoke(recent);
            await WaitAsync(() => window.OwnedWindows.Any());
            dialog = Assert.IsType<WorkspaceSessionsWindow>(Assert.Single(window.OwnedWindows));
            dialog.UpdateLayout();
            list = Assert.Single(dialog.GetVisualDescendants().OfType<ListBox>());
            var item = Assert.Single(list.Items.OfType<ListBoxItem>(), item => item.Tag as string == previous);
            list.SelectedItem = item;
            Assert.True(item.Focus());
            dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await WaitAsync(() => !window.OwnedWindows.Any() && host.Controller.State.Media.Count == 1);
            Assert.Equal(previous, host.Controller.State.SessionId);
            Assert.Null(host.Controller.State.Recovery);

            Invoke(recent);
            await WaitAsync(() => window.OwnedWindows.Any());
            var dismissed = Assert.IsType<WorkspaceSessionsWindow>(Assert.Single(window.OwnedWindows));
            var reopenRequests = 0;
            dismissed.PropertyChanged += (_, change) =>
            {
                if (change.Property != Visual.IsVisibleProperty || dismissed.IsVisible) return;
                reopenRequests++;
                Invoke(recent);
                Invoke(recent);
            };
            dismissed.Close();
            Assert.Equal(1, reopenRequests);
            await WaitAsync(() => window.OwnedWindows.Any(owned => !ReferenceEquals(owned, dismissed)));
            Assert.IsType<WorkspaceSessionsWindow>(Assert.Single(window.OwnedWindows));
            Assert.Equal(previous, host.Controller.State.SessionId);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
            await WaitAsync(() => !window.IsVisible);
        }

        static void Invoke(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    [AvaloniaFact]
    public async Task RecentSessions_SelectingTheCurrentWorkspaceKeepsTheUnappliedColorGrade()
    {
        var window = new PhotoWorkspaceWindow(workingRoot: Path.Combine(root, "sessions"));
        window.Show();
        try
        {
            await WaitAsync(() => WorkbenchInitialized(window));
            var host = WorkbenchHost(window);
            await host.Controller.ImportMediaAsync([Photo("color.png", SKColors.Coral)]);
            Click(Button(window, "工作模式 调色"));
            await WaitAsync(() => host.Controller.State.Mode == WMWorkspaceMode.ColorGrade
                && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
            var originalPreview = host.Controller.State.PreviewUrl;
            await host.Controller.UpdateColorDraftAsync(new WMColorRecipe
            {
                Grade = new WMColorGradeSettings { Exposure = .6f }
            });
            await WaitAsync(() => host.Controller.State.TransientEditMode == WMWorkspaceMode.ColorGrade
                && host.Controller.State.PreviewUrl != originalPreview
                && host.Controller.State.Activity == WMWorkspaceActivity.PreviewReady);
            var before = host.Controller.State;
            var more = Button(window, "更多");
            Assert.True(more.Focus(NavigationMethod.Tab));
            var command = Assert.Single(more.ContextMenu!.Items.OfType<MenuItem>(), item => Equals(item.Header, "最近工作台"));
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await WaitAsync(() => window.OwnedWindows.Any());
            var dialog = Assert.IsType<WorkspaceSessionsWindow>(Assert.Single(window.OwnedWindows));
            dialog.UpdateLayout();
            var list = Assert.Single(dialog.GetVisualDescendants().OfType<ListBox>());
            var current = Assert.Single(list.Items.OfType<ListBoxItem>(), item => Equals(item.Tag, before.SessionId));
            list.SelectedItem = current;
            Assert.True(current.Focus());
            dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await WaitAsync(() => !window.OwnedWindows.Any() && NativeDesignerTestAccess.Field(window, "switchingWorkspace") is false);

            Assert.Equal(before.SessionGeneration, host.Controller.State.SessionGeneration);
            Assert.Equal(before.History, host.Controller.State.History);
            Assert.Equal(before.PreviewUrl, host.Controller.State.PreviewUrl);
            Assert.Equal(before.ColorGradeTool.Draft, host.Controller.State.ColorGradeTool.Draft);
            Assert.Equal(WMWorkspaceMode.ColorGrade, host.Controller.State.TransientEditMode);
            Assert.True(more.IsFocused);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
            await WaitAsync(() => !window.IsVisible);
        }
    }

    [AvaloniaFact]
    public void RecentSessions_EmptyListDisablesOpeningAndOffersCancel()
    {
        var window = new WorkspaceSessionsWindow(Array.Empty<WMWorkspaceRecentEntry>(), null);
        window.Show();
        try
        {
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "暂无最近工作台");
            Assert.False(Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => button.Content as string == "打开").IsEnabled);
            Click(Assert.Single(window.GetVisualDescendants().OfType<Button>(), button => button.Content as string == "取消"));
            Assert.False(window.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task StartupResume_ReopensTheLastUsablePhotoSessionWithItsCommittedPreviewAndHistory()
    {
        var sessionsRoot = Path.Combine(root, "sessions");
        string savedId;
        string? currentMedia;
        int savedCursor;
        int savedHistory;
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
            Assert.True(state.CanUndo);

            var draft = await previous.Sessions.CreateAsync(new WMWorkspaceCreateRequest(WMWorkspaceMode.TemplateDesign, [], "startup-draft"));
            var future = await previous.Sessions.CreateEmptyAsync();
            var manifest = JsonNode.Parse(await File.ReadAllTextAsync(Manifest(future)))!;
            manifest["schemaVersion"] = WMWorkspaceSession.CurrentSchemaVersion + 1;
            await File.WriteAllTextAsync(Manifest(future), manifest.ToJsonString());
            var now = DateTime.UtcNow;
            Directory.SetLastWriteTimeUtc(previous.Sessions.GetSessionDirectory(savedId), now.AddMinutes(-2));
            Directory.SetLastWriteTimeUtc(previous.Sessions.GetSessionDirectory(draft), now.AddMinutes(-1));
            Directory.SetLastWriteTimeUtc(previous.Sessions.GetSessionDirectory(future), now);
        }

        var window = new PhotoWorkspaceWindow(workingRoot: sessionsRoot, resumeRecentOnStartup: true);
        var host = WorkbenchHost(window);
        window.Show();
        try
        {
            var displayed = typeof(PhotoWorkspaceWindow).GetField("displayed", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await WaitAsync(() => WorkbenchInitialized(window) && displayed.GetValue(window) is not null);
            var state = host.Controller.State;
            Assert.Equal(savedId, state.SessionId);
            Assert.Equal(currentMedia, state.CurrentMediaId);
            Assert.Equal(savedCursor, state.HistoryCursor);
            Assert.Equal(savedHistory, state.History.Count);
            Assert.True(state.CanUndo);
            Assert.False(state.HasTransientEdits);
            Assert.Null(state.Recovery);
            Assert.Equal(3, Directory.EnumerateFiles(sessionsRoot, "manifest.json", SearchOption.AllDirectories).Count());
            var counts = host.Metrics.Snapshot().Calls;
            Assert.InRange(counts.GetValueOrDefault(WMWorkspaceMetricStage.Decode), 0, 1);
            Assert.InRange(counts.GetValueOrDefault(WMWorkspaceMetricStage.Replay), 0, 1);
            Assert.InRange(counts.GetValueOrDefault(WMWorkspaceMetricStage.Encode), 0, 1);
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
            var manifest = JsonNode.Parse(await File.ReadAllTextAsync(Manifest(future)))!;
            manifest["schemaVersion"] = WMWorkspaceSession.CurrentSchemaVersion + 1;
            contents = manifest.ToJsonString();
            await File.WriteAllTextAsync(Manifest(future), contents);
        }

        var window = new PhotoWorkspaceWindow(workingRoot: sessionsRoot, resumeRecentOnStartup: true);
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
            Assert.Equal(contents, await File.ReadAllTextAsync(Manifest(future)));
            Assert.Equal(2, Directory.EnumerateFiles(sessionsRoot, "manifest.json", SearchOption.AllDirectories).Count());
        }
        finally { window.Close(); await WaitAsync(() => !window.IsVisible); }
    }

    [AvaloniaFact]
    public async Task StartupResume_KeepsAllPhotosUncheckedAndDoesNotExportWhileTheSelectionIsEmpty()
    {
        var sessionsRoot = Path.Combine(root, "sessions");
        string id;
        string currentMedia;
        string otherMedia;
        await using (var previous = await HostAsync())
        {
            await previous.Controller.BeginCropEditAsync();
            await previous.Controller.UpdateCropDraftAsync(WMCropSettings.Identity with { VisibleWidth = .6 });
            await previous.Controller.CommitCropDraftAsync();
            await previous.Controller.UndoAsync();
            var state = previous.Controller.State;
            id = state.SessionId!;
            currentMedia = state.CurrentMediaId!;
            otherMedia = Assert.Single(state.Media, item => item.Id != currentMedia).Id;
        }

        var first = ShowWorkbench();
        try
        {
            await WaitAsync(() => WorkbenchInitialized(first) && Checkboxes(first).Length == 2);
            var host = WorkbenchHost(first);
            Assert.All(Checkboxes(first), checkbox => Assert.True(checkbox.IsChecked));
            var preview = host.Controller.State.PreviewUrl;
            var metrics = host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key).ToArray();
            var checkboxes = Checkboxes(first);
            for (var index = 0; index < checkboxes.Length; index++)
            {
                Toggle(first, checkboxes[index]);
                var remaining = checkboxes.Length - index - 1;
                await WaitAsync(() => host.Controller.State.Media.Count(media => media.IsSelected) == remaining);
            }
            var export = await OpenExportAsync(first);
            Assert.False(export.IsEnabled);
            Assert.Equal(preview, host.Controller.State.PreviewUrl);
            Assert.Equal(metrics, host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
        }
        finally { first.Close(); await WaitAsync(() => !first.IsVisible); }

        var manifest = JsonNode.Parse(await File.ReadAllTextAsync(Manifest(id)))!;
        Assert.Empty(manifest["selectedMediaIds"]!.AsArray());
        Assert.Equal(currentMedia, manifest["currentMediaId"]!.GetValue<string>());
        var restored = ShowWorkbench();
        try
        {
            await WaitAsync(() => WorkbenchInitialized(restored) && Checkboxes(restored).Length == 2);
            var host = WorkbenchHost(restored);
            Assert.Equal(id, host.Controller.State.SessionId);
            Assert.DoesNotContain(host.Controller.State.Media, media => media.IsSelected);
            Assert.Equal(currentMedia, host.Controller.State.CurrentMediaId);
            Assert.True(host.Controller.State.CanRedo);
            Assert.All(Checkboxes(restored), checkbox => Assert.False(checkbox.IsChecked));
            var export = await OpenExportAsync(restored);
            Assert.Equal("导出 0 张照片", AutomationProperties.GetHelpText(export));
            Assert.False(export.IsEnabled);

            await host.Controller.RedoAsync();
            await host.Controller.UndoAsync();
            Assert.All(host.Controller.State.Media, media => Assert.False(media.IsSelected));
            Toggle(restored, Assert.Single(Checkboxes(restored), checkbox => AutomationProperties.GetName(checkbox) == "选择 blue.png"));
            await WaitAsync(() => Button(restored, "导出选中图片").IsEnabled);
            Assert.Equal(otherMedia, Assert.Single(host.Controller.State.Media, item => item.IsSelected).Id);
            Assert.Equal(currentMedia, host.Controller.State.CurrentMediaId);
            Assert.True(host.Controller.State.CanRedo);
            Assert.Equal("导出 1 张照片", AutomationProperties.GetHelpText(export));
        }
        finally { restored.Close(); await WaitAsync(() => !restored.IsVisible); }

        PhotoWorkspaceWindow ShowWorkbench()
        {
            var window = new PhotoWorkspaceWindow(workingRoot: sessionsRoot, libraryRoot: Path.Combine(root, "library"), resumeRecentOnStartup: true)
            { Width = 1100, Height = 650 };
            window.Show();
            return window;
        }

        static CheckBox[] Checkboxes(PhotoWorkspaceWindow window) => window.GetVisualDescendants().OfType<CheckBox>()
            .Where(checkbox => AutomationProperties.GetAutomationId(checkbox) == "desktop-media-check").ToArray();

        static async Task<Button> OpenExportAsync(PhotoWorkspaceWindow window)
        {
            Click(Button(window, "导出"));
            Button? export = null;
            await WaitAsync(() => (export = window.GetVisualDescendants().OfType<Button>().SingleOrDefault(button =>
                button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "导出选中图片")) is not null);
            return export!;
        }

        static void Toggle(PhotoWorkspaceWindow window, CheckBox checkbox)
        {
            window.UpdateLayout();
            var point = checkbox.TranslatePoint(new Point(checkbox.Bounds.Width / 2, checkbox.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
        }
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
    private static Button Button(Control root, string name) => Assert.Single(root.GetVisualDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == name);
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    private static async Task WaitAsync(Func<bool> condition)
    { var deadline = DateTime.UtcNow.AddSeconds(15); while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10); Assert.True(condition()); }
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
