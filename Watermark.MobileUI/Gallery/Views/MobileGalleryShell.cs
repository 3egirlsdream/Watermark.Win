using Avalonia;
using Avalonia.Automation;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Platform;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Platform;
using Watermark.MobileUI.Serialization;
using Watermark.Razor.Workspace;
using static Watermark.MobileUI.Gallery.MobileGalleryUi;

namespace Watermark.MobileUI.Gallery;

public sealed partial class MobileGalleryShell : UserControl, IMobileSafeAreaAware, IMobileAsyncPage
{
    private const string Favorites = "smart:favorites";
    private const string TagPrefix = "smart:tag:";
    private readonly MobileGalleryCatalog catalog;
    private readonly MobilePhotoBrowserStateStore preferences;
    private readonly IMobileGalleryStorageService storage;
    private readonly MobileThumbnailAndMetadataService imaging;
    private readonly MobileExternalCopyService copier;
    private readonly IWMHapticFeedback? haptic;
    private readonly IWMSystemAppearance? appearance;
    private enum HomeTab { Photos, Albums, Market }
    private readonly Func<MobileGalleryShell, Control>? management;
    private readonly Func<MobileGalleryShell, Control>? templatesMarket;
    private readonly IMobileStudioRouter router;
    private readonly CancellationTokenSource lifetime = new();
    private readonly MobileTaskGroup work = new();
    private readonly IDisposable? systemBack;
    private readonly List<Control> pages = [];
    private readonly Dictionary<Control, (Rect? StaticOrigin, Func<Rect?>? ReturnOriginResolver)> pageOrigins = new(ReferenceEqualityComparer.Instance);
    internal Rect? PendingLaunchOrigin { get; set; }
    internal Func<Rect?>? PendingReturnOrigin { get; set; }
    internal Control PageHost => pageHost;
    private readonly List<Task> outgoingPages = [];
    private readonly List<MobilePhotoEntry> selection = [];
    private readonly Dictionary<string, double> offsets = new(StringComparer.Ordinal);
    private readonly Grid home = new();
    private readonly Grid topChrome = new() { VerticalAlignment = VerticalAlignment.Top, ZIndex = 2 };
    private readonly Border titlebarBackdrop = new() { IsHitTestVisible = false };
    private readonly StackPanel scrollHeaderStack = new() { VerticalAlignment = VerticalAlignment.Top, ZIndex = 1 };
    private readonly TranslateTransform scrollHeaderTranslate = new();
    private readonly MobilePageStage pageHost = new();
    private bool topChromeScrolled;
    private double measuredScrollHeaderHeight;
    private Border? activeTitlePill;
    private TextBlock? activeTitleText;
    private TextBlock? activeTitleCount;
    private readonly List<(Border Circle, bool Active)> activeTitleIcons = [];
    private readonly Border toolbar = new() { BorderThickness = new(0) };
    private readonly Border tabHost = new() { BorderThickness = new(0) };
    private readonly Border bannerHost = new() { IsVisible = false };
    private readonly Border banner = new() { CornerRadius = new(16), Padding = new(14, 10) };
    private readonly Border bottomBar = new()
    {
        Background = Brushes.Transparent,
        BorderThickness = new(0),
        ClipToBounds = false,
        VerticalAlignment = VerticalAlignment.Bottom,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        ZIndex = 3
    };
    private readonly Border empty = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock status = MutedText("", 13);
    private readonly StackPanel tabs = Row(8);
    private readonly ScrollViewer tabScroll;
    private readonly ScrollViewer photoScroll;
    private readonly FastFileList photos = new() { MobileMode = true, BottomPadding = 110 };
    private readonly NativeToast toast = new();
    private readonly MobileGallerySwitcherDrawer leftDrawer;
    private readonly Border rightScrim = new() { Background = DrawerScrim, Opacity = 0 };
    private readonly Border rightDrawer = new() { ClipToBounds = true };
    private readonly Grid rightLayer = new() { IsVisible = false, ClipToBounds = true };
    private readonly TranslateTransform drawerTranslation = new();
    private readonly MobileActionDrawer actionDrawer;
    private readonly IMobileSystemPhotoLibrary? systemPhotos;
    private readonly MobileSystemAlbumStore? albumStore;
    private readonly MobileSystemAlbumCache? albumCache;
    private readonly ContentControl albumHost = new() { IsVisible = false };
    private readonly ContentControl marketHost = new() { IsVisible = false };
    private MobileSystemAlbumView? albumView;
    private Control? marketView;
    private HomeTab homeTab = HomeTab.Photos;
    private bool albumMode => homeTab == HomeTab.Albums;
    internal bool IsMarketMode => homeTab == HomeTab.Market;
    private bool drawerOpen;
    private IPointer? drawerPointer;
    private Point drawerStart;
    private bool draggingDrawer;
    private MobilePhotoEntry? viewerDrawerEntry;
    private (MobileSystemAlbumPhotosPage Page, MobilePhotoEntry[] Entries)? albumDrawerContext;
    private MobileGalleryRecord[] galleries = [];
    private IReadOnlyList<MobileStorageVolume> volumes = [];
    private MobilePhotoBrowserStateRecord state = new(null, 3, nameof(PhotoSort.Modified), true, nameof(PhotoGroup.None), [], []);
    private int lastThumbnailColumns = 3;
    private string active = "default";
    private string? tabsSignature;
    private readonly List<(string Id, Button Button, Border Capsule, TextBlock Label, PhosphorIcon? Icon)> tabEntries = [];
    private Control? normalBottomBar;
    private Control? selectionBottomBar;
    private Button? selWatermarkBtn, selCollageBtn, selColorBtn, selExportBtn, selMoreBtn;
    private Border? selMorePill;
    private TextBlock? selMoreLabel;
    private Button? navPhotosBtn, navAlbumsBtn, navMarketBtn, navSettingsBtn;
    private Border? navPhotosPill, navAlbumsPill, navMarketPill, navSettingsPill, navSettingsBadge;
    private PhosphorIcon? navPhotosIcon, navAlbumsIcon, navMarketIcon, navSettingsIcon;
    private TextBlock? navPhotosLabel, navAlbumsLabel, navMarketLabel, navSettingsLabel;
    private bool hasUpdateBadge;
    private IDisposable? navPhotosBgSub, navAlbumsBgSub, navMarketBgSub, navSettingsBgSub;
    private IDisposable? navPhotosIconSub, navAlbumsIconSub, navMarketIconSub, navSettingsIconSub;
    private IDisposable? navPhotosLabelSub, navAlbumsLabelSub, navMarketLabelSub, navSettingsLabelSub;
    private MobileGalleryFilter filter = new();
    private PhotoListOptions ordering = MobileGalleryOrdering.DefaultOptions;
    private PhotoListOptions albumOrdering = MobileGalleryOrdering.DefaultOptions;
    private readonly LinkedList<CachedSystemAlbum> albumPhotosCache = new();
    private MobilePhotoEntry[] inventory = [];

    private sealed class CachedSystemAlbum(
        string albumId,
        string? fingerprint,
        MobilePhotoEntry[] entries,
        PhotoListOptions? builtOrdering,
        MobilePhotoBrowserStateRecord? builtState,
        MobilePhotoListResult? builtResult)
    {
        public string AlbumId { get; } = albumId;
        public string? Fingerprint { get; } = fingerprint;
        public MobilePhotoEntry[] Entries { get; } = entries;
        public PhotoListOptions? BuiltOrdering { get; set; } = builtOrdering;
        public MobilePhotoBrowserStateRecord? BuiltState { get; set; } = builtState;
        public MobilePhotoListResult? BuiltResult { get; set; } = builtResult;
    }
    private MobilePhotoEntry[] visibleEntries = [];
    private Dictionary<string, MobilePhotoEntry> visibleById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Watermark.Shared.Models.WMPhotoMetadata> metadata = [];
    private readonly HashSet<string> metadataRead = [];
    private CancellationTokenSource? loading, indexing;
    private IDisposable? safeAreaSubscription;
    private Thickness safe;
    private bool isLoading, disposed, popping, online, pendingMetadataRefresh;
    private int operationCount;
    private string? loadError;

    public MobileOverlayHost Dialogs { get; } = new();
    public ContentControl RightDrawerHost { get; } = new();
    public event Action? ActionDrawerOpenRequested;
    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public Control CurrentPage => pages.Count == 0 ? home : pages[^1];
    internal bool IsOnHomePage => pages.Count == 0;
    public bool HasUpdateBadge => hasUpdateBadge;
    public bool IsSelectionMode => SelectedCount > 0;
    public int SelectedCount => selection.Count;
    public bool IsLeftDrawerOpen => leftDrawer.IsOpen;
    public bool IsRightDrawerOpen => drawerOpen;
    internal bool IsCompactViewport => Bounds.Width <= 0 || Bounds.Width < 720;
    internal IReadOnlyList<MobilePhotoEntry> StudioPhotoEntries => inventory;
    public IReadOnlyList<MobilePhotoEntry> VisibleEntries => visibleEntries;
    public PhotoListOptions CurrentOrdering => ordering;
    public PhotoListOptions CurrentAlbumOrdering => albumOrdering;
    internal FastFileList PhotoList => photos;
    internal MobilePhotoBrowserStateRecord CurrentState => state;

