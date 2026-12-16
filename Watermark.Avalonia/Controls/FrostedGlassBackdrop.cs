using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Styling;
using Avalonia.Threading;
using SkiaSharp;

namespace Watermark.Avalonia.Controls;

/// <summary>Semantic material presets for frosted matte glass surfaces.</summary>
internal enum FrostedGlassTone
{
    /// <summary>Floating chrome over photos/albums (dock, FAB, scrolled titlebar pills).</summary>
    Floating,
    /// <summary>Interactive frosted pills, icon circles, tool cards, action cards.</summary>
    Button,
    /// <summary>Selected / focused frosted card or pill with soft accent tint.</summary>
    Selected,
    /// <summary>High-density frosted tool sheets and drawers.</summary>
    Sheet,
    /// <summary>Smoked dark frosted glass (histograms, dark photo overlays).</summary>
    DarkGlass,
    /// <summary>Solid high-contrast primary pill (dark in light mode, light in dark mode).</summary>
    PrimaryCta
}

/// <summary>Restrained convergent elevation shadow presets replacing hairline borders.</summary>
internal enum FrostedShadowLevel
{
    None,
    /// <summary>Tight uniform convergent shadow for buttons, pills, tool cards.</summary>
    Button,
    /// <summary>Soft uniform convergent shadow for cards and grouped panels.</summary>
    Card,
    /// <summary>Subtly lifted convergent shadow for floating dock, FAB, scrolled pills.</summary>
    Floating,
    /// <summary>Convergent accent halo for selected/focused cards and tabs.</summary>
    Selected,
    /// <summary>Upward convergent shadow for bottom tool sheets and drawers.</summary>
    Sheet,
    /// <summary>Dark grounded shadow for primary CTA pills.</summary>
    Primary
}

