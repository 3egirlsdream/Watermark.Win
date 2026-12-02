using Avalonia;
using Avalonia.Automation;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>Desktop crop presentation; geometry and pixels stay in the shared planner/controller.</summary>
public sealed class CropControls : UserControl
{
    private readonly Dictionary<string,Button> geometry=new();
    private readonly Dictionary<WMCropAspectPreset,Button> aspects=new();
    private readonly Dictionary<Button,(Control Icon,TextBlock Label)> tileParts=new();
    private readonly ScrollViewer? scroller;
    private readonly bool assetPresentation;
    private readonly NumericUpDown angle=new(){Minimum=-45,Maximum=45,Increment=.1m,Value=0,FormatString="0.#",ShowButtonSpinner=false,Height=28,MinHeight=0,MinWidth=0,Padding=new(0),BorderThickness=new(0),Background=Brushes.Transparent,FontSize=12,Foreground=Brush("#253247"),HorizontalContentAlignment=HorizontalAlignment.Right,VerticalContentAlignment=VerticalAlignment.Center};
    private readonly Slider straighten=new(){Minimum=-45,Maximum=45,TickFrequency=.1,IsSnapToTickEnabled=true,Height=34,Classes={"inspector-range"}};
    private readonly NativeCssTextBlock dimensions=Text("",14,21,"#263247",700),summary=Text("",10,15,"#7B8492"),angleOutput=Text("0.0°",9,13,"#1D4ED8",700);
    private readonly Border angleBadge;
    private readonly Grid angleRow=new(){Height=42,ColumnDefinitions=new("34,*"),ColumnSpacing=9,IsVisible=false};
    private WMCropSettings settings=WMCropSettings.Identity;
    private int sourceWidth=1,sourceHeight=1;
    private bool updating,hasSource;
    public event Action<WMCropSettings>? SettingsChanged;
    public event Action? ApplyRequested,CancelRequested,ViewResetRequested;

