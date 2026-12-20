using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

public sealed partial class MobileTemplatesPage
{
    private Grid? detailPanel;
    private long detailVersion;
    private readonly List<Button> detailCommands=[];
    public void OpenLocalDetails(WMTemplateList item)
    {
        if(!IsCurrent||acting)return;CloseDetails();selectedLocal=item;ShowDetails();
    }
    public void OpenCloudDetails(WMZipedTemplate item)
    {
        if(!IsCurrent||acting)return;CloseDetails();selectedCloud=item;ShowDetails();
    }
    private void ShowDetails()
    {
        detailPanel=new(){RowDefinitions=new("*,Auto,Auto"),RowSpacing=12,Margin=new(16,4,16,16)};
        var session=shell.Dialogs.Show<bool>(detailPanel,Bounds.Width<720,()=>disposed||!acting,DetailAppearance());detail=session;
        RefreshDetails();Track(ObserveDetailsAsync());
        async Task ObserveDetailsAsync(){await session.Result;if(ReferenceEquals(detail,session)){ClearDetailImages();detail=null;detailPanel=null;selectedLocal=null;selectedCloud=null;detailCommands.Clear();QueueVisibleImages();}}
    }
    private MobileOverlayAppearance DetailAppearance() => new(
        Bounds.Width < 720 ? new(26, 26, 0, 0) : new(22),
        Gallery.MobileGalleryUi.ResolveResource(this, "SurfaceElevatedBrush", MobileVisuals.Surface),
        560);
    private void RefreshDetails()
    {
        if (detailPanel is null) return;
        detailVersion++; ClearDetailImages(); detailPanel.Children.Clear(); detailCommands.Clear();
        var image = new Image { Stretch = Stretch.Uniform, Margin = new(8) };
        var preview = new Border { Child = image, CornerRadius = new(16), ClipToBounds = true };
        MobileVisuals.BindToken(preview, Border.BackgroundProperty, "SurfaceMutedBrush");
        detailPanel.Children.Add(preview);
        var texts = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(MobileVisuals.Text(selectedLocal?.Canvas.Name ?? (selectedCloud is { } selected ? CloudName(selected) : "未命名模板"), 16.5, weight: FontWeight.Bold));
        texts.Children.Add(MobileVisuals.Text(selectedLocal is not null ? "本地模板" : $"{Creator(selectedCloud!)} · {Downloads(selectedCloud!.DownloadTimes)} 次下载", 12, MobileVisuals.Muted));
        Grid.SetRow(texts, 1); detailPanel.Children.Add(texts);
        var actions = new Grid { ColumnDefinitions = new(selectedLocal is not null ? "1.5*,*,*" : "1.45*,*"), ColumnSpacing = 8 };
        if (selectedLocal is { } local)
        {
            actions.Children.Add(DetailButton("使用模板", "使用模板", "image", () => UseLocalAsync(local.ID), true));
            var edit = DetailButton("编辑模板", "编辑", "pencil", () => EditLocalAsync(local.ID)); Grid.SetColumn(edit, 1); actions.Children.Add(edit);
            var delete = DetailButton("删除模板", "删除", "trash", () => DeleteLocalAsync(local.ID), danger: true); Grid.SetColumn(delete, 2); actions.Children.Add(delete);
            detailImages.Add(new(preview, image, local.Src ?? "", true, local.ID));
        }
        else if (selectedCloud is { } cloud)
        {
            var downloaded = Downloaded(cloud);
            var upgradeRequired = !downloaded && !WMTemplateFeatureLevels.IsSupported(cloud.RequiredFeatureLevel);
            var ctaName = downloaded ? "立即使用模板" : upgradeRequired ? "需升级应用后使用" : "下载到本地";
            var ctaLabel = downloaded ? "立即使用" : upgradeRequired ? "需升级" : "下载到本地";
            var ctaIcon = downloaded ? "image" : upgradeRequired ? "arrow-circle-up" : "download-simple";
            actions.Children.Add(DetailButton(ctaName, ctaLabel, ctaIcon, () => DownloadOrUseAsync(cloud), true));
            var favorite = favoriteIds.Contains(cloud.WatermarkId);
            var button = DetailButton(favorite ? "取消收藏模板" : "收藏模板", favorite ? "取消收藏" : "收藏", "heart", () => ToggleFavoriteAsync(cloud));
            Grid.SetColumn(button, 1); actions.Children.Add(button);
            detailImages.Add(new(preview, image, cloud.Src ?? "", false, cloud.WatermarkId));
        }
        Grid.SetRow(actions, 2); detailPanel.Children.Add(actions); ResizeDetails(); UpdateBusy(); QueueVisibleImages();
    }
    private Button DetailButton(string name, string label, string icon, Func<Task> action, bool primary = false, bool danger = false)
    {
        var iconControl = MobileVisuals.Icon(icon, 19, danger ? MobileVisuals.Red : null);
        var labelControl = MobileVisuals.Text(label, 12, danger ? MobileVisuals.Red : null, FontWeight.SemiBold);
        if (primary)
        {
            MobileVisuals.BindToken(iconControl, global::Avalonia.Controls.Documents.TextElement.ForegroundProperty, "MobilePrimaryCtaFgBrush");
            MobileVisuals.BindToken(labelControl, TextBlock.ForegroundProperty, "MobilePrimaryCtaFgBrush");
        }
        var body = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(iconControl); body.Children.Add(labelControl);
        var button = MobileMotion.SurfaceButton(MobileVisuals.Button(name, body));
        button.MinHeight = 58; button.CornerRadius = new(14); button.HorizontalContentAlignment = HorizontalAlignment.Center;
        if (primary) MobileVisuals.BindToken(button, global::Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "MobilePrimaryCtaBgBrush");
        else if (danger) button.Background = MobileVisuals.RedSoft;
        else MobileVisuals.BindToken(button, global::Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty, "SurfaceMutedBrush");
        var version = detailVersion;
        button.Click += (_, _) => { if (IsCurrent && !acting && detail is not null && version == detailVersion) PendingAction = action(); };
        detailCommands.Add(button);
        return button;
    }
    private void ResizeDetails()
    {
        if(detailPanel is null)return;var height=shell.ViewportHeight>0?shell.ViewportHeight:Bounds.Height;
        var preview=Math.Min(height*.38,320);detailPanel.Height=Math.Min(Math.Max(220,height*.82),preview+164);detailPanel.MaxHeight=720;
        detail?.UpdatePresentation(Bounds.Width<720,DetailAppearance());
    }
    private void ClearDetailImages(){foreach(var slot in detailImages)slot.Image.Source=null;detailImages.Clear();ReleaseUnusedLocalImages();}
    private void CloseDetails()
    {
        if(detail is null)return;if(!detail.Close())return;ClearDetailImages();detail=null;detailPanel=null;selectedLocal=null;selectedCloud=null;detailCommands.Clear();QueueVisibleImages();if(IsCurrent)Focus();
    }
    private void UpdateBusy()
    {
        if(disposed)return;RefreshChrome();foreach(var button in detailCommands)button.IsEnabled=!acting;
        if(!acting&&detail is{} session&&detailCommands.FirstOrDefault() is{} close)
            Dispatcher.UIThread.Post(()=>
            {
                if(disposed||acting||!ReferenceEquals(detail,session)||!close.IsEffectivelyEnabled)return;
                var focused=TopLevel.GetTopLevel(shell.Dialogs)?.FocusManager?.GetFocusedElement() as Control;
                if(focused is null||!focused.GetVisualAncestors().Contains(detailPanel))close.Focus();
            },DispatcherPriority.Loaded);
    }

