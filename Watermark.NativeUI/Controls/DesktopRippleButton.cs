using System.Diagnostics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

internal sealed class DesktopRippleButton : Button
{
    private readonly RippleLayer ripple;
    private RippleLayer.Wave? pointerWave;
    private RippleLayer.Wave? keyboardWave;
    private bool releasingPointer;

    public bool ReleasePointerFocusOnClick { get; init; }

    public DesktopRippleButton()
    {
        ripple = new RippleLayer(this) { IsHitTestVisible = false };
    }

    protected override Type StyleKeyOverride => typeof(Button);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (ripple.Parent is Panel previous) previous.Children.Remove(ripple);
        e.NameScope.Find<Grid>("PART_InteractionLayers")?.Children.Insert(1, ripple);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (IsEffectivelyEnabled && pointerWave is null && point.Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed)
            pointerWave = ripple.Start(point.Position);
        base.OnPointerPressed(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left) ripple.Release(ref pointerWave);
        releasingPointer = ReleasePointerFocusOnClick && e.InitialPressMouseButton == MouseButton.Left;
        try
        {
            base.OnPointerReleased(e);
        }
        finally
        {
            releasingPointer = false;
        }
    }

    protected override void OnClick()
    {
        base.OnClick();
        if (releasingPointer && IsFocused)
            TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        ripple.Release(ref pointerWave);
        base.OnPointerExited(e);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        ripple.Release(ref pointerWave);
        base.OnPointerCaptureLost(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (IsEffectivelyEnabled && (e.Key is Key.Enter or Key.Space) && keyboardWave is null)
            keyboardWave = ripple.Start();
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space) ripple.Release(ref keyboardWave);
        base.OnKeyUp(e);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        ripple.Release(ref keyboardWave);
        base.OnLostFocus(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsEffectivelyEnabledProperty && !IsEffectivelyEnabled) ClearRipples();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ClearRipples();
        base.OnDetachedFromVisualTree(e);
    }

    private void ClearRipples()
    {
        pointerWave = null;
        keyboardWave = null;
        ripple?.Clear();
    }

    private sealed class RippleLayer(DesktopRippleButton button) : Control
    {
        private static readonly SplineEasing Easing = new() { X1 = .4, Y1 = 0, X2 = .2, Y2 = 1 };
        private const double GrowthMilliseconds = 250;
        private const double FadeMilliseconds = 300;
        private readonly List<Wave> waves = [];
        private bool framePending;
        private int attachmentVersion;

        public Wave Start(Point? origin = null)
        {
            var wave = new Wave(origin, Stopwatch.GetTimestamp());
            waves.Add(wave);
            ScheduleFrame();
            return wave;
        }

        public void Release(ref Wave? wave)
        {
            if (wave is null) return;
            wave.Release = Stopwatch.GetTimestamp();
            wave = null;
            ScheduleFrame();
        }

        public void Clear()
        {
            if (waves.Count == 0) return;
            waves.Clear();
            InvalidateVisual();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            attachmentVersion++;
            framePending = false;
            base.OnDetachedFromVisualTree(e);
        }

        private void ScheduleFrame()
        {
            if (framePending || TopLevel.GetTopLevel(this) is not { } topLevel) return;
            framePending = true;
            var version = attachmentVersion;
            topLevel.RequestAnimationFrame(_ =>
            {
                if (version != attachmentVersion) return;
                framePending = false;
                if (waves.Count == 0) return;
                var now = Stopwatch.GetTimestamp();
                waves.RemoveAll(wave => wave.FadeTime(now) >= FadeMilliseconds);
                InvalidateVisual();
                if (waves.Exists(wave => wave.Release is not null || wave.Age(now) < GrowthMilliseconds)) ScheduleFrame();
            });
        }

        public override void Render(DrawingContext context)
        {
            if (waves.Count == 0 || button.Foreground is not { } foreground) return;
            var now = Stopwatch.GetTimestamp();
            var area = new Rect(Bounds.Size);
            // WebView2 uses rounded DOM client dimensions for ripple geometry.
            var center = new Point(Math.Round(area.Width, MidpointRounding.AwayFromZero) / 2,
                Math.Round(area.Height, MidpointRounding.AwayFromZero) / 2);
            var radius = Point.Distance(center, default);
            using var clip = context.PushClip(new RoundedRect(area, button.CornerRadius.TopLeft));
            foreach (var wave in waves)
            {
                var offset = (wave.Origin ?? center) - center;
                var age = wave.Age(now);
                var progress = Easing.Ease(Math.Clamp(age / GrowthMilliseconds, 0, 1));
                var initialOpacity = .25 * Easing.Ease(Math.Clamp(age / 100, 0, 1));
                var fade = Easing.Ease(Math.Clamp(wave.FadeTime(now) / FadeMilliseconds, 0, 1));
                var extent = radius * (.3 + .7 * progress);
                using var opacity = context.PushOpacity(initialOpacity * (1 - fade));
                context.DrawEllipse(foreground, null, center + offset * (1 - progress), extent, extent);
            }
        }

        public sealed class Wave(Point? origin, long start)
        {
            public Point? Origin { get; } = origin;
            public long? Release { get; set; }
            public double Age(long now) => Stopwatch.GetElapsedTime(start, now).TotalMilliseconds;
            public double FadeTime(long now) => Release is long release
                ? Math.Min(Age(now) - GrowthMilliseconds, Stopwatch.GetElapsedTime(release, now).TotalMilliseconds)
                : 0;
        }
    }
}
