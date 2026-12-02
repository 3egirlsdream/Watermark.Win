using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Watermark.MobileUI;

/// <summary>The existing gold membership mark, drawn with native brushes and the regular Phosphor crown.</summary>
public sealed class MobileMembershipMark:Border
{
    private readonly Border inner=new(){BorderBrush=MobileVisuals.Brush("#33623708"),BorderThickness=new(1)};
    private readonly Border glint=new(){Background=MobileVisuals.Brush("#FFF4CF"),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,RenderTransform=new RotateTransform(45)};
    private readonly Watermark.Avalonia.Controls.PhosphorIcon crown=MobileVisuals.Icon("crown",32,MobileVisuals.Brush("#5D3608"));
    public MobileMembershipMark(bool compact=false)
    {
        Background=new LinearGradientBrush{StartPoint=new(0,0,RelativeUnit.Relative),EndPoint=new(1,1,RelativeUnit.Relative),GradientStops={new(Color.Parse("#FFE4A8"),0),new(Color.Parse("#E4AE50"),.55),new(Color.Parse("#BD7920"),1)}};
        BorderBrush=MobileVisuals.Brush("#E6FFE29D");BorderThickness=new(1);ClipToBounds=true;BoxShadow=new(new BoxShadow{Blur=20,OffsetY=8,Color=Color.Parse("#3808101F")});
        var body=new Grid();body.Children.Add(new Border{Background=new RadialGradientBrush{Center=new(.28,.18,RelativeUnit.Relative),GradientOrigin=new(.28,.18,RelativeUnit.Relative),RadiusX=new(.28,RelativeUnit.Relative),RadiusY=new(.28,RelativeUnit.Relative),GradientStops={new(Color.Parse("#B8FFFFFF"),0),new(Colors.Transparent,1)}}});body.Children.Add(inner);body.Children.Add(crown);body.Children.Add(glint);Child=body;SetPresentation(compact,false);
    }
    public void SetPresentation(bool compact,bool phone)
    {
        var radius=compact?12:phone?14:18;Width=Height=compact?42:phone?48:64;CornerRadius=new(radius);inner.Margin=new(compact?3:4);inner.CornerRadius=new(radius);crown.Width=crown.Height=compact?23:phone?27:32;glint.Width=glint.Height=compact?4:5;glint.Margin=compact?new(0,6,7,0):new(0,9,10,0);
    }
}
