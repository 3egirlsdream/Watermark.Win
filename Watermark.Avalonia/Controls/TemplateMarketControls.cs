using System.Net.Http;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>Native market view backed by the shared market service and feed cache.</summary>
public sealed class TemplateMarketControls : Grid, IDisposable, IAsyncDisposable
{
    private readonly IWMTemplateMarketplaceService market;
    private readonly WMTemplateMarketFeedStore feeds = new();
    private readonly Func<string, bool> isDownloaded;
    private readonly Func<bool> isAdmin;
    private readonly TextBox search = new() { Watermark = "搜索模板", MinWidth = 190, MaxWidth = 320, Height = 32, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly WrapPanel cards = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(13, 11, 13, 18) };
    private readonly TextBlock empty = new() { Text = "暂时没有匹配的模板\n换一个分类或搜索词试试。", Foreground = Brush("#8792A2"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, LineHeight = 25 };
    private readonly ScrollViewer scroll;
    private readonly StackPanel results;
    private readonly Button more = Button("加载更多", "caret-down");
    private readonly Dictionary<WMTemplateMarketCategory, Button> categories = [];
    private readonly NativeMarketImageCache images;
    private readonly CancellationTokenSource lifetime = new();
    private readonly HashSet<string> favorites = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> favoriteUpdates = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? context;
    private WMTemplateMarketFeedState? active;
    private string? downloading;
    private string? recommending;
    private bool favoritesOnly;
    private long favoritesVersion;
    private long cardVersion;
    private bool disposed;
    private readonly HashSet<TaskCompletionSource> operations = [];
    private sealed class Operation(TemplateMarketControls owner) : IDisposable
    {
        private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public static Operation Begin(TemplateMarketControls owner) { var operation = new Operation(owner); owner.operations.Add(operation.completion); return operation; }
        public void Dispose() { owner.operations.Remove(completion); completion.TrySetResult(); }
    }
    public event Action<string, bool>? Notice;
    public event Action? LoginRequested;
    public event Func<Task>? Downloaded;

    public TemplateMarketControls(IWMTemplateMarketplaceService market, Func<string, bool> isDownloaded,
        Func<bool> isAdmin, Func<string, CancellationToken, Task<Bitmap?>>? imageLoader = null)
    {
        this.market = market; this.isDownloaded = isDownloaded; this.isAdmin = isAdmin;
        images = new NativeMarketImageCache(imageLoader);
        RowDefinitions = new RowDefinitions("Auto,*"); Background = Brush("#F7F8FA");
        var controls = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12, Margin = new Thickness(20, 11) };
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        foreach (var (value, label) in new[] { (WMTemplateMarketCategory.Recommended, "推荐"), (WMTemplateMarketCategory.Popular, "热门"), (WMTemplateMarketCategory.Latest, "最新"), (WMTemplateMarketCategory.Collage, "拼图") })
        {
            var tab = Button(label); tab.Padding = new Thickness(13, 0); tab.Click += async (_, _) => await ActivateAsync(value, search.Text ?? ""); categories[value] = tab; tabs.Children.Add(tab);
        }
        var liked = Button("收藏", "heart"); liked.Click += async (_, _) => await ShowFavoritesAsync(); tabs.Children.Add(liked);
        controls.Children.Add(new Border { Child = tabs, Background = Brush("#EEF1F5"), CornerRadius = new CornerRadius(7), Padding = new Thickness(3) });
        AutomationProperties.SetName(search, "搜索市场模板"); search.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(search, 1); controls.Children.Add(search);
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        var submit = Button("搜索", "magnifying-glass"); submit.Background = Brush("#1769D2"); submit.Foreground = Brushes.White; submit.Click += async (_, _) => await ActivateAsync(feeds.SelectedCategory, search.Text ?? "", true); commands.Children.Add(submit);
        var refresh = Button("刷新", "arrows-clockwise"); refresh.Click += async (_, _) => { if (favoritesOnly) await ShowFavoritesAsync(); else await ActivateAsync(feeds.SelectedCategory, search.Text ?? "", true); }; commands.Children.Add(refresh); Grid.SetColumn(commands, 2); controls.Children.Add(commands);
        var header = new Border { Child = controls, Background = Brushes.White, BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(0, 0, 0, 1) }; Children.Add(header);
        results = new StackPanel(); results.Children.Add(cards); results.Children.Add(more);
        more.HorizontalAlignment = HorizontalAlignment.Center; more.Margin = new Thickness(0, 0, 0, 20); more.Click += async (_, _) => await LoadMoreAsync();
        scroll = new ScrollViewer { Content = results, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var body = new Grid(); body.Children.Add(scroll); body.Children.Add(empty); Grid.SetRow(body, 1); Children.Add(body);
        scroll.ScrollChanged += async (_, e) =>
        {
            if (e.OffsetDelta.Y > 0 && scroll.Extent.Height - scroll.Offset.Y - scroll.Viewport.Height < 140) await LoadMoreAsync();
            if (active is not null && !favoritesOnly) active.ScrollTop = scroll.Offset.Y;
        };
        search.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await ActivateAsync(feeds.SelectedCategory, search.Text ?? "", true); } };
        SizeChanged += (_, _) => ResizeCards();
        Refresh();
    }

    public async Task ActivateAsync(WMTemplateMarketCategory category, string keyword, bool forceRefresh = false)
    {
        if (disposed) return;
        active?.InvalidatePendingLoad();
        context?.Cancel(); context?.Dispose(); context = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        favoritesVersion++; favoritesOnly = false;
        feeds.SelectedCategory = category; feeds.Search = keyword.Trim(); search.Text = keyword;
        active = feeds.GetOrCreate(category, keyword);
        if (forceRefresh) active.Reset();
        Refresh(); scroll.Offset = new Vector(0, active.ScrollTop);
        if (!active.Initialized) await LoadMoreAsync(forceRefresh);
    }

    public async Task LoadMoreAsync(bool forceRefresh = false)
    {
        if (disposed || favoritesOnly || active is not { IsLoading: false, HasMore: true } state) return;
        using var operation = Operation.Begin(this);
        var token = context?.Token ?? lifetime.Token;
        var version = state.BeginLoad(); Refresh();
        try
        {
            var page = await market.SearchAsync(new(state.Category, state.Keyword, state.NextStart, 24, forceRefresh), token);
            token.ThrowIfCancellationRequested(); if (!state.IsCurrentLoad(version)) return;
            state.Initialized = true;
            if (!page.IsSuccess) { state.ErrorMessage = page.Message ?? "模板市场加载失败，请稍后重试。"; Notice?.Invoke(state.ErrorMessage, true); return; }
            state.ErrorMessage = null; state.AppendUnique(page.Items); state.NextStart = page.NextStart; state.HasMore = page.HasMore;
            state.LastLoadedAtUtc = state.LastAccessedAtUtc = DateTimeOffset.UtcNow;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!disposed && ReferenceEquals(state, active)) Notice?.Invoke(ex.Message, true); }
        finally { state.CompleteLoad(version); if (!disposed && ReferenceEquals(state, active)) Refresh(); }
    }

    public async Task ShowFavoritesAsync()
    {
        if (disposed) return;
        active?.InvalidatePendingLoad();
        using var operation = Operation.Begin(this);
        context?.Cancel(); context?.Dispose(); context = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = context.Token; var version = ++favoritesVersion; favoritesOnly = true;
        var state = new WMTemplateMarketFeedState(feeds.SelectedCategory, "") { IsLoading = true, HasMore = false }; active = state; Refresh();
        try
        {
            var result = await market.GetFavoritesAsync(token); token.ThrowIfCancellationRequested(); if (version != favoritesVersion) return;
            if (!result.IsSuccess) { Report(result.Status, result.Message ?? "收藏列表加载失败。"); return; }
            favorites.Clear(); foreach (var item in result.Items) favorites.Add(item.WatermarkId); state.AppendUnique(result.Items); state.Initialized = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!disposed && version == favoritesVersion) Notice?.Invoke(ex.Message, true); }
        finally { state.IsLoading = false; if (!disposed && ReferenceEquals(state, active)) Refresh(); }
    }

    public void RefreshAccount() { favorites.Clear(); if (favoritesOnly) _ = ShowFavoritesAsync(); else Refresh(); }
    public void RefreshDownloads() => Refresh();
    public void ResetPreviewCache()
    {
        if (disposed) return; images.Clear();
        if (IsEffectivelyVisible) Refresh();
        else { cardVersion++; cards.Children.Clear(); images.SetVisibleUrls([]); }
    }
    private void Report(WMTemplateMarketplaceStatus status, string message)
    { if (disposed) return; Notice?.Invoke(message, status != WMTemplateMarketplaceStatus.Succeeded); if (status == WMTemplateMarketplaceStatus.LoginRequired) LoginRequested?.Invoke(); }
    private async Task DownloadAsync(WMZipedTemplate item)
    {
        if (downloading is not null || disposed) return;
        using var operation = Operation.Begin(this);
        downloading = item.WatermarkId; Refresh();
        try
        {
            var result = await market.DownloadAsync(item, lifetime.Token);
            if (disposed) return;
            Report(result.Status, result.Message ?? (result.IsSuccess ? "模板已下载到我的模板。" : "模板下载失败。"));
            if (result.IsSuccess) { feeds.MarkDownloaded(item.WatermarkId); if (Downloaded is not null) await Downloaded(); }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) { if (!disposed) Notice?.Invoke(ex.Message, true); }
        finally { downloading = null; if (!disposed) Refresh(); }
    }
    private async Task FavoriteAsync(WMZipedTemplate item)
    {
        if (!favoriteUpdates.Add(item.WatermarkId) || disposed) return;
        using var operation = Operation.Begin(this);
        var favorite = !favorites.Contains(item.WatermarkId); Refresh();
        try
        {
            var result = await market.SetFavoriteAsync(item, favorite, lifetime.Token); if (disposed) return;
            if (result.IsSuccess) { if (favorite) favorites.Add(item.WatermarkId); else { favorites.Remove(item.WatermarkId); if (favoritesOnly) active?.Items.RemoveAll(value => value.WatermarkId == item.WatermarkId); } }
            Report(result.Status, result.Message ?? (result.IsSuccess ? favorite ? "已收藏模板。" : "已取消收藏。" : "收藏状态更新失败。"));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) { if (!disposed) Notice?.Invoke(ex.Message, true); }
        finally { favoriteUpdates.Remove(item.WatermarkId); if (!disposed) Refresh(); }
    }
    private async Task RecommendAsync(WMZipedTemplate item)
    {
        if (!isAdmin() || recommending is not null || disposed) return;
        using var operation = Operation.Begin(this);
        recommending = item.WatermarkId; var recommended = !item.Recommend; Refresh();
        try
        {
            var result = await market.SetRecommendedAsync(item, recommended, lifetime.Token); if (disposed) return;
            if (result.IsSuccess) feeds.SetRecommended(item.WatermarkId, recommended);
            Report(result.Status, result.Message ?? (result.IsSuccess ? recommended ? "模板已加入推荐。" : "模板已从推荐列表下架。" : "推荐状态更新失败。"));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) { if (!disposed) Notice?.Invoke(ex.Message, true); }
        finally { recommending = null; if (!disposed) Refresh(); }
    }

    private void Refresh()
    {
        if (disposed) return;
        var version = ++cardVersion; cards.Children.Clear();
        images.SetVisibleUrls((active?.Items ?? []).Select(item => item.Src).Where(url => !string.IsNullOrWhiteSpace(url)));
        foreach (var (category, button) in categories) { button.Background = !favoritesOnly && feeds.SelectedCategory == category ? Brushes.White : Brushes.Transparent; button.Foreground = Brush(!favoritesOnly && feeds.SelectedCategory == category ? "#1769D2" : "#667386"); }
        empty.IsVisible = active?.Items.Count is not > 0;
        empty.Text = active?.IsLoading == true ? "正在加载模板…" : "暂时没有匹配的模板\n换一个分类或搜索词试试。";
        more.IsVisible = !favoritesOnly && active?.Items.Count > 0 && active.HasMore; more.IsEnabled = active?.IsLoading != true; more.Content = active?.IsLoading == true ? "正在加载…" : "加载更多";
        foreach (var item in active?.Items ?? [])
        {
            var content = new StackPanel(); var preview = new Grid { Background = Brush("#EEF1F5"), ClipToBounds = true };
            var image = new Image { Stretch = Stretch.Uniform }; preview.Children.Add(image);
            _ = SetImageAsync(image, item.Src, version);
            if (item.Recommend) preview.Children.Add(Badge("star", "#FF6948", HorizontalAlignment.Left));
            var downloaded = isDownloaded(item.WatermarkId) || feeds.IsDownloaded(item.WatermarkId);
            if (downloaded) preview.Children.Add(Badge("check", "#1769D2", HorizontalAlignment.Right));
            var download = Button(downloading == item.WatermarkId ? "下载中" : downloaded ? "已添加" : "下载", downloaded ? "check" : "download-simple"); download.IsEnabled = downloading is null && !downloaded; download.HorizontalAlignment = HorizontalAlignment.Right; download.VerticalAlignment = VerticalAlignment.Bottom; download.Margin = new Thickness(7); download.Height = 27; download.MinHeight = 27; download.FontSize = 9; download.Background = Brushes.White; download.Foreground = Brush("#1769D2"); AutomationProperties.SetName(download, "下载模板 " + item.Name); download.Click += async (_, _) => await DownloadAsync(item); preview.Children.Add(download);
            if (isAdmin())
            {
                var recommend = Button(item.Recommend ? "下架推荐" : "加入推荐", item.Recommend ? "star-half" : "star"); recommend.IsEnabled = recommending is null; recommend.FontSize = 9; recommend.Height = recommend.MinHeight = 27; recommend.HorizontalAlignment = HorizontalAlignment.Left; recommend.VerticalAlignment = VerticalAlignment.Bottom; recommend.Margin = new Thickness(7); recommend.Click += async (_, _) => await RecommendAsync(item); preview.Children.Add(recommend);
            }
            content.Children.Add(preview);
            content.Children.Add(new TextBlock { Text = item.Name ?? item.Desc ?? "市场模板", FontSize = 11, FontWeight = FontWeight.SemiBold, Margin = new Thickness(3, 8, 3, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            var meta = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 7, Margin = new Thickness(3, 3, 3, 0), Height = 17 };
            var creatorName = string.IsNullOrWhiteSpace(item.UserDisplayName) ? "轻影创作者" : item.UserDisplayName;
            var verified = string.Equals(creatorName, "DFM Official", StringComparison.OrdinalIgnoreCase);
            var creator = new Grid { ColumnDefinitions = new ColumnDefinitions(verified ? "*,13" : "*") };
            creator.Children.Add(new TextBlock { Text = creatorName, FontSize = 9, LineHeight = 16, Foreground = Brush("#7D899B"), TextTrimming = TextTrimming.CharacterEllipsis });
            if (verified) { var seal = new PhosphorIcon("seal-check") { Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center }; global::Avalonia.Controls.Documents.TextElement.SetForeground(seal, Brush("#FF6948")); Grid.SetColumn(seal, 1); creator.Children.Add(seal); }
            meta.Children.Add(creator);
            var count = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            count.Children.Add(new PhosphorIcon("download-simple") { Width = 13, Height = 13 }); count.Children.Add(new TextBlock { Text = FormatDownloads(item.DownloadTimes), FontSize = 9, VerticalAlignment = VerticalAlignment.Center });
            global::Avalonia.Controls.Documents.TextElement.SetForeground(count, Brush("#718096")); Grid.SetColumn(count, 1); meta.Children.Add(count); content.Children.Add(meta);
            var favorite = Button(favorites.Contains(item.WatermarkId) ? "取消收藏" : "收藏", "heart"); favorite.Content = new PhosphorIcon("heart") { Width = 13, Height = 13 }; favorite.Foreground = favorites.Contains(item.WatermarkId) ? Brush("#FF6948") : Brush("#7D899B"); favorite.Width = 22; favorite.Height = 22; favorite.MinHeight = 22; favorite.Padding = new Thickness(0); favorite.IsEnabled = !favoriteUpdates.Contains(item.WatermarkId); favorite.Click += async (_, _) => await FavoriteAsync(item);
            favorite.Background = Brushes.White; favorite.HorizontalAlignment = HorizontalAlignment.Right; favorite.VerticalAlignment = VerticalAlignment.Top; favorite.Margin = new Thickness(7, 7, downloaded ? 34 : 7, 7); preview.Children.Add(favorite);
            AutomationProperties.SetName(favorite, (favorites.Contains(item.WatermarkId) ? "取消收藏模板 " : "收藏模板 ") + item.Name);
            var card = new Border { Child = content, Padding = new Thickness(6, 6, 6, 4), Margin = new Thickness(6, 7), CornerRadius = new CornerRadius(9), Background = Brushes.White, BorderBrush = Brush("#DFE4EA"), BorderThickness = new Thickness(1), Tag = preview };
            void Hover() { download.Opacity = card.IsPointerOver || download.IsKeyboardFocusWithin ? 1 : 0; favorite.Opacity = card.IsPointerOver || favorite.IsKeyboardFocusWithin ? 1 : 0; }
            card.PointerEntered += (_, _) => Hover(); card.PointerExited += (_, _) => Hover(); download.GotFocus += (_, _) => Hover(); download.LostFocus += (_, _) => Hover(); favorite.GotFocus += (_, _) => Hover(); favorite.LostFocus += (_, _) => Hover(); Hover();
            cards.Children.Add(card);
        }
        ResizeCards();
    }
    private void ResizeCards()
    {
        var available = Math.Max(150, Bounds.Width - 40); var minimum = Bounds.Width <= 1040 ? 150 : 168;
        var columns = Math.Max(1, (int)Math.Floor((available + 13) / (minimum + 13))); var width = Math.Floor((available - columns * 13) / columns);
        foreach (var card in cards.Children.OfType<Border>()) { card.Width = width; if (card.Tag is Grid preview) preview.Height = Math.Max(50, (width - 14) * .75); }
    }
    private async Task SetImageAsync(Image target, string? url, long version)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try { var bitmap = await images.GetAsync(url, lifetime.Token); if (!disposed && version == cardVersion) target.Source = bitmap; } catch (OperationCanceledException) { } catch { /* A missing remote thumbnail does not block downloading its template. */ }
    }
    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
    private static string FormatDownloads(int value) => value switch { >= 10000 => $"{value / 10000d:0.#}万", >= 1000 => $"{value / 1000d:0.#}k", _ => value.ToString() };
    private static Border Badge(string icon, string color, HorizontalAlignment alignment)
    {
        var badge = new Border { Child = new PhosphorIcon(icon) { Width = 11, Height = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, Width = 21, Height = 21, CornerRadius = new CornerRadius(11), Background = Brush(color), HorizontalAlignment = alignment, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(7) };
        global::Avalonia.Controls.Documents.TextElement.SetForeground(badge, Brushes.White); return badge;
    }
    private static Button Button(string label, string? icon = null)
    {
        var body = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null) body.Children.Add(new PhosphorIcon(icon) { Width = 14, Height = 14 }); body.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = body, Height = 32, FontSize = 11, VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, Classes = { "color-action" } }; AutomationProperties.SetName(button, label); return button;
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true; cardVersion++; favoritesVersion++; context?.Cancel(); context?.Dispose(); lifetime.Cancel(); images.Dispose(); lifetime.Dispose(); cards.Children.Clear();
    }
    public async ValueTask DisposeAsync()
    {
        Dispose();
        // Download authorization/packaging APIs can finish after cancellation; retain ownership
        // until their shared service has completed rollback before the window releases its library.
        await Task.WhenAll(operations.Select(operation => operation.Task).ToArray());
    }
}