    internal Task SaveAlbumOrderingAsync(PhotoListOptions options)
    {
        var normalized = MobileGalleryOrdering.NormalizeMobileOptions(options, allowFolderGroup: false);
        albumOrdering = normalized;
        return disposed ? Task.CompletedTask : PersistAlbumOrderingAsync(normalized);
    }

    private async Task PersistAlbumOrderingAsync(PhotoListOptions options)
    {
        try
        {
            await selectionWrites.WaitAsync(lifetime.Token);
            try { await preferences.SetAlbumOrderingAsync(options, lifetime.Token); }
            finally { selectionWrites.Release(); }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal bool TryGetCachedSystemAlbumPhotos(
        string albumId,
        string? fingerprint,
        PhotoListOptions ordering,
        MobilePhotoBrowserStateRecord state,
        out MobilePhotoEntry[] entries,
        out MobilePhotoListResult? built)
    {
        for (var node = albumPhotosCache.First; node is not null; node = node.Next)
        {
            if (node.Value.AlbumId != albumId) continue;
            if (fingerprint is not null && node.Value.Fingerprint != fingerprint)
            {
                albumPhotosCache.Remove(node);
                break;
            }
            albumPhotosCache.Remove(node);
            albumPhotosCache.AddFirst(node);
            entries = node.Value.Entries;
            built = node.Value.BuiltResult is { } cached &&
                    node.Value.BuiltOrdering == ordering &&
                    ReferenceEquals(node.Value.BuiltState, state)
                ? cached
                : null;
            return true;
        }
        entries = [];
        built = null;
        return false;
    }

    internal void CacheSystemAlbumPhotos(
        string albumId,
        string? fingerprint,
        MobilePhotoEntry[] entries,
        PhotoListOptions? builtOrdering = null,
        MobilePhotoBrowserStateRecord? builtState = null,
        MobilePhotoListResult? builtResult = null)
    {
        for (var node = albumPhotosCache.First; node is not null; node = node.Next)
        {
            if (node.Value.AlbumId == albumId)
            {
                albumPhotosCache.Remove(node);
                break;
            }
        }
        albumPhotosCache.AddFirst(new CachedSystemAlbum(albumId, fingerprint, entries, builtOrdering, builtState, builtResult));
        while (albumPhotosCache.Count > 6) albumPhotosCache.RemoveLast();
    }

    internal void RemoveEntriesFromSystemAlbumCache(IReadOnlySet<string> ids)
    {
        for (var node = albumPhotosCache.First; node is not null; node = node.Next)
        {
            var current = node.Value;
            if (!current.Entries.Any(entry => ids.Contains(entry.EntryId))) continue;
            var remaining = current.Entries.Where(entry => !ids.Contains(entry.EntryId)).ToArray();
            node.Value = new CachedSystemAlbum(current.AlbumId, null, remaining, null, null, null);
        }
    }

    internal void InvalidateSystemAlbumPhotosCache(string? albumId = null)
    {
        if (albumId is null)
        {
            albumPhotosCache.Clear();
            return;
        }
        for (var node = albumPhotosCache.First; node is not null;)
        {
            var next = node.Next;
            if (node.Value.AlbumId == albumId) albumPhotosCache.Remove(node);
            node = next;
        }
    }
    private MobileGalleryRecord? CurrentGallery => galleries.FirstOrDefault(gallery => gallery.Id == active);

    public MobileGalleryShell(MobileGalleryCatalog catalog, MobilePhotoBrowserStateStore preferences,
        IMobileGalleryStorageService storage, MobileThumbnailAndMetadataService imaging, MobileExternalCopyService copier,
        IWMSystemBackDispatcher? back = null, IWMHapticFeedback? haptic = null, IWMSystemAppearance? appearance = null,
        Func<MobileGalleryShell, Control>? management = null, IMobileStudioRouter? router = null,
        IMobileSystemPhotoLibrary? systemPhotos = null, MobileSystemAlbumStore? albumStore = null,
        MobileSystemAlbumCache? albumCache = null, Func<MobileGalleryShell, Control>? templatesMarket = null)
    {
        this.catalog = catalog; this.preferences = preferences; this.storage = storage; this.imaging = imaging;
        this.copier = copier; this.haptic = haptic; this.appearance = appearance; this.management = management;
        this.templatesMarket = templatesMarket;
        this.router = router ?? new GalleryStudioRouter(() => this);
        this.systemPhotos = systemPhotos; this.albumStore = albumStore; this.albumCache = albumCache;
        albumHost.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        albumHost.VerticalContentAlignment = VerticalAlignment.Stretch;
        marketHost.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        marketHost.VerticalContentAlignment = VerticalAlignment.Stretch;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        Token(this, BackgroundProperty, "WindowBackgroundBrush");
        toolbar.Background = Brushes.Transparent;
        tabHost.Background = Brushes.Transparent;

        tabScroll = new()
        {
            Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        tabs.Margin = new Thickness(14, 2, 14, 12);
        tabHost.Height = 46;
        tabHost.Child = tabScroll;
        bannerHost.Padding = new Thickness(14, 4, 14, 8);
        bannerHost.Child = banner;

        photos.SetAppearance(new PhotoGridAppearance(Size: 120, Compact: false, NameOutside: false,
            Density: PhotoGridDensity.Compact, GlassCaption: false), animate: false);
        photos.Selected += id => { if (visibleById.TryGetValue(id, out var entry)) ActivatePhoto(entry); };
        photos.Toggled += id => { if (visibleById.TryGetValue(id, out var entry)) _ = RunAsync(() => ToggleSelectionAsync(entry)); };
        photos.LongPressed += id => { if (visibleById.TryGetValue(id, out var entry)) LongPress(entry); };
        photos.SweepSelected += ids =>
        {
            var swept = ids.Where(visibleById.ContainsKey).Select(id => visibleById[id]).ToArray();
            if (swept.Length > 0) _ = RunAsync(() => AddSweptPhotosAsync(swept));
        };
        photos.MobileColumnsChanged += cols => _ = RunAsync(() => OnPinchColumnsChangedAsync(cols));
        photos.MobileHapticRequested += () => haptic?.Perform();
        photos.GetMobileTileBadges = GetTileBadges;
        photos.AcquireMovingThumbnail = row => visibleById.TryGetValue(row.Id, out var entry)
            ? imaging.TryAcquireAnyCachedThumbnail(entry) : null;
        photoScroll = Scroll(photos);
        photoScroll.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        photoScroll.SizeChanged += (_, _) => RefreshLayout();
        photos.ScrollOffsetChanged += _ => RefreshTopChromeGlass();
        photos.ViewportSettled += FlushPendingMetadataRefresh;
        toolbar.Background = Brushes.Transparent;
        tabHost.Background = Brushes.Transparent;
        bannerHost.Background = Brushes.Transparent;
        scrollHeaderStack.RenderTransform = scrollHeaderTranslate;
        scrollHeaderStack.Children.Add(tabHost);
        scrollHeaderStack.Children.Add(bannerHost);
        scrollHeaderStack.SizeChanged += (_, _) => UpdateHomeTopPadding();
        var galleryBody = new Grid { Children = { photoScroll, albumHost, marketHost, scrollHeaderStack, empty, status, bottomBar } };
        status.HorizontalAlignment = HorizontalAlignment.Center;
        status.VerticalAlignment = VerticalAlignment.Center;
        status.IsVisible = false;
        topChrome.Children.Add(titlebarBackdrop);
        topChrome.Children.Add(toolbar);
        ApplyScrollGlassBar(titlebarBackdrop, scrolled: false);
        topChrome.SizeChanged += (_, _) => UpdateHomeTopPadding();
        home.Children.Add(galleryBody);
        home.Children.Add(topChrome);

        leftDrawer = new(this);
        rightScrim.PointerPressed += (_, _) => CloseRightDrawer();
        rightDrawer.Background = StudioTheme.CardSurface;
        Surface(rightDrawer, "WindowBackgroundBrush");
        rightDrawer.BorderThickness = new(0);
        rightDrawer.RenderTransform = drawerTranslation;
        actionDrawer = new(imaging, this.router, CloseRightDrawer, action => _ = RunAsync(action), lifetime.Token)
        {
            CaptureLaunchOrigin = (source, context) =>
            {
                if (CurrentPage is MobilePhotoViewerPage)
                {
                    PendingLaunchOrigin = null;
                    PendingReturnOrigin = null;
                    return;
                }
                var fallback = CaptureControlBounds(source) ?? CaptureControlBounds(rightDrawer);
                var singleId = context.Entries.Count == 1 ? context.Entries[0].EntryId : null;
                var tile = singleId is not null ? CapturePhotoTileBounds(singleId) : null;
                PendingLaunchOrigin = tile ?? fallback;
                PendingReturnOrigin = singleId is not null
                    ? () => CapturePhotoTileBounds(singleId) ?? fallback
                    : () => fallback;
            }
        };
        RightDrawerHost.Content = actionDrawer;
        var drawerBody = new Grid { RowDefinitions = new("Auto,*") };
        drawerBody.Children.Add(Grabber());
        Grid.SetRow(RightDrawerHost, 1);
        drawerBody.Children.Add(RightDrawerHost);
        rightDrawer.Child = drawerBody;
        WireDrawerGesture();
        rightLayer.Children.Add(rightScrim); rightLayer.Children.Add(rightDrawer);

        var root = new Grid { Children = { pageHost, leftDrawer, rightLayer, Dialogs, toast } };
        Content = root;
        pageHost.Show(home, direction: 0, targetPadding: default);
        Dialogs.Changed += RefreshInteraction;
        systemBack = back?.Register(TryHandleBack);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && !e.Handled) e.Handled = TryHandleBack();
        });
        storage.VolumesChanged += OnVolumesChanged;
        ActualThemeVariantChanged += (_, _) => ApplyAppearance();
        ArrangeActionDrawerChrome();
        RenderToolbar();
        RenderBottomBar();
        RenderEmpty();
        PendingLoad = RunAsync(InitializeAsync);
    }

