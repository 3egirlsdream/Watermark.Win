using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Rendering.Composition;

namespace Watermark.MobileUI;

/// <summary>Implemented by pushed pages that should defer heavy IO/decoding until the slide-in transition finishes.</summary>
public interface IMobileTransitionAware
{
    void OnPageTransitionSettled();
}

/// <summary>Compositor-driven mobile motion helpers tuned for 60/90/120Hz displays with zero UI-thread frame jitter.</summary>
public static class MobileMotion
{
    public static bool ReducedMotion { get; set; }
    public static bool PageTransitionsEnabled { get; set; } = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();
    public static bool ShouldAnimatePages => !ReducedMotion && PageTransitionsEnabled;

    public static readonly TimeSpan PageEnter = TimeSpan.FromMilliseconds(220);
    public static readonly TimeSpan PagePop = TimeSpan.FromMilliseconds(190);
    public static readonly TimeSpan SharedExpand = TimeSpan.FromMilliseconds(260);
    public static readonly TimeSpan SharedCollapse = TimeSpan.FromMilliseconds(230);
    public static readonly TimeSpan SheetEnter = TimeSpan.FromMilliseconds(210);
    public static readonly TimeSpan SheetExit = TimeSpan.FromMilliseconds(160);
    public static readonly TimeSpan DialogEnter = TimeSpan.FromMilliseconds(180);
    public static readonly TimeSpan DialogExit = TimeSpan.FromMilliseconds(130);

    public static T Tactile<T>(T control) where T : Control => SetButtonClass(control, "mobile-press");
    public static Button SurfaceButton(Button button) => SetButtonClass(button, "mobile-surface");
    public static Button RowButton(Button button) => SetButtonClass(button, "mobile-row");
    public static Button ChromeButton(Button button) => SetButtonClass(button, "mobile-chrome");
    public static Button CapsuleButton(Button button) => SetButtonClass(button, "mobile-capsule");
    public static Button TileButton(Button button) => SetButtonClass(button, "mobile-tile");

    /// <summary>
    /// Animates a bottom/side sheet and scrim purely on Avalonia's Compositor thread.
    /// <paramref name="offscreenAnchor"/> is (0, -1) for bottom sheet, (-1, 0) for right drawer, (1, 0) for left drawer.
    /// </summary>
    public static CancellationTokenSource? AnimateSheet(Control host, Control sheet, Control scrim, Vector offscreenAnchor,
        bool entering, Action? onFinished = null)
    {
        if (!ShouldAnimatePages || TopLevel.GetTopLevel(host) is not { } topLevel)
        {
            if (ElementComposition.GetElementVisual(sheet) is { } sv) ForceAnchor(sv, default);
            if (ElementComposition.GetElementVisual(scrim) is { } ov) ForceOpacity(ov, entering ? 1f : 0f);
            sheet.Opacity = 1;
            scrim.Opacity = entering ? 1 : 0;
            onFinished?.Invoke();
            return null;
        }

        var duration = entering ? SheetEnter : SheetExit;
        var cts = new CancellationTokenSource();
        var token = cts.Token;

        if (entering)
        {
            // Keep sheet & scrim invisible during the initial layout commit so frame 0 never flashes at final position.
            sheet.Opacity = 0;
            scrim.Opacity = 0;
        }

        topLevel.RequestAnimationFrame(timestamp =>
        {
            if (token.IsCancellationRequested) return;
            var sheetVisual = ElementComposition.GetElementVisual(sheet);
            var scrimVisual = ElementComposition.GetElementVisual(scrim);
            if (sheetVisual is null || scrimVisual is null)
            {
                sheet.Opacity = 1;
                scrim.Opacity = entering ? 1 : 0;
                onFinished?.Invoke();
                return;
            }

            var compositor = sheetVisual.Compositor;
            var ease = entering ? (Easing)new CubicEaseOut() : new CubicEaseIn();
            var startScrimOpacity = entering ? 0.0 : Math.Clamp(scrim.Opacity, 0.0, 1.0);
            var targetScrimOpacity = entering ? 1.0 : 0.0;

            if (entering)
            {
                sheet.Opacity = 0;
                scrim.Opacity = 0;
                sheetVisual.AnchorPoint = offscreenAnchor;
            }

            _ = RunSheetAnimationAsync(topLevel, compositor, sheet, sheetVisual, scrim, offscreenAnchor,
                startScrimOpacity, targetScrimOpacity, entering, duration, ease, token, onFinished);
        });

        return cts;
    }

