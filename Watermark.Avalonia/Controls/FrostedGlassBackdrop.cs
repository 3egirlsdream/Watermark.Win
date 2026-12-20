using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Styling;
using SkiaSharp;
using Color = Avalonia.Media.Color;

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
/// Rounded GPU backdrop blur visual powered by Avalonia 12's native <see cref="Visual.BackdropEffect"/>
/// with retained compositor caching (zero CPU/GPU <c>surface.Snapshot()</c> readback stalls).
/// </summary>
internal sealed class GpuBackdropBlur : Border
{
    private static readonly BackdropEffectCache? RetainedCache = BackdropEffectCache.Parse("Retained");
    private double sigma = 10;
    private double radius;
    private CornerRadius cornerRadius;
    private bool useCornerRadius;

    public double Sigma
    {
        get => sigma;
        set { if (Math.Abs(sigma - value) < 1e-3) return; sigma = value; ApplyEffect(); }
    }

    public double Radius
    {
        get => radius;
        set { if (Math.Abs(radius - value) < 1e-3 && !useCornerRadius) return; radius = value; useCornerRadius = false; ApplyClip(); }
    }

    public new CornerRadius CornerRadius
    {
        get => cornerRadius;
        set { if (cornerRadius == value && useCornerRadius) return; cornerRadius = value; useCornerRadius = true; ApplyClip(); }
    }

    public bool MirrorEdges { get; set; }

    public GpuBackdropBlur()
    {
        IsHitTestVisible = false;
        Background = null;
        Opacity = 1;
        BackdropEffectBoundsSource = BackdropEffectBoundsSource.Layout;
        BackdropEffectCache = RetainedCache;
        ApplyEffect();
    }

    protected override Size MeasureOverride(Size availableSize) => default;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        ApplyClip();
    }

    private void ApplyEffect()
    {
        BackdropEffect = sigma > 0.25
            ? new BlurEffect { Radius = Math.Clamp(sigma * 1.5, 1.0, 60.0) }
            : null;
    }

    private void ApplyClip()
    {
        var size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0)
        {
            Clip = null;
            return;
        }
        var cr = useCornerRadius ? cornerRadius : new CornerRadius(radius);
        Clip = FrostedGlassBackdrop.BuildClipGeometry(new Rect(size), cr);
    }
}

/// <summary>
/// GPU-accelerated frosted matte glass material powered by Avalonia 12's native <see cref="Visual.BackdropEffect"/>,
/// milky satin veil gradient, subtle top light sheen, and restrained convergent outer shadow.
/// </summary>
internal sealed class FrostedGlassBackdrop : Grid
{
    private static readonly BackdropEffectCache? RetainedCache = BackdropEffectCache.Parse("Retained");
    private static int activeScrollCount;

    internal static void BeginScrollActivity() => Interlocked.Increment(ref activeScrollCount);

    internal static void EndScrollActivity()
    {
        var remaining = Interlocked.Decrement(ref activeScrollCount);
        if (remaining < 0) Interlocked.Exchange(ref activeScrollCount, 0);
    }

    internal static bool IsScrolling => Volatile.Read(ref activeScrollCount) > 0;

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

    private readonly Border backdropLayer = new()
    {
        IsHitTestVisible = false,
        Background = null,
        Opacity = 1,
        BackdropEffectBoundsSource = BackdropEffectBoundsSource.Layout,
        BackdropEffectCache = RetainedCache
    };

    private readonly Border veilLayer = new()
    {
        IsHitTestVisible = false,
        BorderThickness = new(0)
    };

