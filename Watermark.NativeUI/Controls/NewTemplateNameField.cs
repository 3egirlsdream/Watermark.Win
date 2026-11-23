using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
namespace Watermark.Avalonia.Controls;
internal sealed class NewTemplateNameField:Grid,IDisposable
{
    private static readonly FontFamily Families=new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    public TextBox Input{get;}=new(){FontFamily=Families,FontSize=13,LineHeight=20,Height=32,MinHeight=0,MinWidth=0,Padding=new(0),Margin=new(12,4,12,0),BorderThickness=new(0),Background=Brushes.Transparent,Foreground=Brushes.Black,VerticalAlignment=VerticalAlignment.Top,VerticalContentAlignment=VerticalAlignment.Center,FocusAdorner=null};
    private readonly Border labelBox;
    private readonly NativeCssTextBlock label=new(){Text="模板名称",FontFamily=Families,FontSize=16,LineHeight=20,Foreground=Brush("#99000000"),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
    private readonly NameOutline outline=new(){Height=45,Margin=new(0,-5,0,0),VerticalAlignment=VerticalAlignment.Top};
    private readonly NativeCssTextBlock error=new(){Text="模板名称不能为空",FontFamily=Families,FontSize=12,LineHeight=12,Foreground=Brush("#FF5449"),VerticalAlignment=VerticalAlignment.Top,IsVisible=false};
    private bool validated,invalid,disposed;
    private CancellationTokenSource? shake;
    public NewTemplateNameField()
    {
        Height=66;UseLayoutRounding=false;Children.Add(outline);Children.Add(Input);
        labelBox=new Border{Child=label,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,IsHitTestVisible=false};Children.Add(labelBox);
        var details=new Border{Height=14,Margin=new(0,44,0,0),Padding=new(12,0),Child=error,VerticalAlignment=VerticalAlignment.Top};Children.Add(details);AutomationProperties.SetAutomationId(error,"new-template-name-error");
        AutomationProperties.SetAutomationId(this,"new-template-name");AutomationProperties.SetAutomationId(outline,"new-template-name-outline");AutomationProperties.SetAutomationId(Input,"new-template-name-input");AutomationProperties.SetAutomationId(labelBox,"new-template-name-label");AutomationProperties.SetAutomationId(details,"new-template-name-details");
        Input.TemplateApplied+=(_,e)=>{if(e.NameScope.Find<Border>("PART_BorderElement")is{} border){border.Background=Brushes.Transparent;border.BorderBrush=Brushes.Transparent;border.BorderThickness=new(0);}};
        Input.TextChanged+=(_,_)=>{if(Input.IsFocused||validated)Validate();Present();};Input.GotFocus+=(_,_)=>Present();Input.LostFocus+=(_,_)=>{Validate();Present();};Input.PointerEntered+=(_,_)=>Present();Input.PointerExited+=(_,_)=>Present();Present();
    }
    private void Present()
    {
        var floating=Input.IsFocused||!string.IsNullOrEmpty(Input.Text);labelBox.Width=floating?48:64;labelBox.Height=floating?15:20;labelBox.Margin=new(12,floating?-6:10,0,0);
        label.RenderTransform=floating?new ScaleTransform(.75,.75):null;label.RenderTransformOrigin=new RelativePoint(0,0,RelativeUnit.Relative);
        label.Foreground=Brush(invalid?"#FF5449":Input.IsFocused?"#4318FF":"#99000000");outline.Focused=Input.IsFocused;outline.Invalid=invalid;outline.Hover=Input.IsPointerOver;outline.Gap=floating?54:0;outline.InvalidateVisual();
    }
    private void Validate()
    {
        if(disposed)return;validated=true;var next=string.IsNullOrWhiteSpace(Input.Text);var started=next&&!invalid;invalid=next;error.IsVisible=invalid;AutomationProperties.SetHelpText(Input,invalid?error.Text:null);
        if(started)StartShake();else if(!invalid)StopShake();
    }
    private void StartShake()
    {
        StopShake();if(this.GetVisualRoot()is null)return;var cancellation=shake=new();
        var animation=new Animation{Duration=TimeSpan.FromMilliseconds(600),Easing=new SplineEasing(.25,.8,.5,1)};
        foreach(var(cue,left)in new[]{(0d,0d),(.59,0),(.6,2),(.7,-2),(.8,2),(.9,-2),(1,0)})animation.Children.Add(new KeyFrame{Cue=new Cue(cue),Setters={new Setter(MarginProperty,new Thickness(left,0,0,0))}});
        _=Run();async Task Run(){try{await animation.RunAsync(label,cancellation.Token);}catch(OperationCanceledException){}finally{if(ReferenceEquals(shake,cancellation)){shake=null;label.Margin=default;cancellation.Dispose();}}}
    }
    private void StopShake(){var old=shake;shake=null;if(old is not null){old.Cancel();old.Dispose();}label.Margin=default;}
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e){StopShake();base.OnDetachedFromVisualTree(e);}
    public void Dispose(){if(disposed)return;disposed=true;StopShake();}
    private sealed class NameOutline:Control
    {
        public bool Focused,Hover,Invalid;public double Gap;
        public override void Render(DrawingContext context)
        {
            var width=Focused||Invalid?2d:1d;var rect=new Rect(width/2,5+width/2,Math.Max(0,Bounds.Width-width),Math.Max(0,Bounds.Height-5-width));
            context.DrawRectangle(null,new Pen(Brush(Invalid?"#FF5449":Focused?"#4318FF":Hover?"#DE000000":"#61000000"),width),rect,7,7);
            if(Gap>0)context.FillRectangle(Brushes.White,new Rect(8+width,4,Gap,3));
        }
    }
    private static IBrush Brush(string value)=>new SolidColorBrush(Color.Parse(value));
}
