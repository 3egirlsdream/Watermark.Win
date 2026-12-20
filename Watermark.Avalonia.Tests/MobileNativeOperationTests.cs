using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Watermark.MobileUI;
using Watermark.MobileUI.Studios;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileNativeOperationTests
{
    [AvaloniaFact]
    public async Task ShutdownCancelsQueuedRequestsAndWaitsForTheActualActiveCallbackAndCleanup()
    {
        var scope = new MobileNativeOperationScope(); var returned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleaned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var cleaning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0; CancellationToken active = default;
        var first = scope.RunAsync(async token => { calls++; active = token; try { await returned.Task; return 17; } finally { cleaning.SetResult(); await cleaned.Task; } });
        var second = scope.RunAsync(_ => { calls++; return Task.FromResult(99); }); Assert.Equal(1, calls);
        var closing = scope.DisposeAsync().AsTask(); Assert.True(active.IsCancellationRequested); Assert.False(closing.IsCompleted);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second); returned.SetResult(); await cleaning.Task;
        Assert.False(first.IsCompleted); Assert.False(closing.IsCompleted); cleaned.SetResult();
        Assert.Equal(17, await first); await closing; Assert.Equal(1, calls); await scope.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => scope.RunAsync(_ => Task.FromResult(0)));
    }
    [AvaloniaFact]
    public async Task AnActiveCancellationCompletesOnlyAfterItsOwnedModalCleanup()
    {
        await using var scope = new MobileNativeOperationScope(); using var cancel = new CancellationTokenSource();
        var cleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var dismissing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = scope.RunAsync(async token => { try { await Task.Delay(Timeout.Infinite, token); return true; } finally { dismissing.SetResult(); await cleanup.Task; } }, cancel.Token);
        cancel.Cancel(); await dismissing.Task; Assert.False(request.IsCompleted); var launched = false;
        var next = scope.RunAsync(_ => { launched = true; return Task.FromResult(true); }); Assert.False(launched);
        cleanup.SetResult(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request); Assert.True(await next); Assert.True(launched);
    }
    [AvaloniaFact]
    public async Task FailingAndAlreadyCanceledRequestsDoNotKeepThePresentationSlot()
    {
        await using var scope = new MobileNativeOperationScope(); using var cancel = new CancellationTokenSource(); cancel.Cancel(); var launches = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.RunAsync(_ => { launches++; return Task.FromResult(1); }, cancel.Token));
        await Assert.ThrowsAsync<IOException>(() => scope.RunAsync<int>(_ => throw new IOException("provider failure")));
        Assert.Equal(3, await scope.RunAsync(_ => { launches++; return Task.FromResult(3); })); Assert.Equal(1, launches);
    }
    [AvaloniaFact]
    public async Task ACallbackCanCloseItsOwnerWithoutEscapingTheRegisteredDrain()
    {
        var scope = new MobileNativeOperationScope(); Task? closing = null; var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = scope.RunAsync(async _ => { closing = scope.DisposeAsync().AsTask(); await finish.Task; return 1; });
        Assert.NotNull(closing); Assert.False(closing.IsCompleted); finish.SetResult(); Assert.Equal(1, await request); await closing;
    }
    [AvaloniaFact]
    public async Task APlatformCancellationFailureStillDrainsTheRealRequestBeforeReportingTheError()
    {
        var scope = new MobileNativeOperationScope(); var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = scope.RunAsync(async token => { using var registration = token.Register(() => throw new IOException("native cancel failed")); await finish.Task; return 1; });
        var closing = scope.DisposeAsync().AsTask(); Assert.False(closing.IsCompleted); finish.SetResult(); Assert.Equal(1, await request);
        var failure = await Assert.ThrowsAsync<AggregateException>(() => closing); Assert.IsType<IOException>(Assert.Single(failure.Flatten().InnerExceptions));
    }
    [AvaloniaFact]
    public async Task ProviderSourceRetainsTheExactBytesAndReleasesOnlyItsPrivateStagingDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-ios-files-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var original = Path.Combine(root, "original.dng"); var bytes = Enumerable.Range(0, 65536).Select(value => (byte)value).ToArray(); await File.WriteAllBytesAsync(original, bytes);
            var first = MobileTemporaryFile.Create(root, "original.dng"); var second = MobileTemporaryFile.Create(root, "original.dng");
            File.Copy(original, first.Path); File.Copy(original, second.Path); var source = first.AsPhotoSource("image/x-adobe-dng");
            Assert.Equal("original.dng", source.DisplayName); await using (var input = await source.OpenReadAsync(default))
            { using var output = new MemoryStream(); await input.CopyToAsync(output); Assert.Equal(bytes, output.ToArray()); }
            await source.DisposeAsync(); Assert.False(File.Exists(first.Path)); Assert.True(File.Exists(second.Path)); Assert.Equal(bytes, await File.ReadAllBytesAsync(original));
            await Assert.ThrowsAsync<ObjectDisposedException>(() => source.OpenReadAsync(default).AsTask());
            await second.DisposeAsync(); await first.DisposeAsync(); Assert.Single(Directory.GetFiles(root)); Assert.Empty(Directory.GetDirectories(root));
        }
        finally { Directory.Delete(root, true); }
    }
    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    public void InvalidStagingNamesCannotOwnTheParentDirectory(string name)
    {
        var root = Path.Combine(Path.GetTempPath(), "watermark-ios-invalid-" + Guid.NewGuid().ToString("N"));
        Assert.Throws<ArgumentException>(() => MobileTemporaryFile.Create(root, name)); Assert.False(Directory.Exists(root));
    }
}

