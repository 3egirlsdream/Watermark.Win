using Watermark.Shared.Models;

namespace Watermark.Avalonia.Galleries;

internal sealed record PhotoXmpSyncCompleted(
    string PhotoPath,
    string? PreviousKey,
    int Rating,
    WMPhotoColorLabel ColorLabel,
    bool UpdateRating,
    bool UpdateColorLabel,
    WMXmpWriteResult Result);

/// <summary>
/// Serialized, per-path coalescing background writer for XMP rating and color label updates.
/// Keeps rapid keyboard culling (0-9) instant on the UI thread while coalescing repeated edits
/// to the same photo into a single atomic disk write.
/// </summary>
internal sealed class PhotoXmpSyncQueue
{
    private sealed class PendingWrite(
        string photoPath,
        string? previousKey,
        int rating,
        WMPhotoColorLabel colorLabel,
        bool updateRating,
        bool updateColorLabel)
    {
        public string PhotoPath { get; } = photoPath;
        public string? PreviousKey { get; set; } = previousKey;
        public int Rating { get; set; } = rating;
        public WMPhotoColorLabel ColorLabel { get; set; } = colorLabel;
        public bool UpdateRating { get; set; } = updateRating;
        public bool UpdateColorLabel { get; set; } = updateColorLabel;
    }

    private readonly object gate = new();
    private readonly Dictionary<string, PendingWrite> pending = new(PhotoGalleryCatalog.Paths);
    private readonly Queue<string> order = new();
    private Task worker = Task.CompletedTask;
    private readonly Action<PhotoXmpSyncCompleted>? onCompleted;

    public PhotoXmpSyncQueue(Action<PhotoXmpSyncCompleted>? onCompleted = null)
    {
        this.onCompleted = onCompleted;
    }

    public void Enqueue(
        string photoPath,
        string? previousKey,
        int rating,
        WMPhotoColorLabel colorLabel,
        bool updateRating,
        bool updateColorLabel)
    {
        if (string.IsNullOrWhiteSpace(photoPath) || (!updateRating && !updateColorLabel))
            return;

        lock (gate)
        {
            if (pending.TryGetValue(photoPath, out var existing))
            {
                if (updateRating)
                {
                    existing.Rating = rating;
                    existing.UpdateRating = true;
                }
                if (updateColorLabel)
                {
                    existing.ColorLabel = colorLabel;
                    existing.UpdateColorLabel = true;
                }
                if (existing.PreviousKey is null && previousKey is not null)
                    existing.PreviousKey = previousKey;
            }
            else
            {
                pending[photoPath] = new PendingWrite(photoPath, previousKey, rating, colorLabel, updateRating, updateColorLabel);
                order.Enqueue(photoPath);
            }

            if (worker.IsCompleted)
                worker = Task.Run(DrainAsync);
        }
    }

    public Task FlushAsync()
    {
        Task current;
        lock (gate) current = worker;
        return current;
    }

    private Task DrainAsync()
    {
        while (true)
        {
            PendingWrite item;
            lock (gate)
            {
                if (order.Count == 0)
                    return Task.CompletedTask;

                var key = order.Dequeue();
                if (!pending.Remove(key, out item!))
                    continue;
            }

            try
            {
                var result = WMXmpMetadata.Write(
                    item.PhotoPath,
                    item.Rating,
                    item.ColorLabel,
                    item.UpdateRating,
                    item.UpdateColorLabel);

                if (result.Target != WMXmpWriteTarget.None)
                {
                    onCompleted?.Invoke(new PhotoXmpSyncCompleted(
                        item.PhotoPath,
                        item.PreviousKey,
                        item.Rating,
                        item.ColorLabel,
                        item.UpdateRating,
                        item.UpdateColorLabel,
                        result));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
            {
                // Keep local SQLite notes intact if a file is temporarily locked or read-only.
            }
        }
    }
}
