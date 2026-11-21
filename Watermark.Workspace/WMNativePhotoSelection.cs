namespace Watermark.Razor.Workspace;

/// <summary>Owns picked files until cancellation or transfer through the canonical poster importer.</summary>
public sealed class WMNativePhotoSelection : IAsyncDisposable
{
    private readonly List<IWMPhotoImportSource> sources;
    private bool disposed;
    public WMNativePhotoSelection(IEnumerable<IWMPhotoImportSource> sources) =>
        this.sources = sources.Select(source => (IWMPhotoImportSource)new Lease(source)).ToList();
    public IReadOnlyList<IWMPhotoImportSource> Sources => sources.AsReadOnly();
    public bool Move(int from, int to)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (from < 0 || to < 0 || from >= sources.Count || to >= sources.Count || from == to) return false;
        var source = sources[from]; sources.RemoveAt(from); sources.Insert(to, source); return true;
    }
    public async Task ReplaceAsync(int index, IWMPhotoImportSource source)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var previous = sources[index]; sources[index] = new Lease(source);
        await previous.DisposeAsync().ConfigureAwait(false);
    }
    public async ValueTask DisposeAsync()
    {
        if (disposed) return; disposed = true;
        foreach (var source in sources) await source.DisposeAsync().ConfigureAwait(false);
        sources.Clear();
    }
    // The controller owns imported sources too. A canceled command may never reach its importer;
    // this lease covers both paths without closing an OS picker handle twice.
    private sealed class Lease(IWMPhotoImportSource source) : IWMPhotoImportSource
    {
        private int disposed;
        public string DisplayName => source.DisplayName;
        public string? MimeType => source.MimeType;
        public ValueTask<Stream> OpenReadAsync(CancellationToken token)
        { ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this); return source.OpenReadAsync(token); }
        public ValueTask DisposeAsync() => Interlocked.Exchange(ref disposed, 1) == 0 ? source.DisposeAsync() : ValueTask.CompletedTask;
    }
}
