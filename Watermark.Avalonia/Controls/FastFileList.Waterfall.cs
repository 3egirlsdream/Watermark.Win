namespace Watermark.Avalonia.Controls;

internal sealed partial class FastFileList
{
    internal Func<DesktopAssetRow, bool, CancellationToken, Task<double?>>? ReadGalleryRatio { get; set; }
    private const int RatioBatchSize = 8;
    private readonly HashSet<string> waterfallHeaderMisses = new(StringComparer.Ordinal);
    private CancellationTokenSource? waterfallRead;
    private int waterfallReadStart;

    private void CancelWaterfallRead()
    {
        waterfallRead?.Cancel();
        waterfallRead = null;
    }

    private int ReadyWaterfallEnd(int first, int end)
    {
        if (isListView || !Appearance.Compact || ReadGalleryRatio is not { } read || first == end) return end;

        // The first photo of the next row participates in the previous row's wrap decision.
        var lookahead = Math.Min(items.Count, end + 1);
        var missing = first;
        while (missing < lookahead && !NeedsRatio(items[missing])) missing++;
        if (waterfallRead is not null && (waterfallReadStart < first || waterfallReadStart >= lookahead))
            CancelWaterfallRead();
        if (missing == lookahead) return end;

        if (waterfallRead is null && !sizing)
        {
            // Image headers can keep up with scrolling. Defer thumbnail decoding until it settles.
            var allowDecode = !viewportIdle.IsEnabled;
            var batch = new List<DesktopAssetRow>(RatioBatchSize);
            var start = missing;
            for (var i = missing; i < lookahead && batch.Count < RatioBatchSize; i++)
            {
                var row = items[i];
                if (!NeedsRatio(row) || (!allowDecode && waterfallHeaderMisses.Contains(row.ThumbnailKey ?? row.Id)))
                    continue;
                if (batch.Count == 0) start = i;
                batch.Add(row);
            }
            if (batch.Count > 0)
            {
                waterfallReadStart = start;
                waterfallRead = new();
                _ = ReadBatchAsync(batch, read, allowDecode, waterfallRead);
            }
        }
        return Math.Clamp(groups.RowStart(Math.Max(first, missing - 1)), first, end);
    }

    private bool NeedsRatio(DesktopAssetRow row) => row.WorkspaceMedia is null && !row.Offline && !row.IsSubAlbum
        && row.Facts?.Photo is not { Width: > 0, Height: > 0 } && !thumbnailRatios.ContainsKey(row.ThumbnailKey ?? row.Id);

    private async Task ReadBatchAsync(List<DesktopAssetRow> batch, Func<DesktopAssetRow, bool, CancellationToken, Task<double?>> read,
        bool allowDecode, CancellationTokenSource request)
    {
        using (request)
        {
            try
            {
                // Even memory hits must finish outside the measure pass that scheduled this batch.
                await Task.Yield();
                request.Token.ThrowIfCancellationRequested();
                var ratios = await Task.WhenAll(batch.Select(ReadOneAsync));
                if (request.IsCancellationRequested) return;
                waterfallRead = null;
                var changed = false;
                for (var i = 0; i < batch.Count; i++)
                {
                    var key = batch[i].ThumbnailKey ?? batch[i].Id;
                    if (ratios[i] is null && !allowDecode) waterfallHeaderMisses.Add(key);
                    else
                    {
                        waterfallHeaderMisses.Remove(key);
                        thumbnailRatios[key] = ratios[i] ?? PhotoGroupLayout.DefaultRatio;
                        changed = true;
                    }
                }
                if (changed) ApplyWaterfallRatios();
                else
                {
                    refreshThumbnails = true;
                    InvalidateMeasure();
                }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            finally { if (ReferenceEquals(request, waterfallRead)) waterfallRead = null; }
        }

        async Task<double?> ReadOneAsync(DesktopAssetRow row)
        {
            try
            {
                if (await read(row, allowDecode, request.Token) is > 0 and var ratio && double.IsFinite(ratio))
                    return Math.Clamp(ratio, .6, 2.4);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                // The settled layout can use the default ratio for an unreadable photo.
            }
            return null;
        }
    }

    private void ApplyWaterfallRatios()
    {
        var anchor = Anchor();
        // Each batch can shift row breaks. Keep the same photo until the next scroll
        // instead of choosing an earlier first item after every partial reflow.
        if (anchor.First >= 0) preferredLayoutAnchor ??= items[anchor.First].Id;
        groups.SetRatios(items, thumbnailRatios);
        Reflow(anchor, trackInput: false);
        refreshThumbnails = true;
        InvalidateMeasure();
        InvalidateRows();
        RaiseScrollInvalidated(EventArgs.Empty);
    }
}
