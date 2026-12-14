using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia;

public sealed partial class PhotoWorkspaceWindow
{
    private readonly DesktopPhotoBrowserStore browserStore;
    private PhotoBrowserState browser = PhotoBrowserState.Empty();
    private string? photoListScope;
    private bool photoListScopeInitialized;
    private Task browserSave = Task.CompletedTask;
    private PhotoXmpSyncQueue? xmpSync;
    private readonly GalleryMetadataIndex photoMetadata;
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<WMImageArtifact, GalleryPhotoMetadata> workspaceMetadata = new();
    private readonly Dictionary<string, (string Path, GalleryFile File)> workspaceFiles = [];
    private readonly PhotoDetailsPanel details = new() { IsVisible = false, ZIndex = 5 };
    private readonly Grid galleryDetailsHost = new() { Width = 335, IsVisible = false };
    private Dictionary<string, long> addedIndices = new(PhotoGalleryCatalog.Paths);
    private CancellationTokenSource? enrichment;
    private CancellationTokenSource? detailsLoad;
    private NativePreviewBitmapCache.Lease? detailsPixels;
    private string? detailsKey;
    private (string? Selection, string Path)? inspectedFile;

    private void ConfigurePhotoBrowser()
    {
        xmpSync = new PhotoXmpSyncQueue(OnPhotoXmpSyncCompleted);
        mediaPane.AppearanceChanged += grid => UpdateBrowser(state => state with { Grid = grid });
        mediaPane.ReducePhotoMotion = () => OperatingSystem.IsMacOS() && Platforms.MacOS.MacWindowChrome.PrefersReducedMotion;
        mediaPane.OptionsChanged += options =>
        {
            var scope = photoListScope;
            UpdateBrowser(state => (state with { Ordering = options })
                .WithListPreferences(scope, value => value with { Ordering = options }));
            _ = RunAsync(EnrichGalleryAsync);
        };
        mediaPane.ColumnLayoutChanged += layout => UpdatePhotoListPreferences(value => value with { Layout = layout });
        mediaPane.AvailableTags = () => browser.TagLibrary;
        mediaPane.FilterPanelOpened += () => _ = RunAsync(() => EnrichGalleryAsync(force: true));
        mediaPane.FilterChanged += () =>
        {
            if (ShowingGalleryFiles)
            {
                PresentGalleryFiles();
                _ = RunAsync(EnrichGalleryAsync);
            }
            else
            {
                enrichment?.Cancel();
                enrichment = null;
                mediaSignature = null;
                Refresh();
            }
        };
        mediaPane.MergePhotosChanged += merge =>
        {
            UpdateBrowser(state => state with { MergePhotos = merge });
            if (ShowingGalleryFiles)
            {
                PresentGalleryFiles();
                if (merge) _ = RunAsync(() => EnrichGalleryAsync(force: true));
            }
        };
        mediaPane.InfoRequested += () => SetDetailsOpen(!browser.InfoOpen);
        mediaPane.WorkspaceFacts = media =>
        {
            var file = WorkspaceFile(media);
            var data = photoMetadata.Cached(file) ?? WorkspaceMetadata(media);
            return FactsFor(file, data);
        };
        details.SectionsChanged += collapsed => UpdateBrowser(state => state with { CollapsedSections = collapsed });
        details.CloseRequested += () => SetDetailsOpen(false);
        details.EditMetadataRequested += path => _ = RunAsync(() => EditPhotoMetadataAsync(path));
        details.RefreshRequested += () =>
        {
            workspaceFiles.Clear();
            if (DetailsTarget() is { } t)
            {
                photoMetadata.Invalidate(t.File.Row.ThumbnailKey!);
                _ = RunAsync(() => RefreshPhotoXmpFromDiskAsync(t.File));
            }
            detailsKey = null;
            SyncPhotoDetails();
            _ = RunAsync(EnrichGalleryAsync);
        };
        details.PreviewModeChanged += show => UpdateBrowser(state => state with { Histogram = show });
        details.CopyRequested += text => _ = RunAsync(async () =>
        {
            if (Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(text);
                if (!closed) ShowToast("已复制到剪贴板");
            }
        });
        details.MapRequested += url => _ = RunAsync(() => NativeDialogs.OpenUrlAsync(url));
        details.NotesChanged += (path, note) =>
        {
            var targets = ShowingGalleryFiles ? ExpandSyncedPairPaths(path) : [path];
            var previousNotes = new Dictionary<string, PhotoNotes>(PhotoGalleryCatalog.Paths);
            foreach (var target in targets)
            {
                var prev = browser.Notes.GetValueOrDefault(NoteKey(target))
                    ?? (indexedGalleryFiles.TryGetValue(target, out var gf) ? photoMetadata.Cached(gf)?.EmbeddedNotes : null)
                    ?? new PhotoNotes();
                previousNotes[target] = prev;
            }
            UpdateBrowser(state =>
            {
                var next = state;
                foreach (var target in targets)
                    next = next.WithNote(NoteKey(target), note);
                return next;
            });
            foreach (var target in targets)
                EnqueuePhotoXmpSync(target, previousNotes[target], note);
            RefreshPhotoOrganization();
        };
    }

