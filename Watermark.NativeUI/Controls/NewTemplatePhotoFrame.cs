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
    public bool HasSource,Hovered;
    static NewTemplatePhotoFrame()=>AffectsRender<NewTemplatePhotoFrame>(BackgroundProperty,BorderBrushProperty);
    protected override Size MeasureOverride(Size available){Child?.Measure(available.Deflate(BorderThickness));return(Child?.DesiredSize??default).Inflate(BorderThickness);}
    protected override Size ArrangeOverride(Size final){Child?.Arrange(new Rect(final).Deflate(BorderThickness));return final;}
    public override void Render(DrawingContext context)
    {
        var rect=new Rect(Bounds.Size).Deflate(.5);var pen=new Pen(BorderBrush,1){DashStyle=HasSource?null:new DashStyle([3,3],0)};
        context.DrawRectangle(Background,pen,rect,9,9);
        if(Hovered)context.DrawRectangle(null,new Pen(new SolidColorBrush(Color.Parse("#1F2F81FF")),1),rect.Deflate(1),8,8);
    }
}
