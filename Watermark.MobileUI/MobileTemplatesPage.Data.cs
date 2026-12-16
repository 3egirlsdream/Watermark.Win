using Avalonia;
using Avalonia.Threading;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

public sealed partial class MobileTemplatesPage
{
    public Task ActivateMarketAsync(WMTemplateMarketCategory category,string keyword,bool refresh=false)=>RunTracked(async()=>
    {
        if(disposed||acting||Tab!=MobileTemplateTab.Market||!Enum.IsDefined(category))return;
        if(!restoringMarket&&active is not null&&context is{IsCancellationRequested:false})active.ScrollTop=scroll.Offset.Y;
        CloseDetails();CancelContext();feeds.SelectedCategory=category;feeds.Search=keyword??"";
        syncingSearch=true;search.Text=feeds.Search;syncingSearch=false;
        active=feeds.GetOrCreate(category,feeds.Search);if(refresh){active.Reset();featured.Remove(active);}
        context=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);var restore=active.ScrollTop;restoringMarket=true;
        var state=active;var owner=contextVersion;
        Dispatcher.UIThread.Post(()=>{if(!disposed&&owner==contextVersion&&ReferenceEquals(active,state)){scroll.UpdateLayout();scroll.Offset=new(0,restore);restoringMarket=false;QueueVisibleImages();}},DispatcherPriority.Loaded);
        // Restore before BuildCards queues visible-image work; a thumbnail completion must not precede restoration.
        RefreshChrome();BuildCards();
        if(!state.Initialized)await LoadMarketPageAsync(state,owner,context.Token,refresh);
    });

    public Task LoadMoreAsync()=>RunTracked(async()=>
    {
        if(disposed||acting||Tab!=MobileTemplateTab.Market||active is not {HasMore:true,IsLoading:false} state||context is null)return;
        await LoadMarketPageAsync(state,contextVersion,context.Token,false);
    });

    private async Task LoadMarketPageAsync(WMTemplateMarketFeedState state,long owner,CancellationToken token,bool refresh)
    {
        var version=state.BeginLoad();
        if(!state.Initialized){RefreshChrome();BuildCards();}
        else { headerAction.IsEnabled=false; more.IsEnabled=false; }
        bool Current()=>!disposed&&!token.IsCancellationRequested&&owner==contextVersion&&ReferenceEquals(active,state)&&state.IsCurrentLoad(version)&&Tab==MobileTemplateTab.Market;
        try
        {
            var result=await market.SearchAsync(new(state.Category,state.Keyword,state.NextStart,20,refresh),token);
            if(!Current())return;
            if(!result.IsSuccess){state.ErrorMessage=result.Message??"模板加载失败，请重试。";return;}
            state.AppendUnique(result.Items);state.NextStart=result.NextStart;state.HasMore=result.HasMore;
            state.Initialized=true;state.ErrorMessage=null;state.LastLoadedAtUtc=DateTimeOffset.UtcNow;
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(Current())state.ErrorMessage=ex.Message;}
        finally{state.CompleteLoad(version);if(!disposed&&owner==contextVersion){RefreshChrome();BuildCards();}}
    }

    public Task LoadFavoritesAsync(bool refresh=false)=>RunTracked(async()=>
    {
        if(disposed||acting||Tab!=MobileTemplateTab.Favorites||loadingFavorites)return;
        if(favoritesLoaded&&!refresh){BuildCards();return;}
        CancelContext();context=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);var token=context.Token;var owner=contextVersion;
        loadingFavorites=true;favoriteError=null;BuildCards();
        bool Current()=>!disposed&&!token.IsCancellationRequested&&owner==contextVersion&&Tab==MobileTemplateTab.Favorites;
        try
        {
            var result=await market.GetFavoritesAsync(token);if(!Current())return;
            if(!result.IsSuccess){favoriteError=result.Message??"收藏加载失败，请重试。";return;}
            favorites.Clear();favorites.AddRange(result.Items.DistinctBy(x=>x.WatermarkId,StringComparer.OrdinalIgnoreCase));
            favoriteIds.Clear();favoriteIds.UnionWith(favorites.Select(x=>x.WatermarkId));favoritesLoaded=true;
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(Current())favoriteError=ex.Message;}
        finally{if(Current()){loadingFavorites=false;BuildCards();}}
    });
}
