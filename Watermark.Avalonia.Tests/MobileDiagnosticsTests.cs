using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.MobileUI;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed partial class MobileProfileAccountTests
{
    private static WMImagingDiagnosticSnapshot DiagnosticSnapshot(string name="test-native",bool loaded=true)=>new("Android","Arm64",4,loaded,name,31,4L<<30,20L<<30,
        Enum.GetValues<WMImagingFeature>().Select(feature=>new WMImagingCapabilityStatus(feature,true,true,true,4L<<30,20L<<30,null)).ToArray(),DateTime.UtcNow);
    private static WMWorkspaceTraceEvent DiagnosticTrace()=>new(DateTime.UtcNow,"local-session",null,null,"workspace-export-completed",new Dictionary<WMWorkspaceMetricStage,int>{{WMWorkspaceMetricStage.Decode,1},{WMWorkspaceMetricStage.Scale,1},{WMWorkspaceMetricStage.Replay,1},{WMWorkspaceMetricStage.Encode,1}},new Dictionary<WMWorkspaceMetricStage,double>{{WMWorkspaceMetricStage.Decode,12},{WMWorkspaceMetricStage.Scale,3},{WMWorkspaceMetricStage.Replay,20},{WMWorkspaceMetricStage.Encode,9}},256L<<20,false,false);
    private static async Task<MobileDiagnosticsPage> OpenDiagnostics(Fixture f)
    {
        f.Hub.NavigateSettings(MobileProfileDestination.Diagnostics);var page=Assert.IsType<MobileDiagnosticsPage>(f.Shell.CurrentPage);await page.PendingLoad;f.Window.UpdateLayout();return page;
    }
    private sealed class DiagnosticCapabilities:IWMImagingDiagnosticsService
    {
        public List<CancellationToken> Tokens=[];public Func<CancellationToken,Task<WMImagingDiagnosticSnapshot>> Capture=_=>Task.FromResult(DiagnosticSnapshot());
        public Task<WMImagingDiagnosticSnapshot> CaptureAsync(CancellationToken cancellationToken=default){Tokens.Add(cancellationToken);return Capture(cancellationToken);}
    }
    private sealed class DiagnosticReports:IWMDiagnosticReportExporter
    {
        public List<(string Path,string Name)> Calls=[];public CancellationToken Token;public Func<CancellationToken,Task<WMDiagnosticExportResult>> Save=_=>Task.FromResult(new WMDiagnosticExportResult(true,"saved.json"));
        public Task<WMDiagnosticExportResult> ExportAsync(string path,string name,CancellationToken cancellationToken=default){Calls.Add((path,name));Token=cancellationToken;return Save(cancellationToken);}
    }
    private sealed class DiagnosticTraces:IWMWorkspaceTraceStore
    {
        public List<int> TraceReads=[],LogReads=[];public List<WMDiagnosticLogEvent> Recorded=[];public int Reports,Clears;public WMImagingDiagnosticSnapshot? ReportSnapshot;public CancellationToken ReportToken,ClearToken;
        public Func<CancellationToken,Task<IReadOnlyList<WMWorkspaceTraceEvent>>> ReadTraces=_=>Task.FromResult<IReadOnlyList<WMWorkspaceTraceEvent>>([]);
        public Func<CancellationToken,Task<IReadOnlyList<WMDiagnosticLogEvent>>> ReadLogs=_=>Task.FromResult<IReadOnlyList<WMDiagnosticLogEvent>>([]);
        public Func<CancellationToken,Task<string>> Create=_=>Task.FromResult("source.json");public Func<CancellationToken,Task> Clear=_=>Task.CompletedTask;public bool FailLog;
        public Task RecordAsync(WMWorkspaceTraceEvent entry,CancellationToken cancellationToken=default)=>Task.CompletedTask;
        public Task RecordLogAsync(WMDiagnosticLogEvent entry,CancellationToken cancellationToken=default){Recorded.Add(entry);return FailLog?Task.FromException(new IOException("日志目录不可写")):Task.CompletedTask;}
        public Task<IReadOnlyList<WMWorkspaceTraceEvent>> ReadLatestAsync(int take=100,CancellationToken cancellationToken=default){TraceReads.Add(take);return ReadTraces(cancellationToken);}
        public Task<IReadOnlyList<WMDiagnosticLogEvent>> ReadLatestLogsAsync(int take=200,CancellationToken cancellationToken=default){LogReads.Add(take);return ReadLogs(cancellationToken);}
        public Task<string> CreateReportAsync(WMImagingDiagnosticSnapshot? imaging=null,CancellationToken cancellationToken=default){Reports++;ReportSnapshot=imaging;ReportToken=cancellationToken;return Create(cancellationToken);}
        public Task ClearAsync(CancellationToken cancellationToken=default){Clears++;ClearToken=cancellationToken;return Clear(cancellationToken);}
    }

    [AvaloniaTheory]
    [InlineData(320,700,2,1)]
    [InlineData(393,870,2,1)]
    [InlineData(932,430,3,2)]
    [InlineData(1100,900,3,2)]
    public async Task MobileDiagnostics_OriginalCardsToolbarAndCenteredIconsFitAllWidths(int width,int height,int columns,int toolbarColumns)
    {
        await using var f=await Fixture.CreateAsync(width,height);var page=await OpenDiagnostics(f);var buttons=page.GetVisualDescendants().OfType<Button>().ToArray();Assert.Equal(4,buttons.Length);Assert.All(buttons,x=>{Assert.Equal(VerticalAlignment.Center,x.VerticalContentAlignment);Assert.InRange(x.TranslatePoint(default,f.Window)!.Value.X,0,width);Assert.True(x.TranslatePoint(new Point(x.Bounds.Width,0),f.Window)!.Value.X<=width);});
        Assert.Equal(48,Button(page,"返回上一页").Bounds.Height);Assert.Equal(58,Button(page,"导出诊断日志").Bounds.Height);var toolbar=(Grid)Button(page,"导出诊断日志").Parent!;Assert.Equal(toolbarColumns,toolbar.ColumnDefinitions.Count);Assert.Equal(toolbarColumns==1?48:58,Button(page,"清除").Bounds.Height);
        var values=page.GetVisualDescendants().OfType<Grid>().Single(x=>x.Children.Count==6&&x.Children.OfType<StackPanel>().Any(p=>p.Children.OfType<TextBlock>().Any(t=>t.Text=="设备")));Assert.Equal(columns,values.ColumnDefinitions.Count);
        Assert.Contains("4.0 GB",Texts(page));Assert.Contains("0x0000001F",Texts(page));Assert.Contains("RAW 单图",Texts(page));Assert.Contains("16 位 TIFF",Texts(page));Assert.Empty(f.Window.OwnedWindows);Assert.Equal(25,Assert.Single(f.DiagnosticTraces.TraceReads));Assert.Equal(100,Assert.Single(f.DiagnosticTraces.LogReads));Assert.Single(f.DiagnosticCapabilities.Tokens);
        foreach(var icon in page.GetVisualDescendants().OfType<Controls.PhosphorIcon>())Assert.Equal(24,icon.Width);
    }
    [AvaloniaFact]
    public async Task MobileDiagnostics_SafeAreaIsOwnedOnceAndWideContentIsCenteredAt720Pixels()
    {
        await using var f=await Fixture.CreateAsync(1100,900);
        var page=await OpenDiagnostics(f);
        f.Hub.ApplySafeArea(new(0,24,0,20));
        f.Window.UpdateLayout();
        var frame=Assert.IsType<Border>(Assert.IsType<ScrollViewer>(page.Content).Content);
        var back=Button(page,"返回上一页").TranslatePoint(default,f.Window)!.Value;
        Assert.Equal(f.Window.ClientSize.Width,page.Bounds.Width);
        Assert.Equal(720,frame.Bounds.Width);
        Assert.Equal((f.Window.ClientSize.Width-720)/2d+18,back.X);
        // The 48 DIP header button is centered in the title row, so allow its extra vertical offset.
        Assert.InRange(back.Y,18+24,18+24+8);
        Assert.Equal(116,frame.Padding.Bottom);
    }
    [AvaloniaFact]
    public async Task MobileDiagnostics_RoutesFromProfileAndSettingsReturnToTheirActualCaller()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenDiagnostics(f);Assert.True(await f.Shell.BackAsync());await page.PendingDisposal;Assert.Same(f.Menu,f.Shell.CurrentPage);await f.Hub.PendingLoad;Click(f.Hub,"诊断与日志");page=Assert.IsType<MobileDiagnosticsPage>(f.Shell.CurrentPage);await page.PendingLoad;Assert.True(await f.Shell.BackAsync());await page.PendingDisposal;Assert.Same(f.Menu,f.Shell.CurrentPage);
    }
    [AvaloniaFact]
    public async Task MobileDiagnostics_PersistentBackendAndFeatureProblemsRemainInTheirCards()
    {
        await using var f=await Fixture.CreateAsync();var snapshot=DiagnosticSnapshot(loaded:false) with{ErrorMessage="原生后端加载失败",Features=[new(WMImagingFeature.Raw,false,false,false,0,0,"设备内存不足")]};f.DiagnosticCapabilities.Capture=_=>Task.FromResult(snapshot);var page=await OpenDiagnostics(f);Assert.Contains("原生后端不可用",Texts(page));Assert.Contains("原生后端加载失败",Texts(page));Assert.Contains("设备内存不足",Texts(page));Assert.Contains("未开放",Texts(page));Assert.Equal(0,f.Shell.Dialogs.Count);
    }
    [AvaloniaFact]
    public async Task MobileDiagnostics_ShowsCanonicalPerformanceCountsAndLatestProblemWithoutAnotherCapture()
    {
        await using var f=await Fixture.CreateAsync();f.DiagnosticTraces.ReadTraces=_=>Task.FromResult<IReadOnlyList<WMWorkspaceTraceEvent>>([DiagnosticTrace()]);f.DiagnosticTraces.ReadLogs=_=>Task.FromResult<IReadOnlyList<WMDiagnosticLogEvent>>([new(DateTime.UtcNow,WMDiagnosticLogLevel.Error,"test","decode-failed","可保留的本机错误"),new(DateTime.UtcNow,WMDiagnosticLogLevel.Warning,"test","low-memory"),new(DateTime.UtcNow,WMDiagnosticLogLevel.Critical,"test","device-lost")]);var page=await OpenDiagnostics(f);Assert.Contains("1 次 / 12 ms",Texts(page));Assert.Contains("1 次 / 20 ms",Texts(page));Assert.Contains("256 MB",Texts(page));Assert.Contains("1 / 2",Texts(page));Assert.Contains("最近错误",Texts(page));Assert.Contains("decode-failed",Texts(page));Assert.Contains("可保留的本机错误",Texts(page));Assert.Single(f.DiagnosticCapabilities.Tokens);
    }
    [AvaloniaFact]
    public async Task MobileDiagnostics_ThreeReadsRunTogetherAndDuplicateRefreshDoesNotQueue()
    {
        await using var f=await Fixture.CreateAsync();var capability=Pending<WMImagingDiagnosticSnapshot>();var traces=Pending<IReadOnlyList<WMWorkspaceTraceEvent>>();var logs=Pending<IReadOnlyList<WMDiagnosticLogEvent>>();f.DiagnosticCapabilities.Capture=_=>capability.Task;f.DiagnosticTraces.ReadTraces=_=>traces.Task;f.DiagnosticTraces.ReadLogs=_=>logs.Task;
        f.Hub.NavigateSettings(MobileProfileDestination.Diagnostics);var page=(MobileDiagnosticsPage)f.Shell.CurrentPage;var loading=page.PendingLoad;Assert.Single(f.DiagnosticCapabilities.Tokens);Assert.Single(f.DiagnosticTraces.TraceReads);Assert.Single(f.DiagnosticTraces.LogReads);await page.RefreshAsync();Assert.Single(f.DiagnosticCapabilities.Tokens);Assert.Contains("正在读取本机能力…",Texts(page));Assert.Contains(page.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Path>(),x=>x.Width==28&&x.Classes.Contains("diagnostic-spinner"));Assert.False(Button(page,"导出诊断日志").IsEnabled);
        capability.SetResult(DiagnosticSnapshot());traces.SetResult([]);logs.SetResult([]);await loading;Assert.True(Button(page,"重新检测").IsEnabled);Assert.Empty(page.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Path>());
    }
    [AvaloniaFact]
    public async Task MobileDiagnostics_FailedReadUsesOneToastAndCanRetryWithoutAStuckSpinner()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenDiagnostics(f);var notices=new List<(string,bool)>();page.Notice+=(text,error)=>notices.Add((text,error));f.DiagnosticCapabilities.Capture=_=>Task.FromException<WMImagingDiagnosticSnapshot>(new IOException("诊断离线"));await page.RefreshAsync();Assert.Equal(("诊断离线",true),Assert.Single(notices));Assert.Contains("test-native",Texts(page));Assert.True(Button(page,"重新检测").IsEnabled);f.DiagnosticCapabilities.Capture=_=>Task.FromResult(DiagnosticSnapshot("recovered"));await page.RefreshAsync();Assert.Contains("recovered",Texts(page));
    }
    [AvaloniaFact]
    public async Task MobileDiagnostics_DetachedReadCancelsAndReattachLatestWins()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenDiagnostics(f);var old=Pending<WMImagingDiagnosticSnapshot>();f.DiagnosticCapabilities.Capture=_=>old.Task;var stale=page.RefreshAsync();var token=f.DiagnosticCapabilities.Tokens[^1];Assert.True(f.Shell.Push(new Border()));Assert.True(token.IsCancellationRequested);f.DiagnosticCapabilities.Capture=_=>Task.FromResult(DiagnosticSnapshot("latest"));Assert.True(await f.Shell.BackAsync());await page.PendingLoad;old.SetResult(DiagnosticSnapshot("stale"));await stale;Assert.Contains("latest",Texts(page));Assert.DoesNotContain("stale",Texts(page));
    }
    [AvaloniaFact]
    public async Task MobileDiagnostics_BackCancelsReadingAndWaitsForAllLateReadsWithoutNotice()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenDiagnostics(f);var old=Pending<WMImagingDiagnosticSnapshot>();f.DiagnosticCapabilities.Capture=_=>old.Task;var reading=page.RefreshAsync();var notices=0;page.Notice+=(_,_)=>notices++;Assert.True(await f.Shell.BackAsync());Assert.True(f.DiagnosticCapabilities.Tokens[^1].IsCancellationRequested);Assert.False(page.PendingDisposal.IsCompleted);old.SetResult(DiagnosticSnapshot("late"));await reading;await page.PendingDisposal;Assert.Equal(0,notices);Assert.Same(f.Menu,f.Shell.CurrentPage);
    }
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MobileDiagnostics_ReportUsesCurrentSnapshotOnceAndOptionalLogFailureCannotBlockSaving(bool failedLog)
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenDiagnostics(f);f.DiagnosticTraces.FailLog=failedLog;var notices=new List<(string,bool)>();page.Notice+=(text,error)=>notices.Add((text,error));await page.ExportAsync();var call=Assert.Single(f.DiagnosticReports.Calls);Assert.Equal("source.json",call.Path);Assert.Matches("^litograph-diagnostics-[0-9]{8}-[0-9]{6}\\.json$",call.Name);Assert.Equal("test-native",f.DiagnosticTraces.ReportSnapshot!.BackendVersion);Assert.Equal(1,f.DiagnosticTraces.Reports);Assert.Single(f.DiagnosticCapabilities.Tokens);Assert.False(page.IsBusy);Assert.Contains("已导出",Assert.Single(notices).Item1);Assert.False(notices[0].Item2);Assert.Equal(new[]{"diagnostic-export-started","diagnostic-export-completed"},f.DiagnosticTraces.Recorded.Select(x=>x.EventName));
    }
    [AvaloniaFact]
    public async Task MobileDiagnostics_BusySaveBlocksNavigationAndOtherCommandsWithoutDuplicatingTheReport()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenDiagnostics(f);var save=Pending<WMDiagnosticExportResult>();f.DiagnosticReports.Save=_=>save.Task;var saving=page.ExportAsync();Assert.True(page.IsBusy);Assert.Contains("正在导出…",Texts(page));Assert.False(Button(page,"返回上一页").IsEnabled);Assert.False(await f.Shell.BackAsync());await page.ExportAsync();await page.ClearAsync();await page.RefreshAsync();Assert.Single(f.DiagnosticReports.Calls);Assert.Equal(0,f.DiagnosticTraces.Clears);Assert.Single(f.DiagnosticCapabilities.Tokens);save.SetResult(new(true,"saved.json"));await saving;Assert.False(page.IsBusy);
    }
    [AvaloniaTheory]
    [InlineData(0,"已取消导出。",false)]
    [InlineData(1,"存储不可写",true)]
    [InlineData(2,"写入失败",true)]
    public async Task MobileDiagnostics_SaveCancellationAndErrorsShowOneToastAndRestoreRetry(int mode,string expected,bool error)
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenDiagnostics(f);var notices=new List<(string,bool)>();page.Notice+=(text,isError)=>notices.Add((text,isError));f.DiagnosticReports.Save=_=>mode switch{0=>Task.FromException<WMDiagnosticExportResult>(new OperationCanceledException()),1=>Task.FromResult(new WMDiagnosticExportResult(false,null,"存储不可写")),_=>Task.FromException<WMDiagnosticExportResult>(new IOException("写入失败"))};await page.ExportAsync();Assert.Equal((expected,error),Assert.Single(notices));Assert.False(page.IsBusy);Assert.True(Button(page,"导出诊断日志").IsEnabled);if(mode==2){var failure=Assert.Single(f.DiagnosticTraces.Recorded,x=>x.EventName=="diagnostic-export-failed");Assert.Equal(typeof(IOException).FullName,failure.ExceptionType);Assert.StartsWith("0x",failure.ErrorCode);Assert.NotNull(failure.StackTrace);}
    }
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MobileDiagnostics_CloseCancelsAndDrainsReportStagesRejectingLateSaveOrPicker(bool picker)
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenDiagnostics(f);var report=Pending<string>();var save=Pending<WMDiagnosticExportResult>();if(picker)f.DiagnosticReports.Save=_=>save.Task;else f.DiagnosticTraces.Create=_=>report.Task;var notices=0;page.Notice+=(_,_)=>notices++;var exporting=page.ExportAsync();page.Dispose();Assert.True((picker?f.DiagnosticReports.Token:f.DiagnosticTraces.ReportToken).IsCancellationRequested);Assert.False(page.PendingDisposal.IsCompleted);if(picker)save.SetResult(new(true,"late.json"));else report.SetResult("late.json");await exporting;await page.PendingDisposal;Assert.Equal(0,notices);Assert.Equal(picker?1:0,f.DiagnosticReports.Calls.Count);Assert.DoesNotContain(f.DiagnosticTraces.Recorded,x=>x.EventName=="diagnostic-export-completed");
    }
    [AvaloniaFact]
    public async Task MobileDiagnostics_ClearResetsBothLocalListsAndSerializesAgainstOtherCommands()
    {
        await using var f=await Fixture.CreateAsync();f.DiagnosticTraces.ReadTraces=_=>Task.FromResult<IReadOnlyList<WMWorkspaceTraceEvent>>([DiagnosticTrace()]);f.DiagnosticTraces.ReadLogs=_=>Task.FromResult<IReadOnlyList<WMDiagnosticLogEvent>>([new(DateTime.UtcNow,WMDiagnosticLogLevel.Warning,"test","low-memory")]);var page=await OpenDiagnostics(f);var clear=Pending<bool>();f.DiagnosticTraces.Clear=_=>clear.Task;var clearing=page.ClearAsync();await page.ClearAsync();await page.ExportAsync();Assert.Equal(1,f.DiagnosticTraces.Clears);Assert.Empty(f.DiagnosticReports.Calls);Assert.Contains("正在清除…",Texts(page));Assert.False(await f.Shell.BackAsync());clear.SetResult(true);await clearing;Assert.Contains("还没有工作台性能记录。完成一次预览、拼图或导出后会在这里显示。",Texts(page));Assert.DoesNotContain("low-memory",Texts(page));Assert.Contains("test-native",Texts(page));
    }
    [AvaloniaFact]
    public async Task MobileDiagnostics_FailedClearKeepsOldMetricsAndCanRetry()
    {
        await using var f=await Fixture.CreateAsync();f.DiagnosticTraces.ReadTraces=_=>Task.FromResult<IReadOnlyList<WMWorkspaceTraceEvent>>([DiagnosticTrace()]);var page=await OpenDiagnostics(f);f.DiagnosticTraces.Clear=_=>Task.FromException(new IOException("清除失败"));var notices=new List<(string,bool)>();page.Notice+=(text,error)=>notices.Add((text,error));await page.ClearAsync();Assert.Equal(("清除失败",true),Assert.Single(notices));Assert.Contains("workspace-export-completed",Texts(page));Assert.False(page.IsBusy);f.DiagnosticTraces.Clear=_=>Task.CompletedTask;await page.ClearAsync();Assert.DoesNotContain("workspace-export-completed",Texts(page));
    }
    [AvaloniaFact]
    public async Task MobileDiagnostics_ClosingClearWaitsForStoreAndSuppressesItsLateToast()
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenDiagnostics(f);var clear=Pending<bool>();f.DiagnosticTraces.Clear=_=>clear.Task;var notices=0;page.Notice+=(_,_)=>notices++;var clearing=page.ClearAsync();page.Dispose();Assert.True(f.DiagnosticTraces.ClearToken.IsCancellationRequested);Assert.False(page.PendingDisposal.IsCompleted);clear.SetResult(true);await clearing;await page.PendingDisposal;Assert.Equal(0,notices);
    }
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MobileDiagnostics_RefreshAndExportRestoreFocusSoEscapeReturnsWithoutAnExtraTap(bool export)
    {
        await using var f=await Fixture.CreateAsync();var page=await OpenDiagnostics(f);var button=Button(page,export?"导出诊断日志":"重新检测");button.Focus();Click(page,export?"导出诊断日志":"重新检测");await (export?page.PendingAction:page.PendingLoad);await Until(()=>page.IsFocused);page.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});await Until(()=>ReferenceEquals(f.Shell.CurrentPage,f.Menu));await page.PendingDisposal;
    }
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiagnosticsSession_RegistersWorkBeforeReentrantCloseAndDoesNotStartServicesAfterCancellation(bool export)
    {
        var capabilities=new DiagnosticCapabilities();var traces=new DiagnosticTraces();var reports=new DiagnosticReports();var session=new NativeDiagnosticsSession(new(capabilities,traces,reports));Task closing=Task.CompletedTask;
        if(export)await session.ActivateAsync();session.Changed+=()=>{closing=session.DisposeAsync().AsTask();};await (export?session.ExportAsync():session.ActivateAsync());await closing;await session.DisposeAsync();Assert.Equal(export?1:0,capabilities.Tokens.Count);Assert.Equal(0,traces.Reports);Assert.Empty(reports.Calls);
    }
    [AvaloniaFact]
    public async Task DesktopDiagnostics_NavigationCancelsReportCreationAndCannotOpenALatePicker()
    {
        var capabilities=new DiagnosticCapabilities();var traces=new DiagnosticTraces();var reports=new DiagnosticReports();await using var page=new Controls.DiagnosticsControls(new(capabilities,traces,reports));var window=new Window{Content=page};window.Show();
        try
        {
            await page.ActivateAsync();var report=Pending<string>();traces.Create=_=>report.Task;var notices=0;page.Notice+=(_,_)=>notices++;var exporting=page.ExportAsync();page.Deactivate();Assert.True(traces.ReportToken.IsCancellationRequested);report.SetResult("late.json");await exporting;Assert.Empty(reports.Calls);Assert.Equal(0,notices);await page.ActivateAsync();Assert.True(Button(page,"导出诊断日志").IsEnabled);
        }
        finally{window.Close();}
    }
    [AvaloniaFact]
    public async Task DiagnosticExporter_CancellationWhileUiDispatchIsQueuedDoesNotOpenThePicker()
    {
        var window=new Window();window.Show();using var cancellation=new CancellationTokenSource();
        try
        {
            var exporter=new NativeDiagnosticReportExporter(window);
            var queued=Task.Factory.StartNew(()=>exporter.ExportAsync("unused.json","unused.json",cancellation.Token),CancellationToken.None,TaskCreationOptions.DenyChildAttach,TaskScheduler.Default);
            var exporting=queued.GetAwaiter().GetResult();Assert.False(exporting.IsCompleted);cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>exporting);
        }
        finally{window.Close();}
    }
    [AvaloniaFact]
    public async Task MobileDiagnostics_ActualHostReportPreservesRedactionAndDoesNotDecodeRenderOrEncodeAgain()
    {
        var directory=Path.Combine(Path.GetTempPath(),"watermark-mobile-diagnostics",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try
        {
            await using var host=new WMNativeWorkspaceHost(Path.Combine(directory,"sessions"));await host.CreateAsync();await host.Traces.RecordLogAsync(new(DateTime.UtcNow,WMDiagnosticLogLevel.Error,"test","test-error","Cannot read /Users/private/photo.jpg user@example.com token=secret"));
            var photo=Path.Combine(directory,"photo.png");using(var bitmap=new SKBitmap(80,60)){bitmap.Erase(SKColors.Coral);using var pixels=bitmap.Encode(SKEncodedImageFormat.Png,100);File.WriteAllBytes(photo,pixels.ToArray());}
            await host.Controller.ImportMediaAsync([new WMPhotoImportSource("source.png",_=>Task.FromResult<Stream>(File.OpenRead(photo)))]);var before=host.Metrics.Snapshot();await using var f=await Fixture.CreateAsync();var reports=new DiagnosticReports();var page=new MobileDiagnosticsPage(new(host.Diagnostics,host.Traces,reports),f.Shell);Assert.True(f.Shell.Push(page,handlesBottomSafeArea:true));await page.PendingLoad;await page.ExportAsync();Assert.Equal(before.Calls,host.Metrics.Snapshot().Calls);var path=Assert.Single(reports.Calls).Path;var json=await File.ReadAllTextAsync(path);Assert.DoesNotContain("user@example.com",json);Assert.DoesNotContain("token=secret",json);Assert.DoesNotContain("/Users/private",json);using var report=JsonDocument.Parse(json);Assert.Equal(4,report.RootElement.GetProperty("imaging").GetProperty("nativeAbiVersion").GetInt32());Assert.True(report.RootElement.GetProperty("workspaceEvents").GetArrayLength()>0);
        }
        finally{Directory.Delete(directory,true);}
    }
}
