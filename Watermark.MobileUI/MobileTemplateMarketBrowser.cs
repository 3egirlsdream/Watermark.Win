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
using Watermark.MobileUI.Gallery;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

/// <summary>Minimal navigation/overlay surface shared by MobileGalleryShell and MobilePageNavigator so the unified studio works from every entry point.</summary>
internal interface IMobileStudioHost
{
    MobileOverlayHost Dialogs { get; }
    double ViewportHeight { get; }
    void ShowToast(string message, bool error = false, string? actionLabel = null, Action? action = null);
    bool TryHandleBack();
    Task<bool> PopPageAsync();
    MobileDialog<T> ShowSheet<T>(Control content, bool bottom = true, Func<bool>? canDismiss = null, Func<bool>? handleBack = null);
}

internal sealed class GalleryStudioHost(MobileGalleryShell gallery) : IMobileStudioHost
{
    public MobileGalleryShell Gallery => gallery;
    public MobileOverlayHost Dialogs => gallery.Dialogs;
    public double ViewportHeight => gallery.Bounds.Height;
    public void ShowToast(string message, bool error = false, string? actionLabel = null, Action? action = null) =>
        gallery.ShowToast(message, error, actionLabel, action);
    public bool TryHandleBack() => gallery.TryHandleBack();
    public Task<bool> PopPageAsync() => gallery.PopPageAsync();
    public MobileDialog<T> ShowSheet<T>(Control content, bool bottom = true, Func<bool>? canDismiss = null, Func<bool>? handleBack = null) =>
        gallery.ShowSheet<T>(content, bottom, canDismiss, handleBack);
}

internal sealed class NavigatorStudioHost(MobilePageNavigator navigator) : IMobileStudioHost
{
    public MobilePageNavigator Navigator => navigator;
    public MobileOverlayHost Dialogs => navigator.Dialogs;
    public double ViewportHeight => navigator.Bounds.Height;
    public void ShowToast(string message, bool error = false, string? actionLabel = null, Action? action = null) =>
        navigator.ShowToast(message, error, actionLabel, action);
    public bool TryHandleBack() => navigator.TryHandleBack();
    public Task<bool> PopPageAsync() => navigator.BackAsync();
    public MobileDialog<T> ShowSheet<T>(Control content, bool bottom = true, Func<bool>? canDismiss = null, Func<bool>? handleBack = null) =>
        navigator.Dialogs.Show<T>(content, bottom, canDismiss,
            new(new(bottom ? 26 : 20, bottom ? 26 : 20, bottom ? 0 : 20, bottom ? 0 : 20), null, bottom ? 560 : 320), handleBack);
}

/// <summary>Reusable marketplace browser parameterized by template kind (Watermark vs Collage), backed by MobileTemplateFastList and WMTemplateMarketFeedStore.</summary>
internal sealed class MobileTemplateMarketBrowser : UserControl, IDisposable
{
    private readonly WMNativeTemplateLibraryHost library;
    private readonly IWMTemplateMarketplaceService market;
    private readonly IMobileStudioHost host;
    private readonly WMTemplateKind kind;
    private readonly WMTemplateMarketFeedStore feeds;
    private readonly NativeMarketImageCache remoteImages;
    private readonly CancellationTokenSource lifetime = new();
    private readonly HashSet<Task> operations = [];
    private readonly Grid root = new() { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 8 };
    private readonly TextBox search = new()
    {
        FontSize = 13.5,
        MinHeight = 36,
        BorderThickness = new(0),
        Background = Brushes.Transparent,
        Padding = new(0),
        VerticalContentAlignment = VerticalAlignment.Center,
        Watermark = "搜索市场模板",
        Classes = { "mobile-search" }
    };
    private readonly Button clearSearch, refreshBtn, more;
    private readonly StackPanel categories = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly ScrollViewer categoryScroll;
    private readonly Dictionary<WMTemplateMarketCategory, Button> categoryButtons = [];
    private readonly MobileTemplateFastList list = new();
    private readonly ScrollViewer scroll;
    private readonly StackPanel statePanel = new() { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly TextBlock stateText = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 260 };
    private readonly ConditionalWeakTable<WMTemplateMarketFeedState, FeaturedSelection> featured = new();
    private sealed class FeaturedSelection { public string? Id; }
    private WMTemplateMarketFeedState? active;
    private CancellationTokenSource? context, debounce;
    private MobileDialog<bool>? detail;
    private WMZipedTemplate? selectedCloud;
    private Grid? detailPanel;
    private Image? detailImage;
    private long detailVersion, contextVersion;
    private bool acting, disposed, syncingSearch, initialized;
    private List<string> lastVisibleRemoteUrls = [];