    private static void At(Grid grid, Control child, int row)
    { Grid.SetRow(child, row); grid.Children.Add(child); }

    private void RefreshTopChromeGlass()
    {
        var scrollY = homeTab == HomeTab.Albums && albumView is not null ? albumView.CurrentScrollOffset : photos.Offset.Y;
        if (homeTab == HomeTab.Market) return;
        if (homeTab == HomeTab.Photos)
        {
            var headerH = scrollHeaderStack.Bounds.Height > 1
                ? scrollHeaderStack.Bounds.Height
                : (measuredScrollHeaderHeight > 1 ? measuredScrollHeaderHeight : 46);
            var shouldShow = scrollY < headerH + 24;
            if (shouldShow)
            {
                if (scrollHeaderStack.Opacity < 1) scrollHeaderStack.Opacity = 1;
                scrollHeaderStack.IsHitTestVisible = scrollY < headerH;
                var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
                var snappedY = scale > 0 && double.IsFinite(scale) ? Math.Round(scrollY * scale) / scale : scrollY;
                scrollHeaderTranslate.Y = -snappedY;
            }
            else if (scrollHeaderStack.Opacity > 0)
            {
                scrollHeaderStack.Opacity = 0;
                scrollHeaderStack.IsHitTestVisible = false;
            }
        }
        else if (scrollHeaderStack.IsVisible)
        {
            scrollHeaderStack.IsVisible = false;
            scrollHeaderTranslate.Y = 0;
        }

        // Hysteresis prevents titlebar font/padding/glass flicker when hovering near the top edge.
        var scrolled = topChromeScrolled ? scrollY > 6 : scrollY > 18;
        if (topChromeScrolled == scrolled) return;
        topChromeScrolled = scrolled;
        ApplyTitlebarScrollVisuals();
    }

    private void ApplyTitlebarScrollVisuals()
    {
        ApplyScrollGlassBar(titlebarBackdrop, topChromeScrolled);
        if (activeTitlePill is not null)
        {
            if (GetFrostedBackdrop(activeTitlePill) is { } pillGlass)
            {
                pillGlass.Active = topChromeScrolled;
                pillGlass.LiveBlur = topChromeScrolled;
            }
            if (GetFrostedContentHost(activeTitlePill) is { } pillHost)
                pillHost.Padding = topChromeScrolled ? new Thickness(14, 0) : new Thickness(2, 0);
        }
        if (activeTitleText is not null) activeTitleText.FontSize = topChromeScrolled ? 15 : 20;
        if (activeTitleCount is not null) activeTitleCount.FontSize = topChromeScrolled ? 11.5 : 12.5;
        foreach (var (circle, isActive) in activeTitleIcons)
            StyleTitlebarIconCircle(circle, topChromeScrolled, isActive);
    }

    private void UpdateHomeTopPadding()
    {
        var titleHeight = topChrome.Bounds.Height > 1 ? topChrome.Bounds.Height : safe.Top + 54;
        var scrollHeaderTop = titleHeight + 8;
        scrollHeaderStack.Margin = new Thickness(0, scrollHeaderTop, 0, 0);
        if (scrollHeaderStack.IsVisible && scrollHeaderStack.Bounds.Height > 1)
            measuredScrollHeaderHeight = scrollHeaderStack.Bounds.Height;
        var extraHeader = homeTab == HomeTab.Photos
            ? (scrollHeaderStack.Bounds.Height > 1
                ? scrollHeaderStack.Bounds.Height
                : (measuredScrollHeaderHeight > 1
                    ? measuredScrollHeaderHeight
                    : (tabHost.IsVisible ? 46 : 0) + (bannerHost.IsVisible ? 52 : 0)))
            : 0;
        photos.TopPadding = scrollHeaderTop + extraHeader;
        if (albumView is not null) albumView.TopPadding = scrollHeaderTop;
    }

    private void RenderSelectionToolbar()
    {
        activeTitlePill = null;
        activeTitleText = null;
        activeTitleCount = null;
        activeTitleIcons.Clear();
        var cancel = PillButton("取消多选", () => _ = RunAsync(ClearSelectionAsync), text: "取消", surfaceKey: "MobileTitlebarPillBrush", capsuleHeight: 34);
        var count = Text(SelectedCount > 0 ? $"已选 {SelectedCount} 张" : "选择照片", 16.5, true);
        count.HorizontalAlignment = HorizontalAlignment.Center;
        var all = visibleEntries.Length > 0 && visibleEntries.All(entry => SelectionIndex(entry) > 0);
        var select = PillButton(all ? "取消全选" : "全选", () => _ = RunAsync(ToggleAllAsync),
            text: all ? "取消全选" : "全选", surfaceKey: "MobileTitlebarPillBrush", ink: AmberText, capsuleHeight: 34);
        // Match the normal toolbar height so entering selection never shifts the grid.
        var bar = Bar(cancel, count, select, 54);
        bar.Margin = new Thickness(14, 0, 14, 0);
        toolbar.Child = bar;
    }

    private void RenderAlbumToolbar()
    {
        activeTitleIcons.Clear();
        var title = Text("系统相册", topChromeScrolled ? 15 : 20, true);
        title.FontWeight = FontWeight.Bold;
        var countLabel = albumView is null ? "读取中…" :
            albumView.AlbumCount == 0 && albumView.IsLoading ? "读取中…" :
            albumView.HiddenCount > 0 ? $"{albumView.VisibleCount} 个相册 · 隐藏 {albumView.HiddenCount}" :
            $"{albumView.VisibleCount} 个相册";
        var count = Text(countLabel, topChromeScrolled ? 11.5 : 12.5, false);
        Token(count, TextBlock.ForegroundProperty, "TextSecondaryBrush");
        count.FontWeight = FontWeight.Medium;

        var titleRow = Row(6, title, count);
        titleRow.VerticalAlignment = VerticalAlignment.Center;
        var titlePill = FrostedSurface(
            titleRow,
            new CornerRadius(18),
            tone: FrostedGlassTone.Floating,
            shadow: FrostedShadowLevel.Floating,
            liveBlur: topChromeScrolled,
            blurSigma: 16,
            padding: topChromeScrolled ? new Thickness(14, 0) : new Thickness(2, 0),
            active: topChromeScrolled);
        titlePill.Height = 36;
        titlePill.VerticalAlignment = VerticalAlignment.Center;
        titlePill.HorizontalAlignment = HorizontalAlignment.Left;

        var refresh = ChromeCircleButton("刷新系统相册", "arrow-clockwise",
            () => _ = RunAsync(() => EnsureAlbumView().RefreshAsync(force: true)), scrolled: topChromeScrolled);
        var settings = ChromeCircleButton("相册显示设置", "eye-slash",
            () => _ = RunAsync(() => EnsureAlbumView().ShowSettingsAsync()), scrolled: topChromeScrolled);
        if (refresh.Content is Border refreshCircle) activeTitleIcons.Add((refreshCircle, false));
        if (settings.Content is Border settingsCircle) activeTitleIcons.Add((settingsCircle, false));

        activeTitlePill = titlePill;
        activeTitleText = title;
        activeTitleCount = count;
        ApplyTitlebarScrollVisuals();

        var tools = Row(6, refresh, settings);
        tools.VerticalAlignment = VerticalAlignment.Center;
        var normal = new Grid { Height = 54, ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10, Margin = new(14, 0, 14, 0), Children = { titlePill } };
        Grid.SetColumn(tools, 1);
        normal.Children.Add(tools);
        toolbar.Child = normal;
    }

