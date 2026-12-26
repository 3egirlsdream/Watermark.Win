using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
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
    private readonly LinkedList<string> unused = new();
    private long bytes;
    private bool disposed;
    private sealed class Entry(string key, Bitmap bitmap, string sourceKey)
    {
        public string SourceKey { get; } = sourceKey;
        public Bitmap Bitmap { get; } = bitmap;
        public long Size { get; } = (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4;
        public LinkedListNode<string> IdleNode { get; } = new(key);
        public int Users;
        public bool EvictOnRelease;
    }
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
    private readonly PhotoSlots photoWorkers = new(3);
    // Serialize misses for the same source without holding the lease/eviction lock during I/O.
    private readonly PhotoSlots[] photoDecodeSlots = Enumerable.Range(0, 16).Select(_ => new PhotoSlots(1)).ToArray();
    private static readonly int[] PhotoEdges = [160, 320, 640, 960, 1600];
    public Lease? AcquirePhotoThumbnail(string key, Func<Stream?> open, int edge)
    {
        if (TryAcquireCachedPhoto(key, edge) is { } cached) return cached;
        var slot = PhotoDecodeSlot(key);
        slot.TakeAsync(CancellationToken.None).GetAwaiter().GetResult();
        try { return TryAcquireCachedPhoto(key, edge) ?? DecodePhotoThumbnail(key, () => OpenThumbnail(open, edge), edge); }
        finally { slot.Release(); }
    }

    public Task<Lease?> AcquirePhotoThumbnailAsync(string key, Func<Stream?> open, int edge, CancellationToken token,
        bool deferColdRead = false) =>
        AcquireDecodedPhotoAsync(key, () => OpenThumbnail(open, edge), edge, token, deferColdRead);

    private static Bitmap? OpenThumbnail(Func<Stream?> open, int edge)
    {
        using var stream = open();
        return stream is null ? null : DecodeThumbnail(stream, edge);
    }

    public async Task<Lease?> AcquireDecodedPhotoAsync(string key, Func<Bitmap?> decode, int edge, CancellationToken token,
        bool deferColdRead = false)
    {
        if (token.IsCancellationRequested) return null;
        if (TryAcquireCachedPhoto(key, edge) is { } cached) return cached;
        // A passing tile can be cancelled before it takes a decoder slot. Warm hits stay immediate.
        if (deferColdRead)
            await Task.Delay(75, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // Wait for the source before renting a worker so duplicate requests don't occupy decoder slots.
        var slot = PhotoDecodeSlot(key);
        if (!await slot.TakeAsync(token).ConfigureAwait(false)) return null;
        try
        {
            if (token.IsCancellationRequested) return null;
            if (TryAcquireCachedPhoto(key, edge) is { } ready) return ready;
            if (!await photoWorkers.TakeAsync(token).ConfigureAwait(false)) return null;
            try
            {
                var lease = await Task.Run(() => token.IsCancellationRequested
                    ? null : DecodePhotoThumbnail(key, decode, edge)).ConfigureAwait(false);
                if (!token.IsCancellationRequested) return lease;
                lease?.Dispose();
                return null;
            }
            finally { photoWorkers.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        catch (Exception e) when (e is UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        { return null; }
        finally { slot.Release(); }
    }

    private PhotoSlots PhotoDecodeSlot(string key) =>
        photoDecodeSlots[(uint)key.GetHashCode(StringComparison.Ordinal) % photoDecodeSlots.Length];

    // Cancellation is a cache miss. Remove queued work without throwing on the scrolling path.
    private sealed class PhotoSlots(int available)
    {
        private readonly LinkedList<TaskCompletionSource<bool>> waiters = new();

        public async ValueTask<bool> TakeAsync(CancellationToken token)
        {
            LinkedListNode<TaskCompletionSource<bool>> waiter;
            lock (waiters)
            {
                if (token.IsCancellationRequested) return false;
                if (available > 0)
                {
                    available--;
                    return true;
                }
                waiter = waiters.AddLast(new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
            }

            using var registration = token.UnsafeRegister(_ =>
            {
                lock (waiters)
                {
                    if (waiter.List is null) return;
                    waiters.Remove(waiter);
                }
                waiter.Value.SetResult(false);
            }, null);
            return await waiter.Value.Task.ConfigureAwait(false);
        }

        public void Release()
        {
            LinkedListNode<TaskCompletionSource<bool>> waiter;
            lock (waiters)
            {
                if (waiters.First is not { } first)
                {
                    available++;
                    return;
                }
                waiter = first;
                waiters.RemoveFirst();
            }
            waiter.Value.SetResult(true);
        }
    }

    public Lease? TryAcquireCachedPhoto(string key, int edge)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var exactKey = $"photo:{edge}:{key}";
            if (entries.TryGetValue(exactKey, out var exact)) return Borrow(exactKey, exact);
            foreach (var size in PhotoEdges)
            {
                if (size == edge) continue;
                var candidate = $"photo:{size}:{key}";
                if (!entries.TryGetValue(candidate, out var entry)) continue;
                var decoded = entry.Bitmap.PixelSize;
                if (size >= edge || Math.Max(decoded.Width, decoded.Height) < size)
                    return Borrow(candidate, entry);
            }
            return null;
        }
    }

    private Lease? DecodePhotoThumbnail(string key, Func<Bitmap?> decode, int edge)
    {
        Bitmap? bitmap;
        try
        {
            bitmap = decode();
        }
        catch (IOException) { return null; }
        catch (ArgumentException) { return null; }
        if (bitmap is null) return null;
        lock (gate)
        {
            if (disposed) { bitmap.Dispose(); return null; }
            var photoKey = $"photo:{edge}:{key}";
            return Borrow(photoKey, Add(photoKey, bitmap, key));
        }
    }

    private Lease? Acquire(string key, Func<Stream?> open, int? decodeEdge)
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
                entry = Add(key, bitmap, key);
            }
            return Borrow(key, entry);
        }
    }

    private Entry Add(string key, Bitmap bitmap, string sourceKey)
    {
        var entry = new Entry(key, bitmap, sourceKey);
        entries.Add(key, entry);
        bytes += entry.Size;
        DecodeCount++;
        return entry;
    }

    private Lease Borrow(string key, Entry entry)
    {
        entry.Users++;
        if (entry.IdleNode.List is not null) unused.Remove(entry.IdleNode);
        Trim();
        return new Lease(this, key, entry.Bitmap);
    }

    public static Bitmap? DecodeThumbnail(Stream stream, int maximumEdge, SKEncodedOrigin? orientation = null)
    {
        using var codec = SKCodec.Create(new SKManagedStream(stream, disposeManagedStream: false));
        return codec is null ? null : DecodeThumbnail(codec, maximumEdge, orientation);
    }

    public static Bitmap? DecodeThumbnail(SKCodec codec, int maximumEdge, SKEncodedOrigin? orientation = null)
    {
        var info = codec.Info;
        var longest = Math.Max(info.Width, info.Height);
        if (longest <= 0 || maximumEdge <= 0) return null;
        var edge = Math.Min(maximumEdge, longest);
        var width = Math.Max(1, (int)Math.Round(info.Width * (double)edge / longest));
        var height = Math.Max(1, (int)Math.Round(info.Height * (double)edge / longest));
        var supported = codec.GetScaledDimensions((float)edge / longest);
        var target = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var decoded = new SKBitmap(target.WithSize(supported));
        if (decoded.GetPixels() == IntPtr.Zero || codec.GetPixels(decoded.Info, decoded.GetPixels()) != SKCodecResult.Success)
            return null;

        var origin = orientation ?? codec.EncodedOrigin;
        if (origin == SKEncodedOrigin.TopLeft && decoded.Width == width && decoded.Height == height)
            return CopyBgra8888Pixels(decoded);

        var swap = (int)origin >= 5;
        using var output = new SKBitmap(swap ? target.WithSize(new(height, width)) : target);
        using var canvas = new SKCanvas(output);
        canvas.Translate(output.Width / 2f, output.Height / 2f);
        if (swap) canvas.RotateDegrees(90);
        var flipX = origin is SKEncodedOrigin.TopRight or SKEncodedOrigin.BottomRight
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var flipY = origin is SKEncodedOrigin.BottomRight or SKEncodedOrigin.BottomLeft
            or SKEncodedOrigin.LeftTop or SKEncodedOrigin.LeftBottom;
        canvas.Scale(flipX ? -1 : 1, flipY ? -1 : 1);
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.High };
        canvas.DrawBitmap(decoded, SKRect.Create(-width / 2f, -height / 2f, width, height), paint);
        return CopyBgra8888Pixels(output);
    }

    public static Bitmap CopyBgra8888Pixels(SKBitmap pixels) => new(PixelFormat.Bgra8888,
        pixels.AlphaType == SKAlphaType.Unpremul ? AlphaFormat.Unpremul : AlphaFormat.Premul,
        pixels.GetPixels(), new PixelSize(pixels.Width, pixels.Height), new Vector(96, 96), pixels.RowBytes);

    /// <summary>Evicts unused entries, optionally keeping active artifact keys warm.</summary>
    public void ClearUnused(Func<string, bool>? keep = null)
    {
        lock (gate)
        {
            foreach (var pair in entries.Where(pair => pair.Value.Users == 0 && keep?.Invoke(pair.Value.SourceKey) != true).ToArray())
                Remove(pair.Key, pair.Value);
        }
    }

    public void TrimTo(long targetBytes)
    {
        lock (gate)
        {
            while (bytes > targetBytes && unused.First is { } oldest)
                Remove(oldest.Value, entries[oldest.Value]);
            if (targetBytes == 0)
                foreach (var entry in entries.Values) entry.EvictOnRelease = true;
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
        lock (gate)
        {
            if (!entries.TryGetValue(key, out var entry)) return;
            if (--entry.Users == 0)
            {
                if (entry.EvictOnRelease) Remove(key, entry);
                else unused.AddLast(entry.IdleNode);
            }
            Trim();
        }
    }
    private void Trim()
    {
        while ((disposed || bytes > budget || entries.Count > maxEntries) && unused.First is { } oldest)
            Remove(oldest.Value, entries[oldest.Value]);
    }

    private void Remove(string key, Entry entry)
    {
        unused.Remove(entry.IdleNode);
        entries.Remove(key);
        if (aliases.Count > 0)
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
