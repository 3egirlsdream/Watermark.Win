namespace Watermark.MobileUI;

/// <summary>Registers UI-owned work before invoking callbacks, including callbacks that close their owner.</summary>
internal sealed class MobileTaskGroup
{
    private readonly HashSet<Task> pending = [];
    public Task Run(Func<Task> work) => Run(async () => { await work(); return true; });
    public Task<T> Run<T>(Func<Task<T>> work)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending.Add(completion.Task); _ = Execute(); return completion.Task;
        async Task Execute()
        {
            try { completion.TrySetResult(await work()); }
            catch (OperationCanceledException ex) { completion.TrySetCanceled(ex.CancellationToken); }
            catch (Exception ex) { completion.TrySetException(ex); }
            finally { pending.Remove(completion.Task); }
        }
    }
    public async Task DrainAsync()
    {
        while (pending.Count > 0)
        {
            try { await Task.WhenAll(pending.ToArray()); } catch { /* Command owners report their own errors. */ }
            await Task.Yield();
        }
    }
}
