using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Runtime.CompilerServices;
using Watermark.Avalonia.Controls;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

public enum MobileTemplateTab { Local, Market, Favorites }

internal interface IMobileTemplateHost
{
    MobileOverlayHost Dialogs { get; }
    IMobileStudioHost StudioHost { get; }
    double ViewportHeight { get; }
    bool IsCurrentPage(Control page);
    void ShowToast(string message, bool error = false, string? actionLabel = null, Action? action = null);
    bool Push(Control page, bool handlesBottomSafeArea = false);
    Task<bool> BackAsync();
}

internal sealed class NavigatorTemplateHost(MobilePageNavigator navigator) : IMobileTemplateHost
{
    public MobileOverlayHost Dialogs => navigator.Dialogs;
    public IMobileStudioHost StudioHost { get; } = new NavigatorStudioHost(navigator);
    public double ViewportHeight => navigator.Bounds.Height;
    public bool IsCurrentPage(Control page) => ReferenceEquals(navigator.CurrentPage, page);
    public void ShowToast(string message, bool error = false, string? actionLabel = null, Action? action = null) =>
        navigator.ShowToast(message, error, actionLabel, action);
    public bool Push(Control page, bool handlesBottomSafeArea = false) =>
        navigator.Push(page, handlesBottomSafeArea: handlesBottomSafeArea);
    public Task<bool> BackAsync() => navigator.BackAsync();
}

internal sealed class GalleryTemplateHost(Gallery.MobileGalleryShell gallery) : IMobileTemplateHost
{
    public MobileOverlayHost Dialogs => gallery.Dialogs;
    public IMobileStudioHost StudioHost { get; } = new GalleryStudioHost(gallery);
    public double ViewportHeight => gallery.Bounds.Height;
    public bool IsCurrentPage(Control page) =>
        gallery.IsOnHomePage && gallery.IsMarketMode && !gallery.IsLeftDrawerOpen && !gallery.IsRightDrawerOpen;
    public void ShowToast(string message, bool error = false, string? actionLabel = null, Action? action = null) =>
        gallery.ShowToast(message, error, actionLabel, action);
    public bool Push(Control page, bool handlesBottomSafeArea = false)
    {
        gallery.PushPage(page);
        return true;
    }
    public Task<bool> BackAsync() => gallery.PopPageAsync();
}

