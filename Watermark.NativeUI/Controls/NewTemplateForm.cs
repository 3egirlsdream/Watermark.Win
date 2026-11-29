using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Color= Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>The original new-poster card, shared by native desktop and mobile hosts.</summary>
public partial class NewTemplateForm:Grid,IDisposable
{
    private sealed record Option<T>(T Value,string Label){public override string ToString()=>Label;}
    private static readonly FontFamily Families=new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    private readonly Func<WMNewPosterTemplateOptions,CancellationToken,Task<WMLocalTemplateResult>> createTemplate;
    private readonly IWMPhotoPicker picker;
    private readonly CancellationTokenSource lifetime=new();
    private readonly NativeSelect mode,ratio;
    private readonly NewTemplateNameField nameField=new();
    private TextBox name=>nameField.Input;
    private readonly ToggleSwitch primary;
    private readonly StackPanel fixedOptions=new(){Spacing=12},fields=new(){Spacing=12};
    private readonly Button choose,create,cancel,close;
    private readonly NewTemplatePhotoFrame photoFrame=new(){BorderThickness=new(1)};
    private readonly NativeCssTextBlock selected=Text("",13,19.5,"#334155",720),hint=Text("",11,16.5,"#7B8492"),message=Text("",10,15,"#A23F32");
    private readonly Border messageBox;
    private readonly StackPanel processing;
    private readonly DesktopLoadingSpinner spinner=new(14,4,Brush("#64748B"));
    private readonly DispatcherTimer clock=new(){Interval=TimeSpan.FromMilliseconds(16)};
    private readonly Stopwatch elapsed=new();
    private readonly List<Visual> visibilitySources=[];
    private IWMPhotoImportSource? source;
    private bool disposed,busy,creating;
    public bool IsBusy=>!disposed&&busy;
    public Task PendingAction{get;private set;}=Task.CompletedTask;
    public Task PendingDisposal{get;private set;}=Task.CompletedTask;
    public event Action<string>? Created;
    public event Action? Canceled,BusyChanged;
    public IReadOnlyList<Control> GetKeyboardOrder() =>
        [close, name, .. mode.GetKeyboardOrder(), .. ratio.GetKeyboardOrder(), primary, choose, cancel, create];
    public NewTemplateForm(WMNativeTemplateLibraryHost library,IWMPhotoPicker picker,bool touch=false,bool scrollBody=true):this(library.Local.CreateLocalAsync,picker,touch,scrollBody) { }
    public NewTemplateForm(Func<WMNewPosterTemplateOptions,CancellationToken,Task<WMLocalTemplateResult>> createTemplate,IWMPhotoPicker picker,bool touch=false,bool scrollBody=true)
    {
        this.createTemplate=createTemplate;this.picker=picker;UseLayoutRounding=false;TextElement.SetFontFamily(this,Families);MaxWidth=400;
        var card=new Border{CornerRadius=new(12),Background=Brushes.White,ClipToBounds=true,BorderBrush=StudioTheme.Border,BorderThickness=new(1)};var layout=new Grid{RowDefinitions=new(scrollBody?"Auto,*,Auto":"Auto,Auto,Auto"),VerticalAlignment=scrollBody?VerticalAlignment.Stretch:VerticalAlignment.Top};card.Child=layout;Children.Add(card);Id(card,"new-template-card");
        var heading=new Grid{ColumnDefinitions=new("*,Auto")};var titles=new StackPanel{Spacing=3,HorizontalAlignment=HorizontalAlignment.Left};var kicker=Text("TEMPLATE",11,16.5,"#7B8492",760);var title=Text("新建模板",16,20,"#182131",760);titles.Children.Add(kicker);titles.Children.Add(title);heading.Children.Add(titles);
        close=Button("关闭新建模板",new PhosphorIcon("x"){Width=16,Height=16},50,28);close.Click+=(_,_)=>RequestCancel();Grid.SetColumn(close,1);heading.Children.Add(close);
        var header=new Border{Child=heading,Padding=new(16,14,16,12),BorderThickness=new(0,0,0,1),BorderBrush=Brush("#1A1F2937")};layout.Children.Add(header);Id(header,"new-template-header");Id(kicker,"new-template-kicker");Id(title,"new-template-title");Id(close,"new-template-close");
        name.Text=$"我的模板 {DateTime.Now:MM-dd}";AutomationProperties.SetName(name,"模板名称");fields.Children.Add(nameField);
        mode=new NativeSelect{TouchStyle=touch,VerticalContentAlignment=VerticalAlignment.Center};ratio=new NativeSelect{TouchStyle=touch,VerticalContentAlignment=VerticalAlignment.Center};
        mode.ItemsSource=new[]{new Option<WMCanvasSizingMode>(WMCanvasSizingMode.FollowPrimary,"跟随主图"),new Option<WMCanvasSizingMode>(WMCanvasSizingMode.Fixed,"固定比例")};mode.SelectedIndex=0;
        ratio.ItemsSource=new[]{"1:1","4:3","3:4","3:2","2:3","16:9","9:16"};ratio.SelectedIndex=0;
        fields.Children.Add(Field("画布策略",mode));fixedOptions.Children.Add(Field("画布比例",ratio));
        primary=PrimarySwitch();var inline=new StackPanel();var label=Text("启用主图",16,21,"#DE000000");var line=new Border{Height=24,Child=label};label.VerticalAlignment=VerticalAlignment.Center;label.HorizontalAlignment=HorizontalAlignment.Left;inline.Children.Add(line);primary.Margin=new(0,4,0,0);inline.Children.Add(primary);fixedOptions.Children.Add(inline);fields.Children.Add(fixedOptions);Id(inline,"new-template-inline");Id(label,"new-template-primary-label");Id(primary,"new-template-switch");
        var icon=new PhosphorIcon("image-square"){Width=28,Height=28};TextElement.SetForeground(icon,Brush("#334155"));var tile=new Border{Width=42,Height=42,CornerRadius=new(8),BorderThickness=new(1),BorderBrush=Brush("#2964748B"),Background=Brushes.White,BoxShadow=new BoxShadows(new BoxShadow{OffsetY=4,Blur=12,Color=Color.Parse("#140F172A")}),Child=icon,HorizontalAlignment=HorizontalAlignment.Center};
        selected.TextTrimming=TextTrimming.CharacterEllipsis;selected.TextWrapping=TextWrapping.NoWrap;selected.MaxWidth=310;selected.HorizontalAlignment=hint.HorizontalAlignment=HorizontalAlignment.Center;
        var pickBody=new StackPanel{Spacing=7,VerticalAlignment=VerticalAlignment.Center};pickBody.Children.Add(tile);pickBody.Children.Add(selected);pickBody.Children.Add(hint);
        var pickInner=new Border{Padding=new(18),Child=pickBody};photoFrame.Child=pickInner;Id(photoFrame,"new-template-photo-frame");choose=Button("选择默认主图",photoFrame,double.NaN,156);choose.HorizontalAlignment=HorizontalAlignment.Stretch;choose.CornerRadius=new(9);choose.Click+=(_,_)=>_=ChooseAsync();fields.Children.Add(choose);
        choose.VerticalContentAlignment=VerticalAlignment.Stretch;
        choose.PointerEntered+=(_,_)=>PaintPhoto();choose.PointerExited+=(_,_)=>PaintPhoto();Id(choose,"new-template-photo");Id(pickInner,"new-template-photo-content");Id(tile,"new-template-photo-icon-frame");Id(icon,"new-template-photo-icon");Id(selected,"new-template-photo-name");Id(hint,"new-template-photo-hint");
        message.TextWrapping=TextWrapping.Wrap;messageBox=new Border{Child=message,Padding=new(10,8),CornerRadius=new(6),Background=Brush("#FFF2F0"),IsVisible=false};fields.Children.Add(messageBox);Id(messageBox,"new-template-error");
        processing=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,IsVisible=false};spinner.VerticalAlignment=VerticalAlignment.Center;processing.Children.Add(spinner);var progressText=Text("正在创建模板...",12,18,"#64748B");processing.Children.Add(progressText);fields.Children.Add(processing);Id(processing,"new-template-progress");Id(spinner,"new-template-spinner");Id(progressText,"new-template-progress-text");
        var body=new Border{Child=fields,Padding=new(18,16,18,14)};var scroll=new ScrollViewer{Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=scrollBody?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled};Grid.SetRow(scroll,1);layout.Children.Add(scroll);Id(body,"new-template-body");Id(scroll,"new-template-scroll");
        var cancelText=Text("取消",13,18,"#334155",500);var createText=Text("创建并编辑",13,18,"#FFFFFF",600);
        cancel=Button("取消新建模板",cancelText,76,36);cancel.Background=StudioTheme.ChromeSurface;cancel.BorderBrush=StudioTheme.BorderStrong;cancel.BorderThickness=new(1);cancel.CornerRadius=new(8);cancel.Click+=(_,_)=>RequestCancel();
        create=Button("创建并编辑",createText,106,36);create.Background=StudioTheme.Accent;create.CornerRadius=new(8);create.Click+=(_,_)=>_=CreateAsync();
        create.TemplateApplied+=(_,_)=>PaintCreateShadow();
        cancel.Padding=create.Padding=new(12,0);cancelText.HorizontalAlignment=createText.HorizontalAlignment=HorizontalAlignment.Stretch;cancelText.TextAlignment=createText.TextAlignment=TextAlignment.Center;Id(cancelText,"new-template-cancel-text");Id(createText,"new-template-create-text");
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,HorizontalAlignment=HorizontalAlignment.Right};actions.Children.Add(cancel);actions.Children.Add(create);var footer=new Border{Padding=new(16,12),BorderBrush=StudioTheme.Border,BorderThickness=new(0,1,0,0),Background=StudioTheme.PanelSurface,Child=actions};Grid.SetRow(footer,2);layout.Children.Add(footer);Id(footer,"new-template-footer");Id(cancel,"new-template-cancel");Id(create,"new-template-create");
        if (!touch)
        {
            name.SelectionBrush = Brush("#3367D1");
            name.SelectionForegroundBrush = Brushes.White;
            foreach (var button in new[] { close, cancel, create })
                button.Classes.AddRange(["desktop-dialog-button", "desktop-dialog-tint"]);
            create.Classes.Add("desktop-dialog-primary");
            choose.Classes.AddRange(["desktop-dialog-button", "desktop-browser-outline"]);
            foreach (var input in new[] { mode, ratio })
            {
                input.ClipToBounds = false;
                input.Trigger.Classes.AddRange(["desktop-dialog-button", "desktop-select-outline"]);
                input.Trigger.ClearValue(ThemeProperty);
                input.Trigger.FocusAdorner = null;
            }
        }
        mode.SelectionChanged+=(_,_)=>{if(mode.SelectedItem is Option<WMCanvasSizingMode>{Value:WMCanvasSizingMode.FollowPrimary})primary.IsChecked=true;Refresh();};name.TextChanged+=(_,_)=>Refresh();
        clock.Tick+=(_,_)=>{if(disposed||!creating||!IsEffectivelyVisible){SyncClock();return;}spinner.Elapsed+=elapsed.Elapsed;elapsed.Restart();};Refresh();
    }
    private static Control Field(string label,NativeSelect input)
    {
        AutomationProperties.SetName(input,label);Id(input,"new-template-select");var caption=Text(label,11,15,"#475569",600);Id(caption,"new-template-select-label");var field=new StackPanel{Spacing=5,Children={caption,input}};Id(field,"new-template-select-field");return field;
    }
    private void Refresh()
    {
        if(disposed)return;var follows=mode.SelectedItem is Option<WMCanvasSizingMode>{Value:WMCanvasSizingMode.FollowPrimary};fixedOptions.IsVisible=!follows;
        selected.Text=source?.DisplayName??(follows?"选择默认主图（必选）":"选择默认主图（可选）");hint.Text=source is null?"固定画布可以创建纯文字或图形海报":"点击可重新选择图片";
        choose.IsEnabled=cancel.IsEnabled=!busy;cancel.Opacity=busy?.38:1;create.IsEnabled=!busy&&!string.IsNullOrWhiteSpace(name.Text)&&(!follows||source is not null);create.Opacity=create.IsEnabled?1:.38;
        processing.IsVisible=creating;messageBox.IsVisible=!string.IsNullOrWhiteSpace(message.Text);PaintPhoto();PaintCreateShadow();SyncClock();
    }
    private void PaintCreateShadow()
    {
        if(create.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault(p=>p.Name=="PART_ContentPresenter")is{} presenter)
            presenter.BoxShadow=create.IsEnabled?new BoxShadows(new BoxShadow{OffsetY=3,Blur=1,Spread=-2,Color=Color.Parse("#33000000")},[new BoxShadow{OffsetY=2,Blur=2,Color=Color.Parse("#24000000")},new BoxShadow{OffsetY=1,Blur=5,Color=Color.Parse("#1F000000")}]) :default;
    }
    private void PaintPhoto()
    {
        var hover=choose.IsPointerOver&&choose.IsEffectivelyEnabled;photoFrame.HasSource=source is not null;photoFrame.Hovered=hover;photoFrame.Background=Brush(source is not null?"#F2F7FD":hover?"#F0F6FF":"#F7F8FA");photoFrame.BorderBrush=Brush(source is not null?"#B9D3F5":hover?"#9E2F81FF":"#6164748B");photoFrame.InvalidateVisual();
    }
    private void SyncClock()
    {
        if(clock is null)return;
        // An ancestor notifies IsVisible before Avalonia refreshes the child's
        // effective-visibility cache. Read the current flags so showing it again
        // restarts a stopped clock in that same notification.
        var visible=IsVisible&&visibilitySources.All(ancestor=>ancestor.IsVisible);
        if(!disposed&&creating&&visible&&this.GetVisualRoot()is not null){if(!clock.IsEnabled){elapsed.Restart();clock.Start();}}
        else{clock.Stop();elapsed.Reset();if(!creating)spinner.Elapsed=TimeSpan.Zero;}
    }
    private void StopClock(){clock.Stop();elapsed.Reset();spinner.Elapsed=TimeSpan.Zero;}
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {base.OnAttachedToVisualTree(e);foreach(var ancestor in this.GetVisualAncestors()){visibilitySources.Add(ancestor);ancestor.PropertyChanged+=VisibilityChanged;}SyncClock();}
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {foreach(var ancestor in visibilitySources)ancestor.PropertyChanged-=VisibilityChanged;visibilitySources.Clear();StopClock();base.OnDetachedFromVisualTree(e);}
    private void VisibilityChanged(object? sender,AvaloniaPropertyChangedEventArgs e){if(e.Property==IsVisibleProperty)SyncClock();}
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e){base.OnPropertyChanged(e);if(e.Property==IsVisibleProperty)SyncClock();}
    private static NativeCssTextBlock Text(string value,double size,double line,string color,int weight=400)=>new(){Text=value,FontSize=size,LineHeight=line,FontFamily=weight==400?Families:NativeCssSystemFonts.Resolve(Families,(FontWeight)weight),FontWeight=(FontWeight)weight,Foreground=Brush(color)};
    private static Button Button(string name,Control content,double width,double height)
    {
        var button=new Button{Content=content,Width=width,Height=height,MinWidth=0,MinHeight=0,Padding=new(0),BorderThickness=new(0),CornerRadius=new(4),Background=Brushes.Transparent,Foreground=Brush("#DE000000"),HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center,Opacity=1,Classes={"color-action"}};
        if(content is TextBlock text){text.HorizontalAlignment=HorizontalAlignment.Center;text.VerticalAlignment=VerticalAlignment.Center;}
        if(content is PhosphorIcon icon){icon.HorizontalAlignment=HorizontalAlignment.Center;icon.VerticalAlignment=VerticalAlignment.Center;TextElement.SetForeground(icon,Brush("#DE000000"));}
        AutomationProperties.SetName(button,name);return button;
    }
    private static ToggleSwitch PrimarySwitch()
    {
        var input=new ToggleSwitch{IsChecked=true,MinWidth=0,MinHeight=0,Height=28,OnContent=null,OffContent=null,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left,VerticalContentAlignment=VerticalAlignment.Center};AutomationProperties.SetName(input,"启用主图");
        input.Template=new FuncControlTemplate<ToggleSwitch>((parent,scope)=>
        {
            var track=new Border{Width=44,Height=22,CornerRadius=new(14),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};Id(track,"new-template-switch-track");
            var thumb=new Border{Width=18,Height=18,CornerRadius=new(9)};Id(thumb,"new-template-switch-thumb");var moving=new Grid{Name="PART_MovingKnobs",Width=18,Height=18,Children={thumb}};var knob=new Canvas{Name="PART_SwitchKnob",Width=20,Height=18,Margin=new(3,0,0,0),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,Children={moving}};
            scope.Register("PART_SwitchKnob",knob);scope.Register("PART_MovingKnobs",moving);track.Child=knob;
            void Paint(){track.Background=Brush(parent.IsChecked==true?"#522563EB":"#1F000000");thumb.Background=parent.IsChecked==true?StudioTheme.Accent:Brushes.White;}
            parent.IsCheckedChanged+=(_,_)=>Paint();Paint();return track;
        });return input;
    }
    private static IBrush Brush(string color)=>new SolidColorBrush(Color.Parse(color));
    private static void Id(Control c,string id)=>AutomationProperties.SetAutomationId(c,id);
}
