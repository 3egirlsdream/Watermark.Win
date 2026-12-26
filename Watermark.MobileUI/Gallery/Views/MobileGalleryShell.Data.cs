using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;

namespace Watermark.MobileUI.Gallery;

public sealed partial class MobileGalleryShell
{
    private async Task InitializeAsync()
    {
        var token = lifetime.Token;
        var galleriesTask = catalog.ReadAsync(token);
        var stateTask = preferences.ReadStateAndThumbnailColumnsAsync(token);
        await Task.WhenAll(galleriesTask, stateTask);
        galleries = galleriesTask.Result;
        (state, var thumbCols, var savedAlbumOrdering) = stateTask.Result;
        lastThumbnailColumns = state.GridColumns >= 2 ? Math.Clamp(state.GridColumns, 2, 8) : thumbCols;
        ordering = MobileGalleryOrdering.NormalizeMobileOptions(
            new(Parse(state.SortField, MobileGalleryOrdering.DefaultOptions.Sort), state.SortDescending,
                Parse(state.GroupField, PhotoGroup.None), IgnoreFileFormat: state.IgnoreFileFormat),
            allowFolderGroup: true);
        albumOrdering = savedAlbumOrdering;
        active = state.ActiveGalleryId is { } id && (galleries.Any(item => item.Id == id) ||
            id == Favorites || id.StartsWith(TagPrefix, StringComparison.Ordinal)) ? id : galleries[0].Id;
        RefreshLayout();
        await ReloadAsync(refreshCatalog: false);

        static T Parse<T>(string value, T fallback) where T : struct, Enum => Enum.TryParse<T>(value, out var parsed) ? parsed : fallback;
    }

