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
            var models = library.Library.Templates
                .Where(x => string.IsNullOrWhiteSpace(localSearch) ||
                    (x.Canvas.Name ?? "").Contains(localSearch.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(MobileTemplateCardBuilder.Local)
                .ToList();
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
                    featuredModel = MobileTemplateCardBuilder.Cloud(
                        hero, Downloaded(hero), hero.Recommend,
                        isFeatured: true,
                        featuredRibbon: MobileTemplateCardBuilder.FeaturedRibbon(feeds.SelectedCategory));
                }
                if (filtered.Length > 0)
                    sectionHeading = MobileTemplateCardBuilder.SectionHeading(state.Category, state.Keyword);
            }

            var models = WMTemplateMarketFeatureSelector.WithoutFeatured(filtered, hero)
                .Select(item => MobileTemplateCardBuilder.Cloud(
                    item, Downloaded(item),
                    item.Recommend && (Tab == MobileTemplateTab.Favorites || feeds.SelectedCategory != WMTemplateMarketCategory.Recommended)))
                .ToList();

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

    private static string Creator(WMZipedTemplate item) => MobileTemplateCardBuilder.Creator(item);
    private static string CloudName(WMZipedTemplate item) => MobileTemplateCardBuilder.CloudName(item);
    private static string Downloads(int value) => MobileTemplateCardBuilder.Downloads(value);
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