    private void SyncPhotoListPreferences()
    {
        var scope = ShowingGalleryFiles && activeTab is { } tab ? $"{tab.Kind}:{tab.Id}" : null;
        if (photoListScopeInitialized && photoListScope == scope) return;
        photoListScopeInitialized = true;
        photoListScope = scope;
        var preferences = browser.ListPreferences(scope);
        if (preferences.Ordering is { } ordering &&
            (!Enum.IsDefined(ordering.Sort) || !Enum.IsDefined(ordering.Group)))
            preferences = preferences with { Ordering = null };
        mediaPane.SetColumnPreferences(preferences, browser.Ordering);
    }

    private void UpdatePhotoListPreferences(Func<PhotoListColumnPreferences, PhotoListColumnPreferences> change)
    {
        var scope = photoListScope;
        UpdateBrowser(state => state.WithListPreferences(scope, change));
    }

    private void UpdateBrowser(Func<PhotoBrowserState, PhotoBrowserState> change)
    {
        browser = change(browser);
        browserSave = SaveAsync(browserSave);
        async Task SaveAsync(Task previous)
        {
            await previous;
            try { await browserStore.UpdateAsync(stored => change(stored.Normalize())); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            { if (!closed) ShowToast($"保存图库设置失败：{e.Message}", true); }
        }
    }

    private PhotoFileFacts FactsFor(GalleryFile file, GalleryPhotoMetadata? data)
    {
        var notes = browser.Notes.GetValueOrDefault(NoteKey(file.Path)) ?? data?.EmbeddedNotes;
        return new(file.Length >= 0 ? file.Length : null, file.Created > 0 ? file.Created : null,
            file.Modified > 0 ? file.Modified : null, addedIndices.TryGetValue(file.Path, out var added) ? added : long.MaxValue,
            data?.Photo, data?.DurationMs, data?.Place, notes, Path.GetDirectoryName(file.Path));
    }

    private bool NeedsMetadata(PhotoListOptions options) =>
        mediaPane.EffectiveMergePhotos ||
        mediaPane.Filter.NeedsMetadata ||
        options.Sort is PhotoSort.Taken or PhotoSort.Dimensions or PhotoSort.Duration ||
        options.Group is PhotoGroup.Day or PhotoGroup.Month or PhotoGroup.Year or PhotoGroup.Place or PhotoGroup.Camera or PhotoGroup.Lens or PhotoGroup.Rating or PhotoGroup.ColorLabel;

    private DesktopAssetRow[] BuildGalleryRows(GalleryFile[] files)
    {
        var external = IsExternal;
        var offline = ExternalOffline;
        return files.Select(file => file.Row with { Facts = FactsFor(file, photoMetadata.Cached(file)), External = external, Offline = offline }).ToArray();
    }

    private async Task<PhotoListSnapshot?> PrepareGroupedGalleryAsync(GalleryFile[] files, CancellationToken token)
    {
        if (files.Length == 0) return null;
        // A result is usable only for the view preferences and notes it was built with.
        while (mediaPane.Options is { Group: not PhotoGroup.None } options)
        {
            var filter = mediaPane.Filter;
            var merge = mediaPane.EffectiveMergePhotos;
            if (!ExternalOffline && NeedsMetadata(options))
            {
                var missing = files.Where(file => merge ? photoMetadata.NeedsStackMetadata(file) : photoMetadata.Cached(file) is null).ToArray();
                if (missing.Length > 0)
                    await Task.Run(() => Parallel.ForEach(missing, new ParallelOptions
                    {
                        MaxDegreeOfParallelism = 4,
                        CancellationToken = token
                    }, file => photoMetadata.Read(file, token, requireCurrentSchema: merge)), token);
            }
            token.ThrowIfCancellationRequested();
            if (closed || closing) return null;
            if (options != mediaPane.Options || filter != mediaPane.Filter || merge != mediaPane.EffectiveMergePhotos) continue;

            var notes = browser.Notes;
            var fileOrder = addedIndices;
            var offline = ExternalOffline;
            var rows = BuildGalleryRows(files);
            var snapshot = await Task.Run(() => new PhotoListSnapshot(rows, options, filter, merge), token);
            token.ThrowIfCancellationRequested();
            if (options == mediaPane.Options && filter == mediaPane.Filter && merge == mediaPane.EffectiveMergePhotos && offline == ExternalOffline &&
                ReferenceEquals(notes, browser.Notes) && ReferenceEquals(fileOrder, addedIndices))
                return snapshot;
        }
        return null;
    }

    private Task EnrichGalleryAsync() => EnrichGalleryAsync(false);

    private async Task EnrichGalleryAsync(bool force)
    {
        if (ExternalOffline || (!force && !NeedsMetadata(mediaPane.Options)) || closed || closing) return;
        var gallery = ShowingGalleryFiles;
        var requireStackSchema = gallery && mediaPane.EffectiveMergePhotos;
        var files = gallery ? galleryFiles : host.Controller.State.Media.Where(NeedsOriginalMetadata).Select(WorkspaceFile).ToArray();
        if (files.Length == 0) return;
        bool FileNeedsRead(GalleryFile file) => requireStackSchema ? photoMetadata.NeedsStackMetadata(file) : photoMetadata.Cached(file) is null;
        if (gallery && files.All(file => !FileNeedsRead(file))
            && galleryRows.Count == files.Length && galleryRows.All(r => r.Facts?.Photo is not null))
            return;
        enrichment?.Cancel();
        galleryMetadataStatus.Text = requireStackSchema ? "正在识别连拍与包围曝光…" : "正在读取图片信息…";
        galleryMetadataStatus.IsVisible = gallery && (files.Length > 64 || requireStackSchema) && files.Any(FileNeedsRead);
        using var load = new CancellationTokenSource();
        enrichment = load;
        try
        {
            var missing = files.Where(FileNeedsRead).ToArray();
            if (missing.Length > 0)
            {
                await Task.Run(() => Parallel.ForEach(missing, new ParallelOptions
                {
                    MaxDegreeOfParallelism = 4,
                    CancellationToken = load.Token
                }, file => photoMetadata.Read(file, load.Token, requireCurrentSchema: requireStackSchema)), load.Token);
            }
            if (load.IsCancellationRequested || closing || closed) return;
            if (gallery && ReferenceEquals(files, galleryFiles))
            {
                presentedFiles = null;
                PresentGalleryFiles();
            }
            else if (!gallery && !ShowingGalleryFiles)
            {
                enrichment = null;
                mediaSignature = null;
                Refresh();
            }
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(enrichment, load))
            {
                enrichment = null;
                galleryMetadataStatus.IsVisible = false;
            }
        }
    }

