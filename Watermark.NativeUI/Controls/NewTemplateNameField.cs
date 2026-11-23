using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
namespace Watermark.Avalonia.Controls;
internal sealed class NewTemplateNameField:Grid
{
    private static readonly FontFamily Families=new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    public TextBox Input{get;}=new(){FontFamily=Families,FontSize=13,LineHeight=20,Height=32,MinHeight=0,MinWidth=0,Padding=new(0),Margin=new(12,4,12,0),BorderThickness=new(0),Background=Brushes.Transparent,Foreground=Brushes.Black,VerticalAlignment=VerticalAlignment.Top,VerticalContentAlignment=VerticalAlignment.Center,FocusAdorner=null};
    private readonly Border labelBox;
    private readonly NativeCssTextBlock label=new(){Text="模板名称",FontFamily=Families,FontSize=16,LineHeight=20,Foreground=Brush("#99000000"),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
    private readonly NameOutline outline=new(){Height=45,Margin=new(0,-5,0,0),VerticalAlignment=VerticalAlignment.Top};
    public NewTemplateNameField()
    {
        Height=66;UseLayoutRounding=false;Children.Add(outline);Children.Add(Input);
        labelBox=new Border{Child=label,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,IsHitTestVisible=false};Children.Add(labelBox);
        var details=new Border{Height=14,Margin=new(0,44,0,0),VerticalAlignment=VerticalAlignment.Top};Children.Add(details);
        AutomationProperties.SetAutomationId(this,"new-template-name");AutomationProperties.SetAutomationId(outline,"new-template-name-outline");AutomationProperties.SetAutomationId(Input,"new-template-name-input");AutomationProperties.SetAutomationId(labelBox,"new-template-name-label");AutomationProperties.SetAutomationId(details,"new-template-name-details");
        Input.TemplateApplied+=(_,e)=>{if(e.NameScope.Find<Border>("PART_BorderElement")is{} border){border.Background=Brushes.Transparent;border.BorderBrush=Brushes.Transparent;border.BorderThickness=new(0);}};
        Input.TextChanged+=(_,_)=>Present();Input.GotFocus+=(_,_)=>Present();Input.LostFocus+=(_,_)=>Present();Input.PointerEntered+=(_,_)=>Present();Input.PointerExited+=(_,_)=>Present();Present();
    }
    private void Present()
    {
        var floating=Input.IsFocused||!string.IsNullOrEmpty(Input.Text);labelBox.Width=floating?48:64;labelBox.Height=floating?15:20;labelBox.Margin=new(12,floating?-6:10,0,0);
        label.RenderTransform=floating?new ScaleTransform(.75,.75):null;label.RenderTransformOrigin=new RelativePoint(0,0,RelativeUnit.Relative);
        label.Foreground=Brush(Input.IsFocused?"#4318FF":"#99000000");outline.Focused=Input.IsFocused;outline.Hover=Input.IsPointerOver;outline.Gap=floating?56:0;outline.InvalidateVisual();
    }
    private sealed class NameOutline:Control
    {
        public bool Focused,Hover;public double Gap;
        public override void Render(DrawingContext context)
        {
            var width=Focused?2:1;var rect=new Rect(width/2,5+width/2,Math.Max(0,Bounds.Width-width),Math.Max(0,Bounds.Height-5-width));
            context.DrawRectangle(null,new Pen(Brush(Focused?"#4318FF":Hover?"#DE000000":"#61000000"),width),rect,7,7);
            if(Gap>0)context.FillRectangle(Brushes.White,new Rect(8,4,Gap,3));
        }
    }
    private static IBrush Brush(string value)=>new SolidColorBrush(Color.Parse(value));
}
