using System.Net.Http;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>Native market view backed by the shared market service and feed cache.</summary>
public sealed partial class TemplateMarketControls : Grid, IDisposable, IAsyncDisposable
{
    private readonly IWMTemplateMarketplaceService market;
    private readonly WMTemplateMarketFeedStore feeds = new();
    private readonly Func<string, bool> isDownloaded;
    private readonly Func<bool> isAdmin;
    private readonly NativeMarketImageCache images;
    private readonly CancellationTokenSource lifetime = new();
    private readonly HashSet<string> favorites = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> favoriteUpdates = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<WMZipedTemplate> favoriteItems = [];
    private CancellationTokenSource? context;
    private WMTemplateMarketFeedState? active;
    private string? downloading;
    private string? recommending;
    private string favoriteSearch = "";
    private WMTemplateMarketplaceStatus favoritesStatus = WMTemplateMarketplaceStatus.Succeeded;
    private string? favoritesError;
    private bool favoritesOnly;
    private bool syncingSearch;
    private bool deactivated;
    private long accountVersion;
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
    public event Func<Task>? FavoritesRequested;
    public event Func<Task>? BrowseMarketRequested;

    public TemplateMarketControls(IWMTemplateMarketplaceService market, Func<string, bool> isDownloaded,
        Func<bool> isAdmin, Func<string, CancellationToken, Task<Bitmap?>>? imageLoader = null)
    {
        this.market = market; this.isDownloaded = isDownloaded; this.isAdmin = isAdmin;
        images = new NativeMarketImageCache(imageLoader);
        BuildPage();
        Refresh();
    }

    public Task ShowFeedAsync() => !deactivated && !favoritesOnly && context is not null
        ? Task.CompletedTask
        : ActivateAsync(feeds.SelectedCategory, feeds.Search);

    public void Deactivate()
    {
        if (disposed || deactivated) return;
        deactivated = true;
        CancelBrowseRequest();
        tabs.ContextMenu?.Close();
        ClearCards();
        UpdateAnimation();
    }

    private void CancelBrowseRequest()
    {
        active?.InvalidatePendingLoad();
        var previous = context;
        context = null;
        previous?.Cancel();
        previous?.Dispose();
    }

    private CancellationTokenSource StartBrowseRequest()
    {
        CancelBrowseRequest();
        deactivated = false;
        return context = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
    }

    public async Task ActivateAsync(WMTemplateMarketCategory category, string keyword, bool forceRefresh = false)
    {
        if (disposed) return;
        var request = StartBrowseRequest();
        favoritesOnly = false;
        feeds.SelectedCategory = category; feeds.Search = keyword.Trim(); SetSearchText(keyword);
        ArrangeResponsiveContent();
        var state = active = feeds.GetOrCreate(category, keyword);
        if (forceRefresh) state.Reset();
        var restoreOffset = state.ScrollTop;
        if (!state.Initialized) await LoadMoreAsync(forceRefresh);
        else Refresh();
        if (!disposed && ReferenceEquals(request, context)) scroll.Offset = new Vector(0, restoreOffset);
    }

    public async Task LoadMoreAsync(bool forceRefresh = false)
    {
        if (disposed || favoritesOnly || context is not { } request || active is not { IsLoading: false, HasMore: true } state) return;
        using var operation = Operation.Begin(this);
        var token = request.Token;
        var version = state.BeginLoad();
        state.ErrorMessage = null;
        Refresh();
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
        catch (Exception ex)
        {
            if (ReferenceEquals(request, context) && state.IsCurrentLoad(version))
            {
                state.Initialized = true;
                state.ErrorMessage = ex.Message;
                Notice?.Invoke(ex.Message, true);
            }
        }
        finally { state.CompleteLoad(version); if (ReferenceEquals(request, context)) Refresh(); }
    }

    public Task ShowFavoritesAsync() => ShowFavoritesAsync(notifyRefresh: false);

    private async Task ShowFavoritesAsync(bool notifyRefresh)
    {
        if (disposed) return;
        using var operation = Operation.Begin(this);
        var request = StartBrowseRequest();
        var token = request.Token;
        favoritesOnly = true;
        favoritesStatus = WMTemplateMarketplaceStatus.Succeeded;
        favoritesError = null;
        SetSearchText(favoriteSearch);
        ArrangeResponsiveContent();
        var state = new WMTemplateMarketFeedState(feeds.SelectedCategory, "") { IsLoading = true, HasMore = false }; active = state; Refresh();
        try
        {
            var result = await market.GetFavoritesAsync(token);
            token.ThrowIfCancellationRequested();
            favoritesStatus = result.Status;
            if (!result.IsSuccess)
            {
                favoritesError = result.Message ?? "收藏列表加载失败。";
                favoriteItems.Clear();
                Report(result.Status, favoritesError);
                return;
            }
            favoritesError = null;
            favorites.Clear();
            favoriteItems.Clear();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in result.Items)
            {
                if (string.IsNullOrWhiteSpace(item.WatermarkId) || !seen.Add(item.WatermarkId)) continue;
                favorites.Add(item.WatermarkId);
                favoriteItems.Add(item);
            }
            state.AppendUnique(favoriteItems);
            state.Initialized = true;
            if (notifyRefresh) Notice?.Invoke("收藏列表已刷新。", false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (ReferenceEquals(request, context))
            {
                favoritesStatus = WMTemplateMarketplaceStatus.Failed;
                favoritesError = ex.Message;
                Notice?.Invoke(ex.Message, true);
            }
        }
        finally { state.IsLoading = false; if (ReferenceEquals(request, context)) Refresh(); }
    }