    private bool NeedsOriginalMetadata(WMWorkspaceMedia media)
    {
        if (media.Artifact.Metadata is null) return true;
        return mediaPane.Options.Sort == PhotoSort.Duration && IsAnimationFormat(media.DisplayName);
    }

    private static bool IsAnimationFormat(string name) =>
        Path.GetExtension(name).ToLowerInvariant() is ".webp" or ".png";

    private async Task RememberGalleryOrderAsync(PhotoGallery gallery, CancellationToken token)
    {
        if (galleryFiles.All(f => addedIndices.ContainsKey(f.Path))) return;
        var discovered = galleryFiles.Select(f => f.Path).ToArray();
        var options = await galleryCatalog.UpdateAsync(all => all.Select(g => g.Id == gallery.Id
            ? g with { AddedOrder = (g.AddedOrder ?? g.Files).Concat(discovered).Distinct(PhotoGalleryCatalog.Paths).ToArray() } : g).ToArray());
        token.ThrowIfCancellationRequested();
        if (activeGallery?.Id != gallery.Id || closed || closing) return;
        SetGalleryOptions(options, activeTab);
    }

    private GalleryFile WorkspaceFile(WMWorkspaceMedia media)
    {
        var path = OriginalPath(media) ?? media.Artifact.FilePath;
        if (indexedGalleryFiles.TryGetValue(path, out var file)) return file;
        if (workspaceFiles.TryGetValue(media.Id, out var cached) && PhotoGalleryCatalog.Paths.Equals(cached.Path, path))
            return cached.File;
        var info = new FileInfo(path);
        try
        {
            if (info.Exists)
            {
                var original = new GalleryFile(path, info.Length, info.LastWriteTimeUtc.Ticks, null, true, info.CreationTimeUtc.Ticks);
                workspaceFiles[media.Id] = (path, original);
                return original;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new(path, -1, 0, null, true);
    }

    private GalleryPhotoMetadata WorkspaceMetadata(WMWorkspaceMedia media) =>
        workspaceMetadata.GetValue(media.Artifact, artifact =>
        {
            var photo = artifact.Metadata ?? new WMPhotoMetadata();
            return GalleryPhotoMetadata.From(photo with { Width = photo.Width ?? artifact.Width, Height = photo.Height ?? artifact.Height },
                artifact.Exif);
        });

    private string? BrowserSelection => ShowingGalleryFiles ? currentPath : host.Controller.State.CurrentMediaId;

    private (GalleryFile File, WMWorkspaceMedia? Media)? DetailsTarget()
    {
        if (ShowingGalleryFiles && ExternalOffline) return null;
        if (inspectedFile is { } requested && requested.Selection != BrowserSelection) inspectedFile = null;
        var requestedPath = inspectedFile?.Path;
        var candidate = requestedPath ?? currentPath;
        if (candidate is not null && ShowingGalleryFiles)
        {
            var resolved = ResolvePrimaryPhotoPath(candidate);
            if (mediaPane.InFilter(resolved) && indexedGalleryFiles.TryGetValue(resolved, out var file))
                return (file, null);
        }
        if (galleryMode) return null;
        var media = requestedPath is null ? host.Controller.State.CurrentMedia : host.Controller.State.Media.FirstOrDefault(m =>
            m.Id == requestedPath || PhotoGalleryCatalog.Paths.Equals(OriginalPath(m), requestedPath));
        return media is null ? null : (WorkspaceFile(media), media);
    }

    private void SetDetailsOpen(bool open)
    {
        if (open != browser.InfoOpen) UpdateBrowser(state => state with { InfoOpen = open });
        LayoutPhotoDetails();
        SyncPhotoDetails();
    }

    private void LayoutPhotoDetails()
    {
        if (imageTool is not null)
        {
            galleryDetailsHost.IsVisible = details.IsVisible = false;
            photoViewerOverlay.SetInfoVisible(false);
            UpdateWorkspaceInspectorColumns(Bounds.Width);
            return;
        }
        var inViewer = photoViewerOverlay.IsVisible;
        var parent = inViewer ? photoViewerOverlay.DetailsHost : galleryMode ? galleryDetailsHost : workspacePage;
        if (!ReferenceEquals(details.Parent, parent))
        {
            (details.Parent as Panel)?.Children.Remove(details);
            Grid.SetColumn(details, inViewer || galleryMode ? 0 : 2);
            parent.Children.Add(details);
        }
        var hideForOverview = !inViewer && galleryMode && ShowingGalleryOverview;
        var showDetails = browser.InfoOpen && !hideForOverview;
        photoViewerOverlay.SetInfoVisible(inViewer && browser.InfoOpen);
        galleryDetailsHost.IsVisible = !inViewer && galleryMode && showDetails;
        details.IsVisible = showDetails && !libraryPage.IsVisible;
        UpdateWorkspaceInspectorColumns(Bounds.Width);
        mediaPane.SetInfoVisible(browser.InfoOpen);
    }

    private Task ShowPhotoMetadataAsync()
    {
        inspectedFile = null;
        SetDetailsOpen(true);
        return Task.CompletedTask;
    }

    private Task ShowFileMetadataAsync(string path)
    {
        inspectedFile = (BrowserSelection, path);
        SetDetailsOpen(true);
        return Task.CompletedTask;
    }

    private void SyncPhotoDetails()
    {
        if (closing || closed) return;
        var target = browser.InfoOpen && details.IsVisible ? DetailsTarget() : null;
        var key = target is { } t ? $"{t.File.Row.ThumbnailKey}|{t.Media?.Id}" : null;
        if (detailsKey == key) return;
        detailsKey = key;
        detailsLoad?.Cancel();
        details.Clear(key is null ? "选择图片以查看详细信息" : "正在读取图片信息…");
        detailsPixels?.Dispose(); detailsPixels = null;
        if (target is { } selected) _ = RunAsync(() => LoadPhotoDetailsAsync(selected.File, selected.Media));
    }

    private GalleryPhotoMetadata ReadPhotoMetadata(GalleryFile file, WMWorkspaceMedia? media, CancellationToken token, bool includeTags)
    {
        if (media is null) return photoMetadata.Read(file, token, includeTags);
        var data = WorkspaceMetadata(media);
        if (file.Length < 0 || media.Artifact.Metadata is not null && (!includeTags || !IsAnimationFormat(media.DisplayName)))
            return data;
        var original = photoMetadata.Read(file, token, includeTags: true);
        if (media.Artifact.Metadata is not null) return data with { DurationMs = original.DurationMs };
        var tags = new Dictionary<string, string>(original.Exif, StringComparer.Ordinal);
        foreach (var (key, value) in data.Exif) tags[key] = value;
        return GalleryPhotoMetadata.From(original.Photo with
        {
            Width = original.Photo.Width ?? data.Photo.Width,
            Height = original.Photo.Height ?? data.Photo.Height
        }, tags, original.DurationMs);
    }

    private async Task LoadPhotoDetailsAsync(GalleryFile file, WMWorkspaceMedia? media)
    {
        using var load = new CancellationTokenSource();
        detailsLoad = load;
        NativePreviewBitmapCache.Lease? lease = null;
        try
        {
            var data = await Task.Run(() => ReadPhotoMetadata(file, media, load.Token, includeTags: true), load.Token);
            if (load.IsCancellationRequested || closing || closed) return;
            details.Show(file, data, browser.Notes.GetValueOrDefault(NoteKey(file.Path)) ?? data.EmbeddedNotes, media?.DisplayName,
                media is null && CanEditPhotoMetadata(file.Path));
            if (media is not null && host.Controller.GetMediaPreviewUrl(media.Id) is { } url)
                lease = await LoadWorkspaceThumbnailAsync(url, load.Token);
            else lease = await LoadGalleryThumbnailAsync(file.Row, load.Token);
            if (load.IsCancellationRequested || closing || closed) return;
            details.SetPreview(lease?.Bitmap);
            detailsPixels = lease; lease = null;
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested) { }
        finally { lease?.Dispose(); if (ReferenceEquals(detailsLoad, load)) detailsLoad = null; }
    }

    private void EnqueuePhotoXmpSync(string path, PhotoNotes before, PhotoNotes after)
    {
        var updateRating = before.Rating != after.Rating;
        var updateColor = before.ColorLabel != after.ColorLabel;
        if (!updateRating && !updateColor) return;
        if (xmpSync is null || !Path.IsPathFullyQualified(path) || ProtectedFile(path) || !File.Exists(path)) return;

        var previousKey = indexedGalleryFiles.TryGetValue(path, out var file) ? file.Row.ThumbnailKey : null;
        xmpSync.Enqueue(path, previousKey, after.Rating, after.ColorLabel, updateRating, updateColor);
    }

    private void OnPhotoXmpSyncCompleted(PhotoXmpSyncCompleted completed)
    {
        // Embedded XMP updates preserve image pixels verbatim; keep the active session's
        // GalleryFile thumbnail key intact so thumbnails are never decoded a second time,
        // while writing the new length/mtime metadata cache key for future sessions.
        var newKey = completed.Result.PhotoLength is { } len && completed.Result.PhotoModifiedUtcTicks is { } mod
            ? $"{completed.PhotoPath}|{len}|{mod}"
            : completed.PreviousKey;
        var stamp = WMXmpMetadata.GetSidecarStamp(completed.PhotoPath);
        photoMetadata.UpdateXmpInCache(
            completed.PreviousKey,
            newKey,
            completed.Rating,
            completed.ColorLabel,
            completed.UpdateRating,
            completed.UpdateColorLabel,
            stamp);
    }

    private async Task RefreshPhotoXmpFromDiskAsync(GalleryFile file)
    {
        if (ExternalOffline || !Path.IsPathFullyQualified(file.Path) || !File.Exists(file.Path)) return;
        var xmp = await Task.Run(() => WMXmpMetadata.ReadEffective(file.Path));
        if (closed || closing) return;
        var noteKey = NoteKey(file.Path);
        if (!browser.Notes.TryGetValue(noteKey, out var existing)) return;

        var diskRating = xmp.Rating ?? 0;
        var diskColor = xmp.ColorLabel ?? WMPhotoColorLabel.None;
        if (existing.Rating == diskRating && existing.ColorLabel == diskColor) return;

        var synced = existing with { Rating = diskRating, ColorLabel = diskColor };
        UpdateBrowser(state => state.WithNote(noteKey, synced));
        details.SyncMarks(file.Path, synced);
        RefreshPhotoOrganization();
    }
}