/// <summary>One bounded fetch/decode per URL; all preview owners die with their view.</summary>
public sealed class NativeMarketImageCache : IDisposable
{
    private readonly int maximumCachedPreviews, maximumBytes, decodeWidth;
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private readonly SemaphoreSlim slots = new(4);
    private sealed record Entry(Task<Bitmap?> Task, CancellationTokenSource Cancellation) { public long LastAccess { get; set; } }
    private readonly Dictionary<string, Entry> pending = new(StringComparer.Ordinal);
    private HashSet<string> visible = new(StringComparer.Ordinal);
    private long access;
    private readonly Func<string, CancellationToken, Task<Bitmap?>>? loader;
    private bool disposed;
    public NativeMarketImageCache(Func<string, CancellationToken, Task<Bitmap?>>? loader, int maximumBytes = 16 * 1024 * 1024, int decodeWidth = 360, int maximumCachedPreviews = 192)
    {
        if (maximumBytes <= 0 || decodeWidth <= 0 || maximumCachedPreviews <= 0) throw new ArgumentOutOfRangeException(nameof(maximumBytes));
        this.loader = loader; this.maximumBytes = maximumBytes; this.decodeWidth = decodeWidth; this.maximumCachedPreviews = maximumCachedPreviews;
    }
    public Task<Bitmap?> GetAsync(string url, CancellationToken token)
    {
        if (disposed) return Task.FromResult<Bitmap?>(null);
        if (pending.TryGetValue(url, out var existing)) { existing.LastAccess = ++access; return existing.Task; }
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var entry = new Entry(LoadAsync(url, cancellation.Token), cancellation) { LastAccess = ++access };
        pending[url] = entry; Trim(); return entry.Task;
    }
    public void SetVisibleUrls(IEnumerable<string> urls)
    {
        visible = urls.ToHashSet(StringComparer.Ordinal);
        foreach (var (url, entry) in pending.ToArray())
            if ((!entry.Task.IsCompleted && !visible.Contains(url)) || entry.Task.IsFaulted || entry.Task.IsCanceled) Remove(url, entry);
        Trim();
    }
    private void Trim()
    {
        foreach (var (url, entry) in pending.Where(pair => !visible.Contains(pair.Key) && pair.Value.Task.IsCompleted).OrderBy(pair => pair.Value.LastAccess).ToArray())
        { if (pending.Count <= Math.Max(maximumCachedPreviews, visible.Count)) break; Remove(url, entry); }
    }
    private void Remove(string url, Entry entry)
    {
        pending.Remove(url); entry.Cancellation.Cancel(); entry.Cancellation.Dispose();
        if (entry.Task.IsCompletedSuccessfully) entry.Task.Result?.Dispose();
    }
    public void Clear() { foreach (var (url, entry) in pending.ToArray()) Remove(url, entry); }
    private async Task<Bitmap?> LoadAsync(string url, CancellationToken token)
    {
        await slots.WaitAsync(token);
        Bitmap? bitmap = null;
        try
        {
            if (loader is not null) bitmap = await loader(url, token);
            else if(url.StartsWith("data:image/",StringComparison.OrdinalIgnoreCase))
            {
                var limit=maximumBytes;var separator=url.IndexOf(',');
                if(separator<0||separator>256||url.Length>(long)limit*4/3+260||!url.AsSpan(0,separator).EndsWith(";base64",StringComparison.OrdinalIgnoreCase))return null;
                var bytes=Convert.FromBase64String(url[(separator+1)..]);if(bytes.Length>limit)return null;
                using var stream=new MemoryStream(bytes);token.ThrowIfCancellationRequested();bitmap=Bitmap.DecodeToWidth(stream,decodeWidth);
            }
            else
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
                using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token); response.EnsureSuccessStatusCode();
                var limit = maximumBytes;
                if (response.Content.Headers.ContentLength > limit) return null;
                await using var stream = await response.Content.ReadAsStreamAsync(token); using var bytes = new MemoryStream();
                var buffer = new byte[16384]; int read;
                while ((read = await stream.ReadAsync(buffer, token)) > 0) { if (bytes.Length + read > limit) return null; bytes.Write(buffer, 0, read); }
                token.ThrowIfCancellationRequested(); bytes.Position = 0; bitmap = Bitmap.DecodeToWidth(bytes, decodeWidth);
            }
            if (disposed || token.IsCancellationRequested) { bitmap?.Dispose(); return null; }
            return bitmap;
        }
        finally { slots.Release(); }
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true; http.Dispose();
        Clear();
        // Pending loads release their own bitmap and semaphore slot after cancellation.
    }
}
