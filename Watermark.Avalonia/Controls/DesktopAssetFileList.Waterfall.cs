namespace Watermark.Avalonia.Controls;

internal sealed partial class DesktopAssetFileList
{
    internal Func<DesktopAssetRow, CancellationToken, Task<double?>>? ReadGalleryRatio { get; set; }
    private const int RatioBatchSize = 8;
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

        if (waterfallRead is null && !viewportIdle.IsEnabled && !sizing)
        {
            var batch = new List<DesktopAssetRow>(RatioBatchSize);
            for (var i = missing; i < lookahead && batch.Count < RatioBatchSize; i++)
                if (NeedsRatio(items[i])) batch.Add(items[i]);
            waterfallReadStart = missing;
            waterfallRead = new();
            _ = ReadBatchAsync(batch, read, waterfallRead);
        }
        return Math.Clamp(groups.RowStart(Math.Max(first, missing - 1)), first, end);
    }

    private bool NeedsRatio(DesktopAssetRow row) => row.WorkspaceMedia is null && !row.Offline
        && row.Facts?.Photo is not { Width: > 0, Height: > 0 } && !thumbnailRatios.ContainsKey(row.ThumbnailKey ?? row.Id);

    private async Task ReadBatchAsync(List<DesktopAssetRow> batch, Func<DesktopAssetRow, CancellationToken, Task<double?>> read,
        CancellationTokenSource request)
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
                for (var i = 0; i < batch.Count; i++)
                    thumbnailRatios[batch[i].ThumbnailKey ?? batch[i].Id] = ratios[i];
                ApplyWaterfallRatios();
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            finally { if (ReferenceEquals(request, waterfallRead)) waterfallRead = null; }
        }

        async Task<double> ReadOneAsync(DesktopAssetRow row)
        {
            try
            {
                if (await read(row, request.Token) is > 0 and var ratio && double.IsFinite(ratio))
                    return Math.Clamp(ratio, .6, 2.4);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                // An unreadable photo still gets a stable placeholder and cannot block its neighbours.
            }
            return PhotoGroupLayout.DefaultRatio;
        }
    }

    private void ApplyWaterfallRatios()
    {
        var anchor = Anchor();
        groups.SetRatios(items, thumbnailRatios);
        Reflow(anchor);
        refreshThumbnails = true;
        InvalidateMeasure();
        backdropLayer.InvalidateVisual();
        RaiseScrollInvalidated(EventArgs.Empty);
    }
}
