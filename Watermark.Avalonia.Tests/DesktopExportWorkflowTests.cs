using System.Collections.Concurrent;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Export;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopExportWorkflowTests
{
    [AvaloniaFact]
    public void DraftAndCapabilities_FollowOriginalChoicesWithoutEventsOnPresentation()
    {
        using var view = new DesktopExportControls(); var state = State(); var changes = new List<WMExportDraft>();
        view.DraftChanged += draft => { changes.Add(draft); state = state with { ExportTool = state.ExportTool with { Draft = draft } }; view.Present(state, true, false); };
        var destinations = new List<WMExportDestinationKind>(); view.DestinationRequested += destinations.Add;
        view.Present(state, true, false); var window = new Window { Width = 320, Height = 900, Content = view }; window.Show();
        try
        {
            Assert.Empty(changes); Assert.False(ByName(view, "TIFF 16").IsEnabled); Click(ByName(view, "TIFF 16")); Assert.Empty(changes);
            Click(ByName(view, "PNG 16")); Assert.Equal(WMExportFormat.Png16, state.ExportTool.Draft.Format); Assert.False(view.Quality.IsEffectivelyVisible);
            Click(ByName(view, "自定义")); Assert.Equal(-1, state.ExportTool.Draft.MaximumLongEdge); Assert.True(view.CustomSize.IsEffectivelyVisible);
            view.CustomSize.Value = 5001; Assert.Equal(5001, state.ExportTool.Draft.CustomMaximumLongEdge);
            window.UpdateLayout(); var suffix = view.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "px");
            Assert.InRange(Bounds(suffix, view).Left - Bounds(view.CustomSize, view).Right, 7.5, 8.5);
            Click(ByName(view, "1920")); Assert.Equal(1920, state.ExportTool.Draft.MaximumLongEdge);
            Click(ByName(view, "原尺寸")); Assert.Null(state.ExportTool.Draft.MaximumLongEdge);
            Click(ByName(view, "JPEG")); view.Quality.Number.Value = 88; Assert.Equal(88, state.ExportTool.Draft.Quality); Assert.Equal(7, changes.Count);
            Click(ByName(view, "选择位置")); Click(ByName(view, "默认目录")); Assert.Equal(new[] { WMExportDestinationKind.SystemPicker, WMExportDestinationKind.PlatformDefault }, destinations);
            view.Present(state with { ExportTool = state.ExportTool with { Draft = state.ExportTool.Draft with { Quality = 99, CustomMaximumLongEdge = 7000 } } }, true, false);
            Assert.Equal(99, view.Quality.Number.Value); Assert.Equal(7000, view.CustomSize.Value); Assert.Equal(7, changes.Count);
            view.Present(state with { HasTransientEdits = true }, true, false); Assert.False(ByName(view, "导出 1 张照片").IsEnabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void BusyPresentation_KeepsCancelAndOriginalCloseAvailableAndShowsResultDetails()
    {
        using var view = new DesktopExportControls(); var state = State(); var run = 0; var retries = 0; var closed = 0;
        view.RunOrCancelRequested += () => run++; view.RetryRequested += () => retries++; view.CloseRequested += () => closed++;
        var results = new[] { new WMExportItemResult("one", WMExportItemStatus.Succeeded, null, "one.jpg", "saved", null), new WMExportItemResult("two", WMExportItemStatus.Failed, null, "two.jpg", null, "磁盘已满") };
        state = state with { Media = [state.Media[0] with { Id = "one" }, state.Media[0] with { Id = "two", IsSelected = false }] };
        view.Present(state with { ExportTool = state.ExportTool with { Results = results, IsBusy = true } }, true, true);
        var window = new Window { Width = 320, Height = 750, Content = view }; window.Show(); window.UpdateLayout();
        try
        {
            Click(ByName(view, "取消导出")); Click(ByName(view, "关闭导出设置")); Click(ByName(view, "仅重试失败的 1 张"));
            Assert.Equal(1, run); Assert.Equal(1, closed); Assert.Equal(0, retries); Assert.True(ByName(view, "JPEG").IsEnabled);
            Assert.Single(ByName(view, "取消导出").GetVisualDescendants().OfType<PhosphorIcon>());
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "磁盘已满");
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "已保存");
            view.Present(state with { ExportTool = state.ExportTool with { Results = results } }, true, true);
            Click(ByName(view, "仅重试失败的 1 张")); Assert.Equal(1, retries);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DesktopResults_ShowThePublishedFileNameIncludingItsCollisionSuffix()
    {
        using var view = new DesktopExportControls();
        var state = State();
        var saved = Path.Combine(Path.GetTempPath(), "output", "photo (3).jpg");
        view.Present(state with { ExportTool = state.ExportTool with
        {
            Results = [new WMExportItemResult("photo", WMExportItemStatus.Succeeded, null, "photo.jpg", saved, null)]
        } }, true, true);
        var window = new Window { Width = 320, Height = 750, Content = view };
        window.Show();
        try
        {
            var row = view.GetVisualDescendants().OfType<Border>()
                .Single(control => AutomationProperties.GetAutomationId(control) == "desktop-export-result-0");
            Assert.Contains(row.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == "photo (3).jpg");
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(WMExportFormat.Jpeg8)]
    [InlineData(WMExportFormat.Png16)]
    [InlineData(WMExportFormat.Tiff16)]
    public async Task WatermarkExport_UsesChosenDestinationAndReusesTheCanonicalArtifactForRepeatExport(WMExportFormat format)
    {
        await using var fixture = await AdapterFixture.CreateAsync();
        Assert.True(format == WMExportFormat.Jpeg8 || fixture.Host.Capabilities.Probe(format == WMExportFormat.Png16 ? WMImagingFeature.Png16 : WMImagingFeature.Tiff16).IsAvailable);
        await fixture.Adapter.UpdateDraftAsync(fixture.Host.Controller.State.ExportTool.Draft with { Format = format });
        fixture.External.Directory = Path.Combine(fixture.Root, "chosen");
        Assert.True(await fixture.Adapter.SetDestinationAsync(WMExportDestinationKind.SystemPicker));
        await fixture.Adapter.StartExportAsync(false, CancellationToken.None);
        Assert.Equal(1, fixture.External.Picks); var first = Assert.Single(fixture.Sink.Saved);
        Assert.Equal(format, first.Format); Assert.Equal(WMExportDestinationKind.SystemPicker, first.Destination); Assert.Equal(fixture.External.Directory, first.Directory);
        var bytes = await File.ReadAllBytesAsync(first.Path);
        if (format == WMExportFormat.Jpeg8) Assert.Equal(new byte[] { 0xff, 0xd8 }, bytes[..2]);
        else if (format == WMExportFormat.Png16) { Assert.Equal(new byte[] { 137, 80, 78, 71 }, bytes[..4]); Assert.Equal(16, bytes[24]); }
        else Assert.Equal(new byte[] { 73, 73, 42, 0 }, bytes[..4]);
        var before = fixture.Host.Metrics.Snapshot();
        await fixture.Adapter.StartExportAsync(false, CancellationToken.None);
        Assert.Equal(1, fixture.External.Picks); Assert.Equal(bytes, await File.ReadAllBytesAsync(fixture.Sink.Saved.Last().Path));
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Scale, WMWorkspaceMetricStage.Encode })
            Assert.Equal(before.Calls.GetValueOrDefault(stage), fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
        var folder = fixture.Adapter.ResolveContainingFolder(fixture.Sink.Saved.Last().Path);
        Assert.NotNull(folder);
        Assert.True(await fixture.Adapter.RevealFolderAsync(folder));
        Assert.Equal(Path.GetDirectoryName(fixture.Sink.Saved.Last().Path), Assert.Single(fixture.External.Revealed));
    }

    [AvaloniaFact]
    public async Task DefaultDirectory_DoesNotOpenAPickerAndRetryOnlyResendsTheFailedItem()
    {
        await using var fixture = await AdapterFixture.CreateAsync(2); fixture.Sink.FailOnce = "source-1";
        await fixture.Adapter.StartExportAsync(false, CancellationToken.None);
        Assert.Equal(0, fixture.External.Picks); Assert.Single(fixture.Host.Controller.State.ExportTool.FailedMediaIds);
        Assert.All(fixture.Sink.Attempts, call => Assert.Equal(WMExportDestinationKind.PlatformDefault, call.Destination));
        var before = fixture.Host.Metrics.Snapshot();
        Assert.Single(fixture.Adapter.Snapshot.RetryableFailedIds);
        await fixture.Adapter.StartExportAsync(true, CancellationToken.None);
        Assert.Equal(0, fixture.External.Picks); Assert.Contains("source-1", fixture.Sink.Attempts.Last().Name); Assert.Equal(2, fixture.Sink.Saved.Count);
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode }) Assert.Equal(before.Calls.GetValueOrDefault(stage), fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
    }

    [AvaloniaFact]
    public async Task BatchProgress_TracksSavedShareAndCancelKeepsTheSuccessfulFileAndRow()
    {
        await using var fixture = await AdapterFixture.CreateAsync(2);
        var controller = fixture.Host.Controller;
        var secondSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var media = controller.State.Media.ToArray();
        fixture.Sink.BeforeSave = async token =>
        {
            if (fixture.Sink.Attempts.Count != 2) return;
            secondSave.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        };

        var pending = fixture.Adapter.StartExportAsync(false, CancellationToken.None);
        await secondSave.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(.5, fixture.Adapter.Snapshot.Progress);
        Assert.Equal(50, controller.State.ActiveJob.Progress);
        var output = Assert.Single(fixture.Sink.Saved);
        Assert.Contains("source-0", output.Name);
        var savedBytes = await File.ReadAllBytesAsync(output.Path);
        var beforeCancel = fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key).ToArray();

        await fixture.Adapter.CancelExportAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        var result = Assert.Single(controller.State.ExportTool.Results);
        Assert.Equal(media[0].Id, result.MediaId);
        Assert.Equal(WMExportItemStatus.Succeeded, result.Status);
        Assert.Equal(output.Path, result.DestinationHandle);
        Assert.Equal(savedBytes, await File.ReadAllBytesAsync(output.Path));
        Assert.Single(fixture.Sink.Saved);
        Assert.Equal(beforeCancel, fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
        var checkpoint = (await fixture.Host.Sessions.OpenAsync(controller.State.SessionId!)).Session!.ActiveJobCheckpoint;
        Assert.NotNull(checkpoint);
        Assert.Equal(WMWorkspaceJobStatus.Canceled, checkpoint.Status);
        Assert.Equal(new[] { media[0].Id }, checkpoint.StableArtifactIds);
        Assert.Empty(controller.State.GetRetryableExportMediaIds());
        Assert.False(fixture.Adapter.Snapshot.IsBusy);
    }

    [AvaloniaFact]
    public async Task CanceledRetry_KeepsUnattemptedFailuresAndDoesNotWriteSuccessfulPhotosAgain()
    {
        await using var fixture = await AdapterFixture.CreateAsync(3);
        var controller = fixture.Host.Controller;
        var media = controller.State.Media.ToArray();
        fixture.Sink.BeforeSave = _ => fixture.Sink.Attempts.Count == 1
            ? Task.CompletedTask : Task.FromException(new IOException("Synthetic save failure"));
        await fixture.Adapter.StartExportAsync(false, CancellationToken.None);
        var previous = controller.State.ExportTool.Results.ToArray();
        Assert.Equal(new[] { media[1].Id, media[2].Id }, controller.State.GetRetryableExportMediaIds());
        await controller.ToggleMediaSelectionAsync(media[1].Id);
        await controller.ToggleMediaSelectionAsync(media[2].Id);
        Assert.Equal(media[0].Id, Assert.Single(controller.State.Media, item => item.IsSelected).Id);
        var beforeRetry = fixture.Host.Metrics.Snapshot();
        var secondRetrySave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Sink.BeforeSave = async token =>
        {
            if (fixture.Sink.Attempts.Count != 5) return;
            secondRetrySave.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        };
        var pending = fixture.Adapter.StartExportAsync(true, CancellationToken.None);
        await secondRetrySave.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(fixture.Adapter.Snapshot.IsBusy);
        var queue = (WMDurableCommandQueue)typeof(WMWorkspaceController)
            .GetField("durableCommands", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller)!;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holding = queue.RunAsync(() => release.Task);
        try
        {
            await fixture.Adapter.CancelExportAsync();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (!(await fixture.Host.Traces.ReadLatestAsync(100, deadline.Token)).Any(trace => trace.EventName == "export-canceled"))
                await Task.Delay(10, deadline.Token);
            Assert.True(controller.State.ExportTool.IsBusy);
            Assert.Equal(WMWorkspaceJobStatus.Running, controller.State.ActiveJob.Status);
            Assert.Equal(WMExportItemStatus.Succeeded, controller.State.ExportTool.Results[1].Status);
            Assert.Empty(await fixture.Adapter.StartExportAsync(true, CancellationToken.None));
        }
        finally
        {
            release.TrySetResult();
            await holding;
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        var interrupted = controller.State.ExportTool.Results;
        Assert.Equal(new[] { media[0].Id, media[1].Id, media[2].Id }, interrupted.Select(result => result.MediaId));
        Assert.Equal(previous[0], interrupted[0]);
        Assert.Equal(WMExportItemStatus.Succeeded, interrupted[1].Status);
        Assert.Equal(previous[2], interrupted[2]);
        var checkpoint = (await fixture.Host.Sessions.OpenAsync(controller.State.SessionId!)).Session!.ActiveJobCheckpoint;
        Assert.Equal(new[] { media[1].Id }, checkpoint!.StableArtifactIds);
        Assert.Equal(WMWorkspaceJobStatus.Canceled, checkpoint.Status);
        Assert.Equal(new[] { media[2].Id }, controller.State.GetRetryableExportMediaIds());

        fixture.Sink.BeforeSave = null;
        await fixture.Adapter.StartExportAsync(true, CancellationToken.None);
        Assert.Equal(new[] { "source-0.jpg", "source-1.jpg", "source-2.jpg", "source-1.jpg", "source-2.jpg", "source-2.jpg" },
            fixture.Sink.Attempts.Select(attempt => attempt.Name));
        Assert.Equal(new[] { "source-0.jpg", "source-1.jpg", "source-2.jpg" }, fixture.Sink.Saved.Select(saved => saved.Name));
        Assert.Empty(controller.State.GetRetryableExportMediaIds());
        Assert.Equal(new[] { media[0].Id, media[1].Id, media[2].Id }, controller.State.ExportTool.Results.Select(row => row.MediaId));
        Assert.Equal(interrupted.Take(2), controller.State.ExportTool.Results.Take(2));
        Assert.All(controller.State.ExportTool.Results, row => Assert.Equal(WMExportItemStatus.Succeeded, row.Status));
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
            Assert.Equal(beforeRetry.Calls.GetValueOrDefault(stage), fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
    }

    [AvaloniaFact]
    public async Task CompletedRetry_KeepsExistingRowsDuringTheAttemptAndRevealsTheNewDestination()
    {
        await using var fixture = await AdapterFixture.CreateAsync(2);
        var controller = fixture.Host.Controller;
        var media = controller.State.Media.ToArray();
        fixture.Sink.FailOnce = "source-1";
        fixture.Sink.SaveToRequestedDirectory = true;
        var firstDirectory = Path.Combine(fixture.Root, "first");
        var retryDirectory = Path.Combine(fixture.Root, "retry");
        await controller.UpdateExportDraftAsync(controller.State.ExportTool.Draft with
        { Destination = WMExportDestinationKind.SystemPicker, DestinationDirectory = firstDirectory });
        await fixture.Adapter.StartExportAsync(false, CancellationToken.None);
        var previous = controller.State.ExportTool.Results.ToArray();
        var original = Assert.Single(fixture.Sink.Saved);
        var originalBytes = await File.ReadAllBytesAsync(original.Path);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Sink.BeforeSave = async token => { started.TrySetResult(); await release.Task.WaitAsync(token); };
        var before = fixture.Host.Metrics.Snapshot();
        await controller.UpdateExportDraftAsync(controller.State.ExportTool.Draft with { DestinationDirectory = retryDirectory });
        Assert.Single(fixture.Adapter.Snapshot.RetryableFailedIds);
        var pending = fixture.Adapter.StartExportAsync(true, CancellationToken.None);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(previous, controller.State.ExportTool.Results);
            Assert.Equal(3, fixture.Sink.Attempts.Count);
        }
        finally { release.TrySetResult(); }

        var retried = Assert.Single(await pending);
        var results = controller.State.ExportTool.Results;
        Assert.Equal(new[] { media[0].Id, media[1].Id }, results.Select(row => row.MediaId));
        Assert.Equal(previous[0], results[0]);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(original.Path));
        Assert.Equal(retryDirectory, Path.GetDirectoryName(results[1].DestinationHandle));
        Assert.Equal(WMExportItemStatus.Succeeded, results[1].Status);
        var folder = fixture.Adapter.ResolveContainingFolder(retried.DestinationHandle);
        Assert.NotNull(folder);
        Assert.True(await fixture.Adapter.RevealFolderAsync(folder));
        Assert.Equal(retryDirectory, Assert.Single(fixture.External.Revealed));
        foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
            Assert.Equal(before.Calls.GetValueOrDefault(stage), fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
    }

    [AvaloniaFact]
    public async Task ClosingDuringTheSecondWritePersistsCancellationAndTheFirstSavedPhoto()
    {
        await using var fixture = await AdapterFixture.CreateAsync(2);
        var controller = fixture.Host.Controller;
        var sessionId = controller.State.SessionId!;
        var media = controller.State.Media.ToArray();
        var savingSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Sink.BeforeSave = async token =>
        {
            if (fixture.Sink.Attempts.Count != 2) return;
            using var registration = token.Register(() => canceled.TrySetResult());
            savingSecond.TrySetResult();
            await release.Task;
            token.ThrowIfCancellationRequested();
        };
        var pending = fixture.Adapter.StartExportAsync(false, CancellationToken.None);
        try
        {
            await savingSecond.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var saved = Assert.Single(fixture.Sink.Saved);
            var bytes = await File.ReadAllBytesAsync(saved.Path);
            var closing = fixture.Adapter.DisposeAsync().AsTask();
            await canceled.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(closing.IsCompleted);
            release.SetResult();
            await closing.WaitAsync(TimeSpan.FromSeconds(15));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

            var restored = await fixture.Host.Sessions.OpenAsync(sessionId);
            Assert.Equal(WMWorkspaceOpenStatus.Opened, restored.Status);
            var checkpoint = Assert.IsType<WMWorkspaceJobCheckpoint>(restored.Session!.ActiveJobCheckpoint);
            Assert.Equal(WMWorkspaceJobStatus.Canceled, checkpoint.Status);
            Assert.Equal(new[] { media[0].Id }, checkpoint.StableArtifactIds);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(saved.Path));
            Assert.Single(fixture.Sink.Saved);
        }
        finally { release.TrySetResult(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SwitchingDuringExport_PersistsCancellationAndKeepsTheFirstOutput(bool openRecent)
    {
        await using var fixture = await AdapterFixture.CreateAsync(2);
        var controller = fixture.Host.Controller;
        var previous = controller.State;
        var targetId = openRecent ? await fixture.Host.Sessions.CreateEmptyAsync() : null;
        var savingSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Sink.BeforeSave = async token =>
        {
            if (fixture.Sink.Attempts.Count != 2) return;
            using var registration = token.Register(() => canceled.TrySetResult());
            savingSecond.SetResult();
            await release.Task;
            token.ThrowIfCancellationRequested();
        };

        var pending = fixture.Adapter.StartExportAsync(false, CancellationToken.None);
        try
        {
            await savingSecond.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var saved = Assert.Single(fixture.Sink.Saved);
            var bytes = await File.ReadAllBytesAsync(saved.Path);
            var closing = fixture.Adapter.DisposeAsync().AsTask();
            await canceled.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(closing.IsCompleted);
            Assert.Equal(previous.SessionId, controller.State.SessionId);
            release.SetResult();
            await closing.WaitAsync(TimeSpan.FromSeconds(15));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            if (openRecent) Assert.True(await fixture.Host.OpenAsync(targetId!));
            else await fixture.Host.CreateAsync();
            Assert.NotEqual(previous.SessionId, controller.State.SessionId);
            if (openRecent) Assert.Equal(targetId, controller.State.SessionId);
            Assert.Empty(controller.State.ExportTool.Results);
            Assert.Empty(controller.State.Media);
            Assert.Single(fixture.Sink.Saved);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(saved.Path));

            var reopened = await fixture.Host.Sessions.OpenAsync(previous.SessionId!);
            Assert.Equal(WMWorkspaceOpenStatus.Opened, reopened.Status);
            var checkpoint = Assert.IsType<WMWorkspaceJobCheckpoint>(reopened.Session!.ActiveJobCheckpoint);
            Assert.Equal(WMWorkspaceJobStatus.Canceled, checkpoint.Status);
            Assert.Equal(new[] { previous.Media[0].Id }, checkpoint.StableArtifactIds);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [AvaloniaFact]
    public async Task RemovedFailedPhoto_RetryIsUnavailable()
    {
        await using var fixture = await AdapterFixture.CreateAsync(2);
        var controller = fixture.Host.Controller;
        fixture.Sink.FailOnce = "source-1";
        await fixture.Adapter.StartExportAsync(false, CancellationToken.None);
        Assert.Single(fixture.Adapter.Snapshot.RetryableFailedIds);
        var failed = Assert.Single(controller.State.GetRetryableExportMediaIds());
        await controller.RemoveMediaAsync([failed]);
        Assert.Empty(fixture.Adapter.Snapshot.RetryableFailedIds);
        Assert.Empty(controller.State.GetRetryableExportMediaIds());
        var oldJobId = controller.State.ActiveJob.Id;
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Adapter.StartExportAsync(true, CancellationToken.None));
        await controller.RetryFailedExportAsync();
        Assert.Equal(oldJobId, controller.State.ActiveJob.Id);
        Assert.Equal(2, fixture.Sink.Attempts.Count);
        Assert.Single(fixture.Sink.Saved);

        Assert.Empty(controller.State.History);
    }

    [AvaloniaFact]
    public async Task CancelExport_CancelsTheOwnedJobAndAllowsAnotherExport()
    {
        await using var fixture = await AdapterFixture.CreateAsync(); var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Sink.BeforeSave = async token => { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); };
        var pending = fixture.Adapter.StartExportAsync(false, CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await fixture.Adapter.CancelExportAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(fixture.Adapter.Snapshot.IsBusy);
        Assert.Empty(fixture.Sink.Saved);
        fixture.Sink.BeforeSave = null;
        await fixture.Adapter.StartExportAsync(false, CancellationToken.None);
        Assert.Single(fixture.Sink.Saved);
    }

    [AvaloniaFact]
    public async Task RunButton_ReservesOneExportWhileDurableCommandsAreQueued()
    {
        await using var fixture = await AdapterFixture.CreateAsync();
        var controller = fixture.Host.Controller;
        var queue = (WMDurableCommandQueue)typeof(WMWorkspaceController)
            .GetField("durableCommands", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller)!;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holding = queue.RunAsync(() => release.Task);
        var started = new ConcurrentDictionary<string, byte>();
        controller.Changed += Track;
        try
        {
            var pending = fixture.Adapter.StartExportAsync(false, CancellationToken.None);
            Assert.Empty(await fixture.Adapter.StartExportAsync(false, CancellationToken.None));
            Assert.False(controller.State.ExportTool.IsBusy);
            Assert.Empty(fixture.Sink.Attempts);
            var drain = queue.DrainAsync();
            release.SetResult();
            await drain.WaitAsync(TimeSpan.FromSeconds(15));
            await pending.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Single(started);
            Assert.Single(fixture.Sink.Saved);
        }
        finally
        {
            controller.Changed -= Track;
            release.TrySetResult();
            await holding;
        }

        void Track(WMWorkspaceState state)
        {
            if (state.ActiveJob is { Kind: WMWorkspaceJobKind.Export, Status: WMWorkspaceJobStatus.Running, Id: { } id })
                started.TryAdd(id, 0);
        }
    }

    [AvaloniaTheory]
    [InlineData("template")]
    [InlineData("removed")]
    public async Task QueuedExport_DoesNotReplaceResultsWhenTheRequestIsNoLongerValid(string change)
    {
        await using var fixture = await AdapterFixture.CreateAsync();
        var controller = fixture.Host.Controller;
        await fixture.Adapter.StartExportAsync(false, CancellationToken.None);
        var before = controller.State;
        var photo = Assert.Single(before.Media);
        var queue = (WMDurableCommandQueue)typeof(WMWorkspaceController)
            .GetField("durableCommands", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller)!;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holding = queue.RunAsync(() => release.Task);
        Task? removing = null;
        try
        {
            if (change == "removed") removing = controller.RemoveMediaAsync([photo.Id]);
            var export = fixture.Adapter.StartExportAsync(false, CancellationToken.None);
            if (change == "template")
            {
                var template = new WMCanvas { ID = "EXPORT-PENDING-TEMPLATE", Name = "未应用模板", LayoutSchemaVersion = 2,
                    CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 320, ReferenceHeight = 200 } };
                await controller.PreviewTemplateAsync(WMWorkspaceTemplateEdit.FromCanvas(template), WMApplyScope.Current);
            }
            Assert.False(export.IsCompleted);
            var metrics = fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key).ToArray();
            release.TrySetResult();
            if (removing is not null) await removing;
            await Assert.ThrowsAsync<InvalidOperationException>(() => export.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.Single(fixture.Sink.Attempts);
            Assert.Equal(before.ActiveJob, controller.State.ActiveJob);
            Assert.Equal(before.ExportTool.Results, controller.State.ExportTool.Results);
            foreach (var stage in new[] { WMWorkspaceMetricStage.Decode, WMWorkspaceMetricStage.Replay, WMWorkspaceMetricStage.Encode })
                Assert.Equal(metrics.FirstOrDefault(pair => pair.Key == stage).Value, fixture.Host.Metrics.Snapshot().Calls.GetValueOrDefault(stage));
            var persisted = await fixture.Host.Sessions.OpenAsync(before.SessionId!);
            Assert.Equal(before.ActiveJob.Id, persisted.Session?.ActiveJobCheckpoint?.Id);
            Assert.Equal(WMWorkspaceJobStatus.Completed, persisted.Session?.ActiveJobCheckpoint?.Status);
            Assert.Equal(change != "removed", controller.State.HasTransientEdits);
        }
        finally
        {
            release.TrySetResult();
            await holding;
            if (removing is not null) await removing;
        }
    }

    [AvaloniaFact]
    public async Task ClaimedExport_UsesTheAcceptedPhotoEvenIfItIsRemovedDuringPreparation()
    {
        await using var fixture = await AdapterFixture.CreateAsync();
        var controller = fixture.Host.Controller;
        var photo = Assert.Single(controller.State.Media);
        var gate = new ExportClaimBarrier(fixture.Host.Traces);
        var trace = typeof(WMWorkspaceController).GetField("traceStore", BindingFlags.Instance | BindingFlags.NonPublic)!;
        trace.SetValue(controller, gate);
        var exporting = Task.Run(() => controller.StartExportAsync([photo.Id]));
        try
        {
            await gate.Accepted.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(WMWorkspaceJobStatus.Running, controller.State.ActiveJob.Status);
            await controller.RemoveMediaAsync([photo.Id]);
            Assert.Empty(controller.State.Media);
            Assert.Empty(fixture.Sink.Attempts);
            gate.Continue.TrySetResult();
            await exporting.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(photo.Id, Assert.Single(controller.State.ExportTool.Results).MediaId);
            Assert.Equal(Path.ChangeExtension(photo.DisplayName, ".jpg"), Assert.Single(fixture.Sink.Saved).Name);
            Assert.Equal(WMWorkspaceJobStatus.Completed, controller.State.ActiveJob.Status);
            Assert.Empty(controller.State.Media);
        }
        finally
        {
            gate.Continue.TrySetResult();
            try { await exporting; }
            finally { trace.SetValue(controller, fixture.Host.Traces); }
        }
    }

    [AvaloniaFact]
    public async Task CancelActiveJobBeforeRendering_CancelsTheClaimedExport()
    {
        await using var fixture = await AdapterFixture.CreateAsync();
        var controller = fixture.Host.Controller;
        var photo = Assert.Single(controller.State.Media);
        var barrier = new ExportClaimBarrier(fixture.Host.Traces);
        var trace = typeof(WMWorkspaceController).GetField("traceStore", BindingFlags.Instance | BindingFlags.NonPublic)!;
        trace.SetValue(controller, barrier);
        var exporting = Task.Run(() => controller.StartExportAsync([photo.Id]));
        try
        {
            await barrier.Accepted.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await controller.CancelActiveJobAsync();
            barrier.Continue.TrySetResult();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exporting.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.Empty(fixture.Sink.Attempts);
            Assert.False(controller.State.ExportTool.IsBusy);
            Assert.Equal(WMWorkspaceJobStatus.Canceled, controller.State.ActiveJob.Status);
            var persisted = await fixture.Host.Sessions.OpenAsync(controller.State.SessionId!);
            var checkpoint = Assert.IsType<WMWorkspaceJobCheckpoint>(persisted.Session?.ActiveJobCheckpoint);
            Assert.Equal(WMWorkspaceJobStatus.Canceled, checkpoint.Status);
            Assert.Empty(checkpoint.StableArtifactIds);
        }
        finally
        {
            barrier.Continue.TrySetResult();
            try { await exporting; }
            catch (OperationCanceledException) { }
            finally { trace.SetValue(controller, fixture.Host.Traces); }
        }
    }

    [AvaloniaFact]
    public async Task CancelBeforeRendering_PersistsCanceledCheckpointWithoutSavingAndAllowsAnotherExport()
    {
        await using var fixture = await AdapterFixture.CreateAsync();
        var controller = fixture.Host.Controller;
        var before = fixture.Host.Metrics.Snapshot().Calls;
        var canceledBeforeRendering = false;
        controller.Changed += CancelWhenCheckpointAppears;
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Adapter.StartExportAsync(false, CancellationToken.None));
            Assert.True(canceledBeforeRendering);
            Assert.False(controller.State.ExportTool.IsBusy);
            Assert.Empty(fixture.Sink.Attempts);
            var saved = await fixture.Host.Sessions.OpenAsync(controller.State.SessionId!);
            Assert.Equal(WMWorkspaceJobStatus.Canceled, saved.Session?.ActiveJobCheckpoint?.Status);
            Assert.Equal(before.OrderBy(pair => pair.Key), fixture.Host.Metrics.Snapshot().Calls.OrderBy(pair => pair.Key));
        }
        finally { controller.Changed -= CancelWhenCheckpointAppears; }
        await fixture.Adapter.StartExportAsync(false, CancellationToken.None);
        Assert.Single(fixture.Sink.Saved);

        void CancelWhenCheckpointAppears(WMWorkspaceState state)
        {
            if (canceledBeforeRendering || !state.ExportTool.IsBusy || state.Activity == WMWorkspaceActivity.Exporting) return;
            canceledBeforeRendering = true;
            _ = fixture.Adapter.CancelExportAsync();
        }
    }

    [AvaloniaFact]
    public async Task FolderPickerErrorAfterSessionReplacement_DoesNotShowAnErrorInTheNewWorkspace()
    {
        await using var fixture = await AdapterFixture.CreateAsync();
        var response = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.External.Pick = () => response.Task;
        var pending = fixture.Adapter.SetDestinationAsync(WMExportDestinationKind.SystemPicker);
        await fixture.Host.CreateAsync();
        response.SetException(new IOException("stale-folder-error"));
        Assert.False(await pending);
        Assert.Null(fixture.Host.Controller.State.ErrorMessage);
        Assert.Empty(fixture.Sink.Attempts);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingFolderPicker_IsSingleAndPreservesLatestDraftOrCancellation(bool cancel)
    {
        await using var fixture = await AdapterFixture.CreateAsync();
        var response = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.External.Pick = () => response.Task;
        var pending = fixture.Adapter.SetDestinationAsync(WMExportDestinationKind.SystemPicker);
        Assert.False(await fixture.Adapter.SetDestinationAsync(WMExportDestinationKind.SystemPicker));
        Assert.Equal(1, fixture.External.Picks);
        await fixture.Adapter.UpdateDraftAsync(fixture.Host.Controller.State.ExportTool.Draft with { Quality = 87 });
        var directory = Path.Combine(fixture.Root, "picked");
        response.SetResult(cancel ? null : directory);
        Assert.Equal(!cancel, await pending);
        var draft = fixture.Host.Controller.State.ExportTool.Draft;
        Assert.Equal(87, draft.Quality);
        Assert.Equal(cancel ? WMExportDestinationKind.PlatformDefault : WMExportDestinationKind.SystemPicker, draft.Destination);
        Assert.Equal(cancel ? null : directory, draft.DestinationDirectory);
        Assert.Empty(fixture.Sink.Attempts);
    }

    [AvaloniaFact]
    public async Task ExportFolderPicker_UsesTheLatestCheckedPhotosAndQuality()
    {
        await using var fixture = await AdapterFixture.CreateAsync(2);
        var controller = fixture.Host.Controller;
        var photos = controller.State.Media.ToArray();
        var response = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.External.Pick = () => response.Task;
        var directory = Path.Combine(fixture.Root, "chosen");
        try
        {
            await controller.ToggleMediaSelectionAsync(photos[1].Id);
            await controller.UpdateExportDraftAsync(controller.State.ExportTool.Draft with { Destination = WMExportDestinationKind.SystemPicker });
            var pending = fixture.Adapter.StartExportAsync(false, CancellationToken.None);
            Assert.Equal(1, fixture.External.Picks);
            await controller.ToggleMediaSelectionAsync(photos[0].Id);
            await controller.ToggleMediaSelectionAsync(photos[1].Id);
            await fixture.Adapter.UpdateDraftAsync(controller.State.ExportTool.Draft with { Quality = 84 });
            response.TrySetResult(directory);
            await pending.WaitAsync(TimeSpan.FromSeconds(15));
            var result = Assert.Single(controller.State.ExportTool.Results);
            Assert.Equal(photos[1].Id, result.MediaId);
            Assert.Equal(Path.ChangeExtension(photos[1].DisplayName, ".jpg"), Assert.Single(fixture.Sink.Saved).Name);
            Assert.Equal(directory, Assert.Single(fixture.Sink.Saved).Directory);
            Assert.Equal(84, controller.State.ExportTool.Draft.Quality);
        }
        finally { response.TrySetResult(null); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateFolderSelection_CannotOverrideDefaultChoiceOrANewSession(bool newSession)
    {
        await using var fixture = await AdapterFixture.CreateAsync();
        var response = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.External.Pick = () => response.Task;
        var pending = fixture.Adapter.SetDestinationAsync(WMExportDestinationKind.SystemPicker);
        if (newSession) await fixture.Host.CreateAsync();
        else Assert.True(await fixture.Adapter.SetDestinationAsync(WMExportDestinationKind.PlatformDefault));

        response.SetResult(Path.Combine(fixture.Root, "late"));
        Assert.False(await pending);
        var draft = fixture.Host.Controller.State.ExportTool.Draft;
        Assert.Equal(WMExportDestinationKind.PlatformDefault, draft.Destination);
        Assert.Null(draft.DestinationDirectory);
        Assert.Empty(fixture.Sink.Attempts);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingExport_RejectsALatePickerResultWithoutSaving(bool triggeredByExport)
    {
        await using var fixture = await AdapterFixture.CreateAsync();
        var response = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.External.Pick = () => response.Task;
        await fixture.Adapter.UpdateDraftAsync(fixture.Host.Controller.State.ExportTool.Draft with
        {
            Destination = WMExportDestinationKind.SystemPicker
        });
        Task pending = triggeredByExport
            ? fixture.Adapter.StartExportAsync(false, CancellationToken.None)
            : fixture.Adapter.SetDestinationAsync(WMExportDestinationKind.SystemPicker);
        Assert.Equal(1, fixture.External.Picks);
        try
        {
            await fixture.Adapter.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            response.SetResult(Path.Combine(fixture.Root, "late"));
            if (triggeredByExport) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            else await pending;
            Assert.Null(fixture.Host.Controller.State.ExportTool.Draft.DestinationDirectory);
            Assert.Empty(fixture.Sink.Attempts);
        }
        finally { response.TrySetResult(null); }
    }

    [AvaloniaFact]
    public async Task NewWorkspace_DoesNotWaitForAnExportFolderPickerOrUseItsLateResult()
    {
        await using var fixture = await AdapterFixture.CreateAsync();
        var controller = fixture.Host.Controller;
        var original = controller.State.SessionId;
        var pick = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.External.Pick = () => pick.Task;
        try
        {
            await controller.UpdateExportDraftAsync(controller.State.ExportTool.Draft with { Destination = WMExportDestinationKind.SystemPicker });
            var pending = fixture.Adapter.StartExportAsync(false, CancellationToken.None);
            Assert.Equal(1, fixture.External.Picks);
            await fixture.Host.CreateAsync();
            Assert.NotEqual(original, controller.State.SessionId);
            Assert.False(pending.IsCompleted);

            pick.SetResult(Path.Combine(fixture.Root, "late"));
            Assert.Empty(await pending);
            Assert.Null(controller.State.ExportTool.Draft.DestinationDirectory);
            Assert.Empty(fixture.Sink.Attempts);
        }
        finally { pick.TrySetResult(null); }
    }

    private static WMWorkspaceState State() => new() { Media = [new WMWorkspaceMedia { Id = "photo", DisplayName = "photo.jpg", OriginalReference = "photo.jpg", Artifact = new WMImageArtifact { Id = "source", FilePath = "photo.jpg" } }] };
    private static Rect Bounds(Visual control, Visual root) => new(control.TranslatePoint(default, root)!.Value, control.Bounds.Size);
    private static bool Matches(Button button, string label) => AutomationProperties.GetName(button) == label
        || AutomationProperties.GetName(button) == "导出选中图片" && button.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == label);
    private static Button ByName(Control root, string label) { root.UpdateLayout(); return root.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && Matches(button, label)); }
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private sealed class AdapterFixture : IAsyncDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "watermark-export", Guid.NewGuid().ToString("N"));
        public External External { get; } = new();
        public Sink Sink { get; }
        public WMNativeWorkspaceHost Host { get; }
        public WatermarkDesktopExportAdapter Adapter { get; private set; } = null!;

        private AdapterFixture()
        {
            Sink = new Sink(Path.Combine(Root, "outputs"));
            Host = new WMNativeWorkspaceHost(Root, exportSink: Sink, watermarkOnly: true);
        }

        public static async Task<AdapterFixture> CreateAsync(int count = 1)
        {
            var fixture = new AdapterFixture();
            try
            {
                await fixture.Host.CreateAsync();
                using var bitmap = new SKBitmap(240, 160);
                bitmap.Erase(SKColors.Coral);
                using var image = SKImage.FromBitmap(bitmap);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                var bytes = data.ToArray();
                var sources = Enumerable.Range(0, count).Select(index => new WMPhotoImportSource(
                    $"source-{index}.png", _ => Task.FromResult<Stream>(new MemoryStream(bytes, writable: false)))).ToArray();
                await fixture.Host.Controller.ImportMediaAsync(sources);
                fixture.Adapter = new WatermarkDesktopExportAdapter(fixture.Host, fixture.External);
                return fixture;
            }
            catch
            {
                await fixture.DisposeAsync();
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Adapter is not null) await Adapter.DisposeAsync();
            await Host.DisposeAsync();
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
        }
    }

    private sealed class External : IWMExternalActionService
    {
        public int Picks; public string? Directory; public Func<Task<string?>>? Pick; public List<string> Revealed { get; } = [];
        public Task<string?> PickFolderAsync() { Picks++; return Pick?.Invoke() ?? Task.FromResult(Directory); }
        public string? ResolveContainingFolder(string? path) => path is null ? null : Path.GetDirectoryName(path);
        public Task<bool> RevealFolderAsync(string path) { Revealed.Add(path); return Task.FromResult(true); }
        public Task OpenUrlAsync(string url) => throw new InvalidOperationException("Unexpected external navigation");
        public Task CopyTextAsync(string text) => throw new InvalidOperationException("Unexpected clipboard request");
    }

    private sealed class ExportClaimBarrier(IWMWorkspaceTraceStore inner) : IWMWorkspaceTraceStore
    {
        public TaskCompletionSource Accepted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task RecordLogAsync(WMDiagnosticLogEvent log, CancellationToken token = default)
        {
            if (log.EventName == "workspace-command-completed" && log.Properties?.GetValueOrDefault("command") == "RunExportJobAsync")
            {
                // The checkpoint is persisted and the durable queue is free, but rendering has not begun.
                Accepted.TrySetResult();
                Continue.Task.Wait(TimeSpan.FromSeconds(20));
            }
            return inner.RecordLogAsync(log, token);
        }

        public Task RecordAsync(WMWorkspaceTraceEvent trace, CancellationToken token = default) => inner.RecordAsync(trace, token);
        public Task<IReadOnlyList<WMWorkspaceTraceEvent>> ReadLatestAsync(int take = 100, CancellationToken token = default) => inner.ReadLatestAsync(take, token);
        public Task<IReadOnlyList<WMDiagnosticLogEvent>> ReadLatestLogsAsync(int take = 200, CancellationToken token = default) => inner.ReadLatestLogsAsync(take, token);
        public Task<string> CreateReportAsync(WMImagingDiagnosticSnapshot? imaging = null, CancellationToken token = default) => inner.CreateReportAsync(imaging, token);
        public Task ClearAsync(CancellationToken token = default) => inner.ClearAsync(token);
    }
    private sealed record Saved(string Name, string Path, WMExportFormat Format, WMExportDestinationKind Destination, string? Directory);
    private sealed class Sink(string root) : IWMExportSink
    {
        public ConcurrentQueue<Saved> Attempts { get; } = new(); public ConcurrentQueue<Saved> Saved { get; } = new(); public string? FailOnce; public Func<CancellationToken, Task>? BeforeSave;
        public bool SaveToRequestedDirectory;
        public Task<string> SaveAsync(string renderedPath, string name, WMExportFormat format, WMExportDestinationKind destination, CancellationToken token = default) => SaveAsync(renderedPath, name, format, destination, null, token);
        public async Task<string> SaveAsync(string renderedPath, string name, WMExportFormat format, WMExportDestinationKind destination, string? directory, CancellationToken token = default)
        {
            var targetRoot = SaveToRequestedDirectory && directory is not null ? directory : root;
            var saved = new Saved(name, Path.Combine(targetRoot, Guid.NewGuid().ToString("N") + "-" + name), format, destination, directory); Attempts.Enqueue(saved);
            if (BeforeSave is { } wait) await wait(token);
            if (FailOnce is { } fail && name.Contains(fail, StringComparison.Ordinal)) { FailOnce = null; throw new IOException("Synthetic save failure"); }
            Directory.CreateDirectory(targetRoot); await using var source = File.OpenRead(renderedPath); await using var output = File.Create(saved.Path); await source.CopyToAsync(output, token); Saved.Enqueue(saved); return saved.Path;
        }
    }
}