    private void RenderToolbar()
    {
        if (IsSelectionMode)
        {
            RenderSelectionToolbar();
        }
        else if (albumMode && systemPhotos is not null)
        {
            RenderAlbumToolbar();
        }
        else
        {
            activeTitleIcons.Clear();
            var label = CurrentGallery?.Name ?? (active == Favorites ? "我的收藏" :
                active.StartsWith(TagPrefix, StringComparison.Ordinal) ? active[TagPrefix.Length..] : "我的图库");
            var titleRow = Row(6);
            titleRow.VerticalAlignment = VerticalAlignment.Center;
            var nameText = Text(label, topChromeScrolled ? 15 : 20, true);
            nameText.FontWeight = FontWeight.Bold;
            nameText.MaxWidth = 156;
            titleRow.Children.Add(nameText);
            if (CurrentGallery?.ExternalVolume is not null)
                titleRow.Children.Add(Dot(online));
            var caret = Icon("caret-down", 14);
            Token(caret, TextElement.ForegroundProperty, "TextSecondaryBrush");
            titleRow.Children.Add(caret);
            var countStr = visibleEntries.Length > 0
                ? (filter != new MobileGalleryFilter() ? $"{visibleEntries.Length}/{inventory.Length} 张" : $"{visibleEntries.Length} 张")
                : (isLoading ? "读取中…" : "0 张");
            var countText = Text(countStr, topChromeScrolled ? 11.5 : 12.5, false);
            Token(countText, TextBlock.ForegroundProperty, "TextSecondaryBrush");
            countText.FontWeight = FontWeight.Medium;
            titleRow.Children.Add(countText);

            var titlePill = FrostedSurface(
                titleRow,
                new CornerRadius(18),
                tone: FrostedGlassTone.Floating,
                shadow: FrostedShadowLevel.Floating,
                liveBlur: topChromeScrolled,
                blurSigma: 16,
                padding: topChromeScrolled ? new Thickness(14, 0) : new Thickness(2, 0),
                active: topChromeScrolled);
            titlePill.Height = 36;
            titlePill.VerticalAlignment = VerticalAlignment.Center;
            var switcher = MobileMotion.CapsuleButton(Button("切换图库", OpenSwitcher));
            switcher.HorizontalAlignment = HorizontalAlignment.Left;
            switcher.HorizontalContentAlignment = HorizontalAlignment.Left;
            switcher.VerticalAlignment = VerticalAlignment.Center;
            switcher.MinHeight = 36;
            switcher.Height = 36;
            switcher.Padding = new(0);
            switcher.ClipToBounds = false;
            switcher.Content = titlePill;

            var orderingActive = ordering.Group != PhotoGroup.None || ordering != MobileGalleryOrdering.DefaultOptions;
            var orderingBtn = ChromeCircleButton("分组与排序", "arrows-down-up", () => _ = RunAsync(OpenOrderingAsync), active: orderingActive, scrolled: topChromeScrolled);
            if (orderingBtn.Content is Border orderingCircle) activeTitleIcons.Add((orderingCircle, orderingActive));
            var orderingSlot = new Grid { Children = { orderingBtn }, VerticalAlignment = VerticalAlignment.Center };
            if (orderingActive)
                orderingSlot.Children.Add(new Border
                {
                    Width = 6, Height = 6, CornerRadius = new(3), Background = Amber,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new(0, 5, 5, 0), IsHitTestVisible = false
                });

            var filterActive = filter != new MobileGalleryFilter();
            var filters = ChromeCircleButton("筛选与排序", "sliders-horizontal", () => _ = RunAsync(OpenFiltersAsync), active: filterActive, scrolled: topChromeScrolled);
            if (filters.Content is Border filterCircle) activeTitleIcons.Add((filterCircle, filterActive));
            var filterSlot = new Grid { Children = { filters }, VerticalAlignment = VerticalAlignment.Center };
            if (filterActive)
                filterSlot.Children.Add(new Border
                {
                    Width = 6, Height = 6, CornerRadius = new(3), Background = Amber,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new(0, 5, 5, 0), IsHitTestVisible = false
                });
            var grid = ChromeCircleButton("视图切换",
                state.GridColumns == 0 ? "squares-four" : "rows",
                () => _ = RunAsync(CycleLayoutAsync), scrolled: topChromeScrolled);
            if (grid.Content is Border gridCircle) activeTitleIcons.Add((gridCircle, false));

            activeTitlePill = titlePill;
            activeTitleText = nameText;
            activeTitleCount = countText;
            ApplyTitlebarScrollVisuals();

            var tools = Row(6, orderingSlot, filterSlot, grid);
            tools.VerticalAlignment = VerticalAlignment.Center;
            var normal = new Grid { Height = 54, ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10, Margin = new(14, 0, 14, 0), Children = { switcher } };
            Grid.SetColumn(tools, 1); normal.Children.Add(tools);
            toolbar.Child = normal;
        }

        RenderBottomBar();
        RefreshInteraction();
    }

