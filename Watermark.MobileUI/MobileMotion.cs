using System.Numerics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Avalonia.Threading;

namespace Watermark.MobileUI;

/// <summary>Apple HIG crisp compositor-thread GPU motion primitives (Offset/Scale/Opacity only, never layout properties).</summary>
internal static class MobileMotion
{
    public static bool ReducedMotion { get; set; }
    public static bool UseCompositorAnimations { get; set; } = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();

    public static readonly TimeSpan Micro = TimeSpan.FromMilliseconds(80);
    public static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(170);
    public static readonly TimeSpan Standard = TimeSpan.FromMilliseconds(240);
    public static readonly TimeSpan SheetEnter = TimeSpan.FromMilliseconds(280);
    public static readonly TimeSpan SheetExit = TimeSpan.FromMilliseconds(180);
    public static readonly TimeSpan PageEnter = TimeSpan.FromMilliseconds(270);
    public static readonly TimeSpan PagePop = TimeSpan.FromMilliseconds(210);

    // Apple iOS critically-damped deceleration curve: instant response, crisp clean settle, zero mushy bounce.
    public static readonly Easing EaseOut = new SplineEasing(0.22, 1.0, 0.36, 1.0);
    public static readonly Easing EaseIn = new SplineEasing(0.4, 0.0, 1.0, 1.0);
    public static readonly Easing FastOut = new SplineEasing(0.2, 0.9, 0.3, 1.0);

    public static TimeSpan Effective(TimeSpan duration) => ReducedMotion ? TimeSpan.Zero : duration;

    public static Transitions OpacityTransitions(TimeSpan duration, Easing? easing = null) => new()
    {
        new DoubleTransition { Property = Visual.OpacityProperty, Duration = Effective(duration), Easing = easing ?? EaseOut }
    };

    public static Transitions TranslateTransitions(TimeSpan duration, Easing? easing = null) => new()
    {
        new DoubleTransition { Property = TranslateTransform.XProperty, Duration = Effective(duration), Easing = easing ?? EaseOut },
        new DoubleTransition { Property = TranslateTransform.YProperty, Duration = Effective(duration), Easing = easing ?? EaseOut }
    };

    public static Transitions ScaleTransitions(TimeSpan duration, Easing? easing = null) => new()
    {
        new DoubleTransition { Property = ScaleTransform.ScaleXProperty, Duration = Effective(duration), Easing = easing ?? EaseOut },
        new DoubleTransition { Property = ScaleTransform.ScaleYProperty, Duration = Effective(duration), Easing = easing ?? EaseOut }
    };

    /// <summary>Runs a compositor-thread slide + opacity entrance animation without altering UI-thread layout coordinates.</summary>
    public static void AnimateEnter(Control target, double offsetX = 0, double offsetY = 0, double startOpacity = 0,
        TimeSpan? duration = null)
    {
        if (ReducedMotion || !UseCompositorAnimations) return;
        var span = Effective(duration ?? PageEnter);
        if (span <= TimeSpan.Zero) return;

        Dispatcher.UIThread.Post(() =>
        {
            if (ElementComposition.GetElementVisual(target) is not { } visual) return;
            var compositor = visual.Compositor;

            if (offsetX != 0 || offsetY != 0)
            {
                var targetOffset = new Vector3((float)visual.Offset.X, (float)visual.Offset.Y, (float)visual.Offset.Z);
                var offset = compositor.CreateVector3KeyFrameAnimation();
                offset.Target = "Offset";
                offset.InsertKeyFrame(0f, new Vector3(targetOffset.X + (float)offsetX, targetOffset.Y + (float)offsetY, targetOffset.Z));
                offset.InsertKeyFrame(1f, targetOffset, EaseOut);
                offset.Duration = span;
                visual.StartAnimation("Offset", offset);
            }

            if (startOpacity < 1)
            {
                var opacity = compositor.CreateScalarKeyFrameAnimation();
                opacity.Target = "Opacity";
                opacity.InsertKeyFrame(0f, (float)Math.Clamp(startOpacity, 0, 1));
                opacity.InsertKeyFrame(1f, 1f, EaseOut);
                opacity.Duration = span;
                visual.StartAnimation("Opacity", opacity);
            }
        }, DispatcherPriority.Render);
    }

