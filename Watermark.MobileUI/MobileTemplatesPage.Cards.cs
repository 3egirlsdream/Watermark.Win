using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

public sealed partial class MobileTemplatesPage
{
    private readonly List<ImageSlot> detailImages=[];
    private void BuildCards()
    {
        if(disposed)return;cardVersion++;
        foreach(var slot in imageSlots)slot.Image.Source=null;
        imageSlots.Clear();cards.Children.Clear();contents.Children.Clear();ReleaseUnusedLocalImages();
        var generation=cardVersion;
        if(Tab==MobileTemplateTab.Local)
        {
            foreach(var item in library.Library.Templates.Where(x=>string.IsNullOrWhiteSpace(localSearch)||(x.Canvas.Name??"").Contains(localSearch.Trim(),StringComparison.OrdinalIgnoreCase)))
            {
                var card=Card(item.Canvas.Name,LocalType(item.Canvas),item.Src,true,item.ID);
                card.Click+=(_,_)=>{if(generation==cardVersion&&IsCurrent&&!acting)OpenLocalDetails(item);};cards.Children.Add(card);
            }
            contents.Children.Add(cards);
            if(cards.Children.Count==0){Empty(loadingLocal?"正在加载模板…":string.IsNullOrWhiteSpace(localSearch)?"还没有本地模板，创建自己的模板，或从市场下载一个开始。":"没有找到相关模板");if(!loadingLocal&&string.IsNullOrWhiteSpace(localSearch)){var create=TextButton("新建第一个模板","新建模板");create.Click+=(_,_)=>PendingAction=CreateTemplateAsync();contents.Children.Add(create);}}
        }
        else
        {
            var all=Tab==MobileTemplateTab.Market?active?.Items??[]:favorites;
            var filtered=all.Where(x=>Tab!=MobileTemplateTab.Favorites||string.IsNullOrWhiteSpace(favoriteSearch)||(x.Name??"").Contains(favoriteSearch.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
            WMZipedTemplate? hero=null;
            if(Tab==MobileTemplateTab.Market&&active is {} state)
            {
                var selection=featured.GetValue(state,_=>new());
                if(selection.Id is null){hero=WMTemplateMarketFeatureSelector.Pick(filtered,state.Keyword);selection.Id=hero?.WatermarkId;}
                else hero=filtered.FirstOrDefault(x=>string.Equals(x.WatermarkId,selection.Id,StringComparison.OrdinalIgnoreCase));
                if(hero is not null)contents.Children.Add(FeaturedCard(hero,generation));
                contents.Children.Add(MobileVisuals.Text(string.IsNullOrWhiteSpace(state.Keyword)?state.Category switch{WMTemplateMarketCategory.Popular=>"热门作品",WMTemplateMarketCategory.Latest=>"最新上架",WMTemplateMarketCategory.Collage=>"更多拼图",_=>"更多灵感"}:"搜索结果",14,weight:FontWeight.Bold));
            }
            foreach(var item in WMTemplateMarketFeatureSelector.WithoutFeatured(filtered,hero))
            {
                var card=Card(CloudName(item),Creator(item),item.Src,false,item.WatermarkId,item.Recommend&&(Tab==MobileTemplateTab.Favorites||feeds.SelectedCategory!=WMTemplateMarketCategory.Recommended),Downloaded(item),item.UserDisplayName=="DFM Official");
                card.Click+=(_,_)=>{if(generation==cardVersion&&IsCurrent&&!acting)OpenCloudDetails(item);};cards.Children.Add(card);
            }
            contents.Children.Add(cards);
            var loading=Tab==MobileTemplateTab.Market?active?.IsLoading==true:loadingFavorites;
            var error=Tab==MobileTemplateTab.Market?active?.ErrorMessage:favoriteError;
            if(loading)Empty("正在加载模板…");
            else if(error is not null){Empty(error);var retry=TextButton("重试加载模板","重试");retry.Click+=(_,_)=>PendingLoad=RefreshAsync();contents.Children.Add(retry);}
            else if(filtered.Length==0)Empty(Tab==MobileTemplateTab.Favorites?"暂无收藏模板":"没有找到相关模板");
            more.IsVisible=Tab==MobileTemplateTab.Market&&active is{HasMore:true,Initialized:true,IsLoading:false};more.IsEnabled=!acting;contents.Children.Add(more);
        }
        Resize();QueueVisibleImages();
        void Empty(string text){var label=MobileVisuals.Text(text,12,MobileVisuals.Muted);label.Margin=new(0,24);label.HorizontalAlignment=HorizontalAlignment.Center;label.TextWrapping=TextWrapping.Wrap;contents.Children.Add(label);}
    }
    private Button Card(string? title,string subtitle,string? url,bool local,string id,bool recommended=false,bool downloaded=false,bool verified=false)
    {
        var image=new Image{Stretch=Stretch.Uniform};var stage=new Grid();stage.Children.Add(image);
        if(recommended)stage.Children.Add(Badge("sparkle","#FF6948",HorizontalAlignment.Left));
        if(downloaded)stage.Children.Add(Badge("check","#155FCF",HorizontalAlignment.Right));
        var preview=new Border{Child=stage,Background=MobileVisuals.Brush("#EEF0F4"),BorderBrush=MobileVisuals.Divider,BorderThickness=new(1),CornerRadius=new(13),ClipToBounds=true};
        var body=new StackPanel{Spacing=5};body.Children.Add(preview);var name=MobileVisuals.Text(title??"未命名模板",12,weight:FontWeight.Bold);name.TextTrimming=TextTrimming.CharacterEllipsis;body.Children.Add(name);body.Children.Add(CreatorLine(subtitle,verified));
        var card=MobileVisuals.Button("查看模板 "+title,body);card.Padding=new(0);card.Background=Brushes.Transparent;card.BorderThickness=new(0);card.HorizontalContentAlignment=HorizontalAlignment.Stretch;card.VerticalContentAlignment=VerticalAlignment.Top;
        imageSlots.Add(new(card,image,url??"",local,id));return card;
    }
    private static Border Badge(string icon,string color,HorizontalAlignment alignment)=>new(){Child=MobileVisuals.Icon(icon,12,Brushes.White),Background=MobileVisuals.Brush(color),Width=20,Height=20,CornerRadius=new(10),HorizontalAlignment=alignment,VerticalAlignment=VerticalAlignment.Top,Margin=new(7)};
    private Button FeaturedCard(WMZipedTemplate item,long generation)
    {
        var body=new StackPanel{Spacing=8};var ribbon=MobileVisuals.Text(feeds.SelectedCategory switch{WMTemplateMarketCategory.Popular=>"人气精选",WMTemplateMarketCategory.Latest=>"新作推荐",WMTemplateMarketCategory.Collage=>"拼图精选",_=>"本周精选"},9.92,MobileVisuals.Brush("#FF6948"),FontWeight.Bold);
        body.Children.Add(new Border{Child=ribbon,Background=MobileVisuals.Brush("#FFF0EB"),Padding=new(10,5),HorizontalAlignment=HorizontalAlignment.Left});
        var image=new Image{Stretch=Stretch.Uniform};body.Children.Add(new Border{Child=image,Margin=new(9,0),CornerRadius=new(5),ClipToBounds=true,Background=MobileVisuals.Brush("#F8F9FB")});
        var footer=new Grid{ColumnDefinitions=new("*,56"),ColumnSpacing=8,MinHeight=56,Margin=new(11,0,9,9)};var labels=new StackPanel{Spacing=4,VerticalAlignment=VerticalAlignment.Center};labels.Children.Add(MobileVisuals.Text(item.Name??"未命名模板",13.44,weight:FontWeight.Bold));labels.Children.Add(CreatorLine(Creator(item)+" · "+Downloads(item.DownloadTimes)+" 次下载",item.UserDisplayName=="DFM Official"));footer.Children.Add(labels);
        var view=MobileVisuals.Text("查看",11,MobileVisuals.Primary);view.HorizontalAlignment=HorizontalAlignment.Center;var frame=new Border{Child=view,BorderBrush=MobileVisuals.Primary,BorderThickness=new(1),CornerRadius=new(9),MinHeight=28,VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(frame,1);footer.Children.Add(frame);body.Children.Add(footer);
        var card=MobileVisuals.Button("查看精选模板 "+item.Name,body);card.Tag="featured";card.Padding=new(0);card.Background=Brushes.White;card.BorderBrush=MobileVisuals.Divider;card.BorderThickness=new(1);card.CornerRadius=new(10);card.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        card.Click+=(_,_)=>{if(generation==cardVersion&&IsCurrent&&!acting)OpenCloudDetails(item);};imageSlots.Add(new(card,image,item.Src??"",false,item.WatermarkId));return card;
    }
    private static string Creator(WMZipedTemplate item)=>string.IsNullOrWhiteSpace(item.UserDisplayName)?"轻影创作者":item.UserDisplayName;
    private static string CloudName(WMZipedTemplate item)=>item.Name??item.Desc??"未命名模板";
    private static Control CreatorLine(string text,bool verified)
    {
        var row=new Grid{ColumnDefinitions=new(verified?"Auto,*":"*"),ColumnSpacing=3};var label=MobileVisuals.Text(text,10,MobileVisuals.Muted);label.TextTrimming=TextTrimming.CharacterEllipsis;
        row.Children.Add(label);if(verified){Grid.SetColumn(label,1);row.Children.Add(MobileVisuals.Icon("seal-check",12,MobileVisuals.Primary));}return row;
    }
    private static string Downloads(int value)=>value>=10000?$"{value/10000d:0.#}万":value>=1000?$"{value/1000d:0.#}k":value.ToString();
    private static string LocalType(WMCanvas canvas)=>$"{(canvas.CanvasSizing.Mode==WMCanvasSizingMode.FollowPrimary?"跟随主图":"固定画布")} · {WMPosterAssetSlots.OrderedPhotoSlots(canvas).Count} 槽";
    private bool Downloaded(WMZipedTemplate item)=>feeds.IsDownloaded(item.WatermarkId)||library.Library.Templates.Any(x=>string.Equals(x.ID,item.WatermarkId,StringComparison.OrdinalIgnoreCase));
    private void QueueVisibleImages()
    {
        if(disposed||imagesQueued)return;imagesQueued=true;Dispatcher.UIThread.Post(()=>{imagesQueued=false;if(!disposed&&IsCurrent&&!(Tab==MobileTemplateTab.Market&&restoringMarket))UpdateVisibleImages();},DispatcherPriority.Loaded);
    }
    private void UpdateVisibleImages()
    {
        var wanted=new List<ImageSlot>();
        foreach(var slot in imageSlots)
        {
            var point=slot.Owner.TranslatePoint(new Point(),scroll);var visible=point is {} p&&p.Y+slot.Owner.Bounds.Height>=-200&&p.Y<=scroll.Bounds.Height+200;
            if(visible)wanted.Add(slot);else{slot.Image.Source=null;slot.Requested=false;slot.RequestVersion++;}
        }
        wanted.AddRange(detailImages);ReleaseUnusedLocalImages();
        // Clear borrowed image references before the URL cache evicts their pixels.
        remoteImages.SetVisibleUrls(wanted.Where(x=>!x.Local).Select(x=>x.Url));
        foreach(var slot in wanted)
        {
            if(slot.Requested)continue;slot.Requested=true;
            if(slot.Local)
            {
                if(string.IsNullOrEmpty(slot.Url)){if(slot.TemplateId is{} id)_=library.Library.EnsurePreviewAsync(id);continue;}
                try{if(!localLeases.TryGetValue(slot.Url,out var lease)){lease=localImages.Acquire(slot.Url,()=>library.Surfaces.OpenRead(slot.Url));if(lease is not null)localLeases[slot.Url]=lease;}slot.Image.Source=lease?.Bitmap;}catch(IOException){}catch(ArgumentException){}
            }
            else if(!string.IsNullOrWhiteSpace(slot.Url))Track(SetRemoteAsync(slot,++slot.RequestVersion));
        }
    }
    private async Task SetRemoteAsync(ImageSlot slot,long request)
    {
        try{var pixels=await remoteImages.GetAsync(slot.Url,lifetime.Token);if(!disposed&&IsCurrent&&slot.Requested&&slot.RequestVersion==request&&(imageSlots.Contains(slot)||detailImages.Contains(slot)))slot.Image.Source=pixels;}
        catch(OperationCanceledException){}catch(Exception){/* A failed remote thumbnail keeps its neutral placeholder. */}
    }
    private void ReleaseUnusedLocalImages()
    {
        var visible=imageSlots.Concat(detailImages).Where(x=>x.Image.Source is not null).Select(x=>x.Url).ToHashSet(StringComparer.Ordinal);
        foreach(var key in localLeases.Keys.Where(x=>!visible.Contains(x)).ToArray()){localLeases[key].Dispose();localLeases.Remove(key);}
    }
}