    public event Action<WMTemplateList>? TemplateDownloaded;
    public event Action<WMTemplateList>? TemplateSelected;

    public MobileTemplateMarketBrowser(
        WMNativeTemplateLibraryHost library,
        IWMTemplateMarketplaceService market,
        IMobileStudioHost host,
        WMTemplateKind kind,
        WMTemplateMarketFeedStore? feedStore = null,
        Func<string, CancellationToken, Task<Bitmap?>>? imageLoader = null)
    {
        this.library = library;
        this.market = market;
        this.host = host;
        this.kind = kind;
        feeds = feedStore ?? new();
        if (kind == WMTemplateKind.Collage) feeds.SelectedCategory = WMTemplateMarketCategory.Collage;
        else if (feeds.SelectedCategory == WMTemplateMarketCategory.Collage) feeds.SelectedCategory = WMTemplateMarketCategory.Recommended;
        remoteImages = new(imageLoader, decodeWidth: 420);

        clearSearch = new Button
        {
            Content = MobileVisuals.Icon("x-circle", 16, MobileVisuals.Muted),
            Width = 30, Height = 30, MinHeight = 30, Padding = new(0),
            Background = Brushes.Transparent, BorderThickness = new(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            IsVisible = false
        };
        AutomationProperties.SetName(clearSearch, "清除市场搜索");
        clearSearch.Click += (_, _) => search.Text = "";

        var queryGrid = new Grid { ColumnDefinitions = new("20,*,30"), ColumnSpacing = 4 };
        queryGrid.Children.Add(MobileVisuals.Icon("magnifying-glass", 15, MobileVisuals.Muted));
        Grid.SetColumn(search, 1); queryGrid.Children.Add(search);
        Grid.SetColumn(clearSearch, 2); queryGrid.Children.Add(clearSearch);
        var searchFrame = new Border { Child = queryGrid, CornerRadius = new(18), Padding = new(11, 0, 4, 0), MinHeight = 36 };
        MobileVisuals.BindToken(searchFrame, Border.BackgroundProperty, "SurfaceMutedBrush");

        refreshBtn = MobileVisuals.Button("刷新市场模板", MobileVisuals.Icon("arrows-clockwise", 16));
        MobileMotion.CapsuleButton(refreshBtn);
        refreshBtn.Width = refreshBtn.Height = refreshBtn.MinHeight = 36;
        refreshBtn.CornerRadius = new(18);
        refreshBtn.Padding = new(0);
        refreshBtn.HorizontalContentAlignment = HorizontalAlignment.Center;
        MobileVisuals.BindToken(refreshBtn, TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
        refreshBtn.Click += (_, _) => _ = ActivateAsync(feeds.SelectedCategory, feeds.Search, refresh: true);

        var topRow = new Grid { ColumnDefinitions = new("*,36"), ColumnSpacing = 8 };
        topRow.Children.Add(searchFrame);
        Grid.SetColumn(refreshBtn, 1); topRow.Children.Add(refreshBtn);
        root.Children.Add(topRow);

        var availableCategories = kind == WMTemplateKind.Collage
            ? [(WMTemplateMarketCategory.Collage, "拼图模板")]
            : new[]
            {
                (WMTemplateMarketCategory.Recommended, "推荐"),
                (WMTemplateMarketCategory.Popular, "热门"),
                (WMTemplateMarketCategory.Latest, "最新")
            };
        foreach (var (category, label) in availableCategories)
        {
            var button = MobileVisuals.Button("市场分类 " + label, MobileVisuals.Text(label, 12.5));
            MobileMotion.SurfaceButton(button);
            button.MinHeight = 30; button.MinWidth = 54; button.Padding = new(14, 0);
            button.CornerRadius = new(15); button.BorderThickness = new(0);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Click += (_, _) => _ = ActivateAsync(category, feeds.Search);
            categories.Children.Add(button);
            categoryButtons[category] = button;
        }
        categoryScroll = new ScrollViewer
        {
            Content = categories,
            IsVisible = kind != WMTemplateKind.Collage,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetRow(categoryScroll, 1);
        root.Children.Add(categoryScroll);

        more = MobileVisuals.Button("继续浏览市场模板", MobileVisuals.Text("继续浏览", 12.5));
        MobileMotion.SurfaceButton(more);
        more.MinHeight = 38; more.Height = 38; more.CornerRadius = new(19);
        more.HorizontalContentAlignment = HorizontalAlignment.Center;
        MobileVisuals.BindToken(more, TemplatedControl.BackgroundProperty, "SurfaceBrush");
        more.Click += (_, _) => _ = LoadMoreAsync();
        more.IsVisible = false;

        list.CanLoadImages = () => !disposed;
        list.LoadRemoteBitmap = LoadRemoteBitmapAsync;
        list.VisibleRemoteUrlsChanged = urls =>
        {
            lastVisibleRemoteUrls = urls.ToList();
            remoteImages.SetVisibleUrls(lastVisibleRemoteUrls);
        };
        list.CardActivated += OnCardActivated;
        list.SetFooter(more);

        scroll = MobileScrollPhysics.Attach(new ScrollViewer
        {
            Content = list,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
        });
        scroll.ScrollChanged += (_, e) =>
        {
            if (e.OffsetDelta.Y > 0 && scroll.Extent.Height - scroll.Offset.Y - scroll.Viewport.Height < 520)
                _ = LoadMoreAsync();
        };

        MobileVisuals.BindToken(stateText, TextBlock.ForegroundProperty, "TextMutedBrush");
        statePanel.Children.Add(stateText);
        var bodyHost = new Grid { Children = { scroll, statePanel } };
        Grid.SetRow(bodyHost, 2);
        root.Children.Add(bodyHost);
        Content = root;

        search.Watermark = kind == WMTemplateKind.Collage ? "搜索拼图模板" : "搜索水印模板";
        AutomationProperties.SetName(search, search.Watermark);
        search.TextChanged += (_, _) => OnSearchChanged();
        library.Library.Changed += OnLibraryChanged;
        SizeChanged += (_, _) =>
        {
            if (disposed) return;
            list.SetLayoutViewportWidth(Bounds.Width > 0 ? Bounds.Width : 360);
            list.RefreshVisibleImages();
        };
        RefreshChrome();
    }

    public void EnsureLoaded()
    {
        if (disposed || initialized) return;
        initialized = true;
        _ = ActivateAsync(feeds.SelectedCategory, feeds.Search);
    }

    public void RefreshDownloadedStatus()
    {
        if (!disposed) BuildCards();
    }

    public void ResetPreviewCache()
    {
        if (disposed) return;
        remoteImages.Clear();
        list.ClearRemoteBitmaps();
        list.RefreshVisibleImages();
    }

    private void OnLibraryChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (!disposed)
        {
            BuildCards();
            RefreshDetails();
        }
    });

    private bool MatchesKind(WMZipedTemplate item)
    {
        if (kind == WMTemplateKind.Collage)
            return item.WMCanvas?.PosterManifest.Kind != WMTemplateKind.Watermark;
        var isCollage = item.CanvasType == Watermark.Shared.Enums.CanvasType.Split
            || item.WMCanvas?.PosterManifest.Kind == WMTemplateKind.Collage
            || item.Tags.Any(tag => tag.Contains("拼图", StringComparison.OrdinalIgnoreCase)
                || tag.Contains("collage", StringComparison.OrdinalIgnoreCase));
        return !isCollage;
    }

    private bool Downloaded(WMZipedTemplate item) =>
        feeds.IsDownloaded(item.WatermarkId) ||
        library.Library.Templates.Any(x => string.Equals(x.ID, item.WatermarkId, StringComparison.OrdinalIgnoreCase));

    private void RefreshChrome()
    {
        if (disposed) return;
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
                MobileVisuals.BindToken(button, TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
                if (button.Content is TextBlock tb)
                {
                    tb.FontWeight = FontWeight.Normal;
                    MobileVisuals.BindToken(tb, TextBlock.ForegroundProperty, "TextSecondaryBrush");
                }
            }
        }
        refreshBtn.IsEnabled = !acting && active?.IsLoading != true;
        clearSearch.IsVisible = !string.IsNullOrEmpty(search.Text);
    }

