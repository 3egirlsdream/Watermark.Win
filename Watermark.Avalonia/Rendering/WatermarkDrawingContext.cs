using System;
using Avalonia.Media;

namespace Avalonia.Skia;

public static class WatermarkDrawingContext
{
    public static void DrawWithDropShadow(DrawingContext context, Rect bounds, Vector offset, float deviation,
        Color color, Action<DrawingContext> draw)
    {
        using var _ = context.PushEffect(new DropShadowEffect
        {
            OffsetX = offset.X,
            OffsetY = offset.Y,
            BlurRadius = deviation * 2d,
            Color = color
        }, bounds);
        draw(context);
    }
}