    private static async Task RunSheetAnimationAsync(TopLevel topLevel, Compositor compositor, Control sheet,
        CompositionVisual sheetVisual, Control scrim, Vector offscreenAnchor, double startScrimOpacity,
        double targetScrimOpacity, bool entering, TimeSpan duration, Easing ease, CancellationToken token, Action? onFinished)
    {
        try
        {
            if (entering)
            {
                // Commit the sheet's initial layout while hidden so heavy first-frame layout/paint
                // completes before starting the slide+fade.
                await compositor.RequestCommitAsync().WaitAsync(token);
                if (token.IsCancellationRequested) return;
            }

            var slideAnim = compositor.CreateVectorKeyFrameAnimation();
            slideAnim.Duration = duration;
            slideAnim.InsertKeyFrame(0f, entering ? offscreenAnchor : default);
            slideAnim.InsertKeyFrame(1f, entering ? default : offscreenAnchor, ease);

            sheet.Opacity = 1;
            sheetVisual.StartAnimation(nameof(CompositionVisual.AnchorPoint), slideAnim);

            // Drive scrim.Opacity directly on vsync so Visual.Opacity and CompositionVisual.Opacity never fight or flash.
            StartOpacityFade(topLevel, scrim, startScrimOpacity, targetScrimOpacity, duration, ease, token);

            await compositor.RequestCommitAsync().WaitAsync(token);
            await Task.Delay(duration, token);
            if (token.IsCancellationRequested) return;

            if (entering)
            {
                ForceAnchor(sheetVisual, default);
                scrim.Opacity = targetScrimOpacity;
                onFinished?.Invoke();
            }
            else
            {
                // Keep the sheet offscreen when finishing exit so it never flashes back for 1 frame before removal.
                sheet.Opacity = 0;
                scrim.Opacity = 0;
                onFinished?.Invoke();
                ForceAnchor(sheetVisual, default);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    /// <summary>
    /// Smoothly dismisses a bottom/side sheet starting directly from its current drag offset
    /// (with zero jump-back to 0 and zero snap-back flash before removal).
    /// </summary>
    public static CancellationTokenSource? AnimateSheetDismiss(Control host, Control sheet, Control scrim,
        global::Avalonia.Media.TranslateTransform transform, Vector offscreenAnchor, double travel, Action? onFinished = null)
    {
        if (!ShouldAnimatePages || TopLevel.GetTopLevel(host) is not { } topLevel)
        {
            sheet.Opacity = 0;
            scrim.Opacity = 0;
            onFinished?.Invoke();
            transform.Transitions = null;
            transform.X = 0;
            transform.Y = 0;
            return null;
        }

        var vertical = Math.Abs(offscreenAnchor.Y) > Math.Abs(offscreenAnchor.X);
        var sign = vertical ? (offscreenAnchor.Y < 0 ? 1.0 : -1.0) : (offscreenAnchor.X < 0 ? 1.0 : -1.0);
        var startOffset = vertical ? transform.Y : transform.X;
        var targetOffset = sign * Math.Max(120.0, travel);
        var startOpacity = Math.Clamp(scrim.Opacity, 0.0, 1.0);
        var remainingRatio = Math.Clamp(Math.Abs(targetOffset - startOffset) / Math.Max(120.0, Math.Abs(targetOffset)), 0.25, 1.0);
        var durationMs = Math.Max(90.0, SheetExit.TotalMilliseconds * remainingRatio);
        var ease = new CubicEaseOut();
        var cts = new CancellationTokenSource();
        var token = cts.Token;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        transform.Transitions = null;
        scrim.Transitions = null;

        void Step(TimeSpan _)
        {
            if (token.IsCancellationRequested) return;
            var t = Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds / durationMs, 0.0, 1.0);
            var eased = ease.Ease(t);
            var offset = startOffset + (targetOffset - startOffset) * eased;
            if (vertical) transform.Y = offset;
            else transform.X = offset;
            scrim.Opacity = startOpacity * (1.0 - eased);
            if (t < 1.0)
            {
                topLevel.RequestAnimationFrame(Step);
                return;
            }
            sheet.Opacity = 0;
            scrim.Opacity = 0;
            onFinished?.Invoke();
            transform.X = 0;
            transform.Y = 0;
        }

        topLevel.RequestAnimationFrame(Step);
        return cts;
    }

    /// <summary>Animates a centered dialog (fade + crisp scale) purely on Avalonia's Compositor thread.</summary>
    public static CancellationTokenSource? AnimateDialog(Control host, Control frame, Control scrim,
        bool entering, Action? onFinished = null)
    {
        if (!ShouldAnimatePages || TopLevel.GetTopLevel(host) is not { } topLevel)
        {
            if (ElementComposition.GetElementVisual(frame) is { } fv)
            {
                ForceScale(fv, new Vector3D(1, 1, 1));
                ForceOpacity(fv, entering ? 1f : 0f);
            }
            if (ElementComposition.GetElementVisual(scrim) is { } ov) ForceOpacity(ov, entering ? 1f : 0f);
            frame.Opacity = entering ? 1 : 0;
            scrim.Opacity = entering ? 1 : 0;
            onFinished?.Invoke();
            return null;
        }

        var duration = entering ? DialogEnter : DialogExit;
        var cts = new CancellationTokenSource();
        var token = cts.Token;

        if (entering)
        {
            frame.Opacity = 0;
            scrim.Opacity = 0;
        }

        topLevel.RequestAnimationFrame(timestamp =>
        {
            if (token.IsCancellationRequested) return;
            var frameVisual = ElementComposition.GetElementVisual(frame);
            var scrimVisual = ElementComposition.GetElementVisual(scrim);
            if (frameVisual is null || scrimVisual is null)
            {
                frame.Opacity = entering ? 1 : 0;
                scrim.Opacity = entering ? 1 : 0;
                onFinished?.Invoke();
                return;
            }

            var compositor = frameVisual.Compositor;
            var ease = entering ? (Easing)new CubicEaseOut() : new CubicEaseIn();
            var small = new Vector3D(0.94, 0.94, 1);
            var normal = new Vector3D(1, 1, 1);
            var startScrimOpacity = entering ? 0.0 : Math.Clamp(scrim.Opacity, 0.0, 1.0);
            var targetOpacity = entering ? 1.0 : 0.0;

            if (entering)
            {
                frame.Opacity = 0;
                scrim.Opacity = 0;
            }

            _ = RunDialogAnimationAsync(topLevel, compositor, frame, frameVisual, scrim, small, normal,
                startScrimOpacity, targetOpacity, entering, duration, ease, token, onFinished);
        });

        return cts;
    }

    private static async Task RunDialogAnimationAsync(TopLevel topLevel, Compositor compositor, Control frame,
        CompositionVisual frameVisual, Control scrim, Vector3D small, Vector3D normal, double startScrimOpacity,
        double targetOpacity, bool entering, TimeSpan duration, Easing ease, CancellationToken token, Action? onFinished)
    {
        try
        {
            if (entering)
            {
                await compositor.RequestCommitAsync().WaitAsync(token);
                if (token.IsCancellationRequested) return;
            }

            frameVisual.CenterPoint = new Vector3D(frameVisual.Size.X / 2, frameVisual.Size.Y / 2, 0);

            var scaleAnim = compositor.CreateVector3DKeyFrameAnimation();
            scaleAnim.Duration = duration;
            scaleAnim.InsertKeyFrame(0f, entering ? small : normal);
            scaleAnim.InsertKeyFrame(1f, entering ? normal : small, ease);
            frameVisual.StartAnimation(nameof(CompositionVisual.Scale), scaleAnim);

            StartOpacityFade(topLevel, frame, entering ? 0.0 : Math.Clamp(frame.Opacity, 0.0, 1.0), targetOpacity, duration, ease, token);
            StartOpacityFade(topLevel, scrim, startScrimOpacity, targetOpacity, duration, ease, token);

            await compositor.RequestCommitAsync().WaitAsync(token);
            await Task.Delay(duration, token);
            if (token.IsCancellationRequested) return;

            ForceScale(frameVisual, normal);
            frame.Opacity = targetOpacity;
            scrim.Opacity = targetOpacity;
            onFinished?.Invoke();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private static void StartOpacityFade(TopLevel topLevel, Control target, double from, double to,
        TimeSpan duration, Easing ease, CancellationToken token)
    {
        var durationMs = Math.Max(1.0, duration.TotalMilliseconds);
        var startTick = System.Diagnostics.Stopwatch.GetTimestamp();
        target.Opacity = from;
        void Step(TimeSpan _)
        {
            if (token.IsCancellationRequested) return;
            var t = Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(startTick).TotalMilliseconds / durationMs, 0.0, 1.0);
            target.Opacity = from + (to - from) * ease.Ease(t);
            if (t < 1.0) topLevel.RequestAnimationFrame(Step);
        }
        topLevel.RequestAnimationFrame(Step);
    }

    private static void ForceAnchor(CompositionVisual visual, Vector value)
    {
        visual.StopAnimation(nameof(CompositionVisual.AnchorPoint));
        if (visual.AnchorPoint == value)
            visual.AnchorPoint = new Vector(value.X + 0.0001, value.Y);
        visual.AnchorPoint = value;
    }

    private static void ForceOpacity(CompositionVisual visual, float value)
    {
        visual.StopAnimation(nameof(CompositionVisual.Opacity));
        if (Math.Abs(visual.Opacity - value) < 1e-5f)
            visual.Opacity = value > 0.5f ? 0.999f : 0.001f;
        visual.Opacity = value;
    }

    private static void ForceScale(CompositionVisual visual, Vector3D value)
    {
        visual.StopAnimation(nameof(CompositionVisual.Scale));
        if (visual.Scale == value)
            visual.Scale = new Vector3D(value.X + 0.0001, value.Y, value.Z);
        visual.Scale = value;
    }

    private static T SetButtonClass<T>(T control, string styleClass) where T : Control
    {
        control.Classes.Remove("mobile-press");
        control.Classes.Remove("mobile-surface");
        control.Classes.Remove("mobile-row");
        control.Classes.Remove("mobile-chrome");
        control.Classes.Remove("mobile-capsule");
        control.Classes.Remove("mobile-tile");
        control.Classes.Remove("tool");
        control.Classes.Add(styleClass);
        return control;
    }
}
