using Avalonia.Media.Imaging;
using SkiaSharp;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>Workspace and its instance editor share one decoded bitmap per published artifact.</summary>
public sealed class NativePreviewBitmapCache : IDisposable
{
    private readonly object gate = new();
    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> aliases = new(StringComparer.Ordinal);
    private readonly long budget;
    private readonly int maxEntries;
    private long bytes, sequence;
    private bool disposed;
    private sealed class Entry(Bitmap bitmap, long size, string sourceKey) { public string SourceKey = sourceKey; public Bitmap Bitmap=bitmap; public long Size=size, Stamp; public int Users; }
    public int DecodeCount { get; private set; }
    public int Count { get { lock(gate)return entries.Count; } }
    public long ResidentBytes { get { lock(gate)return bytes; } }
    public NativePreviewBitmapCache(long budgetBytes = 32L * 1024 * 1024, int maxEntries = 24)
    {
        budget = Math.Max(0, budgetBytes);
        this.maxEntries = Math.Max(0, maxEntries);
    }

    public Lease? Acquire(string key, Func<Stream?> open) => Acquire(key, open, decodeEdge: null);

    public Lease? AcquireThumbnail(string key, Func<Stream?> open, int maximumEdge)
    {
        try { return Acquire(key, open, maximumEdge); }
        catch (IOException) { return null; }
        catch (ArgumentException) { return null; }
    }

    // A larger cached photo also serves smaller thumbnails and the details panel.
    private static readonly int[] PhotoEdges = [160, 320, 640, 960];
    public Lease? AcquirePhotoThumbnail(string key, Func<Stream?> open, int edge)
    {
        lock (gate)
        {
            foreach (var size in PhotoEdges)
            {
                var candidate = $"photo:{size}:{key}";
                if (!entries.TryGetValue(candidate, out var entry)) continue;
                var decoded = entry.Bitmap.PixelSize;
                if (size >= edge || Math.Max(decoded.Width, decoded.Height) < size)
                    return Acquire(candidate, open, size, key);
            }
            try { return Acquire($"photo:{edge}:{key}", open, edge, key); }
            catch (IOException) { return null; }
            catch (ArgumentException) { return null; }
        }
    }

    private Lease? Acquire(string key, Func<Stream?> open, int? decodeEdge, string? sourceKey = null)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (aliases.TryGetValue(key, out var alias)) key = alias;
            if (!entries.TryGetValue(key, out var entry))
            {
                using var stream = open();
                if (stream is null) return null;
                var bitmap = decodeEdge is { } edge ? DecodeThumbnail(stream, edge) : new Bitmap(stream);
                if (bitmap is null) return null;
                entry = new(bitmap, (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4, sourceKey ?? key);
                entries.Add(key, entry);
                bytes += entry.Size;
                DecodeCount++;
            }
            entry.Users++;
            entry.Stamp = ++sequence;
            Trim();
            return new Lease(this, key, entry.Bitmap);
        }
    }

    private static Bitmap? DecodeThumbnail(Stream stream, int maximumEdge)
    {
        var position = stream.Position;
        SKImageInfo info;
        using (var codec = SKCodec.Create(new SKManagedStream(stream, disposeManagedStream: false)))
        {
            if (codec is null) return null;
            info = codec.Info;
        }

        stream.Position = position;
        var edge = Math.Min(maximumEdge, Math.Max(info.Width, info.Height));
        return info.Width >= info.Height ? Bitmap.DecodeToWidth(stream, edge) : Bitmap.DecodeToHeight(stream, edge);
    }

    /// <summary>Evicts unused entries, optionally keeping active artifact keys warm.</summary>
    public void ClearUnused(Func<string, bool>? keep = null)
    {
        lock (gate)
        {
            foreach (var pair in entries.Where(pair => pair.Value.Users == 0 && keep?.Invoke(pair.Value.SourceKey) != true).ToArray())
                Remove(pair.Key, pair.Value);
        }
    }

    public Lease? Acquire(WMWorkspacePreview artifact) => Acquire(artifact.Fingerprint,()=>File.OpenRead(artifact.FilePath));
    public Lease? AcquirePublished(WMNativeWorkspaceHost host,WMWorkspaceState state)
    {
        if(state.PreviewUrl is not { } url)return null;
        var artifact = state.IsComparingOriginal ? null : host.Controller.GetPublishedPreviewArtifact(url, state.PreviewVersion);
        var key = artifact?.Fingerprint ?? url;
        return Acquire(key,()=>host.Surfaces.OpenRead(url));
    }
    public void AssociatePublished(Lease pixels,WMNativeWorkspaceHost host,WMWorkspaceState state)
    {
        if (state.IsComparingOriginal || state.PreviewUrl is not { } url) return;
        // A previewing state can carry the next version alongside the previous photo's URL.
        var artifact = host.Controller.GetPublishedPreviewArtifact(url, state.PreviewVersion);
        if (artifact is null) return;
        lock(gate)
        {
            if(disposed || !ReferenceEquals(pixels.Owner,this) || !entries.ContainsKey(pixels.Key) || entries.ContainsKey(artifact.Fingerprint))return;
            aliases[artifact.Fingerprint]=pixels.Key;
        }
    }
    private void Release(string key)
    {
        lock(gate){if(!entries.TryGetValue(key,out var entry))return;entry.Users--;entry.Stamp=++sequence;Trim();}
    }
    private void Trim()
    {
        foreach(var pair in entries.Where(pair=>pair.Value.Users==0).OrderBy(pair=>pair.Value.Stamp).ToArray())
        {
            if (!disposed && bytes <= budget && entries.Count <= maxEntries) break;
            Remove(pair.Key, pair.Value);
        }
    }

    private void Remove(string key, Entry entry)
    {
        entries.Remove(key);
        foreach (var alias in aliases.Where(alias => alias.Value == key).Select(alias => alias.Key).ToArray())
            aliases.Remove(alias);
        bytes -= entry.Size;
        entry.Bitmap.Dispose();
    }
    public void Dispose(){lock(gate){if(disposed)return;disposed=true;Trim();}}
    public sealed class Lease : IDisposable
    {
        private NativePreviewBitmapCache? owner;private readonly string key;
        internal string Key=>key;
        internal NativePreviewBitmapCache? Owner=>owner;
        public Bitmap Bitmap {get;}
        internal Lease(NativePreviewBitmapCache owner,string key,Bitmap bitmap){this.owner=owner;this.key=key;Bitmap=bitmap;}
        public void Dispose()=>Interlocked.Exchange(ref owner,null)?.Release(key);
    }
}
