using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Watermark.Razor.Components.Compatibility;

namespace Watermark.Avalonia.Controls;

public sealed class PhosphorIcon : Control
{
    private readonly Geometry geometry;
    public PhosphorIcon(string name)
    {
        geometry = Geometry.Parse(WmPhosphorIconPaths.Get(name));
        Width = Height = 18;
        IsHitTestVisible = false;
    }

    public override void Render(DrawingContext context)
    {
        using (context.PushTransform(Matrix.CreateScale(Bounds.Width / 256, Bounds.Height / 256)))
            context.DrawGeometry(Brushes.Black, null, geometry);
    }
}
