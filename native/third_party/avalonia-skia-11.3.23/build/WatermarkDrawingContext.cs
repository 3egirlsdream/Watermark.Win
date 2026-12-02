using System;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia.Helpers;
using SkiaSharp;

namespace Avalonia.Skia;

public static class WatermarkDrawingContext
{
    public static void DrawWithDropShadow(DrawingContext context, Rect bounds, Vector offset, float deviation,
        Color color, Action<DrawingContext> draw)
    {
        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(new SKRect((float)bounds.Left, (float)bounds.Top, (float)bounds.Right, (float)bounds.Bottom));
        using (var recording = new PlatformDrawingContext(DrawingContextHelper.WrapSkiaCanvas(canvas, SkiaPlatform.DefaultDpi), true))
            draw(recording);

        var operation = new DropShadowDrawing(bounds, recorder.EndRecording(), offset, deviation, color);
        if (context is PlatformDrawingContext)
        {
            // Bitmap draws execute the operation synchronously without taking ownership.
            using (operation) context.Custom(operation);
        }
        else
        {
            try { context.Custom(operation); }
            catch { operation.Dispose(); throw; }
        }
    }

    private sealed class DropShadowDrawing(Rect bounds, SKPicture drawing, Vector offset, float deviation, Color color) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point point) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() => drawing.Dispose();

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            using var shadow = SKImageFilter.CreateDropShadow((float)offset.X, (float)offset.Y, deviation, deviation, color.ToSKColor());
            using var paint = new SKPaint { ImageFilter = shadow, Color = SKColors.White.WithAlpha((byte)Math.Round(lease.CurrentOpacity * 255)) };
            lease.SkCanvas.DrawPicture(drawing, paint);
        }
    }
}