    public void RefreshAccount()
    {
        if (disposed) return;
        accountVersion++;
        favorites.Clear();
        favoriteItems.Clear();
        favoritesError = null;
        favoritesStatus = WMTemplateMarketplaceStatus.Succeeded;
        if (deactivated) return;
        if (favoritesOnly) _ = ShowFavoritesAsync();
        else Refresh();
    }
    public void RefreshDownloads()
    {
        feeds.ReconcileDownloads(isDownloaded);
        Refresh();
    }
    public void ResetPreviewCache()
    {
        if (disposed) return;
        foreach (var card in marketCards.Values) card.ReleasePreview();
        images.Clear();
        if (IsEffectivelyVisible) Refresh();
        else ClearCards();
    }

    private void Report(WMTemplateMarketplaceStatus status, string message)
    { if (disposed) return; Notice?.Invoke(message, status != WMTemplateMarketplaceStatus.Succeeded); if (!deactivated && status == WMTemplateMarketplaceStatus.LoginRequired) LoginRequested?.Invoke(); }
    private bool IsDownloaded(string id) => isDownloaded(id) || feeds.IsDownloaded(id);

    private IReadOnlyList<WMZipedTemplate> GetDisplayItems()
    {
        if (!favoritesOnly) return active?.Items ?? [];
        if (active?.IsLoading == true) return [];
        var query = favoriteSearch.Trim();
        if (string.IsNullOrEmpty(query)) return favoriteItems;
        return favoriteItems.Where(item =>
            (item.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) == true) ||
            (item.Desc?.Contains(query, StringComparison.OrdinalIgnoreCase) == true) ||
            (item.UserDisplayName?.Contains(query, StringComparison.OrdinalIgnoreCase) == true) ||
            (item.Tags?.Any(tag => tag?.Contains(query, StringComparison.OrdinalIgnoreCase) == true) == true)).ToArray();
    }

    private void SetSearchText(string value)
    {
        syncingSearch = true;
        try { search.Text = value; }
        finally { syncingSearch = false; }
    }

    private Task BrowseMarketAsync() => BrowseMarketRequested is not null
        ? BrowseMarketRequested()
        : ActivateAsync(feeds.SelectedCategory, feeds.Search);

    private async Task DownloadAsync(WMZipedTemplate item, Button origin)
    {
        if (disposed || deactivated || downloading is not null || IsDownloaded(item.WatermarkId)) return;
        using var operation = Operation.Begin(this);
        var previousFeed = active;
        var restoreFocus = origin.IsFocused;
        var cancelled = false;
        downloading = item.WatermarkId; Refresh();
        try
        {
            var result = await market.DownloadAsync(item, lifetime.Token);
            cancelled = result.Status == WMTemplateMarketplaceStatus.Cancelled;
            if (disposed || cancelled) return;
            Report(result.Status, result.Message ?? (result.IsSuccess ? "模板已下载到我的模板。" : "模板下载失败。"));
            if (result.IsSuccess)
            {
                feeds.MarkDownloaded(item.WatermarkId);
                if (Downloaded is not null)
                {
                    await Downloaded();
                    feeds.ReconcileDownloads(isDownloaded);
                }
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) { if (!disposed) Notice?.Invoke(ex.Message, true); }
        finally
        {
            downloading = null;
            if (!disposed)
            {
                Refresh();
                if (cancelled && restoreFocus && ReferenceEquals(active, previousFeed)
                    && origin.IsEffectivelyVisible && origin.IsEffectivelyEnabled)
                    origin.Focus();
            }
        }
    }
    private async Task FavoriteAsync(WMZipedTemplate item)
    {
        if (disposed || !favoriteUpdates.Add(item.WatermarkId)) return;
        using var operation = Operation.Begin(this);
        var account = accountVersion;
        var favorite = !favorites.Contains(item.WatermarkId); Refresh();
        try
        {
            var result = await market.SetFavoriteAsync(item, favorite, lifetime.Token);
            if (disposed || account != accountVersion) return;
            if (result.IsSuccess)
            {
                if (favorite)
                {
                    favorites.Add(item.WatermarkId);
                    if (!favoriteItems.Any(value => string.Equals(value.WatermarkId, item.WatermarkId, StringComparison.OrdinalIgnoreCase)))
                        favoriteItems.Insert(0, item);
                }
                else
                {
                    favorites.Remove(item.WatermarkId);
                    favoriteItems.RemoveAll(value => string.Equals(value.WatermarkId, item.WatermarkId, StringComparison.OrdinalIgnoreCase));
                    if (favoritesOnly) active?.Items.RemoveAll(value => string.Equals(value.WatermarkId, item.WatermarkId, StringComparison.OrdinalIgnoreCase));
                }
            }
            Report(result.Status, result.Message ?? (result.IsSuccess ? favorite ? "已收藏模板。" : "已取消收藏。" : "收藏状态更新失败。"));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) { if (!disposed && account == accountVersion) Notice?.Invoke(ex.Message, true); }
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

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        CancelBrowseRequest();
        lifetime.Cancel();
        ClearCards();
        images.Dispose();
        lifetime.Dispose();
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
