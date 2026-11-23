using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Avalonia.Media;
using static Watermark.Avalonia.Controls.DesktopColorTypography;

namespace Watermark.Avalonia.Controls;

/// <summary>Desktop MacSlider layout with editable value and a single cancellable gesture.</summary>
internal sealed class DesktopColorSlider:Border
{
    public Slider Track{get;}
    public NumericUpDown Number{get;}
    private readonly Border output,baseline;
    private readonly NativeCssTextBlock suffix,baselineText;
    private readonly string format,unit;
    private readonly Action begin,end,cancel;
    private bool syncing,active;
    public DesktopColorSlider(string label,double min,double max,double step,string format,string unit,Action<double> changed,Action begin,Action end,Action cancel)
    {
        this.format=format;this.unit=unit;this.begin=begin;this.end=end;this.cancel=cancel;Padding=new Thickness(0,4,0,8);UseLayoutRounding=false;
        var body=new StackPanel{Spacing=3};var heading=new Grid{ColumnDefinitions=new("Auto,*,Auto,Auto"),Height=18.85};
        var title=Text(label,12,16.2,"#334155",650);title.Margin=new Thickness(0,1,0,0);title.VerticalAlignment=VerticalAlignment.Top;heading.Children.Add(title);
        baselineText=Text("",10,15,"#2878E5");baselineText.FontFeatures=new FontFeatureCollection{FontFeature.Parse("tnum")};
        baseline=new Border{Child=baselineText,Padding=new Thickness(6,1),CornerRadius=new(999),Background=Brush("#172878E5"),Margin=new Thickness(0,1.5,10,0),VerticalAlignment=VerticalAlignment.Top,IsVisible=false};Grid.SetColumn(baseline,2);heading.Children.Add(baseline);
        var regular=NativeCssFontWeight.SystemTypeface(Family,FontWeight.Normal);
        Number=new NumericUpDown{Minimum=(decimal)min,Maximum=(decimal)max,Increment=(decimal)step,Value=0,FormatString=format,ShowButtonSpinner=false,Height=14.85,MinHeight=0,MinWidth=0,FontFamily=regular.FontFamily,FontWeight=regular.Weight,FontSize=11,Foreground=Brush("#475569"),Background=Brushes.Transparent,Padding=new(0),BorderThickness=new(0),TextAlignment=TextAlignment.Left,HorizontalAlignment=HorizontalAlignment.Right,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center};
        TextElement.SetFontFeatures(Number,new FontFeatureCollection{FontFeature.Parse("tnum")});
        Number.Classes.Add("color-value");
        Number.TemplateApplied+=(_,e)=>{if(e.NameScope.Find<TextBox>("PART_TextBox") is{} t){t.Classes.Add("color-value-text");t.MinHeight=0;t.Height=14.85;t.LineHeight=14.85;t.BorderThickness=new(0);t.Margin=new(0);t.Padding=new(0);t.FocusAdorner=null;t.FontSize=11;ScrollViewer.SetVerticalScrollBarVisibility(t,global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);ScrollViewer.SetHorizontalScrollBarVisibility(t,global::Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden);}};
        suffix=Text(unit,11,14.85,"#475569");suffix.FontFeatures=new FontFeatureCollection{FontFeature.Parse("tnum")};suffix.VerticalAlignment=VerticalAlignment.Center;
        var valueBody=new Grid{ColumnDefinitions=new("*,Auto")};valueBody.Children.Add(Number);Grid.SetColumn(suffix,1);valueBody.Children.Add(suffix);
        output=new Border{Child=valueBody,MinWidth=42,Padding=new Thickness(5,1),BorderThickness=new(1),BorderBrush=Brush("#2E94A3B8"),Background=Brush("#C7F1F5F9"),CornerRadius=new(5)};output.PointerPressed+=(_,e)=>{if(CanEdit()&&e.GetCurrentPoint(output).Properties.IsLeftButtonPressed&&!Number.IsKeyboardFocusWithin){var edit=Number.GetVisualDescendants().OfType<TextBox>().SingleOrDefault();edit?.Focus();edit?.SelectAll();}};Grid.SetColumn(output,3);heading.Children.Add(output);body.Children.Add(heading);
        Track=new Slider{Minimum=min,Maximum=max,TickFrequency=step,IsSnapToTickEnabled=true,Height=20,MinHeight=0,MinWidth=0,Classes={"color-range"}};body.Children.Add(Track);Child=body;
        AutomationProperties.SetName(Number,label);AutomationProperties.SetName(Track,label);
        Number.ValueChanged+=(_,_)=>{if(!syncing&&CanEdit()&&Number.Value is{} v)Apply((double)v);};Track.ValueChanged+=(_,_)=>{if(!syncing&&CanEdit())Apply(Track.Value);};
        Track.AddHandler(PointerPressedEvent,(_,_)=>Begin(),RoutingStrategies.Tunnel);Track.AddHandler(PointerReleasedEvent,(_,_)=>End(),RoutingStrategies.Bubble,true);Track.PointerCaptureLost+=(_,_)=>End();
        AddHandler(LostFocusEvent,(_,_)=>{if(!IsKeyboardFocusWithin)End();},RoutingStrategies.Bubble,true);
        AddHandler(KeyDownEvent,(_,e)=>{if(e.Key==Key.Escape&&active){active=false;cancel();e.Handled=true;}else if(e.Key==Key.Enter){End();e.Handled=true;}},RoutingStrategies.Tunnel);Track.KeyUp+=(_,_)=>End();
        void Apply(double v){Begin();SetValue(v);changed(v);}
        Id(this,"color-slider");Id(heading,"color-slider-heading");Id(title,"color-slider-label");Id(baseline,"color-slider-baseline");Id(output,"color-slider-output");Id(Track,"color-slider-track");SetValue(0);
    }
    private bool CanEdit()=>IsEffectivelyEnabled&&IsEffectivelyVisible;
    private void Begin(){if(active||!CanEdit())return;active=true;begin();}
    private void End(){if(!active)return;active=false;end();}
    public void SetValue(double value,double? auto=null)
    {
        syncing=true;try{Track.Value=value;Number.Value=(decimal)value;}finally{syncing=false;}
        var numeric=Text(value.ToString(format),11,14.85,"#475569");numeric.FontFeatures=new FontFeatureCollection{FontFeature.Parse("tnum")};numeric.Measure(Size.Infinity);Number.Width=numeric.DesiredSize.Width;
        var measure=Text(value.ToString(format)+unit,11,14.85,"#475569");measure.FontFeatures=new FontFeatureCollection{FontFeature.Parse("tnum")};measure.Measure(Size.Infinity);output.Width=Math.Max(42,measure.DesiredSize.Width+12);
        baseline.IsVisible=auto.HasValue&&Math.Abs(auto.Value)>.004;baselineText.Text=auto.HasValue?$"自动 {auto.Value.ToString(format)}{unit}":"";
    }
}

internal static class DesktopColorTypography
{
    internal static readonly FontFamily Family=new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
    internal static NativeCssTextBlock Text(string text,double size,double line,string color,int weight=400)=>new(){Text=text,FontFamily=weight==700?NativeCssSystemFonts.Resolve(Family,FontWeight.Bold):Family,FontSize=size,LineHeight=line,FontWeight=(FontWeight)weight,Foreground=Brush(color)};
    internal static IBrush Brush(string color)=>new SolidColorBrush(Color.Parse(color));
    internal static void Id(Control control,string id)=>AutomationProperties.SetAutomationId(control,id);
}
