using System.Diagnostics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;

namespace Watermark.MobileUI;

/// <summary>Two-slot page host that animates only the pushing/popping top page while keeping the underlying page stationary.</summary>
public sealed class MobilePageStage : Grid
{
    private readonly Border slotA;
    private readonly Border slotB;
    private readonly TranslateTransform translateA = new();
    private readonly TranslateTransform translateB = new();
    private readonly ScaleTransform scaleA = new(1, 1);
    private readonly ScaleTransform scaleB = new(1, 1);
    private Border activeSlot;
    private Border inactiveSlot;
    private int transitionVersion;
    private Action? pendingCleanup;
    private CompositionVisual? slidingVisual;
    private CancellationTokenSource? slideLifetime;
    private bool scrollScopeHeld;

    public Control? ActiveChild => activeSlot.Child;
    public bool IsTransitioning => pendingCleanup is not null;

    public MobilePageStage()
    {
        ClipToBounds = true;
        slotA = CreateSlot(scaleA, translateA);
        slotB = CreateSlot(scaleB, translateB);
        activeSlot = slotA;
        inactiveSlot = slotB;
        Children.Add(slotA);
        Children.Add(slotB);
    }

    private static Border CreateSlot(ScaleTransform scale, TranslateTransform transform)
    {
        var slot = new Border
        {
            ClipToBounds = true,
            IsVisible = false,
            RenderTransform = new TransformGroup { Children = { scale, transform } },
            RenderTransformOrigin = RelativePoint.TopLeft,
            BorderThickness = new Thickness(0)
        };
        MobileVisuals.BindToken(slot, Border.BackgroundProperty, "WindowBackgroundBrush");
        MobileVisuals.BindToken(slot, Border.BorderBrushProperty, "WorkspaceDividerBrush");
        return slot;
    }

    private TranslateTransform TransformFor(Border slot) => ReferenceEquals(slot, slotA) ? translateA : translateB;
    private ScaleTransform ScaleFor(Border slot) => ReferenceEquals(slot, slotA) ? scaleA : scaleB;

    private void ResetSlotVisual(Border slot)
    {
        ResetVisualAnchor(slot);
        var scale = ScaleFor(slot);
        var translate = TransformFor(slot);
        scale.ScaleX = 1;
        scale.ScaleY = 1;
        translate.X = 0;
        translate.Y = 0;
        slot.Clip = null;
        slot.Opacity = 1;
        slot.BorderThickness = default;
    }

    private static void ResetVisualAnchor(Control slot)
    {
        if (ElementComposition.GetElementVisual(slot) is not { } visual) return;
        ResetVisualAnchor(visual);
    }

    private static void ResetVisualAnchor(CompositionVisual visual)
    {
        visual.StopAnimation(nameof(CompositionVisual.AnchorPoint));
        // Avalonia's managed CompositionVisual property setter short-circuits when the new value
        // equals the cached managed value. After a Pop animation finishes at (-1,0) on the
        // compositor server while the managed property remained default (0,0), toggling through
        // a distinct value guarantees the dirty bit is set so (0,0) is serialized to the server.
        if (visual.AnchorPoint == default)
            visual.AnchorPoint = new Vector(-1, 0);
        visual.AnchorPoint = default;
    }

    public void SetActivePadding(Thickness padding) => activeSlot.Padding = padding;

