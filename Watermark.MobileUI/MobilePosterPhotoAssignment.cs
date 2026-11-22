using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>Mobile presentation of the canonical owned photo selection; ordering never decodes or imports a photo.</summary>
public sealed class MobilePosterPhotoAssignment : Grid,IDisposable
{
    private readonly WMNativePhotoSelection selection;
    private readonly int slots;
    private readonly IWMPhotoPicker picker;
    private readonly IWMHapticFeedback? haptic;
    private readonly StackPanel rows=new(){Spacing=8};
    private readonly TextBlock count=MobileVisuals.Text("",11,MobileVisuals.Muted);
    private readonly CancellationTokenSource lifetime=new();
    private readonly List<Button> commands=[];
    private IPointer? pointer;private int dragIndex;private Point start;private bool moved,busy,disposed;
    public bool IsBusy=>busy;
    public Task PendingReplacement{get;private set;}=Task.CompletedTask;
    public Task PendingDisposal{get;private set;}=Task.CompletedTask;
    public event Action<bool>? Finished;
    public event Action<string,bool>? Notice;
    public MobilePosterPhotoAssignment(WMNativePhotoSelection selection,int slots,IWMPhotoPicker picker,IWMHapticFeedback? haptic=null)
    {
        this.selection=selection;this.slots=slots;this.picker=picker;this.haptic=haptic;
        if(slots<1||selection.Sources.Count>slots)throw new ArgumentOutOfRangeException(nameof(slots));
        RowDefinitions=new("Auto,*,Auto");RowSpacing=16;Margin=new(16);
        var header=new Grid{ColumnDefinitions=new("*,32"),ColumnSpacing=16};var title=new StackPanel{Spacing=6};title.Children.Add(MobileVisuals.Text("PHOTO SLOTS",10.88,MobileVisuals.Primary,FontWeight.ExtraBold));title.Children.Add(MobileVisuals.Text("确认照片顺序",18.56,weight:FontWeight.Bold));var description=MobileVisuals.Text("照片会按从上到下的顺序填入海报槽位。",12.48,MobileVisuals.Muted);description.TextWrapping=TextWrapping.Wrap;title.Children.Add(description);header.Children.Add(title);
        var close=Icon("关闭照片确认","x",()=>Finished?.Invoke(false));close.Tag="footer";Grid.SetColumn(close,1);header.Children.Add(close);Children.Add(header);
        var scroll=new ScrollViewer{Content=rows,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};Grid.SetRow(scroll,1);Children.Add(scroll);
        var footer=new Grid{ColumnDefinitions=new("*,Auto,Auto"),ColumnSpacing=8};footer.Children.Add(count);
        var cancel=Action("取消照片顺序","取消",()=>Finished?.Invoke(false));Grid.SetColumn(cancel,1);footer.Children.Add(cancel);
        cancel.Tag="footer";var done=Action("生成海报","生成海报",()=>Finished?.Invoke(true));done.Tag="footer";done.Classes.Remove("tool");done.Classes.Add("color-action");done.Content=MobileVisuals.Text("生成海报",12,Brushes.White,FontWeight.Bold);done.Background=MobileVisuals.Primary;done.Foreground=Brushes.White;done.CornerRadius=new(10);done.Padding=new(14,0);Grid.SetColumn(done,2);footer.Children.Add(done);Grid.SetRow(footer,2);Children.Add(footer);Refresh();
    }
    private Button Action(string name,string label,Action action)
    {var button=MobileVisuals.Button(name,MobileVisuals.Text(label,11));button.MinHeight=40;button.HorizontalContentAlignment=HorizontalAlignment.Center;button.Click+=(_,_)=>{if(!busy&&!disposed&&commands.Contains(button))action();};commands.Add(button);return button;}
    private Button Icon(string name,string icon,Action action)
    {var button=Action(name,"",action);button.Content=MobileVisuals.Icon(icon,18);button.Width=32;button.MinHeight=button.Height=40;return button;}
    private void Refresh()
    {
        if(disposed)return;EndDrag();rows.Children.Clear();commands.RemoveAll(button=>button.Tag as string!="footer");foreach(var button in commands)button.IsEnabled=!busy;
        count.Text=$"已选择 {selection.Sources.Count} / {slots}";
        for(var i=0;i<slots;i++)
        {
            var index=i;var filled=i<selection.Sources.Count;
            var row=new Grid{ColumnDefinitions=new("18,30,*,Auto"),ColumnSpacing=10,MinHeight=46,Margin=new(10,8)};
            var grip=new Border{Child=MobileVisuals.Icon("dots-six",17,MobileVisuals.Muted),Background=Brushes.Transparent,IsEnabled=filled&&!busy};AutomationProperties.SetName(grip,$"拖动照片槽 {i+1}");
            AutomationProperties.SetAutomationId(grip,$"photo-grip-{i}");AutomationProperties.SetAutomationId(row,$"photo-row-{i}");grip.PointerPressed+=(_,e)=>
            {
                if(disposed||busy||!IsEffectivelyEnabled||!filled||pointer is not null||e.Pointer.Type!=PointerType.Touch&&!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)return;
                pointer=e.Pointer;dragIndex=index;start=e.GetPosition(this);moved=false;pointer.Capture(this);e.PreventGestureRecognition();e.Handled=true;
            };
            row.Children.Add(grip);var number=MobileVisuals.Text((i+1).ToString(),12,weight:FontWeight.ExtraBold);number.HorizontalAlignment=HorizontalAlignment.Center;var numberFrame=new Border{Child=number,Width=30,Height=30,CornerRadius=new(8),Background=Brushes.White,BorderBrush=MobileVisuals.Divider,BorderThickness=new(1)};Grid.SetColumn(numberFrame,1);row.Children.Add(numberFrame);
            var text=new StackPanel{Spacing=4,VerticalAlignment=VerticalAlignment.Center};text.Children.Add(MobileVisuals.Text($"照片槽 {i+1}",11,weight:FontWeight.SemiBold));var name=MobileVisuals.Text(filled?selection.Sources[i].DisplayName:"保留模板默认素材或透明留空",10,MobileVisuals.Muted);name.TextTrimming=TextTrimming.CharacterEllipsis;text.Children.Add(name);Grid.SetColumn(text,2);row.Children.Add(text);
            if(filled)
            {
                var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=0};var up=Icon($"上移照片 {i+1}","caret-up",()=>Move(index,index-1));up.IsEnabled=!busy&&i>0;actions.Children.Add(up);
                var down=Icon($"下移照片 {i+1}","caret-down",()=>Move(index,index+1));down.IsEnabled=!busy&&i<selection.Sources.Count-1;actions.Children.Add(down);
                var replace=Action($"替换照片 {i+1}","替换",()=>_=ReplaceAsync(index));replace.IsEnabled=!busy;((TextBlock)replace.Content!).Foreground=MobileVisuals.Primary;actions.Children.Add(replace);Grid.SetColumn(actions,3);row.Children.Add(actions);
            }
            rows.Children.Add(new Border{Child=row,Background=MobileVisuals.Brush(filled?"#F8FAFC":"#F4F5F7"),BorderBrush=MobileVisuals.Divider,BorderThickness=new(1),CornerRadius=new(12)});
        }
    }
    public bool Move(int from,int to)
    {if(disposed||busy||!selection.Move(from,to))return false;haptic?.Perform();Refresh();return true;}
    public Task ReplaceAsync(int index){PendingReplacement=ReplaceCoreAsync(index);return PendingReplacement;}
    private async Task ReplaceCoreAsync(int index)
    {
        if(disposed||busy||index<0||index>=selection.Sources.Count)return;busy=true;foreach(var button in commands)button.IsEnabled=false;EndDrag();
        IReadOnlyList<IWMPhotoImportSource> picked=[];
        try
        {
            picked=await picker.PickMultipleAsync(lifetime.Token);lifetime.Token.ThrowIfCancellationRequested();if(disposed||picked.Count==0)return;
            var replacement=picked[0];foreach(var extra in picked.Skip(1))await extra.DisposeAsync();picked=[];await selection.ReplaceAsync(index,replacement);haptic?.Perform();
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!disposed)Notice?.Invoke(ex.Message,true);}
        finally{foreach(var extra in picked)await extra.DisposeAsync();busy=false;if(!disposed){Refresh();}}
    }
    protected override void OnPointerMoved(PointerEventArgs e){base.OnPointerMoved(e);if(ReferenceEquals(pointer,e.Pointer)){moved|=((Vector)(e.GetPosition(this)-start)).Length>=8;e.Handled=true;}}
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {if(ReferenceEquals(pointer,e.Pointer)){var from=dragIndex;var target=moved?rows.Children.Take(selection.Sources.Count).Select((row,index)=>(row,index)).FirstOrDefault(item=>item.row.Bounds.Contains(e.GetPosition(rows))):(row:(Control?)null,index:-1);EndDrag();if(target.row is not null)Move(from,target.index);e.Handled=true;}base.OnPointerReleased(e);}
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e){if(ReferenceEquals(pointer,e.Pointer))EndDrag();base.OnPointerCaptureLost(e);}
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e){EndDrag();base.OnDetachedFromVisualTree(e);}
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change){base.OnPropertyChanged(change);if(change.Property==IsEffectivelyEnabledProperty&&!IsEffectivelyEnabled)EndDrag();}
    private void EndDrag(){var prior=pointer;pointer=null;moved=false;if(ReferenceEquals(prior?.Captured,this))prior!.Capture(null);}
    public void Dispose(){if(disposed)return;disposed=true;EndDrag();lifetime.Cancel();PendingDisposal=FinishAsync();async Task FinishAsync(){try{await PendingReplacement;}finally{lifetime.Dispose();}}}
}