    private void EnsureBottomBars()
    {
        if (normalBottomBar is not null && selectionBottomBar is not null) return;

        // Persistent selection dock (exact 56px height matching normal dock).
        var dock = new Grid { ColumnDefinitions = new("*,*,*,*,Auto"), ColumnSpacing = 2, Height = 56, Margin = new(6, 0, 6, 0) };
        selWatermarkBtn = DockAction("加水印", "水印", "frame-corners", () => LaunchStudioFromDock(MobileStudioFeature.Watermark, selWatermarkBtn), true);
        selCollageBtn = DockAction("拼图", "拼图", "squares-four", () => LaunchStudioFromDock(MobileStudioFeature.Collage, selCollageBtn), true);
        selColorBtn = DockAction("调色", "调色", "sliders-horizontal", () => LaunchStudioFromDock(MobileStudioFeature.ColorGrade, selColorBtn), true);
        selExportBtn = DockAction("直接导出", "导出", "export", () => _ = RunAsync(() => router.LaunchDirectExportAsync(LaunchContext(selection.ToArray()), lifetime.Token)), true, accent: true);
        selMoreLabel = Text("更多", 12, true);
        Token(selMoreLabel, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
        var moreIcon = Icon("dots-three", 15);
        Token(moreIcon, TextElement.ForegroundProperty, "MobilePrimaryCtaFgBrush");
        var moreContent = Row(4, moreIcon, selMoreLabel);
        moreContent.HorizontalAlignment = HorizontalAlignment.Center;
        selMorePill = new Border
        {
            Height = 38, MinWidth = 74, CornerRadius = new(19),
            Padding = new(12, 0),
            Child = moreContent
        };
        Surface(selMorePill, "MobilePrimaryCtaBgBrush");
        selMoreBtn = MobileMotion.CapsuleButton(Button("功能抽屉拉手", OpenActionDrawer));
        selMoreBtn.Padding = new(0);
        selMoreBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        selMoreBtn.Content = selMorePill;

        var items = new Control[] { selWatermarkBtn, selCollageBtn, selColorBtn, selExportBtn, selMoreBtn };
        for (var i = 0; i < items.Length; i++)
        {
            Grid.SetColumn(items[i], i);
            dock.Children.Add(items[i]);
        }
        selectionBottomBar = FloatingDock(dock, radius: 28, margin: new Thickness(16, 0, 16, 0), maxWidth: 460);

        // Floating bottom frosted dock: 56px height, radius 28, 4 equal tabs + 10px gap + 56x56 circular FAB.
        var albumAvailable = systemPhotos is not null && albumStore is not null;
        (navPhotosBtn, navPhotosPill, navPhotosIcon, navPhotosLabel) = CreateNavItem("当前图库", "照片", "images-square", () =>
        {
            if (homeTab != HomeTab.Photos) ExitToPhotosMode();
            else photoScroll.Offset = new Vector(0, 0);
        });
        (navAlbumsBtn, navAlbumsPill, navAlbumsIcon, navAlbumsLabel) = CreateNavItem(
            albumAvailable ? "系统相册" : "图库列表", "相册", "folders",
            albumAvailable ? () => _ = RunAsync(EnterAlbumModeAsync) : OpenSwitcher);
        (navMarketBtn, navMarketPill, navMarketIcon, navMarketLabel) = CreateNavItem("模板市场", "市场", "storefront", () =>
        {
            _ = RunAsync(EnterMarketModeAsync);
        });
        navMarketBtn.IsEnabled = templatesMarket is not null;
        (navSettingsBtn, navSettingsPill, navSettingsIcon, navSettingsLabel, navSettingsBadge) = CreateNavItem("设置", "设置", "gear-six", () =>
        {
            OpenSettings();
        }, withBadge: true);
        if (navSettingsBadge is not null) navSettingsBadge.IsVisible = hasUpdateBadge;
        navSettingsBtn.IsEnabled = management is not null;

        var pillTabs = new Grid { ColumnDefinitions = new("*,*,*,*") };
        Grid.SetColumn(navPhotosBtn, 0);
        Grid.SetColumn(navAlbumsBtn, 1);
        Grid.SetColumn(navMarketBtn, 2);
        Grid.SetColumn(navSettingsBtn, 3);
        pillTabs.Children.AddRange([navPhotosBtn, navAlbumsBtn, navMarketBtn, navSettingsBtn]);

        var mainPill = FrostedSurface(
            pillTabs,
            new CornerRadius(28),
            tone: FrostedGlassTone.Floating,
            shadow: FrostedShadowLevel.Floating,
            liveBlur: true,
            blurSigma: 18,
            padding: new Thickness(4));
        mainPill.Height = 56;
        mainPill.HorizontalAlignment = HorizontalAlignment.Stretch;

        var importCircle = FrostedSurface(
            Icon("plus", 22),
            new CornerRadius(28),
            tone: FrostedGlassTone.Floating,
            shadow: FrostedShadowLevel.Floating,
            liveBlur: true,
            blurSigma: 18);
        importCircle.Width = 56;
        importCircle.Height = 56;
        importCircle.HorizontalAlignment = HorizontalAlignment.Center;
        importCircle.VerticalAlignment = VerticalAlignment.Center;
        var importBtn = MobileMotion.CapsuleButton(Button("导入照片与文件夹", ShowImport));
        importBtn.Width = importBtn.Height = importBtn.MinWidth = importBtn.MinHeight = 56;
        importBtn.Padding = new(0);
        importBtn.ClipToBounds = false;
        importBtn.Content = importCircle;

        var floatingRow = new Grid
        {
            ColumnDefinitions = new("*,Auto"),
            ColumnSpacing = 10,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxWidth = 460,
            ClipToBounds = false,
            Margin = new Thickness(16, 0, 16, 0)
        };
        floatingRow.Children.Add(mainPill);
        Grid.SetColumn(importBtn, 1);
        floatingRow.Children.Add(importBtn);
        normalBottomBar = floatingRow;

        var host = new Grid { Height = 56, ClipToBounds = false };
        host.Children.Add(normalBottomBar);
        host.Children.Add(selectionBottomBar);
        bottomBar.Child = host;
    }

    private void RenderBottomBar()
    {
        EnsureBottomBars();
        var selecting = IsSelectionMode;
        normalBottomBar!.IsVisible = !selecting;
        selectionBottomBar!.IsVisible = selecting;

        if (selecting)
        {
            var context = LaunchContext(selection.ToArray());
            var enabled = SelectedCount > 0 && !context.IsExternalOffline;
            selWatermarkBtn!.IsEnabled = selCollageBtn!.IsEnabled = selColorBtn!.IsEnabled = selExportBtn!.IsEnabled = enabled;
            selMoreBtn!.IsEnabled = SelectedCount > 0;
            selMoreLabel!.Text = SelectedCount > 0 ? $"更多 {SelectedCount}" : "更多";
            AutomationProperties.SetName(selMoreBtn, $"功能抽屉拉手，已选 {SelectedCount} 张");
            Surface(selMorePill!, enabled ? "MobilePrimaryCtaBgBrush" : "MobileFillStrongBrush");
            return;
        }

        var albumAvailable = systemPhotos is not null && albumStore is not null;
        var albumsActive = albumAvailable && homeTab == HomeTab.Albums;
        var marketActive = homeTab == HomeTab.Market;
        var photosActive = !albumsActive && !marketActive;
        UpdateNavVisual(navPhotosPill!, navPhotosIcon!, navPhotosLabel!, photosActive,
            ref navPhotosBgSub, ref navPhotosIconSub, ref navPhotosLabelSub);
        UpdateNavVisual(navAlbumsPill!, navAlbumsIcon!, navAlbumsLabel!, albumsActive,
            ref navAlbumsBgSub, ref navAlbumsIconSub, ref navAlbumsLabelSub);
        UpdateNavVisual(navMarketPill!, navMarketIcon!, navMarketLabel!, marketActive,
            ref navMarketBgSub, ref navMarketIconSub, ref navMarketLabelSub);
        UpdateNavVisual(navSettingsPill!, navSettingsIcon!, navSettingsLabel!, false,
            ref navSettingsBgSub, ref navSettingsIconSub, ref navSettingsLabelSub);
    }

    private static (Button Button, Border Pill, PhosphorIcon Icon, TextBlock Label) CreateNavItem(
        string automationName, string label, string icon, Action click)
    {
        var (button, pill, glyph, caption, _) = CreateNavItem(automationName, label, icon, click, withBadge: false);
        return (button, pill, glyph, caption);
    }

    private static (Button Button, Border Pill, PhosphorIcon Icon, TextBlock Label, Border? Badge) CreateNavItem(
        string automationName, string label, string icon, Action click, bool withBadge)
    {
        var glyph = Icon(icon, 19);
        Token(glyph, TextElement.ForegroundProperty, "TextSecondaryBrush");
        Control visual = glyph;
        Border? badge = null;
        if (withBadge)
        {
            badge = new Border
            {
                Width = 7,
                Height = 7,
                CornerRadius = new(3.5),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -1, -3, 0),
                IsHitTestVisible = false,
                IsVisible = false
            };
            Token(badge, Border.BackgroundProperty, "DangerBrush");
            AutomationProperties.SetAutomationId(badge, "mobile-settings-update-badge");
            visual = new Grid
            {
                Width = 24,
                Height = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                ClipToBounds = false,
                Children = { glyph, badge }
            };
        }
        var caption = Text(label, 10.5, true);
        Token(caption, TextBlock.ForegroundProperty, "TextSecondaryBrush");
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        var stack = Column(2, visual, caption);
        stack.HorizontalAlignment = HorizontalAlignment.Center;
        stack.VerticalAlignment = VerticalAlignment.Center;
        var inner = new Border
        {
            Height = 48,
            CornerRadius = new(24),
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = stack
        };
        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.MinHeight = 48;
        button.Height = 48;
        button.MinWidth = 44;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new(0);
        button.Content = inner;
        return (button, inner, glyph, caption, badge);
    }

    private static void UpdateNavVisual(Border pill, PhosphorIcon glyph, TextBlock caption, bool activeTab,
        ref IDisposable? bgSub, ref IDisposable? iconSub, ref IDisposable? labelSub)
    {
        bgSub?.Dispose();
        bgSub = null;
        iconSub?.Dispose();
        iconSub = null;
        labelSub?.Dispose();
        labelSub = null;

        if (activeTab)
        {
            bgSub = pill.Bind(Border.BackgroundProperty, new global::Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("MobileDockActiveTabBrush"));
            iconSub = glyph.Bind(TextElement.ForegroundProperty, new global::Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("TextPrimaryBrush"));
            labelSub = caption.Bind(TextBlock.ForegroundProperty, new global::Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("TextPrimaryBrush"));
            caption.FontWeight = FontWeight.SemiBold;
        }
        else
        {
            pill.ClearValue(Border.BackgroundProperty);
            pill.Background = Brushes.Transparent;
            iconSub = glyph.Bind(TextElement.ForegroundProperty, new global::Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("TextSecondaryBrush"));
            labelSub = caption.Bind(TextBlock.ForegroundProperty, new global::Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("TextSecondaryBrush"));
            caption.FontWeight = FontWeight.SemiBold;
        }
    }

    private MobileSystemAlbumView EnsureAlbumView()
    {
        if (albumView is null)
        {
            albumView = new(this, systemPhotos!, albumStore!, albumCache!, imaging);
            albumView.Changed += () => { if (!disposed) RenderToolbar(); };
            albumView.ScrollOffsetChanged += _ => RefreshTopChromeGlass();
            albumView.ApplySafeArea(safe);
            albumHost.Content = albumView;
            UpdateHomeTopPadding();
        }
        return albumView;
    }

    private Control EnsureMarketView()
    {
        if (marketView is null)
        {
            marketView = templatesMarket!(this);
            ApplyMarketSafeArea();
            marketHost.Content = marketView;
        }
        return marketView;
    }

    private void ApplyMarketSafeArea()
    {
        if (marketView is null) return;
        var bottom = Math.Max(safe.Bottom, 12);
        if (marketView is IMobileSafeAreaAware aware)
            aware.ApplySafeArea(new Thickness(safe.Left, safe.Top, safe.Right, bottom));
        if (marketView is MobileTemplatesPage page)
            page.SetEmbeddedBottomPadding(82 + Math.Max(safe.Bottom, 18));
    }

    internal void ResetMarketPreviewCache()
    {
        if (!disposed && marketView is MobileTemplatesPage page) page.ResetPreviewCache();
    }

    private async Task EnterAlbumModeAsync()
    {
        if (systemPhotos is null || albumStore is null) { OpenSwitcher(); return; }
        if (IsSelectionMode) await ClearSelectionAsync();
        if (homeTab == HomeTab.Market && marketView is MobileTemplatesPage leavingMarket)
            leavingMarket.OnEmbeddedVisibilityChanged(false);
        homeTab = HomeTab.Albums;
        EnsureAlbumView().ApplySafeArea(safe);
        ApplyHomeMode();
        RenderToolbar();
        RenderBottomBar();
        UpdateHomeTopPadding();
        RefreshTopChromeGlass();
        await EnsureAlbumView().RefreshAsync();
    }

