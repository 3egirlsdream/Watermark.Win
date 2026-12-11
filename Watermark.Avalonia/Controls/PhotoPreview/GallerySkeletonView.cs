using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

public enum GallerySkeletonMode
{
    GalleryView,
    StagePhoto
}

/// <summary>
/// Lightweight, VSync-driven shimmer skeleton matching Gallery View and PhotoPreviewStage geometry.
/// Automatically stops animating when hidden or detached, and respects reduced-motion preferences.
/// </summary>
public sealed class GallerySkeletonView : Control
{
    private const double ShimmerPeriodMs = 1500;

    private static readonly IBrush LightBaseBrush = new SolidColorBrush(Color.FromArgb(255, 232, 235, 241));
    private static readonly IBrush LightSubtleBrush = new SolidColorBrush(Color.FromArgb(255, 239, 241, 246));
    private static readonly IBrush LightStageBg = new SolidColorBrush(Color.FromArgb(255, 245, 246, 248));
    private static readonly IBrush LightStageBorder = new SolidColorBrush(Color.FromArgb(22, 15, 23, 42));
    private static readonly IBrush LightPillBg = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255));
    private static readonly Color LightShimmerPeak = Color.FromArgb(145, 255, 255, 255);
    private static readonly Color LightShimmerEdge = Color.FromArgb(0, 255, 255, 255);

    private static readonly IBrush DarkBaseBrush = new SolidColorBrush(Color.FromArgb(255, 42, 46, 56));
    private static readonly IBrush DarkSubtleBrush = new SolidColorBrush(Color.FromArgb(255, 34, 38, 46));
    private static readonly IBrush DarkStageBg = new SolidColorBrush(Color.FromArgb(255, 20, 22, 26));
    private static readonly IBrush DarkStageBorder = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255));
    private static readonly IBrush DarkPillBg = new SolidColorBrush(Color.FromArgb(210, 37, 41, 50));
    private static readonly Color DarkShimmerPeak = Color.FromArgb(38, 255, 255, 255);
    private static readonly Color DarkShimmerEdge = Color.FromArgb(0, 255, 255, 255);

    public static readonly StyledProperty<GallerySkeletonMode> ModeProperty =
        AvaloniaProperty.Register<GallerySkeletonView, GallerySkeletonMode>(nameof(Mode), GallerySkeletonMode.GalleryView);

    public static readonly StyledProperty<double> StripHeightProperty =
        AvaloniaProperty.Register<GallerySkeletonView, double>(nameof(StripHeight), DesktopPhotoGalleryView.DefaultStripHeight);

    public static readonly StyledProperty<double> AspectRatioProperty =
        AvaloniaProperty.Register<GallerySkeletonView, double>(nameof(AspectRatio), 4.0 / 3.0);

    private readonly List<Visual> visibilityAncestors = [];
    private double shimmerPhase;
    private bool framePending;
    private int frameGeneration;
    private TimeSpan? previousFrame;

    public GallerySkeletonMode Mode { get => GetValue(ModeProperty); set => SetValue(ModeProperty, value); }
    public double StripHeight { get => GetValue(StripHeightProperty); set => SetValue(StripHeightProperty, value); }
    public double AspectRatio { get => GetValue(AspectRatioProperty); set => SetValue(AspectRatioProperty, value); }
    public double ShimmerPhase => shimmerPhase;

    static GallerySkeletonView()
    {
        AffectsRender<GallerySkeletonView>(ModeProperty, StripHeightProperty, AspectRatioProperty);
    }

    public GallerySkeletonView()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        AttachedToVisualTree += (_, _) =>
        {
            HookVisibilityAncestors();
            UpdateAnimation();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            UnhookVisibilityAncestors();
            StopAnimation(reset: true);
        };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty)
            UpdateAnimation();
    }

    private void HookVisibilityAncestors()
    {
        UnhookVisibilityAncestors();
        foreach (var ancestor in this.GetVisualAncestors())
        {
            visibilityAncestors.Add(ancestor);
            ancestor.PropertyChanged += OnAncestorPropertyChanged;
        }
    }

    private void UnhookVisibilityAncestors()
    {
        foreach (var ancestor in visibilityAncestors)
            ancestor.PropertyChanged -= OnAncestorPropertyChanged;
        visibilityAncestors.Clear();
    }

    private void OnAncestorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == IsVisibleProperty)
            UpdateAnimation();
    }

    private void UpdateAnimation()
    {
        if (!IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } top || FKViewMotion.GlobalReduceMotion?.Invoke() == true)
        {
            StopAnimation(reset: !IsEffectivelyVisible);
            return;
        }
        if (framePending) return;
        var generation = frameGeneration;
        framePending = true;
        top.RequestAnimationFrame(time =>
        {
            if (generation != frameGeneration) return;
            framePending = false;
            if (!IsEffectivelyVisible)
            {
                StopAnimation(reset: true);
                return;
            }
            if (previousFrame is { } prev && time > prev)
            {
                shimmerPhase = (shimmerPhase + (time - prev).TotalMilliseconds / ShimmerPeriodMs) % 1.0;
                InvalidateVisual();
            }
            previousFrame = time;
            UpdateAnimation();
        });
    }

    private void StopAnimation(bool reset)
    {
        frameGeneration++;
        framePending = false;
        previousFrame = null;
        if (reset) shimmerPhase = 0;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 4 || h <= 4) return;

        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var baseBrush = dark ? DarkBaseBrush : LightBaseBrush;
        var subtleBrush = dark ? DarkSubtleBrush : LightSubtleBrush;
        var stageBg = dark ? DarkStageBg : LightStageBg;
        var stageBorder = new Pen(dark ? DarkStageBorder : LightStageBorder, 1);
        var pillBg = dark ? DarkPillBg : LightPillBg;
        var shimmer = CreateShimmerBrush(dark);

        if (Mode == GallerySkeletonMode.StagePhoto)
        {
            RenderStagePhotoSkeleton(context, new Rect(0, 0, w, h), baseBrush, shimmer);
            return;
        }

        // Full Gallery View skeleton matching DesktopPhotoGalleryView (Stage + Splitter + Filmstrip)
        var stripH = Math.Clamp(StripHeight, DesktopPhotoGalleryView.MinStripHeight, DesktopPhotoGalleryView.MaxStripHeight);
        const double splitterH = 12;
        var stageH = Math.Max(80, h - stripH - splitterH - 8);
        var stageRect = new Rect(10, 8, Math.Max(1, w - 20), stageH);

        // 1. Rounded Gallery Stage
        context.DrawRectangle(stageBg, stageBorder, new RoundedRect(stageRect, 10));

        // 2. Centered Photo Frame inside Stage (leaving 68px bottom breathing room for pill bar)
        var photoArea = new Rect(stageRect.X + 24, stageRect.Y + 20, Math.Max(1, stageRect.Width - 48), Math.Max(1, stageRect.Height - 84));
        RenderStagePhotoSkeleton(context, photoArea, baseBrush, shimmer);

        // 3. Bottom Floating Action Bar Skeleton Pill
        var pillW = Math.Clamp(stageRect.Width * 0.56, 220, 480);
        var pillH = 38d;
        var pillRect = new Rect(stageRect.Center.X - pillW / 2, stageRect.Bottom - pillH - 14, pillW, pillH);
        if (pillRect.Y > stageRect.Y + 16 && pillRect.Width > 80)
        {
            context.DrawRectangle(pillBg, stageBorder, new RoundedRect(pillRect, pillH / 2));
            // Counter pill & filename text bars on left
            var counterRect = new Rect(pillRect.X + 12, pillRect.Center.Y - 8, 42, 16);
            DrawSkeletonBlock(context, counterRect, 8, subtleBrush, shimmer);
            if (pillW >= 320)
            {
                var nameRect = new Rect(counterRect.Right + 8, pillRect.Center.Y - 5, Math.Min(110, pillW - 220), 10);
                if (nameRect.Width > 28)
                    DrawSkeletonBlock(context, nameRect, 5, subtleBrush, shimmer);
            }
            // Circular action button placeholders on right
            var dotCount = pillW >= 360 ? 5 : 3;
            var rightX = pillRect.Right - 10;
            for (var i = 0; i < dotCount; i++)
            {
                var dotRect = new Rect(rightX - 22, pillRect.Center.Y - 11, 22, 22);
                DrawSkeletonBlock(context, dotRect, 11, subtleBrush, shimmer);
                rightX -= 28;
            }
        }

        // 4. Splitter pill handle
        var splitterY = stageRect.Bottom + splitterH / 2;
        context.DrawRectangle(baseBrush, null, new RoundedRect(new Rect(w / 2 - 18, splitterY - 1.5, 36, 3), 1.5));

        // 5. Horizontal Filmstrip skeleton tiles
        var stripTop = stageRect.Bottom + splitterH + 6;
        var frameH = Math.Clamp(Math.Round(stripH - 48), 36, 120);
        var frameW = Math.Round(frameH * 1.28);
        var cellW = frameW + 8;
        var stride = cellW + 6;
        var x = 16d;
        var index = 0;
        while (x < w - 8)
        {
            var tileRect = new Rect(x + 4, stripTop, frameW, frameH);
            if (tileRect.Bottom <= h + 4)
            {
                DrawSkeletonBlock(context, tileRect, 7, index == 0 ? baseBrush : subtleBrush, shimmer);
                var labelW = Math.Max(24, frameW * 0.72);
                var labelRect = new Rect(tileRect.Center.X - labelW / 2, tileRect.Bottom + 6, labelW, 10);
                if (labelRect.Bottom <= h - 2)
                    DrawSkeletonBlock(context, labelRect, 4, subtleBrush, shimmer);
            }
            x += stride;
            index++;
        }
    }

    private void RenderStagePhotoSkeleton(DrawingContext context, Rect area, IBrush baseBrush, IBrush? shimmer)
    {
        if (area.Width <= 8 || area.Height <= 8) return;
        var ratio = double.IsFinite(AspectRatio) && AspectRatio is > 0.2 and < 5.0 ? AspectRatio : 4.0 / 3.0;
        var maxW = Math.Min(area.Width * 0.86, 680);
        var maxH = Math.Min(area.Height * 0.88, 520);
        var drawW = maxW;
        var drawH = drawW / ratio;
        if (drawH > maxH)
        {
            drawH = maxH;
            drawW = drawH * ratio;
        }
        drawW = Math.Max(48, drawW);
        drawH = Math.Max(48, drawH);
        var frame = new Rect(area.Center.X - drawW / 2, area.Center.Y - drawH / 2, drawW, drawH);
        DrawSkeletonBlock(context, frame, 8, baseBrush, shimmer);
    }

    private static void DrawSkeletonBlock(DrawingContext context, Rect rect, double radius, IBrush baseBrush, IBrush? shimmer)
    {
        var rounded = new RoundedRect(rect, radius);
        context.DrawRectangle(baseBrush, null, rounded);
        if (shimmer is not null)
            context.DrawRectangle(shimmer, null, rounded);
    }

    private LinearGradientBrush? CreateShimmerBrush(bool dark)
    {
        if (FKViewMotion.GlobalReduceMotion?.Invoke() == true) return null;
        var center = -0.35 + shimmerPhase * 1.7;
        var peak = dark ? DarkShimmerPeak : LightShimmerPeak;
        var edge = dark ? DarkShimmerEdge : LightShimmerEdge;
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.2, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.8, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(edge, Math.Clamp(center - 0.24, 0, 1)),
                new GradientStop(peak, Math.Clamp(center, 0, 1)),
                new GradientStop(edge, Math.Clamp(center + 0.24, 0, 1))
            }
        };
    }
}
