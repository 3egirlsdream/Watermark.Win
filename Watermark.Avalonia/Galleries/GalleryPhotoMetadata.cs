using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.Json;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Watermark.Shared.Storage;

namespace Watermark.Avalonia.Galleries;

internal sealed record GalleryPhotoMetadata(WMPhotoMetadata Photo, IReadOnlyDictionary<string, string> Exif, long? DurationMs,
    string? Place, PhotoNotes EmbeddedNotes)
{
    public static GalleryPhotoMetadata From(WMPhotoMetadata photo, IReadOnlyDictionary<string, string> tags, long? duration = null)
    {
        string? Tag(params string[] names) => names.Select(n => tags.GetValueOrDefault(n)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        var stars = photo.Rating ?? WMXmpMetadata.ParseRating(Tag("Rating", "StarRating")) ?? 0;
        var colorLabel = photo.ColorLabel != WMPhotoColorLabel.None
            ? photo.ColorLabel
            : WMXmpMetadata.ParseColorLabel(photo.RawColorLabel ?? Tag("Label", "ColorLabel"));
        var city = Tag("City", "Sub-location", "Sublocation", "Location");
        var region = Tag("ProvinceState", "State", "CountryPrimaryLocationName", "Country");
        var place = string.Join(" · ", new[] { city, region }.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct());
        if (place.Length == 0 && photo.Latitude is { } lat && photo.Longitude is { } lon)
            place = FormattableString.Invariant($"{lat:F3}, {lon:F3}");
        return new(photo, tags, duration, place.Length == 0 ? null : place, new(Rating: Math.Clamp(stars, 0, 5),
            Title: Tag("ObjectName", "Title", "XPTitle") ?? "", Description: Tag("ImageDescription", "CaptionAbstract", "Description") ?? "")
        {
            ColorLabel = colorLabel
        });
    }
}

internal sealed class GalleryMetadataIndex
{
    private sealed class Entry
    {
        public GalleryPhotoMetadata? Summary;
        public GalleryPhotoMetadata? Details;
        public long LastUse;
        public bool HasSidecarStamp;
        public WMXmpSidecarStamp SidecarStamp;
    }
    private const int InactiveSummaryLimit = 4096;
    private static readonly Dictionary<string, string> NoTags = [];
    private readonly Queue<Entry> recent = new();
    private readonly ConcurrentDictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> dirtyKeys = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> removedKeys = new(StringComparer.Ordinal);
    private readonly WMSqliteDatabase? database;
    private readonly string? legacyCachePath;
    private readonly Lazy<Task>? restore;
    private readonly SemaphoreSlim cacheWriter = new(1);
    private long accessOrder;
    private long revision, storedRevision;

    public GalleryMetadataIndex(string? cachePath = null)
    {
        if (cachePath is null) return;
        legacyCachePath = Path.GetFullPath(cachePath);
        database = WMDatabaseRegistry.ForRoot(Path.GetDirectoryName(legacyCachePath)!);
        restore = new(RestoreFromDiskAsync);
    }

    public Task RestoreAsync() => restore?.Value ?? Task.CompletedTask;

    private async Task RestoreFromDiskAsync()
    {
        if (database is null || legacyCachePath is null) return;
        try
        {
            await WMLegacyMigrationHelper.RunOnceAsync(
                database,
                "legacy:desktop-metadata:" + legacyCachePath,
                legacyCachePath,
                () => File.Exists(legacyCachePath),
                (conn, tx) =>
                {
                    try
                    {
                        var text = File.ReadAllText(legacyCachePath);
                        var cached = JsonSerializer.Deserialize(text, PhotoBrowserJson.Default.GalleryMetadataEntries);
                        if (cached is null || cached.Count == 0) return 0;
                        var count = 0;
                        var order = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        foreach (var (key, summary) in cached.Take(InactiveSummaryLimit))
                        {
                            if (summary?.Photo is null) continue;
                            UpsertMetadataRow(conn, tx, key, summary, order - count);
                            count++;
                        }
                        return count;
                    }
                    catch
                    {
                        return 0;
                    }
                },
                () => WMLegacyMigrationHelper.TryDeleteWithCompanions(legacyCachePath)).ConfigureAwait(false);

            var rows = await database.ReadAsync((conn, _) => Task.FromResult(WMSqliteDatabase.QueryList(
                conn,
                null,
                "SELECT cache_key, summary_json, last_used_order FROM photo_metadata_cache ORDER BY last_used_order DESC LIMIT $limit;",
                static r => (Key: r.GetString(0), Json: r.GetString(1), LastUsed: r.GetInt64(2)),
                ("$limit", InactiveSummaryLimit)))).ConfigureAwait(false);

            long maxOrder = 0;
            foreach (var (key, json, lastUsed) in rows)
            {
                if (lastUsed > maxOrder) maxOrder = lastUsed;
                try
                {
                    var summary = JsonSerializer.Deserialize(json, PhotoBrowserJson.Default.GalleryPhotoMetadata);
                    if (summary?.Photo is not null)
                        entries.TryAdd(key, new() { Summary = summary, LastUse = lastUsed });
                }
                catch (JsonException) { }
            }
            if (maxOrder > 0) Interlocked.Exchange(ref accessOrder, Math.Max(Volatile.Read(ref accessOrder), maxOrder));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public Task PersistAsync(CancellationToken token) => database is null || Volatile.Read(ref revision) == Volatile.Read(ref storedRevision)
        ? Task.CompletedTask : Task.Run(() => PersistToDiskAsync(token), token);

    private async Task PersistToDiskAsync(CancellationToken token)
    {
        if (database is null) return;
        await RestoreAsync().ConfigureAwait(false);
        await cacheWriter.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var current = Volatile.Read(ref revision);
            if (current == storedRevision) return;

            var toUpsert = new List<(string Key, GalleryPhotoMetadata Summary, long LastUse)>();
            foreach (var key in dirtyKeys.Keys.ToArray())
            {
                if (dirtyKeys.TryRemove(key, out _) && entries.TryGetValue(key, out var entry) && Volatile.Read(ref entry.Summary) is { } summary)
                {
                    toUpsert.Add((key, summary, Volatile.Read(ref entry.LastUse)));
                }
            }

            var toDelete = new List<string>();
            foreach (var key in removedKeys.Keys.ToArray())
            {
                if (removedKeys.TryRemove(key, out _) && !entries.ContainsKey(key))
                {
                    toDelete.Add(key);
                }
            }

            if (toUpsert.Count > 0 || toDelete.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                await database.WriteAsync((conn, tx, _) =>
                {
                    foreach (var key in toDelete)
                    {
                        WMSqliteDatabase.ExecuteNonQuery(
                            conn,
                            tx,
                            "DELETE FROM photo_metadata_cache WHERE cache_key = $k;",
                            ("$k", key));
                    }

                    foreach (var (key, summary, lastUse) in toUpsert)
                    {
                        UpsertMetadataRow(conn, tx, key, summary, lastUse);
                    }

                    // Indexed LRU trim via idx_photo_meta_lru(last_used_order DESC)
                    WMSqliteDatabase.ExecuteNonQuery(
                        conn,
                        tx,
                        """
                        DELETE FROM photo_metadata_cache
                        WHERE cache_key NOT IN (
                            SELECT cache_key FROM photo_metadata_cache ORDER BY last_used_order DESC LIMIT $limit
                        );
                        """,
                        ("$limit", InactiveSummaryLimit));
                    return Task.CompletedTask;
                }, token).ConfigureAwait(false);
            }

            Volatile.Write(ref storedRevision, current);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        finally { cacheWriter.Release(); }
    }

    private static void UpsertMetadataRow(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        Microsoft.Data.Sqlite.SqliteTransaction tx,
        string key,
        GalleryPhotoMetadata summary,
        long lastUsedOrder)
    {
        var compact = summary with { Exif = NoTags };
        var json = JsonSerializer.Serialize(compact, PhotoBrowserJson.Default.GalleryPhotoMetadata);
        long? takenMs = compact.Photo.DateTimeOriginal?.ToUnixTimeMilliseconds();
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        WMSqliteDatabase.ExecuteNonQuery(
            conn,
            tx,
            """
            INSERT INTO photo_metadata_cache(cache_key, file_path, taken_at_ms, camera_model, width, height, duration_ms, place, embedded_rating, summary_json, last_used_order, updated_at_ms)
            VALUES($key, NULL, $taken, $cam, $w, $h, $dur, $place, $rating, $json, $ord, $ts)
            ON CONFLICT(cache_key) DO UPDATE SET
                taken_at_ms = excluded.taken_at_ms,
                camera_model = excluded.camera_model,
                width = excluded.width,
                height = excluded.height,
                duration_ms = excluded.duration_ms,
                place = excluded.place,
                embedded_rating = excluded.embedded_rating,
                summary_json = excluded.summary_json,
                last_used_order = excluded.last_used_order,
                updated_at_ms = excluded.updated_at_ms;
            """,
            ("$key", key),
            ("$taken", takenMs),
            ("$cam", compact.Photo.Model),
            ("$w", compact.Photo.Width),
            ("$h", compact.Photo.Height),
            ("$dur", compact.DurationMs),
            ("$place", compact.Place),
            ("$rating", compact.EmbeddedNotes.Rating),
            ("$json", json),
            ("$ord", lastUsedOrder),
            ("$ts", nowMs));
    }

    public int Count => entries.Count;
    public void Clear()
    {
        foreach (var pair in entries)
        {
            Volatile.Write(ref pair.Value.Details, null);
            removedKeys[pair.Key] = 1;
        }
        entries.Clear();
        dirtyKeys.Clear();
        Interlocked.Increment(ref revision);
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
                dirtyKeys.TryRemove(key, out _);
                removedKeys[key] = 1;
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

    public void UpdateXmpInCache(
        string? oldKey,
        string? newKey,
        int rating,
        WMPhotoColorLabel colorLabel,
        bool updateRating,
        bool updateColorLabel,
        WMXmpSidecarStamp sidecarStamp)
    {
        if (oldKey is null && newKey is null) return;
        var sourceKey = oldKey ?? newKey!;
        var targetKey = newKey ?? oldKey!;

        if (!entries.TryGetValue(sourceKey, out var sourceEntry))
            return;

        GalleryPhotoMetadata? updatedSummary = null;
        GalleryPhotoMetadata? updatedDetails = null;
        lock (sourceEntry)
        {
            if (sourceEntry.Summary is { } summary)
                updatedSummary = ApplyXmpUpdate(summary, rating, colorLabel, updateRating, updateColorLabel);
            if (sourceEntry.Details is { } details)
                updatedDetails = ApplyXmpUpdate(details, rating, colorLabel, updateRating, updateColorLabel);

            if (updatedSummary is not null) Volatile.Write(ref sourceEntry.Summary, updatedSummary);
            if (updatedDetails is not null) Volatile.Write(ref sourceEntry.Details, updatedDetails);
            sourceEntry.SidecarStamp = sidecarStamp;
            sourceEntry.HasSidecarStamp = true;
            Volatile.Write(ref sourceEntry.LastUse, Interlocked.Increment(ref accessOrder));

            if (StringComparer.Ordinal.Equals(sourceKey, targetKey))
            {
                dirtyKeys[targetKey] = 1;
                removedKeys.TryRemove(targetKey, out _);
                Interlocked.Increment(ref revision);
                return;
            }
        }

        if (updatedSummary is not null)
        {
            var nextEntry = entries.GetOrAdd(targetKey, _ => new());
            lock (nextEntry)
            {
                Volatile.Write(ref nextEntry.Summary, updatedSummary);
                if (updatedDetails is not null) Volatile.Write(ref nextEntry.Details, updatedDetails);
                nextEntry.SidecarStamp = sidecarStamp;
                nextEntry.HasSidecarStamp = true;
                Volatile.Write(ref nextEntry.LastUse, Interlocked.Increment(ref accessOrder));
            }
            dirtyKeys[targetKey] = 1;
            removedKeys.TryRemove(targetKey, out _);
            Interlocked.Increment(ref revision);
        }
    }

    public GalleryPhotoMetadata? Cached(GalleryFile file)
    {
        if (!entries.TryGetValue(file.Row.ThumbnailKey!, out var entry)) return null;
        Volatile.Write(ref entry.LastUse, Interlocked.Increment(ref accessOrder));
        return Volatile.Read(ref entry.Summary);
    }

    public bool NeedsStackMetadata(GalleryFile file) =>
        Cached(file)?.Photo is not { SchemaVersion: >= WMMetadataExtractorReader.CurrentSchemaVersion };

    public GalleryPhotoMetadata Read(GalleryFile file, CancellationToken token, bool includeTags = false, bool requireCurrentSchema = false)
    {
        var entry = entries.GetOrAdd(file.Row.ThumbnailKey!, _ => new());
        lock (entry)
        {
            token.ThrowIfCancellationRequested();
            Volatile.Write(ref entry.LastUse, Interlocked.Increment(ref accessOrder));
            var currentSidecar = WMXmpMetadata.GetSidecarStamp(file.Path);
            var sidecarChanged = !entry.HasSidecarStamp || entry.SidecarStamp != currentSidecar;

            if (!includeTags && entry.Summary is { } summary && (!requireCurrentSchema || summary.Photo.SchemaVersion >= WMMetadataExtractorReader.CurrentSchemaVersion))
            {
                if (!sidecarChanged) return summary;
                var refreshed = RefreshSidecarOnly(file.Path, summary, currentSidecar);
                Volatile.Write(ref entry.Summary, refreshed);
                if (entry.Details is { } cachedDetails)
                    Volatile.Write(ref entry.Details, RefreshSidecarOnly(file.Path, cachedDetails, currentSidecar));
                entry.SidecarStamp = currentSidecar;
                entry.HasSidecarStamp = true;
                dirtyKeys[file.Row.ThumbnailKey!] = 1;
                removedKeys.TryRemove(file.Row.ThumbnailKey!, out _);
                Interlocked.Increment(ref revision);
                return refreshed;
            }
            if (Volatile.Read(ref entry.Details) is { } full && (!requireCurrentSchema || full.Photo.SchemaVersion >= WMMetadataExtractorReader.CurrentSchemaVersion))
            {
                if (!sidecarChanged) return full;
                // Re-read full metadata when a sidecar file appeared, changed, or vanished so XMP-merged EXIF stays current.
                var refreshedFull = ReadFile(file.Path, token);
                Volatile.Write(ref entry.Details, refreshedFull);
                Volatile.Write(ref entry.Summary, refreshedFull with { Exif = NoTags });
                entry.SidecarStamp = currentSidecar;
                entry.HasSidecarStamp = true;
                dirtyKeys[file.Row.ThumbnailKey!] = 1;
                removedKeys.TryRemove(file.Row.ThumbnailKey!, out _);
                Interlocked.Increment(ref revision);
                return refreshedFull;
            }
            var data = ReadFile(file.Path, token);
            Volatile.Write(ref entry.Summary, data with { Exif = NoTags });
            entry.SidecarStamp = currentSidecar;
            entry.HasSidecarStamp = true;
            removedKeys.TryRemove(file.Row.ThumbnailKey!, out _);
            dirtyKeys[file.Row.ThumbnailKey!] = 1;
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

    private static GalleryPhotoMetadata ApplyXmpUpdate(
        GalleryPhotoMetadata existing,
        int rating,
        WMPhotoColorLabel colorLabel,
        bool updateRating,
        bool updateColorLabel)
    {
        var nextRating = updateRating ? Math.Clamp(rating, 0, 5) : existing.EmbeddedNotes.Rating;
        var nextLabel = updateColorLabel ? colorLabel : existing.EmbeddedNotes.ColorLabel;
        var nextRawLabel = updateColorLabel ? WMXmpMetadata.ToXmpLabel(colorLabel) : existing.Photo.RawColorLabel;
        var nextXmpKeys = existing.Photo.XmpKeys;
        if (updateRating || updateColorLabel)
        {
            var keys = new HashSet<string>(existing.Photo.XmpKeys, StringComparer.OrdinalIgnoreCase);
            if (updateRating)
            {
                if (nextRating > 0) keys.Add("Rating");
                else keys.Remove("Rating");
            }
            if (updateColorLabel)
            {
                if (nextRawLabel is not null) keys.Add("Label");
                else keys.Remove("Label");
            }
            nextXmpKeys = keys.Count == 0 ? [] : keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        return existing with
        {
            Photo = existing.Photo with
            {
                Rating = nextRating,
                ColorLabel = nextLabel,
                RawColorLabel = nextRawLabel,
                XmpKeys = nextXmpKeys
            },
            EmbeddedNotes = existing.EmbeddedNotes with
            {
                Rating = nextRating,
                ColorLabel = nextLabel
            }
        };
    }

    private static GalleryPhotoMetadata RefreshSidecarOnly(string photoPath, GalleryPhotoMetadata existing, WMXmpSidecarStamp stamp)
    {
        var xmp = stamp.Exists
            ? WMXmpMetadata.ReadEffective(photoPath)
            : WMXmpMetadata.ReadEmbedded(photoPath);
        var nextRating = xmp.Rating ?? 0;
        var nextLabel = xmp.ColorLabel ?? WMPhotoColorLabel.None;
        var nextRaw = xmp.RawLabel;
        var keys = new HashSet<string>(existing.Photo.XmpKeys, StringComparer.OrdinalIgnoreCase);
        if (xmp.Rating is not null) keys.Add("Rating");
        else keys.Remove("Rating");
        if (!string.IsNullOrWhiteSpace(nextRaw)) keys.Add("Label");
        else keys.Remove("Label");
        return existing with
        {
            Photo = existing.Photo with
            {
                Rating = nextRating,
                ColorLabel = nextLabel,
                RawColorLabel = nextRaw,
                XmpKeys = keys.Count == 0 ? [] : keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray()
            },
            EmbeddedNotes = existing.EmbeddedNotes with
            {
                Rating = nextRating,
                ColorLabel = nextLabel
            }
        };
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