    private async Task EnterMarketModeAsync()
    {
        if (templatesMarket is null) return;
        if (IsSelectionMode) await ClearSelectionAsync();
        if (homeTab == HomeTab.Market)
        {
            if (marketView is MobileTemplatesPage current) current.OnEmbeddedVisibilityChanged(true);
            return;
        }
        EnsureMarketView();
        homeTab = HomeTab.Market;
        ApplyMarketSafeArea();
        ApplyHomeMode();
        RenderToolbar();
        RenderBottomBar();
        if (marketView is MobileTemplatesPage page) page.OnEmbeddedVisibilityChanged(true);
    }

    private void ExitToPhotosMode()
    {
        if (homeTab == HomeTab.Photos) return;
        if (homeTab == HomeTab.Market && marketView is MobileTemplatesPage leavingMarket)
            leavingMarket.OnEmbeddedVisibilityChanged(false);
        homeTab = HomeTab.Photos;
        ApplyHomeMode();
        RenderToolbar();
        RenderBottomBar();
        RenderBanner();
        RenderEmpty();
        UpdateHomeTopPadding();
        RefreshTopChromeGlass();
    }

    private void ExitAlbumMode() => ExitToPhotosMode();

    private void ApplyHomeMode()
    {
        var isPhotos = homeTab == HomeTab.Photos;
        var isAlbums = homeTab == HomeTab.Albums;
        var isMarket = homeTab == HomeTab.Market;
        photoScroll.IsVisible = isPhotos;
        albumHost.IsVisible = isAlbums;
        marketHost.IsVisible = isMarket;
        tabHost.IsVisible = isPhotos;
        toolbar.IsVisible = !isMarket;
        titlebarBackdrop.IsVisible = !isMarket;
        if (!isPhotos)
        {
            scrollHeaderStack.IsVisible = false;
            bannerHost.IsVisible = false;
            empty.IsVisible = false;
            status.IsVisible = false;
        }
        else
        {
            scrollHeaderStack.IsVisible = true;
            scrollHeaderStack.Opacity = 1;
            scrollHeaderStack.IsHitTestVisible = true;
        }
    }

    private static Button DockAction(string automationName, string label, string icon, Action click, bool enabled, bool accent = false)
    {
        var ink = accent ? AmberText : null;
        var glyph = Icon(icon, 20, ink);
        var caption = Text(label, 10.5, accent, ink);
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        var stack = Column(2.5, glyph, caption);
        stack.HorizontalAlignment = HorizontalAlignment.Center;
        stack.VerticalAlignment = VerticalAlignment.Center;
        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.MinHeight = 50;
        button.Padding = new(2, 2);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Content = stack;
        button.IsEnabled = enabled;
        return button;
    }

    private string[] switcherTags = [];
    private bool switcherRefreshQueued;

    private void RenderTabs()
    {
        switcherTags = MobilePhotoBrowserStateStore.GetAllTags(state);
        var orderedGalleries = galleries.OrderBy(gallery => gallery.ExternalVolume is not null).ToArray();
        var nextSig = string.Join('|', orderedGalleries.Select(g => $"{g.Id}:{g.Name}:{g.ExternalVolume is not null}:{(g.ExternalVolume is not null && IsOnline(g))}"))
            + "||" + string.Join('|', switcherTags);

        if (tabsSignature != nextSig)
        {
            tabsSignature = nextSig;
            var old = tabScroll.Offset;
            tabs.Children.Clear();
            tabEntries.Clear();
            foreach (var gallery in orderedGalleries)
                Add(gallery.Id, gallery.Name, gallery.ExternalVolume is null ? null : "hard-drives",
                    gallery.ExternalVolume is null ? null : IsOnline(gallery));
            Add(Favorites, "我的收藏", "heart", null);
            foreach (var tag in switcherTags) Add(TagPrefix + tag, tag, "tag", null);
            Dispatcher.UIThread.Post(() => { if (!disposed) tabScroll.Offset = old; }, DispatcherPriority.Loaded);
        }

        UpdateTabSelectionVisuals();

        if (leftDrawer.IsOpen) leftDrawer.UpdateContents(galleries, switcherTags, active);
        else if (!switcherRefreshQueued)
        {
            switcherRefreshQueued = true;
            Dispatcher.UIThread.Post(() =>
            {
                switcherRefreshQueued = false;
                if (!disposed && !leftDrawer.IsOpen) leftDrawer.UpdateContents(galleries, switcherTags, active);
            }, DispatcherPriority.Background);
        }

        void Add(string id, string label, string? icon, bool? connected)
        {
            var body = Row(5);
            body.VerticalAlignment = VerticalAlignment.Center;
            PhosphorIcon? glyph = null;
            if (icon is not null)
            {
                glyph = Icon(icon, 13);
                body.Children.Add(glyph);
            }
            var text = Text(label, 13, true);
            body.Children.Add(text);
            if (connected.HasValue) body.Children.Add(Dot(connected.Value));
            var button = MobileMotion.CapsuleButton(Button(label, () => _ = RunAsync(() => SwitchGalleryAsync(id))));
            button.MinHeight = 32;
            button.Height = 32;
            button.Padding = new(0);
            button.ClipToBounds = false;
            var capsule = FrostedSurface(
                body,
                new CornerRadius(16),
                tone: FrostedGlassTone.Button,
                shadow: FrostedShadowLevel.Button,
                liveBlur: false,
                padding: new Thickness(14, 0));
            capsule.Height = 32;
            button.Content = capsule;
            tabs.Children.Add(button);
            tabEntries.Add((id, button, capsule, text, glyph));
        }
    }

    private void UpdateTabSelectionVisuals()
    {
        var dark = ActualThemeVariant == global::Avalonia.Styling.ThemeVariant.Dark;
        foreach (var (id, button, capsule, text, glyph) in tabEntries)
        {
            var chosen = active == id;
            AutomationProperties.SetHelpText(button, chosen ? "当前图库" : "");
            if (GetFrostedBackdrop(capsule) is { } glass)
            {
                glass.Tone = chosen ? FrostedGlassTone.PrimaryCta : FrostedGlassTone.Button;
                glass.Shadow = chosen ? FrostedShadowLevel.Primary : FrostedShadowLevel.Button;
            }
            if (chosen)
            {
                var fg = dark ? MobileVisuals.Ink : Brushes.White;
                text.Foreground = fg;
                text.FontWeight = FontWeight.SemiBold;
                if (glyph is not null) TextElement.SetForeground(glyph, fg);
            }
            else
            {
                Token(text, TextBlock.ForegroundProperty, "TextSecondaryBrush");
                text.FontWeight = FontWeight.SemiBold;
                if (glyph is not null) Token(glyph, TextElement.ForegroundProperty, "TextSecondaryBrush");
            }
        }
    }

    private void RenderBanner()
    {
        if (homeTab != HomeTab.Photos) { bannerHost.IsVisible = false; return; }
        var detected = UndiscoveredVolumes().FirstOrDefault(volume => volume.IsOnline && !volume.IsAuthorized);
        if (CurrentGallery?.ExternalVolume is not null)
        {
            var rawCount = inventory.Count(entry => MobilePhotoExtensions.IsRawExtension(entry.DisplayName));
            Banner("hard-drives", $"外置存储只读 · {inventory.Length} 张（{(online ? "在线" : "离线")}）· RAW {rawCount}", "拷回本地",
                () => _ = RunAsync(OpenCopyAsync), StudioTheme.InfoSoft, StudioTheme.Info, online && inventory.Length > 0);
        }
        else if (detected is not null)
        {
            Banner("hard-drives", $"检测到外置存储“{detected.DisplayName}” · 点击授权读取", "授权",
                () => _ = RunAsync(() => ConnectExternalAsync(detected)), StudioTheme.WarningSoft, StudioTheme.Warning, true);
        }
        else bannerHost.IsVisible = false;
        UpdateHomeTopPadding();

        void Banner(string icon, string message, string command, Action action, IBrush brush, IBrush accent, bool enabled)
        {
            var label = Text(message, 12, bold: true);
            label.TextWrapping = TextWrapping.Wrap;
            var cta = PillButton(command, action, text: command, primary: true, capsuleHeight: 32);
            cta.IsEnabled = enabled;
            var row = new Grid { ColumnDefinitions = new("24,*,Auto"), ColumnSpacing = 8 };
            row.Children.Add(Icon(icon, 18, accent));
            Grid.SetColumn(label, 1); row.Children.Add(label);
            Grid.SetColumn(cta, 2); row.Children.Add(cta);
            banner.Background = brush;
            banner.Child = row;
            bannerHost.IsVisible = true;
        }
    }

