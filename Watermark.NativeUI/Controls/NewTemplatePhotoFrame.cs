using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
namespace Watermark.Avalonia.Controls;
internal sealed class NewTemplatePhotoFrame:Decorator
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty=Border.BackgroundProperty.AddOwner<NewTemplatePhotoFrame>();
    public static readonly StyledProperty<IBrush?> BorderBrushProperty=Border.BorderBrushProperty.AddOwner<NewTemplatePhotoFrame>();
    public IBrush? Background{get=>GetValue(BackgroundProperty);set=>SetValue(BackgroundProperty,value);}
    public IBrush? BorderBrush{get=>GetValue(BorderBrushProperty);set=>SetValue(BorderBrushProperty,value);}
    public Thickness BorderThickness{get;set;}=new(1);
    public double CornerRadius{get;set;}=9;
    public bool TouchStyle{get;set;}
    public bool HasSource,Hovered;
    static NewTemplatePhotoFrame()=>AffectsRender<NewTemplatePhotoFrame>(BackgroundProperty,BorderBrushProperty);
    protected override Size MeasureOverride(Size available){Child?.Measure(available.Deflate(BorderThickness));return(Child?.DesiredSize??default).Inflate(BorderThickness);}
    protected override Size ArrangeOverride(Size final){Child?.Arrange(new Rect(final).Deflate(BorderThickness));return final;}
    public override void Render(DrawingContext context)
    {
        var thickness=TouchStyle?(HasSource?1.4:1.2):1.0;
        var rect=new Rect(Bounds.Size).Deflate(thickness/2);
        var radius=CornerRadius;
        var pen=new Pen(BorderBrush,thickness){DashStyle=HasSource?null:TouchStyle?new DashStyle([4.5,4.0],0):new DashStyle([3,3],0)};
        context.DrawRectangle(Background,pen,rect,radius,radius);
        if(Hovered)context.DrawRectangle(null,new Pen(new SolidColorBrush(Color.Parse("#1F2F81FF")),1),rect.Deflate(1),Math.Max(0,radius-1),Math.Max(0,radius-1));
    }
}
