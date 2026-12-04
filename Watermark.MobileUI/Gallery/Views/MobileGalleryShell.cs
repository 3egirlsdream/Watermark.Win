using Avalonia;
using Avalonia.Automation;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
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
    private readonly CancellationTokenSource lifetime = new();
    private readonly MobileTaskGroup work = new();
    private readonly IDisposable? systemBack;
    private readonly List<Control> pages = [];
    private readonly List<Task> outgoingPages = [];
    private readonly List<MobilePhotoEntry> selection = [];
    private readonly Dictionary<string, double> offsets = new(StringComparer.Ordinal);
    private readonly Grid home = new() { RowDefinitions = new("52,40,Auto,*,Auto") };
    private readonly Border pageHost = new();
    private readonly Border toolbar = new();
    private readonly Border banner = new();
    private readonly Border empty = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock status = Text("", 13);
    private readonly StackPanel tabs = Row(5);
    private readonly ScrollViewer tabScroll;
    private readonly ScrollViewer photoScroll;
    private readonly ItemsRepeater photos = new() { VerticalCacheLength = 0.75 };
    private readonly NativeToast toast = new();
    private readonly Button handle;
    private readonly MobileGallerySwitcherDrawer leftDrawer;
    private readonly Border rightDrawer = new() { HorizontalAlignment = HorizontalAlignment.Right, CornerRadius = new(16, 0, 0, 16) };
    private readonly Grid rightLayer = new() { IsVisible = false, ClipToBounds = true };
    private readonly TranslateTransform drawerTranslation = new();
    private readonly Transitions drawerSlide = new()
    {
        new DoubleTransition { Property = TranslateTransform.XProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new CubicEaseOut() }
    };
    private readonly MobileActionDrawer actionDrawer;
    private bool drawerOpen;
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
    public int SelectedCount => selection.Count;
    public bool IsLeftDrawerOpen => leftDrawer.IsVisible;
    public bool IsRightDrawerOpen => drawerOpen;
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
        TopLevel.SetAutoSafeAreaPadding(this, false);
        Token(this, BackgroundProperty, "WindowBackgroundBrush");
        Surface(toolbar);
        tabScroll = new() { Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        tabs.Margin = new Thickness(6, 0);
        photoScroll = Scroll(photos);
        photoScroll.Padding = new(3, 0);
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
        status.IsVisible = false;
        home.Children.Add(toolbar);
        At(home, tabScroll, 1); At(home, banner, 2); At(home, galleryBody, 3);
        handle = Button("功能抽屉拉手", OpenActionDrawer);
        handle.Width = 44;
        handle.Height = 76;
        handle.HorizontalAlignment = HorizontalAlignment.Right;
        handle.VerticalAlignment = VerticalAlignment.Center;
        handle.IsVisible = false;
        leftDrawer = new(this);
        handle.HorizontalContentAlignment = HorizontalAlignment.Right;
        var scrim = new Border { Background = DrawerScrim };
        scrim.PointerPressed += (_, _) => CloseRightDrawer();
        rightDrawer.Background = StudioTheme.CardSurface;
        Surface(rightDrawer, "SurfaceElevatedBrush");
        rightDrawer.BorderThickness = new(1, 0, 0, 0);
        rightDrawer.BorderBrush = StudioTheme.Border;
        Token(rightDrawer, Border.BorderBrushProperty, "WorkspaceDividerBrush");
        rightDrawer.BoxShadow = BoxShadows.Parse("-6 0 18 -6 #36000000");
        rightDrawer.RenderTransform = drawerTranslation;
        actionDrawer = new(imaging, router ?? new GalleryStudioRouter(() => this), CloseRightDrawer, action => _ = RunAsync(action), lifetime.Token);
        RightDrawerHost.Content = actionDrawer;
        rightDrawer.Child = RightDrawerHost;
        WireDrawerGesture();
        rightLayer.Children.Add(scrim); rightLayer.Children.Add(rightDrawer);
        var root = new Grid { Children = { pageHost, handle, leftDrawer, rightLayer, Dialogs, toast } };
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
        RenderToolbar();
        RenderEmpty();
        PendingLoad = RunAsync(InitializeAsync);
    }

    private static void At(Grid grid, Control child, int row)
    { Grid.SetRow(child, row); grid.Children.Add(child); }

    private void RenderToolbar()
    {
        if (SelectedCount > 0)
        {
            var cancel = Button("取消多选", () => _ = RunAsync(ClearSelectionAsync), text: "取消");
            var count = Text($"已选 {SelectedCount} 张", 15, true);
            count.Margin = new Thickness(4, 0, 0, 0);
            var all = cells.Length > 0 && cells.All(cell => SelectionIndex(cell.Entry) > 0);
            var select = Button(all ? "取消全选" : "全选", () => _ = RunAsync(ToggleAllAsync));
            var actions = Button($"功能 ({SelectedCount})", OpenActionDrawer, primary: true);
            // The capsule is 36dp high within a 44dp touch surface.
            actions.Background = Brushes.Transparent;
            actions.Padding = new(0);
            actions.Content = new Border
            {
                Height = 36, CornerRadius = new(18), Background = StudioTheme.Accent, Padding = new(12, 0),
                Child = Text($"功能 ({SelectedCount})", 13, true, Brushes.White)
            };
            toolbar.Child = Bar(cancel, count, Row(2, select, actions), 52);
        }
        else
        {
            var label = CurrentGallery?.Name ?? (active == Favorites ? "我的收藏" :
                active.StartsWith(TagPrefix, StringComparison.Ordinal) ? active[TagPrefix.Length..] : "我的图库");
            var switcher = Button("切换图库", OpenSwitcher);
            switcher.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            switcher.Margin = new Thickness(5, 0, 0, 0);
            var title = new Grid { ColumnDefinitions = new("20,*,Auto,14"), ColumnSpacing = 5 };
            title.Children.Add(Icon("list", 18));
            var name = Text(label, 14, true); Grid.SetColumn(name, 1); title.Children.Add(name);
            if (CurrentGallery?.ExternalVolume is not null)
            {
                var dot = Dot(online); Grid.SetColumn(dot, 2); title.Children.Add(dot);
            }
            var caret = Icon("caret-down", 12); Grid.SetColumn(caret, 3); title.Children.Add(caret);
            switcher.Content = new Border { Child = title, CornerRadius = new(18), Padding = new(7, 0), Height = 34 };
            Surface((Border)switcher.Content, "SurfaceMutedBrush");
            var filters = Button("筛选与排序", () => _ = RunAsync(OpenFiltersAsync), "funnel");
            var filterSlot = new Grid { Children = { filters } };
            if (filter != new MobileGalleryFilter())
                filterSlot.Children.Add(new Border
                {
                    Width = 6, Height = 6, CornerRadius = new(3), Background = StudioTheme.Accent,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new(0, 8, 8, 0), IsHitTestVisible = false
                });
            var grid = Button("视图切换", () => _ = RunAsync(CycleLayoutAsync),
                state.GridColumns switch { 3 => "grid-four", 4 => "squares-four", _ => "rows" });
            var manage = Button("管理与设置", () =>
            {
                if (management is not null) PushPage(management(this));
            }, "gear-six");
            manage.IsEnabled = management is not null;
            var tools = Row(0, Button("导入照片与文件夹", ShowImport, "plus"), filterSlot, grid, manage);
            var normal = new Grid { Height = 52, ColumnDefinitions = new("*,Auto"), Children = { switcher } };
            Grid.SetColumn(tools, 1); normal.Children.Add(tools);
            toolbar.Child = normal;
        }

        var labelOnHandle = Text($"功能\n{SelectedCount}", 11, true, Brushes.White);
        labelOnHandle.TextAlignment = TextAlignment.Center;
        handle.Padding = new(0);
        handle.Content = new Border
        {
            Width = 32, Height = 76, HorizontalAlignment = HorizontalAlignment.Right,
            CornerRadius = new(12, 0, 0, 12), Background = StudioTheme.Accent, Child = labelOnHandle
        };
        handle.Background = Brushes.Transparent;
        AutomationProperties.SetName(handle, $"功能抽屉拉手，已选 {SelectedCount} 张");
        RefreshInteraction();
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
            var ink = chosen ? Brushes.White : null;
            var body = Row(5);
            if (icon is not null) body.Children.Add(Icon(icon, 14, ink));
            body.Children.Add(Text(label, 12, chosen, ink));
            if (connected.HasValue) body.Children.Add(Dot(connected.Value));
            var button = Button(label, () => _ = RunAsync(() => SwitchGalleryAsync(id)));
            button.Margin = new(0, -2);
            if (chosen) AutomationProperties.SetHelpText(button, "当前图库");
            var capsule = new Border { Height = 30, CornerRadius = new(15), Child = body, Padding = new(10, 0) };
            if (chosen) capsule.Background = StudioTheme.Accent;
            else Surface(capsule);
            button.Padding = new(0);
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
            Banner($"外置存储只读 · {inventory.Length} 张（{(online ? "在线" : "离线")}）· RAW {rawCount}", "拷回本地",
                () => _ = RunAsync(OpenCopyAsync), StudioTheme.InfoSoft, online && inventory.Length > 0);
        }
        else if (detected is not null)
        {
            Banner($"检测到外置存储“{detected.DisplayName}” · 点击授权读取", "授权",
                () => _ = RunAsync(() => ConnectExternalAsync(detected)), StudioTheme.WarningSoft, true);
        }
        else banner.IsVisible = false;

        void Banner(string message, string command, Action action, IBrush brush, bool enabled)
        {
            var label = Text(message, 12); label.Margin = new(8, 0, 0, 0);
            var button = Button(command, action, primary: true); button.IsEnabled = enabled; button.Margin = new(0, -2, 4, -2);
            var row = new Grid { ColumnDefinitions = new("*,Auto"), Children = { label } };
            Grid.SetColumn(button, 1); row.Children.Add(button);
            banner.Height = 40; banner.Background = brush; banner.Child = row; banner.IsVisible = true;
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
        var body = Column(10, Icon("images-square", 44), Text(emptyTitle, 18, true));
        if (start)
        {
            var detail = Text("支持多文件夹、单独导入与外置 SD 卡/U 盘直读", 12);
            detail.TextWrapping = TextWrapping.Wrap; detail.TextAlignment = TextAlignment.Center;
            body.Children.Add(detail);
            body.Children.Add(EmptyButton("添加文件夹", "folder-plus", () => _ = RunAsync(() => AddFolderAsync(active)), true));
            body.Children.Add(EmptyButton("导入照片", "image", () => _ = RunAsync(() => ImportAsync(raw: false))));
            body.Children.Add(EmptyButton("读取外置存储", "hard-drives", () => _ = RunAsync(ConnectExternalAsync)));
        }
        body.HorizontalAlignment = HorizontalAlignment.Center;
        empty.Margin = new(18);
        empty.Child = body;
    }

    private static Button EmptyButton(string title, string icon, Action run, bool primary = false)
    {
        var button = Button(title, run, icon, title, primary);
        button.Height = 46; button.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (!primary) Token(button, TemplatedControl.BackgroundProperty, "SurfaceBrush");
        return button;
    }

    private void RefreshLayout()
    {
        var wide = Bounds.Width >= 720 || Bounds.Width >= 470 && Bounds.Width > Bounds.Height;
        var columns = state.GridColumns == 0 ? 0 : state.GridColumns + (wide ? 2 : 0);
        var width = Math.Max(0, photoScroll.Bounds.Width - photoScroll.Padding.Left - photoScroll.Padding.Right - 1);
        var edge = columns <= 0 ? 76 : Math.Max(44, (width - 3 * (columns - 1)) / columns);
        if (columns == renderedColumns && Math.Abs(edge - cellEdge) < 1) return;
        var modeChanged = renderedColumns != columns;
        renderedColumns = columns;
        cellEdge = edge;
        if (columns == 0)
        {
            if (modeChanged) photos.Layout = new StackLayout { Spacing = 3 };
        }
        else
        {
            photos.Layout = new UniformGridLayout
            {
                MinColumnSpacing = 3, MinRowSpacing = 3, MinItemWidth = edge, MinItemHeight = edge,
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
        ShowPage();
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
            ShowPage();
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
        if (leftDrawer.IsVisible) { leftDrawer.Close(); RefreshInteraction(); return true; }
        if (pages.LastOrDefault() is MobileManagementHubPage hub && hub.TryHandleNestedBack()) return true;
        if (SelectionBelongsToCurrentView && SelectedCount > 0) { _ = RunAsync(ClearSelectionAsync); return true; }
        if (pages.Count == 0) return false;
        _ = RunAsync(async () => await PopPageAsync());
        return true;
    }

    private bool SelectionBelongsToCurrentView => pages.Count == 0 || CurrentPage is MobilePhotoViewerPage or MobileComparePage;

    private void ShowPage()
    {
        pageHost.Child = CurrentPage;
        ApplySafeArea(safe);
        ApplyAppearance();
        RefreshInteraction();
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
        if (CurrentPage is IMobileSafeAreaAware aware)
        {
            pageHost.Padding = new(0);
            aware.ApplySafeArea(normalized);
        }
        else pageHost.Padding = normalized;
        Dialogs.Margin = new(safe.Left, safe.Top, safe.Right, 0);
        Dialogs.BottomSafeArea = bottom;
        toast.Margin = new(16 + safe.Left, 0, 16 + safe.Right, bottom + 12);
        leftDrawer.ApplySafeArea(normalized);
        rightDrawer.Margin = new(0, safe.Top + 12, safe.Right, bottom);
        handle.Margin = new(0, 70, safe.Right, 0);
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
        rightDrawer.Width = Bounds.Width >= 720 ? 320 : Math.Min(304, Bounds.Width * 0.78);
        leftDrawer.UpdateWidth(Bounds.Width);
        RefreshLayout();
    }

    private void RefreshInteraction()
    {
        if (disposed) return;
        var blocked = drawerOpen || leftDrawer.IsVisible || Dialogs.Count > 0;
        pageHost.IsEnabled = !blocked;
        handle.IsVisible = pages.Count == 0 && SelectedCount > 0 && !blocked;
        leftDrawer.IsEnabled = Dialogs.Count == 0 && !drawerOpen;
        rightLayer.IsEnabled = drawerOpen && Dialogs.Count == 0;
        rightLayer.IsHitTestVisible = drawerOpen;
    }

    internal void ShowToast(string message, bool error = false)
    { if (!disposed) toast.Show(message, error); }

    internal MobileDialog<T> ShowSheet<T>(Control content, bool bottom = true, Func<bool>? canDismiss = null, Func<bool>? handleBack = null)
    {
        var brush = this.TryFindResource("SurfaceElevatedBrush", out var value) && value is IBrush found ? found : StudioTheme.CardSurface;
        return Dialogs.Show<T>(content, bottom, canDismiss, new(new(16, 16, bottom ? 0 : 16, bottom ? 0 : 16), brush), handleBack);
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
