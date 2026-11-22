using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

/// <summary>The original new-poster form; resource staging and persistence remain in the shared local service.</summary>
public sealed class MobileNewTemplateForm : Grid, IDisposable
{
    private sealed record Option<T>(T Value,string Label) { public override string ToString()=>Label; }
    private readonly WMNativeTemplateLibraryHost library;
    private readonly IWMPhotoPicker picker;
    private readonly CancellationTokenSource lifetime=new();
    private readonly TextBox name=new(){Text=$"我的模板 {DateTime.Now:MM-dd}",Watermark="模板名称",MinHeight=40,FontSize=13,VerticalContentAlignment=VerticalAlignment.Center};
    private readonly ComboBox mode=new(){MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center};
    private readonly ComboBox ratio=new(){MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center};
    private readonly ToggleSwitch primary=new(){IsChecked=true,OnContent=null,OffContent=null};
    private readonly StackPanel fixedOptions=new(){Spacing=10};
    private readonly Button choose,create,cancel;
    private readonly TextBlock selected=MobileVisuals.Text("",13),message=MobileVisuals.Text("",11,MobileVisuals.Brush("#BA3346"));
    private IWMPhotoImportSource? source;
    private bool disposed,busy;
    public bool IsBusy=>busy;
    public Task PendingAction {get;private set;}=Task.CompletedTask;
    public Task PendingDisposal {get;private set;}=Task.CompletedTask;
    public event Action<string>? Created;
    public event Action? Canceled;
    public event Action? BusyChanged;
    public MobileNewTemplateForm(WMNativeTemplateLibraryHost library,IWMPhotoPicker picker)
    {
        this.library=library;this.picker=picker;RowDefinitions=new("Auto,*,Auto");RowSpacing=16;Margin=new(16);
        var heading=new Grid{ColumnDefinitions=new("*,30")};var title=new StackPanel{Spacing=4};title.Children.Add(MobileVisuals.Text("Template",10,MobileVisuals.Muted));title.Children.Add(MobileVisuals.Text("新建模板",16,weight:FontWeight.Bold));heading.Children.Add(title);
        cancel=MobileVisuals.Button("关闭新建模板",MobileVisuals.Icon("x",20));cancel.Width=cancel.MinHeight=cancel.Height=30;cancel.Click+=(_,_)=>{if(!busy)Canceled?.Invoke();};Grid.SetColumn(cancel,1);heading.Children.Add(cancel);Children.Add(heading);
        var fields=new StackPanel{Spacing=12};fields.Children.Add(Field("模板名称",name));fields.Children.Add(Field("画布策略",mode));
        mode.ItemsSource=new[]{new Option<WMCanvasSizingMode>(WMCanvasSizingMode.FollowPrimary,"跟随主图"),new Option<WMCanvasSizingMode>(WMCanvasSizingMode.Fixed,"固定比例")};mode.SelectedIndex=0;
        ratio.ItemsSource=new[]{"1:1","4:3","3:4","3:2","2:3","16:9","9:16"};ratio.SelectedIndex=0;fixedOptions.Children.Add(Field("画布比例",ratio));
        var toggle=new Grid{ColumnDefinitions=new("*,Auto")};toggle.Children.Add(MobileVisuals.Text("启用主图",12));Grid.SetColumn(primary,1);toggle.Children.Add(primary);fixedOptions.Children.Add(toggle);fields.Children.Add(fixedOptions);
        var pickBody=new StackPanel{Spacing=10,HorizontalAlignment=HorizontalAlignment.Center};pickBody.Children.Add(MobileVisuals.Icon("image-square",28,MobileVisuals.Primary));pickBody.Children.Add(selected);pickBody.Children.Add(MobileVisuals.Text("固定画布可以创建纯文字或图形海报",10,MobileVisuals.Muted));
        choose=MobileVisuals.Button("选择默认主图",pickBody);choose.MinHeight=156;choose.Background=MobileVisuals.Brush("#F7F8FA");choose.BorderBrush=MobileVisuals.Divider;choose.BorderThickness=new(1);choose.CornerRadius=new(9);choose.HorizontalContentAlignment=HorizontalAlignment.Center;choose.Click+=(_,_)=>PendingAction=ChooseAsync();fields.Children.Add(choose);message.TextWrapping=TextWrapping.Wrap;fields.Children.Add(message);
        var scroll=new ScrollViewer{Content=fields,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};Grid.SetRow(scroll,1);Children.Add(scroll);
        var footer=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=10};var close=MobileVisuals.Button("取消新建模板",MobileVisuals.Text("取消",12));close.Click+=(_,_)=>{if(!busy)Canceled?.Invoke();};Grid.SetColumn(close,1);footer.Children.Add(close);
        create=MobileVisuals.Button("创建并编辑",MobileVisuals.Text("创建并编辑",12,Brushes.White,FontWeight.Bold));create.Classes.Remove("tool");create.Classes.Add("color-action");create.MinHeight=34;create.CornerRadius=new(7);create.Background=MobileVisuals.Primary;create.Padding=new(12,0);create.HorizontalContentAlignment=HorizontalAlignment.Center;create.Click+=(_,_)=>PendingAction=CreateAsync();Grid.SetColumn(create,2);footer.Children.Add(create);Grid.SetRow(footer,2);Children.Add(footer);
        foreach(var input in new[]{mode,ratio})input.TemplateApplied+=(_,e)=>{if(e.NameScope.Find<Popup>("PART_Popup") is {} popup)popup.ShouldUseOverlayLayer=true;};
        mode.SelectionChanged+=(_,_)=>Refresh();name.TextChanged+=(_,_)=>Refresh();Refresh();
    }
    private static Control Field(string label,Control input){AutomationProperties.SetName(input,label);return new StackPanel{Spacing=5,Children={MobileVisuals.Text(label,11,MobileVisuals.Muted),input}};}
    private void Refresh()
    {
        if(disposed)return;var follows=mode.SelectedItem is Option<WMCanvasSizingMode>{Value:WMCanvasSizingMode.FollowPrimary};fixedOptions.IsVisible=!follows;
        selected.Text=source?.DisplayName??(follows?"选择默认主图（必选）":"选择默认主图（可选）");
        name.IsEnabled=mode.IsEnabled=ratio.IsEnabled=primary.IsEnabled=choose.IsEnabled=cancel.IsEnabled=!busy;
        create.IsEnabled=!busy&&!string.IsNullOrWhiteSpace(name.Text)&&(!follows||source is not null);
    }
    private void SetBusy(bool value){busy=value;Refresh();BusyChanged?.Invoke();}
    public Task ChooseAsync(){PendingAction=ChooseCoreAsync();return PendingAction;}
    private async Task ChooseCoreAsync()
    {
        if(disposed||busy)return;SetBusy(true);
        IReadOnlyList<IWMPhotoImportSource> picked=[];
        try
        {
            picked=await picker.PickMultipleAsync(lifetime.Token);lifetime.Token.ThrowIfCancellationRequested();if(disposed||picked.Count==0)return;
            var next=picked[0];await DisposeSourcesAsync(picked.Skip(1));picked=[];var previous=source;source=next;primary.IsChecked=true;if(previous is not null)await previous.DisposeAsync();
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!disposed)message.Text=ex.Message;}
        finally{await DisposeSourcesAsync(picked);if(!disposed)SetBusy(false);}
    }
    public Task CreateAsync(){PendingAction=CreateCoreAsync();return PendingAction;}
    private async Task CreateCoreAsync()
    {
        if(disposed||!create.IsEnabled)return;SetBusy(true);message.Text="";
        try
        {
            var sizing=new WMCanvasSizing{Mode=((Option<WMCanvasSizingMode>)mode.SelectedItem!).Value};var aspect=WMAspectRatio.Parse(ratio.SelectedItem?.ToString()??"1:1")!;sizing.SetRatio(aspect.Width,aspect.Height);
            var result=await library.Local.CreateLocalAsync(new(name.Text!,sizing,sizing.Mode==WMCanvasSizingMode.FollowPrimary||primary.IsChecked==true||source is not null,source),lifetime.Token);
            if(disposed||lifetime.IsCancellationRequested)return;
            if(!result.IsSuccess||string.IsNullOrWhiteSpace(result.TemplateId)){message.Text=result.Message??"模板创建失败。";return;}
            SetBusy(false);Created?.Invoke(result.TemplateId);
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!disposed)message.Text=ex.Message;}
        finally{if(!disposed)SetBusy(false);}
    }
    private static async Task DisposeSourcesAsync(IEnumerable<IWMPhotoImportSource> sources){foreach(var item in sources)await item.DisposeAsync();}
    public void Dispose()
    {
        if(disposed)return;disposed=true;lifetime.Cancel();PendingDisposal=FinishAsync();
        async Task FinishAsync(){try{await PendingAction;}finally{if(source is not null)await source.DisposeAsync();source=null;lifetime.Dispose();}}
    }
}