    public void Show(Control target, int direction, Thickness targetPadding, Action<Control>? onOutgoingFinished = null,
        bool retainUnderlay = false, Rect? sharedElementOrigin = null)
    {
        FinishPendingTransition();

        if (ReferenceEquals(activeSlot.Child, target))
        {
            ResetSlotVisual(activeSlot);
            activeSlot.Padding = targetPadding;
            activeSlot.IsVisible = true;
            activeSlot.IsHitTestVisible = true;
            activeSlot.ZIndex = 0;
            return;
        }

        var previous = activeSlot.Child;
        var topLevel = TopLevel.GetTopLevel(this);
        var width = Bounds.Width;
        var height = Bounds.Height;
        var animate = direction != 0 && previous is not null && topLevel is not null && width > 1 && height > 1 && MobileMotion.ShouldAnimatePages;

        if (!animate)
        {
            if (ReferenceEquals(inactiveSlot.Child, target))
            {
                // The underlay stayed attached while a page was open; reveal it without re-realising its tree.
                Reveal(inactiveSlot, targetPadding, activeSlot, onOutgoingFinished);
                (target as IMobileTransitionAware)?.OnPageTransitionSettled();
                return;
            }
            if (retainUnderlay && previous is not null)
            {
                // Park the current page in the inactive slot so it stays attached while the next page shows.
                var underSlot = activeSlot;
                var incomingSlot = inactiveSlot;
                ResetSlotVisual(incomingSlot);
                ResetSlotVisual(underSlot);
                incomingSlot.Child = target;
                incomingSlot.Padding = targetPadding;
                incomingSlot.IsVisible = true;
                incomingSlot.IsHitTestVisible = true;
                incomingSlot.ZIndex = 0;
                underSlot.IsVisible = false;
                underSlot.IsHitTestVisible = false;
                underSlot.ZIndex = 0;
                activeSlot = incomingSlot;
                inactiveSlot = underSlot;
                (target as IMobileTransitionAware)?.OnPageTransitionSettled();
                return;
            }
            ResetSlotVisual(activeSlot);
            ResetSlotVisual(inactiveSlot);
            activeSlot.Child = target;
            activeSlot.Padding = targetPadding;
            activeSlot.IsVisible = true;
            activeSlot.IsHitTestVisible = true;
            activeSlot.ZIndex = 0;
            inactiveSlot.Child = null;
            inactiveSlot.IsVisible = false;
            inactiveSlot.IsHitTestVisible = true;
            inactiveSlot.ZIndex = 0;
            if (previous is not null) onOutgoingFinished?.Invoke(previous);
            (target as IMobileTransitionAware)?.OnPageTransitionSettled();
            return;
        }

        var version = ++transitionVersion;
        if (direction > 0)
        {
            // Push: keep underlying page stationary; expand from origin rect or slide in from right.
            var underSlot = activeSlot;
            var incomingSlot = inactiveSlot;
            ResetSlotVisual(underSlot);
            ResetSlotVisual(incomingSlot);
            underSlot.ZIndex = 0;
            underSlot.IsHitTestVisible = false;

            if (!ReferenceEquals(incomingSlot.Child, target)) incomingSlot.Child = target;
            incomingSlot.Padding = targetPadding;
            incomingSlot.ZIndex = 1;
            incomingSlot.IsVisible = true;
            incomingSlot.IsHitTestVisible = true;
            var incomingTransform = TransformFor(incomingSlot);
            var incomingScale = ScaleFor(incomingSlot);

            activeSlot = incomingSlot;
            inactiveSlot = underSlot;

            void Complete()
            {
                ResetSlotVisual(incomingSlot);
                ResetSlotVisual(underSlot);
                incomingSlot.ZIndex = 0;
                if (retainUnderlay)
                {
                    // Keep the underlay attached underneath so returning avoids re-realising the grid.
                    underSlot.IsVisible = false;
                    underSlot.IsHitTestVisible = false;
                    underSlot.ZIndex = 0;
                }
                else
                {
                    var detached = underSlot.Child;
                    underSlot.Child = null;
                    underSlot.IsVisible = false;
                    underSlot.IsHitTestVisible = true;
                    if (detached is not null) onOutgoingFinished?.Invoke(detached);
                }
                (target as IMobileTransitionAware)?.OnPageTransitionSettled();
            }

            pendingCleanup = Complete;
            if (sharedElementOrigin is { Width: > 1, Height: > 1 } origin)
            {
                RunSharedElement(topLevel!, incomingSlot, incomingScale, incomingTransform, underSlot,
                    origin, new Rect(0, 0, width, height), expanding: true, MobileMotion.SharedExpand, version);
            }
            else
            {
                incomingTransform.X = width;
                RunSlide(topLevel!, incomingSlot, incomingTransform, width, entering: true, MobileMotion.PageEnter, version);
            }
        }
        else
        {
            // Pop: show underlying page stationary underneath; collapse into origin rect or slide out to right.
            var outgoingSlot = activeSlot;
            var underSlot = inactiveSlot;
            ResetSlotVisual(underSlot);
            ResetSlotVisual(outgoingSlot);

            if (!ReferenceEquals(underSlot.Child, target)) underSlot.Child = target;
            underSlot.Padding = targetPadding;
            underSlot.ZIndex = 0;
            underSlot.IsVisible = true;
            underSlot.IsHitTestVisible = true;

            outgoingSlot.ZIndex = 1;
            outgoingSlot.IsHitTestVisible = false;
            var outgoingTransform = TransformFor(outgoingSlot);
            var outgoingScale = ScaleFor(outgoingSlot);

            activeSlot = underSlot;
            inactiveSlot = outgoingSlot;

            void Complete()
            {
                outgoingSlot.IsVisible = false;
                outgoingSlot.Opacity = 0;
                var detached = outgoingSlot.Child;
                outgoingSlot.Child = null;
                ResetSlotVisual(outgoingSlot);
                ResetSlotVisual(underSlot);
                outgoingSlot.IsHitTestVisible = true;
                outgoingSlot.ZIndex = 0;
                if (detached is not null) onOutgoingFinished?.Invoke(detached);
                (target as IMobileTransitionAware)?.OnPageTransitionSettled();
            }

            pendingCleanup = Complete;
            if (sharedElementOrigin is { Width: > 1, Height: > 1 } origin)
            {
                RunSharedElement(topLevel!, outgoingSlot, outgoingScale, outgoingTransform, underSlot,
                    origin, new Rect(0, 0, width, height), expanding: false, MobileMotion.SharedCollapse, version);
            }
            else
            {
                outgoingTransform.X = 0;
                RunSlide(topLevel!, outgoingSlot, outgoingTransform, width, entering: false, MobileMotion.PagePop, version);
            }
        }
    }