/// <summary>The retained mobile templates root. Uses single-component virtualized drawing via MobileTemplateFastList while reusing all existing library, market and rendering services.</summary>
public sealed partial class MobileTemplatesPage : UserControl, IMobileNavigationGuard, IMobileSafeAreaAware, IMobileAsyncPage, IMobileTransitionAware
{
    private readonly WMNativeTemplateLibraryHost library;
    private readonly IWMTemplateMarketplaceService market;
    private readonly WMNativeWorkspaceHost workspace;
    private readonly IWMPosterAssetLibrary assets;
    private readonly IWMPhotoPicker picker;
    private readonly IMobileTemplateHost shell;
    private readonly bool embedded;
    private readonly Func<WMCanvas, IReadOnlyList<IWMPhotoImportSource>, CancellationToken, Task> useTemplate;
    private readonly Func<string, Stream?> openAssetPreview;
    private readonly IWMHapticFeedback? haptic;
    private readonly IWMSystemBackDispatcher? back;
    private readonly WMTemplateMarketFeedStore feeds;
    private readonly NativeMarketImageCache remoteImages;
    private readonly NativePreviewBitmapCache localImages = new();
    private readonly Dictionary<string, NativePreviewBitmapCache.Lease> localLeases = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource lifetime = new();
    private readonly HashSet<Task> operations = [];
    private readonly Grid root = new() { RowDefinitions = new("Auto,Auto,Auto,*"), RowSpacing = 0 };
    private readonly Grid heading = new() { ColumnDefinitions = new("38,*,38"), ColumnSpacing = 10, MinHeight = 40 };
    private readonly Button backButton;
    private readonly TextBox search = new()
    {
        FontSize = 14,
        MinHeight = 36,
        BorderThickness = new(0),
        Background = Brushes.Transparent,
        Padding = new(0),
        VerticalContentAlignment = VerticalAlignment.Center,
        Classes = { "mobile-search" }
    };
    private readonly Button headerAction, clearSearch, more;
    private readonly UniformGrid tabs = new() { Columns = 3 };
    private readonly StackPanel categories = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly ScrollViewer categoryScroll;
    private readonly Dictionary<MobileTemplateTab, Button> tabButtons = [];
    private readonly Dictionary<WMTemplateMarketCategory, Button> categoryButtons = [];
    private readonly MobileTemplateFastList list = new();
    private readonly ScrollViewer scroll;
    private readonly StackPanel statePanel = new() { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly TextBlock stateText = new() { FontSize = 13.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 280 };
    private readonly List<WMZipedTemplate> favorites = [];
    private readonly HashSet<string> favoriteIds = new(StringComparer.OrdinalIgnoreCase);
    private sealed class FeaturedSelection { public string? Id; }
    private readonly ConditionalWeakTable<WMTemplateMarketFeedState, FeaturedSelection> featured = new();
    private WMTemplateMarketFeedState? active;
    private CancellationTokenSource? context, debounce;
    private MobileDialog<bool>? detail;
    private WMTemplateList? selectedLocal;
    private WMZipedTemplate? selectedCloud;
    private Action? closeOwned;
    private string localSearch = "", favoriteSearch = "";
    private string? favoriteError, undoToken;
    private bool loadingLocal, favoritesLoaded, loadingFavorites, acting, disposed, syncingSearch, resizeQueued, imagesQueued, restoringMarket, initialActivationStarted;
    private double embeddedBottomPadding;
    private long contextVersion, cardVersion, accountVersion;
    private Thickness safeArea;
    private List<string> lastVisibleRemoteUrls = [];

    public MobileTemplateTab Tab { get; private set; }
    public bool IsBusy => acting;
    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public Task PendingAction { get; private set; } = Task.CompletedTask;
    public Task PendingDisposal { get; private set; } = Task.CompletedTask;
    public event Action? LoginRequested;
    public event Action<string, bool>? Notice;
    internal MobileTemplateFastList CardList => list;
    private bool IsCurrent => !disposed && shell.IsCurrentPage(this);
    private sealed record ImageSlot(Control Owner, Image Image, string Url, bool Local, string? TemplateId = null) { public bool Requested; public long RequestVersion; }

    public MobileTemplatesPage(WMNativeTemplateLibraryHost library, IWMTemplateMarketplaceService market, WMNativeWorkspaceHost workspace,
        IWMPosterAssetLibrary assets, IWMPhotoPicker picker, MobilePageNavigator shell, Func<WMCanvas, IReadOnlyList<IWMPhotoImportSource>, CancellationToken, Task> useTemplate,
        IWMHapticFeedback? haptic = null, IWMSystemBackDispatcher? back = null, Func<string, Stream?>? openAssetPreview = null,
        Func<string, CancellationToken, Task<Bitmap?>>? marketImageLoader = null, WMTemplateMarketFeedStore? feedStore = null)
        : this(library, market, workspace, assets, picker, new NavigatorTemplateHost(shell), useTemplate, haptic, back, openAssetPreview, marketImageLoader, feedStore, MobileTemplateTab.Local, embedded: false)
    {
    }

    internal MobileTemplatesPage(WMNativeTemplateLibraryHost library, IWMTemplateMarketplaceService market, WMNativeWorkspaceHost workspace,
        IWMPosterAssetLibrary assets, IWMPhotoPicker picker, IMobileTemplateHost shell, Func<WMCanvas, IReadOnlyList<IWMPhotoImportSource>, CancellationToken, Task> useTemplate,
        IWMHapticFeedback? haptic = null, IWMSystemBackDispatcher? back = null, Func<string, Stream?>? openAssetPreview = null,
        Func<string, CancellationToken, Task<Bitmap?>>? marketImageLoader = null, WMTemplateMarketFeedStore? feedStore = null,
        MobileTemplateTab initialTab = MobileTemplateTab.Local, bool embedded = false)
    {
        this.library = library; this.market = market; this.workspace = workspace; this.assets = assets; this.picker = picker; this.shell = shell; this.embedded = embedded; this.useTemplate = useTemplate;
        this.haptic = haptic; this.back = back; this.openAssetPreview = openAssetPreview ?? workspace.Surfaces.OpenRead; feeds = feedStore ?? new(); remoteImages = new(marketImageLoader);
        Tab = Enum.IsDefined(initialTab) ? initialTab : MobileTemplateTab.Local;
        TopLevel.SetAutoSafeAreaPadding(this, false);
        MobileVisuals.BindToken(this, BackgroundProperty, "WindowBackgroundBrush");
        MobileVisuals.BindToken(root, Panel.BackgroundProperty, "WindowBackgroundBrush");

        var backCircle = Gallery.MobileGalleryUi.FrostedSurface(
            MobileVisuals.Icon("caret-left", 19),
            new CornerRadius(19),
            Watermark.Avalonia.Controls.FrostedGlassTone.Button,
            Watermark.Avalonia.Controls.FrostedShadowLevel.Button,
            liveBlur: false,
            blurSigma: 14);
        backCircle.Width = 38;
        backCircle.Height = 38;
        backButton = MobileMotion.CapsuleButton(MobileVisuals.Button("返回上一页", backCircle));
        backButton.Width = backButton.Height = backButton.MinHeight = 40;
        backButton.Padding = new(0);
        backButton.ClipToBounds = false;
        backButton.VerticalAlignment = VerticalAlignment.Center;
        backButton.Click += async (_, _) => await shell.BackAsync();
        if (!embedded) heading.Children.Add(backButton);

        var query = new Grid { ColumnDefinitions = new("24,*,32"), ColumnSpacing = 4 };
        query.Children.Add(MobileVisuals.Icon("magnifying-glass", 16, MobileVisuals.Muted));
        Grid.SetColumn(search, 1); query.Children.Add(search);
        clearSearch = IconButton("清除搜索", "x-circle", 32);
        clearSearch.Click += (_, _) => search.Text = "";
        Grid.SetColumn(clearSearch, 2); query.Children.Add(clearSearch);
        var searchFrame = new Border { Child = query, BorderThickness = new(0), CornerRadius = new(19), Padding = new(12, 0, 4, 0), MinHeight = 38 };
        if (embedded)
        {
            MobileVisuals.BindToken(searchFrame, Border.BackgroundProperty, "SurfaceBrush");
            searchFrame.BoxShadow = Gallery.MobileGalleryUi.AppleCardShadow;
        }
        else
        {
            MobileVisuals.BindToken(searchFrame, Border.BackgroundProperty, "SurfaceMutedBrush");
        }

        headerAction = IconButton("新建模板", "plus", 38);
        headerAction.Classes.Remove("tool"); headerAction.Classes.Add("color-action");
        headerAction.CornerRadius = new(19);
        headerAction.Click += (_, _) => { if (Tab == MobileTemplateTab.Local) PendingAction = CreateTemplateAsync(); else PendingLoad = RefreshAsync(); };

        if (embedded)
        {
            var titleText = MobileVisuals.Text("模板市场", 20, weight: FontWeight.Bold);
            titleText.VerticalAlignment = VerticalAlignment.Center;
            var titleRow = new Grid { ColumnDefinitions = new("*,38"), Height = 44, Margin = new(0, 0, 0, 6) };
            titleRow.Children.Add(titleText);
            Grid.SetColumn(headerAction, 1);
            titleRow.Children.Add(headerAction);
            var embeddedHead = new StackPanel { Spacing = 0, Children = { titleRow, searchFrame } };
            root.Children.Add(embeddedHead);
        }
        else
        {
            Grid.SetColumn(searchFrame, 1); heading.Children.Add(searchFrame);
            Grid.SetColumn(headerAction, 2); heading.Children.Add(headerAction);
            root.Children.Add(heading);
        }

        foreach (var (tab, label) in new[] { (MobileTemplateTab.Local, "我的"), (MobileTemplateTab.Market, "市场"), (MobileTemplateTab.Favorites, "收藏") })
        {
            var button = TextButton("模板来源 " + label, label);
            MobileMotion.SurfaceButton(button);
            button.MinHeight = 32; button.FontSize = 13.5; button.CornerRadius = new(10);
            button.Click += (_, _) => PendingLoad = SelectTabAsync(tab);
            tabs.Children.Add(button);
            tabButtons[tab] = button;
        }
        var tabFrame = new Border { Child = tabs, Padding = new(3), CornerRadius = new(13), Margin = new(0, 12, 0, 0) };
        MobileVisuals.BindToken(tabFrame, Border.BackgroundProperty, "MobileSegmentedTrackBrush");
        Grid.SetRow(tabFrame, 1); root.Children.Add(tabFrame);

        foreach (var (category, label) in new[] { (WMTemplateMarketCategory.Recommended, "推荐"), (WMTemplateMarketCategory.Popular, "热门"), (WMTemplateMarketCategory.Latest, "最新"), (WMTemplateMarketCategory.Collage, "拼图") })
        {
            var button = TextButton("市场分类 " + label, label);
            MobileMotion.SurfaceButton(button);
            button.MinHeight = 32; button.MinWidth = 58; button.Padding = new(15, 0); button.CornerRadius = new(16); button.BorderThickness = new(0);
            button.Click += (_, _) => PendingLoad = ActivateMarketAsync(category, feeds.Search);
            categories.Children.Add(button);
            categoryButtons[category] = button;
        }
        categoryScroll = new ScrollViewer
        {
            Content = categories,
            Margin = new(0, 10, 0, 2),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetRow(categoryScroll, 2); root.Children.Add(categoryScroll);

        more = TextButton("继续浏览市场模板", "继续浏览");
        MobileMotion.SurfaceButton(more);
        more.MinHeight = 40; more.Height = 40; more.CornerRadius = new(20);
        MobileVisuals.BindToken(more, TemplatedControl.BackgroundProperty, "SurfaceBrush");
        more.Click += (_, _) => PendingLoad = LoadMoreAsync();
        more.IsVisible = false;

        list.CanLoadImages = () => !disposed && IsCurrent && !(Tab == MobileTemplateTab.Market && restoringMarket);
        list.LoadLocalBitmap = LoadLocalCardBitmapAsync;
        list.LoadRemoteBitmap = LoadRemoteCardBitmapAsync;
        list.VisibleRemoteUrlsChanged = urls => { lastVisibleRemoteUrls = urls.ToList(); SyncRemoteVisibleUrls(); };
        list.CardActivated += OnCardActivated;
        list.SetFooter(more);

        scroll = MobileScrollPhysics.Attach(new ScrollViewer
        {
            Content = list,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
        });
        MobileVisuals.BindToken(stateText, TextBlock.ForegroundProperty, "TextMutedBrush");
        statePanel.Children.Add(stateText);
        var bodyHost = new Grid { Margin = new(0, 12, 0, 0), Children = { scroll, statePanel } };
        Grid.SetRow(bodyHost, 3); root.Children.Add(bodyHost);
        Content = root;

        search.TextChanged += (_, _) => SearchChanged();
        AutomationProperties.SetName(search, "搜索模板名称");
        AutomationProperties.SetAutomationId(scroll, "mobile-template-scroll");
        // ScrollChanged is deferred and can belong to the previous tab; record the live offset synchronously.
        scroll.PropertyChanged += (_, e) =>
        {
            if (e.Property == ScrollViewer.OffsetProperty && !restoringMarket && Tab == MobileTemplateTab.Market && active is not null && context is { IsCancellationRequested: false })
                active.ScrollTop = scroll.Offset.Y;
        };
        scroll.ScrollChanged += (_, e) =>
        {
            if (!restoringMarket && e.OffsetDelta.Y > 0 && Tab == MobileTemplateTab.Market && scroll.Extent.Height - scroll.Offset.Y - scroll.Viewport.Height < 640)
                PendingLoad = LoadMoreAsync();
        };
        library.Library.Changed += LibraryChanged;
        SizeChanged += (_, _) => Resize();
        AttachedToVisualTree += (_, _) =>
        {
            Resize();
            if (embedded && shell.IsCurrentPage(this))
                OnEmbeddedVisibilityChanged(true);
            else if (!MobileMotion.ShouldAnimatePages)
                OnPageTransitionSettled();
        };
        DetachedFromVisualTree += (_, _) => Deactivate();
        RefreshChrome();
        Resize();
    }

    public void OnPageTransitionSettled()
    {
        if (disposed || !this.IsAttachedToVisualTree()) return;
        initialActivationStarted = true;
        PendingLoad = ActivateCurrentAsync();
    }

    internal void SetEmbeddedBottomPadding(double padding)
    {
        embeddedBottomPadding = Math.Max(0, padding);
        list.BottomPadding = embeddedBottomPadding;
        Resize();
    }

    internal void OnEmbeddedVisibilityChanged(bool visible)
    {
        if (disposed || !embedded) return;
        if (!visible) return;
        if (!initialActivationStarted)
        {
            initialActivationStarted = true;
            PendingLoad = ActivateCurrentAsync();
            return;
        }
        QueueVisibleImages();
    }

    private static Button IconButton(string name, string icon, double size)
    {
        var button = MobileVisuals.Button(name, MobileVisuals.Icon(icon, 19));
        button.Width = button.MinHeight = button.Height = size;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        return button;
    }

    private static Button TextButton(string name, string text)
    {
        var button = MobileVisuals.Button(name, MobileVisuals.Text(text, 13));
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        return button;
    }

    private void ShowNotice(string message, bool error = false, string? actionLabel = null, Action? action = null)
    {
        if (disposed) return;
        shell.ShowToast(message, error, actionLabel, action);
        Notice?.Invoke(message, error);
    }

    private void Track(Task task) { operations.Add(task); _ = ObserveAsync(task); }
    private async Task ObserveAsync(Task task) { try { await task; } catch { } finally { operations.Remove(task); } }
    private Task RunTracked(Func<Task> action) { var task = action(); Track(task); return task; }
    private void LibraryChanged() => Dispatcher.UIThread.Post(() => { if (!disposed && Tab == MobileTemplateTab.Local) BuildCards(); });
    private Task ActivateCurrentAsync() => Tab switch { MobileTemplateTab.Local => ReloadLocalAsync(), MobileTemplateTab.Market => ActivateMarketAsync(feeds.SelectedCategory, feeds.Search), _ => LoadFavoritesAsync() };

    public Task SelectTabAsync(MobileTemplateTab tab) => RunTracked(async () =>
    {
        if (disposed || acting || Tab == tab || !Enum.IsDefined(tab)) return;
        if (!restoringMarket && Tab == MobileTemplateTab.Market && active is not null) active.ScrollTop = scroll.Offset.Y;
        CloseDetails(); CancelContext(); active = null; Tab = tab;
        syncingSearch = true;
        search.Text = tab switch { MobileTemplateTab.Local => localSearch, MobileTemplateTab.Market => feeds.Search, _ => favoriteSearch };
        syncingSearch = false;
        scroll.Offset = new();
        haptic?.Perform();
        RefreshChrome();
        await ActivateCurrentAsync();
    });

    public Task RefreshAsync() => RunTracked(async () =>
    {
        if (disposed || acting) return;
        if (Tab == MobileTemplateTab.Local) await ReloadLocalAsync(true);
        else if (Tab == MobileTemplateTab.Market) await ActivateMarketAsync(feeds.SelectedCategory, feeds.Search, true);
        else await LoadFavoritesAsync(true);
    });

    public Task ReloadLocalAsync(bool force = false) => RunTracked(async () =>
    {
        if (disposed) return;
        loadingLocal = true; BuildCards();
        try { await library.Library.GetOrRefreshAsync(force, lifetime.Token); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ShowNotice(ex.Message, true); }
        finally { loadingLocal = false; if (!disposed) BuildCards(); }
    });

    private void RefreshChrome()
    {
        if (disposed) return;
        foreach (var (tab, button) in tabButtons)
        {
            button.IsEnabled = !acting;
            Gallery.MobileGalleryUi.StyleSegment(button, tab == Tab);
        }
        categoryScroll.IsVisible = Tab == MobileTemplateTab.Market;
        foreach (var (category, button) in categoryButtons)
        {
            button.IsEnabled = !acting;
            if (category == feeds.SelectedCategory)
            {
                MobileVisuals.BindToken(button, TemplatedControl.BackgroundProperty, "MobilePrimaryCtaBgBrush");
                if (button.Content is TextBlock tb)
                {
                    tb.FontWeight = FontWeight.SemiBold;
                    MobileVisuals.BindToken(tb, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
                }
            }
            else
            {
                MobileVisuals.BindToken(button, TemplatedControl.BackgroundProperty, "SurfaceBrush");
                if (button.Content is TextBlock tb)
                {
                    tb.FontWeight = FontWeight.Normal;
                    MobileVisuals.BindToken(tb, TextBlock.ForegroundProperty, "TextSecondaryBrush");
                }
            }
        }
        headerAction.IsVisible = Tab != MobileTemplateTab.Favorites;
        headerAction.IsEnabled = !acting && (Tab != MobileTemplateTab.Market || active?.IsLoading != true);
        if (Tab == MobileTemplateTab.Local)
        {
            headerAction.Content = MobileVisuals.Icon("plus", 19, Brushes.White);
            headerAction.Background = MobileVisuals.CtaDark;
        }
        else
        {
            var refreshIcon = MobileVisuals.Icon("arrows-clockwise", 18);
            headerAction.Content = refreshIcon;
            MobileVisuals.BindToken(headerAction, TemplatedControl.BackgroundProperty, "SurfaceBrush");
        }
        if (!embedded)
        {
            heading.ColumnDefinitions = new(Tab == MobileTemplateTab.Favorites ? "Auto,*" : "Auto,*,38");
            heading.ColumnSpacing = Tab == MobileTemplateTab.Favorites ? 14 : 10;
        }
        AutomationProperties.SetName(headerAction, Tab == MobileTemplateTab.Local ? "新建模板" : "刷新市场模板");
        ToolTip.SetTip(headerAction, Tab == MobileTemplateTab.Local ? "新建模板" : "刷新市场模板");
        search.IsEnabled = !acting;
        search.Watermark = Tab == MobileTemplateTab.Market ? "搜索模板" : "搜索模板名称";
        AutomationProperties.SetName(search, search.Watermark);
        clearSearch.IsVisible = !string.IsNullOrEmpty(search.Text);
    }

    private void SearchChanged()
    {
        if (syncingSearch || disposed) return;
        RefreshChrome(); debounce?.Cancel(); debounce?.Dispose(); debounce = null;
        if (Tab == MobileTemplateTab.Local) { localSearch = search.Text ?? ""; BuildCards(); return; }
        if (Tab == MobileTemplateTab.Favorites) { favoriteSearch = search.Text ?? ""; BuildCards(); return; }
        feeds.Search = search.Text ?? ""; context?.Cancel(); active?.InvalidatePendingLoad();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); debounce = cancellation;
        PendingLoad = RunTracked(async () =>
        {
            try
            {
                await Task.Delay(250, cancellation.Token);
                if (!disposed && !cancellation.IsCancellationRequested && Tab == MobileTemplateTab.Market)
                    await ActivateMarketAsync(feeds.SelectedCategory, feeds.Search);
            }
            catch (OperationCanceledException) { }
        });
    }

    private void CancelContext()
    {
        contextVersion++; context?.Cancel(); context?.Dispose(); context = null;
        debounce?.Cancel(); debounce?.Dispose(); debounce = null;
        active?.InvalidatePendingLoad(); loadingFavorites = false;
    }

    public void ApplySafeArea(Thickness padding) { safeArea = padding; Resize(); }

    private void Resize()
    {
        if (disposed || resizeQueued) return;
        resizeQueued = true;
        try
        {
            var viewport = MobileViewport.Width(this);
            var wide = viewport >= 720;
            var inset = wide ? Math.Max(28, (viewport - 920) / 2) : 14;
            var top = embedded ? Math.Max(4, safeArea.Top + 4) : Math.Max(wide ? 22 : 12, safeArea.Top + 10);
            var bottom = embedded ? 0 : Math.Max(16, safeArea.Bottom);
            root.Margin = new(Math.Max(inset, safeArea.Left), top, Math.Max(inset, safeArea.Right), bottom);
            list.SetLayoutViewportWidth(viewport);
            QueueVisibleImages();
            ResizeDetails();
        }
        finally { resizeQueued = false; }
    }

    private void Deactivate()
    {
        CancelContext();
        list.ReleaseAllBitmaps();
        foreach (var lease in localLeases.Values) lease.Dispose();
        localLeases.Clear();
        lastVisibleRemoteUrls.Clear();
        remoteImages.SetVisibleUrls([]);
    }

    public Task<bool> CanLeaveAsync() => Task.FromResult(!acting);

    public void ResetPreviewCache()
    {
        if (disposed) return;
        foreach (var slot in detailImages.Where(slot => !slot.Local))
        {
            slot.Image.Source = null; slot.Requested = false; slot.RequestVersion++;
        }
        remoteImages.Clear();
        list.ClearRemoteBitmaps();
        QueueVisibleImages();
    }

    public void RefreshAccount()
    {
        accountVersion++; favoritesLoaded = false; favoriteIds.Clear(); favorites.Clear(); favoriteError = null;
        if (Tab == MobileTemplateTab.Favorites) { CancelContext(); PendingLoad = LoadFavoritesAsync(true); }
        else BuildCards();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; lifetime.Cancel(); CancelContext(); closeOwned?.Invoke(); CloseDetails();
        library.Library.Changed -= LibraryChanged;
        list.ReleaseAllBitmaps();
        list.Present(null, null, []);
        remoteImages.Dispose();
        foreach (var lease in localLeases.Values) lease.Dispose();
        localLeases.Clear(); localImages.Dispose(); Content = null;
        PendingDisposal = DrainAsync();
        async Task DrainAsync()
        {
            while (operations.Count > 0)
            {
                var pending = operations.ToArray();
                try { await Task.WhenAll(pending); } catch { }
                operations.ExceptWith(pending);
            }
            lifetime.Dispose();
        }
    }
}
