namespace Watermark.MobileUI;

/// <summary>UI-owned platform requests share one presentation slot and drain their actual cleanup before shutdown.</summary>
public sealed class MobileNativeOperationScope : IAsyncDisposable
{
    private readonly MobileTaskGroup work = new();
    private readonly SemaphoreSlim serial = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private Task? closing;
    public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(closing is not null, this);
        return work.Run(async () =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
            await serial.WaitAsync(linked.Token);
            try { linked.Token.ThrowIfCancellationRequested(); return await action(linked.Token); }
            finally { serial.Release(); }
        });
    }
    public ValueTask DisposeAsync()
    {
        if (closing is not null) return new(closing);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); closing = completion.Task;
        Exception? cancellationFailure = null;
        try { lifetime.Cancel(); } catch (Exception ex) { cancellationFailure = ex; }
        _ = Close(); return new(closing);
        async Task Close()
        {
            try { await work.DrainAsync(); if (cancellationFailure is not null) completion.TrySetException(cancellationFailure); else completion.TrySetResult(); }
            catch (Exception ex) { completion.TrySetException(ex); }
            finally { serial.Dispose(); lifetime.Dispose(); }
        }
    }
}