    private void OnSearchChanged()
    {
        if (syncingSearch || disposed) return;
        RefreshChrome();
        debounce?.Cancel();
        debounce?.Dispose();
        debounce = null;
        feeds.Search = search.Text ?? "";
        context?.Cancel();
        active?.InvalidatePendingLoad();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        debounce = cts;
        Track(async () =>
        {
            try
            {
                await Task.Delay(250, cts.Token);
                if (!disposed && !cts.IsCancellationRequested)
                    await ActivateAsync(feeds.SelectedCategory, feeds.Search);
            }
            catch (OperationCanceledException) { }
        });
    }

    public Task ActivateAsync(WMTemplateMarketCategory category, string keyword, bool refresh = false) => Track(async () =>
    {
        if (disposed || acting) return;
        if (kind == WMTemplateKind.Collage) category = WMTemplateMarketCategory.Collage;
        else if (category == WMTemplateMarketCategory.Collage) category = WMTemplateMarketCategory.Recommended;

        CloseDetails();
        CancelContext();
        feeds.SelectedCategory = category;
        feeds.Search = keyword ?? "";
        syncingSearch = true;
        search.Text = feeds.Search;
        syncingSearch = false;

        active = feeds.GetOrCreate(category, feeds.Search);
        if (refresh)
        {
            active.Reset();
            featured.Remove(active);
        }
        context = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var state = active;
        var owner = contextVersion;
        scroll.Offset = new(0, 0);
        RefreshChrome();
        BuildCards();
        if (!state.Initialized)
            await LoadPageAsync(state, owner, context.Token, refresh);
    });

