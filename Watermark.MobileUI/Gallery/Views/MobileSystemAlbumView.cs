using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
    private readonly Progress<MobilePhotoLibraryProgress> progress;
    private IReadOnlyList<MobileSystemAlbum> albums = [];
    private string[] hidden = [];
    private long cachedScannedAtUnixMs;
    private bool loading, loadingPendingShow, disposed, hydrated;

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
    public int AlbumCount => albums.Count;
    public int VisibleCount => albums.Count(album => !hidden.Contains(album.Id, StringComparer.Ordinal));
    public int HiddenCount => hidden.Length;
    public bool IsLoading => loading;

    public MobileSystemAlbumView(MobileGalleryShell shell, IMobileSystemPhotoLibrary library,
        MobileSystemAlbumStore store, MobileSystemAlbumCache cache, MobileThumbnailAndMetadataService imaging)
    {
        this.shell = shell; this.library = library; this.store = store; this.cache = cache; this.imaging = imaging;
        canvas = new AlbumGridCanvas(imaging, work, lifetime.Token);
        canvas.AlbumOpened += album => shell.PushPage(new MobileSystemAlbumPhotosPage(shell, imaging, library, album.Id, album.Name));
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
        Content = new Grid { Children = { scroll, stateHost, refreshBar, loadingHost } };
    }

    public Task RefreshAsync(bool force = false) => work.Run(() => LoadAsync(force));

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
            RenderAlbums();
        }
        return true;
    }

    private async Task FullScanAsync(CancellationToken ct)
    {
        if (!hydrated) hidden = await store.ReadHiddenAsync(ct).ConfigureAwait(true);
        albums = await library.GetAlbumsAsync(progress, ct).ConfigureAwait(true);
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
    }

    private async Task ShowAlbumActionsAsync(MobileSystemAlbum album)
    {
        var close = CloseCircleButton("关闭相册操作", () => { });
        var title = Text(album.Name, 17, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var header = Bar(new Border { Width = 44 }, title, close, 44);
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
        var body = Column(12, header, InsetGroup(0, "SurfaceBrush", hide));
        body.Margin = new Thickness(16, 2, 16, 18);
        sheet = shell.ShowSheet<bool>(body);
        close.Click += (_, _) => sheet.Close();
    }

    public async Task ShowSettingsAsync()
    {
        if (albums.Count == 0) await LoadAsync(force: true);
        if (disposed) return;
        var close = CloseCircleButton("关闭相册显示设置", () => { });
        var title = Text("相册显示设置", 17, true);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var header = Bar(new Border { Width = 44 }, title, close, 44);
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
        var body = Column(12, header, Scroll(rows));
        body.Margin = new Thickness(16, 2, 16, 18);
        sheet = shell.ShowSheet<bool>(body);
        close.Click += (_, _) => sheet.Close();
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

        private static readonly Geometry DotsIcon = Geometry.Parse(WmPhosphorIconPaths.Get("dots-three", "regular"));
        private static readonly Geometry EyeSlashIcon = Geometry.Parse(WmPhosphorIconPaths.Get("eye-slash", "regular"));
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

        private MobileSystemAlbum[] items = [];
        private int hiddenCount;
        private Size viewport;
        private double offset, bottomPadding = 110, topPadding;
        private (int First, int End) renderedRange;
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
                idleTimer.Stop();
                idleTimer.Start();
                var visible = VisibleCardRange(overscanRows: 0);
                if (visible.First < renderedRange.First || visible.End > renderedRange.End)
                    renderedRange = VisibleCardRange(BufferOverscanRows);
                drawing.InvalidateVisual();
                QueueVisibleCollages(warmOnly: true);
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
                idleTimer.Stop();
                if (!disposed) QueueVisibleCollages(warmOnly: false);
            };
            ActualThemeVariantChanged += (_, _) => { ClearTexts(); InvalidateCanvas(); };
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
            var keep = new HashSet<string>(StringComparer.Ordinal);
            foreach (var album in items)
                foreach (var entry in album.PreviewEntries.Take(3))
                    keep.Add(entry.EntryId);
            foreach (var key in loaded.Keys.Where(k => !keep.Contains(k)).ToArray())
            {
                loaded[key].Dispose();
                loaded.Remove(key);
            }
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

            if (topPadding + HeaderHeight - drawOffset > -viewport.Height)
            {
                var header = FormatText($"共 {items.Length} 个相册", viewport.Width - 32, 12.5, bold: false, dark: dark, muted: true);
                header.Draw(context, new Point(16, topPadding - drawOffset));
            }

            var (first, end) = VisibleCardRange(overscanRows: 0);
            end = Math.Min(items.Length, end);
            for (var i = first; i < end; i++)
            {
                var album = items[i];
                var rect = CardRectAt(i, drawOffset);
                var stageHeight = Math.Max(64, rect.Height - LabelAreaHeight);
                var stageRect = new Rect(rect.X, rect.Y, rect.Width, stageHeight);

                // Desktop home page style: static fanned/folded photographic prints without outer folder or animation.
                var previews = album.PreviewEntries;
                var count = Math.Min(3, previews.Count);
                var bitmaps = new global::Avalonia.Media.Imaging.Bitmap?[count];
                for (var p = 0; p < count; p++)
                {
                    if (loaded.TryGetValue(previews[p].EntryId, out var lease))
                        bitmaps[p] = lease.Bitmap;
                }
                SubAlbumFolderRenderer.DrawStaticAlbumStack(context, stageRect, bitmaps, dark);

                // Top-right frosted more circle button (26x26, borderless frosted satin + convergent shadow)
                var circle = MoreButtonRect(rect);
                FrostedGlassBackdrop.Draw(context, circle, new CornerRadius(13), FrostedGlassTone.Floating, FrostedShadowLevel.Button,
                    liveBlur: false, blurSigma: 0, dark: dark);
                DrawGeometry(context, DotsIcon, circle.Center, 14, ink);

                // Centered album title + muted photo count matching desktop home page gallery labels.
                var labelMaxW = Math.Max(40, rect.Width - 12);
                var nameText = FormatText(album.Name, labelMaxW, 14, bold: true, dark: dark, muted: false);
                var countText = FormatText($"{album.PhotoCount} 张", labelMaxW, 12, bold: false, dark: dark, muted: true);
                var titleY = stageRect.Bottom + 4;
                nameText.Draw(context, new Point(rect.X + (rect.Width - nameText.Width) * 0.5, titleY));
                countText.Draw(context, new Point(rect.X + (rect.Width - countText.Width) * 0.5, titleY + nameText.Height + 2));
            }

            if (hiddenCount > 0)
            {
                var pill = HiddenPillRectAt(drawOffset);
                FrostedGlassBackdrop.Draw(context, pill, new CornerRadius(14), FrostedGlassTone.Button, FrostedShadowLevel.Button,
                    liveBlur: false, blurSigma: 0, dark: dark);
                var label = FormatText($"已隐藏 {hiddenCount} 个相册", pill.Width - 48, 13.5, bold: true, dark: dark, muted: false);
                var totalW = 18 + 8 + label.Width;
                var startX = pill.Center.X - totalW / 2;
                DrawGeometry(context, EyeSlashIcon, new Point(startX + 9, pill.Center.Y), 16, ink);
                label.Draw(context, new Point(startX + 24, pill.Center.Y - label.Height / 2));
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

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            idleTimer.Stop();
            foreach (var lease in loaded.Values) lease.Dispose();
            loaded.Clear();
            inFlight.Clear();
            ClearTexts();
        }
    }
}