/// <summary>
/// GPU-accelerated frosted matte glass renderer with downsampled backdrop blur, saturation boost,
/// milky satin veil, fine etched micro-grain, and borderless uniform convergent outer shadow.
/// </summary>
internal sealed class FrostedGlassBackdrop : Control
{
    private static readonly Lazy<SKImage?> CachedGrainImage = new(CreateGrainTexture);
    private static readonly Lazy<SKShader?> CachedGrainShader = new(() =>
        CachedGrainImage.Value?.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat));
    private static readonly SKColorFilter Saturation122Filter = SKColorFilter.CreateColorMatrix(CreateSaturationMatrix(1.22f));
    private static readonly object ActiveInstancesLock = new();
    private static readonly List<WeakReference<FrostedGlassBackdrop>> ActiveInstances = [];
    private static int activeScrollCount;
    private static int settleRefreshGeneration;
    private readonly SurfaceRenderCache renderCache = new();

    internal static void BeginScrollActivity()
    {
        Interlocked.Increment(ref activeScrollCount);
        Interlocked.Increment(ref settleRefreshGeneration);
    }

    internal static void EndScrollActivity()
    {
        var remaining = Interlocked.Decrement(ref activeScrollCount);
        if (remaining < 0)
        {
            Interlocked.Exchange(ref activeScrollCount, 0);
            remaining = 0;
        }
        if (remaining == 0)
        {
            var gen = Interlocked.Increment(ref settleRefreshGeneration);
            // Defer live-blur GPU readback until ~65ms after scroll rests so the final deceleration
            // frame never stalls on surface.Snapshot().
            _ = Task.Delay(65).ContinueWith(_ =>
            {
                if (Volatile.Read(ref settleRefreshGeneration) != gen || IsScrolling) return;
                Dispatcher.UIThread.Post(() =>
                {
                    if (Volatile.Read(ref settleRefreshGeneration) == gen && !IsScrolling)
                        RefreshLiveBackdropsAfterScroll();
                }, DispatcherPriority.Background);
            }, TaskScheduler.Default);
        }
    }
    internal static bool IsScrolling => Volatile.Read(ref activeScrollCount) > 0;

    private static void RefreshLiveBackdropsAfterScroll()
    {
        if (IsScrolling) return;
        List<FrostedGlassBackdrop>? targets = null;
        lock (ActiveInstancesLock)
        {
            for (var i = ActiveInstances.Count - 1; i >= 0; i--)
            {
                if (!ActiveInstances[i].TryGetTarget(out var instance))
                {
                    ActiveInstances.RemoveAt(i);
                    continue;
                }
                if (instance.Active && instance.LiveBlur && instance.renderCache.BlurDirty && instance.IsVisible)
                {
                    targets ??= [];
                    targets.Add(instance);
                }
            }
        }
        if (targets is null) return;
        foreach (var instance in targets)
            instance.InvalidateVisual();
    }

    public static readonly StyledProperty<CornerRadius> CornerRadiusProperty =
        AvaloniaProperty.Register<FrostedGlassBackdrop, CornerRadius>(nameof(CornerRadius), new CornerRadius(16));

    public static readonly StyledProperty<FrostedGlassTone> ToneProperty =
        AvaloniaProperty.Register<FrostedGlassBackdrop, FrostedGlassTone>(nameof(Tone), FrostedGlassTone.Button);

    public static readonly StyledProperty<FrostedShadowLevel> ShadowProperty =
        AvaloniaProperty.Register<FrostedGlassBackdrop, FrostedShadowLevel>(nameof(Shadow), FrostedShadowLevel.Button);

    public static readonly StyledProperty<bool> LiveBlurProperty =
        AvaloniaProperty.Register<FrostedGlassBackdrop, bool>(nameof(LiveBlur), false);

    public static readonly StyledProperty<double> BlurSigmaProperty =
        AvaloniaProperty.Register<FrostedGlassBackdrop, double>(nameof(BlurSigma), 16.0);

    public static readonly StyledProperty<bool> ActiveProperty =
        AvaloniaProperty.Register<FrostedGlassBackdrop, bool>(nameof(Active), true);

    static FrostedGlassBackdrop()
    {
        AffectsRender<FrostedGlassBackdrop>(
            CornerRadiusProperty,
            ToneProperty,
            ShadowProperty,
            LiveBlurProperty,
            BlurSigmaProperty,
            ActiveProperty);
    }

    public CornerRadius CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public FrostedGlassTone Tone
    {
        get => GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    public FrostedShadowLevel Shadow
    {
        get => GetValue(ShadowProperty);
        set => SetValue(ShadowProperty, value);
    }

    public bool LiveBlur
    {
        get => GetValue(LiveBlurProperty);
        set => SetValue(LiveBlurProperty, value);
    }

    public double BlurSigma
    {
        get => GetValue(BlurSigmaProperty);
        set => SetValue(BlurSigmaProperty, value);
    }

    public bool Active
    {
        get => GetValue(ActiveProperty);
        set => SetValue(ActiveProperty, value);
    }

    public FrostedGlassBackdrop()
    {
        IsHitTestVisible = false;
        ClipToBounds = false;
        ActualThemeVariantChanged += (_, _) =>
        {
            renderCache.Invalidate();
            InvalidateVisual();
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        lock (ActiveInstancesLock)
        {
            ActiveInstances.Add(new WeakReference<FrostedGlassBackdrop>(this));
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        lock (ActiveInstancesLock)
        {
            for (var i = ActiveInstances.Count - 1; i >= 0; i--)
            {
                if (!ActiveInstances[i].TryGetTarget(out var target) || ReferenceEquals(target, this))
                    ActiveInstances.RemoveAt(i);
            }
        }
        renderCache.Dispose();
        base.OnDetachedFromVisualTree(e);
    }

    protected override Size MeasureOverride(Size availableSize) => default;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LiveBlurProperty || change.Property == ActiveProperty)
            renderCache.MarkBlurDirty();
    }

    public override void Render(DrawingContext context)
    {
        if (!Active) return;
        var size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0) return;
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        Draw(context, new Rect(size), CornerRadius, Tone, Shadow, LiveBlur, BlurSigma, dark, renderCache);
    }

    internal static void Draw(
        DrawingContext context,
        Rect rect,
        CornerRadius cornerRadius,
        FrostedGlassTone tone,
        FrostedShadowLevel shadow,
        bool liveBlur,
        double blurSigma,
        bool dark) =>
        Draw(context, rect, cornerRadius, tone, shadow, liveBlur, blurSigma, dark, cache: null);

    private static void Draw(
        DrawingContext context,
        Rect rect,
        CornerRadius cornerRadius,
        FrostedGlassTone tone,
        FrostedShadowLevel shadow,
        bool liveBlur,
        double blurSigma,
        bool dark,
        SurfaceRenderCache? cache)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return;
        context.Custom(new FrostedOperation(rect, cornerRadius, tone, shadow, liveBlur, blurSigma, dark, cache));
    }

    internal static void RenderStaticToCanvas(
        SKCanvas canvas,
        Rect rect,
        CornerRadius cornerRadius,
        FrostedGlassTone tone,
        FrostedShadowLevel shadow,
        bool dark,
        float opacity = 1f)
    {
        if (rect.Width <= 0 || rect.Height <= 0 || opacity <= 0) return;
        var spec = ResolveShadow(shadow, dark);
        using var rr = BuildRoundRect(rect, cornerRadius);
        var skRect = new SKRect((float)rect.X, (float)rect.Y, (float)rect.Right, (float)rect.Bottom);
        RenderBody(canvas, skRect, rr, tone, spec, dark, opacity, blurredBackdrop: null, sampleArea: SKRectI.Empty, backdropOffset: default);
    }

    internal static void DrawConvergentShadow(
        DrawingContext context,
        Rect rect,
        CornerRadius cornerRadius,
        FrostedShadowLevel shadow,
        bool dark)
    {
        if (rect.Width <= 0 || rect.Height <= 0 || shadow == FrostedShadowLevel.None) return;
        context.Custom(new ShadowOnlyOperation(rect, cornerRadius, shadow, dark));
    }

    private readonly record struct ShadowSpec(float OffsetY, float Sigma, SKColor Color, float Outset)
    {
        public static ShadowSpec None => new(0, 0, SKColors.Transparent, 0);
    }

    private static ShadowSpec ResolveShadow(FrostedShadowLevel level, bool dark) => level switch
    {
        FrostedShadowLevel.Button => dark
            ? new(0.75f, 1.7f, new SKColor(0, 0, 0, 66), 7f)
            : new(0.75f, 1.45f, new SKColor(15, 20, 30, 22), 6f),
        FrostedShadowLevel.Card => dark
            ? new(1.0f, 2.2f, new SKColor(0, 0, 0, 74), 9f)
            : new(1.0f, 2.0f, new SKColor(15, 20, 30, 20), 8f),
        FrostedShadowLevel.Floating => dark
            ? new(1.5f, 3.2f, new SKColor(0, 0, 0, 92), 12f)
            : new(1.5f, 2.8f, new SKColor(15, 20, 30, 26), 11f),
        FrostedShadowLevel.Selected => dark
            ? new(0.75f, 2.2f, new SKColor(59, 130, 246, 62), 9f)
            : new(0.75f, 2.0f, new SKColor(37, 99, 235, 42), 8f),
        FrostedShadowLevel.Sheet => dark
            ? new(-1.25f, 3.6f, new SKColor(0, 0, 0, 86), 13f)
            : new(-1.25f, 3.2f, new SKColor(15, 20, 30, 20), 12f),
        FrostedShadowLevel.Primary => dark
            ? new(1.0f, 2.4f, new SKColor(0, 0, 0, 76), 9f)
            : new(1.0f, 2.2f, new SKColor(20, 22, 26, 34), 8f),
        _ => ShadowSpec.None
    };

    private static SKRoundRect BuildRoundRect(Rect rect, CornerRadius cr)
    {
        var skRect = new SKRect((float)rect.X, (float)rect.Y, (float)rect.Right, (float)rect.Bottom);
        var maxR = Math.Min(skRect.Width, skRect.Height) * 0.5f;
        var tl = Math.Min((float)cr.TopLeft, maxR);
        var tr = Math.Min((float)cr.TopRight, maxR);
        var br = Math.Min((float)cr.BottomRight, maxR);
        var bl = Math.Min((float)cr.BottomLeft, maxR);
        var rr = new SKRoundRect();
        rr.SetRectRadii(skRect,
        [
            new SKPoint(tl, tl),
            new SKPoint(tr, tr),
            new SKPoint(br, br),
            new SKPoint(bl, bl)
        ]);
        return rr;
    }

    private static void DrawOuterShadow(SKCanvas canvas, SKRoundRect clip, ShadowSpec spec, float opacity)
    {
        if (spec.Sigma <= 0 || spec.Color.Alpha == 0) return;
        var alpha = (byte)Math.Clamp((int)Math.Round(spec.Color.Alpha * opacity), 0, 255);
        if (alpha == 0) return;

        var save = canvas.Save();
        try
        {
            // Cut out the interior so the outer shadow never muddies translucent frosted glass.
            canvas.ClipRoundRect(clip, SKClipOperation.Difference, antialias: true);
            using var mask = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, spec.Sigma);
            using var paint = new SKPaint
            {
                IsAntialias = true,
                Color = spec.Color.WithAlpha(alpha),
                MaskFilter = mask
            };
            canvas.Translate(0, spec.OffsetY);
            canvas.DrawRoundRect(clip, paint);
        }
        finally
        {
            canvas.RestoreToCount(save);
        }
    }

    private static SKSurface? CreateScratchSurface(GRContext? gr, int width, int height)
    {
        var rgba = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        if (gr is not null)
        {
            var gpu = SKSurface.Create(gr, budgeted: true, rgba);
            if (gpu is not null) return gpu;
        }
        return SKSurface.Create(new SKImageInfo(width, height, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
    }

    private sealed class ShadowOnlyOperation(Rect rect, CornerRadius cornerRadius, FrostedShadowLevel shadow, bool dark) : ICustomDrawOperation
    {
        private readonly ShadowSpec spec = ResolveShadow(shadow, dark);
        public Rect Bounds => rect.Inflate(spec.Outset);
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature is null) return;
            using var lease = feature.Lease();
            if (lease.CurrentOpacity <= 0) return;
            using var rr = BuildRoundRect(rect, cornerRadius);
            DrawOuterShadow(lease.SkCanvas, rr, spec, (float)lease.CurrentOpacity);
        }
    }

    private readonly record struct SurfaceCacheKey(
        int WidthPx,
        int HeightPx,
        int ScaleXMilli,
        int ScaleYMilli,
        CornerRadius CornerRadius,
        FrostedGlassTone Tone,
        FrostedShadowLevel Shadow,
        bool Dark,
        byte OpacityByte);

    private sealed class SurfaceRenderCache : IDisposable
    {
        private SKImage? image;
        private IntPtr grContextHandle;
        private SurfaceCacheKey key;
        private bool hasLiveBlur;
        private volatile bool blurDirty = true;

        public bool BlurDirty => blurDirty;

        public void MarkBlurDirty() => blurDirty = true;

        public void Invalidate()
        {
            image?.Dispose();
            image = null;
            grContextHandle = IntPtr.Zero;
            hasLiveBlur = false;
            blurDirty = true;
        }

        public bool TryGet(SurfaceCacheKey requestedKey, GRContext? currentGr, bool requireFreshLiveBlur, out SKImage? cached)
        {
            var handle = currentGr?.Handle ?? IntPtr.Zero;
            if (image is not null && key == requestedKey && grContextHandle == handle)
            {
                if (!requireFreshLiveBlur || (hasLiveBlur && !blurDirty))
                {
                    cached = image;
                    return true;
                }
            }
            cached = null;
            return false;
        }

        public void Store(SKImage next, GRContext? currentGr, SurfaceCacheKey nextKey, bool nextHasLiveBlur, bool keepDirty)
        {
            image?.Dispose();
            image = next;
            grContextHandle = currentGr?.Handle ?? IntPtr.Zero;
            key = nextKey;
            hasLiveBlur = nextHasLiveBlur;
            blurDirty = keepDirty;
        }

        public void Dispose() => Invalidate();
    }

    private sealed class FrostedOperation(
        Rect rect,
        CornerRadius cornerRadius,
        FrostedGlassTone tone,
        FrostedShadowLevel shadow,
        bool liveBlur,
        double blurSigma,
        bool dark,
        SurfaceRenderCache? cache = null) : ICustomDrawOperation
    {
        private readonly ShadowSpec spec = ResolveShadow(shadow, dark);
        public Rect Bounds => spec.Outset > 0 ? rect.Inflate(spec.Outset) : rect;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature is null) return;
            using var lease = feature.Lease();
            var opacity = (float)lease.CurrentOpacity;
            if (opacity <= 0) return;

            var canvas = lease.SkCanvas;
            var surface = lease.SkSurface;
            var skRect = new SKRect((float)rect.X, (float)rect.Y, (float)rect.Right, (float)rect.Bottom);
            var hasBlur = liveBlur && tone != FrostedGlassTone.PrimaryCta && blurSigma > 0.5 && surface is not null;
            var matrix = canvas.TotalMatrix;
            var axisAligned = Math.Abs(matrix.SkewX) < 0.001f && Math.Abs(matrix.SkewY) < 0.001f
                && Math.Abs(matrix.Persp0) < 0.0001f && Math.Abs(matrix.Persp1) < 0.0001f
                && matrix.ScaleX > 0.05f && matrix.ScaleY > 0.05f;

            // Fast cached surface path for control-backed frosted pills/docks: eliminates per-frame Gaussian
            // outer shadows, difference clips, Perlin grain overlays, and mid-scroll GPU snapshot readbacks.
            if (cache is not null && axisAligned)
            {
                var scaleX = matrix.ScaleX;
                var scaleY = matrix.ScaleY;
                var outsetDp = spec.Outset;
                var logicalW = skRect.Width + outsetDp * 2f;
                var logicalH = skRect.Height + outsetDp * 2f;
                var widthPx = Math.Max(1, (int)Math.Ceiling(logicalW * scaleX));
                var heightPx = Math.Max(1, (int)Math.Ceiling(logicalH * scaleY));
                if (widthPx <= 2048 && heightPx <= 2048)
                {
                    var key = new SurfaceCacheKey(
                        widthPx,
                        heightPx,
                        (int)Math.Round(scaleX * 1000f),
                        (int)Math.Round(scaleY * 1000f),
                        cornerRadius,
                        tone,
                        shadow,
                        dark,
                        (byte)Math.Clamp((int)Math.Round(opacity * 255f), 0, 255));

                    var scrolling = IsScrolling;
                    if (!hasBlur)
                    {
                        if (cache.TryGet(key, lease.GrContext, requireFreshLiveBlur: false, out var staticCached) && staticCached is not null)
                        {
                            BlitCachedSurface(canvas, staticCached, skRect, outsetDp, scaleX, scaleY);
                            return;
                        }
                    }
                    else if (scrolling)
                    {
                        // Never stall scroll frames with surface.Snapshot(); reuse last cached frosted image
                        // (or bake a lightweight satin fallback once) and refresh live blur when scroll settles.
                        if (cache.TryGet(key, lease.GrContext, requireFreshLiveBlur: false, out var scrollCached) && scrollCached is not null)
                        {
                            cache.MarkBlurDirty();
                            BlitCachedSurface(canvas, scrollCached, skRect, outsetDp, scaleX, scaleY);
                            return;
                        }
                    }
                    else if (cache.TryGet(key, lease.GrContext, requireFreshLiveBlur: true, out var freshCached) && freshCached is not null)
                    {
                        BlitCachedSurface(canvas, freshCached, skRect, outsetDp, scaleX, scaleY);
                        return;
                    }

                    SKImage? blurredBackdrop = null;
                    var sampleArea = SKRectI.Empty;
                    if (hasBlur && !scrolling)
                    {
                        blurredBackdrop = CaptureBlurredBackdrop(canvas, surface!, lease.GrContext, skRect, scaleX, scaleY, blurSigma, out sampleArea);
                    }

                    try
                    {
                        using var bakedSurface = CreateScratchSurface(lease.GrContext, widthPx, heightPx);
                        if (bakedSurface is not null)
                        {
                            var bc = bakedSurface.Canvas;
                            bc.Clear(SKColors.Transparent);
                            bc.Scale(scaleX, scaleY);
                            bc.Translate(-(skRect.Left - outsetDp), -(skRect.Top - outsetDp));
                            using var bakedRr = BuildRoundRect(rect, cornerRadius);
                            var offOriginDev = new SKPoint(
                                (skRect.Left - outsetDp) * scaleX + matrix.TransX,
                                (skRect.Top - outsetDp) * scaleY + matrix.TransY);
                            RenderBody(bc, skRect, bakedRr, tone, spec, dark, opacity, blurredBackdrop, sampleArea, offOriginDev);
                            var baked = bakedSurface.Snapshot();
                            if (baked is not null)
                            {
                                cache.Store(baked, lease.GrContext, key, blurredBackdrop is not null, keepDirty: hasBlur && scrolling);
                                BlitCachedSurface(canvas, baked, skRect, outsetDp, scaleX, scaleY);
                                return;
                            }
                        }
                    }
                    finally
                    {
                        blurredBackdrop?.Dispose();
                    }
                }
            }

            // Direct uncached path (static FrostedGlassBackdrop.Draw calls or transformed surfaces).
            using var rr = BuildRoundRect(rect, cornerRadius);
            SKImage? directBlur = null;
            var directSampleArea = SKRectI.Empty;
            if (hasBlur && !IsScrolling)
            {
                var scaleX = (float)Math.Sqrt(matrix.ScaleX * matrix.ScaleX + matrix.SkewY * matrix.SkewY);
                var scaleY = (float)Math.Sqrt(matrix.ScaleY * matrix.ScaleY + matrix.SkewX * matrix.SkewX);
                if (scaleX > 0 && scaleY > 0 && float.IsFinite(scaleX + scaleY))
                    directBlur = CaptureBlurredBackdrop(canvas, surface!, lease.GrContext, skRect, scaleX, scaleY, blurSigma, out directSampleArea);
            }
            try
            {
                RenderBody(canvas, skRect, rr, tone, spec, dark, opacity, directBlur, directSampleArea, backdropOffset: default);
            }
            finally
            {
                directBlur?.Dispose();
            }
        }

        private static void BlitCachedSurface(SKCanvas canvas, SKImage baked, SKRect skRect, float outsetDp, float scaleX, float scaleY)
        {
            var destLeft = skRect.Left - outsetDp;
            var destTop = skRect.Top - outsetDp;
            var dest = new SKRect(destLeft, destTop, destLeft + baked.Width / scaleX, destTop + baked.Height / scaleY);
            canvas.DrawImage(baked, new SKRect(0, 0, baked.Width, baked.Height), dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }

        private static SKImage? CaptureBlurredBackdrop(
            SKCanvas canvas,
            SKSurface surface,
            GRContext? gr,
            SKRect skRect,
            float scaleX,
            float scaleY,
            double blurSigma,
            out SKRectI sampleArea)
        {
            sampleArea = SKRectI.Empty;
            var outsetDp = (float)(blurSigma * 1.4);
            var mapped = canvas.TotalMatrix.MapRect(new SKRect(
                skRect.Left - outsetDp, skRect.Top - outsetDp,
                skRect.Right + outsetDp, skRect.Bottom + outsetDp));
            var available = canvas.DeviceClipBounds;
            sampleArea = new SKRectI(
                Math.Max(available.Left, (int)Math.Floor(mapped.Left)),
                Math.Max(available.Top, (int)Math.Floor(mapped.Top)),
                Math.Min(available.Right, (int)Math.Ceiling(mapped.Right)),
                Math.Min(available.Bottom, (int)Math.Ceiling(mapped.Bottom)));
            if (sampleArea.Width <= 2 || sampleArea.Height <= 2) return null;

            using var snap = surface.Snapshot(sampleArea);
            if (snap is null) return null;

            var dpiScale = Math.Max(scaleX, scaleY);
            var downScale = Math.Clamp(0.28f / dpiScale, 0.16f, 0.36f);
            var smallW = Math.Max(4, (int)Math.Ceiling(sampleArea.Width * downScale));
            var smallH = Math.Max(4, (int)Math.Ceiling(sampleArea.Height * downScale));
            var actualScaleX = (float)smallW / sampleArea.Width;
            var actualScaleY = (float)smallH / sampleArea.Height;
            var downSigmaX = Math.Max(1.0f, (float)blurSigma * scaleX * actualScaleX);
            var downSigmaY = Math.Max(1.0f, (float)blurSigma * scaleY * actualScaleY);

            using var scratch = CreateScratchSurface(gr, smallW, smallH);
            if (scratch is null) return null;

            var sc = scratch.Canvas;
            sc.Clear(SKColors.Transparent);
            using var blurFilter = SKImageFilter.CreateBlur(downSigmaX, downSigmaY, SKShaderTileMode.Clamp);
            using var combinedFilter = SKImageFilter.CreateColorFilter(Saturation122Filter, blurFilter);
            using var downPaint = new SKPaint { IsAntialias = true, ImageFilter = combinedFilter };
            sc.DrawImage(
                snap,
                new SKRect(0, 0, sampleArea.Width, sampleArea.Height),
                new SKRect(0, 0, smallW, smallH),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None),
                downPaint);
            return scratch.Snapshot();
        }
    }

    private static void RenderBody(
        SKCanvas canvas,
        SKRect skRect,
        SKRoundRect rr,
        FrostedGlassTone tone,
        ShadowSpec spec,
        bool dark,
        float opacity,
        SKImage? blurredBackdrop,
        SKRectI sampleArea,
        SKPoint backdropOffset)
    {
        // 2. Draw borderless uniform convergent outer shadow (clipped to exterior).
        if (spec.Sigma > 0)
            DrawOuterShadow(canvas, rr, spec, opacity);

        // 3. Draw frosted glass body clipped to the rounded silhouette.
        var bodySave = canvas.Save();
        try
        {
            canvas.ClipRoundRect(rr, antialias: true);

            // 3a. Blurred + saturated backdrop (gives authentic physical optical diffusion).
            if (blurredBackdrop is not null)
            {
                var blurSave = canvas.Save();
                canvas.ResetMatrix();
                using var upPaint = new SKPaint
                {
                    IsAntialias = true,
                    Color = SKColors.White.WithAlpha((byte)Math.Round(opacity * 255))
                };
                canvas.DrawImage(
                    blurredBackdrop,
                    new SKRect(0, 0, blurredBackdrop.Width, blurredBackdrop.Height),
                    new SKRect(
                        sampleArea.Left - backdropOffset.X,
                        sampleArea.Top - backdropOffset.Y,
                        sampleArea.Right - backdropOffset.X,
                        sampleArea.Bottom - backdropOffset.Y),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None),
                    upPaint);
                canvas.RestoreToCount(blurSave);
            }

            // 3b. Milky satin frosted veil (creates tactile frosted density instead of clear transparency).
            var (cTop, cMid, cBottom, grainAlpha, sheenTopAlpha) = ResolvePalette(tone, dark, blurredBackdrop is not null);
            using (var veilPaint = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Fill,
                Shader = SKShader.CreateLinearGradient(
                    new SKPoint(skRect.Left, skRect.Top),
                    new SKPoint(skRect.Right * 0.35f + skRect.Left * 0.65f, skRect.Bottom),
                    [ScaleAlpha(cTop, opacity), ScaleAlpha(cMid, opacity), ScaleAlpha(cBottom, opacity)],
                    [0f, 0.52f, 1f],
                    SKShaderTileMode.Clamp)
            })
            {
                canvas.DrawRect(skRect, veilPaint);
            }

            // 3c. Fine acid-etched frosted micro-grain texture ("磨砂颗粒感").
            if (grainAlpha > 0 && CachedGrainShader.Value is { } grainShader)
            {
                var ga = (byte)Math.Clamp((int)Math.Round(grainAlpha * opacity), 0, 255);
                if (ga > 0)
                {
                    using var grainPaint = new SKPaint
                    {
                        IsAntialias = true,
                        Shader = grainShader,
                        Color = SKColors.White.WithAlpha(ga),
                        BlendMode = SKBlendMode.Overlay
                    };
                    canvas.DrawRect(skRect, grainPaint);
                }
            }

            // 3d. Soft diffused upper satin bloom (gives light-catching frosted volume without a stroke line).
            if (sheenTopAlpha > 0)
            {
                var sa = (byte)Math.Clamp((int)Math.Round(sheenTopAlpha * opacity), 0, 255);
                if (sa > 0)
                {
                    var sheenBottom = skRect.Top + Math.Max(14f, skRect.Height * 0.42f);
                    using var sheenPaint = new SKPaint
                    {
                        IsAntialias = true,
                        Shader = SKShader.CreateLinearGradient(
                            new SKPoint(skRect.Left, skRect.Top),
                            new SKPoint(skRect.Left, sheenBottom),
                            [new SKColor(255, 255, 255, sa), new SKColor(255, 255, 255, 0)],
                            SKShaderTileMode.Clamp)
                    };
                    canvas.DrawRect(new SKRect(skRect.Left, skRect.Top, skRect.Right, sheenBottom), sheenPaint);
                }
            }
        }
        finally
        {
            canvas.RestoreToCount(bodySave);
        }
    }

    private static (SKColor Top, SKColor Mid, SKColor Bottom, int GrainAlpha, int SheenTopAlpha) ResolvePalette(
        FrostedGlassTone tone, bool dark, bool hasLiveBlur)
    {
        if (tone == FrostedGlassTone.PrimaryCta)
        {
            return dark
                ? (new SKColor(243, 244, 246, 245), new SKColor(235, 238, 244, 245), new SKColor(226, 230, 238, 245), 14, 26)
                : (new SKColor(26, 29, 36, 242), new SKColor(20, 22, 26, 245), new SKColor(16, 18, 22, 248), 16, 24);
        }

        if (tone == FrostedGlassTone.DarkGlass)
        {
            return hasLiveBlur
                ? (new SKColor(26, 30, 38, 178), new SKColor(19, 22, 28, 194), new SKColor(15, 18, 24, 206), 34, 28)
                : (new SKColor(28, 32, 40, 222), new SKColor(21, 24, 30, 232), new SKColor(16, 19, 25, 238), 28, 24);
        }

        if (dark)
        {
            return tone switch
            {
                FrostedGlassTone.Floating => hasLiveBlur
                    ? (new SKColor(42, 48, 60, 182), new SKColor(30, 35, 44, 172), new SKColor(24, 28, 36, 186), 36, 26)
                    : (new SKColor(44, 50, 62, 232), new SKColor(34, 39, 49, 228), new SKColor(28, 32, 41, 236), 30, 22),
                FrostedGlassTone.Selected =>
                    (new SKColor(42, 68, 118, 226), new SKColor(32, 54, 96, 218), new SKColor(26, 46, 84, 228), 28, 30),
                FrostedGlassTone.Sheet => hasLiveBlur
                    ? (new SKColor(27, 31, 40, 212), new SKColor(22, 25, 33, 218), new SKColor(19, 22, 29, 224), 26, 18)
                    : (new SKColor(26, 30, 38, 244), new SKColor(22, 25, 32, 246), new SKColor(18, 21, 28, 248), 20, 16),
                _ => hasLiveBlur
                    ? (new SKColor(46, 52, 65, 194), new SKColor(34, 39, 49, 184), new SKColor(29, 33, 42, 196), 34, 26)
                    : (new SKColor(42, 48, 60, 236), new SKColor(34, 39, 49, 230), new SKColor(30, 35, 44, 238), 28, 22)
            };
        }

        // Light mode: creamy milky satin frosted glass (NOT plain clear transparency).
        return tone switch
        {
            FrostedGlassTone.Floating => hasLiveBlur
                ? (new SKColor(255, 255, 255, 188), new SKColor(245, 247, 251, 174), new SKColor(238, 242, 248, 186), 44, 68)
                : (new SKColor(255, 255, 255, 238), new SKColor(246, 248, 252, 232), new SKColor(240, 243, 249, 238), 36, 56),
            FrostedGlassTone.Selected =>
                (new SKColor(240, 246, 255, 242), new SKColor(224, 236, 255, 234), new SKColor(230, 240, 255, 242), 32, 62),
            FrostedGlassTone.Sheet => hasLiveBlur
                ? (new SKColor(255, 255, 255, 216), new SKColor(247, 249, 252, 210), new SKColor(243, 245, 250, 222), 28, 48)
                : (new SKColor(255, 255, 255, 244), new SKColor(248, 249, 252, 244), new SKColor(244, 246, 250, 248), 22, 42),
            _ => hasLiveBlur
                ? (new SKColor(255, 255, 255, 200), new SKColor(245, 247, 252, 184), new SKColor(239, 243, 249, 196), 40, 64)
                : (new SKColor(255, 255, 255, 242), new SKColor(246, 248, 252, 232), new SKColor(240, 244, 250, 240), 34, 58)
        };
    }

    private static SKColor ScaleAlpha(SKColor color, float opacity) =>
        color.WithAlpha((byte)Math.Clamp((int)Math.Round(color.Alpha * opacity), 0, 255));

    private static float[] CreateSaturationMatrix(float s)
    {
        var inv = 1f - s;
        var r = 0.2126f * inv;
        var g = 0.7152f * inv;
        var b = 0.0722f * inv;
        return
        [
            r + s, g, b, 0, 0,
            r, g + s, b, 0, 0,
            r, g, b + s, 0, 0,
            0, 0, 0, 1, 0
        ];
    }

    private static SKImage? CreateGrainTexture()
    {
        try
        {
            var info = new SKImageInfo(160, 160, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info);
            if (surface is null) return null;
            using var shader = SKShader.CreatePerlinNoiseFractalNoise(0.92f, 0.92f, 3, 23f, new SKPointI(160, 160));
            using var paint = new SKPaint { Shader = shader };
            surface.Canvas.DrawRect(0, 0, 160, 160, paint);
            return surface.Snapshot();
        }
        catch
        {
            return null;
        }
    }
}
