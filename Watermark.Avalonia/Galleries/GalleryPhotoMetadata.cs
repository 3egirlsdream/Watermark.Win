using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.Json;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Galleries;

internal sealed record GalleryPhotoMetadata(WMPhotoMetadata Photo, IReadOnlyDictionary<string, string> Exif, long? DurationMs,
    string? Place, PhotoNotes EmbeddedNotes)
{
    public static GalleryPhotoMetadata From(WMPhotoMetadata photo, IReadOnlyDictionary<string, string> tags, long? duration = null)
    {
        string? Tag(params string[] names) => names.Select(n => tags.GetValueOrDefault(n)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        int.TryParse(Tag("Rating", "StarRating"), out var stars);
        var city = Tag("City", "Sub-location", "Sublocation", "Location");
        var region = Tag("ProvinceState", "State", "CountryPrimaryLocationName", "Country");
        var place = string.Join(" · ", new[] { city, region }.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct());
        if (place.Length == 0 && photo.Latitude is { } lat && photo.Longitude is { } lon)
            place = FormattableString.Invariant($"{lat:F3}, {lon:F3}");
        return new(photo, tags, duration, place.Length == 0 ? null : place, new(Rating: Math.Clamp(stars, 0, 5),
            Title: Tag("ObjectName", "Title", "XPTitle") ?? "", Description: Tag("ImageDescription", "CaptionAbstract", "Description") ?? ""));
    }
}

internal sealed class GalleryMetadataIndex
{
    private sealed class Entry
    {
        public GalleryPhotoMetadata? Summary;
        public GalleryPhotoMetadata? Details;
        public long LastUse;
    }
    private const int InactiveSummaryLimit = 4096;
    private static readonly Dictionary<string, string> NoTags = [];
    private readonly Queue<Entry> recent = new();
    private readonly ConcurrentDictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private readonly AtomicGalleryJson<Dictionary<string, GalleryPhotoMetadata>>? store;
    private readonly Lazy<Task>? restore;
    private readonly SemaphoreSlim cacheWriter = new(1);
    private long accessOrder;
    private long revision, storedRevision;

    public GalleryMetadataIndex(string? cachePath = null)
    {
        if (cachePath is null) return;
        store = new(cachePath, PhotoBrowserJson.Default.GalleryMetadataEntries, () => new(StringComparer.Ordinal));
        restore = new(RestoreFromDiskAsync);
    }

    public Task RestoreAsync() => restore?.Value ?? Task.CompletedTask;

    private async Task RestoreFromDiskAsync()
    {
        try
        {
            var cached = await store!.ReadAsync().ConfigureAwait(false);
            foreach (var (key, summary) in cached.Take(InactiveSummaryLimit))
                if (summary?.Photo is not null) entries.TryAdd(key, new() { Summary = summary });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public Task PersistAsync(CancellationToken token) => store is null || Volatile.Read(ref revision) == Volatile.Read(ref storedRevision)
        ? Task.CompletedTask : Task.Run(() => PersistToDiskAsync(token), token);

    private async Task PersistToDiskAsync(CancellationToken token)
    {
        await RestoreAsync().ConfigureAwait(false);
        await cacheWriter.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var current = Volatile.Read(ref revision);
            if (current == storedRevision) return;
            var snapshot = new Dictionary<string, GalleryPhotoMetadata>(StringComparer.Ordinal);
            foreach (var (key, entry) in entries.OrderByDescending(pair => Volatile.Read(ref pair.Value.LastUse)))
            {
                if (Volatile.Read(ref entry.Summary) is { } summary) snapshot.Add(key, summary);
                if (snapshot.Count >= InactiveSummaryLimit) break;
            }
            token.ThrowIfCancellationRequested();
            await store!.UpdateAsync(_ => snapshot).ConfigureAwait(false);
            Volatile.Write(ref storedRevision, current);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        finally { cacheWriter.Release(); }
    }

    public int Count => entries.Count;
    public void Clear()
    {
        foreach (var entry in entries.Values) Volatile.Write(ref entry.Details, null);
        entries.Clear();
        lock (recent) recent.Clear();
    }
    public void RemoveWhere(Func<string, bool> predicate)
    {
        HashSet<Entry>? removed = null;
        foreach (var key in entries.Keys)
        {
            if (predicate(key) && entries.TryRemove(key, out var entry))
            {
                Volatile.Write(ref entry.Details, null);
                (removed ??= []).Add(entry);
            }
        }
        if (removed is null) return;
        Interlocked.Increment(ref revision);
        lock (recent)
        {
            var remaining = recent.Count;
            while (remaining-- > 0)
            {
                var item = recent.Dequeue();
                if (!removed.Contains(item)) recent.Enqueue(item);
            }
        }
    }
    public void Retain(IReadOnlySet<string> keys) => RemoveWhere(key => !keys.Contains(key));
    public void TrimInactive(IReadOnlySet<string> active)
    {
        if (entries.Count <= InactiveSummaryLimit) return;
        var inactive = entries.Where(pair => !active.Contains(pair.Key)).ToArray();
        if (inactive.Length <= InactiveSummaryLimit) return;
        var remove = inactive.OrderByDescending(pair => Volatile.Read(ref pair.Value.LastUse)).Skip(InactiveSummaryLimit)
            .Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
        RemoveWhere(remove.Contains);
    }

    public void Invalidate(string key) => RemoveWhere(k => StringComparer.Ordinal.Equals(k, key));
    public GalleryPhotoMetadata? Cached(GalleryFile file)
    {
        if (!entries.TryGetValue(file.Row.ThumbnailKey!, out var entry)) return null;
        Volatile.Write(ref entry.LastUse, Interlocked.Increment(ref accessOrder));
        return Volatile.Read(ref entry.Summary);
    }

    public GalleryPhotoMetadata Read(GalleryFile file, CancellationToken token, bool includeTags = false)
    {
        var entry = entries.GetOrAdd(file.Row.ThumbnailKey!, _ => new());
        lock (entry)
        {
            token.ThrowIfCancellationRequested();
            Volatile.Write(ref entry.LastUse, Interlocked.Increment(ref accessOrder));
            if (!includeTags && entry.Summary is { } summary) return summary;
            if (Volatile.Read(ref entry.Details) is { } full) return full;
            var data = ReadFile(file.Path, token);
            Volatile.Write(ref entry.Summary, data with { Exif = NoTags });
            Interlocked.Increment(ref revision);
            // Sorting a large folder needs only compact fields; keep full EXIF for recent selections.
            lock (recent)
            {
                Volatile.Write(ref entry.Details, data);
                recent.Enqueue(entry);
                if (recent.Count > 16) Volatile.Write(ref recent.Dequeue().Details, null);
            }
            return data;
        }
    }
    internal static GalleryPhotoMetadata ReadFile(string path, CancellationToken token = default)
    {
        var reader = new WMMetadataExtractorReader();
        var result = reader.Read(path);
        var photo = result.Metadata;
        var extension = Path.GetExtension(path).ToLowerInvariant();
        long? duration = null;
        try
        {
            if (photo.Width is not > 0 || photo.Height is not > 0 || extension is ".png" or ".webp")
            {
                using var stream = File.OpenRead(path);
                if (extension == ".webp")
                {
                    result = reader.Read(stream);
                    photo = result.Metadata;
                }
                if (extension == ".png") duration = ReadPngDuration(stream, token);
                if (photo.Width is not > 0 || photo.Height is not > 0 || extension == ".webp")
                {
                    stream.Position = 0;
                    using var codec = SKCodec.Create(stream);
                    if (codec is not null)
                    {
                        photo = photo with { Width = photo.Width ?? codec.Info.Width, Height = photo.Height ?? codec.Info.Height };
                        if (codec.FrameCount > 1) duration = codec.FrameInfo.Sum(frame => (long)frame.Duration);
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return GalleryPhotoMetadata.From(photo, result.ToCompatibilityExifDictionary(), duration);
    }

    // Skia exposes only the first PNG frame. Read APNG frame delays and seek past compressed image data.
    private static long? ReadPngDuration(Stream stream, CancellationToken token)
    {
        Span<byte> chunk = stackalloc byte[8];
        Span<byte> frame = stackalloc byte[26];
        stream.ReadExactly(chunk);
        if (BinaryPrimitives.ReadUInt64BigEndian(chunk) != 0x89504E470D0A1A0A) return null;
        var animated = false;
        var count = 0;
        double milliseconds = 0;
        while (stream.Length - stream.Position >= 12)
        {
            token.ThrowIfCancellationRequested();
            stream.ReadExactly(chunk);
            var length = BinaryPrimitives.ReadUInt32BigEndian(chunk);
            var end = stream.Position + length + 4;
            if (end > stream.Length) return null;
            var type = chunk[4..];
            if (type.SequenceEqual("acTL"u8)) animated = true;
            else if (!animated && type.SequenceEqual("IDAT"u8)) return null;
            else if (animated && length == 26 && type.SequenceEqual("fcTL"u8))
            {
                stream.ReadExactly(frame);
                var numerator = BinaryPrimitives.ReadUInt16BigEndian(frame[20..]);
                var denominator = BinaryPrimitives.ReadUInt16BigEndian(frame[22..]);
                milliseconds += numerator * 1000.0 / (denominator == 0 ? 100 : denominator);
                count++;
            }
            else if (type.SequenceEqual("IEND"u8)) break;
            stream.Position = end;
        }
        return count > 1 ? (long)Math.Round(milliseconds) : null;
    }
}