    public Task CreateTemplateAsync()=>RunTracked(async()=>
    {
        if(!IsCurrent||acting||shell.Dialogs.Count>0)return;
        var form=new MobileNewTemplateForm(library,picker);using var surface=new MobileNewTemplateSurface(form,shell.Dialogs);var bg=Gallery.MobileGalleryUi.ResolveResource(this,"WindowBackgroundBrush",MobileVisuals.Page);var dialog=shell.Dialogs.Show<string>(surface,false,()=>disposed||!form.IsBusy,new(new(0),bg,Fullscreen:true),form.TryHandleBack);Action close=()=>dialog.Close();closeOwned=close;
        form.Created+=id=>dialog.Close(id);form.Canceled+=()=>dialog.Close();string? created=null;
        try{created=await dialog.Result;}finally{if(ReferenceEquals(closeOwned,close))closeOwned=null;form.Dispose();await form.PendingDisposal;}
        if(!disposed&&created is not null){await ReloadLocalAsync();await EditLocalAsync(created);}
    });

    public Task EditLocalAsync(string id)=>RunTracked(async()=>
    {
        if(!IsCurrent||acting)return;CloseDetails();acting=true;UpdateBusy();
        Studios.MobileStudioPage? editor=null;WMWorkspaceState? opened=null;var transferred=false;
        try
        {
            var document=await WMTemplateDocument.LoadAsync(library.ConfigPath(id),lifetime.Token);
            if(!IsCurrent)return;
            var existing=await workspace.Sessions.FindTemplateDesignAsync(id,lifetime.Token);
            if(!IsCurrent)return;
            if(existing is not null)
            {
                if(!await workspace.OpenAsync(existing.Id,lifetime.Token))throw new IOException(workspace.Controller.State.ErrorMessage??"无法打开模板设计会话。");
                opened=workspace.Controller.State;
                if(!IsCurrent)return;
                var templateEditor=await MobileTemplateWorkspaceLauncher.CreateAsync(workspace,library,assets,openAssetPreview,shell.StudioHost,haptic,back,lifetime.Token,market);
                editor=templateEditor;
            }
            else
            {
                var draft=WMNativeTemplateDraftSession.Create(workspace,document);
                try
                {
                    var context=new Studios.MobileTemplateDesignContext(document,library,assets,openAssetPreview,DraftSession:draft);
                    var host=shell.StudioHost;
                    editor=document.PosterManifest.Kind==WMTemplateKind.Collage
                        ?new Studios.MobileCollageStudioPage(host,context,market,haptic,back)
                        :new Studios.MobileWatermarkStudioPage(host,context,market,haptic,back);
                }
                catch{await draft.DisposeAsync();throw;}
            }
            if(!IsCurrent||editor is null)return;
            transferred=shell.Push(editor,handlesBottomSafeArea:true);
        }
        catch(OperationCanceledException){}catch(Exception ex){ShowNotice(ex.Message,true);}
        finally
        {
            try
            {
                if(!transferred)
                {
                    if(editor is not null){editor.Dispose();await editor.PendingDisposal;}
                    else if(opened is not null)await workspace.Controller.CloseIfCurrentAsync(opened.SessionId!,opened.SessionGeneration);
                }
            }
            finally{acting=false;UpdateBusy();}
        }
    });

