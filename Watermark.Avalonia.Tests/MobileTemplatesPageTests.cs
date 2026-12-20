using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.MobileUI.Studios;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileTemplatesPageTests
{
    [AvaloniaTheory]
    [InlineData(320,700,2)]
    [InlineData(393,870,2)]
    [InlineData(932,430,3)]
    [InlineData(1100,900,4)]
    public async Task OriginalTabsCardColumnsSheetAndCenteredInputs_UseOneWindow(int width,int height,int columns)
    {
        await using var f=await Fixture.CreateAsync(width,height,templates:5);
        var cards=f.Page.GetVisualDescendants().OfType<Button>().Where(x=>AutomationProperties.GetName(x)?.StartsWith("查看模板 ")==true).ToArray();
        Assert.Equal(5,cards.Length);var firstY=cards[0].TranslatePoint(new Point(),f.Window)!.Value.Y;
        Assert.Equal(columns,cards.Count(x=>Math.Abs(x.TranslatePoint(new Point(),f.Window)!.Value.Y-firstY)<1));
        Assert.All(cards,x=>Assert.True(x.TranslatePoint(new Point(x.Bounds.Width,0),f.Window)!.Value.X<=width));
        Assert.All(f.Page.GetVisualDescendants().OfType<TextBox>(),x=>Assert.Equal(VerticalAlignment.Center,x.VerticalContentAlignment));
        Click(f.Page,"查看模板 模板 0");f.Window.UpdateLayout();Assert.Equal(1,f.Shell.Dialogs.Count);
        Assert.All(f.Shell.Dialogs.GetVisualDescendants().OfType<Button>(),x=>Assert.Equal(VerticalAlignment.Center,x.VerticalContentAlignment));
        Assert.True(Button(f.Shell.Dialogs,"使用模板").Bounds.Height>=58);Assert.Empty(f.Window.OwnedWindows);
        Assert.True(f.Shell.Dialogs.TryHandleBack());await Task.Yield();Assert.Equal(0,f.Shell.Dialogs.Count);
    }

    [AvaloniaFact]
    public async Task MarketPages_KeepUniqueItemsAndReuseCategoryCache_RefreshRequeries()
    {
        await using var f=await Fixture.CreateAsync();
        f.Market.Search=(q,_)=>Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded,q.Start==0?[Item("A"),Item("B")]:[Item("B"),Item("C")],NextStart:q.Start==0?2:3,HasMore:q.Start==0));
        await f.Page.SelectTabAsync(MobileTemplateTab.Market);await f.Page.LoadMoreAsync();
        Assert.Equal(2,f.Market.Queries.Count);Assert.Equal(2,f.Market.Queries[1].Start);Assert.Equal(3,CloudCards(f.Page));
        await f.Page.ActivateMarketAsync(WMTemplateMarketCategory.Latest,"照片");var before=f.Market.Queries.Count;
        await f.Page.ActivateMarketAsync(WMTemplateMarketCategory.Recommended,"");Assert.Equal(before,f.Market.Queries.Count);Assert.Equal(3,CloudCards(f.Page));
        await f.Page.RefreshAsync();Assert.True(f.Market.Queries.Last().ForceRefresh);Assert.Equal(before+1,f.Market.Queries.Count);
    }

    [AvaloniaFact]
    public async Task CategorySwitchAndDisposal_RejectResponsesThatIgnoreCancellation()
    {
        await using var f=await Fixture.CreateAsync();var old=new TaskCompletionSource<WMTemplateMarketplacePageResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken canceled=default;f.Market.Search=(_,token)=>{canceled=token;return old.Task;};var changing=f.Page.SelectTabAsync(MobileTemplateTab.Market);
        f.Market.Search=(_,_)=>Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded,[Item("LATEST")]));
        await f.Page.ActivateMarketAsync(WMTemplateMarketCategory.Latest,"");Assert.True(canceled.IsCancellationRequested);
        old.SetResult(new(WMTemplateMarketplaceStatus.Succeeded,[Item("STALE")]));await changing;Assert.DoesNotContain(Names(f.Page),x=>x?.Contains("STALE")==true);Assert.Contains(Names(f.Page),x=>x?.Contains("LATEST")==true);
        var pending=new TaskCompletionSource<WMTemplateMarketplacePageResult>(TaskCreationOptions.RunContinuationsAsynchronously);f.Market.Search=(_,_)=>pending.Task;
        var loading=f.Page.RefreshAsync();f.Page.Dispose();Assert.False(f.Page.PendingDisposal.IsCompleted);pending.SetResult(new(WMTemplateMarketplaceStatus.Succeeded,[Item("AFTER-CLOSE")]));await loading;await f.Page.PendingDisposal;
        Assert.Null(f.Page.Content);Assert.Equal(0,f.Shell.Dialogs.Count);
    }

    [AvaloniaFact]
    public async Task SearchDebounce_OnlyRequestsLatestKeyword_AndKeepsLocalSearchIndependent()
    {
        await using var f=await Fixture.CreateAsync();await f.Page.SelectTabAsync(MobileTemplateTab.Market);
        var search=f.Page.GetVisualDescendants().OfType<TextBox>().Single();search.Text="旧";search.Text="新的查询";await Until(()=>f.Market.Queries.Count==2);await f.Page.PendingLoad;
        Assert.Equal(2,f.Market.Queries.Count);Assert.Equal("新的查询",f.Market.Queries.Last().Keyword);
        await f.Page.SelectTabAsync(MobileTemplateTab.Local);Assert.Equal("",search.Text);search.Text="本地";await f.Page.SelectTabAsync(MobileTemplateTab.Market);Assert.Equal("新的查询",search.Text);
    }

    [AvaloniaFact]
    public async Task FavoriteFailureHasRetryState_ExplicitMutationRequestsLoginAndNeverUpdatesOnFailure()
    {
        await using var f=await Fixture.CreateAsync();var logins=0;f.Page.LoginRequested+=()=>logins++;
        f.Market.FavoriteResult=new(WMTemplateMarketplaceStatus.LoginRequired,[],"请登录后查看收藏");await f.Page.SelectTabAsync(MobileTemplateTab.Favorites);
        Assert.Equal(0,logins);Assert.Contains(f.Page.GetVisualDescendants().OfType<TextBlock>(),x=>x.Text=="请登录后查看收藏");
        f.Market.Mutation=new(WMTemplateMarketplaceStatus.LoginRequired,"先登录");await f.Page.ToggleFavoriteAsync(Item("A"));Assert.Equal(1,logins);Assert.True(f.Market.LastFavorite);
        f.Market.FavoriteResult=new(WMTemplateMarketplaceStatus.Succeeded,[Item("A")]);await f.Page.RefreshAsync();Assert.Equal(1,CloudCards(f.Page));
        f.Market.Mutation=new(WMTemplateMarketplaceStatus.Succeeded);await f.Page.ToggleFavoriteAsync(Item("A"));Assert.False(f.Market.LastFavorite);Assert.Equal(0,CloudCards(f.Page));
    }

    [AvaloniaFact]
    public async Task DeleteRequiresConfirmation_UndoUsesSameLocalStore_AndToastActionIsSingleUse()
    {
        await using var f=await Fixture.CreateAsync(templates:1);var item=Assert.Single(f.Library.Library.Templates);
        f.Page.OpenLocalDetails(item);var deleting=f.Page.DeleteLocalAsync(item.ID);Assert.True(File.Exists(f.Library.ConfigPath(item.ID)));Assert.Equal(2,f.Shell.Dialogs.Count);
        Click(f.Shell.Dialogs,"取消删除模板");await deleting;Assert.True(File.Exists(f.Library.ConfigPath(item.ID)));
        deleting=f.Page.DeleteLocalAsync(item.ID);Click(f.Shell.Dialogs,"确认删除模板");await deleting;Assert.False(File.Exists(f.Library.ConfigPath(item.ID)));Assert.Empty(f.Library.Library.Templates);Assert.Equal(0,f.Shell.Dialogs.Count);
        var undo=Button(f.Shell,"撤销");undo.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));await f.Page.PendingAction;Assert.True(File.Exists(f.Library.ConfigPath(item.ID)));Assert.Single(f.Library.Library.Templates);
        undo.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));Assert.Single(f.Library.Library.Templates);
    }

    [AvaloniaFact]
    public async Task RootDisposal_ClosesItsNestedConfirmationAndDrainsWithoutDeletingAnything()
    {
        await using var f=await Fixture.CreateAsync(templates:1);var item=Assert.Single(f.Library.Library.Templates);f.Page.OpenLocalDetails(item);
        var deleting=f.Page.DeleteLocalAsync(item.ID);f.Page.Dispose();await deleting;await f.Page.PendingDisposal;
        Assert.True(File.Exists(f.Library.ConfigPath(item.ID)));Assert.Equal(0,f.Shell.Dialogs.Count);
    }

    [AvaloniaFact]
    public async Task EditUsesFullMobileDesigner_AndReturnsToRetainedLibraryWithoutWorkspaceSession()
    {
        await using var f=await Fixture.CreateAsync(templates:1);
        var item=Assert.Single(f.Library.Library.Templates);
        Assert.Equal(1,f.Shell.NavigationDepth);
        await f.Page.EditLocalAsync(item.ID);
        var editor=Assert.IsType<MobileWatermarkStudioPage>(f.Shell.CurrentPage);
        Assert.Equal(item.ID,editor.Editor.Draft.ID);
        Assert.Equal(2,f.Shell.NavigationDepth);
        Assert.Empty(await f.Host.Sessions.ListRecentAsync());
        Assert.True(await f.Shell.BackAsync());
        await editor.PendingDisposal;
        Assert.Same(f.Page,f.Shell.CurrentPage);
        Assert.Equal(1,f.Shell.NavigationDepth);
    }

    [AvaloniaFact]
    public async Task LatePickerAfterLibraryDisposal_ReleasesSelectionWithoutReadingOrLaunching()
    {
        await using var f=await Fixture.CreateAsync();var pending=new TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var canvas=Canvas("CANCEL");canvas.Path=PhotoPath(f.Root);WMPosterAssetSlots.SetPrimaryEnabled(canvas,true);await f.Library.Store.SaveAsync(canvas,f.Library.TemplatesRoot);await f.Page.ReloadLocalAsync();
        f.Picker.Pick=()=>pending.Task;var applying=f.Page.UseLocalAsync(canvas.ID);await Until(()=>f.Picker.Calls>0);Assert.False(await f.Page.CanLeaveAsync());Assert.False(await f.Shell.BackAsync());
        f.Page.Dispose();var source=new Source("late");pending.SetResult([source]);await applying;await f.Page.PendingDisposal;
        Assert.Equal(1,source.Disposals);Assert.Equal(0,source.Opens);Assert.Empty(f.Selections);Assert.Empty(await f.Host.Sessions.ListRecentAsync());
    }

    [AvaloniaFact]
    public async Task NativeTemplateLauncher_FailedImportRemovesItsPartialSessionAndReleasesSelection()
    {
        await using var f=await Fixture.CreateAsync();var canvas=Canvas("BAD");canvas.Path=PhotoPath(f.Root);WMPosterAssetSlots.SetPrimaryEnabled(canvas,true);
        var source=new Source("invalid",[1,2,3]);await using(var selection=new WMNativePhotoSelection([source]))await Assert.ThrowsAnyAsync<Exception>(()=>new WMNativeTemplateWorkspaceLauncher(f.Host).LaunchAsync(canvas,selection.Sources,"/mobile/templates"));
        Assert.Equal(1,source.Disposals);Assert.Empty(await f.Host.Sessions.ListRecentAsync());Assert.Equal(0,f.Host.Surfaces.Count);
    }

    [AvaloniaFact]
    public async Task NewForm_UsesCanonicalSizingAndOwnership_AndLatePickerCannotCreateTemplate()
    {
        await using var f=await Fixture.CreateAsync();var first=new Source("first");var extra=new Source("extra");var replacement=new Source("replacement");
        f.Picker.Pick=()=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([first,extra]);using var form=new MobileNewTemplateForm(f.Library,f.Picker);
        var window=new Window{Content=form,Width=390,Height=700};window.Show();
        try
        {
            await form.ChooseAsync();Assert.Equal(1,extra.Disposals);Assert.Equal(0,first.Opens);
            f.Picker.Pick=()=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([replacement]);await form.ChooseAsync();Assert.Equal(1,first.Disposals);
            string? id=null;form.Created+=value=>id=value;await form.CreateAsync();Assert.NotNull(id);Assert.Equal(1,replacement.Opens);
            var saved=await Watermark.Editor.WMTemplateDocument.LoadAsync(f.Library.ConfigPath(id!));Assert.Equal(2,saved.LayoutSchemaVersion);Assert.Equal(WMCanvasSizingMode.FollowPrimary,saved.CanvasSizing.Mode);Assert.True(File.Exists(saved.Path));
            form.Dispose();await form.PendingDisposal;Assert.Equal(1,replacement.Disposals);
        }
        finally{window.Close();}
        var late=new TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>(TaskCreationOptions.RunContinuationsAsynchronously);f.Picker.Pick=()=>late.Task;
        using var closing=new MobileNewTemplateForm(f.Library,f.Picker);var choosing=closing.ChooseAsync();closing.Dispose();var unused=new Source("late");late.SetResult([unused]);await choosing;await closing.PendingDisposal;Assert.Equal(1,unused.Disposals);Assert.Equal(0,unused.Opens);
    }

    [AvaloniaFact]
    public async Task PhotoOrderAndReplacement_UseOwnedSelectionWithoutDecode_AndDisposeWaitsForPicker()
    {
        await using var f=await Fixture.CreateAsync();var one=new Source("one");var two=new Source("two");await using var selection=new WMNativePhotoSelection([one,two]);using var form=new MobilePosterPhotoAssignment(selection,3,f.Picker);
        Assert.True(form.Move(0,1));Assert.Equal("two",selection.Sources[0].DisplayName);Assert.False(form.Move(1,2));Assert.Equal(0,one.Opens);
        var pending=new TaskCompletionSource<IReadOnlyList<IWMPhotoImportSource>>(TaskCreationOptions.RunContinuationsAsynchronously);f.Picker.Pick=()=>pending.Task;var replacing=form.ReplaceAsync(0);form.Dispose();Assert.False(form.PendingDisposal.IsCompleted);
        var late=new Source("late");pending.SetResult([late]);await replacing;await form.PendingDisposal;Assert.Equal("two",selection.Sources[0].DisplayName);Assert.Equal(1,late.Disposals);Assert.Equal(0,late.Opens);
    }


    private static WMZipedTemplate Item(string id)=>new(){WatermarkId=id,Name=id,Src="https://example.test/"+id+".jpg",Visible=true};
    [AvaloniaFact]
    public async Task MarketScrollAndPreviewCache_LoadOnlyVisibleCards_AndRestoreOffsetAcrossTabs()
    {
        var loads=new Dictionary<string,int>();
        await using var f=await Fixture.CreateAsync(imageLoader:(url,_)=>{loads[url]=loads.GetValueOrDefault(url)+1;return Task.FromResult<Bitmap?>(new Bitmap(new MemoryStream(Png())));});
        f.Market.Search=(_,_)=>Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded,Enumerable.Range(0,30).Select(i=>Item("CARD"+i)).ToArray()));
        await f.Page.SelectTabAsync(MobileTemplateTab.Market);await Until(()=>loads.Count>0);var initial=loads.Count;Assert.True(initial<30);
        var scroller=f.Page.GetVisualDescendants().OfType<ScrollViewer>().Single(x=>AutomationProperties.GetAutomationId(x)=="mobile-template-scroll");scroller.Offset=new(0,800);f.Window.UpdateLayout();await Until(()=>loads.Count>initial);var position=scroller.Offset.Y;Assert.True(position>0);
        await f.Page.SelectTabAsync(MobileTemplateTab.Local);await f.Page.SelectTabAsync(MobileTemplateTab.Market);await Until(()=>scroller.Offset.Y>0);Assert.Equal(position,scroller.Offset.Y,1);Assert.Single(f.Market.Queries);
        scroller.Offset=new();f.Window.UpdateLayout();await Task.Delay(30);Assert.All(loads.Values,count=>Assert.Equal(1,count));
    }

    [AvaloniaFact]
    public void TemplateImages_ReuseTheSameScrollWindowAndCancelRemovedRequests()
    {
        var list = new MobileTemplateFastList();
        var requests = new List<CancellationToken>();
        var visibleUpdates = 0;
        list.VisibleRemoteUrlsChanged = _ => visibleUpdates++;
        list.LoadRemoteBitmap = async (_, token) =>
        {
            requests.Add(token);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return null;
        };
        var cards = Enumerable.Range(0, 40).Select(index => new MobileTemplateCardModel(
            index.ToString(), "Template", "", $"https://example.test/{index}.png", false, false, false, false, null, null)).ToArray();
        var window = new Window { Content = list, Width = 393, Height = 700 };
        try
        {
            list.Present(null, null, cards);
            window.Show();
            window.UpdateLayout();
            Assert.InRange(requests.Count, 1, cards.Length - 1);

            var firstWindow = requests.ToArray();
            var before = visibleUpdates;
            list.Offset = new Vector(0, 1);
            Assert.Equal(before, visibleUpdates);
            Assert.Equal(firstWindow.Length, requests.Count);

            list.Offset = new Vector(0, 3000);
            Assert.True(visibleUpdates > before);
            Assert.All(firstWindow, request => Assert.True(request.IsCancellationRequested));
        }
        finally
        {
            list.ReleaseAllBitmaps();
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task OldDetailButtons_CannotActOnAReplacedDetailOrDownloadTwice()
    {
        await using var f=await Fixture.CreateAsync();var a=Item("A");var b=Item("B");f.Page.OpenCloudDetails(a);
        var old=Button(f.Shell.Dialogs,"下载到本地");f.Page.OpenCloudDetails(b);old.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));Assert.Equal(0,f.Market.Downloads);
        Click(f.Shell.Dialogs,"下载到本地");await f.Page.PendingAction;Assert.Equal(1,f.Market.Downloads);Assert.Equal("B",f.Market.LastDownload);
        Assert.NotNull(Button(f.Shell.Dialogs,"立即使用模板"));old.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));Assert.Equal(1,f.Market.Downloads);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PhotoTouchDrag_UsesOwnedPointerAndReleasesCaptureWhenInterrupted(bool detach)
    {
        await using var f=await Fixture.CreateAsync();await using var selection=new WMNativePhotoSelection([new Source("one"),new Source("two")]);using var form=new MobilePosterPhotoAssignment(selection,3,f.Picker);
        var window=new Window{Content=form,Width=393,Height=700};window.Show();window.UpdateLayout();
        using var first=new Pointer(Pointer.GetNextFreeId(),PointerType.Touch,true);using var second=new Pointer(Pointer.GetNextFreeId(),PointerType.Touch,false);
        try
        {
            var grip=form.GetVisualDescendants().OfType<Border>().Single(x=>AutomationProperties.GetAutomationId(x)=="photo-grip-0");var point=grip.TranslatePoint(grip.Bounds.Center,window)!.Value;
            Touch(grip,first,window,point,InputElement.PointerPressedEvent);Assert.Same(form,first.Captured);Touch(grip,second,window,point,InputElement.PointerPressedEvent);Assert.Null(second.Captured);
            form.RaiseEvent(new PointerCaptureLostEventArgs(form,second));Assert.Same(form,first.Captured);
            var target=form.GetVisualDescendants().OfType<Grid>().Single(x=>AutomationProperties.GetAutomationId(x)=="photo-row-1");var end=target.TranslatePoint(target.Bounds.Center,window)!.Value;
            Touch(form,first,window,end,InputElement.PointerMovedEvent);Touch(form,first,window,end,InputElement.PointerReleasedEvent);Assert.Null(first.Captured);Assert.Equal("two",selection.Sources[0].DisplayName);
            window.UpdateLayout();grip=form.GetVisualDescendants().OfType<Border>().Single(x=>AutomationProperties.GetAutomationId(x)=="photo-grip-0");point=grip.TranslatePoint(grip.Bounds.Center,window)!.Value;Touch(grip,first,window,point,InputElement.PointerPressedEvent);Assert.Same(form,first.Captured);
            if(detach)window.Content=null;else form.IsEnabled=false;Assert.Null(first.Captured);Assert.Equal("two",selection.Sources[0].DisplayName);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public async Task RootCreateDialog_CreatesFixedCanvasAndPushesTheRealDesigner()
    {
        await using var f=await Fixture.CreateAsync();var creating=f.Page.CreateTemplateAsync();Assert.Equal(1,f.Shell.Dialogs.Count);f.Window.UpdateLayout();
        var form=f.Shell.Dialogs.GetVisualDescendants().OfType<MobileNewTemplateForm>().Single();Assert.Contains(form.GetVisualAncestors().OfType<Border>(),frame=>Math.Abs(frame.Bounds.Height-f.Shell.Bounds.Height)<1&&frame.CornerRadius==new CornerRadius(0));Assert.True(form.Bounds.Width<=400);form.GetVisualDescendants().OfType<ComboBox>().Single(x=>AutomationProperties.GetName(x)=="画布策略").SelectedIndex=1;
        form.GetVisualDescendants().OfType<ToggleSwitch>().Single().IsChecked=false;await form.CreateAsync();await creating;
        var editor=Assert.IsType<MobileWatermarkStudioPage>(f.Shell.CurrentPage);Assert.Equal(WMCanvasSizingMode.Fixed,editor.Editor.Draft.CanvasSizing.Mode);Assert.Empty(WMPosterAssetSlots.OrderedPhotoSlots(editor.Editor.Draft));Assert.True(File.Exists(f.Library.ConfigPath(editor.Editor.Draft.ID)));
        Assert.True(await f.Shell.BackAsync());await editor.PendingDisposal;
    }
    private static void Touch(Control target,IPointer pointer,Window window,Point point,RoutedEvent routedEvent)
    {
        var properties=new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.Other);
        target.RaiseEvent(routedEvent==InputElement.PointerPressedEvent?new PointerPressedEventArgs(target,pointer,window,point,0,properties,KeyModifiers.None):routedEvent==InputElement.PointerReleasedEvent?new PointerReleasedEventArgs(target,pointer,window,point,1,properties,KeyModifiers.None,MouseButton.Left):new PointerEventArgs(routedEvent,target,pointer,window,point,1,properties,KeyModifiers.None));
    }
    [AvaloniaFact]
    public async Task AccountRefresh_ClearsFavoritesAndRejectsOldAccountResponses()
    {
        await using var f=await Fixture.CreateAsync();var old=new TaskCompletionSource<WMTemplateMarketplacePageResult>(TaskCreationOptions.RunContinuationsAsynchronously);f.Market.FavoritesLoad=()=>old.Task;
        var opening=f.Page.SelectTabAsync(MobileTemplateTab.Favorites);f.Market.FavoritesLoad=()=>Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded,[Item("NEW-ACCOUNT")]));f.Page.RefreshAccount();await f.Page.PendingLoad;
        old.SetResult(new(WMTemplateMarketplaceStatus.Succeeded,[Item("OLD-ACCOUNT")]));await opening;
        Assert.Contains(Names(f.Page),name=>name?.Contains("NEW-ACCOUNT")==true);Assert.DoesNotContain(Names(f.Page),name=>name?.Contains("OLD-ACCOUNT")==true);
    }
    [AvaloniaFact]
    public async Task DisabledCreateButton_KeepsItsColoredBackgroundAndCenteredVisibleLabel()
    {
        await using var fixture = await Fixture.CreateAsync();
        var add = Button(fixture.Page, "新建模板");
        var addCenter = new Point(add.Bounds.Width / 2, add.Bounds.Height / 2);
        fixture.Window.MouseMove(add.TranslatePoint(addCenter, fixture.Window)!.Value);
        fixture.Window.UpdateLayout();
        Assert.Equal(global::Avalonia.Media.Color.Parse("#14161A"), Background(Presenter(add)));

        var creating = fixture.Page.CreateTemplateAsync();
        try
        {
            var button = Button(fixture.Shell.Dialogs, "创建并编辑");
            var cancel = Button(fixture.Shell.Dialogs, "取消新建模板");
            Assert.False(button.IsEnabled);
            Assert.True(button.Bounds.Width > cancel.Bounds.Width);
            var presenter = Presenter(button);
            Assert.Equal(global::Avalonia.Media.Color.Parse("#E614161A"), Background(presenter));
            var label = Assert.Single(presenter.GetVisualDescendants().OfType<TextBlock>(),
                item => item.IsEffectivelyVisible && item.Text == "创建并编辑");
            var labelCenter = new Point(label.Bounds.Width / 2, label.Bounds.Height / 2);
            var center = label.TranslatePoint(labelCenter, button)!.Value;
            Assert.InRange(Math.Abs(center.X - button.Bounds.Width / 2), 0, .5);
            Assert.InRange(Math.Abs(center.Y - button.Bounds.Height / 2), 0, .5);
        }
        finally
        {
            fixture.Shell.Dialogs.TryHandleBack();
            await creating;
        }

        static ContentPresenter Presenter(Button button) => button.GetVisualDescendants()
            .OfType<ContentPresenter>().Single(item => item.Name == "PART_ContentPresenter");

        static global::Avalonia.Media.Color Background(ContentPresenter presenter) =>
            Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color;
    }
    [AvaloniaFact]
    public async Task RebuiltDetailAfterFavorite_RestoresFocusAndEscapeClosesWithoutAnExtraTap()
    {
        await using var f=await Fixture.CreateAsync();f.Page.OpenCloudDetails(Item("FOCUS"));f.Window.UpdateLayout();var favorite=Button(f.Shell.Dialogs,"收藏模板");favorite.Focus();Assert.True(favorite.IsFocused);
        Click(f.Shell.Dialogs,"收藏模板");await f.Page.PendingAction;await Until(()=>Button(f.Shell.Dialogs,"下载到本地").IsFocused);
        var primary=Button(f.Shell.Dialogs,"下载到本地");primary.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});Assert.Equal(0,f.Shell.Dialogs.Count);
    }

    [AvaloniaFact]
    public async Task TemplateFastList_UsesSingleDrawingSurfaceWithRecycledHitTargets()
    {
        await using var f = await Fixture.CreateAsync(width: 393, height: 780);
        f.Market.Search = (_, _) => Task.FromResult(new WMTemplateMarketplacePageResult(
            WMTemplateMarketplaceStatus.Succeeded,
            Enumerable.Range(0, 40).Select(i => Item("FAST" + i)).ToArray()));
        await f.Page.SelectTabAsync(MobileTemplateTab.Market);
        f.Window.UpdateLayout();

        var fastList = Assert.Single(f.Page.GetVisualDescendants().OfType<MobileTemplateFastList>());
        Assert.InRange(fastList.RealizedTargetCount, 1, 16);
        Assert.Empty(fastList.GetVisualDescendants().OfType<Image>());
        Assert.Empty(fastList.GetVisualDescendants().OfType<Border>());
    }
    private static WMCanvas Canvas(string name)=>new(){ID=Guid.NewGuid().ToString("N").ToUpperInvariant(),Name=name,LayoutSchemaVersion=2,ImageProperties=new(){Show=false},CanvasSizing=new(){Mode=WMCanvasSizingMode.Fixed,ReferenceWidth=400,ReferenceHeight=300},BackgroundColor="#F0F0F0FF"};
    private static string PhotoPath(string root){var path=Path.Combine(root,"photo.png");File.WriteAllBytes(path,Png());return path;}
    private static byte[] Png(){using var bitmap=new SKBitmap(80,60);bitmap.Erase(SKColors.CadetBlue);using var data=bitmap.Encode(SKEncodedImageFormat.Png,100);return data.ToArray();}
    private static string?[] Names(Control root)=>root.GetVisualDescendants().OfType<Button>().Select(AutomationProperties.GetName).ToArray();
    private static int CloudCards(Control root)=>Names(root).Count(x=>x?.StartsWith("查看模板 ")==true||x?.StartsWith("查看精选模板 ")==true);
    private static Button Button(Control root,string name){root.UpdateLayout();return Assert.Single(root.GetVisualDescendants().OfType<Button>(),x=>AutomationProperties.GetName(x)==name);}
    private static void Click(Control root,string name)=>Button(root,name).RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
    private static async Task Until(Func<bool> condition){for(var i=0;i<1000&&!condition();i++)await Task.Delay(5);Assert.True(condition());}
    private sealed class Source(string name,byte[]? bytes=null):IWMPhotoImportSource
    {public string DisplayName=>name;public string? MimeType=>"image/png";public int Opens,Disposals;public ValueTask<Stream> OpenReadAsync(CancellationToken token){Opens++;return ValueTask.FromResult<Stream>(new MemoryStream(bytes??Png()));}public ValueTask DisposeAsync(){Disposals++;return ValueTask.CompletedTask;}}
    private sealed class Picker:IWMPhotoPicker
    {public int Calls;public Func<Task<IReadOnlyList<IWMPhotoImportSource>>> Pick=()=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([]);public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker){Calls++;return Pick();}}
    private sealed class Assets:IWMPosterAssetLibrary
    {public Task<IReadOnlyList<WMPosterAssetReference>> ListAsync(WMPosterAssetSource source,string templateId,CancellationToken cancellationToken=default)=>Task.FromResult<IReadOnlyList<WMPosterAssetReference>>([]);public Task<IReadOnlyList<WMPosterAssetReference>> ImportFromDeviceAsync(CancellationToken cancellationToken=default)=>Task.FromResult<IReadOnlyList<WMPosterAssetReference>>([]);public Task RememberUseAsync(WMPosterAssetReference asset,CancellationToken cancellationToken=default)=>Task.CompletedTask;}
    private sealed class Market:IWMTemplateMarketplaceService
    {
        public List<WMTemplateMarketplaceQuery> Queries=[];public bool LastFavorite;public int Downloads;public string? LastDownload;
        public Func<WMTemplateMarketplaceQuery,CancellationToken,Task<WMTemplateMarketplacePageResult>> Search=(_,_)=>Task.FromResult(new WMTemplateMarketplacePageResult(WMTemplateMarketplaceStatus.Succeeded,[Item("DEFAULT")]));
        public WMTemplateMarketplacePageResult FavoriteResult=new(WMTemplateMarketplaceStatus.Succeeded,[]);public Func<Task<WMTemplateMarketplacePageResult>>? FavoritesLoad;public WMTemplateMarketplaceResult Mutation=new(WMTemplateMarketplaceStatus.Succeeded);
        public Task<WMTemplateMarketplacePageResult> SearchAsync(WMTemplateMarketplaceQuery q,CancellationToken cancellationToken=default){Queries.Add(q);return Search(q,cancellationToken);}
        public Task<WMTemplateMarketplacePageResult> GetFavoritesAsync(CancellationToken cancellationToken=default)=>FavoritesLoad?.Invoke()??Task.FromResult(FavoriteResult);
        public Task<WMTemplateMarketplaceResult> SetFavoriteAsync(WMZipedTemplate t,bool favorite,CancellationToken cancellationToken=default){LastFavorite=favorite;return Task.FromResult(Mutation);}
        public Task<WMTemplateMarketplaceResult> SetRecommendedAsync(WMZipedTemplate t,bool value,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task<WMTemplateMarketplaceResult> DownloadAsync(WMZipedTemplate t,CancellationToken cancellationToken=default){Downloads++;LastDownload=t.WatermarkId;return Task.FromResult(Mutation);}
        public Task<WMLocalTemplateResult> CreateLocalAsync(IWMPhotoImportSource s,string name,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task<WMTemplateMarketplaceResult> UploadLocalAsync(WMTemplateUploadRequest r,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task<WMTemplateUploadDefaults?> GetUploadDefaultsAsync(string id,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task<WMLocalTemplateResult> DeleteLocalAsync(WMTemplateList t,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task<WMLocalTemplateResult> UndoDeleteLocalAsync(string token,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
    }
    private sealed class Fixture:IAsyncDisposable
    {
        public readonly string Root=Path.Combine(Path.GetTempPath(),"watermark-mobile-templates-"+Guid.NewGuid().ToString("N"));
        public WMNativeTemplateLibraryHost Library=null!;public WMNativeWorkspaceHost Host=null!;public MobilePageNavigator Shell=null!;public MobileTemplatesPage Page=null!;public Window Window=null!;public Market Market=new();public Picker Picker=new();public List<string[]> Selections=[];
        public static async Task<Fixture> CreateAsync(int width=393,int height=870,int templates=0,Func<string,CancellationToken,Task<Bitmap?>>? imageLoader=null)
        {
            var f=new Fixture();Directory.CreateDirectory(f.Root);f.Library=new(Path.Combine(f.Root,"library"));f.Host=new(Path.Combine(f.Root,"workspaces"));
            for(var i=0;i<templates;i++)await f.Library.Store.SaveAsync(Canvas("模板 "+i),f.Library.TemplatesRoot);
            f.Shell=new(new Border());f.Page=new(f.Library,f.Market,f.Host,new Assets(),f.Picker,f.Shell,(_,sources,_)=>{f.Selections.Add(sources.Select(source=>source.DisplayName).ToArray());return Task.CompletedTask;},marketImageLoader:imageLoader??((_,_)=>Task.FromResult<Bitmap?>(null)));
            f.Window=new(){Content=f.Shell,Width=width,Height=height};f.Window.Show();Assert.True(f.Shell.Push(f.Page));await f.Page.PendingLoad;f.Window.UpdateLayout();return f;
        }
        public async ValueTask DisposeAsync(){Window.Close();Shell.Dispose();await Page.PendingDisposal;await Library.DisposeAsync();await Host.DisposeAsync();Directory.Delete(Root,true);}
    }
}
