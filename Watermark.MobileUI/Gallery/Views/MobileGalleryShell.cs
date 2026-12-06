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
    private readonly Func<MobileGalleryShell, Control>? management;
    private readonly IMobileStudioRouter router;
    private readonly CancellationTokenSource lifetime = new();
    private readonly MobileTaskGroup work = new();
    private readonly IDisposable? systemBack;
    private readonly List<Control> pages = [];
    private readonly List<Task> outgoingPages = [];
    private readonly List<MobilePhotoEntry> selection = [];
    private readonly Dictionary<string, double> offsets = new(StringComparer.Ordinal);
    private readonly Grid home = new() { RowDefinitions = new("Auto,Auto,Auto,*,Auto") };
    private readonly Border pageHost = new();
    private readonly Border toolbar = new() { BorderThickness = new(0) };
    private readonly Border tabHost = new() { BorderThickness = new(0, 0, 0, 0.8) };
    private readonly Border bannerHost = new() { IsVisible = false };
    private readonly Border banner = new() { CornerRadius = new(14), Padding = new(12, 9) };
    private readonly Border bottomBar = new()
    {
        BorderThickness = new(0, 0.8, 0, 0),
        BoxShadow = BoxShadows.Parse("0 -2 14 -4 #14000000")
    };
    private readonly Border empty = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock status = MutedText("", 13);
    private readonly StackPanel tabs = Row(7);
    private readonly ScrollViewer tabScroll;
    private readonly ScrollViewer photoScroll;
    private readonly ItemsRepeater photos = new() { VerticalCacheLength = 1.5 };
    private readonly NativeToast toast = new();
    private readonly MobileGallerySwitcherDrawer leftDrawer;
    private readonly Border rightScrim = new() { Background = DrawerScrim, Opacity = 0 };
    private readonly Border rightDrawer = new() { ClipToBounds = true };
    private readonly Grid rightLayer = new() { IsVisible = false, ClipToBounds = true };
    private readonly TranslateTransform drawerTranslation = new();
    private readonly Transitions drawerSlide = new()
    {
        new DoubleTransition { Property = TranslateTransform.XProperty, Duration = MobileMotion.SheetEnter, Easing = MobileMotion.EaseOut },
        new DoubleTransition { Property = TranslateTransform.YProperty, Duration = MobileMotion.SheetEnter, Easing = MobileMotion.EaseOut }
    };
    private readonly MobileActionDrawer actionDrawer;
    private bool drawerOpen;
    private bool manualSelectionMode;
    private bool lastSelectionMode;
    private int drawerAnimation;
    private IPointer? drawerPointer;
    private Point drawerStart;
    private bool draggingDrawer;
    private MobilePhotoEntry? viewerDrawerEntry;
    private readonly HashSet<MobileGalleryTile> tiles = [];
    private MobileGalleryRecord[] galleries = [];
    private IReadOnlyList<MobileStorageVolume> volumes = [];
    private MobilePhotoBrowserStateRecord state = new(null, 3, nameof(PhotoSort.Added), false, nameof(PhotoGroup.None), [], []);
    private string active = "default";
    private MobileGalleryFilter filter = new();
    private PhotoListOptions ordering = new();
    private MobilePhotoEntry[] inventory = [];
    private GalleryCell[] cells = [];
    private readonly Dictionary<string, Watermark.Shared.Models.WMPhotoMetadata> metadata = [];
    private readonly HashSet<string> metadataRead = [];
    private CancellationTokenSource? loading, indexing;
    private IInsetsManager? insets;
    private Thickness safe;
    private bool isLoading, disposed, popping, online;
    private int operationCount, renderedColumns = -1;
    private string? loadError;
    private double cellEdge = 110;

    public MobileOverlayHost Dialogs { get; } = new();
    public ContentControl RightDrawerHost { get; } = new();
    public event Action? ActionDrawerOpenRequested;
    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public Control CurrentPage => pages.Count == 0 ? home : pages[^1];
    public bool IsSelectionMode => SelectedCount > 0 || manualSelectionMode;
    public int SelectedCount => selection.Count;
    public bool IsLeftDrawerOpen => leftDrawer.IsOpen;
    public bool IsRightDrawerOpen => drawerOpen;
    internal bool IsCompactViewport => Bounds.Width <= 0 || Bounds.Width < 720;
    internal IReadOnlyList<MobilePhotoEntry> StudioPhotoEntries => inventory;
    public IReadOnlyList<MobilePhotoEntry> VisibleEntries => cells.Select(cell => cell.Entry).ToArray();
    private MobileGalleryRecord? CurrentGallery => galleries.FirstOrDefault(gallery => gallery.Id == active);

    public MobileGalleryShell(MobileGalleryCatalog catalog, MobilePhotoBrowserStateStore preferences,
        IMobileGalleryStorageService storage, MobileThumbnailAndMetadataService imaging, MobileExternalCopyService copier,
        IWMSystemBackDispatcher? back = null, IWMHapticFeedback? haptic = null, IWMSystemAppearance? appearance = null,
        Func<MobileGalleryShell, Control>? management = null, IMobileStudioRouter? router = null)
    {
        this.catalog = catalog; this.preferences = preferences; this.storage = storage; this.imaging = imaging;
        this.copier = copier; this.haptic = haptic; this.appearance = appearance; this.management = management;
        this.router = router ?? new GalleryStudioRouter(() => this);
        TopLevel.SetAutoSafeAreaPadding(this, false);
        Token(this, BackgroundProperty, "WindowBackgroundBrush");
        Surface(toolbar);
        Surface(tabHost);
        BorderLine(tabHost);
        Surface(bottomBar, "SurfaceBrush");
        BorderLine(bottomBar);

        tabScroll = new()
        {
            Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        tabs.Margin = new Thickness(14, 2, 14, 10);
        tabHost.Child = tabScroll;
        bannerHost.Padding = new Thickness(14, 8, 14, 2);
        bannerHost.Child = banner;

        photoScroll = Scroll(photos);
        photos.Margin = new(2, 2, 2, 16);
        photoScroll.SizeChanged += (_, _) => RefreshLayout();
        photos.ItemTemplate = new FuncDataTemplate<GalleryCell>((_, _) => new MobileGalleryTile(this), supportsRecycling: true);
        photos.ElementPrepared += (_, e) =>
        {
            if (e.Element is MobileGalleryTile tile && e.Index >= 0 && e.Index < cells.Length)
            {
                tiles.Add(tile);
                tile.Prepare(cells[e.Index], renderedColumns == 0);
            }
        };
        photos.ElementClearing += (_, e) =>
        {
            if (e.Element is MobileGalleryTile tile) { tiles.Remove(tile); tile.Clear(); }
        };
        photos.ElementIndexChanged += (_, e) =>
        {
            if (e.Element is MobileGalleryTile tile && e.NewIndex >= 0 && e.NewIndex < cells.Length)
                tile.Prepare(cells[e.NewIndex], renderedColumns == 0);
        };
        var galleryBody = new Grid { Children = { photoScroll, empty, status } };
        status.HorizontalAlignment = HorizontalAlignment.Center;
        status.VerticalAlignment = VerticalAlignment.Center;
        status.IsVisible = false;
        home.Children.Add(toolbar);
        At(home, tabHost, 1); At(home, bannerHost, 2); At(home, galleryBody, 3); At(home, bottomBar, 4);

        leftDrawer = new(this);
        rightScrim.PointerPressed += (_, _) => CloseRightDrawer();
        rightDrawer.Background = StudioTheme.CardSurface;
        Surface(rightDrawer, "WindowBackgroundBrush");
        BorderLine(rightDrawer);
        rightDrawer.RenderTransform = drawerTranslation;
        actionDrawer = new(imaging, this.router, CloseRightDrawer, action => _ = RunAsync(action), lifetime.Token);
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
        pageHost.Child = home;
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

    private void RenderToolbar()
    {
        if (IsSelectionMode)
        {
            var cancel = MobileMotion.ChromeButton(Button("取消多选", () => _ = RunAsync(ClearSelectionAsync), text: "取消", ink: AppleBlue));
            cancel.Padding = new Thickness(10, 0);
            cancel.CornerRadius = new(10);
            var count = Text(SelectedCount > 0 ? $"已选 {SelectedCount} 张" : "选择照片", 17, true);
            count.HorizontalAlignment = HorizontalAlignment.Center;
            var all = cells.Length > 0 && cells.All(cell => SelectionIndex(cell.Entry) > 0);
            var select = MobileMotion.ChromeButton(Button(all ? "取消全选" : "全选", () => _ = RunAsync(ToggleAllAsync),
                text: all ? "取消全选" : "全选", ink: AppleBlue));
            select.Padding = new Thickness(10, 0);
            select.CornerRadius = new(10);
            var bar = Bar(cancel, count, select, 50);
            bar.Margin = new Thickness(8, 2, 8, 0);
            toolbar.Child = bar;
        }
        else
        {
            var label = CurrentGallery?.Name ?? (active == Favorites ? "我的收藏" :
                active.StartsWith(TagPrefix, StringComparison.Ordinal) ? active[TagPrefix.Length..] : "我的图库");
            var switcher = MobileMotion.ChromeButton(Button("切换图库", OpenSwitcher));
            switcher.HorizontalAlignment = HorizontalAlignment.Left;
            switcher.HorizontalContentAlignment = HorizontalAlignment.Left;
            switcher.CornerRadius = new(12);
            switcher.Padding = new Thickness(6, 4, 8, 4);
            var titleRow = Row(6);
            var nameText = Text(label, 22, true);
            nameText.FontWeight = FontWeight.Bold;
            nameText.MaxWidth = 185;
            titleRow.Children.Add(nameText);
            if (CurrentGallery?.ExternalVolume is not null)
                titleRow.Children.Add(Dot(online));
            var caret = Icon("caret-down", 13);
            Token(caret, TextElement.ForegroundProperty, "TextMutedBrush");
            titleRow.Children.Add(caret);
            var countText = cells.Length > 0
                ? (filter != new MobileGalleryFilter() ? $"{cells.Length} / {inventory.Length} 张 · 已筛选" : $"{cells.Length} 张")
                : (isLoading ? "读取中…" : "空图库");
            var subtitle = MutedText(countText, 12);
            var titleStack = Column(1, titleRow, subtitle);
            titleStack.VerticalAlignment = VerticalAlignment.Center;
            switcher.Content = titleStack;

            var selectBtn = PillButton("多选照片", EnterSelectionMode, text: "选择", surfaceKey: "SurfaceMutedBrush", capsuleHeight: 32);
            selectBtn.IsVisible = cells.Length > 0;
            if (selectBtn.Content is Border selectPill) selectPill.Padding = new Thickness(13, 0);

            var filterActive = filter != new MobileGalleryFilter();
            var filters = ChromeCircleButton("筛选与排序", "funnel", () => _ = RunAsync(OpenFiltersAsync), active: filterActive);
            var filterSlot = new Grid { Children = { filters } };
            if (filterActive)
                filterSlot.Children.Add(new Border
                {
                    Width = 7, Height = 7, CornerRadius = new(4), Background = AppleBlue,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new(0, 6, 6, 0), IsHitTestVisible = false
                });
            var grid = ChromeCircleButton("视图切换",
                state.GridColumns switch { 3 => "grid-four", 4 => "squares-four", _ => "rows" },
                () => _ = RunAsync(CycleLayoutAsync));
            var tools = Row(2, selectBtn, filterSlot, grid);
            var normal = new Grid { Height = 54, ColumnDefinitions = new("*,Auto"), Margin = new(10, 2, 10, 0), Children = { switcher } };
            Grid.SetColumn(tools, 1); normal.Children.Add(tools);
            toolbar.Child = normal;
        }

        var selectingNow = IsSelectionMode;
        var modeSwitched = selectingNow != lastSelectionMode;
        lastSelectionMode = selectingNow;
        RenderBottomBar(animate: modeSwitched);
        if (modeSwitched && toolbar.Child is Control barContent)
            MobileMotion.AnimateEnter(barContent, offsetY: selectingNow ? -6 : 6, startOpacity: 0.4, duration: MobileMotion.Fast);
        RefreshInteraction();
    }

    private void EnterSelectionMode()
    {
        if (disposed || IsSelectionMode) return;
        manualSelectionMode = true;
        RenderToolbar();
        foreach (var tile in tiles) tile.RefreshNotes();
    }

    private void RenderBottomBar(bool animate = false)
    {
        if (IsSelectionMode)
        {
            var context = LaunchContext(selection.ToArray());
            var enabled = SelectedCount > 0 && !context.IsExternalOffline;
            var dock = new Grid { ColumnDefinitions = new("*,*,*,*,Auto"), ColumnSpacing = 4, Margin = new(10, 3, 12, 2), MaxWidth = 560 };
            var watermark = DockAction("加水印", "加水印", "frame-corners", () => _ = RunAsync(() => router.LaunchFeatureAsync(MobileStudioFeature.Watermark, context, lifetime.Token)), enabled);
            var collage = DockAction("拼图", "拼图", "squares-four", () => _ = RunAsync(() => router.LaunchFeatureAsync(MobileStudioFeature.Collage, context, lifetime.Token)), enabled);
            var color = DockAction("调色", "调色", "sliders-horizontal", () => _ = RunAsync(() => router.LaunchFeatureAsync(MobileStudioFeature.ColorGrade, context, lifetime.Token)), enabled);
            var export = DockAction("直接导出", "导出", "export", () => _ = RunAsync(() => router.LaunchDirectExportAsync(context, lifetime.Token)), enabled, accent: true);
            var moreLabel = Text(SelectedCount > 0 ? $"更多 {SelectedCount}" : "更多", 13.5, true, Brushes.White);
            var morePill = new Border
            {
                Height = 38, MinWidth = 88, CornerRadius = new(19),
                Background = enabled ? AppleBlue : MobileVisuals.Brush("#408E8E93"),
                BoxShadow = enabled ? ApplePrimaryShadow : default,
                Padding = new(14, 0),
                Child = Row(5, Icon("dots-three", 18, Brushes.White), moreLabel)
            };
            ((StackPanel)morePill.Child!).HorizontalAlignment = HorizontalAlignment.Center;
            var more = MobileMotion.CapsuleButton(Button($"功能抽屉拉手，已选 {SelectedCount} 张", OpenActionDrawer));
            more.Padding = new(0);
            more.IsEnabled = SelectedCount > 0;
            more.HorizontalAlignment = HorizontalAlignment.Stretch;
            more.Content = morePill;

            var items = new Control[] { watermark, collage, color, export, more };
            for (var i = 0; i < items.Length; i++)
            {
                Grid.SetColumn(items[i], i);
                dock.Children.Add(items[i]);
            }
            bottomBar.Child = dock;
            if (animate) MobileMotion.AnimateEnter(dock, offsetY: 14, startOpacity: 0.25, duration: MobileMotion.Fast);
            return;
        }

        var nav = new Grid { ColumnDefinitions = new("*,*,1.18*,*"), ColumnSpacing = 4, Margin = new(10, 3, 10, 2), MaxWidth = 560 };
        var galleryTab = NavItem("当前图库", "图库", "images-square", () => photoScroll.Offset = new Vector(0, 0), activeTab: true);
        var albumsTab = NavItem("图库列表", "相册", "folders", OpenSwitcher, activeTab: false);

        var importPill = new Border
        {
            Height = 38, MinWidth = 96, CornerRadius = new(19), Background = AppleBlue,
            BoxShadow = ApplePrimaryShadow, Padding = new(16, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = Row(5, Icon("plus", 17, Brushes.White), Text("导入", 14, true, Brushes.White))
        };
        ((StackPanel)importPill.Child!).HorizontalAlignment = HorizontalAlignment.Center;
        var importBtn = MobileMotion.CapsuleButton(Button("导入照片与文件夹", ShowImport));
        importBtn.Padding = new(0);
        importBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        importBtn.Content = importPill;

        var manageTab = NavItem("管理与设置", "管理", "sliders-horizontal", () =>
        {
            if (management is not null) PushPage(management(this));
        }, activeTab: false);
        manageTab.IsEnabled = management is not null;

        var navItems = new Control[] { galleryTab, albumsTab, importBtn, manageTab };
        for (var i = 0; i < navItems.Length; i++)
        {
            Grid.SetColumn(navItems[i], i);
            nav.Children.Add(navItems[i]);
        }
        bottomBar.Child = nav;
        if (animate) MobileMotion.AnimateEnter(nav, offsetY: 12, startOpacity: 0.3, duration: MobileMotion.Fast);
    }

    private static Button NavItem(string automationName, string label, string icon, Action click, bool activeTab)
    {
        var glyph = Icon(icon, 22, activeTab ? AppleBlue : null);
        if (!activeTab) Token(glyph, TextElement.ForegroundProperty, "TextMutedBrush");
        var caption = Text(label, 10.5, activeTab, activeTab ? AppleBlue : null);
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        if (!activeTab) Token(caption, TextBlock.ForegroundProperty, "TextMutedBrush");
        var stack = Column(3, glyph, caption);
        stack.HorizontalAlignment = HorizontalAlignment.Center;
        stack.VerticalAlignment = VerticalAlignment.Center;
        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.MinHeight = 50;
        button.Padding = new(4, 2);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Content = stack;
        return button;
    }

    private static Button DockAction(string automationName, string label, string icon, Action click, bool enabled, bool accent = false)
    {
        var ink = accent ? AppleBlue : null;
        var glyph = Icon(icon, 21, ink);
        var caption = Text(label, 10.5, accent, ink);
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        var stack = Column(3, glyph, caption);
        stack.HorizontalAlignment = HorizontalAlignment.Center;
        stack.VerticalAlignment = VerticalAlignment.Center;
        var button = MobileMotion.CapsuleButton(Button(automationName, click));
        button.MinHeight = 50;
        button.Padding = new(4, 2);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Content = stack;
        button.IsEnabled = enabled;
        return button;
    }

    private void RenderTabs()
    {
        var old = tabScroll.Offset;
        tabs.Children.Clear();
        foreach (var gallery in galleries.OrderBy(gallery => gallery.ExternalVolume is not null))
            Add(gallery.Id, gallery.Name, gallery.ExternalVolume is null ? null : "hard-drives",
                gallery.ExternalVolume is null ? null : IsOnline(gallery));
        Add(Favorites, "我的收藏", "heart", null);
        foreach (var tag in MobilePhotoBrowserStateStore.GetAllTags(state)) Add(TagPrefix + tag, tag, "tag", null);
        Dispatcher.UIThread.Post(() => { if (!disposed) tabScroll.Offset = old; }, DispatcherPriority.Loaded);

        void Add(string id, string label, string? icon, bool? connected)
        {
            var chosen = active == id;
            var body = Row(5);
            if (icon is not null)
            {
                var glyph = Icon(icon, 13.5, chosen ? Brushes.White : null);
                if (!chosen) Token(glyph, TextElement.ForegroundProperty, "TextSecondaryBrush");
                body.Children.Add(glyph);
            }
            var text = Text(label, 13, chosen, chosen ? Brushes.White : null);
            if (!chosen) Token(text, TextBlock.ForegroundProperty, "TextSecondaryBrush");
            body.Children.Add(text);
            if (connected.HasValue) body.Children.Add(Dot(connected.Value));
            var button = MobileMotion.CapsuleButton(Button(label, () => _ = RunAsync(() => SwitchGalleryAsync(id))));
            button.MinHeight = 36;
            button.Height = 36;
            button.Padding = new(0);
            if (chosen) AutomationProperties.SetHelpText(button, "当前图库");
            var capsule = new Border
            {
                Height = 31, CornerRadius = new(15.5), Child = body, Padding = new(13, 0),
                BorderThickness = new(0)
            };
            if (chosen)
            {
                capsule.Background = ResolveResource(this, "MobilePillActiveBgBrush", MobileVisuals.Ink);
                if (ActualThemeVariant == global::Avalonia.Styling.ThemeVariant.Dark)
                {
                    text.Foreground = MobileVisuals.Ink;
                    if (body.Children[0] is PhosphorIcon p) TextElement.SetForeground(p, MobileVisuals.Ink);
                }
            }
            else
            {
                Surface(capsule, "SurfaceMutedBrush");
            }
            button.Content = capsule;
            tabs.Children.Add(button);
        }
    }

    private void RenderBanner()
    {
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
        empty.IsVisible = cells.Length == 0 && !isLoading && loadError is null;
        status.Text = loadError ?? (isLoading && cells.Length == 0 ? "正在读取图库…" : null);
        status.IsVisible = !string.IsNullOrEmpty(status.Text);
        if (!empty.IsVisible) return;
        var start = CurrentGallery is { ExternalVolume: null } && inventory.Length == 0 && filter == new MobileGalleryFilter();
        var emptyTitle = start ? "开始整理你的照片" : CurrentGallery?.ExternalVolume is not null && !online ? "外置存储已离线" : "没有符合条件的照片";
        var heroIcon = AppleIconTile(start ? "images-square" : CurrentGallery?.ExternalVolume is not null && !online ? "hard-drives" : "funnel",
            start ? AppleBlue : AppleOrange, size: 60, iconSize: 28, radius: 16);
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
        var button = MobileMotion.SurfaceButton(Button(title, run, icon, title, primary));
        button.Height = 48;
        button.Padding = new(16, 0);
        button.CornerRadius = new(13);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (!primary)
        {
            Token(button, TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
            button.BorderThickness = new(0);
        }
        return button;
    }

    private void RefreshLayout()
    {
        var wide = Bounds.Width >= 720 || Bounds.Width >= 470 && Bounds.Width > Bounds.Height;
        var columns = state.GridColumns == 0 ? 0 : state.GridColumns + (wide ? 2 : 0);
        var spacing = columns == 0 ? 10.0 : 2.5;
        photos.Margin = columns == 0 ? new Thickness(14, 10, 14, 18) : new Thickness(2.5, 2.5, 2.5, 18);
        var width = Math.Max(0, photoScroll.Bounds.Width - photos.Margin.Left - photos.Margin.Right - 1);
        var edge = columns <= 0 ? 80 : Math.Max(44, (width - spacing * (columns - 1)) / columns);
        if (columns == renderedColumns && Math.Abs(edge - cellEdge) < 1) return;
        var modeChanged = renderedColumns != columns;
        renderedColumns = columns;
        cellEdge = edge;
        if (columns == 0)
        {
            if (modeChanged) photos.Layout = new StackLayout { Spacing = spacing };
        }
        else
        {
            photos.Layout = new UniformGridLayout
            {
                MinColumnSpacing = spacing, MinRowSpacing = spacing, MinItemWidth = edge, MinItemHeight = edge,
                MaximumRowsOrColumns = columns, Orientation = Orientation.Horizontal
            };
        }
        if (modeChanged)
            foreach (var tile in tiles.ToArray()) tile.UpdateMode(columns == 0);
    }

    public void PushPage(Control page)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (pages.Contains(page) || ReferenceEquals(page, home)) throw new ArgumentException("页面已经在导航栈中。", nameof(page));
        CloseRightDrawer(); leftDrawer.Close();
        pages.Add(page);
        ShowPage(direction: 1);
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
            ShowPage(direction: -1);
            ReleasePage(current);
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
        if (pages.LastOrDefault() is MobileManagementHubPage hub && hub.TryHandleNestedBack()) return true;
        if (SelectionBelongsToCurrentView && IsSelectionMode) { _ = RunAsync(ClearSelectionAsync); return true; }
        if (pages.Count == 0) return false;
        _ = RunAsync(async () => await PopPageAsync());
        return true;
    }

    private bool SelectionBelongsToCurrentView => pages.Count == 0 || CurrentPage is MobilePhotoViewerPage or MobileComparePage;

    private void ShowPage(int direction = 0)
    {
        pageHost.Child = CurrentPage;
        ApplySafeArea(safe);
        ApplyAppearance();
        RefreshInteraction();
        if (direction > 0)
        {
            if (CurrentPage is MobilePhotoViewerPage or MobileComparePage)
                MobileMotion.AnimateZoomEnter(CurrentPage, startScale: 0.93, startOpacity: 0, duration: MobileMotion.Standard);
            else
                MobileMotion.AnimateEnter(CurrentPage, offsetX: 72, startOpacity: 0.25, duration: MobileMotion.PageEnter);
        }
        else if (direction < 0)
        {
            MobileMotion.AnimateEnter(CurrentPage, offsetX: -32, startOpacity: 0.72, duration: MobileMotion.PagePop);
        }
    }

    private void ApplyAppearance()
    {
        var immersive = !disposed && (CurrentPage is MobilePhotoViewerPage or MobileComparePage ||
            CurrentPage is MobileManagementHubPage { IsEditing: true });
        appearance?.SetGalleryAppearance(immersive, ActualThemeVariant == global::Avalonia.Styling.ThemeVariant.Dark);
    }

    internal void UpdateAppearance() => ApplyAppearance();

    public void ApplySafeArea(Thickness padding)
    {
        safe = MobileSafeArea.Normalize(padding);
        var bottom = Math.Max(safe.Bottom, 12);
        var normalized = new Thickness(safe.Left, safe.Top, safe.Right, bottom);
        if (ReferenceEquals(CurrentPage, home))
        {
            pageHost.Padding = default;
            toolbar.Padding = new Thickness(safe.Left, safe.Top, safe.Right, 0);
            tabHost.Padding = new Thickness(safe.Left, 0, safe.Right, 0);
            bannerHost.Padding = new Thickness(12 + safe.Left, 8, 12 + safe.Right, 2);
            bottomBar.Padding = new Thickness(safe.Left, 6, safe.Right, Math.Max(safe.Bottom, 8));
        }
        else if (CurrentPage is IMobileSafeAreaAware aware)
        {
            pageHost.Padding = default;
            aware.ApplySafeArea(normalized);
        }
        else pageHost.Padding = normalized;

        Dialogs.Margin = new(safe.Left, safe.Top, safe.Right, 0);
        Dialogs.BottomSafeArea = bottom;
        toast.Margin = new(16 + safe.Left, 0, 16 + safe.Right, bottom + (pages.Count == 0 ? 74 : 14));
        leftDrawer.ApplySafeArea(normalized);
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
            rightDrawer.BorderThickness = new(0, 0.8, 0, 0);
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
            rightDrawer.BorderThickness = new(1, 0, 0, 0);
            rightDrawer.Margin = new(0, safe.Top + 12, safe.Right, bottom);
            rightDrawer.Padding = new(0);
            rightDrawer.BoxShadow = BoxShadows.Parse("-6 0 22 -6 #36000000");
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (disposed || TopLevel.GetTopLevel(this)?.InsetsManager is not { } manager) return;
        insets = manager;
        manager.DisplayEdgeToEdgePreference = true;
        manager.SafeAreaChanged += OnSafeAreaChanged;
        ApplySafeArea(manager.SafeAreaPadding);
        ApplyAppearance();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachInsets();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnSafeAreaChanged(object? sender, SafeAreaChangedArgs e) => ApplySafeArea(e.SafeAreaPadding);
    private void DetachInsets()
    {
        if (insets is not null) insets.SafeAreaChanged -= OnSafeAreaChanged;
        insets = null;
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
        bottomBar.IsVisible = pages.Count == 0 && !drawerOpen;
        leftDrawer.IsEnabled = Dialogs.Count == 0 && !drawerOpen;
        rightLayer.IsEnabled = drawerOpen && Dialogs.Count == 0;
        rightLayer.IsHitTestVisible = drawerOpen;
    }

    internal void ShowToast(string message, bool error = false)
    { if (!disposed) toast.Show(message, error); }

    internal MobileDialog<T> ShowSheet<T>(Control content, bool bottom = true, Func<bool>? canDismiss = null, Func<bool>? handleBack = null)
    {
        var key = bottom ? "MobileGroupedSheetBrush" : "SurfaceElevatedBrush";
        var fallback = bottom ? ResolveResource(this, "WindowBackgroundBrush", MobileVisuals.Page) : StudioTheme.CardSurface;
        var brush = ResolveResource(this, key, fallback);
        return Dialogs.Show<T>(content, bottom, canDismiss,
            new(new(bottom ? 26 : 20, bottom ? 26 : 20, bottom ? 0 : 20, bottom ? 0 : 20), brush, bottom ? 560 : 320), handleBack);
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
        lifetime.Cancel(); loading?.Cancel(); indexing?.Cancel();
        foreach (var tile in tiles.ToArray()) tile.Clear();
        tiles.Clear(); photos.ItemsSource = null;
        actionDrawer.Dispose(); Dialogs.Dispose(); toast.Dispose(); pageHost.Child = null;
        foreach (var page in pages.AsEnumerable().Reverse()) ReleasePage(page);
        pages.Clear(); ApplyAppearance();
        PendingDisposal = DrainAsync();
    }

    private async Task DrainAsync()
    {
        try { await Task.WhenAll(work.DrainAsync(), Task.WhenAll(outgoingPages)); }
        finally { imaging.Dispose(); lifetime.Dispose(); }
    }

    internal sealed record GalleryCell(MobilePhotoEntry Entry, string? GroupHeading);
}