    public Task UseLocalAsync(string id)=>RunTracked(async()=>
    {
        if(!IsCurrent||acting)return;CloseDetails();acting=true;UpdateBusy();
        try
        {
            var document=await WMTemplateDocument.LoadAsync(library.ConfigPath(id),lifetime.Token);var slots=WMPosterAssetSlots.OrderedPhotoSlots(document).Count;
            var picked=slots>0?await picker.PickMultipleAsync(lifetime.Token):[];
            await using var selection=new WMNativePhotoSelection(picked);
            if(!IsCurrent||lifetime.IsCancellationRequested||slots>0&&selection.Sources.Count==0)return;
            if(slots>1&&selection.Sources.Count>slots){ShowNotice($"该海报最多选择 {slots} 张照片。",true);return;}
            if(slots>1&&!await ConfirmPhotoOrderAsync(selection,slots))return;
            if(!IsCurrent)return;
            // Use the renderer's default fill for older templates that omit the canvas color.
            document.BackgroundColor ??= "#FFFFFFFF";
            await useTemplate(document, selection.Sources, lifetime.Token);
        }
        catch(OperationCanceledException){}catch(Exception ex){ShowNotice(ex.Message,true);}
        finally{acting=false;UpdateBusy();}
    });

    private async Task<bool> ConfirmPhotoOrderAsync(WMNativePhotoSelection selection,int slots)
    {
        var form=new MobilePosterPhotoAssignment(selection,slots,picker,haptic);form.Notice+=ShowFormNotice;
        using var surface=new MobilePosterPhotoAssignmentSurface(form,shell.Dialogs);
        var dialog=shell.Dialogs.Show<bool>(surface,false,()=>disposed||!form.IsBusy,new(new(0),Brushes.White,Fullscreen:true),()=>{form.TryHandleBack();return true;});Action close=()=>dialog.Close();closeOwned=close;
        form.Finished+=result=>dialog.Close(result);
        try{return await dialog.Result;}
        finally{if(ReferenceEquals(closeOwned,close))closeOwned=null;form.Notice-=ShowFormNotice;form.Dispose();await form.PendingDisposal;}
    }
    private void ShowFormNotice(string message,bool error)=>ShowNotice(message,error);

