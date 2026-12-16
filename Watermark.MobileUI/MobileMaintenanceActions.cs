using Avalonia.Threading;
using Watermark.MobileUI.Platform;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>Application-owned maintenance state shared by the retained profile and settings pages.</summary>
public sealed class MobileMaintenanceActions:IDisposable
{
    private readonly IWMCacheMaintenanceService cache;
    private readonly MobileStagingCache? staging;
    private readonly MobilePageNavigator shell;
    private readonly CancellationTokenSource lifetime=new();
    private readonly HashSet<Task> operations=[];
    private readonly List<IDisposable> activeDialogs=[];
    private CancellationTokenSource? downloadCancellation;
    private bool disposed,checking,cacheBusy;
    private long measureVersion;
    private long stagingMeasureVersion;
    public IWMAppUpdateService Updates{get;}
    public IWMExternalActionService External{get;}
    public bool IsAndroid{get;}
    public bool CacheBusy=>cacheBusy;
    public bool UpdateBusy=>checking||Updates.State.IsChecking||Updates.State.IsDownloading;
    public bool CanCancelUpdate=>downloadCancellation is {IsCancellationRequested:false}&&Updates.State.IsDownloading;
    public bool IsCancellingUpdate=>downloadCancellation is {IsCancellationRequested:true}&&Updates.State.IsDownloading;
    public WMCacheSummary? Summary{get;private set;}
    public bool HasStagingCache => staging is not null;
    public string StagingDescription { get; private set; } = "计算中…";
    public string CacheDescription{get;private set;}="计算中…";
    public Task PendingAction{get;private set;}=Task.CompletedTask;
    public Task PendingDisposal{get;private set;}=Task.CompletedTask;
    public event Action? Changed;
    public event Action<WMCacheArea>? CacheCleared;
    public event Action<string,bool>? Notice;
    public MobileMaintenanceActions(IWMCacheMaintenanceService cache,IWMAppUpdateService updates,IWMExternalActionService external,
        MobilePageNavigator shell,bool isAndroid=false, MobileStagingCache? staging=null)
    {this.cache=cache;this.staging=staging;Updates=updates;External=external;this.shell=shell;IsAndroid=isAndroid;updates.Changed+=UpdatesChanged;}
    private void UpdatesChanged()
    {
        if(disposed)return;
        if(Dispatcher.UIThread.CheckAccess())Changed?.Invoke();
        else Dispatcher.UIThread.Post(()=>{if(!disposed)Changed?.Invoke();});
    }
    private Task Run(Func<Task> action){var task=action();operations.Add(task);_=Observe(task);PendingAction=task;return task;}
    private async Task Observe(Task task){try{await task;}catch{}finally{operations.Remove(task);}}
    public Task MeasureAsync()=>Run(async()=>
    {
        if(disposed||cacheBusy)return;var version=++measureVersion;
        var stagingMeasurement = staging is null ? Task.CompletedTask : MeasureStagingAsync(staging, ++stagingMeasureVersion);
        try{var summary=await cache.MeasureAsync(lifetime.Token);if(disposed||version!=measureVersion)return;Summary=summary;CacheDescription=FormatBytes(summary.TotalBytes)+"，可安全清理";Changed?.Invoke();}
        catch(OperationCanceledException){}catch(Exception ex){if(!disposed&&version==measureVersion){CacheDescription="暂时无法计算缓存";Changed?.Invoke();Report(ex.Message,true);}}
        finally { await stagingMeasurement; }
    });
    private async Task MeasureStagingAsync(MobileStagingCache cache, long version)
    {
        string description;
        try { description = FormatStagingBytes(await Task.Run(cache.GetCurrentSizeBytes, lifetime.Token)); }
        catch (OperationCanceledException) { return; }
        catch (IOException) { description = "暂时无法计算占用"; }
        catch (UnauthorizedAccessException) { description = "暂时无法计算占用"; }
        if (disposed || version != stagingMeasureVersion) return;
        StagingDescription = description;
        Changed?.Invoke();
    }

    public Task ClearStagingAsync() => Run(async () =>
    {
        if (disposed || cacheBusy || staging is null) return;
        cacheBusy = true;
        var version = ++stagingMeasureVersion;
        Changed?.Invoke();
        try
        {
            await staging.ClearAsync(lifetime.Token);
            await MeasureStagingAsync(staging, version);
            Report("已清理可删除的外置暂存。");
        }
        catch (OperationCanceledException) { }
        catch (IOException) { Report("暂时无法清理外置暂存。", true); }
        catch (UnauthorizedAccessException) { Report("暂时无法清理外置暂存。", true); }
        finally
        {
            cacheBusy = false;
            if (!disposed) Changed?.Invoke();
        }
    });

