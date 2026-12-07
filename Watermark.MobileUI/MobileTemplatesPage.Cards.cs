using Watermark.Avalonia.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

public sealed partial class MobileTemplatesPage
{
    private readonly List<ImageSlot> detailImages = [];

    private void BuildCards()
    {
        if (disposed) return;
        cardVersion++;
        statePanel.IsVisible = false;
        while (statePanel.Children.Count > 1) statePanel.Children.RemoveAt(statePanel.Children.Count - 1);

        if (Tab == MobileTemplateTab.Local)
        {
            var models = new List<MobileTemplateCardModel>();
            foreach (var item in library.Library.Templates.Where(x => string.IsNullOrWhiteSpace(localSearch) ||
                (x.Canvas.Name ?? "").Contains(localSearch.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                var slots = WMPosterAssetSlots.OrderedPhotoSlots(item.Canvas).Count;
                var sizing = item.Canvas.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary ? "跟随主图" : "固定画布";
                models.Add(new MobileTemplateCardModel(
                    Id: item.ID,
                    Title: string.IsNullOrWhiteSpace(item.Canvas.Name) ? "未命名模板" : item.Canvas.Name,
                    Subtitle: $"{sizing} · {slots} 槽",
                    ImageUrl: item.Src,
                    IsLocal: true,
                    Recommended: false,
                    Downloaded: false,
                    Verified: false,
                    CornerTag: sizing,
                    MetaRight: $"{slots} 槽",
                    LocalItem: item));
            }
            more.IsVisible = false;
            list.Present(null, null, models);
            if (models.Count == 0)
            {
                ShowState(loadingLocal ? "正在加载模板…" : string.IsNullOrWhiteSpace(localSearch)
                    ? "还没有本地模板，创建自己的模板，或从市场下载一个开始。" : "没有找到相关模板");
                if (!loadingLocal && string.IsNullOrWhiteSpace(localSearch))
                {
                    var create = TextButton("新建第一个模板", "新建模板");
                    MobileMotion.SurfaceButton(create);
                    create.CornerRadius = new(20); create.MinHeight = 40; create.Padding = new(22, 0);
                    create.Background = MobileVisuals.CtaDark;
                    if (create.Content is TextBlock tb) { tb.Foreground = Brushes.White; tb.FontWeight = FontWeight.SemiBold; }
                    create.Click += (_, _) => PendingAction = CreateTemplateAsync();
                    statePanel.Children.Add(create);
                }
            }
        }
        else
        {
            var all = Tab == MobileTemplateTab.Market ? active?.Items ?? [] : favorites;
            var filtered = all.Where(x => Tab != MobileTemplateTab.Favorites || string.IsNullOrWhiteSpace(favoriteSearch) ||
                (x.Name ?? "").Contains(favoriteSearch.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();

            WMZipedTemplate? hero = null;
            MobileTemplateCardModel? featuredModel = null;
            string? sectionHeading = null;
            if (Tab == MobileTemplateTab.Market && active is { } state)
            {
                var selection = featured.GetValue(state, _ => new());
                if (selection.Id is null)
                {
                    hero = WMTemplateMarketFeatureSelector.Pick(filtered, state.Keyword);
                    selection.Id = hero?.WatermarkId;
                }
                else
                {
                    hero = filtered.FirstOrDefault(x => string.Equals(x.WatermarkId, selection.Id, StringComparison.OrdinalIgnoreCase));
                }
                if (hero is not null)
                {
                    var ribbon = feeds.SelectedCategory switch
                    {
                        WMTemplateMarketCategory.Popular => "人气精选",
                        WMTemplateMarketCategory.Latest => "新作推荐",
                        WMTemplateMarketCategory.Collage => "拼图精选",
                        _ => "本周精选"
                    };
                    featuredModel = new MobileTemplateCardModel(
                        Id: hero.WatermarkId,
                        Title: CloudName(hero),
                        Subtitle: Creator(hero),
                        ImageUrl: hero.Src,
                        IsLocal: false,
                        Recommended: hero.Recommend,
                        Downloaded: Downloaded(hero),
                        Verified: hero.UserDisplayName == "DFM Official",
                        CornerTag: null,
                        MetaRight: Downloads(hero.DownloadTimes),
                        IsFeatured: true,
                        FeaturedRibbon: ribbon,
                        CloudItem: hero);
                }
                if (filtered.Length > 0)
                {
                    sectionHeading = string.IsNullOrWhiteSpace(state.Keyword)
                        ? state.Category switch
                        {
                            WMTemplateMarketCategory.Popular => "热门作品",
                            WMTemplateMarketCategory.Latest => "最新上架",
                            WMTemplateMarketCategory.Collage => "更多拼图",
                            _ => "更多灵感"
                        }
                        : "搜索结果";
                }
            }

            var models = new List<MobileTemplateCardModel>(filtered.Length);
            foreach (var item in WMTemplateMarketFeatureSelector.WithoutFeatured(filtered, hero))
            {
                models.Add(new MobileTemplateCardModel(
                    Id: item.WatermarkId,
                    Title: CloudName(item),
                    Subtitle: Creator(item),
                    ImageUrl: item.Src,
                    IsLocal: false,
                    Recommended: item.Recommend && (Tab == MobileTemplateTab.Favorites || feeds.SelectedCategory != WMTemplateMarketCategory.Recommended),
                    Downloaded: Downloaded(item),
                    Verified: item.UserDisplayName == "DFM Official",
                    CornerTag: null,
                    MetaRight: item.DownloadTimes > 0 ? Downloads(item.DownloadTimes) : null,
                    CloudItem: item));
            }

            more.IsVisible = Tab == MobileTemplateTab.Market && active is { HasMore: true, Initialized: true, IsLoading: false };
            more.IsEnabled = !acting;
            list.Present(featuredModel, sectionHeading, models);

            var loading = Tab == MobileTemplateTab.Market ? active?.IsLoading == true : loadingFavorites;
            var error = Tab == MobileTemplateTab.Market ? active?.ErrorMessage : favoriteError;
            if (filtered.Length == 0)
            {
                if (loading) ShowState("正在加载模板…");
                else if (error is not null)
                {
                    ShowState(error);
                    var retry = TextButton("重试加载模板", "重试");
                    MobileMotion.SurfaceButton(retry);
                    retry.CornerRadius = new(20); retry.MinHeight = 40; retry.Padding = new(22, 0);
                    MobileVisuals.BindToken(retry, global::Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "SurfaceBrush");
                    retry.Click += (_, _) => PendingLoad = RefreshAsync();
                    statePanel.Children.Add(retry);
                }
                else ShowState(Tab == MobileTemplateTab.Favorites ? "暂无收藏模板" : "没有找到相关模板");
            }
        }
        Resize();
        QueueVisibleImages();

        void ShowState(string message)
        {
            stateText.Text = message;
            statePanel.IsVisible = true;
        }
    }

    private void OnCardActivated(MobileTemplateCardModel model)
    {
        if (!IsCurrent || acting) return;
        if (model.LocalItem is { } local) OpenLocalDetails(local);
        else if (model.CloudItem is { } cloud) OpenCloudDetails(cloud);
    }

    private async Task<NativePreviewBitmapCache.Lease?> LoadLocalCardBitmapAsync(MobileTemplateCardModel model, CancellationToken token)
    {
        if (disposed || !IsCurrent || token.IsCancellationRequested) return null;
        if (string.IsNullOrEmpty(model.ImageUrl))
        {
            Track(library.Library.EnsurePreviewAsync(model.Id));
            return null;
        }

        var url = model.ImageUrl;
        var decode = localImages.AcquirePhotoThumbnailAsync(url, () => library.Surfaces.OpenRead(url), 960, token, deferColdRead: true);
        Track(decode);
        return await decode;
    }

    private async Task<Bitmap?> LoadRemoteCardBitmapAsync(string url, CancellationToken token)
    {
        if (disposed || !IsCurrent) return null;
        var task = remoteImages.GetAsync(url, lifetime.Token);
        Track(task);
        return await task.WaitAsync(token);
    }

    private static string Creator(WMZipedTemplate item) => string.IsNullOrWhiteSpace(item.UserDisplayName) ? "轻影创作者" : item.UserDisplayName;
    private static string CloudName(WMZipedTemplate item) => item.Name ?? item.Desc ?? "未命名模板";
    private static string Downloads(int value) => value >= 10000 ? $"{value / 10000d:0.#}万" : value >= 1000 ? $"{value / 1000d:0.#}k" : value.ToString();
    private bool Downloaded(WMZipedTemplate item) => feeds.IsDownloaded(item.WatermarkId) || library.Library.Templates.Any(x => string.Equals(x.ID, item.WatermarkId, StringComparison.OrdinalIgnoreCase));

    private void QueueVisibleImages()
    {
        if (disposed || imagesQueued) return;
        imagesQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            imagesQueued = false;
            if (!disposed && IsCurrent && !(Tab == MobileTemplateTab.Market && restoringMarket))
                UpdateVisibleImages();
        }, DispatcherPriority.Loaded);
    }

    private void UpdateVisibleImages()
    {
        list.RefreshVisibleImages();
        SyncRemoteVisibleUrls();
        ReleaseUnusedLocalImages();
        foreach (var slot in detailImages)
        {
            if (slot.Requested) continue;
            slot.Requested = true;
            if (slot.Local)
            {
                if (string.IsNullOrEmpty(slot.Url))
                {
                    if (slot.TemplateId is { } id) _ = library.Library.EnsurePreviewAsync(id);
                    continue;
                }
                try
                {
                    if (!localLeases.TryGetValue(slot.Url, out var lease))
                    {
                        lease = localImages.Acquire(slot.Url, () => library.Surfaces.OpenRead(slot.Url));
                        if (lease is not null) localLeases[slot.Url] = lease;
                    }
                    slot.Image.Source = lease?.Bitmap;
                }
                catch (IOException) { }
                catch (ArgumentException) { }
            }
            else if (!string.IsNullOrWhiteSpace(slot.Url))
            {
                Track(SetRemoteDetailAsync(slot, ++slot.RequestVersion));
            }
        }
    }

    private void SyncRemoteVisibleUrls()
    {
        var urls = lastVisibleRemoteUrls.Concat(detailImages.Where(x => !x.Local && !string.IsNullOrWhiteSpace(x.Url)).Select(x => x.Url));
        remoteImages.SetVisibleUrls(urls);
    }

    private async Task SetRemoteDetailAsync(ImageSlot slot, long request)
    {
        try
        {
            var pixels = await remoteImages.GetAsync(slot.Url, lifetime.Token);
            if (!disposed && IsCurrent && slot.Requested && slot.RequestVersion == request && detailImages.Contains(slot))
                slot.Image.Source = pixels;
        }
        catch (OperationCanceledException) { }
        catch (Exception) { }
    }

    private void ReleaseUnusedLocalImages()
    {
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var slot in detailImages)
        {
            if (slot.Local && !string.IsNullOrEmpty(slot.Url)) keep.Add(slot.Url);
        }
        foreach (var key in localLeases.Keys.Where(x => !keep.Contains(x)).ToArray())
        {
            localLeases[key].Dispose();
            localLeases.Remove(key);
        }
    }
}