    private void OnVolumesChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (!disposed && operationCount == 0) PendingLoad = RunAsync(async () =>
        {
            var previouslyOnline = galleries.Where(IsOnline).Select(gallery => gallery.Id).ToHashSet(StringComparer.Ordinal);
            await ReloadAsync();
            if (disposed || pages.Count > 0 || Dialogs.Count > 0) return;
            var reconnected = galleries.FirstOrDefault(gallery => !previouslyOnline.Contains(gallery.Id) && IsOnline(gallery));
            if (reconnected is not null)
                toast.Show($"已连接“{reconnected.Name}”", false, "立即选片", () => _ = RunAsync(() => SwitchGalleryAsync(reconnected.Id)));
        });
    });

    public async Task SwitchGalleryAsync(string galleryId)
    {
        if (disposed || operationCount > 0) return;
        if (active == galleryId) { CloseSwitcher(); return; }
        if (!isLoading) offsets[active] = photoScroll.Offset.Y;
        selection.Clear();
        RebuildSelectionRanks();
        active = galleryId;
        filter = new();
        CloseSwitcher();
        CloseRightDrawer();
        await Task.WhenAll(PersistActiveAsync(galleryId), ReloadAsync(refreshCatalog: false));
    }

    private async Task PersistActiveAsync(string galleryId)
    {
        await selectionWrites.WaitAsync(lifetime.Token);
        try { await preferences.SetActiveGalleryAsync(galleryId, lifetime.Token); }
        finally { selectionWrites.Release(); }
    }

    public Task RefreshAsync() => RunAsync(() => ReloadAsync());

    private async Task ReloadAsync(bool refreshCatalog = true)
    {
        loading?.Cancel();
        indexing?.Cancel();
        indexing = null;
        var current = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        loading = current;
        var token = current.Token;
        var requested = active;
        inventory = [];
        metadata.Clear();
        metadataRead.Clear();
        loadError = null;
        try
        {
            if (refreshCatalog) galleries = await catalog.ReadAsync(token);
            token.ThrowIfCancellationRequested();
            var gallery = CurrentGallery;
            if (gallery is null && requested != Favorites && !requested.StartsWith(TagPrefix, StringComparison.Ordinal))
            {
                active = galleries[0].Id;
                gallery = CurrentGallery;
            }
            var isEmptyLocal = gallery is { ExternalVolume: null, Folders.Length: 0, ImportedFiles.Length: 0 };
            if (!isEmptyLocal)
            {
                isLoading = true;
                ApplyVisibleEntries();
            }

            Task<IReadOnlyList<MobileStorageVolume>>? volumesTask = null;
            try
            {
                volumesTask = storage.GetExternalVolumesAsync(token);
                if (volumesTask.IsCompleted)
                {
                    volumes = await volumesTask;
                    volumesTask = null;
                }
                else if (!isEmptyLocal)
                {
                    volumes = await volumesTask;
                    volumesTask = null;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                volumes = [];
                volumesTask = null;
            }
            token.ThrowIfCancellationRequested();
            online = gallery is not null && IsOnline(gallery);
            RenderToolbar(); RenderTabs(); RenderBanner();
            var scanned = new Dictionary<string, MobilePhotoEntry>(StringComparer.Ordinal);
            if (gallery is not null)
            {
                if (!isEmptyLocal)
                    await ScanAsync(gallery, scanned, token, publish: true);
            }
            else
            {
                foreach (var item in galleries) await ScanAsync(item, scanned, token, publish: false);
            }
            token.ThrowIfCancellationRequested();
            inventory = scanned.Values.ToArray();
            if (gallery?.ExternalVolume is { } volume)
            {
                var selected = state.ExternalCheckedByVolume.GetValueOrDefault(volume.Id) ?? [];
                var byPath = inventory.ToDictionary(entry => entry.RelativePath, StringComparer.Ordinal);
                selection.Clear();
                selection.AddRange(selected.Where(byPath.ContainsKey).Select(path => byPath[path]));
            }
            else
            {
                for (var i = selection.Count - 1; i >= 0; i--)
                {
                    if (scanned.TryGetValue(selection[i].EntryId, out var entry)) selection[i] = entry;
                    else selection.RemoveAt(i);
                }
            }
            RebuildSelectionRanks();
            var stateSnapshot = state;
            var filterSnapshot = filter;
            var orderingSnapshot = ordering;
            var activeSnapshot = active;
            var metadataSnapshot = metadata.Count > 0 ? new Dictionary<string, Watermark.Shared.Models.WMPhotoMetadata>(metadata, StringComparer.Ordinal) : null;
            var entriesSnapshot = inventory;
            var tagSnapshot = activeSnapshot.StartsWith(TagPrefix, StringComparison.Ordinal) ? activeSnapshot[TagPrefix.Length..] : null;
            var built = await Task.Run(() => MobileGalleryOrdering.BuildSnapshot(
                entriesSnapshot, stateSnapshot, metadataSnapshot, filterSnapshot, orderingSnapshot, activeSnapshot == Favorites, tagSnapshot), token);
            token.ThrowIfCancellationRequested();
            isLoading = false;
            ApplyBuiltResult(built);
            RefreshSelection(); RenderBanner();
            if (volumesTask is not null)
                _ = FinishDeferredVolumesAsync(volumesTask, token);
            if (offsets.TryGetValue(active, out var offset))
                Dispatcher.UIThread.Post(() =>
                {
                    if (!disposed && active == requested && photoScroll.Offset.Y < 1)
                        photoScroll.Offset = new Vector(0, offset);
                }, DispatcherPriority.Loaded);
            QueueIndexIfNeeded();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            Console.Error.WriteLine("读取移动图库失败 " + ex.GetType().Name);
            loadError = "无法读取图库。请检查存储访问权限。";
        }
        finally
        {
            if (ReferenceEquals(loading, current))
            {
                loading = null;
                isLoading = false;
                if (!disposed) RenderEmpty();
            }
            current.Dispose();
        }
    }

    private async Task ScanAsync(MobileGalleryRecord gallery, Dictionary<string, MobilePhotoEntry> result,
        CancellationToken ct, bool publish)
    {
        if (gallery.ExternalVolume is { } external)
        {
            var connected = FindConnected(gallery);
            if (connected is not null)
            {
                var live = new Dictionary<string, MobilePhotoEntry>(StringComparer.Ordinal);
                try
                {
                    var nextUpdate = Environment.TickCount64 + 600;
                    await foreach (var batch in storage.ScanFolderAsync(connected with { IsReadOnly = true }, ct))
                    {
                        foreach (var entry in batch)
                        {
                            var photo = MobileGalleryCatalog.AsExternal(entry, external.Id);
                            live[photo.EntryId] = photo;
                        }
                        if (publish && Environment.TickCount64 >= nextUpdate)
                        {
                            if (!photos.IsViewportMoving) Publish(live.Values);
                            nextUpdate = Environment.TickCount64 + 450;
                        }
                    }
                    await catalog.UpdateExternalInventoryAsync(gallery.Id, live.Values.ToArray(), ct);
                    foreach (var entry in live.Values) result.TryAdd(entry.EntryId, entry);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (publish) online = false;
                }
            }
            foreach (var entry in MobileGalleryCatalog.GetExternalOfflineEntries(gallery)) result.TryAdd(entry.EntryId, entry);
            return;
        }
        var excluded = gallery.ExcludedEntryIds.ToHashSet(StringComparer.Ordinal);
        var nextPublish = Environment.TickCount64 + 600;
        foreach (var folder in gallery.Folders)
        {
            try
            {
                await foreach (var batch in storage.ScanFolderAsync(new(folder.Id, folder.DisplayName, folder.RootUriOrPath,
                    folder.Kind, folder.IsRemovable, folder.IsReadOnly, true), ct))
                {
                    foreach (var entry in batch)
                    {
                        if (excluded.Contains(entry.EntryId)) continue;
                        // Local scans and explicit imports share a single identity for the same original.
                        var photo = Path.IsPathFullyQualified(entry.SourceUriOrPath)
                            ? entry with { EntryId = "file:" + entry.SourceUriOrPath, IsExternal = false, VolumeId = null }
                            : entry with { IsExternal = false, VolumeId = null };
                        if (!excluded.Contains(photo.EntryId)) result.TryAdd(photo.EntryId, photo);
                    }
                    if (publish && Environment.TickCount64 >= nextPublish)
                    {
                        if (!photos.IsViewportMoving) Publish(result.Values);
                        nextPublish = Environment.TickCount64 + 450;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (publish) ShowToast($"无法读取“{folder.DisplayName}”。", true);
            }
        }
        if (gallery.ImportedFiles.Length == 0) return;
        var imported = await Task.Run(() =>
        {
            var photos = new List<MobilePhotoEntry>(gallery.ImportedFiles.Length);
            foreach (var path in gallery.ImportedFiles)
            {
                ct.ThrowIfCancellationRequested();
                try { photos.Add(MobileGalleryCatalog.FromLocalPath(path)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return photos;
        }, ct);
        foreach (var entry in imported) result.TryAdd(entry.EntryId, entry);
    }

    private async Task FinishDeferredVolumesAsync(Task<IReadOnlyList<MobileStorageVolume>> volumesTask, CancellationToken ct)
    {
        try
        {
            var detected = await volumesTask;
            if (disposed || ct.IsCancellationRequested) return;
            volumes = detected;
            RenderTabs();
            RenderBanner();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void Publish(IEnumerable<MobilePhotoEntry> entries)
    {
        inventory = entries.ToArray();
        ApplyVisibleEntries();
    }

    private MobileStorageVolume? FindConnected(MobileGalleryRecord gallery)
    {
        if (gallery.ExternalVolume is not { } volume) return null;
        var matches = volumes.Where(item => item.Id == volume.Id && item.IsAuthorized && item.IsOnline).ToArray();
        return matches.FirstOrDefault(item => item.RootUriOrPath == volume.RootUriOrPath)
            ?? (matches.Length == 1 ? matches[0] : null);
    }

    internal bool IsOnline(MobileGalleryRecord gallery) => FindConnected(gallery) is not null;
    internal IEnumerable<MobileStorageVolume> UndiscoveredVolumes() => volumes.Where(volume =>
        !galleries.Any(gallery => gallery.ExternalVolume?.Id == volume.Id ||
            gallery.Folders.Any(folder => folder.RootUriOrPath == volume.RootUriOrPath)));

    private void ApplyVisibleEntries(bool animateRemoval = false)
    {
        var tag = active.StartsWith(TagPrefix, StringComparison.Ordinal) ? active[TagPrefix.Length..] : null;
        var built = MobileGalleryOrdering.BuildSnapshot(inventory, state, metadata, filter, ordering, active == Favorites, tag);
        ApplyBuiltResult(built, animateRemoval);
    }

    private void ApplyBuiltResult(MobilePhotoListResult built, bool animateRemoval = false)
    {
        var byId = built.ById;
        visibleById = byId;
        visibleEntries = built.VisibleEntries;
        photos.IsMobileSelectionMode = IsSelectionMode;
        photos.MobileSelectedCount = SelectedCount;
        photos.Present(
            built.Rows,
            currentMediaId: null,
            getThumbnail: _ => null,
            getHasWatermark: null,
            getThumbnailLease: row => byId.TryGetValue(row.Id, out var entry)
                ? imaging.TryAcquireCachedThumbnail(entry, photos.ThumbnailPixels) : null,
            load: (row, ct) => byId.TryGetValue(row.Id, out var entry)
                ? imaging.GetThumbnailAsync(entry, photos.ThumbnailPixels, ct)
                : Task.FromResult<NativePreviewBitmapCache.Lease?>(null),
            selection: id => selectionRanks.GetValueOrDefault(id) > 0,
            loadCached: (row, pixels, ct) => byId.TryGetValue(row.Id, out var entry)
                ? imaging.GetDiskCachedThumbnailAsync(entry, pixels, ct)
                : Task.FromResult<NativePreviewBitmapCache.Lease?>(null),
            snapshot: built.Snapshot,
            animateMobileReflow: animateRemoval);
        RenderEmpty();
    }

    public async Task ApplyFilterAsync(MobileGalleryFilter next, PhotoListOptions options)
    {
        var normalized = MobileGalleryOrdering.NormalizeMobileOptions(options, allowFolderGroup: true);
        filter = next with { Search = next.Search.Trim() };
        ordering = normalized;
        state = await preferences.SetViewOptionsAsync(state.GridColumns, normalized, lifetime.Token);
        if (disposed) return;
        pendingMetadataRefresh = false;
        RenderToolbar(); ApplyVisibleEntries();
        QueueIndexIfNeeded();
    }

    public Task ApplyOrderingAsync(PhotoListOptions options) => ApplyFilterAsync(filter, options);

    private void FlushPendingMetadataRefresh()
    {
        if (disposed || !pendingMetadataRefresh || photos.IsViewportMoving || FrostedGlassBackdrop.IsScrolling) return;
        pendingMetadataRefresh = false;
        if (filter.NeedsMetadata || MobileGalleryOrdering.NeedsMetadata(ordering))
            ApplyVisibleEntries();
    }

    private async Task CycleLayoutAsync()
    {
        // Only 2 views: Thumbnail Grid <-> File List. Remember last thumbnail size when toggling back.
        var next = state.GridColumns == 0 ? Math.Clamp(lastThumbnailColumns, 2, 8) : 0;
        if (state.GridColumns >= 2) lastThumbnailColumns = state.GridColumns;
        state = state with { GridColumns = next };
        RefreshLayout(); RenderToolbar();
        state = await preferences.SetViewOptionsAsync(next, ordering, lifetime.Token);
        if (disposed) return;
        RefreshLayout(); RenderToolbar();
    }

    private async Task OnPinchColumnsChangedAsync(int columns)
    {
        if (disposed || state.GridColumns == 0) return;
        var clamped = Math.Clamp(columns, 2, 8);
        lastThumbnailColumns = clamped;
        state = state with { GridColumns = clamped };
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var edgePx = photos.MobileCellEdge * scale;
        photos.SetThumbnailPixels(edgePx <= 170 ? 160 : edgePx <= 420 ? 320 : 480);
        state = await preferences.SetViewOptionsAsync(clamped, ordering, lifetime.Token);
    }

    private string[] CameraBrands() => metadata.Values.Select(PhotoFilter.CameraBrand).OfType<string>()
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    private event Action<bool>? MetadataIndexUpdated;

    private void QueueIndexIfNeeded()
    {
        if (MetadataIndexUpdated is not null || filter.NeedsMetadata || MobileGalleryOrdering.NeedsMetadata(ordering))
            _ = RunAsync(IndexMetadataAsync);
    }

    private async Task IndexMetadataAsync()
    {
        if (indexing is not null) return;
        if (inventory.Length == 0) { MetadataIndexUpdated?.Invoke(true); return; }
        var requested = inventory;
        var current = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        indexing = current;
        var ct = current.Token;
        try
        {
            var nextUpdate = Environment.TickCount64;
            foreach (var batch in requested.Where(entry => !metadataRead.Contains(entry.EntryId)).Chunk(16))
            {
                var results = await Task.WhenAll(batch.Select(async entry => (entry.EntryId, await imaging.ReadMetadataAsync(entry, ct))));
                ct.ThrowIfCancellationRequested();
                foreach (var (id, result) in results)
                {
                    metadataRead.Add(id);
                    if (result is not null) metadata[id] = result;
                }
                if (Environment.TickCount64 >= nextUpdate)
                {
                    nextUpdate = Environment.TickCount64 + 250;
                    Notify(finished: false);
                }
            }
            Notify(finished: true);

            void Notify(bool finished)
            {
                MetadataIndexUpdated?.Invoke(finished);
                if (!filter.NeedsMetadata && !MobileGalleryOrdering.NeedsMetadata(ordering)) return;
                // Avoid re-grouping or shifting offsets mid-scroll (prevents vertical jitter & inertia cancellation).
                if (photos.IsViewportMoving || FrostedGlassBackdrop.IsScrolling)
                {
                    pendingMetadataRefresh = true;
                    return;
                }
                pendingMetadataRefresh = false;
                ApplyVisibleEntries();
            }
        }
        finally
        {
            if (ReferenceEquals(indexing, current)) indexing = null;
            current.Dispose();
        }
    }
}
