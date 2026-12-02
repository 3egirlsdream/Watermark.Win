namespace Watermark.Razor.Workspace;

/// <summary>Serializes operations for the same key while retaining only active holders and waiters.</summary>
internal sealed class WMKeyedSemaphore
{
    private sealed class Entry
    {
        public readonly SemaphoreSlim Semaphore = new(1, 1);
        public int Users;
    }

    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);

    public async ValueTask<IDisposable> AcquireAsync(string key, CancellationToken token)
    {
        Entry entry;
        lock (entries)
        {
            if (!entries.TryGetValue(key, out entry!))
                entries.Add(key, entry = new Entry());
            entry.Users++;
        }
        try
        {
            await entry.Semaphore.WaitAsync(token).ConfigureAwait(false);
            return new Lease(this, key, entry);
        }
        catch
        {
            Release(key, entry);
            throw;
        }
    }

    private void Release(string key, Entry entry)
    {
        lock (entries)
        {
            if (--entry.Users != 0) return;
            entries.Remove(key);
            entry.Semaphore.Dispose();
        }
    }

    private sealed class Lease(WMKeyedSemaphore owner, string key, Entry entry) : IDisposable
    {
        private WMKeyedSemaphore? semaphore = owner;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref semaphore, null) is not { } current) return;
            entry.Semaphore.Release();
            current.Release(key, entry);
        }
    }
}