    private void Reveal(Border underSlot, Thickness targetPadding, Border outgoingSlot, Action<Control>? onOutgoingFinished)
    {
        ResetSlotVisual(underSlot);
        ResetSlotVisual(outgoingSlot);
        underSlot.Padding = targetPadding;
        underSlot.IsVisible = true;
        underSlot.IsHitTestVisible = true;
        underSlot.ZIndex = 0;

        var detached = outgoingSlot.Child;
        outgoingSlot.Child = null;
        outgoingSlot.IsVisible = false;
        outgoingSlot.IsHitTestVisible = true;
        outgoingSlot.ZIndex = 0;

        activeSlot = underSlot;
        inactiveSlot = outgoingSlot;
        if (detached is not null) onOutgoingFinished?.Invoke(detached);
    }

    public void Clear()
    {
        FinishPendingTransition();
        ResetSlotVisual(slotA);
        ResetSlotVisual(slotB);
        slotA.Child = null;
        slotB.Child = null;
        slotA.IsVisible = false;
        slotB.IsVisible = false;
    }

    private void FinishPendingTransition()
    {
        transitionVersion++;
        slideLifetime?.Cancel();
        slideLifetime?.Dispose();
        slideLifetime = null;
        if (scrollScopeHeld)
        {
            scrollScopeHeld = false;
            FrostedGlassBackdrop.EndScrollActivity();
        }
        if (slidingVisual is { } visual)
        {
            ResetVisualAnchor(visual);
            slidingVisual = null;
        }
        if (pendingCleanup is not { } cleanup) return;
        pendingCleanup = null;
        cleanup();
    }

    private void RunSharedElement(TopLevel topLevel, Border slot, ScaleTransform scale, TranslateTransform translate,
        Border underSlot, Rect rawOrigin, Rect full, bool expanding, TimeSpan duration, int version)
    {
        if (duration <= TimeSpan.Zero || full.Width <= 1 || full.Height <= 1)
        {
            FinishPendingTransition();
            return;
        }

        // Clamp origin inside the stage so offscreen/scrolled rects still animate cleanly without flipping.
        var ox = Math.Clamp(rawOrigin.X, -full.Width * 0.25, full.Width * 1.15);
        var oy = Math.Clamp(rawOrigin.Y, -full.Height * 0.25, full.Height * 1.15);
        var ow = Math.Clamp(rawOrigin.Width, 28, full.Width);
        var oh = Math.Clamp(rawOrigin.Height, 28, full.Height);
        var origin = new Rect(ox, oy, ow, oh);
        var startScale = Math.Clamp(Math.Max(origin.Width / full.Width, origin.Height / full.Height), 0.24, 0.94);
        var startRadius = Math.Clamp(Math.Min(origin.Width, origin.Height) * 0.16, 12, 24);
        var clip = new RectangleGeometry();
        slot.Clip = clip;
        var ease = expanding ? (Easing)new CubicEaseOut() : new CubicEaseInOut();

        if (!scrollScopeHeld)
        {
            scrollScopeHeld = true;
            FrostedGlassBackdrop.BeginScrollActivity();
        }

        ApplyFrame(0);
        var start = Stopwatch.GetTimestamp();
        topLevel.RequestAnimationFrame(Frame);

        void Frame(TimeSpan _)
        {
            if (version != transitionVersion) return;
            var t = Math.Clamp(Stopwatch.GetElapsedTime(start).TotalMilliseconds / duration.TotalMilliseconds, 0, 1);
            ApplyFrame(t);
            if (t >= 1 || !this.IsAttachedToVisualTree()) FinishPendingTransition();
            else topLevel.RequestAnimationFrame(Frame);
        }

        void ApplyFrame(double t)
        {
            var progress = expanding ? ease.Ease(t) : 1.0 - ease.Ease(t);
            var clipLeft = Lerp(origin.X, full.X, progress);
            var clipTop = Lerp(origin.Y, full.Y, progress);
            var clipW = Math.Max(1, Lerp(origin.Width, full.Width, progress));
            var clipH = Math.Max(1, Lerp(origin.Height, full.Height, progress));
            var screenRadius = Lerp(startRadius, 0, progress);
            var s = Math.Max(0.1, Lerp(startScale, 1.0, progress));

            var centerX = clipLeft + clipW * 0.5;
            var centerY = clipTop + clipH * 0.5;
            scale.ScaleX = s;
            scale.ScaleY = s;
            translate.X = centerX - (full.Width * 0.5) * s;
            translate.Y = centerY - (full.Height * 0.5) * s;

            var localW = clipW / s;
            var localH = clipH / s;
            clip.Rect = new Rect((full.Width - localW) * 0.5, (full.Height - localH) * 0.5, localW, localH);
            clip.RadiusX = clip.RadiusY = screenRadius / s;

            slot.Opacity = expanding
                ? Math.Clamp(t / 0.22, 0.0, 1.0)
                : (t < 0.62 ? 1.0 : Math.Clamp(1.0 - (t - 0.62) / 0.38, 0.0, 1.0));
            underSlot.Opacity = Lerp(1.0, 0.88, progress);
        }

        static double Lerp(double a, double b, double k) => a + (b - a) * k;
    }