    public Task LoadMoreAsync() => Track(async () =>
    {
        if (disposed || acting || active is not { HasMore: true, IsLoading: false } state || context is null) return;
        await LoadPageAsync(state, contextVersion, context.Token, refresh: false);
    });

    private async Task LoadPageAsync(WMTemplateMarketFeedState state, long owner, CancellationToken token, bool refresh)
    {
        var version = state.BeginLoad();
        if (!state.Initialized) { RefreshChrome(); BuildCards(); }
        else { refreshBtn.IsEnabled = false; more.IsEnabled = false; }

        bool Current() => !disposed && !token.IsCancellationRequested && owner == contextVersion && ReferenceEquals(active, state) && state.IsCurrentLoad(version);
        try
        {
            var result = await market.SearchAsync(new(state.Category, state.Keyword, state.NextStart, 20, refresh), token);
            if (!Current()) return;
            if (!result.IsSuccess)
            {
                state.ErrorMessage = result.Message ?? "模板加载失败，请重试。";
                return;
            }
            state.AppendUnique(result.Items.Where(MatchesKind));
            state.NextStart = result.NextStart;
            state.HasMore = result.HasMore;
            state.Initialized = true;
            state.ErrorMessage = null;
            state.LastLoadedAtUtc = DateTimeOffset.UtcNow;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (Current()) state.ErrorMessage = ex.Message; }
        finally
        {
            state.CompleteLoad(version);
            if (!disposed && owner == contextVersion)
            {
                RefreshChrome();
                BuildCards();
            }
        }
    }

