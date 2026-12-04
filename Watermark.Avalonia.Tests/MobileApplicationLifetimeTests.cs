using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Watermark.MobileUI;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileApplicationLifetimeTests
{
    private sealed class AsyncPage : UserControl, IMobileAsyncPage
    {
        public readonly TaskCompletionSource Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task PendingDisposal => Completion.Task; public int Disposals;
        public void Dispose() => Disposals++;
    }
    [AvaloniaFact]
    public async Task ShellDrainsRetiredPagesAndEveryRetainedRootBeforeCompletingAsyncDisposal()
    {
        var menu = new AsyncPage(); var shell = new MobilePageNavigator(menu);
        var retired = new AsyncPage(); Assert.True(shell.Push(retired)); Assert.True(await shell.BackAsync()); Assert.Equal(1, retired.Disposals);
        var active = new AsyncPage(); Assert.True(shell.Push(active));
        shell.Dispose(); Assert.False(shell.PendingDisposal.IsCompleted); Assert.Equal(1, active.Disposals); Assert.Equal(1, menu.Disposals);
        active.Completion.SetResult(); menu.Completion.SetResult(); Assert.False(shell.PendingDisposal.IsCompleted);
        retired.Completion.SetResult(); await shell.DisposeAsync(); Assert.Equal(1, retired.Disposals); Assert.Equal(1, active.Disposals);
    }
    [AvaloniaFact]
    public async Task APageReleaseFailureStillWaitsForTheOtherPageAndIsReportedAfterBothSettle()
    {
        var home = new AsyncPage(); var child = new AsyncPage(); var shell = new MobilePageNavigator(home); shell.Push(child); shell.Dispose();
        child.Completion.SetException(new IOException("child release failed")); await Task.Yield(); Assert.False(shell.PendingDisposal.IsCompleted);
        home.Completion.SetResult(); var error = await Assert.ThrowsAsync<AggregateException>(() => shell.PendingDisposal);
        Assert.Equal("child release failed", Assert.Single(error.InnerExceptions).Message); Assert.Equal(1, home.Disposals); Assert.Equal(1, child.Disposals);
    }
}
