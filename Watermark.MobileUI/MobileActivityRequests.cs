namespace Watermark.MobileUI;

/// <summary>Owns native Activity callbacks. Canceled requests retire their ID so a late result cannot complete a newer picker.</summary>
public sealed class MobileActivityRequests<T> : IDisposable
{
    private readonly object gate = new();
    private readonly Dictionary<int, TaskCompletionSource<T>> pending = [];
    private bool disposed;
    public Task<T> RequestAsync(Action<int> launch, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested(); var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously); int id;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            id = MobileActivityRequestIds.Next(); pending.Add(id, completion);
        }
        _ = Execute(); return completion.Task;
        async Task Execute()
        {
            using var cancellation = token.Register(() => Cancel(id, token));
            try { if (!completion.Task.IsCompleted) launch(id); }
            catch (Exception ex) { Fail(id, ex); }
            try { await completion.Task; } catch { /* The caller owns the result; keep registration alive until settlement. */ }
        }
    }
    public bool IsPending(int id) { lock (gate) return pending.ContainsKey(id); }
    public bool Complete(int id, T result)
    {
        TaskCompletionSource<T>? completion; lock (gate) pending.Remove(id, out completion);
        return completion?.TrySetResult(result) == true;
    }
    public void Fail(int id, Exception error)
    { TaskCompletionSource<T>? completion; lock (gate) pending.Remove(id, out completion); completion?.TrySetException(error); }
    private void Cancel(int id, CancellationToken token)
    { TaskCompletionSource<T>? completion; lock (gate) pending.Remove(id, out completion); completion?.TrySetCanceled(token); }
    public void Dispose()
    {
        TaskCompletionSource<T>[] abandoned;
        lock (gate) { if (disposed) return; disposed = true; abandoned = pending.Values.ToArray(); pending.Clear(); }
        foreach (var completion in abandoned) completion.TrySetCanceled();
    }
}
internal static class MobileActivityRequestIds
{
    // Avalonia.Android 11.3.23 reserves its picker/permission IDs from 20000 upwards.
    private static int next = 999;
    public static int Next()
    {
        var id = Interlocked.Increment(ref next);
        if (id >= 20000) throw new InvalidOperationException("系统选择器请求次数已达上限，请重新启动应用。");
        return id;
    }
}
