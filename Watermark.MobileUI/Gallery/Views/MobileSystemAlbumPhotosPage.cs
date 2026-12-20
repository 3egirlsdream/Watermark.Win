using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.Shared.Models;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

/// <summary>Full album contents, loaded only when the user opens an album from the preview tab.</summary>
public sealed class MobileSystemAlbumPhotosPage : UserControl, IMobileSafeAreaAware, IMobileAsyncPage, IMobileTransitionAware
{
    private static readonly PhotoListOptions DefaultOrdering = MobileGalleryOrdering.DefaultOptions;

    private readonly MobileGalleryShell shell;
    private readonly MobileThumbnailAndMetadataService imaging;
    private readonly IMobileSystemPhotoLibrary library;
    private readonly string albumId;
    private readonly string albumName;
    private readonly string? albumFingerprint;
    private readonly FastFileList photos = new() { MobileMode = true, BottomPadding = 24 };
    private readonly ScrollViewer scroll;
    private readonly Border top = new();
    private readonly Border titlePill;
    private readonly TextBlock titleText;
    private readonly Border? backCircle;
    private readonly Grid toolsHost = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly List<(Border Circle, bool Active)> toolIcons = [];
    private readonly TextBlock status = MutedText("正在读取相册照片…", 13);
    private readonly ProgressBar progressBar = new() { Height = 4, Minimum = 0, Maximum = 1, IsIndeterminate = true, Width = 198 };
    private readonly StackPanel loading = new() { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly DispatcherTimer loadingRevealTimer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly DispatcherTimer transitionFallbackTimer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(320) };
    private readonly Progress<MobilePhotoLibraryProgress> progress;
    private volatile bool loadingVisible;
    private readonly TextBlock count = MutedText("", 12);
    private readonly MobileTaskGroup work = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<string, WMPhotoMetadata> metadata = new(StringComparer.Ordinal);
    private readonly HashSet<string> metadataRead = new(StringComparer.Ordinal);
    private CancellationTokenSource? indexing;
    private MobilePhotoEntry[] entries = [];
    private MobilePhotoEntry[] visibleEntries = [];
    private Dictionary<string, MobilePhotoEntry> byId = new(StringComparer.Ordinal);
    private PhotoListOptions ordering = DefaultOrdering;
    private int lastThumbnailColumns = 3;
    private bool isListView;
    private string? loadError;
    private Thickness safe;
    private bool loadStarted;
    private bool loadCompleted;
    private bool headerScrolled;
    private bool pendingMetadataRefresh;
    private bool disposed;

    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public PhotoListOptions CurrentOrdering => ordering;
    public IReadOnlyList<MobilePhotoEntry> VisibleEntries => visibleEntries;
    internal FastFileList PhotoList => photos;