public sealed partial class MobileProfileAccountTests
{
    [AvaloniaFact]
    public async Task ApplicationSuspensionCommitsTheFocusedTemplateNameAndFlushesWithoutAnotherScene()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, _) = await LegacyTemplateDraftAsync(f); await f.OpenDraftAsync(id); var page = Assert.IsType<MobileWatermarkStudioPage>(f.Navigation.CurrentPage);
        page.Editor.Select(null); Assert.True(await page.OpenToolAsync("canvas")); await page.WaitForRenderAsync(); f.Window.UpdateLayout();
        var name = Assert.Single(page.GetVisualDescendants().OfType<TextBox>(), input => AutomationProperties.GetName(input) == "模板名称");
        name.Focus(); name.Text = "后台前最后输入"; var metrics = page.Metrics;
        await f.View.SuspendAsync(); Assert.Same(page, f.Navigation.CurrentPage); Assert.Equal(metrics, page.Metrics);
        var manifest = (await f.Workspace.Sessions.OpenAsync(id)).Session!;
        Assert.Equal("后台前最后输入", WMTemplateEditorState.Restore(page.Editor.Draft, manifest.TemplateDraft!.EditorState).Draft.Name);
        Assert.True(page.IsDirty); Assert.Equal(0, f.Workspace.Metrics.Snapshot().Calls.GetValueOrDefault(WMWorkspaceMetricStage.Decode));
    }
    [AvaloniaFact]
    public async Task ApplicationSuspensionKeepsAnUnfinishedCanvasGestureOutOfTheDurableHistory()
    {
        await using var f = await ApplicationFixture.CreateAsync(); await f.View.Privacy.PendingStartup;
        var (id, _) = await LegacyTemplateDraftAsync(f); await f.OpenDraftAsync(id); var page = Assert.IsType<MobileWatermarkStudioPage>(f.Navigation.CurrentPage);
        page.Editor.BeginTransaction("尚未结束的交互"); page.Editor.Mutate("移动", () => WMControlTree.Find(page.Editor.Draft, "LINE")!.Style.Left = WMStyleLength.Percent(90));
        await f.View.SuspendAsync(); var manifest = (await f.Workspace.Sessions.OpenAsync(id)).Session!;
        Assert.Equal(10, WMControlTree.Find(WMTemplateEditorState.Restore(page.Editor.Draft, manifest.TemplateDraft!.EditorState).Draft, "LINE")!.Style.Left!.Value);
        page.Editor.CancelTransaction();
    }
}
