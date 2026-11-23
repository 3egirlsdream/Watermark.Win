using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Watermark.Avalonia.Controls;

/// <summary>Filters the already composited preview behind the loading card.</summary>
internal sealed class DesktopPreviewBackdrop : Control
{
    private long frames, sampledPixels, elapsedTicks;
    public long Frames => Interlocked.Read(ref frames);
    public long SampledPixels => Interlocked.Read(ref sampledPixels);
    public double ElapsedMilliseconds => Interlocked.Read(ref elapsedTicks) * 1000d / Stopwatch.Frequency;

    public DesktopPreviewBackdrop() => IsHitTestVisible = false;
    protected override Size MeasureOverride(Size availableSize) => default;
    public override void Render(DrawingContext context)
    {
        if (Bounds.Width > 0 && Bounds.Height > 0)
            context.Custom(new BackdropOperation(new Rect(Bounds.Size), this));
    }

    private sealed class BackdropOperation(Rect bounds, DesktopPreviewBackdrop owner) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() { }
        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature is null) return;
            using var lease = feature.Lease();
            if (lease.SkSurface is not { } surface) return;
            var canvas = lease.SkCanvas;
            var matrix = canvas.TotalMatrix;
            // Desktop preview coordinates have a translation and the current DPI scale.
            // Sample three Gaussian standard deviations beyond the card, before its
            // background, border, shadow and foreground have been drawn.
            var scaleX = Math.Sqrt(matrix.ScaleX * matrix.ScaleX + matrix.SkewY * matrix.SkewY);
            var scaleY = Math.Sqrt(matrix.ScaleY * matrix.ScaleY + matrix.SkewX * matrix.SkewX);
            if (scaleX <= 0 || scaleY <= 0 || !double.IsFinite(scaleX + scaleY)) return;
            var source = matrix.MapRect(new SKRect(-30, -30, (float)bounds.Width + 30, (float)bounds.Height + 30));
            var available = canvas.DeviceClipBounds;
            var area = new SKRectI(Math.Max(available.Left, (int)Math.Floor(source.Left)), Math.Max(available.Top, (int)Math.Floor(source.Top)),
                Math.Min(available.Right, (int)Math.Ceiling(source.Right)), Math.Min(available.Bottom, (int)Math.Ceiling(source.Bottom)));
            if (area.Width <= 0 || area.Height <= 0) return;
            var started = Stopwatch.GetTimestamp();
            using var pixels = surface.Snapshot(area);
            if (pixels is null) return;
            using var filter = SKImageFilter.CreateBlur((float)(10 * scaleX), (float)(10 * scaleY), SKShaderTileMode.Clamp);
            using var paint = new SKPaint { ImageFilter = filter, BlendMode = SKBlendMode.Src };
            using var clip = new SKRoundRect(new SKRect(0, 0, (float)bounds.Width, (float)bounds.Height), 10);
            var count = canvas.Save();
            try
            {
                canvas.ClipRoundRect(clip, antialias: true);
                canvas.ResetMatrix();
                canvas.DrawImage(pixels, area.Left, area.Top, paint);
            }
            finally { canvas.RestoreToCount(count); }
            Interlocked.Increment(ref owner.frames);
            Interlocked.Add(ref owner.sampledPixels, (long)area.Width * area.Height);
            Interlocked.Add(ref owner.elapsedTicks, Stopwatch.GetTimestamp() - started);
        }
    }
}