    public MobileSystemAlbumPhotosPage(MobileGalleryShell shell, MobileThumbnailAndMetadataService imaging,
        IMobileSystemPhotoLibrary library, string albumId, string albumName, string? albumFingerprint = null)
    {
        this.shell = shell; this.imaging = imaging; this.library = library;
        this.albumId = albumId; this.albumName = albumName; this.albumFingerprint = albumFingerprint;
        ordering = MobileGalleryOrdering.NormalizeMobileOptions(shell.CurrentAlbumOrdering, allowFolderGroup: false);
        TopLevel.SetAutoSafeAreaPadding(this, false);
        Token(this, BackgroundProperty, "WindowBackgroundBrush");
        photos.SetAppearance(new PhotoGridAppearance(Size: 120, Compact: false, NameOutside: false,
            Density: PhotoGridDensity.Compact, GlassCaption: false), animate: false);
        photos.MobileColumns = lastThumbnailColumns;
        photos.SetThumbnailPixels(320);
        photos.SetOptions(ordering);
        photos.Selected += OpenPhoto;
        photos.GetMobileTileBadges = id => byId.TryGetValue(id, out var entry)
            ? shell.GetTileBadgesForEntry(entry, includeSelection: false) : default;
        photos.AcquireMovingThumbnail = row => byId.TryGetValue(row.Id, out var entry)
            ? imaging.TryAcquireAnyCachedThumbnail(entry) : null;
        photos.MobileColumnsChanged += cols =>
        {
            if (!isListView) lastThumbnailColumns = Math.Clamp(cols, 2, 8);
            UpdateThumbnailPixels();
        };
        photos.SizeChanged += (_, _) => UpdateThumbnailPixels();
        photos.ViewportSettled += FlushPendingMetadataRefresh;
        scroll = Scroll(photos);
        scroll.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        progress = new(OnProgress);
        status.HorizontalAlignment = HorizontalAlignment.Center;
        status.VerticalAlignment = VerticalAlignment.Center;
        loading.Children.Add(progressBar);
        loading.Children.Add(status);

        var back = ChromeCircleButton("返回相册", "caret-left", () => _ = shell.RunAsync(async () => await shell.PopPageAsync()), scrolled: false);
        backCircle = back.Content as Border;
        titleText = Text(albumName, 18, true);
        titleText.FontWeight = FontWeight.Bold;
        titleText.MaxWidth = 156;
        count.FontSize = 12;
        Token(count, TextBlock.ForegroundProperty, "TextSecondaryBrush");
        var titleRow = Row(6, titleText, count);
        titleRow.VerticalAlignment = VerticalAlignment.Center;
        titlePill = FrostedSurface(
            titleRow,
            new CornerRadius(18),
            tone: FrostedGlassTone.Floating,
            shadow: FrostedShadowLevel.Floating,
            liveBlur: false,
            blurSigma: 16,
            padding: new Thickness(2, 0),
            active: false);
        titlePill.Height = 36;
        titlePill.VerticalAlignment = VerticalAlignment.Center;
        titlePill.HorizontalAlignment = HorizontalAlignment.Left;
        var leftGroup = Row(6, back, titlePill);
        leftGroup.VerticalAlignment = VerticalAlignment.Center;
        var bar = new Grid
        {
            Height = 54,
            ColumnDefinitions = new("*,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(14, 0, 14, 0),
            Children = { leftGroup }
        };
        Grid.SetColumn(toolsHost, 1);
        bar.Children.Add(toolsHost);
        RenderHeaderTools();

        top.Child = bar;
        top.VerticalAlignment = VerticalAlignment.Top;
        top.ZIndex = 2;
        ApplyScrollGlassBar(top, scrolled: false);
        top.SizeChanged += (_, _) => UpdateScrollTopPadding();
        photos.ScrollOffsetChanged += UpdateHeaderGlass;

        var layout = new Grid { Children = { scroll, loading, top } };
        Content = layout;
        loadingRevealTimer.Tick += (_, _) =>
        {
            loadingRevealTimer.Stop();
            if (!disposed && !loadCompleted)
            {
                loadingVisible = true;
                loading.IsVisible = true;
            }
        };
        transitionFallbackTimer.Tick += (_, _) =>
        {
            transitionFallbackTimer.Stop();
            if (!disposed) photos.SetDeferColdThumbnails(false);
        };
        if (MobileMotion.ShouldAnimatePages)
        {
            photos.SetDeferColdThumbnails(true);
            transitionFallbackTimer.Start();
        }
        if (shell.TryGetCachedSystemAlbumPhotos(albumId, albumFingerprint, ordering, shell.CurrentState, out var cachedEntries, out var cachedBuilt))
        {
            entries = cachedEntries;
            loadStarted = true;
            loadCompleted = true;
            loadingVisible = false;
            loading.IsVisible = false;
            if (cachedBuilt is not null)
                ApplyBuiltResult(cachedBuilt);
            else
                ApplyVisibleEntries();
            count.Text = $"{entries.Length} 张照片";
            QueueIndexIfNeeded();
        }
        else
        {
            StartLoad();
        }
    }

    private void RenderHeaderTools()
    {
        toolIcons.Clear();
        toolsHost.Children.Clear();
        var orderingActive = ordering.Group != PhotoGroup.None || ordering != DefaultOrdering;
        var orderingBtn = ChromeCircleButton("分组与排序", "arrows-down-up", () => _ = shell.RunAsync(OpenOrderingAsync),
            active: orderingActive, scrolled: headerScrolled);
        if (orderingBtn.Content is Border orderingCircle) toolIcons.Add((orderingCircle, orderingActive));
        var orderingSlot = new Grid { Children = { orderingBtn }, VerticalAlignment = VerticalAlignment.Center };
        if (orderingActive)
        {
            orderingSlot.Children.Add(new Border
            {
                Width = 6, Height = 6, CornerRadius = new(3), Background = Amber,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new(0, 5, 5, 0), IsHitTestVisible = false
            });
        }

        var viewBtn = ChromeCircleButton("视图切换", isListView ? "squares-four" : "rows", ToggleViewMode,
            active: false, scrolled: headerScrolled);
        if (viewBtn.Content is Border viewCircle) toolIcons.Add((viewCircle, false));

        var tools = Row(6, orderingSlot, viewBtn);
        tools.VerticalAlignment = VerticalAlignment.Center;
        toolsHost.Children.Add(tools);
    }

    private async Task OpenOrderingAsync()
    {
        var sheet = new MobilePhotoOrderingSheet(ordering, DefaultOrdering, allowFolderGroup: false);
        var dialog = shell.ShowSheet<PhotoListOptions>(sheet);
        sheet.Applied += options => dialog.Close(options);
        sheet.Cancelled += () => dialog.Close();
        if (await dialog.Result is { } next)
            ApplyOrdering(next);
    }

    public void ApplyOrdering(PhotoListOptions options)
    {
        if (disposed) return;
        var normalized = MobileGalleryOrdering.NormalizeMobileOptions(options, allowFolderGroup: false);
        ordering = normalized;
        pendingMetadataRefresh = false;
        _ = work.Run(() => shell.SaveAlbumOrderingAsync(normalized));
        RenderHeaderTools();
        ApplyVisibleEntries();
        QueueIndexIfNeeded();
    }

    private void ToggleViewMode()
    {
        if (disposed) return;
        isListView = !isListView;
        photos.IsListView = isListView;
        if (!isListView) photos.MobileColumns = Math.Clamp(lastThumbnailColumns, 2, 8);
        UpdateThumbnailPixels();
        RenderHeaderTools();
    }

    private void UpdateHeaderGlass(double offsetY)
    {
        // Hysteresis prevents header glass/font flicker when hovering near the top edge.
        var scrolled = headerScrolled ? offsetY > 6 : offsetY > 18;
        if (headerScrolled == scrolled) return;
        headerScrolled = scrolled;
        ApplyScrollGlassBar(top, scrolled);
        if (backCircle is not null) StyleTitlebarIconCircle(backCircle, scrolled);
        foreach (var (circle, isActive) in toolIcons)
            StyleTitlebarIconCircle(circle, scrolled, isActive);
        if (GetFrostedBackdrop(titlePill) is { } pillGlass)
        {
            pillGlass.Active = scrolled;
            pillGlass.LiveBlur = scrolled;
        }
        if (GetFrostedContentHost(titlePill) is { } pillHost)
            pillHost.Padding = scrolled ? new Thickness(12, 0) : new Thickness(2, 0);
        titleText.FontSize = scrolled ? 15 : 18;
        count.FontSize = scrolled ? 11.5 : 12;
    }

    private void UpdateScrollTopPadding()
    {
        var height = top.Bounds.Height > 1 ? top.Bounds.Height : safe.Top + 54;
        photos.TopPadding = height + 8;
    }

    private void StartLoad()
    {
        if (disposed || loadStarted) return;
        loadStarted = true;
        loadingRevealTimer.Start();
        PendingLoad = work.Run(LoadAsync);
    }

    public void OnPageTransitionSettled()
    {
        transitionFallbackTimer.Stop();
        if (disposed) return;
        photos.SetDeferColdThumbnails(false);
        StartLoad();
    }

    private void OnProgress(MobilePhotoLibraryProgress value)
    {
        if (disposed || !loadingVisible) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnProgress(value));
            return;
        }
        if (!loading.IsVisible) return;
        var determinate = value.Total > 0;
        progressBar.IsIndeterminate = !determinate;
        if (determinate) progressBar.Value = value.Fraction;
        status.Text = determinate ? $"正在读取 {value.Completed:N0} / {value.Total:N0} 张照片…" : $"正在读取照片… 已扫描 {value.Completed:N0} 张";
    }

    private async Task LoadAsync()
    {
        try
        {
            var stateSnapshot = shell.CurrentState;
            var orderingSnapshot = ordering;
            var (loaded, built) = await Task.Run(async () =>
            {
                var list = (await library.GetPhotosAsync(albumId, progress, lifetime.Token).ConfigureAwait(false)).ToArray();
                lifetime.Token.ThrowIfCancellationRequested();
                var result = MobileGalleryOrdering.BuildAlbumSnapshot(list, albumName, stateSnapshot, null, orderingSnapshot);
                return (list, result);
            }, lifetime.Token).ConfigureAwait(true);
            if (disposed) return;
            entries = loaded;
            metadata.Clear();
            metadataRead.Clear();
            shell.CacheSystemAlbumPhotos(albumId, albumFingerprint, loaded, orderingSnapshot, stateSnapshot, built);
            if (ordering == orderingSnapshot && ReferenceEquals(shell.CurrentState, stateSnapshot))
                ApplyBuiltResult(built);
            else
                ApplyVisibleEntries();
            count.Text = $"{entries.Length} 张照片";
            loadCompleted = true;
            loadingVisible = false;
            loadingRevealTimer.Stop();
            loading.IsVisible = false;
            QueueIndexIfNeeded();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (disposed) return;
            Console.Error.WriteLine("读取系统相册照片失败 " + ex.GetType().Name);
            loadCompleted = true;
            loadingRevealTimer.Stop();
            loadError = "无法读取相册照片。请检查相册访问权限。";
            progressBar.IsVisible = false;
            status.Text = loadError;
            loading.IsVisible = true;
            count.Text = "读取失败";
        }
    }

    private void ApplyVisibleEntries()
    {
        var stateSnapshot = shell.CurrentState;
        var built = MobileGalleryOrdering.BuildAlbumSnapshot(entries, albumName, stateSnapshot, metadata, ordering);
        if (entries.Length > 0 && metadata.Count == 0)
            shell.CacheSystemAlbumPhotos(albumId, albumFingerprint, entries, ordering, stateSnapshot, built);
        ApplyBuiltResult(built);
    }

    private void ApplyBuiltResult(MobilePhotoListResult built)
    {
        byId = built.ById;
        visibleEntries = built.VisibleEntries;
        photos.IsMobileSelectionMode = false;
        photos.Present(built.Rows, null, _ => null, null,
            row => byId.TryGetValue(row.Id, out var entry) ? imaging.TryAcquireCachedThumbnail(entry, photos.ThumbnailPixels) : null,
            (row, ct) => byId.TryGetValue(row.Id, out var entry)
                ? imaging.GetThumbnailAsync(entry, photos.ThumbnailPixels, ct) : Task.FromResult<NativePreviewBitmapCache.Lease?>(null),
            null,
            (row, pixels, ct) => byId.TryGetValue(row.Id, out var entry)
                ? imaging.GetDiskCachedThumbnailAsync(entry, pixels, ct) : Task.FromResult<NativePreviewBitmapCache.Lease?>(null),
            built.Snapshot);
    }

    private void QueueIndexIfNeeded()
    {
        if (disposed || entries.Length == 0 || !MobileGalleryOrdering.NeedsMetadata(ordering)) return;
        _ = work.Run(IndexMetadataAsync);
    }

    private void FlushPendingMetadataRefresh()
    {
        if (disposed || !pendingMetadataRefresh || photos.IsViewportMoving || FrostedGlassBackdrop.IsScrolling) return;
        pendingMetadataRefresh = false;
        if (MobileGalleryOrdering.NeedsMetadata(ordering))
            ApplyVisibleEntries();
    }

    private async Task IndexMetadataAsync()
    {
        if (indexing is not null || entries.Length == 0) return;
        var requested = entries;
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
                    nextUpdate = Environment.TickCount64 + 350;
                    Notify();
                }
            }
            Notify();

            void Notify()
            {
                if (disposed || !MobileGalleryOrdering.NeedsMetadata(ordering)) return;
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
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(indexing, current)) indexing = null;
            current.Dispose();
        }
    }

    private void OpenPhoto(string id)
    {
        if (!byId.TryGetValue(id, out var entry)) return;
        var activeList = visibleEntries.Length > 0 ? visibleEntries : entries;
        var index = Array.FindIndex(activeList, item => item.EntryId == entry.EntryId);
        if (index >= 0)
        {
            var viewer = new MobilePhotoViewerPage(shell, imaging, activeList, index);
            Rect? TileRect(string entryId) =>
                photos.TryGetTileViewportRect(entryId, out var r) && photos.TranslatePoint(r.TopLeft, shell.PageHost) is { } tl
                    ? new Rect(tl, r.Size)
                    : null;
            var origin = TileRect(entry.EntryId);
            shell.PushPage(viewer, origin, () => TileRect(viewer.CurrentEntry.EntryId) ?? origin);
        }
    }

    private void UpdateThumbnailPixels()
    {
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var edgePx = photos.MobileCellEdge * scale;
        photos.SetThumbnailPixels(isListView || edgePx <= 170 ? 160 : edgePx <= 340 ? 320 : 480);
    }

    public void ApplySafeArea(Thickness padding)
    {
        safe = MobileSafeArea.Normalize(padding);
        top.Padding = new Thickness(safe.Left, safe.Top, safe.Right, 0);
        scroll.Padding = new Thickness(0, 0, 0, Math.Max(safe.Bottom, 12));
        UpdateScrollTopPadding();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        loadingVisible = false;
        loadingRevealTimer.Stop();
        transitionFallbackTimer.Stop();
        indexing?.Cancel();
        lifetime.Cancel();
        photos.ClearThumbnails();
        photos.Present([], null, _ => null, null);
        PendingDisposal = DrainAsync();
    }

    private async Task DrainAsync()
    {
        try { await work.DrainAsync(); }
        finally { lifetime.Dispose(); }
    }
}
