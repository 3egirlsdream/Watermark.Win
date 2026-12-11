using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Rendering.Composition;

namespace Watermark.Avalonia.Controls;

/// <summary>Shared, reduced-motion-aware compositor entrance animations migrated from FKFinder ViewMotion.</summary>
public static class FKViewMotion
{
    public const int FastDurationMs = 150;
    public const int StandardDurationMs = 190;

    public static Func<bool>? GlobalReduceMotion { get; set; }

    public static bool ShouldAnimate(Visual? visual, Func<bool>? reduceMotion = null)
        => !(reduceMotion?.Invoke() ?? GlobalReduceMotion?.Invoke() ?? false)
           && visual is { IsEffectivelyVisible: true }
           && TopLevel.GetTopLevel(visual) is not null;

    internal static void AnimateEnter(
        Visual? visual,
        double fromX = 0,
        double fromY = 0,
        double fromScale = 1,
        double fromOpacity = 0,
        int durationMs = StandardDurationMs,
        Func<bool>? reduceMotion = null)
    {
        if (visual is null) return;
        var composition = ElementComposition.GetElementVisual(visual);
        if (composition is null) return;

        Stop(composition);
        if (!ShouldAnimate(visual, reduceMotion))
        {
            Reset(composition);
            return;
        }

        var duration = TimeSpan.FromMilliseconds(Math.Max(1, durationMs));
        var easing = new CubicEaseOut();
        var compositor = composition.Compositor;

        if (fromOpacity < 0.999)
        {
            var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
            opacityAnim.Duration = duration;
            opacityAnim.InsertKeyFrame(0f, (float)Math.Clamp(fromOpacity, 0, 1));
            opacityAnim.InsertKeyFrame(1f, 1f, easing);
            composition.Opacity = 1f;
            composition.StartAnimation(nameof(CompositionVisual.Opacity), opacityAnim);
        }
        else
        {
            composition.Opacity = 1f;
        }

        if (Math.Abs(fromX) > 0.01 || Math.Abs(fromY) > 0.01)
        {
            var translationAnim = compositor.CreateVector3DKeyFrameAnimation();
            translationAnim.Duration = duration;
            translationAnim.InsertKeyFrame(0f, new Vector3D(fromX, fromY, 0));
            translationAnim.InsertKeyFrame(1f, default, easing);
            composition.Translation = default;
            composition.StartAnimation(nameof(CompositionVisual.Translation), translationAnim);
        }
        else
        {
            composition.Translation = default;
        }

        if (Math.Abs(fromScale - 1) > 0.001 && visual.Bounds.Width > 1 && visual.Bounds.Height > 1)
        {
            composition.CenterPoint = new Vector3D(visual.Bounds.Width / 2, visual.Bounds.Height / 2, 0);
            var scaleAnim = compositor.CreateVector3DKeyFrameAnimation();
            scaleAnim.Duration = duration;
            scaleAnim.InsertKeyFrame(0f, new Vector3D(fromScale, fromScale, 1));
            scaleAnim.InsertKeyFrame(1f, new Vector3D(1, 1, 1), easing);
            composition.Scale = new Vector3D(1, 1, 1);
            composition.StartAnimation(nameof(CompositionVisual.Scale), scaleAnim);
        }
        else
        {
            composition.Scale = new Vector3D(1, 1, 1);
        }
    }

    private static void Stop(CompositionVisual visual)
    {
        visual.StopAnimation(nameof(CompositionVisual.Opacity));
        visual.StopAnimation(nameof(CompositionVisual.Translation));
        visual.StopAnimation(nameof(CompositionVisual.Scale));
    }

    private static void Reset(CompositionVisual visual)
    {
        visual.Opacity = 1f;
        visual.Translation = default;
        visual.Scale = new Vector3D(1, 1, 1);
    }
}