    private static string FormatStagingBytes(long bytes) => bytes < 1024 ? $"{bytes} B" : FormatBytes(bytes);
    public Task ClearCacheAsync(WMCacheArea area)=>Run(async()=>
    {
        if(disposed||cacheBusy||!Enum.IsDefined(area))return;cacheBusy=true;measureVersion++;Changed?.Invoke();
        try
        {
            if(area!=WMCacheArea.Temporary)
            {
                if(!await ConfirmAsync("确认重置",area==WMCacheArea.LogoLibrary?"将删除个人导入图标并重新下载内置图标，是否继续？":"将删除市场预览缓存，是否继续？","重置")||disposed)return;
            }
            var result=await cache.ClearAsync(area,lifetime.Token);if(disposed||lifetime.IsCancellationRequested)return;Summary=result.Summary;
            CacheDescription=result.Succeeded&&area==WMCacheArea.Temporary?"临时缓存已清理":FormatBytes(result.Summary.TotalBytes)+"，可安全清理";
            Report(result.Message,!result.Succeeded);if(result.Succeeded)CacheCleared?.Invoke(area);
        }
        catch(OperationCanceledException){}catch(Exception ex){Report(ex.Message,true);}finally{cacheBusy=false;if(!disposed)Changed?.Invoke();}
    });
    public Task CheckUpdateAsync(bool silent=false,bool useAvailable=true)=>Run(async()=>
    {
        if(disposed||UpdateBusy)return;checking=true;Changed?.Invoke();
        try
        {
            if(useAvailable&&IsAndroid&&Updates.State.UpdateAvailable&&!Updates.State.HasError){await StartUpdateCoreAsync();return;}
            var state=await Updates.CheckAsync(lifetime.Token);if(disposed||lifetime.IsCancellationRequested)return;
            if(state.HasError){Report(state.Message??"检查更新失败。",true);return;}
            if(state.UpdateAvailable&&IsAndroid){await StartUpdateCoreAsync();return;}
            if(!silent||state.UpdateAvailable)Report(state.Message??"检查完成。");
        }
        catch(OperationCanceledException){}catch(Exception ex){Report(ex.Message,true);}finally{checking=false;if(!disposed)Changed?.Invoke();}
    });
    public Task StartUpdateAsync()=>Run(async()=>
    {if(disposed||UpdateBusy||!Updates.State.UpdateAvailable)return;checking=true;Changed?.Invoke();try{await StartUpdateCoreAsync();}catch(OperationCanceledException){}catch(Exception ex){Report(ex.Message,true);}finally{checking=false;if(!disposed)Changed?.Invoke();}});
    public void CancelUpdateDownload()
    {
        if(disposed||downloadCancellation is not {IsCancellationRequested:false} cts)return;
        try{cts.Cancel();}catch(ObjectDisposedException){}
        Changed?.Invoke();
    }
    private async Task StartUpdateCoreAsync()
    {
        if(IsAndroid)
        {
            if(!await ConfirmUpdateAsync()||disposed)return;
        }
        using var localCancellation=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        downloadCancellation=localCancellation;
        Changed?.Invoke();
        try
        {
            var result=await Updates.StartUpdateAsync(localCancellation.Token);
            if(!disposed&&!lifetime.IsCancellationRequested)Report(result.Message,!result.Succeeded);
        }
        catch(OperationCanceledException)when(localCancellation.IsCancellationRequested&&!lifetime.IsCancellationRequested)
        {
            if(!disposed)Report("已取消更新下载。");
        }
        finally
        {
            if(ReferenceEquals(downloadCancellation,localCancellation))downloadCancellation=null;
            if(!disposed)Changed?.Invoke();
        }
    }
    public Task OpenUrlAsync(string url)=>Run(async()=>{if(disposed)return;try{await External.OpenUrlAsync(url);}catch(Exception ex){Report(ex.Message,true);}});
    private async Task<bool> ConfirmAsync(string title,string message,string yes)
    {using var prompt=MobileApplicationForms.Confirm(shell,title,message,yes);activeDialogs.Add(prompt);try{return await prompt.Result;}finally{activeDialogs.Remove(prompt);}}
    private async Task<bool> ConfirmUpdateAsync()
    {using var prompt=MobileUpdateDialog.Confirm(shell.Dialogs,Updates,IsAndroid);activeDialogs.Add(prompt);try{return await prompt.Result;}finally{activeDialogs.Remove(prompt);}}
    public Task CopyGroupAsync()=>Run(async()=>{if(disposed)return;try{await External.CopyTextAsync("836325187");Report("群号已复制。");}catch(Exception ex){Report(ex.Message,true);}});
    private void Report(string message,bool error=false){if(disposed)return;shell.ShowToast(message,error);Notice?.Invoke(message,error);}
    public static string FormatBytes(long value)=>value<1024*1024?$"{value/1024d:0.#} KB":$"{value/1024d/1024d:0.#} MB";
    public void Dispose(){if(disposed)return;disposed=true;Updates.Changed-=UpdatesChanged;lifetime.Cancel();foreach(var prompt in activeDialogs.AsEnumerable().Reverse().ToArray())prompt.Dispose();PendingDisposal=DrainAsync();async Task DrainAsync(){while(operations.Count>0){try{await Task.WhenAll(operations.ToArray());}catch{}await Task.Yield();}lifetime.Dispose();}}
}
