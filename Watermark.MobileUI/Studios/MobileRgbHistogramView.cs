using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.MobileUI.Gallery;

namespace Watermark.MobileUI.Studios;

internal sealed class MobileRgbHistogramView : Control
{
    private static readonly SKColor RedColor = new(0xEF, 0x44, 0x44, 0xB8);
    private static readonly SKColor GreenColor = new(0x22, 0xC5, 0x5E, 0xB8);
    private static readonly SKColor BlueColor = new(0x3B, 0x82, 0xF6, 0xC7);
    private readonly BakeCache cache = new();
    private MobileRgbHistogram? histogram;

    public MobileRgbHistogramView()
    {
        Width = 138;
        Height = 58;
        IsHitTestVisible = false;
        ClipToBounds = false;
        AutomationProperties.SetName(this, "RGB 直方图");
    }

    public void Present(MobileRgbHistogram? value)
    {
        if (ReferenceEquals(histogram, value)) return;
        histogram = value;
        cache.Invalidate();
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        cache.Dispose();
        base.OnDetachedFromVisualTree(e);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 2 || bounds.Height <= 2) return;
        context.Custom(new DrawOp(bounds, histogram, cache));
    }

    private sealed class BakeCache : IDisposable
    {
        private SKImage? image;
        private MobileRgbHistogram? data;
        private int widthPx;
        private int heightPx;
        private IntPtr grHandle;

        public bool TryGet(MobileRgbHistogram? current, int wPx, int hPx, GRContext? gr, out SKImage? baked)
        {
            var handle = gr?.Handle ?? IntPtr.Zero;
            if (image is not null && ReferenceEquals(data, current) && widthPx == wPx && heightPx == hPx && grHandle == handle)
            {
                baked = image;
                return true;
            }
            baked = null;
            return false;
        }

        public void Store(SKImage next, MobileRgbHistogram? current, int wPx, int hPx, GRContext? gr)
        {
            image?.Dispose();
            image = next;
            data = current;
            widthPx = wPx;
            heightPx = hPx;
            grHandle = gr?.Handle ?? IntPtr.Zero;
        }

        public void Invalidate()
        {
            image?.Dispose();
            image = null;
            data = null;
            widthPx = heightPx = 0;
            grHandle = IntPtr.Zero;
        }

        public void Dispose() => Invalidate();
    }

    private sealed class DrawOp(Rect bounds, MobileRgbHistogram? histogram, BakeCache cache) : ICustomDrawOperation
    {
        private const float OutsetDp = 12f;
        public Rect Bounds => bounds.Inflate(OutsetDp);
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature is null) return;
            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;
            var matrix = canvas.TotalMatrix;
            var scaleX = Math.Max(1f, MathF.Abs(matrix.ScaleX));
            var scaleY = Math.Max(1f, MathF.Abs(matrix.ScaleY));
            var logicalW = (float)bounds.Width + OutsetDp * 2f;
            var logicalH = (float)bounds.Height + OutsetDp * 2f;
            var widthPx = Math.Clamp((int)Math.Ceiling(logicalW * scaleX), 4, 1024);
            var heightPx = Math.Clamp((int)Math.Ceiling(logicalH * scaleY), 4, 512);

            if (!cache.TryGet(histogram, widthPx, heightPx, lease.GrContext, out var baked) || baked is null)
            {
                baked = Bake(lease.GrContext, widthPx, heightPx, scaleX, scaleY, bounds, histogram);
                if (baked is not null)
                    cache.Store(baked, histogram, widthPx, heightPx, lease.GrContext);
            }

            if (baked is not null)
            {
                var dest = new SKRect(-OutsetDp, -OutsetDp, -OutsetDp + baked.Width / scaleX, -OutsetDp + baked.Height / scaleY);
                canvas.DrawImage(baked, new SKRect(0, 0, baked.Width, baked.Height), dest,
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            }
        }

        private static SKImage? Bake(GRContext? gr, int widthPx, int heightPx, float scaleX, float scaleY,
            Rect bounds, MobileRgbHistogram? rgb)
        {
            var info = new SKImageInfo(widthPx, heightPx, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var surface = (gr is not null ? SKSurface.Create(gr, budgeted: true, info) : null)
                ?? SKSurface.Create(new SKImageInfo(widthPx, heightPx, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
            if (surface is null) return null;

            var sc = surface.Canvas;
            sc.Clear(SKColors.Transparent);
            sc.Scale(scaleX, scaleY);
            sc.Translate(OutsetDp, OutsetDp);

            FrostedGlassBackdrop.RenderStaticToCanvas(sc, bounds, new CornerRadius(10),
                FrostedGlassTone.DarkGlass, FrostedShadowLevel.Floating, dark: true);

            if (rgb is not null)
            {
                var plot = bounds.Deflate(4);
                DrawChannel(sc, plot, rgb.Red, RedColor);
                DrawChannel(sc, plot, rgb.Green, GreenColor);
                DrawChannel(sc, plot, rgb.Blue, BlueColor);
            }
            return surface.Snapshot();
        }

        private static void DrawChannel(SKCanvas canvas, Rect plot, float[] values, SKColor color)
        {
            if (values.Length < 2) return;
            using var path = new SKPath();
            var left = (float)plot.X;
            var width = (float)plot.Width;
            var bottom = (float)plot.Bottom;
            var height = (float)plot.Height;
            var inv = 1f / (values.Length - 1);
            path.MoveTo(left, bottom);
            for (var i = 0; i < values.Length; i++)
                path.LineTo(left + width * i * inv, bottom - height * Math.Clamp(values[i], 0f, 1f));
            path.LineTo(left + width, bottom);
            path.Close();
            using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = color };
            canvas.DrawPath(path, paint);
        }
    }
}