    private void RunSlide(TopLevel topLevel, Border slot, TranslateTransform transform, double width,
        bool entering, TimeSpan duration, int version)
    {
        if (duration <= TimeSpan.Zero)
        {
            FinishPendingTransition();
            return;
        }

        topLevel.RequestAnimationFrame(Start);

        void Start(TimeSpan timestamp)
        {
            if (version != transitionVersion) return;
            if (ElementComposition.GetElementVisual(slot) is { } visual)
            {
                // A normalized anchor offsets the slot by its current width. Layout owns Offset.
                // Any previous animation was already stopped & reset in Show() before this frame;
                // never call StopAnimation in the same commit batch as StartAnimation.
                var offscreen = new Vector(-1, 0);
                transform.X = 0;
                slidingVisual = visual;
                if (entering)
                    visual.AnchorPoint = offscreen;
                slideLifetime = new CancellationTokenSource();
                _ = RunComposedSlideAsync(visual, offscreen, entering, duration, version, slideLifetime.Token);
                return;
            }

            var start = Stopwatch.GetTimestamp();
            topLevel.RequestAnimationFrame(Frame);

            void Frame(TimeSpan _)
            {
                if (version != transitionVersion) return;
                var t = Math.Clamp(Stopwatch.GetElapsedTime(start).TotalMilliseconds / duration.TotalMilliseconds, 0, 1);
                var remainder = 1 - t;
                var uneased = remainder * remainder * remainder;
                transform.X = width * (entering ? uneased : 1 - uneased);
                if (t >= 1 || !this.IsAttachedToVisualTree()) FinishPendingTransition();
                else topLevel.RequestAnimationFrame(Frame);
            }
        }
    }

    private async Task RunComposedSlideAsync(CompositionVisual visual, Vector offscreen, bool entering, TimeSpan duration, int version, CancellationToken token)
    {
        try
        {
            var compositor = visual.Compositor;
            // Commit initial layout/visibility (incoming page off-screen for Push, or revealed underlay
            // and anchor reset for Pop) BEFORE starting the compositor animation so neither first-frame
            // layout nor a prior StopAnimation in Show() can stall or cancel the 120Hz slide.
            await compositor.RequestCommitAsync().WaitAsync(token);
            if (version != transitionVersion || token.IsCancellationRequested) return;

            var animation = compositor.CreateVectorKeyFrameAnimation();
            animation.Duration = duration;
            animation.InsertKeyFrame(0f, entering ? offscreen : default);
            animation.InsertKeyFrame(1f, entering ? default : offscreen, entering ? new CubicEaseOut() : new CubicEaseInOut());
            visual.StartAnimation(nameof(CompositionVisual.AnchorPoint), animation);

            await compositor.RequestCommitAsync().WaitAsync(token);
            await Task.Delay(duration, token);
            if (version == transitionVersion) FinishPendingTransition();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        FinishPendingTransition();
        base.OnDetachedFromVisualTree(e);
    }
}
