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

            sheet.Opacity = 1;
            scrim.Opacity = 1;
            if (entering)
            {
                sheetVisual.AnchorPoint = offscreenAnchor;
                scrimVisual.Opacity = 0f;
            }

            _ = RunSheetAnimationAsync(compositor, sheetVisual, scrimVisual, scrim, offscreenAnchor, entering, duration, ease, token, onFinished);
        });

        return cts;
    }

    private static async Task RunSheetAnimationAsync(Compositor compositor, CompositionVisual sheetVisual,
        CompositionVisual scrimVisual, Control scrim, Vector offscreenAnchor, bool entering, TimeSpan duration,
        Easing ease, CancellationToken token, Action? onFinished)
    {
        try
        {
            // Commit the sheet's initial layout off-screen (or reset state) before starting the
            // compositor slide so heavy first-frame layout/paint never stalls the 120Hz motion.
            await compositor.RequestCommitAsync().WaitAsync(token);
            if (token.IsCancellationRequested) return;

            var slideAnim = compositor.CreateVectorKeyFrameAnimation();
            slideAnim.Duration = duration;
            slideAnim.InsertKeyFrame(0f, entering ? offscreenAnchor : default);
            slideAnim.InsertKeyFrame(1f, entering ? default : offscreenAnchor, ease);

            var fadeAnim = compositor.CreateScalarKeyFrameAnimation();
            fadeAnim.Duration = duration;
            fadeAnim.InsertKeyFrame(0f, entering ? 0f : 1f);
            fadeAnim.InsertKeyFrame(1f, entering ? 1f : 0f, ease);

            sheetVisual.StartAnimation(nameof(CompositionVisual.AnchorPoint), slideAnim);
            scrimVisual.StartAnimation(nameof(CompositionVisual.Opacity), fadeAnim);

            await compositor.RequestCommitAsync().WaitAsync(token);
            await Task.Delay(duration, token);
            if (token.IsCancellationRequested) return;

            ForceAnchor(sheetVisual, default);
            ForceOpacity(scrimVisual, entering ? 1f : 0f);
            scrim.Opacity = entering ? 1 : 0;
            onFinished?.Invoke();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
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

            frame.Opacity = 1;
            scrim.Opacity = 1;
            frameVisual.CenterPoint = new Vector3D(frameVisual.Size.X / 2, frameVisual.Size.Y / 2, 0);
            if (entering)
            {
                frameVisual.Scale = small;
                frameVisual.Opacity = 0f;
                scrimVisual.Opacity = 0f;
            }

            _ = RunDialogAnimationAsync(compositor, frameVisual, scrimVisual, scrim, small, normal, entering, duration, ease, token, onFinished);
        });

        return cts;
    }

    private static async Task RunDialogAnimationAsync(Compositor compositor, CompositionVisual frameVisual,
        CompositionVisual scrimVisual, Control scrim, Vector3D small, Vector3D normal, bool entering, TimeSpan duration,
        Easing ease, CancellationToken token, Action? onFinished)
    {
        try
        {
            await compositor.RequestCommitAsync().WaitAsync(token);
            if (token.IsCancellationRequested) return;

            var scaleAnim = compositor.CreateVector3DKeyFrameAnimation();
            scaleAnim.Duration = duration;
            scaleAnim.InsertKeyFrame(0f, entering ? small : normal);
            scaleAnim.InsertKeyFrame(1f, entering ? normal : small, ease);

            var fadeAnim = compositor.CreateScalarKeyFrameAnimation();
            fadeAnim.Duration = duration;
            fadeAnim.InsertKeyFrame(0f, entering ? 0f : 1f);
            fadeAnim.InsertKeyFrame(1f, entering ? 1f : 0f, ease);

            var scrimFade = compositor.CreateScalarKeyFrameAnimation();
            scrimFade.Duration = duration;
            scrimFade.InsertKeyFrame(0f, entering ? 0f : 1f);
            scrimFade.InsertKeyFrame(1f, entering ? 1f : 0f, ease);

            frameVisual.StartAnimation(nameof(CompositionVisual.Scale), scaleAnim);
            frameVisual.StartAnimation(nameof(CompositionVisual.Opacity), fadeAnim);
            scrimVisual.StartAnimation(nameof(CompositionVisual.Opacity), scrimFade);

            await compositor.RequestCommitAsync().WaitAsync(token);
            await Task.Delay(duration, token);
            if (token.IsCancellationRequested) return;

            ForceScale(frameVisual, normal);
            ForceOpacity(frameVisual, entering ? 1f : 0f);
            ForceOpacity(scrimVisual, entering ? 1f : 0f);
            scrim.Opacity = entering ? 1 : 0;
            onFinished?.Invoke();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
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
