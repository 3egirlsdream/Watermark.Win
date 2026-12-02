using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Watermark.Avalonia.Controls;

/// <summary>Filters the pixels already drawn behind a rounded surface.</summary>
internal sealed class DesktopBackdropBlur : Control
{
    private long frames, sampledPixels, elapsedTicks;
    public long Frames => Interlocked.Read(ref frames);
    public long SampledPixels => Interlocked.Read(ref sampledPixels);
    public double ElapsedMilliseconds => Interlocked.Read(ref elapsedTicks) * 1000d / Stopwatch.Frequency;

    public double Sigma { get; set; } = 10;
    public double Radius { get; set; } = 10;
    public bool MirrorEdges { get; set; }

    public DesktopBackdropBlur() => IsHitTestVisible = false;
    protected override Size MeasureOverride(Size availableSize) => default;
    public override void Render(DrawingContext context) =>
        Draw(context, Bounds.Size, Sigma, Radius, MirrorEdges, this);

    internal static void Draw(DrawingContext context, Size size, double sigma, double radius, bool mirrorEdges,
        DesktopBackdropBlur? owner = null)
    {
        if (size.Width > 0 && size.Height > 0 && sigma > 0)
            context.Custom(new BackdropOperation(new Rect(size), sigma, radius, mirrorEdges, owner));
    }

    private sealed class BackdropOperation(Rect bounds, double sigma, double radius, bool mirrorEdges, DesktopBackdropBlur? owner) : ICustomDrawOperation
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
            if (lease.SkSurface is not { } surface || lease.CurrentOpacity <= 0) return;
            var canvas = lease.SkCanvas;
            var matrix = canvas.TotalMatrix;
            var scaleX = Math.Sqrt(matrix.ScaleX * matrix.ScaleX + matrix.SkewY * matrix.SkewY);
            var scaleY = Math.Sqrt(matrix.ScaleY * matrix.ScaleY + matrix.SkewX * matrix.SkewX);
            if (scaleX <= 0 || scaleY <= 0 || !double.IsFinite(scaleX + scaleY)) return;
            // CSS backdrop-filter reflects pixels at the clipped border box. The
            // preview loading card uses its established surrounding-pixel sample.
            var outset = mirrorEdges ? 0 : (float)(sigma * 3);
            var source = matrix.MapRect(new SKRect(-outset, -outset, (float)bounds.Width + outset, (float)bounds.Height + outset));
            var available = canvas.DeviceClipBounds;
            var area = new SKRectI(Math.Max(available.Left, (int)Math.Floor(source.Left)), Math.Max(available.Top, (int)Math.Floor(source.Top)),
                Math.Min(available.Right, (int)Math.Ceiling(source.Right)), Math.Min(available.Bottom, (int)Math.Ceiling(source.Bottom)));
            if (mirrorEdges && matrix.SkewX == 0 && matrix.SkewY == 0)
            {
                // A fractional border pixel can contain color from outside the box.
                // Reflect the pixels entirely within the visible border.
                var interior = new SKRectI(
                    Math.Max(available.Left, (int)Math.Ceiling(source.Left)), Math.Max(available.Top, (int)Math.Ceiling(source.Top)),
                    Math.Min(available.Right, (int)Math.Floor(source.Right)), Math.Min(available.Bottom, (int)Math.Floor(source.Bottom)));
                if (interior.Width > 0 && interior.Height > 0) area = interior;
            }
            if (area.Width <= 0 || area.Height <= 0) return;
            var started = owner is null ? 0 : Stopwatch.GetTimestamp();
            using var pixels = surface.Snapshot(area);
            if (pixels is null) return;
            var sigmaX = (float)(sigma * scaleX);
            var sigmaY = (float)(sigma * scaleY);
            // SkiaSharp 2.88's blur filter doesn't implement Mirror. Tile its
            // source in the shader before evaluating the Gaussian kernel.
            using var reflected = mirrorEdges ? pixels.ToShader(SKShaderTileMode.Mirror, SKShaderTileMode.Mirror,
                SKMatrix.CreateTranslation(area.Left, area.Top)) : null;
            using var filter = SKImageFilter.CreateBlur(sigmaX, sigmaY, mirrorEdges ? SKShaderTileMode.Decal : SKShaderTileMode.Clamp);
            using var paint = new SKPaint
            {
                Color = SKColors.White.WithAlpha((byte)Math.Round(lease.CurrentOpacity * 255)),
                ImageFilter = filter,
                Shader = reflected,
                BlendMode = lease.CurrentOpacity >= 1 ? SKBlendMode.Src : SKBlendMode.SrcOver
            };
            using var clip = new SKRoundRect(new SKRect(0, 0, (float)bounds.Width, (float)bounds.Height), (float)radius);
            var count = canvas.Save();
            try
            {
                canvas.ClipRoundRect(clip, antialias: true);
                canvas.ResetMatrix();
                if (reflected is null)
                    canvas.DrawImage(pixels, area.Left, area.Top, paint);
                else
                {
                    var backdrop = new SKRect(area.Left, area.Top, area.Right, area.Bottom);
                    backdrop.Inflate(sigmaX * 3, sigmaY * 3);
                    canvas.DrawRect(backdrop, paint);
                }
            }
            finally { canvas.RestoreToCount(count); }
            if (owner is not null)
            {
                Interlocked.Increment(ref owner.frames);
                Interlocked.Add(ref owner.sampledPixels, (long)area.Width * area.Height);
                Interlocked.Add(ref owner.elapsedTicks, Stopwatch.GetTimestamp() - started);
            }
        }
    }
}
