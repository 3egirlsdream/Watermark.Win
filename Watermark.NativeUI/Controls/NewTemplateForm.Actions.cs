using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
namespace Watermark.Avalonia.Controls;
public partial class NewTemplateForm
{
    private Task Start(Func<Task> operation)
    {
        if(disposed)return Task.CompletedTask;
        if(busy)return PendingAction;
        var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PendingAction=completion.Task;
        _=Run();return PendingAction;
        async Task Run(){try{await operation();completion.TrySetResult();}catch(Exception error){completion.TrySetException(error);}}
    }
    public void RequestCancel(){if(disposed)return;Dispose();Canceled?.Invoke();}
    public bool TryHandleBack()=>mode.TryHandleBack()||ratio.TryHandleBack();
    private void SetBusy(bool value){busy=value;Refresh();BusyChanged?.Invoke();}
    public Task ChooseAsync()=>Start(ChooseCoreAsync);
    private async Task ChooseCoreAsync()
    {
        if(disposed||busy)return;SetBusy(true);
        IReadOnlyList<IWMPhotoImportSource> picked=[];
        try
        {
            picked=await picker.PickMultipleAsync(lifetime.Token);lifetime.Token.ThrowIfCancellationRequested();if(disposed||picked.Count==0)return;
            var next=picked[0];var extras=picked.Skip(1).ToArray();picked=[next];await DisposeSourcesAsync(extras);lifetime.Token.ThrowIfCancellationRequested();if(disposed)return;picked=[];var previous=source;source=next;primary.IsChecked=true;if(previous is not null)await previous.DisposeAsync();
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!disposed)message.Text=ex.Message;}
        finally
        {
            try{await DisposeSourcesAsync(picked);}
            catch(Exception ex)when(!disposed){message.Text=ex.Message;}
            finally{if(!disposed)SetBusy(false);}
        }
    }
    public Task CreateAsync()=>Start(CreateCoreAsync);
    private async Task CreateCoreAsync()
    {
        if(disposed||busy||!create.IsEnabled)return;creating=true;SetBusy(true);message.Text="";
        try
        {
            var sizing=new WMCanvasSizing{Mode=((Option<WMCanvasSizingMode>)mode.SelectedItem!).Value};var aspect=WMAspectRatio.Parse(ratio.SelectedItem?.ToString()??"1:1")!;sizing.SetRatio(aspect.Width,aspect.Height);
            var result=await createTemplate(new(name.Text!,sizing,sizing.Mode==WMCanvasSizingMode.FollowPrimary||primary.IsChecked==true||source is not null,source),lifetime.Token);
            if(disposed||lifetime.IsCancellationRequested)return;
            if(!result.IsSuccess||string.IsNullOrWhiteSpace(result.TemplateId)){message.Text=result.Message??"模板创建失败。";return;}
            SetBusy(false);Created?.Invoke(result.TemplateId);
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!disposed)message.Text=ex.Message;}
        finally{creating=false;if(!disposed)SetBusy(false);}
    }
    private static async Task DisposeSourcesAsync(IEnumerable<IWMPhotoImportSource> sources)
    {
        List<Exception>? errors=null;
        foreach(var item in sources)
            try{await item.DisposeAsync();}
            catch(Exception error){(errors??=[]).Add(error);}
        if(errors is {Count:1})System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(errors[0]).Throw();
        if(errors is {Count:>1})throw new AggregateException(errors);
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;lifetime.Cancel();nameField.Dispose();mode.IsDropDownOpen=ratio.IsDropDownOpen=false;foreach(var ancestor in visibilitySources)ancestor.PropertyChanged-=VisibilityChanged;visibilitySources.Clear();StopClock();PendingDisposal=FinishAsync();
        async Task FinishAsync(){try{await PendingAction;}finally{var owned=source;source=null;try{if(owned is not null)await owned.DisposeAsync();}finally{lifetime.Dispose();}}}
    }
}