    public CropControls(bool assetPresentation = false)
    {
        this.assetPresentation = assetPresentation;
        UseLayoutRounding=false;ClipToBounds=true;FontFamily=new("MiSans, OPPO Sans, vivo Sans, PingFang SC, Helvetica Neue, Helvetica, Arial, sans-serif");
        var root=new Grid{RowDefinitions=new("*,Auto")};var body=new StackPanel{Spacing=14,Margin=new Thickness(14,14,12,32)};
        var first=new StackPanel{Spacing=10};var heading=Heading("CROP & GEOMETRY","裁切图片");
        var pill=new Border{Child=Text("当前照片",12,18,"#155FCF",760),Background=Brush("#1F2F81FF"),BorderBrush=Brush("#472F81FF"),BorderThickness=new(1),CornerRadius=new(999),Padding=new Thickness(8,4),VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(pill,1);heading.Children.Add(pill);first.Children.Add(heading);
        var information=new StackPanel{Spacing=4};var output=Text("输出范围",10,15,"#7B8492");information.Children.Add(output);information.Children.Add(dimensions);information.Children.Add(summary);
        var summaryCard=new Border{Child=information,Background=Brushes.White,BorderBrush=Brush("#2964748B"),BorderThickness=new(1),CornerRadius=new(8),Padding=new(12)};first.Children.Add(summaryCard);body.Children.Add(first);
        var second=new StackPanel{Spacing=10};second.Children.Add(Heading("GEOMETRY","几何与比例"));var tools=new StackPanel{Spacing=10};
        var geometryGrid=new Grid{ColumnDefinitions=new(assetPresentation?"*,*,*,*":"*,*,*"),RowDefinitions=new(assetPresentation?"57":"66,66"),ColumnSpacing=assetPresentation?4:7,RowSpacing=7};
        var items=new(string Key,string Label,string Icon,Action Action)[]{
            ("rotate","旋转","arrow-clockwise",()=>Change(WMCropPlanner.RotateClockwise(settings,sourceWidth,sourceHeight))),
            ("horizontal","水平翻转","flip-horizontal",()=>Change(settings with{FlipHorizontal=!settings.FlipHorizontal})),
            ("vertical","垂直翻转","flip-vertical",()=>Change(settings with{FlipVertical=!settings.FlipVertical})),
            ("straighten","拉直","angle",()=>{angleRow.IsVisible=!angleRow.IsVisible;Refresh();}),
            ("reset","重置","arrow-counter-clockwise",()=>{Change(WMCropSettings.Identity);ViewResetRequested?.Invoke();})};
        var geometryColumns = geometryGrid.ColumnDefinitions.Count;
        var geometryCount = assetPresentation ? items.Length - 1 : items.Length;
        for(var i=0;i<geometryCount;i++){var item=items[i];var tile=Tile(item.Label,new PhosphorIcon(item.Icon){Width=24,Height=24},item.Action,false);geometry[item.Key]=tile;Grid.SetColumn(tile,i%geometryColumns);Grid.SetRow(tile,i/geometryColumns);geometryGrid.Children.Add(tile);Id(tile,"crop-geometry-button");Id(tileParts[tile].Icon,"crop-geometry-icon");Id(tileParts[tile].Label,"crop-geometry-label");}
        angleOutput.FontFamily=NativeCssSystemFonts.Resolve(FontFamily,FontWeight.Bold);angleOutput.FontFeatures=new FontFeatureCollection{FontFeature.Parse("tnum")};angleOutput.HorizontalAlignment=HorizontalAlignment.Center;angleOutput.VerticalAlignment=VerticalAlignment.Center;angleOutput.IsHitTestVisible=false;
        angleBadge=new Border{Child=angleOutput,Background=StudioTheme.AccentSoft,BorderBrush=StudioTheme.AccentBorder,BorderThickness=new(1),CornerRadius=new(999),Padding=new Thickness(4,1),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,1,2,0),IsHitTestVisible=false,IsVisible=false};
        ((Grid)geometry["straighten"].Content!).Children.Add(angleBadge);tools.Children.Add(geometryGrid);
        var straightenLabel=Text("拉直",11,16.5,"#9FA8B5");straightenLabel.VerticalAlignment=VerticalAlignment.Center;angleRow.Children.Add(straightenLabel);
        var unit=Text("°",11,16.5,"#516074");unit.VerticalAlignment=VerticalAlignment.Center;
        var numberBody=new Grid{ColumnDefinitions=new("*,Auto"),ColumnSpacing=2};numberBody.Children.Add(angle);Grid.SetColumn(unit,1);numberBody.Children.Add(unit);
        var number=new Border{Child=numberBody,Width=76,Height=30,Padding=new Thickness(8,0),Background=Brushes.White,BorderBrush=Brush("#CFD6DF"),BorderThickness=new(1),CornerRadius=new(5),VerticalAlignment=VerticalAlignment.Center};
        number.Classes.Add("crop-number-field");number.ClearValue(Border.BorderBrushProperty);
        number.Styles.Add(new Style(s=>s.OfType<Border>().Class("crop-number-field")){Setters={new Setter(Border.BorderBrushProperty,Brush("#CFD6DF"))}});
        number.Styles.Add(new Style(s=>s.OfType<Border>().Class("crop-number-field").Class(":focus-within")){Setters={new Setter(Border.BorderBrushProperty,Brush("#2878E5")),new Setter(Border.BoxShadowProperty,new BoxShadows(new BoxShadow{Spread=2,Color=Color.Parse("#1F2878E5")}))}});
        var sliderBody=new Grid{ColumnDefinitions=new("*,76"),ColumnSpacing=10};sliderBody.Children.Add(straighten);Grid.SetColumn(number,1);sliderBody.Children.Add(number);
        var sliderGroup=new Border{Child=sliderBody,Padding=new Thickness(0,4)};Grid.SetColumn(sliderGroup,1);angleRow.Children.Add(sliderGroup);tools.Children.Add(angleRow);
        angle.Classes.Add("crop-angle-input");angle.TextAlignment=TextAlignment.Right;TextElement.SetFontFeatures(angle,new FontFeatureCollection{FontFeature.Parse("tnum")});
        angle.TemplateApplied+=(_,e)=>{if(e.NameScope.Find<TextBox>("PART_TextBox") is{} field){field.Classes.Add("crop-angle-text");field.Margin=new(0);field.MinHeight=0;field.FocusAdorner=null;}};
        AutomationProperties.SetName(angle,"拉直角度");AutomationProperties.SetName(straighten,"拉直角度滑条");angle.ValueChanged+=(_,_)=>{if(!updating)Straighten((double)(angle.Value??0));};straighten.ValueChanged+=(_,_)=>{if(!updating)Straighten(straighten.Value);};
        var ratios=new Grid{ColumnDefinitions=new(assetPresentation?"*,*,*,*,*,*":"*,*,*"),RowDefinitions=new(assetPresentation?"58":"58,58"),ColumnSpacing=assetPresentation?3:7,RowSpacing=7};
        var presets=new(WMCropAspectPreset Value,string Label,double Width,double Height)[]{(WMCropAspectPreset.Free,"自由",25,20),(WMCropAspectPreset.Original,"原始",26,19),(WMCropAspectPreset.Square,"1:1",25,20),(WMCropAspectPreset.FourThree,"4:3",27,20),(WMCropAspectPreset.ThreeTwo,"3:2",27,19),(WMCropAspectPreset.SixteenNine,"16:9",27,16)};
        var aspectColumns = ratios.ColumnDefinitions.Count;
        for(var i=0;i<presets.Length;i++){var item=presets[i];var symbol=new Rectangle{Width=item.Width,Height=item.Height,StrokeThickness=2,RadiusX=3,RadiusY=3};if(item.Value==WMCropAspectPreset.Free)symbol.StrokeDashArray=new AvaloniaList<double>{3,3};var tile=Tile(item.Label,symbol,()=>Change(WMCropPlanner.SelectAspect(settings,item.Value,sourceWidth,sourceHeight)),true);aspects[item.Value]=tile;Grid.SetColumn(tile,i%aspectColumns);Grid.SetRow(tile,i/aspectColumns);ratios.Children.Add(tile);Id(tile,"crop-aspect-button");Id(symbol,"crop-aspect-symbol");Id(tileParts[tile].Label,"crop-aspect-label");}
        tools.Children.Add(ratios);
        Id(geometryGrid,"crop-geometry");Id(ratios,"crop-aspects");Id(straighten,"crop-slider-range");Id(angle,"crop-number-input");
        if (assetPresentation)
        {
            tools.Spacing = 7;
            Content = tools;
            Refresh();
            return;
        }
        second.Children.Add(tools);body.Children.Add(second);
        var scroll=scroller=new ScrollViewer{Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Top,AllowAutoHide=false};scroll.Styles.Add(new Style(s=>s.OfType<ScrollBar>()){Setters={new Setter(WidthProperty,10d),new Setter(MinWidthProperty,0d),new Setter(MaxWidthProperty,10d)}});root.Children.Add(scroll);
        var actions=new Grid{ColumnDefinitions=new("*,*"),ColumnSpacing=8,Height=38};var cancel=ActionButton("取消",()=>CancelRequested?.Invoke(),false);var apply=ActionButton("应用裁切",()=>ApplyRequested?.Invoke(),true);
        actions.Children.Add(cancel);Grid.SetColumn(apply,1);actions.Children.Add(apply);
        var footer=new Border{Child=actions,Padding=new Thickness(12),Background=Brush("#FAFFFFFF"),BorderBrush=StudioTheme.Border,BorderThickness=new Thickness(0,1,0,0),BoxShadow=BoxShadows.Parse("0 -8 24 0 #0F233142")};Grid.SetRow(footer,1);root.Children.Add(footer);
        Content=new Border{Child=root,Background=Brush("#F7F8FA"),BorderBrush=Brush("#1A1F2937"),BorderThickness=new Thickness(1,0,0,0)};
        Id(this,"crop-inspector");Id(root,"crop-inspector-layout");Id(scroll,"crop-inspector-scroll");Id(first,"crop-inspector-block");Id(second,"crop-inspector-block");Id(pill,"crop-count-pill");Id(summaryCard,"crop-summary");Id(output,"crop-summary-label");Id(dimensions,"crop-summary-dimensions");Id(summary,"crop-summary-angles");Id(tools,"crop-tools");Id(geometryGrid,"crop-geometry");Id(angleOutput,"crop-angle-output");Id(angleRow,"crop-straighten");Id(straightenLabel,"crop-straighten-label");Id(sliderGroup,"crop-slider-group");Id(straighten,"crop-slider-range");Id(number,"crop-number-field");Id(angle,"crop-number-input");Id(unit,"crop-number-unit");Id(ratios,"crop-aspects");Id(footer,"crop-footer");Id(actions,"crop-actions");Id(apply,"crop-apply");Id(cancel,"crop-cancel");Refresh();
    }
    public void Present(WMCropSettings value,int width,int height){hasSource=width>0&&height>0;sourceWidth=Math.Max(1,width);sourceHeight=Math.Max(1,height);settings=WMCropPlanner.Normalize(value,sourceWidth,sourceHeight);Refresh();}
    public void ResetPresentation(){angleRow.IsVisible=false;if(scroller is not null)scroller.Offset=default;Refresh();}
    private void Refresh()
    {
        updating=true;try{angle.Value=(decimal)settings.StraightenDegrees;straighten.Value=settings.StraightenDegrees;}finally{updating=false;}
        foreach(var(key,button)in geometry)StyleTile(button,key switch{"horizontal"=>settings.FlipHorizontal,"vertical"=>settings.FlipVertical,"straighten"=>angleRow.IsVisible||Math.Abs(settings.StraightenDegrees)>.001,_=>false},false);
        foreach(var(preset,button)in aspects)StyleTile(button,settings.AspectPreset==preset,true);
        var plan=WMCropPlanner.CreatePlan(settings,sourceWidth,sourceHeight);dimensions.Text=hasSource?$"{plan.OutputWidth} × {plan.OutputHeight} px":"—";summary.Text=$"角度 {settings.StraightenDegrees:0.0}° · 旋转 {(settings.QuarterTurns%4+4)%4*90}°";angleOutput.Text=$"{settings.StraightenDegrees:0.0}°";angleBadge.IsVisible=Math.Abs(settings.StraightenDegrees)>=.05;
    }
    private Button Tile(string label,Control icon,Action command,bool aspect)
    {
        var copy=Text(label,10,15,"#59677A");copy.HorizontalAlignment=HorizontalAlignment.Center;icon.HorizontalAlignment=HorizontalAlignment.Center;var stack=new StackPanel{Spacing=aspect?7:6,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=aspect?VerticalAlignment.Bottom:VerticalAlignment.Center};stack.Children.Add(icon);stack.Children.Add(copy);var content=new Grid{Height=aspect?50:assetPresentation?44:54};content.Children.Add(stack);
        var button=new Button{Content=content,Height=aspect?58:assetPresentation?57:66,MinHeight=0,Padding=aspect?new Thickness(1,4):new Thickness(3,6),HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center,BorderThickness=new(0),CornerRadius=new(8),Classes={"crop-tile"}};AutomationProperties.SetName(button,label);button.Click+=(_,_)=>{if(button.IsEffectivelyVisible&&button.IsEffectivelyEnabled)command();};tileParts[button]=(icon,copy);return button;
    }
    private void StyleTile(Button button,bool active,bool aspect)
    {
        var foreground = assetPresentation
            ? Brush(active ? "#715900" : aspect ? "#747a84" : "#666c76")
            : active ? aspect ? Brushes.White : Brush("#8A6800") : Brush("#59677A");
        button.Background = assetPresentation
            ? active ? Brush("#fff8d9") : Brushes.Transparent
            : active ? Brush(aspect ? "#2F81FF" : "#FFF6CF") : Brush("#F3F5F8");
        button.Foreground=foreground;var parts=tileParts[button];parts.Label.Foreground=foreground;parts.Label.FontWeight=aspect&&active?FontWeight.Bold:FontWeight.Normal;parts.Icon.SetValue(TextElement.ForegroundProperty,foreground);if(parts.Icon is Rectangle symbol)symbol.Stroke=foreground;
    }
    private Button ActionButton(string label,Action action,bool primary)
    {
        var copy=Text(label,13,18,primary?"#FFFFFF":"#334155",primary?600:500);copy.TextAlignment=TextAlignment.Center;
        var button=new DesktopRippleButton{Content=copy,Height=38,MinHeight=0,MinWidth=0,Padding=new Thickness(14,0),Background=primary?StudioTheme.Accent:StudioTheme.ChromeSurface,BorderBrush=primary?null:StudioTheme.BorderStrong,BorderThickness=primary?default:new Thickness(1),CornerRadius=new(8),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,Classes={"crop-action"}};
        AutomationProperties.SetName(button,label);button.Click+=(_,_)=>{if(button.IsEffectivelyVisible&&button.IsEffectivelyEnabled)action();};return button;
    }
    private static Grid Heading(string kicker,string title){var copy=new StackPanel{Spacing=3,HorizontalAlignment=HorizontalAlignment.Left};var caption=Text(kicker,11,16.5,"#7B8492",760);var name=Text(title,15,18.75,"#182131",760);copy.Children.Add(caption);copy.Children.Add(name);var row=new Grid{ColumnDefinitions=new("*,Auto")};row.Children.Add(copy);Id(row,"crop-block-heading");Id(caption,"crop-block-kicker");Id(name,"crop-block-title");return row;}
    private void Straighten(double value)=>Change(settings with{StraightenDegrees=Math.Abs(value)<.15?0:Math.Round(value,1)});
    private void Change(WMCropSettings next){settings=WMCropPlanner.Normalize(next,sourceWidth,sourceHeight);Refresh();SettingsChanged?.Invoke(settings);}
    private static NativeCssTextBlock Text(string value,double size,double line,string color,int weight=400)=>new(){Text=value,FontSize=size,LineHeight=line,Foreground=Brush(color),FontWeight=(FontWeight)weight};
    private static IBrush Brush(string value)=>new SolidColorBrush(Color.Parse(value));
    private static void Id(Control control,string id)=>AutomationProperties.SetAutomationId(control,id);
}