    private readonly Border sheenLayer = new()
    {
        IsHitTestVisible = false,
        VerticalAlignment = VerticalAlignment.Top
    };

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
        Children.Add(backdropLayer);
        Children.Add(veilLayer);
        Children.Add(sheenLayer);
        ActualThemeVariantChanged += (_, _) => ApplyMaterial();
        ApplyMaterial();
    }

    protected override Size MeasureOverride(Size availableSize) => default;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        ApplyClip();
        UpdateSheenHeight(e.NewSize.Height);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CornerRadiusProperty)
        {
            ApplyClip();
            ApplyMaterial();
        }
        else if (change.Property == ToneProperty
            || change.Property == ShadowProperty
            || change.Property == LiveBlurProperty
            || change.Property == BlurSigmaProperty
            || change.Property == ActiveProperty)
        {
            ApplyMaterial();
        }
    }

    private void ApplyMaterial()
    {
        var active = Active;
        IsVisible = active;
        if (!active)
        {
            backdropLayer.BackdropEffect = null;
            return;
        }
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var hasLiveBlur = LiveBlur && Tone != FrostedGlassTone.PrimaryCta && BlurSigma > 0.5;
        backdropLayer.BackdropEffect = hasLiveBlur
            ? new BlurEffect { Radius = Math.Clamp(BlurSigma * 1.5, 2.0, 48.0) }
            : null;
        var (cTop, cMid, cBottom, sheenTopAlpha) = ResolvePalette(Tone, dark, hasLiveBlur);
        veilLayer.CornerRadius = CornerRadius;
        veilLayer.Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.35, 1, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(ToAvalonia(cTop), 0),
                new GradientStop(ToAvalonia(cMid), 0.52),
                new GradientStop(ToAvalonia(cBottom), 1)
            ]
        };
        veilLayer.BoxShadow = ResolveBoxShadow(Shadow, dark);

        if (sheenTopAlpha > 0)
        {
            sheenLayer.IsVisible = true;
            sheenLayer.CornerRadius = new CornerRadius(CornerRadius.TopLeft, CornerRadius.TopRight, 0, 0);
            sheenLayer.Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                [
                    new GradientStop(Color.FromArgb((byte)Math.Clamp(sheenTopAlpha, 0, 255), 255, 255, 255), 0),
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 1)
                ]
            };
            UpdateSheenHeight(Bounds.Height);
        }
        else
        {
            sheenLayer.IsVisible = false;
        }
    }

    private void UpdateSheenHeight(double height)
    {
        if (height > 0 && sheenLayer.IsVisible)
            sheenLayer.Height = Math.Max(14, Math.Min(height, height * 0.42));
    }

    private void ApplyClip()
    {
        var size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0)
        {
            backdropLayer.Clip = null;
            return;
        }
        backdropLayer.Clip = BuildClipGeometry(new Rect(size), CornerRadius);
    }

    internal static Geometry? BuildClipGeometry(Rect rect, CornerRadius cr)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return null;
        var maxR = Math.Min(rect.Width, rect.Height) * 0.5;
        var tl = Math.Clamp(cr.TopLeft, 0, maxR);
        var tr = Math.Clamp(cr.TopRight, 0, maxR);
        var br = Math.Clamp(cr.BottomRight, 0, maxR);
        var bl = Math.Clamp(cr.BottomLeft, 0, maxR);
        if (tl <= 0.01 && tr <= 0.01 && br <= 0.01 && bl <= 0.01) return null;
        if (Math.Abs(tl - tr) < 0.01 && Math.Abs(tl - br) < 0.01 && Math.Abs(tl - bl) < 0.01)
            return new RectangleGeometry(rect, tl, tl);

        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(rect.Left + tl, rect.Top), isFilled: true);
            g.LineTo(new Point(rect.Right - tr, rect.Top));
            if (tr > 0) g.ArcTo(new Point(rect.Right, rect.Top + tr), new Size(tr, tr), 0, false, SweepDirection.Clockwise);
            g.LineTo(new Point(rect.Right, rect.Bottom - br));
            if (br > 0) g.ArcTo(new Point(rect.Right - br, rect.Bottom), new Size(br, br), 0, false, SweepDirection.Clockwise);
            g.LineTo(new Point(rect.Left + bl, rect.Bottom));
            if (bl > 0) g.ArcTo(new Point(rect.Left, rect.Bottom - bl), new Size(bl, bl), 0, false, SweepDirection.Clockwise);
            g.LineTo(new Point(rect.Left, rect.Top + tl));
            if (tl > 0) g.ArcTo(new Point(rect.Left + tl, rect.Top), new Size(tl, tl), 0, false, SweepDirection.Clockwise);
            g.EndFigure(true);
        }
        return geo;
    }

    private static BoxShadows ResolveBoxShadow(FrostedShadowLevel level, bool dark) => level switch
    {
        FrostedShadowLevel.Button => new(new BoxShadow { OffsetY = 0.75, Blur = dark ? 3.5 : 3.0, Color = dark ? Color.FromArgb(62, 0, 0, 0) : Color.FromArgb(20, 15, 20, 30) }),
        FrostedShadowLevel.Card => new(new BoxShadow { OffsetY = 1.0, Blur = dark ? 4.5 : 4.0, Color = dark ? Color.FromArgb(68, 0, 0, 0) : Color.FromArgb(18, 15, 20, 30) }),
        FrostedShadowLevel.Floating => new(new BoxShadow { OffsetY = 1.5, Blur = dark ? 6.5 : 5.5, Color = dark ? Color.FromArgb(84, 0, 0, 0) : Color.FromArgb(24, 15, 20, 30) }),
        FrostedShadowLevel.Selected => new(new BoxShadow { OffsetY = 0.75, Blur = 4.5, Color = dark ? Color.FromArgb(58, 59, 130, 246) : Color.FromArgb(40, 37, 99, 235) }),
        // Bottom sheets already sit above a dimmed scrim or full-width dock; skip Gaussian border shadows.
        FrostedShadowLevel.Sheet => default,
        FrostedShadowLevel.Primary => new(new BoxShadow { OffsetY = 1.0, Blur = 4.5, Color = dark ? Color.FromArgb(72, 0, 0, 0) : Color.FromArgb(32, 20, 22, 26) }),
        _ => default
    };

    private static Color ToAvalonia(SKColor c) => Color.FromArgb(c.Alpha, c.Red, c.Green, c.Blue);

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
        if (spec.Sigma > 0) DrawOuterShadow(canvas, rr, spec, opacity);

        var save = canvas.Save();
        try
        {
            canvas.ClipRoundRect(rr, antialias: true);
            var (cTop, cMid, cBottom, sheenTopAlpha) = ResolvePalette(tone, dark, hasLiveBlur: false);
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
            canvas.RestoreToCount(save);
        }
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

    private static (SKColor Top, SKColor Mid, SKColor Bottom, int SheenTopAlpha) ResolvePalette(
        FrostedGlassTone tone, bool dark, bool hasLiveBlur)
    {
        if (tone == FrostedGlassTone.PrimaryCta)
        {
            return dark
                ? (new SKColor(243, 244, 246, 245), new SKColor(235, 238, 244, 245), new SKColor(226, 230, 238, 245), 26)
                : (new SKColor(26, 29, 36, 242), new SKColor(20, 22, 26, 245), new SKColor(16, 18, 22, 248), 24);
        }
        if (tone == FrostedGlassTone.DarkGlass)
        {
            return hasLiveBlur
                ? (new SKColor(26, 30, 38, 178), new SKColor(19, 22, 28, 194), new SKColor(15, 18, 24, 206), 28)
                : (new SKColor(28, 32, 40, 222), new SKColor(21, 24, 30, 232), new SKColor(16, 19, 25, 238), 24);
        }
        if (dark)
        {
            return tone switch
            {
                FrostedGlassTone.Floating => hasLiveBlur
                    ? (new SKColor(42, 48, 60, 176), new SKColor(30, 35, 44, 166), new SKColor(24, 28, 36, 180), 26)
                    : (new SKColor(44, 50, 62, 232), new SKColor(34, 39, 49, 228), new SKColor(28, 32, 41, 236), 22),
                FrostedGlassTone.Selected =>
                    (new SKColor(42, 68, 118, 226), new SKColor(32, 54, 96, 218), new SKColor(26, 46, 84, 228), 30),
                FrostedGlassTone.Sheet => hasLiveBlur
                    ? (new SKColor(27, 31, 40, 206), new SKColor(22, 25, 33, 212), new SKColor(19, 22, 29, 220), 18)
                    : (new SKColor(26, 30, 38, 244), new SKColor(22, 25, 32, 246), new SKColor(18, 21, 28, 248), 16),
                _ => hasLiveBlur
                    ? (new SKColor(46, 52, 65, 188), new SKColor(34, 39, 49, 178), new SKColor(29, 33, 42, 192), 26)
                    : (new SKColor(42, 48, 60, 236), new SKColor(34, 39, 49, 230), new SKColor(30, 35, 44, 238), 22)
            };
        }
        return tone switch
        {
            FrostedGlassTone.Floating => hasLiveBlur
                ? (new SKColor(255, 255, 255, 176), new SKColor(245, 247, 251, 162), new SKColor(238, 242, 248, 176), 68)
                : (new SKColor(255, 255, 255, 238), new SKColor(246, 248, 252, 232), new SKColor(240, 243, 249, 238), 56),
            FrostedGlassTone.Selected =>
                (new SKColor(240, 246, 255, 242), new SKColor(224, 236, 255, 234), new SKColor(230, 240, 255, 242), 62),
            FrostedGlassTone.Sheet => hasLiveBlur
                ? (new SKColor(255, 255, 255, 208), new SKColor(247, 249, 252, 204), new SKColor(243, 245, 250, 216), 48)
                : (new SKColor(255, 255, 255, 244), new SKColor(248, 249, 252, 244), new SKColor(244, 246, 250, 248), 42),
            _ => hasLiveBlur
                ? (new SKColor(255, 255, 255, 190), new SKColor(245, 247, 252, 176), new SKColor(239, 243, 249, 188), 64)
                : (new SKColor(255, 255, 255, 242), new SKColor(246, 248, 252, 232), new SKColor(240, 244, 250, 240), 58)
        };
    }

    private static SKColor ScaleAlpha(SKColor color, float opacity) =>
        color.WithAlpha((byte)Math.Clamp((int)Math.Round(color.Alpha * opacity), 0, 255));
}