    public Task DeleteLocalAsync(string id)=>RunTracked(async()=>
    {
        if(!IsCurrent||acting)return;acting=true;UpdateBusy();
        try
        {
            var item=library.Library.Templates.FirstOrDefault(x=>x.ID==id);if(item is null)return;
            if(!await ConfirmDeleteAsync(item.Canvas.Name??"未命名模板")||!IsCurrent)return;
            var result=await library.Local.DeleteLocalAsync(id,lifetime.Token);if(disposed)return;
            if(!result.IsSuccess){ShowNotice(result.Message??"删除失败。",true);return;}
            undoToken=result.UndoToken;acting=false;CloseDetails();acting=true;await ReloadLocalAsync();
            var token=undoToken;ShowNotice("模板已删除",actionLabel:token is null?null:"撤销",action:()=>{if(undoToken==token)PendingAction=UndoDeleteAsync();});
        }
        catch(OperationCanceledException){}catch(Exception ex){ShowNotice(ex.Message,true);}
        finally{acting=false;UpdateBusy();}
    });
    private async Task<bool> ConfirmDeleteAsync(string name)
    {
        var body=new StackPanel{Spacing=18,Margin=new(22)};body.Children.Add(MobileVisuals.Text("删除模板",18,weight:FontWeight.Bold));var text=MobileVisuals.Text($"删除“{name}”？删除后可通过底部提示撤销。",13,MobileVisuals.Muted);text.TextWrapping=TextWrapping.Wrap;body.Children.Add(text);
        var row=new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=10};var no=TextButton("取消删除模板","取消");var yes=TextButton("确认删除模板","删除");yes.Background=MobileVisuals.Primary;((TextBlock)yes.Content!).Foreground=Brushes.White;row.Children.Add(no);Grid.SetColumn(yes,1);row.Children.Add(yes);body.Children.Add(row);
        var dialog=shell.Dialogs.Show<bool>(body,false);Action close=()=>dialog.Close();closeOwned=close;no.Click+=(_,_)=>dialog.Close(false);yes.Click+=(_,_)=>dialog.Close(true);
        try{return await dialog.Result;}finally{if(ReferenceEquals(closeOwned,close))closeOwned=null;}
    }
    public Task UndoDeleteAsync()=>RunTracked(async()=>
    {
        if(disposed||acting||undoToken is not {} token)return;acting=true;UpdateBusy();
        try{var result=await library.Local.UndoDeleteLocalAsync(token,lifetime.Token);if(result.IsSuccess){undoToken=null;await ReloadLocalAsync();}ShowNotice(result.Message??(result.IsSuccess?"已恢复模板":"恢复失败。"),!result.IsSuccess);}
        catch(OperationCanceledException){}catch(Exception ex){ShowNotice(ex.Message,true);}finally{acting=false;UpdateBusy();}
    });
    public Task DownloadOrUseAsync(WMZipedTemplate item)=>RunTracked(async()=>
    {
        if(!IsCurrent||acting)return;
        if(Downloaded(item)&&File.Exists(library.ConfigPath(item.WatermarkId))){CloseDetails();await UseLocalAsync(item.WatermarkId);return;}
        acting=true;UpdateBusy();
        try
        {
            var result=await market.DownloadAsync(item,lifetime.Token);if(disposed)return;
            if(result.IsSuccess){feeds.MarkDownloaded(item.WatermarkId);await library.Library.RefreshChangedAsync(lifetime.Token);BuildCards();RefreshDetails();}
            ReportResult(result,result.IsSuccess?"已下载到本地":null);
        }
        catch(OperationCanceledException){}catch(Exception ex){ShowNotice(ex.Message,true);}finally{acting=false;UpdateBusy();}
    });
    public Task ToggleFavoriteAsync(WMZipedTemplate item)=>RunTracked(async()=>
    {
        if(!IsCurrent||acting)return;acting=true;UpdateBusy();var favorite=!favoriteIds.Contains(item.WatermarkId);var account=accountVersion;
        try
        {
            var result=await market.SetFavoriteAsync(item,favorite,lifetime.Token);if(disposed||account!=accountVersion)return;
            if(result.IsSuccess){if(favorite){favoriteIds.Add(item.WatermarkId);if(!favorites.Any(x=>string.Equals(x.WatermarkId,item.WatermarkId,StringComparison.OrdinalIgnoreCase)))favorites.Add(item);}else{favoriteIds.Remove(item.WatermarkId);favorites.RemoveAll(x=>string.Equals(x.WatermarkId,item.WatermarkId,StringComparison.OrdinalIgnoreCase));}BuildCards();RefreshDetails();}
            ReportResult(result,favorite?"已收藏":"已取消收藏");
        }
        catch(OperationCanceledException){}catch(Exception ex){ShowNotice(ex.Message,true);}finally{acting=false;UpdateBusy();}
    });
    private void ReportResult(WMTemplateMarketplaceResult result,string? success)
    {
        if(result.Status==WMTemplateMarketplaceStatus.Cancelled)return;
        if(result.Status==WMTemplateMarketplaceStatus.LoginRequired){acting=false;UpdateBusy();CloseDetails();ShowNotice(result.Message??"请先登录",true);LoginRequested?.Invoke();return;}
        ShowNotice(result.Message??(result.IsSuccess?success??"操作成功":"操作失败"),!result.IsSuccess);
    }
}
