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
    private readonly Progress<MobilePhotoLibraryProgress> progress;
    private IReadOnlyList<MobileSystemAlbum> albums = [];
    private string[] hidden = [];
    private long cachedScannedAtUnixMs;
    private bool loading, disposed, hydrated;

    private const long FreshWindowMs = 60_000;
    private const long DeltaWindowMs = 12 * 60 * 60 * 1000L;

    public event Action? Changed;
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
        var hasContent = albums.Count > 0;
        loadingBar.IsIndeterminate = true;
        loadingBar.Value = 0;
        refreshBar.IsIndeterminate = true;
        refreshBar.Value = 0;
        loadingDetail.Text = "正在扫描本机照片…";
        loadingHost.IsVisible = !hasContent;
        refreshBar.IsVisible = hasContent;
        if (hasContent) return;
        scroll.IsVisible = false;
        stateHost.Child = null;
        stateHost.IsVisible = false;
    }

    private void EndLoading()
    {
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
            await SaveAsync(nowMs, ct).ConfigureAwait(true);
            if (disposed) return;
            RenderAlbums();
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
        MobileSystemAlbumCacheRecord record;
        try { record = await cache.ReadAsync(ct).ConfigureAwait(true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { record = new(0, []); }
        if (disposed) return;
        hidden = await store.ReadHiddenAsync(ct).ConfigureAwait(true);
        if (disposed) return;
        cachedScannedAtUnixMs = record.ScannedAtUnixMs;
        if (record.ScannedAtUnixMs <= 0) return;
        albums = MobileSystemAlbumCache.ToAlbums(record);
        RenderAlbums();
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
        hidden = await store.ReadHiddenAsync(ct).ConfigureAwait(true);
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
        canvas.BottomPadding = Math.Max(padding.Bottom, 12) + 96;
        stateHost.Margin = new Thickness(padding.Left + 16, padding.Top, padding.Right + 16, 84 + padding.Bottom);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        canvas.Dispose();
        _ = work.DrainAsync().ContinueWith(task => lifetime.Dispose(), TaskScheduler.Default);
    }

    /// <summary>Single-surface virtualized canvas rendering all album cards and collages in one draw pass.</summary>
    private sealed class AlbumGridCanvas : Control, ILogicalScrollable, IDisposable
    {
        private const double SideMargin = 12;
        private const double Gap = 10;
        private const double HeaderHeight = 28;
        private const double FooterHeight = 58;
        private const double LabelAreaHeight = 26;

        private static readonly Geometry ImagesIcon = Geometry.Parse(WmPhosphorIconPaths.Get("images", "regular"));
        private static readonly Geometry DotsIcon = Geometry.Parse(WmPhosphorIconPaths.Get("dots-three", "regular"));
        private static readonly Geometry EyeSlashIcon = Geometry.Parse(WmPhosphorIconPaths.Get("eye-slash", "regular"));
        private static readonly IBrush LightCard = new SolidColorBrush(Color.Parse("#FFFFFF"));
        private static readonly IBrush DarkCard = new SolidColorBrush(Color.Parse("#1E1E22"));
        private static readonly IBrush LightMatte = new SolidColorBrush(Color.Parse("#EAEAEA"));
        private static readonly IBrush DarkMatte = new SolidColorBrush(Color.Parse("#26262B"));
        private static readonly IBrush LightInk = new SolidColorBrush(Color.Parse("#1A1A1A"));
        private static readonly IBrush DarkInk = new SolidColorBrush(Color.Parse("#F5F5F7"));
        private static readonly IBrush LightMuted = new SolidColorBrush(Color.Parse("#8E8E93"));
        private static readonly IBrush DarkMuted = new SolidColorBrush(Color.Parse("#82828A"));
        private static readonly Pen LightRim = new(new SolidColorBrush(Color.Parse("#18000000")), 0.75);
        private static readonly Pen DarkRim = new(new SolidColorBrush(Color.Parse("#26FFFFFF")), 0.75);

        private readonly MobileThumbnailAndMetadataService imaging;
        private readonly MobileTaskGroup work;
        private readonly CancellationToken lifetime;
        private readonly Dictionary<string, NativePreviewBitmapCache.Lease> loaded = new(StringComparer.Ordinal);
        private readonly HashSet<string> inFlight = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Text, int Width, double Size, bool Bold, bool Dark, bool Muted), TextLayout> texts = [];

        private MobileSystemAlbum[] items = [];
        private int hiddenCount;
        private Size viewport;
        private double offset, bottomPadding = 104;
        private int columns = 2;
        private double cardWidth = 160, cardHeight = 186;
        private IPointer? pressedPointer;
        private Point pressOrigin;
        private bool moved, repaintQueued, disposed;

        public event Action<MobileSystemAlbum>? AlbumOpened;
        public event Action<MobileSystemAlbum>? AlbumActionsRequested;
        public event Action? HiddenSettingsRequested;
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
                if (Math.Abs(offset - next) < 0.01) return;
                offset = next;
                QueueVisibleCollages();
                InvalidateVisual();
                RaiseScrollInvalidated(EventArgs.Empty);
            }
        }

        public AlbumGridCanvas(MobileThumbnailAndMetadataService imaging, MobileTaskGroup work, CancellationToken lifetime)
        {
            this.imaging = imaging;
            this.work = work;
            this.lifetime = lifetime;
            ClipToBounds = true;
            ActualThemeVariantChanged += (_, _) => { ClearTexts(); InvalidateVisual(); };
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
            QueueVisibleCollages();
            InvalidateVisual();
            RaiseScrollInvalidated(EventArgs.Empty);
        }

        public void RaiseScrollInvalidated(EventArgs e) => ScrollInvalidated?.Invoke(this, e);
        public bool BringIntoView(Control target, Rect targetRect) => true;
        public Control? GetControlInDirection(NavigationDirection direction, Control? from) => null;

        protected override Size MeasureOverride(Size availableSize)
        {
            var w = double.IsFinite(availableSize.Width) ? availableSize.Width : 360;
            var h = double.IsFinite(availableSize.Height) ? availableSize.Height : 600;
            UpdateMetrics(new Size(w, h));
            QueueVisibleCollages();
            return viewport;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            UpdateMetrics(finalSize);
            QueueVisibleCollages();
            return finalSize;
        }

        private void UpdateMetrics(Size size)
        {
            viewport = size;
            var available = Math.Max(120, size.Width - SideMargin * 2);
            columns = available >= 700 ? 3 : 2;
            cardWidth = Math.Max(120, (available - (columns - 1) * Gap) / columns);
            var collageHeight = Math.Max(96, cardWidth - 14);
            cardHeight = 6 + collageHeight + 7 + LabelAreaHeight + 6;
        }

        private double TotalContentHeight()
        {
            if (items.Length == 0) return 0;
            var rows = (items.Length - 1) / columns + 1;
            var gridHeight = rows * cardHeight + Math.Max(0, rows - 1) * Gap;
            return HeaderHeight + gridHeight + (hiddenCount > 0 ? FooterHeight : 0) + bottomPadding;
        }

        private Rect CardRect(int index)
        {
            var row = index / columns;
            var col = index % columns;
            var x = SideMargin + col * (cardWidth + Gap);
            var y = HeaderHeight + row * (cardHeight + Gap) - offset;
            return new Rect(x, y, cardWidth, cardHeight);
        }

        private Rect MoreButtonRect(Rect card) => new(card.Right - 36, card.Y + 6, 30, 30);

        private Rect HiddenPillRect()
        {
            var rows = items.Length == 0 ? 0 : (items.Length - 1) / columns + 1;
            var y = HeaderHeight + rows * cardHeight + Math.Max(0, rows - 1) * Gap + 10 - offset;
            return new Rect(SideMargin, y, Math.Max(0, viewport.Width - SideMargin * 2), 46);
        }

        private (int First, int End) VisibleCardRange(int overscanRows = 1)
        {
            if (items.Length == 0 || viewport.Height <= 0) return (0, 0);
            var stride = cardHeight + Gap;
            var firstRow = Math.Max(0, (int)Math.Floor((offset - HeaderHeight) / stride) - overscanRows);
            var lastRow = (int)Math.Floor((offset + viewport.Height - HeaderHeight) / stride) + overscanRows;
            var first = Math.Clamp(firstRow * columns, 0, items.Length);
            var end = Math.Clamp((lastRow + 1) * columns, first, items.Length);
            return (first, end);
        }

        private void QueueVisibleCollages()
        {
            if (disposed || items.Length == 0) return;
            var (first, end) = VisibleCardRange(overscanRows: 1);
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
                    inFlight.Add(entry.EntryId);
                    _ = LoadEntryAsync(entry);
                }
            }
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
                    if (!disposed && this.IsAttachedToVisualTree()) InvalidateVisual();
                });
            }
            else
            {
                Dispatcher.UIThread.Post(() =>
                {
                    repaintQueued = false;
                    if (!disposed) InvalidateVisual();
                }, DispatcherPriority.Render);
            }
        }

        public override void Render(DrawingContext context)
        {
            if (items.Length == 0 || viewport.Width <= 0 || viewport.Height <= 0) return;
            var dark = ActualThemeVariant == global::Avalonia.Styling.ThemeVariant.Dark;
            var cardFill = dark ? DarkCard : LightCard;
            var matte = dark ? DarkMatte : LightMatte;
            var ink = dark ? DarkInk : LightInk;
            var muted = dark ? DarkMuted : LightMuted;
            var rim = dark ? DarkRim : LightRim;

            if (HeaderHeight - offset > -24)
            {
                var header = FormatText($"共 {items.Length} 个相册", viewport.Width - 28, 12.5, bold: false, dark: dark, muted: true);
                header.Draw(context, new Point(14, 6 - offset));
            }

            var (first, end) = VisibleCardRange(overscanRows: 0);
            for (var i = first; i < end; i++)
            {
                var album = items[i];
                var rect = CardRect(i);
                if (rect.Bottom < 0 || rect.Y > viewport.Height) continue;

                context.DrawRectangle(cardFill, null, new RoundedRect(rect, 15));
                var collageRect = new Rect(rect.X + 6, rect.Y + 6, rect.Width - 12, Math.Max(48, rect.Height - 12 - 7 - LabelAreaHeight));
                var collageShape = new RoundedRect(collageRect, 11);
                context.DrawRectangle(matte, null, collageShape);

                using (context.PushClip(collageShape))
                {
                    var previews = album.PreviewEntries;
                    var count = Math.Min(3, previews.Count);
                    if (count == 0)
                    {
                        DrawGeometry(context, ImagesIcon, collageRect.Center, 26, muted);
                    }
                    else if (count == 1)
                    {
                        DrawSlot(context, previews[0], collageRect, matte, muted);
                    }
                    else if (count == 2)
                    {
                        var half = (collageRect.Width - 1.5) / 2;
                        DrawSlot(context, previews[0], new Rect(collageRect.X, collageRect.Y, half, collageRect.Height), matte, muted);
                        DrawSlot(context, previews[1], new Rect(collageRect.X + half + 1.5, collageRect.Y, half, collageRect.Height), matte, muted);
                    }
                    else
                    {
                        var leftW = (collageRect.Width - 1.5) * 0.56;
                        var rightW = collageRect.Width - leftW - 1.5;
                        var halfH = (collageRect.Height - 1.5) / 2;
                        DrawSlot(context, previews[0], new Rect(collageRect.X, collageRect.Y, leftW, collageRect.Height), matte, muted);
                        DrawSlot(context, previews[1], new Rect(collageRect.X + leftW + 1.5, collageRect.Y, rightW, halfH), matte, muted);
                        DrawSlot(context, previews[2], new Rect(collageRect.X + leftW + 1.5, collageRect.Y + halfH + 1.5, rightW, halfH), matte, muted);
                    }
                }

                // Top-right more circle button
                var more = MoreButtonRect(rect);
                var circle = new Rect(more.Center.X - 13, more.Center.Y - 13, 26, 26);
                context.DrawRectangle(cardFill, rim, new RoundedRect(circle, 13));
                DrawGeometry(context, DotsIcon, circle.Center, 14, ink);

                // Album name + count
                var labelY = collageRect.Bottom + 7;
                var countText = FormatText($"{album.PhotoCount} 张", 70, 11.5, bold: false, dark: dark, muted: true);
                var nameMaxW = Math.Max(24, rect.Width - 16 - countText.Width - 6);
                var nameText = FormatText(album.Name, nameMaxW, 13.5, bold: true, dark: dark, muted: false);
                nameText.Draw(context, new Point(rect.X + 8, labelY + (LabelAreaHeight - nameText.Height) / 2));
                countText.Draw(context, new Point(rect.Right - 8 - countText.Width, labelY + (LabelAreaHeight - countText.Height) / 2));
            }

            if (hiddenCount > 0)
            {
                var pill = HiddenPillRect();
                if (pill.Bottom >= 0 && pill.Y <= viewport.Height)
                {
                    context.DrawRectangle(matte, null, new RoundedRect(pill, 14));
                    var label = FormatText($"已隐藏 {hiddenCount} 个相册", pill.Width - 48, 13.5, bold: true, dark: dark, muted: false);
                    var totalW = 18 + 8 + label.Width;
                    var startX = pill.Center.X - totalW / 2;
                    DrawGeometry(context, EyeSlashIcon, new Point(startX + 9, pill.Center.Y), 16, ink);
                    label.Draw(context, new Point(startX + 24, pill.Center.Y - label.Height / 2));
                }
            }
        }

        private void DrawSlot(DrawingContext context, MobilePhotoEntry entry, Rect frame, IBrush matte, IBrush muted)
        {
            if (loaded.TryGetValue(entry.EntryId, out var lease))
            {
                var image = lease.Bitmap;
                if (image.Size.Width > 0 && image.Size.Height > 0 && frame.Width > 0 && frame.Height > 0)
                {
                    var scale = Math.Max(frame.Width / image.Size.Width, frame.Height / image.Size.Height);
                    var sx = (image.Size.Width - frame.Width / scale) / 2;
                    var sy = (image.Size.Height - frame.Height / scale) / 2;
                    context.DrawImage(image, new Rect(sx, sy, frame.Width / scale, frame.Height / scale), frame);
                    return;
                }
            }
            context.DrawRectangle(matte, null, frame);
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
            foreach (var lease in loaded.Values) lease.Dispose();
            loaded.Clear();
            inFlight.Clear();
            ClearTexts();
        }
    }
}