    private void RenderEmpty()
    {
        if (homeTab != HomeTab.Photos) { empty.IsVisible = false; status.IsVisible = false; return; }
        empty.IsVisible = visibleEntries.Length == 0 && !isLoading && loadError is null;
        status.Text = loadError ?? (isLoading && visibleEntries.Length == 0 ? "正在读取图库…" : null);
        status.IsVisible = !string.IsNullOrEmpty(status.Text);
        if (!empty.IsVisible) return;
        var start = CurrentGallery is { ExternalVolume: null } && inventory.Length == 0 && filter == new MobileGalleryFilter();
        var emptyTitle = start ? "开始整理你的照片" : CurrentGallery?.ExternalVolume is not null && !online ? "外置存储已离线" : "没有符合条件的照片";
        var heroIcon = IconBadge(start ? "images-square" : CurrentGallery?.ExternalVolume is not null && !online ? "hard-drives" : "funnel",
            AmberSoft, AmberText, size: 60, iconSize: 28, radius: 18);
        var heading = Text(emptyTitle, 19, true);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        var body = Column(10, heroIcon, heading);
        if (start)
        {
            var detail = MutedText("支持绑定多个手机文件夹、快速导入照片，以及外置 SD 卡 / U 盘直读选片", 13.5);
            detail.TextWrapping = TextWrapping.Wrap;
            detail.TextAlignment = TextAlignment.Center;
            detail.LineHeight = 20;
            detail.Margin = new Thickness(0, 0, 0, 8);
            body.Children.Add(detail);
            body.Children.Add(EmptyButton("添加文件夹", "folder-plus", () => _ = RunAsync(() => AddFolderAsync(active)), true));
            body.Children.Add(EmptyButton("导入照片", "image", () => _ = RunAsync(() => ImportAsync(raw: false))));
            body.Children.Add(EmptyButton("读取外置存储", "hard-drives", () => _ = RunAsync(ConnectExternalAsync)));
        }
        else if (filter != new MobileGalleryFilter())
        {
            var detail = MutedText("试试放宽筛选条件，或切换到其他图库查看。", 13.5);
            detail.TextAlignment = TextAlignment.Center;
            body.Children.Add(detail);
            body.Children.Add(EmptyButton("调整筛选条件", "funnel", () => _ = RunAsync(OpenFiltersAsync), true));
        }
        body.HorizontalAlignment = HorizontalAlignment.Stretch;
        var card = Card(body, radius: 22, padding: new Thickness(24, 28), hairline: false);
        card.BoxShadow = AppleCardShadow;
        card.MaxWidth = 340;
        card.MinWidth = 280;
        empty.Margin = new(20);
        empty.Child = card;
    }

