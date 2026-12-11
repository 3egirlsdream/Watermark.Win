using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

public readonly record struct DesktopSpinnerFrame(double RotationDegrees, double DashLength, double DashOffset);

/// <summary>The original Masa progress circle. Its owner advances the UI clock, or enables AutoAnimate.</summary>
public sealed class DesktopLoadingSpinner : Control
{
    public static readonly StyledProperty<TimeSpan> ElapsedProperty =
        AvaloniaProperty.Register<DesktopLoadingSpinner, TimeSpan>(nameof(Elapsed));
    private readonly IBrush stroke;
    private readonly double viewBoxSize,strokeWidth,size;
    private readonly EllipseGeometry circle;
    private readonly List<Visual> visibilityAncestors = [];
    private bool autoAnimate;
    private bool framePending;
    private int frameGeneration;
    private TimeSpan? previousFrame;

    static DesktopLoadingSpinner() => AffectsRender<DesktopLoadingSpinner>(ElapsedProperty);
    public DesktopLoadingSpinner():this(24,2) { }
    public DesktopLoadingSpinner(double size,double width,IBrush? stroke=null)
    {
        if(!double.IsFinite(size)||size<=0||!double.IsFinite(width)||width<=0||width>=size)throw new ArgumentOutOfRangeException(nameof(width));
        this.size=size;viewBoxSize=40/(1-width/size);strokeWidth=viewBoxSize*width/size;this.stroke=stroke??new SolidColorBrush(Color.Parse("#2563EB"));
        circle=new(new Rect(viewBoxSize-20,viewBoxSize-20,40,40));
        Width = Height = size; IsHitTestVisible = false; UseLayoutRounding = false;
        AttachedToVisualTree += (_, _) =>
        {
            if (!autoAnimate) return;
            HookVisibilityAncestors();
            UpdateAutoAnimation();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            UnhookVisibilityAncestors();
            StopAutoAnimation(reset: true);
        };
    }
    public bool AutoAnimate
    {
        get => autoAnimate;
        set
        {
            if (autoAnimate == value) return;
            autoAnimate = value;
            if (autoAnimate && this.IsAttachedToVisualTree())
            {
                HookVisibilityAncestors();
                UpdateAutoAnimation();
            }
            else
            {
                UnhookVisibilityAncestors();
                StopAutoAnimation(reset: !autoAnimate);
            }
        }
    }
    public TimeSpan Elapsed { get => GetValue(ElapsedProperty); set => SetValue(ElapsedProperty, value); }
    public DesktopSpinnerFrame Frame
    {
        get
        {
            var phase = Math.Max(0, Elapsed.TotalMilliseconds) % 1400 / 1400;
            var firstHalf = phase < .5;
            var eased = CssEaseInOut(firstHalf ? phase * 2 : (phase - .5) * 2);
            return new(phase * 360, firstHalf ? 1 + 99 * eased : 100, firstHalf ? -15 * eased : -15 - 109 * eased);
        }
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (autoAnimate && change.Property == IsVisibleProperty)
            UpdateAutoAnimation();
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
            UpdateAutoAnimation();
    }
    private void UpdateAutoAnimation()
    {
        if (!autoAnimate || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } top)
        {
            StopAutoAnimation(reset: !autoAnimate || !IsEffectivelyVisible);
            return;
        }
        if (framePending) return;
        var generation = frameGeneration;
        framePending = true;
        top.RequestAnimationFrame(time =>
        {
            if (generation != frameGeneration) return;
            framePending = false;
            if (!autoAnimate || !IsEffectivelyVisible)
            {
                StopAutoAnimation(reset: true);
                return;
            }
            if (previousFrame is { } prev && time > prev)
                Elapsed += time - prev;
            previousFrame = time;
            UpdateAutoAnimation();
        });
    }
    private void StopAutoAnimation(bool reset)
    {
        frameGeneration++;
        framePending = false;
        previousFrame = null;
        if (reset) Elapsed = TimeSpan.Zero;
    }
    private static double CssEaseInOut(double progress)
    {
        // CSS cubic-bezier(.42,0,.58,1). Its x derivative is at least .87,
        // so Newton iteration converges without the loose KeySpline tolerance.
        var t = progress;
        for (var i = 0; i < 6; i++)
            t -= (((.52 * t - .78) * t + 1.26) * t - progress) / ((1.56 * t - 1.56) * t + 1.26);
        return t * t * (3 - 2 * t);
    }
    public override void Render(DrawingContext context)
    {
        var frame = Frame;
        var pen = new Pen { Brush = stroke, Thickness = strokeWidth, LineCap = PenLineCap.Round,
            DashStyle = new DashStyle([frame.DashLength / strokeWidth, 200 / strokeWidth], frame.DashOffset / strokeWidth) };
        var transform = Matrix.CreateTranslation(-viewBoxSize, -viewBoxSize) * Matrix.CreateRotation(frame.RotationDegrees * Math.PI / 180)
            * Matrix.CreateTranslation(viewBoxSize / 2, viewBoxSize / 2) * Matrix.CreateScale(size / viewBoxSize, size / viewBoxSize);
        using (context.PushTransform(transform)) context.DrawGeometry(null, pen, circle);
    }
}
