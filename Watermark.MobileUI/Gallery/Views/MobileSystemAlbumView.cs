using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using Watermark.Razor.Components.Compatibility;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

/// <summary>Album tab content rendered on a single virtualized canvas to avoid per-card visual tree overhead.</summary>
public sealed class MobileSystemAlbumView : UserControl
{
    private readonly MobileGalleryShell shell;
    private readonly IMobileSystemPhotoLibrary library;
    private readonly MobileSystemAlbumStore store;
    private readonly MobileSystemAlbumCache cache;
    private readonly MobileThumbnailAndMetadataService imaging;
    private readonly MobileTaskGroup work = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly AlbumGridCanvas canvas;
    private readonly ScrollViewer scroll;
    private readonly Border stateHost = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Border loadingHost = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ProgressBar loadingBar = new() { Height = 4, Minimum = 0, Maximum = 1, IsIndeterminate = true, Width = 208 };
    private readonly ProgressBar refreshBar = new()
    {
        Height = 3, Minimum = 0, Maximum = 1, IsIndeterminate = true, IsVisible = false,
        VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 2, 12, 0), ZIndex = 10
    };
    private readonly TextBlock loadingDetail = MutedText("正在扫描本机照片…", 12);
    private readonly DispatcherTimer loadingRevealTimer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly DispatcherTimer prewarmTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly Progress<MobilePhotoLibraryProgress> progress;
    private IReadOnlyList<MobileSystemAlbum> albums = [];
    private string[] hidden = [];
    private long cachedScannedAtUnixMs;
    private bool loading, loadingPendingShow, prewarming, disposed, hydrated;

    private const long FreshWindowMs = 60_000;
    private const long DeltaWindowMs = 12 * 60 * 60 * 1000L;

    public event Action? Changed;
    public event Action<double>? ScrollOffsetChanged;
    public double CurrentScrollOffset => canvas.Offset.Y;
    public double TopPadding
    {
        get => canvas.TopPadding;
        set => canvas.TopPadding = value;
    }
    internal bool TryGetAlbumRect(string albumId, Control relativeTo, out Rect rect) =>
        canvas.TryGetAlbumRect(albumId, relativeTo, out rect);

    public int AlbumCount => albums.Count;
    public int VisibleCount => albums.Count(album => !hidden.Contains(album.Id, StringComparer.Ordinal));
    public int HiddenCount => hidden.Length;
    public bool IsLoading => loading;

    public MobileSystemAlbumView(MobileGalleryShell shell, IMobileSystemPhotoLibrary library,
        MobileSystemAlbumStore store, MobileSystemAlbumCache cache, MobileThumbnailAndMetadataService imaging)
    {
        this.shell = shell; this.library = library; this.store = store; this.cache = cache; this.imaging = imaging;
        canvas = new AlbumGridCanvas(imaging, work, lifetime.Token);
        canvas.AlbumOpened += album =>
        {
            var origin = TryGetAlbumRect(album.Id, shell.PageHost, out var rect) ? rect : (Rect?)null;
            shell.PushPage(new MobileSystemAlbumPhotosPage(
                shell, imaging, library, album.Id, album.Name, AlbumFingerprint(album)),
                origin,
                () => TryGetAlbumRect(album.Id, shell.PageHost, out var latest) ? latest : origin);
        };
        canvas.AlbumActionsRequested += album => _ = shell.RunAsync(() => ShowAlbumActionsAsync(album));
        canvas.HiddenSettingsRequested += () => _ = shell.RunAsync(ShowSettingsAsync);
        canvas.ScrollOffsetChanged += y => ScrollOffsetChanged?.Invoke(y);

        scroll = Scroll(canvas);
        scroll.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        progress = new(OnProgress);

        var loadingTitle = Text("正在读取系统相册…", 16, true);
        loadingTitle.HorizontalAlignment = HorizontalAlignment.Center;
        loadingDetail.HorizontalAlignment = HorizontalAlignment.Center;
        loadingDetail.TextAlignment = TextAlignment.Center;
        var loadingBody = Column(10,
            IconBadge("images", AmberSoft, AmberText, size: 54, iconSize: 26, radius: 17),
            loadingTitle, loadingBar, loadingDetail);
        loadingBody.HorizontalAlignment = HorizontalAlignment.Center;
        loadingHost.Child = Card(loadingBody, radius: 20, padding: new Thickness(22, 24), hairline: false);
        loadingHost.Margin = new(24);
        loadingHost.IsVisible = false;
        loadingRevealTimer.Tick += (_, _) =>
        {
            loadingRevealTimer.Stop();
            if (!disposed && loading && loadingPendingShow) RevealLoadingVisuals();
        };
        prewarmTimer.Tick += (_, _) =>
        {
            prewarmTimer.Stop();
            if (!disposed && !loading && !prewarming) _ = work.Run(PrewarmTopAlbumsAsync);
        };
        Content = new Grid { Children = { scroll, stateHost, refreshBar, loadingHost } };
    }

    public Task RefreshAsync(bool force = false) => work.Run(() => LoadAsync(force));

    internal void ApplyRemovedEntriesInPlace(IReadOnlySet<string> removedIds, string? albumId = null, MobilePhotoEntry[]? remainingEntries = null)
    {
        if (disposed || removedIds.Count == 0 || albums.Count == 0) return;
        var changed = false;
        var next = new List<MobileSystemAlbum>(albums.Count);
        foreach (var album in albums)
        {
            if (albumId is not null && album.Id == albumId && remainingEntries is not null)
            {
                changed = true;
                if (remainingEntries.Length > 0)
                    next.Add(album with { PhotoCount = remainingEntries.Length, PreviewEntries = remainingEntries.Take(3).ToArray() });
                continue;
            }
            var removedPreviewCount = album.PreviewEntries.Count(entry => removedIds.Contains(entry.EntryId));
            if (removedPreviewCount > 0)
            {
                changed = true;
                var nextCount = Math.Max(0, album.PhotoCount - removedPreviewCount);
                var nextPreviews = album.PreviewEntries.Where(entry => !removedIds.Contains(entry.EntryId)).ToArray();
                if (nextCount > 0)
                    next.Add(album with { PhotoCount = nextCount, PreviewEntries = nextPreviews });
                continue;
            }
            next.Add(album);
        }
        if (!changed) return;
        albums = next.ToArray();
        RenderAlbums();
        var stamp = cachedScannedAtUnixMs > 0 ? cachedScannedAtUnixMs : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _ = work.Run(() => SaveAsync(stamp, lifetime.Token));
    }

    private void OnProgress(MobilePhotoLibraryProgress value)
    {
        if (disposed) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnProgress(value));
            return;
        }
        if (!loading) return;
        var determinate = value.Total > 0;
        foreach (var bar in new[] { loadingBar, refreshBar })
        {
            bar.IsIndeterminate = !determinate;
            if (determinate) bar.Value = value.Fraction;
        }
        loadingDetail.Text = determinate
            ? $"已扫描 {value.Completed:N0} / {value.Total:N0} 张"
            : $"已扫描 {value.Completed:N0} 张照片";
    }

    private void BeginLoading()
    {
        loadingBar.IsIndeterminate = true;
        loadingBar.Value = 0;
        refreshBar.IsIndeterminate = true;
        refreshBar.Value = 0;
        loadingDetail.Text = "正在扫描本机照片…";
        loadingPendingShow = true;
        loadingRevealTimer.Stop();
        loadingRevealTimer.Start();
    }

    private void RevealLoadingVisuals()
    {
        loadingPendingShow = false;
        var hasContent = albums.Count > 0 || cachedScannedAtUnixMs > 0;
        loadingHost.IsVisible = !hasContent;
        refreshBar.IsVisible = hasContent;
        if (hasContent) return;
        scroll.IsVisible = false;
        stateHost.Child = null;
        stateHost.IsVisible = false;
    }

    private void EndLoading()
    {
        loadingPendingShow = false;
        loadingRevealTimer.Stop();
        loadingHost.IsVisible = false;
        refreshBar.IsVisible = false;
    }

    private async Task LoadAsync(bool force)
    {
        if (disposed || loading) return;
        loading = true;
        try
        {
            var ct = lifetime.Token;
            var access = await library.GetAccessAsync(ct).ConfigureAwait(true);
            if (access == MobilePhotoLibraryAccess.Denied) { ShowPermission(); return; }

            if (!hydrated)
            {
                hydrated = true;
                await HydrateAsync(ct).ConfigureAwait(true);
                if (disposed) return;
            }

            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (!force && cachedScannedAtUnixMs > 0 && nowMs - cachedScannedAtUnixMs < FreshWindowMs) return;

            BeginLoading();
            if (!force && cachedScannedAtUnixMs > 0 && nowMs - cachedScannedAtUnixMs < DeltaWindowMs &&
                await TryApplyDeltaAsync(cachedScannedAtUnixMs, ct).ConfigureAwait(true))
            {
                if (disposed) return;
                await SaveAsync(nowMs, ct).ConfigureAwait(true);
                return;
            }

            await FullScanAsync(ct).ConfigureAwait(true);
            if (disposed) return;
            RenderAlbums();
            EndLoading();
            await SaveAsync(nowMs, ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (UnauthorizedAccessException) { if (!disposed) ShowPermission(); }
        catch (Exception ex)
        {
            if (disposed) return;
            Console.Error.WriteLine("读取系统相册失败 " + ex.GetType().Name);
            ShowState("无法读取系统相册", "请检查相册访问权限后重试。", "重新读取",
                () => _ = shell.RunAsync(() => LoadAsync(force: true)));
        }
        finally { loading = false; EndLoading(); }
    }

    /// <summary>Shows the persisted snapshot immediately so entering the tab never waits on MediaStore.</summary>
    private async Task HydrateAsync(CancellationToken ct)
    {
        var cacheTask = ReadCacheSafeAsync(ct);
        var hiddenTask = store.ReadHiddenAsync(ct);
        await Task.WhenAll(cacheTask, hiddenTask).ConfigureAwait(true);
        if (disposed) return;
        var record = cacheTask.Result;
        hidden = hiddenTask.Result;
        cachedScannedAtUnixMs = record.ScannedAtUnixMs;
        if (record.ScannedAtUnixMs <= 0) return;
        albums = MobileSystemAlbumCache.ToAlbums(record);
        RenderAlbums();

        async Task<MobileSystemAlbumCacheRecord> ReadCacheSafeAsync(CancellationToken token)
        {
            try { return await cache.ReadAsync(token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            { return new(0, []); }
        }
    }

    private async Task<bool> TryApplyDeltaAsync(long sinceUnixMs, CancellationToken ct)
    {
        var changes = await library.GetAlbumChangesAsync(sinceUnixMs, ct).ConfigureAwait(true);
        if (disposed || changes is null) return false;
        var merged = MobileSystemAlbumCache.Apply(albums, changes);
        if (merged is null) return false;
        if (changes.Count > 0)
        {
            albums = merged;
            foreach (var albumId in changes.Select(change => change.AlbumId).Distinct(StringComparer.Ordinal))
                shell.InvalidateSystemAlbumPhotosCache(albumId);
            RenderAlbums();
        }
        return true;
    }

    private async Task FullScanAsync(CancellationToken ct)
    {
        if (!hydrated) hidden = await store.ReadHiddenAsync(ct).ConfigureAwait(true);
        albums = await library.GetAlbumsAsync(progress, ct).ConfigureAwait(true);
        shell.InvalidateSystemAlbumPhotosCache();
    }

    private static string AlbumFingerprint(MobileSystemAlbum album)
    {
        var cover = album.PreviewEntries.Count > 0 ? album.PreviewEntries[0] : null;
        return cover is null
            ? FormattableString.Invariant($"{album.PhotoCount}|")
            : FormattableString.Invariant($"{album.PhotoCount}|{cover.EntryId}|{cover.ModifiedUnixMs}|{cover.FileSize}");
    }

    private async Task SaveAsync(long scannedAtUnixMs, CancellationToken ct)
    {
        cachedScannedAtUnixMs = scannedAtUnixMs;
        try { await cache.WriteAsync(albums, scannedAtUnixMs, ct).ConfigureAwait(true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public Task GrantAccessAsync() => work.Run(async () =>
    {
        var access = await library.RequestAccessAsync(lifetime.Token).ConfigureAwait(true);
        if (disposed) return;
        if (access == MobilePhotoLibraryAccess.Denied)
        {
            ShowState("未获得相册权限", "可前往系统设置允许读取照片，然后返回此页重试。", "重新申请", () => _ = shell.RunAsync(GrantAccessAsync));
            return;
        }
        await LoadAsync(force: true);
    });

    private void RenderAlbums()
    {
        var visible = albums.Where(album => !hidden.Contains(album.Id, StringComparer.Ordinal)).ToArray();
        if (visible.Length == 0)
        {
            canvas.Present([], 0);
            Action run = hidden.Length > 0
                ? () => _ = shell.RunAsync(() => ShowSettingsAsync())
                : () => _ = shell.RunAsync(() => LoadAsync(force: true));
            ShowState(hidden.Length > 0 ? "所有相册都已隐藏" : "相册里还没有照片",
                hidden.Length > 0 ? "可在相册显示设置中恢复已隐藏的相册。" : "用手机相机拍摄照片后，会自动出现在这里。",
                hidden.Length > 0 ? "管理隐藏相册" : "刷新", run);
            return;
        }

        stateHost.Child = null;
        stateHost.IsVisible = false;
        scroll.IsVisible = true;
        canvas.Present(visible, hidden.Length);
        Changed?.Invoke();
        prewarmTimer.Stop();
        prewarmTimer.Start();
    }

    private async Task PrewarmTopAlbumsAsync()
    {
        if (disposed || prewarming || loading || albums.Count == 0) return;
        prewarming = true;
        try
        {
            var ct = lifetime.Token;
            var candidates = albums
                .Where(album => !hidden.Contains(album.Id, StringComparer.Ordinal) && album.PhotoCount > 0)
                .Take(2)
                .ToArray();
            foreach (var album in candidates)
            {
                if (disposed || ct.IsCancellationRequested) return;
                var fp = AlbumFingerprint(album);
                var stateSnapshot = shell.CurrentState;
                var orderingSnapshot = shell.CurrentAlbumOrdering;
                if (shell.TryGetCachedSystemAlbumPhotos(album.Id, fp, orderingSnapshot, stateSnapshot, out _, out var existingBuilt) &&
                    existingBuilt is not null)
                    continue;
                try
                {
                    var (loaded, built) = await Task.Run(async () =>
                    {
                        var list = (await library.GetPhotosAsync(album.Id, null, ct).ConfigureAwait(false)).ToArray();
                        ct.ThrowIfCancellationRequested();
                        var snapshot = MobileGalleryOrdering.BuildAlbumSnapshot(list, album.Name, stateSnapshot, null, orderingSnapshot);
                        return (list, snapshot);
                    }, ct).ConfigureAwait(false);
                    if (disposed || ct.IsCancellationRequested) return;
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (!disposed) shell.CacheSystemAlbumPhotos(album.Id, fp, loaded, orderingSnapshot, stateSnapshot, built);
                    });
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        finally { prewarming = false; }
    }

    private async Task ShowAlbumActionsAsync(MobileSystemAlbum album)
    {
        var title = Text(album.Name, 16.5, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        MobileDialog<bool>? sheet = null;
        var hide = MobileMotion.RowButton(Button("隐藏此相册", () =>
        {
            sheet?.Close();
            _ = shell.RunAsync(async () =>
            {
                hidden = await store.SetHiddenAsync(album.Id, true, lifetime.Token);
                if (disposed) return;
                RenderAlbums();
                shell.ShowToast($"已隐藏“{album.Name}”");
            });
        }, "eye-slash"));
        hide.MinHeight = 52;
        hide.Width = hide.Height = double.NaN;
        hide.Padding = new Thickness(16, 0);
        hide.CornerRadius = new(0);
        hide.HorizontalAlignment = HorizontalAlignment.Stretch;
        hide.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var labels = Column(1, Text("隐藏此相册", 15, true), MutedText("不再显示在相册页签中，可随时恢复", 12));
        labels.VerticalAlignment = VerticalAlignment.Center;
        var row = new Grid { ColumnDefinitions = new("30,*"), ColumnSpacing = 12, Children = { Icon("eye-slash", 20) } };
        Grid.SetColumn(labels, 1); row.Children.Add(labels);
        hide.Content = row;
        var body = Column(10, title, InsetGroup(0, "SurfaceBrush", hide));
        body.Margin = new Thickness(16, 0, 16, 16);
        sheet = shell.ShowSheet<bool>(body);
    }

    public async Task ShowSettingsAsync()
    {
        if (albums.Count == 0) await LoadAsync(force: true);
        if (disposed) return;
        var title = Text("相册显示设置", 16.5, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var rows = new StackPanel { Spacing = 6 };
        MobileDialog<bool>? sheet = null;
        foreach (var album in albums.OrderBy(album => album.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var isHidden = hidden.Contains(album.Id, StringComparer.Ordinal);
            var switchLabel = isHidden ? "显示" : "隐藏";
            var action = isHidden ? "eye" : "eye-slash";
            var toggle = MobileMotion.ChromeButton(Button(switchLabel + album.Name, () => _ = shell.RunAsync(async () =>
            {
                sheet?.Close();
                hidden = await store.SetHiddenAsync(album.Id, !isHidden, lifetime.Token);
                if (disposed) return;
                RenderAlbums();
                await ShowSettingsAsync();
            }), action));
            toggle.Width = toggle.Height = 44;
            toggle.CornerRadius = new(22);
            var copy = Column(2, Text(album.Name, 14.5, true), MutedText($"{album.PhotoCount} 张 · {(isHidden ? "已隐藏" : "显示中")}", 12));
            copy.VerticalAlignment = VerticalAlignment.Center;
            var row = new Grid { ColumnDefinitions = new("*,44"), ColumnSpacing = 8 };
            row.Children.Add(copy);
            Grid.SetColumn(toggle, 1);
            row.Children.Add(toggle);
            rows.Children.Add(Card(row, radius: 13, padding: new Thickness(14, 8)));
        }
        if (albums.Count == 0) rows.Children.Add(MutedText("尚未读取到系统相册。"));
        var body = Column(10, title, Scroll(rows));
        body.Margin = new Thickness(16, 0, 16, 16);
        sheet = shell.ShowSheet<bool>(body);
        await sheet.Result;
    }

    private void ShowPermission() => ShowState("需要相册访问权限",
        "允许读取手机相册后，即可在这里按相册浏览照片。", "授权访问", () => _ = shell.RunAsync(GrantAccessAsync));

    private void ShowState(string title, string detail, string action, Action run)
    {
        EndLoading();
        scroll.IsVisible = false;
        var heading = Text(title, 18, true);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        var explanation = MutedText(detail, 13);
        explanation.TextWrapping = TextWrapping.Wrap;
        explanation.TextAlignment = TextAlignment.Center;
        explanation.MaxWidth = 300;
        var button = Button(action, run, text: action, primary: true);
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.MinWidth = 132;
        button.MinHeight = 44;
        button.CornerRadius = new(12);
        var body = Column(12, IconBadge("images", AmberSoft, AmberText, size: 62, iconSize: 29, radius: 19), heading, explanation, button);
        body.HorizontalAlignment = HorizontalAlignment.Center;
        body.Margin = new Thickness(24);
        var card = Card(body, radius: 22, padding: new Thickness(24, 26), hairline: false);
        card.BoxShadow = AppleCardShadow;
        card.MaxWidth = 340;
        card.MinWidth = 280;
        stateHost.Child = card;
        stateHost.IsVisible = true;
        Changed?.Invoke();
    }

    public void ApplySafeArea(Thickness padding)
    {
        canvas.BottomPadding = 110 + Math.Max(0, padding.Bottom - 18);
        stateHost.Margin = new Thickness(padding.Left + 16, padding.Top, padding.Right + 16, 84 + padding.Bottom);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        loadingRevealTimer.Stop();
        prewarmTimer.Stop();
        lifetime.Cancel();
        canvas.Dispose();
        _ = work.DrainAsync().ContinueWith(task => lifetime.Dispose(), TaskScheduler.Default);
    }

    /// <summary>Single-surface virtualized canvas using a retained drawing layer + compositor translation for 120Hz scrolling.</summary>
    private sealed class AlbumGridCanvas : Panel, ILogicalScrollable, IDisposable
    {
        private const double SideMargin = 14;
        private const double Gap = 14;
        private const double HeaderHeight = 27;
        private const double FooterHeight = 58;
        private const double LabelAreaHeight = 46;
        private const int BufferOverscanRows = 2;
        private const float CardBleedDp = 16f;
        private const int MaxBakedCards = 48;

        private static readonly Geometry EyeSlashIcon = Geometry.Parse(WmPhosphorIconPaths.Get("eye-slash", "regular"));
        private static readonly SKPath DotsSkPath = SKPath.ParseSvgPathData(WmPhosphorIconPaths.Get("dots-three", "regular"));
        private static readonly SKColor LightInkSk = SKColor.Parse("#14161A");
        private static readonly SKColor DarkInkSk = SKColor.Parse("#F3F4F6");
        private static readonly IBrush LightInk = new SolidColorBrush(Color.Parse("#14161A"));
        private static readonly IBrush DarkInk = new SolidColorBrush(Color.Parse("#F3F4F6"));
        private static readonly IBrush LightMuted = new SolidColorBrush(Color.Parse("#6E7582"));
        private static readonly IBrush DarkMuted = new SolidColorBrush(Color.Parse("#9CA3AF"));

        private readonly MobileThumbnailAndMetadataService imaging;
        private readonly MobileTaskGroup work;
        private readonly CancellationToken lifetime;
        private readonly AlbumDrawingLayer drawing;
        private readonly DispatcherTimer idleTimer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(90) };
        private readonly Dictionary<string, NativePreviewBitmapCache.Lease> loaded = new(StringComparer.Ordinal);
        private readonly HashSet<string> inFlight = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Text, int Width, double Size, bool Bold, bool Dark, bool Muted), TextLayout> texts = [];
        private readonly object bakedLock = new();
        private readonly Dictionary<string, BakedCardEntry> bakedCards = new(StringComparer.Ordinal);
        private readonly LinkedList<string> bakedLru = new();
        private IntPtr bakedGrContextHandle;
        private SKImage? bakedHiddenPill;
        private (int WidthPx, int HeightPx, int ScaleMilli, bool Dark) bakedHiddenPillKey;

        private MobileSystemAlbum[] items = [];
        private int hiddenCount;
        private Size viewport;
        private double offset, bottomPadding = 110, topPadding;
        private (int First, int End) renderedRange;
        private (int First, int End) lastWarmRange;
        private long lastScrollTick;
        private bool warmQueuePending;
        private int columns = 2;
        private double cardWidth = 160, cardHeight = 196;
        private IPointer? pressedPointer;
        private Point pressOrigin;
        private bool moved, repaintQueued, disposed;

        public event Action<MobileSystemAlbum>? AlbumOpened;
        public event Action<MobileSystemAlbum>? AlbumActionsRequested;
        public event Action? HiddenSettingsRequested;
        public event Action<double>? ScrollOffsetChanged;
        public event EventHandler? ScrollInvalidated;

        public double BottomPadding
        {
            get => bottomPadding;
            set
            {
                var next = Math.Max(0, value);
                if (Math.Abs(bottomPadding - next) < 0.5) return;
                bottomPadding = next;
                RaiseScrollInvalidated(EventArgs.Empty);
            }
        }

        public double TopPadding
        {
            get => topPadding;
            set
            {
                var next = Math.Max(0, value);
                if (Math.Abs(topPadding - next) < 0.5) return;
                topPadding = next;
                InvalidateCanvas();
                RaiseScrollInvalidated(EventArgs.Empty);
            }
        }

        public bool CanHorizontallyScroll { get; set; }
        public bool CanVerticallyScroll { get; set; }
        public bool IsLogicalScrollEnabled => true;
        public Size Viewport => viewport;
        public Size Extent => new(viewport.Width, TotalContentHeight());
        public Size ScrollSize => new(0, Math.Max(40, cardHeight + Gap));
        public Size PageScrollSize => new(0, Math.Max(cardHeight, viewport.Height - 40));

        public Vector Offset
        {
            get => new(0, offset);
            set
            {
                var max = Math.Max(0, TotalContentHeight() - viewport.Height);
                var next = double.IsFinite(value.Y) ? Math.Clamp(value.Y, 0, max) : 0;
                if (Math.Abs(offset - next) < 0.0001) return;
                offset = next;
                lastScrollTick = Stopwatch.GetTimestamp();
                if (!idleTimer.IsEnabled) idleTimer.Start();
                var visible = VisibleCardRange(overscanRows: 0);
                if (visible.First < renderedRange.First || visible.End > renderedRange.End)
                    renderedRange = VisibleCardRange(BufferOverscanRows);
                drawing.InvalidateVisual();
                if (visible != lastWarmRange)
                {
                    lastWarmRange = visible;
                    QueueWarmCollagesDeferred();
                }
                // Avoid re-entering ScrollViewer property updates on every 60-120Hz frame when unclamped.
                if (Math.Abs(offset - value.Y) > 0.001)
                    RaiseScrollInvalidated(EventArgs.Empty);
                ScrollOffsetChanged?.Invoke(offset);
            }
        }

        public AlbumGridCanvas(MobileThumbnailAndMetadataService imaging, MobileTaskGroup work, CancellationToken lifetime)
        {
            this.imaging = imaging;
            this.work = work;
            this.lifetime = lifetime;
            Background = Brushes.Transparent;
            ClipToBounds = true;
            drawing = new AlbumDrawingLayer(this)
            {
                IsHitTestVisible = false
            };
            Children.Add(drawing);
            idleTimer.Tick += (_, _) =>
            {
                if (Stopwatch.GetElapsedTime(lastScrollTick) < idleTimer.Interval) return;
                idleTimer.Stop();
                if (!disposed) QueueVisibleCollages(warmOnly: false);
            };
            ActualThemeVariantChanged += (_, _) => { ClearTexts(); ClearBakedCards(); InvalidateCanvas(); };
        }

        private void QueueWarmCollagesDeferred()
        {
            if (warmQueuePending || disposed) return;
            warmQueuePending = true;
            if (TopLevel.GetTopLevel(this) is { } top)
            {
                top.RequestAnimationFrame(_ =>
                {
                    warmQueuePending = false;
                    if (!disposed && this.IsAttachedToVisualTree())
                        QueueVisibleCollages(warmOnly: true);
                });
            }
            else
            {
                warmQueuePending = false;
                QueueVisibleCollages(warmOnly: true);
            }
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            idleTimer.Stop();
            ClearBakedCards();
            base.OnDetachedFromVisualTree(e);
        }

        private void InvalidateCanvas()
        {
            renderedRange = VisibleCardRange(BufferOverscanRows);
            drawing.InvalidateVisual();
        }

        public void Present(MobileSystemAlbum[] visible, int hidden)
        {
            items = visible;
            hiddenCount = hidden;
            lastWarmRange = default;
            var keep = new HashSet<string>(StringComparer.Ordinal);
            var keepAlbums = new HashSet<string>(StringComparer.Ordinal);
            foreach (var album in items)
            {
                keepAlbums.Add(album.Id);
                foreach (var entry in album.PreviewEntries.Take(3))
                    keep.Add(entry.EntryId);
            }
            foreach (var key in loaded.Keys.Where(k => !keep.Contains(k)).ToArray())
            {
                loaded[key].Dispose();
                loaded.Remove(key);
            }
            PruneBakedCards(keepAlbums);
            UpdateMetrics(viewport);
            offset = Math.Clamp(offset, 0, Math.Max(0, TotalContentHeight() - viewport.Height));
            QueueVisibleCollages(warmOnly: false);
            InvalidateCanvas();
            RaiseScrollInvalidated(EventArgs.Empty);
        }

        public void RaiseScrollInvalidated(EventArgs e) => ScrollInvalidated?.Invoke(this, e);
        public bool BringIntoView(Control target, Rect targetRect) => true;
        public Control? GetControlInDirection(NavigationDirection direction, Control? from) => null;

        protected override Size MeasureOverride(Size availableSize)
        {
            var w = double.IsFinite(availableSize.Width) ? availableSize.Width : 360;
            var h = double.IsFinite(availableSize.Height) ? availableSize.Height : 600;
            var changed = Math.Abs(viewport.Width - w) > 0.5 || Math.Abs(viewport.Height - h) > 0.5;
            UpdateMetrics(new Size(w, h));
            drawing.Measure(viewport);
            if (changed) InvalidateCanvas();
            QueueVisibleCollages(warmOnly: idleTimer.IsEnabled);
            return viewport;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var changed = Math.Abs(viewport.Width - finalSize.Width) > 0.5 || Math.Abs(viewport.Height - finalSize.Height) > 0.5;
            UpdateMetrics(finalSize);
            drawing.Arrange(new Rect(finalSize));
            if (changed) InvalidateCanvas();
            QueueVisibleCollages(warmOnly: idleTimer.IsEnabled);
            return finalSize;
        }

        private void UpdateMetrics(Size size)
        {
            viewport = size;
            var available = Math.Max(120, size.Width - SideMargin * 2);
            columns = available >= 700 ? 3 : 2;
            cardWidth = Math.Max(120, (available - (columns - 1) * Gap) / columns);
            // Desktop home page folded-thumbnail stage (0.86 aspect) + centered title/count footer.
            cardHeight = Math.Round(cardWidth * 0.86) + LabelAreaHeight;
        }

        private double TotalContentHeight()
        {
            if (items.Length == 0) return 0;
            var rows = (items.Length - 1) / columns + 1;
            var gridHeight = rows * cardHeight + Math.Max(0, rows - 1) * Gap;
            return topPadding + HeaderHeight + gridHeight + (hiddenCount > 0 ? FooterHeight : 0) + bottomPadding;
        }

        private Rect CardRect(int index) => CardRectAt(index, offset);

        private Rect CardRectAt(int index, double scrollY)
        {
            var row = index / columns;
            var col = index % columns;
            var x = SideMargin + col * (cardWidth + Gap);
            var y = topPadding + HeaderHeight + row * (cardHeight + Gap) - scrollY;
            return new Rect(x, y, cardWidth, cardHeight);
        }

        private Rect MoreButtonRect(Rect card) => new(card.Right - 30, card.Y + 4, 26, 26);

        private Rect HiddenPillRect() => HiddenPillRectAt(offset);

        private Rect HiddenPillRectAt(double scrollY)
        {
            var rows = items.Length == 0 ? 0 : (items.Length - 1) / columns + 1;
            var y = topPadding + HeaderHeight + rows * cardHeight + Math.Max(0, rows - 1) * Gap + 10 - scrollY;
            return new Rect(SideMargin, y, Math.Max(0, viewport.Width - SideMargin * 2), 46);
        }

        private (int First, int End) VisibleCardRange(int overscanRows = 1)
        {
            if (items.Length == 0 || viewport.Height <= 0) return (0, 0);
            var stride = cardHeight + Gap;
            var contentStart = topPadding + HeaderHeight;
            var firstRow = Math.Max(0, (int)Math.Floor((offset - contentStart) / stride) - overscanRows);
            var lastRow = (int)Math.Floor((offset + viewport.Height - contentStart) / stride) + overscanRows;
            var first = Math.Clamp(firstRow * columns, 0, items.Length);
            var end = Math.Clamp((lastRow + 1) * columns, first, items.Length);
            return (first, end);
        }

        private void QueueVisibleCollages(bool warmOnly)
        {
            if (disposed || items.Length == 0) return;
            var (first, end) = VisibleCardRange(overscanRows: warmOnly ? 1 : 2);
            for (var i = first; i < end; i++)
            {
                var previews = items[i].PreviewEntries;
                var count = Math.Min(3, previews.Count);
                for (var p = 0; p < count; p++)
                {
                    var entry = previews[p];
                    if (loaded.ContainsKey(entry.EntryId) || inFlight.Contains(entry.EntryId)) continue;
                    var warm = imaging.TryAcquireCachedThumbnail(entry, 320) ?? imaging.TryAcquireAnyCachedThumbnail(entry);
                    if (warm is not null)
                    {
                        loaded[entry.EntryId] = warm;
                        RequestRepaint();
                        continue;
                    }
                    if (warmOnly)
                    {
                        inFlight.Add(entry.EntryId);
                        _ = LoadDiskCachedEntryAsync(entry);
                        continue;
                    }
                    inFlight.Add(entry.EntryId);
                    _ = LoadEntryAsync(entry);
                }
            }
        }

        private async Task LoadDiskCachedEntryAsync(MobilePhotoEntry entry)
        {
            try
            {
                var lease = await imaging.GetDiskCachedThumbnailAsync(entry, 320, lifetime).ConfigureAwait(true);
                if (lease is null || disposed) { lease?.Dispose(); return; }
                if (loaded.TryGetValue(entry.EntryId, out var old)) old.Dispose();
                loaded[entry.EntryId] = lease;
                RequestRepaint();
            }
            catch (OperationCanceledException) { }
            finally { inFlight.Remove(entry.EntryId); }
        }

        private async Task LoadEntryAsync(MobilePhotoEntry entry)
        {
            try
            {
                var lease = await imaging.GetThumbnailAsync(entry, 320, lifetime).ConfigureAwait(true);
                if (lease is null || disposed) { lease?.Dispose(); return; }
                if (loaded.TryGetValue(entry.EntryId, out var old)) old.Dispose();
                loaded[entry.EntryId] = lease;
                RequestRepaint();
            }
            catch (OperationCanceledException) { }
            finally { inFlight.Remove(entry.EntryId); }
        }

        private void RequestRepaint()
        {
            if (repaintQueued || disposed) return;
            repaintQueued = true;
            if (TopLevel.GetTopLevel(this) is { } top)
            {
                top.RequestAnimationFrame(_ =>
                {
                    repaintQueued = false;
                    if (!disposed && this.IsAttachedToVisualTree()) InvalidateCanvas();
                });
            }
            else
            {
                Dispatcher.UIThread.Post(() =>
                {
                    repaintQueued = false;
                    if (!disposed) InvalidateCanvas();
                }, DispatcherPriority.Render);
            }
        }

        private void DrawAlbums(DrawingContext context)
        {
            if (items.Length == 0 || viewport.Width <= 0 || viewport.Height <= 0) return;
            var dark = ActualThemeVariant == global::Avalonia.Styling.ThemeVariant.Dark;
            var ink = dark ? DarkInk : LightInk;
            var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
            var drawOffset = scale > 0 && double.IsFinite(scale)
                ? Math.Round(offset * scale) / scale
                : offset;

            if (topPadding + HeaderHeight - drawOffset >= 0 && topPadding - drawOffset <= viewport.Height)
            {
                var header = FormatText($"共 {items.Length} 个相册", viewport.Width - 32, 12.5, bold: false, dark: dark, muted: true);
                header.Draw(context, new Point(16, topPadding - drawOffset));
            }

            var (first, end) = VisibleCardRange(overscanRows: 0);
            end = Math.Min(items.Length, end);
            var cardCount = Math.Max(0, end - first);
            Rect? visibleHiddenPill = null;
            if (hiddenCount > 0)
            {
                var pill = HiddenPillRectAt(drawOffset);
                if (pill.Bottom >= -12 && pill.Top <= viewport.Height + 12)
                    visibleHiddenPill = pill;
            }

            if (cardCount > 0 || visibleHiddenPill.HasValue)
            {
                var scrolling = idleTimer.IsEnabled;
                var specs = cardCount > 0 ? new BakedCardSpec[cardCount] : Array.Empty<BakedCardSpec>();
                for (var idx = 0; idx < cardCount; idx++)
                {
                    var i = first + idx;
                    var album = items[i];
                    var rect = CardRectAt(i, drawOffset);
                    var stageHeight = Math.Max(64, rect.Height - LabelAreaHeight);
                    var stageRect = new Rect(rect.X, rect.Y, rect.Width, stageHeight);
                    var previews = album.PreviewEntries;
                    var count = Math.Min(3, previews.Count);
                    Bitmap? b0 = count > 0 && loaded.TryGetValue(previews[0].EntryId, out var l0) ? l0.Bitmap : null;
                    Bitmap? b1 = count > 1 && loaded.TryGetValue(previews[1].EntryId, out var l1) ? l1.Bitmap : null;
                    Bitmap? b2 = count > 2 && loaded.TryGetValue(previews[2].EntryId, out var l2) ? l2.Bitmap : null;
                    specs[idx] = new BakedCardSpec(album.Id, stageRect, count, b0, b1, b2);
                }

                // Single Skia lease blits all visible pre-composited album card stacks, '...' buttons, and footer pill.
                context.Custom(new BakedAlbumCardsOperation(this, new Rect(viewport), specs, visibleHiddenPill, dark, scrolling));

                for (var idx = 0; idx < cardCount; idx++)
                {
                    var i = first + idx;
                    var album = items[i];
                    var rect = CardRectAt(i, drawOffset);
                    var stageBottom = rect.Y + Math.Max(64, rect.Height - LabelAreaHeight);
                    var labelMaxW = Math.Max(40, rect.Width - 12);
                    var nameText = FormatText(album.Name, labelMaxW, 14, bold: true, dark: dark, muted: false);
                    var countText = FormatText($"{album.PhotoCount} 张", labelMaxW, 12, bold: false, dark: dark, muted: true);
                    var titleY = stageBottom + 4;
                    nameText.Draw(context, new Point(rect.X + (rect.Width - nameText.Width) * 0.5, titleY));
                    countText.Draw(context, new Point(rect.X + (rect.Width - countText.Width) * 0.5, titleY + nameText.Height + 2));
                }
            }

            if (visibleHiddenPill is { } hiddenPill)
            {
                var label = FormatText($"已隐藏 {hiddenCount} 个相册", hiddenPill.Width - 48, 13.5, bold: true, dark: dark, muted: false);
                var totalW = 18 + 8 + label.Width;
                var startX = hiddenPill.Center.X - totalW / 2;
                DrawGeometry(context, EyeSlashIcon, new Point(startX + 9, hiddenPill.Center.Y), 16, ink);
                label.Draw(context, new Point(startX + 24, hiddenPill.Center.Y - label.Height / 2));
            }
        }

        private readonly record struct BakedCardSpec(string AlbumId, Rect StageRect, int PreviewCount, Bitmap? B0, Bitmap? B1, Bitmap? B2);

        private readonly record struct BakedCardKey(
            int WidthPx,
            int HeightPx,
            int ScaleMilli,
            bool Dark,
            int PreviewCount,
            Bitmap? B0,
            Bitmap? B1,
            Bitmap? B2);

        private sealed class BakedCardEntry(BakedCardKey key, SKImage image, LinkedListNode<string> node) : IDisposable
        {
            public BakedCardKey Key { get; } = key;
            public SKImage Image { get; } = image;
            public LinkedListNode<string> Node { get; } = node;
            public void Dispose() => Image.Dispose();
        }

        private void ClearBakedCards()
        {
            lock (bakedLock)
            {
                foreach (var entry in bakedCards.Values) entry.Dispose();
                bakedCards.Clear();
                bakedLru.Clear();
                bakedHiddenPill?.Dispose();
                bakedHiddenPill = null;
                bakedHiddenPillKey = default;
                bakedGrContextHandle = IntPtr.Zero;
            }
        }

        private void PruneBakedCards(HashSet<string> keepAlbums)
        {
            lock (bakedLock)
            {
                foreach (var id in bakedCards.Keys.Where(k => !keepAlbums.Contains(k)).ToArray())
                {
                    var entry = bakedCards[id];
                    bakedLru.Remove(entry.Node);
                    entry.Dispose();
                    bakedCards.Remove(id);
                }
            }
        }

        private void RenderBakedCards(SKCanvas canvas, GRContext? gr, BakedCardSpec[] specs, Rect? hiddenPillRect, bool dark, bool scrolling)
        {
            var matrix = canvas.TotalMatrix;
            var scaleX = (float)Math.Sqrt(matrix.ScaleX * matrix.ScaleX + matrix.SkewY * matrix.SkewY);
            var scaleY = (float)Math.Sqrt(matrix.ScaleY * matrix.ScaleY + matrix.SkewX * matrix.SkewX);
            var scale = scaleX > 0.05f && scaleY > 0.05f && float.IsFinite(scaleX + scaleY) ? Math.Max(scaleX, scaleY) : 1f;
            var scaleMilli = (int)Math.Round(scale * 1000f);
            var bakedThisFrame = 0;
            var deferredBake = false;
            var maxBakes = scrolling ? 1 : int.MaxValue;

            lock (bakedLock)
            {
                if (disposed) return;
                var grHandle = gr?.Handle ?? IntPtr.Zero;
                if (bakedGrContextHandle != grHandle)
                {
                    foreach (var entry in bakedCards.Values) entry.Dispose();
                    bakedCards.Clear();
                    bakedLru.Clear();
                    bakedHiddenPill?.Dispose();
                    bakedHiddenPill = null;
                    bakedHiddenPillKey = default;
                    bakedGrContextHandle = grHandle;
                }

                for (var i = 0; i < specs.Length; i++)
                {
                    var spec = specs[i];
                    var stage = spec.StageRect;
                    if (stage.Width <= 4 || stage.Height <= 4) continue;

                    var logicalW = (float)stage.Width + CardBleedDp * 2f;
                    var logicalH = (float)stage.Height + CardBleedDp * 2f;
                    var widthPx = Math.Max(8, (int)Math.Ceiling(logicalW * scale));
                    var heightPx = Math.Max(8, (int)Math.Ceiling(logicalH * scale));
                    var key = new BakedCardKey(widthPx, heightPx, scaleMilli, dark, spec.PreviewCount, spec.B0, spec.B1, spec.B2);

                    SKImage? image = null;
                    SKImage? staleFallback = null;
                    if (bakedCards.TryGetValue(spec.AlbumId, out var existing))
                    {
                        if (existing.Key == key)
                        {
                            bakedLru.Remove(existing.Node);
                            bakedLru.AddLast(existing.Node);
                            image = existing.Image;
                        }
                        else if (bakedThisFrame >= maxBakes)
                        {
                            staleFallback = existing.Image;
                            deferredBake = true;
                        }
                        else
                        {
                            bakedLru.Remove(existing.Node);
                            existing.Dispose();
                            bakedCards.Remove(spec.AlbumId);
                        }
                    }

                    if (image is null && staleFallback is null)
                    {
                        if (bakedThisFrame < maxBakes)
                        {
                            bakedThisFrame++;
                            image = BakeAlbumCard(gr, widthPx, heightPx, scale, stage.Width, stage.Height, spec, dark);
                            if (image is not null)
                            {
                                var node = bakedLru.AddLast(spec.AlbumId);
                                bakedCards[spec.AlbumId] = new BakedCardEntry(key, image, node);
                                while (bakedCards.Count > MaxBakedCards && bakedLru.First is { } oldest)
                                {
                                    var evictId = oldest.Value;
                                    bakedLru.RemoveFirst();
                                    if (bakedCards.Remove(evictId, out var evicted))
                                        evicted.Dispose();
                                }
                            }
                        }
                        else
                        {
                            deferredBake = true;
                        }
                    }

                    var drawImage = image ?? staleFallback;
                    if (drawImage is not null)
                    {
                        var destLeft = (float)stage.X - CardBleedDp;
                        var destTop = (float)stage.Y - CardBleedDp;
                        var dest = new SKRect(destLeft, destTop, destLeft + drawImage.Width / scale, destTop + drawImage.Height / scale);
                        canvas.DrawImage(drawImage, new SKRect(0, 0, drawImage.Width, drawImage.Height), dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
                    }
                    else
                    {
                        // Fast zero-blur matte placeholder while deferred bake completes on the very next 8ms frame.
                        var side = Math.Min((float)stage.Width, (float)stage.Height) * 0.86f;
                        var cardRect = new SKRect(
                            (float)stage.Center.X - side * 0.5f,
                            (float)stage.Center.Y - side * 0.5f,
                            (float)stage.Center.X + side * 0.5f,
                            (float)stage.Center.Y + side * 0.5f);
                        using var placeholderPaint = new SKPaint
                        {
                            Color = dark ? SKColor.Parse("#252932") : SKColor.Parse("#E6E8ED"),
                            IsAntialias = true
                        };
                        canvas.DrawRoundRect(cardRect, 14f, 14f, placeholderPaint);
                    }
                }

                if (hiddenPillRect is { Width: > 4, Height: > 4 } pill)
                {
                    const float pillBleed = 10f;
                    var pillW = Math.Max(8, (int)Math.Ceiling(((float)pill.Width + pillBleed * 2f) * scale));
                    var pillH = Math.Max(8, (int)Math.Ceiling(((float)pill.Height + pillBleed * 2f) * scale));
                    var pillKey = (pillW, pillH, scaleMilli, dark);
                    if (bakedHiddenPill is null || bakedHiddenPillKey != pillKey)
                    {
                        bakedHiddenPill?.Dispose();
                        bakedHiddenPill = null;
                        var info = new SKImageInfo(pillW, pillH, SKColorType.Rgba8888, SKAlphaType.Premul);
                        using var surface = gr is not null
                            ? SKSurface.Create(gr, budgeted: true, info) ?? SKSurface.Create(new SKImageInfo(pillW, pillH, SKImageInfo.PlatformColorType, SKAlphaType.Premul))
                            : SKSurface.Create(new SKImageInfo(pillW, pillH, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
                        if (surface is not null)
                        {
                            var bc = surface.Canvas;
                            bc.Clear(SKColors.Transparent);
                            bc.Scale(scale, scale);
                            bc.Translate(pillBleed, pillBleed);
                            FrostedGlassBackdrop.RenderStaticToCanvas(bc, new Rect(0, 0, pill.Width, pill.Height),
                                new CornerRadius(14), FrostedGlassTone.Button, FrostedShadowLevel.Button, dark, opacity: 1f);
                            bakedHiddenPill = surface.Snapshot();
                            bakedHiddenPillKey = pillKey;
                        }
                    }

                    if (bakedHiddenPill is not null)
                    {
                        var destLeft = (float)pill.X - pillBleed;
                        var destTop = (float)pill.Y - pillBleed;
                        var dest = new SKRect(destLeft, destTop, destLeft + bakedHiddenPill.Width / scale, destTop + bakedHiddenPill.Height / scale);
                        canvas.DrawImage(bakedHiddenPill, new SKRect(0, 0, bakedHiddenPill.Width, bakedHiddenPill.Height), dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
                    }
                    else
                    {
                        FrostedGlassBackdrop.RenderStaticToCanvas(canvas, pill, new CornerRadius(14),
                            FrostedGlassTone.Button, FrostedShadowLevel.Button, dark, opacity: 1f);
                    }
                }

                if (deferredBake && !disposed)
                    Dispatcher.UIThread.Post(RequestRepaint, DispatcherPriority.Render);
            }
        }

        private static SKImage? BakeAlbumCard(
            GRContext? gr,
            int widthPx,
            int heightPx,
            float scale,
            double stageW,
            double stageH,
            BakedCardSpec spec,
            bool dark)
        {
            var info = new SKImageInfo(widthPx, heightPx, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var surface = gr is not null
                ? SKSurface.Create(gr, budgeted: true, info) ?? SKSurface.Create(new SKImageInfo(widthPx, heightPx, SKImageInfo.PlatformColorType, SKAlphaType.Premul))
                : SKSurface.Create(new SKImageInfo(widthPx, heightPx, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
            if (surface is null) return null;

            var bc = surface.Canvas;
            bc.Clear(SKColors.Transparent);
            bc.Scale(scale, scale);
            bc.Translate(CardBleedDp, CardBleedDp);
            DrawAlbumCardDirect(bc, new Rect(0, 0, stageW, stageH), spec, dark);
            return surface.Snapshot();
        }

        private static void DrawAlbumCardDirect(SKCanvas canvas, Rect stageRect, BakedCardSpec spec, bool dark)
        {
            var bitmaps = spec.PreviewCount switch
            {
                >= 3 => new[] { spec.B0, spec.B1, spec.B2 },
                2 => new[] { spec.B0, spec.B1 },
                1 => new[] { spec.B0 },
                _ => Array.Empty<Bitmap?>()
            };
            var skStage = new SKRect((float)stageRect.X, (float)stageRect.Y, (float)stageRect.Right, (float)stageRect.Bottom);
            SubAlbumFolderRenderer.RenderStaticAlbumStackToCanvas(canvas, skStage, bitmaps, dark);

            // Top-right frosted more circle button (26x26, borderless frosted satin + convergent shadow)
            var circle = new Rect(stageRect.Right - 30, stageRect.Y + 4, 26, 26);
            FrostedGlassBackdrop.RenderStaticToCanvas(canvas, circle, new CornerRadius(13),
                FrostedGlassTone.Floating, FrostedShadowLevel.Button, dark, opacity: 1f);
            DrawSkDotsIcon(canvas, circle.Center, 14f, dark ? DarkInkSk : LightInkSk);
        }

        private static void DrawSkDotsIcon(SKCanvas canvas, Point center, float size, SKColor color)
        {
            var save = canvas.Save();
            try
            {
                canvas.Translate((float)center.X - size * 0.5f, (float)center.Y - size * 0.5f);
                canvas.Scale(size / 256f, size / 256f);
                using var paint = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Fill };
                canvas.DrawPath(DotsSkPath, paint);
            }
            finally
            {
                canvas.RestoreToCount(save);
            }
        }

        private sealed class BakedAlbumCardsOperation(
            AlbumGridCanvas owner,
            Rect bounds,
            BakedCardSpec[] specs,
            Rect? hiddenPillRect,
            bool dark,
            bool scrolling) : ICustomDrawOperation
        {
            public Rect Bounds => bounds;
            public bool HitTest(Point p) => false;
            public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
            public void Dispose() { }

            public void Render(ImmediateDrawingContext context)
            {
                var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
                if (feature is null) return;
                using var lease = feature.Lease();
                if (lease.CurrentOpacity <= 0) return;
                owner.RenderBakedCards(lease.SkCanvas, lease.GrContext, specs, hiddenPillRect, dark, scrolling);
            }
        }

        private sealed class AlbumDrawingLayer(AlbumGridCanvas owner) : Control
        {
            public override void Render(DrawingContext context) => owner.DrawAlbums(context);
        }

        private static void DrawGeometry(DrawingContext context, Geometry icon, Point center, double size, IBrush brush)
        {
            using var _ = context.PushTransform(Matrix.CreateScale(size / 256, size / 256)
                * Matrix.CreateTranslation(center.X - size / 2, center.Y - size / 2));
            context.DrawGeometry(brush, null, icon);
        }

        private TextLayout FormatText(string text, double width, double size, bool bold, bool dark, bool muted)
        {
            var key = (text, (int)Math.Max(1, Math.Floor(width)), size, bold, dark, muted);
            if (texts.TryGetValue(key, out var cached)) return cached;
            if (texts.Count > 256) ClearTexts();
            var brush = muted ? (dark ? DarkMuted : LightMuted) : (dark ? DarkInk : LightInk);
            var layout = new TextLayout(text, new Typeface(StudioTheme.UiFont, weight: bold ? FontWeight.SemiBold : FontWeight.Normal),
                size, brush, textTrimming: TextTrimming.CharacterEllipsis, maxWidth: key.Item2, maxLines: 1);
            texts[key] = layout;
            return layout;
        }

        private void ClearTexts()
        {
            foreach (var layout in texts.Values) layout.Dispose();
            texts.Clear();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            pressedPointer = e.Pointer;
            pressOrigin = e.GetPosition(this);
            moved = false;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (pressedPointer != e.Pointer) return;
            if (((Vector)(e.GetPosition(this) - pressOrigin)).Length > 10) moved = true;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (pressedPointer != e.Pointer) return;
            pressedPointer = null;
            if (moved) return;
            var pt = e.GetPosition(this);
            if (hiddenCount > 0 && HiddenPillRect().Contains(pt))
            {
                HiddenSettingsRequested?.Invoke();
                e.Handled = true;
                return;
            }
            var (first, end) = VisibleCardRange(overscanRows: 0);
            for (var i = first; i < end; i++)
            {
                var rect = CardRect(i);
                if (!rect.Contains(pt)) continue;
                if (MoreButtonRect(rect).Contains(pt)) AlbumActionsRequested?.Invoke(items[i]);
                else AlbumOpened?.Invoke(items[i]);
                e.Handled = true;
                return;
            }
        }

        public bool TryGetAlbumRect(string albumId, Control relativeTo, out Rect rect)
        {
            for (var i = 0; i < items.Length; i++)
            {
                if (!string.Equals(items[i].Id, albumId, StringComparison.Ordinal)) continue;
                var local = CardRect(i);
                if (this.TranslatePoint(local.TopLeft, relativeTo) is { } topLeft && local.Width > 0 && local.Height > 0)
                {
                    rect = new Rect(topLeft, local.Size);
                    return true;
                }
                break;
            }
            rect = default;
            return false;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            idleTimer.Stop();
            foreach (var lease in loaded.Values) lease.Dispose();
            loaded.Clear();
            inFlight.Clear();
            ClearBakedCards();
            ClearTexts();
        }
    }
}