    private static Button EmptyButton(string title, string icon, Action run, bool primary = false)
    {
        var ic = Icon(icon, 18);
        var tb = Text(title, 15, primary);
        if (primary)
        {
            Token(ic, TextElement.ForegroundProperty, "MobilePrimaryCtaFgBrush");
            Token(tb, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
        }
        var inner = Row(6, ic, tb);
        inner.HorizontalAlignment = HorizontalAlignment.Center;
        var pill = FrostedSurface(
            inner,
            new CornerRadius(14),
            tone: primary ? FrostedGlassTone.PrimaryCta : FrostedGlassTone.Button,
            shadow: primary ? FrostedShadowLevel.Primary : FrostedShadowLevel.Button,
            liveBlur: false,
            padding: new Thickness(16, 0));
        pill.Height = 48;
        pill.HorizontalAlignment = HorizontalAlignment.Stretch;
        var button = MobileMotion.CapsuleButton(Button(title, run));
        button.Height = 48;
        button.MinHeight = 48;
        button.Padding = new(0);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.ClipToBounds = false;
        button.Content = pill;
        return button;
    }

    private void RefreshLayout()
    {
        var wide = Bounds.Width >= 720 || Bounds.Width >= 470 && Bounds.Width > Bounds.Height;
        var isList = state.GridColumns == 0;
        var minCols = wide ? 3 : 2;
        var maxCols = wide ? 8 : 6;
        var columns = isList ? 1 : Math.Clamp(state.GridColumns > 0 ? state.GridColumns : lastThumbnailColumns, minCols, maxCols);
        photos.IsListView = isList;
        if (!isList) photos.MobileColumns = columns;
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var edgePx = photos.MobileCellEdge * scale;
        photos.SetThumbnailPixels(isList || edgePx <= 170 ? 160 : edgePx <= 420 ? 320 : 480);
    }

    private void LaunchStudioFromDock(MobileStudioFeature feature, Control? button)
    {
        var items = selection.ToArray();
        var fallback = CaptureControlBounds(button);
        PendingLaunchOrigin = items.Length == 1 && CapturePhotoTileBounds(items[0].EntryId) is { } tile ? tile : fallback;
        PendingReturnOrigin = items.Length == 1
            ? () => CapturePhotoTileBounds(items[0].EntryId) ?? fallback
            : () => CaptureControlBounds(button) ?? fallback;
        _ = RunAsync(() => router.LaunchFeatureAsync(feature, LaunchContext(items), lifetime.Token));
    }

    internal Rect? CaptureControlBounds(Control? control)
    {
        if (control is null || !control.IsVisible || control.Bounds.Width <= 0 || control.Bounds.Height <= 0)
            return null;
        if (control.TranslatePoint(default, pageHost) is not { } origin) return null;
        return new Rect(origin, control.Bounds.Size);
    }

    internal NativePreviewBitmapCache.Lease? TryAcquireCachedThumbnail(MobilePhotoEntry entry) =>
        imaging.TryAcquireBestCachedThumbnail(entry);

    internal Task<NativePreviewBitmapCache.Lease?> GetFastCachedThumbnailAsync(MobilePhotoEntry entry, CancellationToken ct) =>
        imaging.GetFastCachedThumbnailAsync(entry, ct);

    internal Rect? CapturePhotoTileBounds(string entryId)
    {
        if (pages.Count == 0 && !albumMode && photos.TryGetTileViewportRect(entryId, out var tile)
            && photos.TranslatePoint(tile.TopLeft, pageHost) is { } topLeft)
            return new Rect(topLeft, tile.Size);
        if (CurrentPage is MobileSystemAlbumPhotosPage albumPage
            && albumPage.CaptureTileBounds(entryId) is { } albumTile)
            return albumTile;
        return null;
    }

    public void PushPage(Control page) => PushPage(page, origin: null, resolveReturnOrigin: null);

    public void PushPage(Control page, Rect? origin, Func<Rect?>? resolveReturnOrigin = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (pages.Contains(page) || ReferenceEquals(page, home)) throw new ArgumentException("页面已经在导航栈中。", nameof(page));
        var effectiveOrigin = origin ?? PendingLaunchOrigin;
        var effectiveReturn = resolveReturnOrigin ?? PendingReturnOrigin;
        PendingLaunchOrigin = null;
        PendingReturnOrigin = null;
        CloseRightDrawer(); leftDrawer.Close();
        pages.Add(page);
        if (effectiveOrigin is not null || effectiveReturn is not null)
            pageOrigins[page] = (effectiveOrigin, effectiveReturn);
        ShowPage(direction: 1, sharedOrigin: effectiveOrigin);
    }

    public async Task<bool> PopPageAsync()
    {
        if (disposed || popping || pages.Count == 0) return false;
        popping = true;
        try
        {
            var current = pages[^1];
            if (current is IMobileNavigationGuard guard && !await guard.CanLeaveAsync()) return false;
            if (disposed || !ReferenceEquals(current, CurrentPage)) return false;
            pages.RemoveAt(pages.Count - 1);
            Rect? returnOrigin = null;
            if (pageOrigins.Remove(current, out var info))
                returnOrigin = info.ReturnOriginResolver?.Invoke() ?? info.StaticOrigin;
            ShowPage(direction: -1, onOutgoingFinished: ReleasePage, sharedOrigin: returnOrigin);
            return true;
        }
        finally { popping = false; }
    }

    public bool TryHandleBack()
    {
        if (disposed) return false;
        if (this.GetVisualDescendants().OfType<NativeSelect>().LastOrDefault(select => select.IsDropDownOpen) is { } open)
        { open.IsDropDownOpen = false; return true; }
        if (Dialogs.TryHandleBack()) return true;
        if (drawerOpen) { CloseRightDrawer(); return true; }
        if (leftDrawer.IsOpen) { leftDrawer.Close(); RefreshInteraction(); return true; }
        if (pages.LastOrDefault() is MobileSettingsPage settingsPage && settingsPage.TryHandleNestedBack()) return true;
        if (pages.LastOrDefault() is MobileSystemAlbumPhotosPage albumPage && albumPage.IsSelectionMode)
        {
            albumPage.ClearSelection();
            return true;
        }
        if (SelectionBelongsToCurrentView && IsSelectionMode) { _ = RunAsync(ClearSelectionAsync); return true; }
        if (pages.Count == 0)
        {
            if (homeTab != HomeTab.Photos) { ExitToPhotosMode(); return true; }
            return false;
        }
        _ = RunAsync(async () => await PopPageAsync());
        return true;
    }

    private bool SelectionBelongsToCurrentView => pages.Count == 0 || CurrentPage is MobilePhotoViewerPage or MobileComparePage;

    private void ShowPage(int direction = 0, Action<Control>? onOutgoingFinished = null, Rect? sharedOrigin = null)
    {
        var padding = PreparePageSafeArea(CurrentPage);
        // Keep home attached underneath a 1-deep pushed page so returning doesn't drop cached
        // thumbnails or re-realise the grid/album overview.
        var retainUnderlay = direction > 0 && pages.Count == 1;
        pageHost.Show(CurrentPage, direction, padding, onOutgoingFinished, retainUnderlay, sharedOrigin);
        ApplyChromeSafeArea();
        ApplyAppearance();
        RefreshInteraction();
    }

    private void ApplyAppearance()
    {
        var immersive = !disposed && CurrentPage is MobileComparePage;
        appearance?.SetGalleryAppearance(immersive, ActualThemeVariant == global::Avalonia.Styling.ThemeVariant.Dark);
        if (!disposed && tabEntries.Count > 0) UpdateTabSelectionVisuals();
        if (!disposed && normalBottomBar is not null) RenderBottomBar();
    }

    internal void UpdateAppearance() => ApplyAppearance();

    public void ApplySafeArea(Thickness padding)
    {
        safe = MobileSafeArea.Normalize(padding);
        pageHost.SetActivePadding(PreparePageSafeArea(CurrentPage));
        ApplyChromeSafeArea();
    }

    private Thickness PreparePageSafeArea(Control page)
    {
        var bottom = Math.Max(safe.Bottom, 12);
        var normalized = new Thickness(safe.Left, safe.Top, safe.Right, bottom);
        if (ReferenceEquals(page, home))
        {
            toolbar.Padding = new Thickness(safe.Left, safe.Top, safe.Right, 0);
            tabHost.Padding = new Thickness(safe.Left, 0, safe.Right, 0);
            bannerHost.Padding = new Thickness(14 + safe.Left, 4, 14 + safe.Right, 8);
            bottomBar.Padding = new Thickness(safe.Left, 0, safe.Right, Math.Max(safe.Bottom, 18));
            photos.BottomPadding = 110 + Math.Max(0, safe.Bottom - 18);
            UpdateHomeTopPadding();
            return default;
        }
        if (page is IMobileSafeAreaAware aware)
        {
            aware.ApplySafeArea(normalized);
            return default;
        }
        return normalized;
    }

    private void ApplyChromeSafeArea()
    {
        var bottom = Math.Max(safe.Bottom, 12);
        var normalized = new Thickness(safe.Left, safe.Top, safe.Right, bottom);
        Dialogs.Margin = new(safe.Left, safe.Top, safe.Right, 0);
        Dialogs.BottomSafeArea = bottom;
        toast.Margin = new(16 + safe.Left, 0, 16 + safe.Right, bottom + (pages.Count == 0 ? 84 : 14));
        leftDrawer.ApplySafeArea(normalized);
        albumView?.ApplySafeArea(normalized);
        ApplyMarketSafeArea();
        ArrangeActionDrawerChrome();
    }

    private void ArrangeActionDrawerChrome()
    {
        var compact = IsCompactViewport;
        var bottom = Math.Max(safe.Bottom, 12);
        if (rightDrawer.Child is Grid { Children.Count: > 0 } grid && grid.Children[0] is Border grabber)
            grabber.IsVisible = compact;
        if (compact)
        {
            rightDrawer.HorizontalAlignment = HorizontalAlignment.Stretch;
            rightDrawer.VerticalAlignment = VerticalAlignment.Bottom;
            rightDrawer.Width = double.NaN;
            rightDrawer.MaxWidth = 600;
            rightDrawer.MaxHeight = Bounds.Height > 0 ? Math.Max(320, Bounds.Height * 0.82) : 640;
            rightDrawer.CornerRadius = new(26, 26, 0, 0);
            rightDrawer.BorderThickness = new(0);
            rightDrawer.Margin = new(safe.Left, safe.Top + 24, safe.Right, 0);
            rightDrawer.Padding = new(0, 0, 0, bottom);
            rightDrawer.BoxShadow = AppleSheetShadow;
        }
        else
        {
            rightDrawer.HorizontalAlignment = HorizontalAlignment.Right;
            rightDrawer.VerticalAlignment = VerticalAlignment.Stretch;
            rightDrawer.Width = 340;
            rightDrawer.MaxWidth = 360;
            rightDrawer.MaxHeight = double.PositiveInfinity;
            rightDrawer.CornerRadius = new(20, 0, 0, 20);
            rightDrawer.BorderThickness = new(0);
            rightDrawer.Margin = new(0, safe.Top + 12, safe.Right, bottom);
            rightDrawer.Padding = new(0);
            rightDrawer.BoxShadow = BoxShadows.Parse("-2 0 12 0 #1C000000");
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (disposed) return;
        DetachInsets();
        safeAreaSubscription = MobileSafeArea.Subscribe(TopLevel.GetTopLevel(this), ApplySafeArea);
        ApplyAppearance();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachInsets();
        base.OnDetachedFromVisualTree(e);
    }

    private void DetachInsets()
    {
        safeAreaSubscription?.Dispose();
        safeAreaSubscription = null;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (disposed) return;
        ArrangeActionDrawerChrome();
        leftDrawer.UpdateSize(Bounds.Width, Bounds.Height);
        RefreshLayout();
    }

    private void RefreshInteraction()
    {
        if (disposed) return;
        var blocked = drawerOpen || leftDrawer.IsOpen || Dialogs.Count > 0;
        pageHost.IsEnabled = !blocked;
        albumHost.IsEnabled = !blocked;
        marketHost.IsEnabled = !blocked;
        bottomBar.IsVisible = pages.Count == 0 && !drawerOpen;
        leftDrawer.IsEnabled = Dialogs.Count == 0 && !drawerOpen;
        rightLayer.IsEnabled = drawerOpen && Dialogs.Count == 0;
        rightLayer.IsHitTestVisible = drawerOpen;
    }

    internal void SetUpdateBadge(bool visible)
    {
        if (disposed) return;
        hasUpdateBadge = visible;
        if (navSettingsBadge is not null) navSettingsBadge.IsVisible = visible;
    }

    internal void OpenSettings()
    {
        if (disposed || management is null || CurrentPage is MobileSettingsPage) return;
        PushPage(management(this));
    }

    internal void ShowToast(string message, bool error = false)
    { if (!disposed) toast.Show(message, error); }

    internal void ShowToast(string message, bool error, string? actionLabel, Action? action,
        bool dismissible = false, TimeSpan? duration = null, bool clickBody = false)
    { if (!disposed) toast.Show(message, error, actionLabel, action, dismissible, duration, clickBody); }

    internal MobileDialog<T> ShowSheet<T>(Control content, bool bottom = true, Func<bool>? canDismiss = null, Func<bool>? handleBack = null)
    {
        return Dialogs.Show<T>(content, bottom, canDismiss,
            new(new(bottom ? 26 : 20, bottom ? 26 : 20, bottom ? 0 : 20, bottom ? 0 : 20), null, bottom ? 560 : 320), handleBack);
    }

    internal Task RunAsync(Func<Task> action)
    {
        if (disposed) return Task.CompletedTask;
        return work.Run(async () =>
        {
            try { await action(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Console.Error.WriteLine("移动图库操作失败 " + ex.GetType().Name); ShowToast("操作失败，请检查照片或存储访问权限后重试。", true); }
        });
    }

    private void ReleasePage(Control page)
    {
        if (page is IDisposable disposable) disposable.Dispose();
        if (page is not IMobileAsyncPage asyncPage) return;
        outgoingPages.RemoveAll(task => task.IsCompletedSuccessfully);
        outgoingPages.Add(asyncPage.PendingDisposal);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        DetachInsets(); systemBack?.Dispose(); storage.VolumesChanged -= OnVolumesChanged;
        navPhotosBgSub?.Dispose(); navAlbumsBgSub?.Dispose(); navMarketBgSub?.Dispose(); navSettingsBgSub?.Dispose();
        navPhotosIconSub?.Dispose(); navAlbumsIconSub?.Dispose(); navMarketIconSub?.Dispose(); navSettingsIconSub?.Dispose();
        navPhotosLabelSub?.Dispose(); navAlbumsLabelSub?.Dispose(); navMarketLabelSub?.Dispose(); navSettingsLabelSub?.Dispose();
        lifetime.Cancel(); loading?.Cancel(); indexing?.Cancel();
        photos.ClearThumbnails();
        photos.Present([], null, _ => null, null);
        albumView?.Dispose(); albumView = null;
        if (marketView is not null)
        {
            if (marketView is IMobileAsyncPage asyncMarket) outgoingPages.Add(asyncMarket.PendingDisposal);
            if (marketView is IDisposable disposableMarket) disposableMarket.Dispose();
            marketView = null;
        }
        actionDrawer.Dispose(); Dialogs.Dispose(); toast.Dispose(); pageHost.Clear();
        foreach (var page in pages.AsEnumerable().Reverse()) ReleasePage(page);
        pages.Clear(); ApplyAppearance();
        PendingDisposal = DrainAsync();
    }

    private async Task DrainAsync()
    {
        try { await Task.WhenAll(work.DrainAsync(), Task.WhenAll(outgoingPages)); }
        finally { imaging.Dispose(); lifetime.Dispose(); }
    }
}
