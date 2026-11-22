using Watermark.MobileUI;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class MobileActivityRequestTests
{
    [Fact]
    public async Task NativeCallbacksUseDistinctIdsAcrossPickerKindsAndCanCompleteOutOfOrder()
    {
        using var photos = new MobileActivityRequests<string>(); using var permission = new MobileActivityRequests<bool>(); var first = 0; var second = 0;
        var photo = photos.RequestAsync(id => first = id); var allowed = permission.RequestAsync(id => second = id);
        Assert.NotEqual(first, second); Assert.InRange(first, 1000, 19999); Assert.InRange(second, 1000, 19999);
        Assert.True(permission.Complete(second, true)); Assert.True(await allowed); Assert.False(photo.IsCompleted);
        Assert.True(photos.Complete(first, "content://photo")); Assert.Equal("content://photo", await photo); Assert.False(photos.Complete(first, "duplicate"));
    }
    [Fact]
    public async Task CancelingAPickerRetiresItsIdAndItsLateResultCannotCompleteTheNextPicker()
    {
        using var requests = new MobileActivityRequests<string>(); using var cancellation = new CancellationTokenSource(); var old = 0; var next = 0;
        var abandoned = requests.RequestAsync(id => old = id, cancellation.Token); cancellation.Cancel();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned); Assert.Equal(cancellation.Token, error.CancellationToken);
        var current = requests.RequestAsync(id => next = id); Assert.NotEqual(old, next); Assert.False(requests.Complete(old, "stale")); Assert.False(current.IsCompleted);
        requests.Complete(next, "new"); Assert.Equal("new", await current);
    }
    [Fact]
    public async Task DestroyedActivityCancelsEveryRequestAndItsResultsCannotReachARecreatedActivity()
    {
        var old = new MobileActivityRequests<string>(); var firstId = 0; var secondId = 0;
        var first = old.RequestAsync(id => firstId = id); var second = old.RequestAsync(id => secondId = id); old.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        Assert.Throws<ObjectDisposedException>(() => { _ = old.RequestAsync(_ => { }); });
        using var fresh = new MobileActivityRequests<string>(); var freshId = 0; var current = fresh.RequestAsync(id => freshId = id);
        Assert.False(fresh.Complete(firstId, "old")); Assert.False(fresh.Complete(secondId, "old")); Assert.False(current.IsCompleted);
        fresh.Complete(freshId, "current"); Assert.Equal("current", await current);
    }
    [Fact]
    public async Task LaunchFailureAndReentrantCancellationDoNotLeaveARequestOrBlockRetry()
    {
        using var requests = new MobileActivityRequests<string>(); var failedId = 0;
        var failed = requests.RequestAsync(id => { failedId = id; throw new IOException("no gallery"); });
        Assert.Equal("no gallery", (await Assert.ThrowsAsync<IOException>(() => failed)).Message); Assert.False(requests.IsPending(failedId));
        using var cancellation = new CancellationTokenSource(); var canceled = requests.RequestAsync(id => { cancellation.Cancel(); Assert.False(requests.Complete(id, "late")); }, cancellation.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        var valid = requests.RequestAsync(id => requests.Complete(id, "retried")); Assert.Equal("retried", await valid);
    }
    [Fact]
    public void AlreadyCanceledRequestNeverLaunchesNativeUi()
    {
        using var requests = new MobileActivityRequests<string>(); using var cancellation = new CancellationTokenSource(); cancellation.Cancel(); var launches = 0;
        Assert.ThrowsAny<OperationCanceledException>(() => { _ = requests.RequestAsync(_ => launches++, cancellation.Token); }); Assert.Equal(0, launches);
    }
}