    private void BuildCards()
    {
        if (disposed) return;
        statePanel.IsVisible = false;
        while (statePanel.Children.Count > 1) statePanel.Children.RemoveAt(statePanel.Children.Count - 1);

        var filtered = (active?.Items ?? []).Where(MatchesKind).ToArray();
        WMZipedTemplate? hero = null;
        MobileTemplateCardModel? featuredModel = null;
        string? sectionHeading = null;
        if (active is { } state && filtered.Length > 0)
        {
            var selection = featured.GetValue(state, _ => new());
            hero = selection.Id is null
                ? WMTemplateMarketFeatureSelector.Pick(filtered, state.Keyword)
                : filtered.FirstOrDefault(x => string.Equals(x.WatermarkId, selection.Id, StringComparison.OrdinalIgnoreCase));
            selection.Id ??= hero?.WatermarkId;
            if (hero is not null)
            {
                featuredModel = MobileTemplateCardBuilder.Cloud(
                    hero, Downloaded(hero), hero.Recommend,
                    isFeatured: true,
                    featuredRibbon: MobileTemplateCardBuilder.FeaturedRibbon(feeds.SelectedCategory));
            }
            sectionHeading = MobileTemplateCardBuilder.SectionHeading(state.Category, state.Keyword);
        }

        var models = WMTemplateMarketFeatureSelector.WithoutFeatured(filtered, hero)
            .Select(item => MobileTemplateCardBuilder.Cloud(
                item, Downloaded(item),
                item.Recommend && feeds.SelectedCategory != WMTemplateMarketCategory.Recommended))
            .ToArray();

        more.IsVisible = active is { HasMore: true, Initialized: true, IsLoading: false };
        more.IsEnabled = !acting;
        list.Present(featuredModel, sectionHeading, models);

        if (filtered.Length == 0)
        {
            if (active?.IsLoading == true) ShowState("正在加载市场模板…");
            else if (active?.ErrorMessage is { Length: > 0 } error)
            {
                ShowState(error);
                var retry = MobileVisuals.Button("重试加载市场模板", MobileVisuals.Text("重试", 12.5));
                MobileMotion.SurfaceButton(retry);
                retry.CornerRadius = new(18); retry.MinHeight = 36; retry.Padding = new(20, 0);
                MobileVisuals.BindToken(retry, TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
                retry.Click += (_, _) => _ = ActivateAsync(feeds.SelectedCategory, feeds.Search, refresh: true);
                statePanel.Children.Add(retry);
            }
            else ShowState(kind == WMTemplateKind.Collage ? "暂无拼图市场模板" : "没有找到相关模板");
        }
        list.RefreshVisibleImages();

        void ShowState(string message)
        {
            stateText.Text = message;
            statePanel.IsVisible = true;
        }
    }

    private void OnCardActivated(MobileTemplateCardModel model)
    {
        if (disposed || acting || model.CloudItem is not { } cloud) return;
        CloseDetails();
        selectedCloud = cloud;
        detailPanel = new() { RowDefinitions = new("*,Auto,Auto"), RowSpacing = 12, Margin = new(16, 4, 16, 16) };
        var session = host.ShowSheet<bool>(detailPanel, bottom: true, canDismiss: () => disposed || !acting);
        detail = session;
        RefreshDetails();
        Track(async () =>
        {
            await session.Result;
            if (ReferenceEquals(detail, session))
            {
                detail = null;
                detailPanel = null;
                detailImage = null;
                selectedCloud = null;
            }
        });
    }

    private void RefreshDetails()
    {
        if (detailPanel is null || selectedCloud is not { } cloud) return;
        detailVersion++;
        var version = detailVersion;
        detailPanel.Children.Clear();

        var height = host.ViewportHeight > 0 ? host.ViewportHeight : 720;
        var previewH = Math.Clamp(height * 0.34, 180, 300);
        detailPanel.Height = Math.Min(Math.Max(220, height * 0.78), previewH + 150);

        detailImage = new Image { Stretch = Stretch.Uniform, Margin = new(8) };
        var preview = new Border { Child = detailImage, CornerRadius = new(16), ClipToBounds = true };
        MobileVisuals.BindToken(preview, Border.BackgroundProperty, "SurfaceMutedBrush");
        detailPanel.Children.Add(preview);

        var texts = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(MobileVisuals.Text(MobileTemplateCardBuilder.CloudName(cloud), 16.5, weight: FontWeight.Bold));
        texts.Children.Add(MobileVisuals.Text($"{MobileTemplateCardBuilder.Creator(cloud)} · {MobileTemplateCardBuilder.Downloads(cloud.DownloadTimes)} 次下载", 12, MobileVisuals.Muted));
        Grid.SetRow(texts, 1);
        detailPanel.Children.Add(texts);

        var downloaded = Downloaded(cloud);
        var upgradeRequired = !downloaded && !WMTemplateFeatureLevels.IsSupported(cloud.RequiredFeatureLevel);
        var ctaLabel = downloaded ? "立即使用" : upgradeRequired ? "需升级" : "下载到本地";
        var ctaIcon = downloaded ? "check" : upgradeRequired ? "arrow-circle-up" : "download-simple";
        var body = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var icon = MobileVisuals.Icon(ctaIcon, 17);
        var label = MobileVisuals.Text(ctaLabel, 14, weight: FontWeight.SemiBold);
        MobileVisuals.BindToken(icon, global::Avalonia.Controls.Documents.TextElement.ForegroundProperty, "MobilePrimaryCtaFgBrush");
        MobileVisuals.BindToken(label, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
        body.Children.Add(icon); body.Children.Add(label);
        var cta = MobileMotion.SurfaceButton(MobileVisuals.Button(ctaLabel, body));
        cta.MinHeight = 48; cta.CornerRadius = new(14); cta.HorizontalContentAlignment = HorizontalAlignment.Center;
        cta.IsEnabled = !acting && !upgradeRequired;
        MobileVisuals.BindToken(cta, TemplatedControl.BackgroundProperty, "MobilePrimaryCtaBgBrush");
        cta.Click += (_, _) => _ = DownloadOrUseAsync(cloud);
        Grid.SetRow(cta, 2);
        detailPanel.Children.Add(cta);

        if (!string.IsNullOrWhiteSpace(cloud.Src))
        {
            var img = detailImage;
            Track(async () =>
            {
                try
                {
                    var bmp = await remoteImages.GetAsync(cloud.Src, lifetime.Token);
                    if (!disposed && version == detailVersion && ReferenceEquals(detailImage, img))
                        img.Source = bmp;
                }
                catch (OperationCanceledException) { }
                catch (Exception) { }
            });
        }
    }

    public Task DownloadOrUseAsync(WMZipedTemplate item) => Track(async () =>
    {
        if (disposed || acting) return;
        var existing = library.Library.FindPackage(item.WatermarkId, null);
        if (Downloaded(item) && existing?.Canvas is not null)
        {
            CloseDetails();
            TemplateSelected?.Invoke(existing);
            return;
        }
        if (!WMTemplateFeatureLevels.IsSupported(item.RequiredFeatureLevel))
        {
            host.ShowToast("请先升级应用后使用该模板", true);
            return;
        }
        acting = true;
        RefreshChrome();
        RefreshDetails();
        try
        {
            var result = await market.DownloadAsync(item, lifetime.Token);
            if (disposed) return;
            if (!result.IsSuccess)
            {
                if (result.Status != WMTemplateMarketplaceStatus.Cancelled)
                    host.ShowToast(result.Message ?? "模板下载失败", true);
                return;
            }
            feeds.MarkDownloaded(item.WatermarkId);
            await library.Library.RefreshChangedAsync(lifetime.Token);
            if (disposed) return;
            BuildCards();
            RefreshDetails();
            var local = library.Library.FindPackage(item.WatermarkId, null);
            host.ShowToast("已下载到本地");
            if (local is not null)
            {
                var actualKind = local.Canvas?.PosterManifest.Kind ?? WMTemplateKind.Watermark;
                if (actualKind == kind) TemplateDownloaded?.Invoke(local);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!disposed) host.ShowToast(ex.Message, true); }
        finally
        {
            acting = false;
            if (!disposed) { RefreshChrome(); RefreshDetails(); }
        }
    });

    private void CloseDetails()
    {
        if (detail is null) return;
        detail.Close();
        detail = null;
        detailPanel = null;
        detailImage = null;
        selectedCloud = null;
    }

    private async Task<Bitmap?> LoadRemoteBitmapAsync(string url, CancellationToken token)
    {
        if (disposed) return null;
        var task = remoteImages.GetAsync(url, lifetime.Token);
        operations.Add(task);
        _ = ObserveAsync(task);
        return await task.WaitAsync(token);
    }

    private void CancelContext()
    {
        contextVersion++;
        context?.Cancel();
        context?.Dispose();
        context = null;
        debounce?.Cancel();
        debounce?.Dispose();
        debounce = null;
        active?.InvalidatePendingLoad();
    }

    private Task Track(Func<Task> action)
    {
        var task = action();
        operations.Add(task);
        _ = ObserveAsync(task);
        return task;
    }

    private async Task ObserveAsync(Task task)
    {
        try { await task; }
        catch { }
        finally { operations.Remove(task); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        CancelContext();
        CloseDetails();
        library.Library.Changed -= OnLibraryChanged;
        list.ReleaseAllBitmaps();
        list.Present(null, null, []);
        remoteImages.Dispose();
        lifetime.Dispose();
    }
}
