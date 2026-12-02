using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileProfileAccountTests
{
    private static WMResourceItem Icon(string id="mark.png",string? preview=null)=>new(id,id,WMResourceKind.Logo,true,preview);
    private static WMResourceItem Font(string id="font.ttf",bool installed=false,string? preview=null)=>new(id,id,WMResourceKind.Font,installed,preview);
    private static async Task<MobileResourcesPage> OpenResources(Fixture f)
    { f.Profile.OpenDestination(MobileProfileDestination.Resources);var page=Assert.IsType<MobileResourcesPage>(f.Shell.CurrentPage);await page.PendingLoad;f.Window.UpdateLayout();return page; }
    private sealed class ResourceLibrary:IWMResourceLibraryService
    {
        public List<WMResourceItem> Items=[];public List<WMResourceKind> Lists=[];public List<(WMResourceKind Kind,string Name,byte[] Bytes)> Imported=[];public List<string> Downloads=[];public List<(WMResourceKind Kind,string Id)> Deletes=[];public CancellationToken ListToken,ImportToken,DownloadToken,DeleteToken;
        public Func<WMResourceKind,CancellationToken,Task<IReadOnlyList<WMResourceItem>>>? Load;
        public Func<CancellationToken,Task<WMResourceResult>>? Import,Download,Delete;
        public Task<IReadOnlyList<WMResourceItem>> ListAsync(WMResourceKind kind,CancellationToken token=default){Lists.Add(kind);ListToken=token;return Load is null?Task.FromResult<IReadOnlyList<WMResourceItem>>(Items.Where(x=>x.Kind==kind).ToArray()):Load(kind,token);}
        public async Task<WMResourceResult> ImportAsync(WMResourceKind kind,string name,Stream input,CancellationToken token=default){ImportToken=token;using var bytes=new MemoryStream();await input.CopyToAsync(bytes,token);Imported.Add((kind,name,bytes.ToArray()));if(Import is{} import)return await import(token);Items.Add(new(name,name,kind,true));return new(true,"导入完成。");}
        public Task<WMResourceResult> DownloadFontAsync(string name,CancellationToken token=default){Downloads.Add(name);DownloadToken=token;if(Download is{} download)return download(token);Items.RemoveAll(x=>x.Name==name);Items.Add(Font(name,true));return Task.FromResult(new WMResourceResult(true,"字体下载完成。"));}
        public Task<WMResourceResult> DeleteAsync(WMResourceKind kind,string id,CancellationToken token=default){Deletes.Add((kind,id));DeleteToken=token;if(Delete is{} delete)return delete(token);Items.RemoveAll(x=>x.Id==id&&x.Kind==kind);return Task.FromResult(new WMResourceResult(true,"资源已删除。"));}
    }
    private sealed class ResourceStream(byte[] bytes):MemoryStream(bytes)
    { public int Disposals;protected override void Dispose(bool disposing){if(disposing&&CanRead)Disposals++;base.Dispose(disposing);} }
    private sealed class HugeResourceStream(bool seekable):Stream
    {
        public long ReadBytes;public bool Disposed;public override bool CanRead=>true;public override bool CanSeek=>seekable;public override bool CanWrite=>false;public override long Length=>NativeResourceImport.MaximumBytes+1L;public override long Position{get=>ReadBytes;set=>throw new NotSupportedException();}
        public override int Read(byte[] bytes,int offset,int count){var read=(int)Math.Min(count,Length-ReadBytes);bytes.AsSpan(offset,read).Clear();ReadBytes+=read;return read;}
        public override ValueTask<int> ReadAsync(Memory<byte> bytes,CancellationToken token=default){token.ThrowIfCancellationRequested();var read=(int)Math.Min(bytes.Length,Length-ReadBytes);bytes.Span[..read].Clear();ReadBytes+=read;return ValueTask.FromResult(read);}
        public override void Flush()=>throw new NotSupportedException();public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();public override void Write(byte[] bytes,int offset,int count)=>throw new NotSupportedException();protected override void Dispose(bool disposing){Disposed=true;base.Dispose(disposing);}
    }
    [AvaloniaTheory]
    [InlineData(320,700,1)]
    [InlineData(393,870,1)]
    [InlineData(932,430,2)]
    [InlineData(1100,900,3)]
    public async Task Resources_OriginalIconAndFontCardsFitBreakpointsAndKeepControlsCentered(int width,int height,int columns)
    {
        await using var f=await Fixture.CreateAsync(width,height);f.Resources.Items=[Icon(),Icon("two.png"),Icon("three.jpg"),Font(),Font("installed.otf",true)];var page=await OpenResources(f);var grid=ResourceCards(page);Assert.Equal(columns,grid.ColumnDefinitions.Count);Assert.All(grid.Children.OfType<Border>(),card=>Assert.InRange(card.Bounds.Height,85,88));Assert.Equal(46,Button(page,"返回上一页").Bounds.Height);Assert.Equal(44,Button(page,"导入资源").Bounds.Height);Assert.Contains("已保存 3 个 · 支持 PNG、JPEG",Texts(page));
        Assert.All(page.GetVisualDescendants().OfType<Button>(),button=>{Assert.Equal(VerticalAlignment.Center,button.VerticalContentAlignment);Assert.True(button.TranslatePoint(new Point(button.Bounds.Width,0),f.Window)!.Value.X<=width+.1);});
        await page.SelectKindAsync(WMResourceKind.Font);f.Window.UpdateLayout();grid=ResourceCards(page);Assert.Equal(columns,grid.ColumnDefinitions.Count);Assert.All(grid.Children.OfType<Border>(),card=>Assert.InRange(card.Bounds.Height,160,166));Assert.Contains("本地 1 款 · 云端可下载 1 款",Texts(page));Assert.Equal(44,Button(page,"下载字体 font.ttf").Bounds.Height);Assert.Equal(44,Button(page,"删除资源 installed.otf").Bounds.Height);Assert.Empty(f.Window.OwnedWindows);
        var import=(StackPanel)Button(page,"导入资源").Content!;Assert.Equal(Brushes.White.ToString(),((TextBlock)import.Children[1]).Foreground!.ToString());Assert.Equal(Brushes.White.ToString(),global::Avalonia.Controls.Documents.TextElement.GetForeground(import.Children[0])!.ToString());
    }
    private static Grid ResourceCards(Control page)=>page.GetVisualDescendants().OfType<Grid>().Single(x=>x.Children.Count>0&&x.Children.OfType<Border>().Count()==x.Children.Count&&x.ColumnSpacing==12&&x.RowSpacing==12);
    [AvaloniaFact]
    public async Task Resources_EmptyStatesAndNarrowImportOverviewMatchOriginalAndReturnToTheirCaller()
    {
        await using var f=await Fixture.CreateAsync(320);var page=await OpenResources(f);Assert.Contains("还没有个人图标",Texts(page));Assert.Contains("导入常用标志，设计模板时可以直接使用。",Texts(page));await page.SelectKindAsync(WMResourceKind.Font);Assert.Contains("还没有可用字体",Texts(page));Assert.Contains("本地 0 款 · 支持 TTF、OTF",Texts(page));Assert.Empty(f.Routes);Assert.True(await f.Shell.BackAsync());await page.PendingDisposal;Assert.Same(f.Profile,f.Shell.CurrentPage);
    }
    [AvaloniaFact]
    public async Task Resources_ListSwitchingIsLatestWinsAndFailedLoadOffersRetry()
    {
        await using var f=await Fixture.CreateAsync();var old=Pending<IReadOnlyList<WMResourceItem>>();f.Resources.Load=(kind,_)=>kind==WMResourceKind.Logo?old.Task:Task.FromResult<IReadOnlyList<WMResourceItem>>([Font()]);f.Profile.OpenDestination(MobileProfileDestination.Resources);var page=(MobileResourcesPage)f.Shell.CurrentPage;var stale=page.PendingLoad;var token=f.Resources.ListToken;Assert.Contains("正在加载资源…",Texts(page));await page.SelectKindAsync(WMResourceKind.Font);Assert.True(token.IsCancellationRequested);old.SetResult([Icon("stale.png")]);await stale;Assert.Contains("云端字体",Texts(page));Assert.DoesNotContain("stale",Texts(page));f.Resources.Load=(_,_)=>Task.FromException<IReadOnlyList<WMResourceItem>>(new IOException("资源离线"));await page.SelectKindAsync(WMResourceKind.Logo);Assert.True(Button(page,"重新加载资源").IsVisible);f.Resources.Load=(_,_)=>Task.FromResult<IReadOnlyList<WMResourceItem>>([Icon()]);Click(page,"重新加载资源");await page.PendingLoad;Assert.Contains("mark",Texts(page));
    }
    [AvaloniaTheory]
    [InlineData(WMResourceKind.Logo)]
    [InlineData(WMResourceKind.Font)]
    public async Task Resources_ImportUsesExactKindNameAndBytesAndDisposesFileAndStreamOnce(WMResourceKind kind)
    {
        await using var f=await Fixture.CreateAsync();var stream=new ResourceStream([1,2,3]);var released=0;var name=kind==WMResourceKind.Logo?"图标.png":"字体.otf";var page=new MobileResourcesPage(f.Resources,f.Shell,(selected,_)=>{Assert.Equal(kind,selected);return Task.FromResult<NativeResourceImportFile?>(new(name,_=>Task.FromResult<Stream>(stream),()=>{Assert.Equal(1,stream.Disposals);released++;}));});Assert.True(f.Shell.Push(page));await page.PendingLoad;await page.SelectKindAsync(kind);var changed=0;page.AssetsChanged+=()=>{changed++;return Task.CompletedTask;};await page.ImportAsync();var call=Assert.Single(f.Resources.Imported);Assert.Equal(kind,call.Kind);Assert.Equal(name,call.Name);Assert.Equal(new byte[]{1,2,3},call.Bytes);Assert.Equal(1,stream.Disposals);Assert.Equal(1,released);Assert.Equal(1,changed);Assert.False(page.IsBusy);Assert.Contains(Path.GetFileNameWithoutExtension(name),Texts(page));
    }
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Resources_SeekableAndStreamingImportsOver32MbCannotReachPersistence(bool seekable)
    {
        await using var f=await Fixture.CreateAsync();var input=new HugeResourceStream(seekable);var released=0;var page=new MobileResourcesPage(f.Resources,f.Shell,(_,_)=>Task.FromResult<NativeResourceImportFile?>(new("large.png",_=>Task.FromResult<Stream>(input),()=>released++)));Assert.True(f.Shell.Push(page));await page.PendingLoad;var notices=new List<(string,bool)>();page.Notice+=(text,error)=>notices.Add((text,error));await page.ImportAsync();Assert.Empty(f.Resources.Imported);Assert.Equal(("资源文件不能超过 32 MB。",true),Assert.Single(notices));Assert.Equal(seekable?0:NativeResourceImport.MaximumBytes+1L,input.ReadBytes);Assert.True(input.Disposed);Assert.Equal(1,released);
    }
    [AvaloniaFact]
    public async Task Resources_PickerCancelIsSilentAndBusyPickerBlocksDuplicateCommandsAndNavigation()
    {
        await using var f=await Fixture.CreateAsync();var selection=Pending<NativeResourceImportFile?>();var calls=0;var page=new MobileResourcesPage(f.Resources,f.Shell,(_,_)=>{calls++;return selection.Task;});Assert.True(f.Shell.Push(page));await page.PendingLoad;var notices=0;page.Notice+=(_,_)=>notices++;var importing=page.ImportAsync();await page.ImportAsync();await page.SelectKindAsync(WMResourceKind.Font);Assert.Equal(1,calls);Assert.Equal(WMResourceKind.Logo,page.Kind);Assert.False(await f.Shell.BackAsync());Assert.False(await f.Shell.NavigateAsync(MobileSection.Templates));selection.SetResult(null);await importing;Assert.Equal(0,notices);Assert.Empty(f.Resources.Imported);Assert.True(await f.Shell.BackAsync());await page.PendingDisposal;
    }
    [AvaloniaFact]
    public async Task Resources_ClosingPickerDisposesLateSelectionWithoutReadingItOrImporting()
    {
        await using var f=await Fixture.CreateAsync();var selection=Pending<NativeResourceImportFile?>();CancellationToken token=default;var page=new MobileResourcesPage(f.Resources,f.Shell,(_,cancellation)=>{token=cancellation;return selection.Task;});Assert.True(f.Shell.Push(page));await page.PendingLoad;var reads=0;var released=0;var importing=page.ImportAsync();page.Dispose();Assert.True(token.IsCancellationRequested);Assert.False(page.PendingDisposal.IsCompleted);selection.SetResult(new("late.png",_=>{reads++;return Task.FromResult<Stream>(new MemoryStream([1]));},()=>released++));await importing;await page.PendingDisposal;Assert.Equal(0,reads);Assert.Equal(1,released);Assert.Empty(f.Resources.Imported);
    }
    [AvaloniaFact]
    public async Task Resources_ClosingDuringFileOpenDisposesLateStreamAndDoesNotPersist()
    {
        await using var f=await Fixture.CreateAsync();var opened=Pending<Stream>();var input=new ResourceStream([1,2]);var released=0;var page=new MobileResourcesPage(f.Resources,f.Shell,(_,_)=>Task.FromResult<NativeResourceImportFile?>(new("late.png",_=>opened.Task,()=>released++)));Assert.True(f.Shell.Push(page));await page.PendingLoad;var importing=page.ImportAsync();page.Dispose();Assert.False(page.PendingDisposal.IsCompleted);opened.SetResult(input);await importing;await page.PendingDisposal;Assert.Equal(1,input.Disposals);Assert.Equal(1,released);Assert.Empty(f.Resources.Imported);
    }
    [AvaloniaFact]
    public async Task Resources_ClosingImportWaitsForPersistenceBeforeReleasingItsOwnedFileAndStream()
    {
        await using var f=await Fixture.CreateAsync();var persisted=Pending<WMResourceResult>();f.Resources.Import=_=>persisted.Task;var input=new ResourceStream([1,2,3]);var released=0;var page=new MobileResourcesPage(f.Resources,f.Shell,(_,_)=>Task.FromResult<NativeResourceImportFile?>(new("pending.png",_=>Task.FromResult<Stream>(input),()=>released++)));Assert.True(f.Shell.Push(page));await page.PendingLoad;var notices=0;page.Notice+=(_,_)=>notices++;var importing=page.ImportAsync();page.Dispose();Assert.True(f.Resources.ImportToken.IsCancellationRequested);Assert.False(page.PendingDisposal.IsCompleted);Assert.Equal(0,input.Disposals);Assert.Equal(0,released);persisted.SetResult(new(true,"late"));await importing;await page.PendingDisposal;Assert.Equal(1,input.Disposals);Assert.Equal(1,released);Assert.Equal(0,notices);
    }
    [AvaloniaFact]
    public async Task Resources_FailedImportShowsOneErrorAndDoesNotReloadOrNotifyAssetsChanged()
    {
        await using var f=await Fixture.CreateAsync();f.Resources.Import=_=>Task.FromResult(new WMResourceResult(false,"写入失败"));var input=new ResourceStream([1]);var page=new MobileResourcesPage(f.Resources,f.Shell,(_,_)=>Task.FromResult<NativeResourceImportFile?>(new("failed.png",_=>Task.FromResult<Stream>(input))));Assert.True(f.Shell.Push(page));await page.PendingLoad;var notices=new List<(string,bool)>();var changes=0;page.Notice+=(text,error)=>notices.Add((text,error));page.AssetsChanged+=()=>{changes++;return Task.CompletedTask;};var lists=f.Resources.Lists.Count;await page.ImportAsync();Assert.Equal(("写入失败",true),Assert.Single(notices));Assert.Equal(lists,f.Resources.Lists.Count);Assert.Equal(0,changes);Assert.False(page.IsBusy);Assert.Equal(1,input.Disposals);
    }
    [AvaloniaFact]
    public async Task Resources_DeleteRequiresConfirmationAndRepeatedCancelReopensTheSamePrompt()
    {
        await using var f=await Fixture.CreateAsync();var item=Icon();f.Resources.Items=[item];var page=await OpenResources(f);var deleting=page.DeleteAsync(item);Assert.Empty(f.Resources.Deletes);Click(f.Shell.Dialogs,"取消");await deleting;deleting=page.DeleteAsync(item);Assert.Equal(1,f.Shell.Dialogs.Count);Click(f.Shell.Dialogs,"删除");await deleting;Assert.Equal((WMResourceKind.Logo,"mark.png"),Assert.Single(f.Resources.Deletes));Assert.Contains("还没有个人图标",Texts(page));Assert.Equal(0,f.Shell.Dialogs.Count);
    }
    [AvaloniaFact]
    public async Task Resources_DisposingConfirmationClosesOnlyItsOwnedPromptWithoutDeleting()
    {
        await using var f=await Fixture.CreateAsync();var item=Icon();f.Resources.Items=[item];var page=await OpenResources(f);var deleting=page.DeleteAsync(item);Assert.Equal(1,f.Shell.Dialogs.Count);page.Dispose();await deleting;await page.PendingDisposal;Assert.Equal(0,f.Shell.Dialogs.Count);Assert.Empty(f.Resources.Deletes);
    }
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Resources_FailedAndClosingDeletePreserveOwnedStateUntilTheServiceSettles(bool close)
    {
        await using var f=await Fixture.CreateAsync();var item=Icon();f.Resources.Items=[item];var page=await OpenResources(f);var result=Pending<WMResourceResult>();f.Resources.Delete=_=>result.Task;var notices=new List<(string,bool)>();page.Notice+=(text,error)=>notices.Add((text,error));var deleting=page.DeleteAsync(item);Click(f.Shell.Dialogs,"删除");await Until(()=>f.Resources.Deletes.Count==1);if(close){page.Dispose();Assert.True(f.Resources.DeleteToken.IsCancellationRequested);Assert.False(page.PendingDisposal.IsCompleted);}result.SetResult(new(false,"删除失败"));await deleting;
        if(close){await page.PendingDisposal;Assert.Empty(notices);}else{Assert.Equal(("删除失败",true),Assert.Single(notices));Assert.True(Button(page,"删除资源 mark.png").IsEnabled);Assert.False(page.IsBusy);}
    }
    [AvaloniaFact]
    public async Task ResourceSession_ResetDismissesLateConfirmationAndReentrantCloseCannotOpenPicker()
    {
        var resources=new ResourceLibrary{Items=[Icon()]};await using var session=new NativeResourceLibrarySession(resources);await session.ReloadAsync();var confirmed=Pending<bool>();var deleting=session.DeleteAsync(resources.Items[0],(_,_,_)=>confirmed.Task);session.Reset();confirmed.SetResult(true);await deleting;Assert.Empty(resources.Deletes);
        Task closing=Task.CompletedTask;session.Changed+=()=>closing=session.DisposeAsync().AsTask();var pickers=0;await session.ImportAsync((_,_)=>{pickers++;return Task.FromResult<NativeResourceImportFile?>(null);});await closing;Assert.Equal(0,pickers);
    }
    [AvaloniaFact]
    public async Task Resources_DownloadInstallsThenDeletesExactFontAndRelaysOneChangePerCommit()
    {
        await using var f=await Fixture.CreateAsync();var cloud=Font();f.Resources.Items=[cloud];var changes=0;f.Profile.ResourceLibraryChanged+=()=>{changes++;return Task.CompletedTask;};var page=await OpenResources(f);await page.SelectKindAsync(WMResourceKind.Font);await page.DownloadAsync(cloud);Assert.Equal("font.ttf",Assert.Single(f.Resources.Downloads));Assert.Equal(1,changes);Assert.Contains("本地可用",Texts(page));var deleting=page.DeleteAsync(Assert.Single(f.Resources.Items));Click(f.Shell.Dialogs,"删除");await deleting;Assert.Equal((WMResourceKind.Font,"font.ttf"),Assert.Single(f.Resources.Deletes));Assert.Equal(2,changes);
    }
    [AvaloniaFact]
    public async Task Resources_BusyDownloadIsSingleFlightAndClosedPageRejectsItsLateToast()
    {
        await using var f=await Fixture.CreateAsync();var item=Font();f.Resources.Items=[item];var page=await OpenResources(f);await page.SelectKindAsync(WMResourceKind.Font);var result=Pending<WMResourceResult>();f.Resources.Download=_=>result.Task;var notices=0;page.Notice+=(_,_)=>notices++;var download=page.DownloadAsync(item);await page.DownloadAsync(item);Assert.Single(f.Resources.Downloads);Assert.False(await f.Shell.BackAsync());page.Dispose();Assert.True(f.Resources.DownloadToken.IsCancellationRequested);Assert.False(page.PendingDisposal.IsCompleted);result.SetResult(new(true,"late"));await download;await page.PendingDisposal;Assert.Equal(0,notices);
    }
    [AvaloniaFact]
    public async Task Resources_StaleButtonsAndCloudDeleteOrInstalledDownloadCannotMutateResources()
    {
        await using var f=await Fixture.CreateAsync();var icon=Icon();var cloud=Font();f.Resources.Items=[icon,cloud];var page=await OpenResources(f);var stale=Button(page,"删除资源 mark.png");await page.SelectKindAsync(WMResourceKind.Font);stale.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));await page.DeleteAsync(cloud);await page.DownloadAsync(icon);Assert.Empty(f.Resources.Deletes);Assert.Empty(f.Resources.Downloads);Assert.Equal(0,f.Shell.Dialogs.Count);
    }
    [AvaloniaFact]
    public async Task Resources_BackCancelsAndDrainsLateListWithoutRepopulatingOrNotifying()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenResources(f);var result=Pending<IReadOnlyList<WMResourceItem>>();f.Resources.Load=(_,_)=>result.Task;var loading=page.ReloadAsync();var token=f.Resources.ListToken;var notices=0;page.Notice+=(_,_)=>notices++;Assert.True(await f.Shell.BackAsync());Assert.True(token.IsCancellationRequested);Assert.False(page.PendingDisposal.IsCompleted);result.SetResult([Icon("late.png")]);await loading;await page.PendingDisposal;Assert.Equal(0,notices);Assert.Same(f.Profile,f.Shell.CurrentPage);
    }
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Resources_TabAndMutationCompletionRestoreKeyboardFocusForEscape(bool mutation)
    {
        await using var f=await Fixture.CreateAsync();f.Resources.Items=[Font()];var page=await OpenResources(f);Button(page,"字体库").Focus();Click(page,"字体库");await page.PendingLoad;if(mutation){Button(page,"下载字体 font.ttf").Focus();Click(page,"下载字体 font.ttf");await page.PendingAction;}await Until(()=>mutation?page.IsFocused:page.IsKeyboardFocusWithin);page.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});await Until(()=>ReferenceEquals(f.Shell.CurrentPage,f.Profile));await page.PendingDisposal;
    }
    [AvaloniaFact]
    public async Task Resources_ViewportPreviewsReusePixelsAcrossMutationAndReloadAndOnlyLoadVisibleCards()
    {
        await using var f=await Fixture.CreateAsync(393,600);var loads=new Dictionary<string,int>();f.Resources.Items=Enumerable.Range(0,40).Select(i=>Icon($"{i}.png",$"https://preview.example.test/{i}")).ToList();var page=new MobileResourcesPage(f.Resources,f.Shell,previewLoader:(url,_)=>{loads[url]=loads.GetValueOrDefault(url)+1;return Task.FromResult<Bitmap?>(Pixels());});Assert.True(f.Shell.Push(page));await page.PendingLoad;await Until(()=>loads.Count>0);await page.PendingImages;Assert.InRange(loads.Count,1,8);var image=page.GetVisualDescendants().OfType<Image>().First(x=>x.Source is not null);var original=image.Source;var id=AutomationProperties.GetAutomationId(image);var deleting=page.DeleteAsync(f.Resources.Items[0]);Assert.Same(original,image.Source);Click(f.Shell.Dialogs,"取消");await deleting;await page.ReloadAsync();await Until(()=>page.GetVisualDescendants().OfType<Image>().Any(x=>AutomationProperties.GetAutomationId(x)==id&&x.Source is not null));Assert.Same(original,page.GetVisualDescendants().OfType<Image>().Single(x=>AutomationProperties.GetAutomationId(x)==id).Source);Assert.All(loads.Values,x=>Assert.Equal(1,x));var scroll=(ScrollViewer)page.Content!;scroll.Offset=new Vector(0,1000);f.Window.UpdateLayout();await Until(()=>loads.Count>8);Assert.InRange(loads.Count,9,20);Assert.All(loads.Values,x=>Assert.Equal(1,x));
    }
    [AvaloniaFact]
    public async Task Resources_PreviewsShareIdenticalUrlsAndCloseWaitsForUncancelableDecoder()
    {
        await using var f=await Fixture.CreateAsync();f.Resources.Items=[Icon("first.png","https://preview.example.test/shared"),Icon("second.png","https://preview.example.test/shared")];var decoded=Pending<Bitmap?>();var loads=0;CancellationToken token=default;var page=new MobileResourcesPage(f.Resources,f.Shell,previewLoader:(_,cancellation)=>{loads++;token=cancellation;return decoded.Task;});Assert.True(f.Shell.Push(page));await page.PendingLoad;await Until(()=>loads==1);page.Dispose();Assert.True(token.IsCancellationRequested);Assert.False(page.PendingDisposal.IsCompleted);decoded.SetResult(Pixels());await page.PendingDisposal;Assert.All(page.GetVisualDescendants().OfType<Image>(),image=>Assert.Null(image.Source));Assert.Equal(1,loads);
    }
    [AvaloniaFact]
    public async Task ResourcePreviewCache_UsesConfiguredNativeSizeWithoutChangingMarketDefaults()
    {
        var url="data:image/png;base64,"+Convert.ToBase64String(Png());using var resources=new NativeMarketImageCache(null,NativeResourceImport.MaximumBytes,520,96);resources.SetVisibleUrls([url]);var first=await resources.GetAsync(url,CancellationToken.None);Assert.NotNull(first);Assert.Equal(520,first.PixelSize.Width);Assert.Same(first,await resources.GetAsync(url,CancellationToken.None));using var market=new NativeMarketImageCache(null);market.SetVisibleUrls([url]);Assert.Equal(360,(await market.GetAsync(url,CancellationToken.None))!.PixelSize.Width);
    }
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void DisabledPhosphorGlyph_PreservesColoredActionForegroundAndKeepsToolGray(bool colored)
    {
        var glyph=new PhosphorIcon("file-arrow-down"){Width=24,Height=24};global::Avalonia.Controls.Documents.TextElement.SetForeground(glyph,Brushes.White);var button=new Button{Content=glyph,IsEnabled=false,Classes={colored?"color-action":"tool"}};var window=new Window{Content=button,Width=100,Height=100};window.Show();
        try
        {
            window.UpdateLayout();using var raster=new RenderTargetBitmap(new PixelSize(24,24));raster.Render(glyph);using var bytes=new MemoryStream();raster.Save(bytes);bytes.Position=0;using var pixels=SKBitmap.Decode(bytes);var opaque=pixels.Pixels.Where(x=>x.Alpha>32).ToArray();Assert.NotEmpty(opaque);var expected=colored?SKColors.White:SKColor.Parse("#9AA6B5");Assert.All(opaque,pixel=>{Assert.InRange((int)pixel.Red,expected.Red-2,expected.Red+2);Assert.InRange((int)pixel.Green,expected.Green-2,expected.Green+2);Assert.InRange((int)pixel.Blue,expected.Blue-2,expected.Blue+2);});
        }
        finally{window.Close();}
    }
}
