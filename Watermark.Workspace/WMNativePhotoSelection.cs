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
        // The caller transfers ownership even when this selection was closed meanwhile.
        if(disposed||index<0||index>=sources.Count)
        {
            await source.DisposeAsync().ConfigureAwait(false);
            ObjectDisposedException.ThrowIf(disposed,this);
            throw new ArgumentOutOfRangeException(nameof(index));
        }
        var previous = sources[index]; sources[index] = new Lease(source);
        await previous.DisposeAsync().ConfigureAwait(false);
    }
    public async ValueTask DisposeAsync()
    {
        if (disposed) return; disposed = true;
        var owned=sources.ToArray();sources.Clear();
        await DisposeSourcesAsync(owned).ConfigureAwait(false);
    }
    public static async ValueTask DisposeSourcesAsync(IEnumerable<IWMPhotoImportSource> sources)
    {
        List<Exception>? errors=null;
        foreach(var source in sources)try{await source.DisposeAsync().ConfigureAwait(false);}catch(Exception error){(errors??=[]).Add(error);}
        if(errors is{Count:1})System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(errors[0]).Throw();
        if(errors is{Count:>1})throw new AggregateException(errors);
    }
    // The controller owns imported sources too. A canceled command may never reach its importer;
    // this lease covers both paths without closing an OS picker handle twice.
    private sealed class Lease(IWMPhotoImportSource source) : IWMPhotoImportSource
    {
        private int disposed;
        public string? LocalPath => source.LocalPath;
        public string DisplayName => source.DisplayName;
        public string? MimeType => source.MimeType;
        public ValueTask<Stream> OpenReadAsync(CancellationToken token)
        { ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this); return source.OpenReadAsync(token); }
        public ValueTask DisposeAsync() => Interlocked.Exchange(ref disposed, 1) == 0 ? source.DisposeAsync() : ValueTask.CompletedTask;
    }
}