    /// <summary>Runs a compositor-thread scale + opacity entrance animation (ideal for iOS alerts, viewer, floating pills).</summary>
    public static void AnimateZoomEnter(Control target, double startScale = 0.94, double startOpacity = 0, TimeSpan? duration = null)
    {
        if (ReducedMotion || !UseCompositorAnimations) return;
        var span = Effective(duration ?? Standard);
        if (span <= TimeSpan.Zero) return;

        Dispatcher.UIThread.Post(() =>
        {
            if (ElementComposition.GetElementVisual(target) is not { } visual) return;
            var compositor = visual.Compositor;
            var size = target.Bounds.Size;
            if (size.Width > 0 && size.Height > 0)
                visual.CenterPoint = new Vector3D(size.Width * 0.5, size.Height * 0.5, 0);

            var scale = compositor.CreateVector3KeyFrameAnimation();
            scale.Target = "Scale";
            scale.InsertKeyFrame(0f, new Vector3((float)startScale, (float)startScale, 1f));
            scale.InsertKeyFrame(1f, Vector3.One, EaseOut);
            scale.Duration = span;
            visual.StartAnimation("Scale", scale);

            if (startOpacity < 1)
            {
                var opacity = compositor.CreateScalarKeyFrameAnimation();
                opacity.Target = "Opacity";
                opacity.InsertKeyFrame(0f, (float)Math.Clamp(startOpacity, 0, 1));
                opacity.InsertKeyFrame(1f, 1f, EaseOut);
                opacity.Duration = span;
                visual.StartAnimation("Opacity", opacity);
            }
        }, DispatcherPriority.Render);
    }

    /// <summary>Runs a compositor-thread exit animation for sheets or dialogs before cleanup.</summary>
    public static void AnimateExit(Control target, double offsetY = 0, double endScale = 1, double endOpacity = 0, TimeSpan? duration = null)
    {
        if (ReducedMotion || !UseCompositorAnimations) return;
        var span = Effective(duration ?? SheetExit);
        if (span <= TimeSpan.Zero) return;

        if (ElementComposition.GetElementVisual(target) is not { } visual) return;
        var compositor = visual.Compositor;
        if (offsetY != 0)
        {
            var startOffset = new Vector3((float)visual.Offset.X, (float)visual.Offset.Y, (float)visual.Offset.Z);
            var offset = compositor.CreateVector3KeyFrameAnimation();
            offset.Target = "Offset";
            offset.InsertKeyFrame(0f, startOffset);
            offset.InsertKeyFrame(1f, new Vector3(startOffset.X, startOffset.Y + (float)offsetY, startOffset.Z), EaseIn);
            offset.Duration = span;
            visual.StartAnimation("Offset", offset);
        }
        if (Math.Abs(endScale - 1) > 0.001)
        {
            var size = target.Bounds.Size;
            if (size.Width > 0 && size.Height > 0)
                visual.CenterPoint = new Vector3D(size.Width * 0.5, size.Height * 0.5, 0);
            var scale = compositor.CreateVector3KeyFrameAnimation();
            scale.Target = "Scale";
            scale.InsertKeyFrame(0f, Vector3.One);
            scale.InsertKeyFrame(1f, new Vector3((float)endScale, (float)endScale, 1f), EaseIn);
            scale.Duration = span;
            visual.StartAnimation("Scale", scale);
        }
        var opacity = compositor.CreateScalarKeyFrameAnimation();
        opacity.Target = "Opacity";
        opacity.InsertKeyFrame(0f, 1f);
        opacity.InsertKeyFrame(1f, (float)Math.Clamp(endOpacity, 0, 1), EaseIn);
        opacity.Duration = span;
        visual.StartAnimation("Opacity", opacity);
    }

    /// <summary>Animates opacity only (e.g. scrims, async thumbnails).</summary>
    public static void FadeTo(Control target, double opacity, TimeSpan? duration = null, Easing? easing = null)
    {
        if (ReducedMotion)
        {
            target.Transitions = null;
            target.Opacity = opacity;
            return;
        }
        target.Transitions = OpacityTransitions(duration ?? Fast, easing);
        target.Opacity = opacity;
    }

    public static T Tactile<T>(T control) where T : Control => SetButtonClass(control, "mobile-press");
    public static Button SurfaceButton(Button button) => SetButtonClass(button, "mobile-surface");
    public static Button RowButton(Button button) => SetButtonClass(button, "mobile-row");
    public static Button ChromeButton(Button button) => SetButtonClass(button, "mobile-chrome");
    public static Button CapsuleButton(Button button) => SetButtonClass(button, "mobile-capsule");
    public static Button TileButton(Button button) => SetButtonClass(button, "mobile-tile");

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
