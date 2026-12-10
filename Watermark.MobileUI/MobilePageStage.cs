using System.Diagnostics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.VisualTree;

namespace Watermark.MobileUI;

/// <summary>Two-slot page host that animates only the pushing/popping top page while keeping the underlying page stationary.</summary>
public sealed class MobilePageStage : Grid
{
    private readonly Border slotA;
    private readonly Border slotB;
    private readonly TranslateTransform translateA = new();
    private readonly TranslateTransform translateB = new();
    private Border activeSlot;
    private Border inactiveSlot;
    private int transitionVersion;
    private Action? pendingCleanup;
    private CompositionVisual? slidingVisual;
    private CancellationTokenSource? slideLifetime;

    public Control? ActiveChild => activeSlot.Child;
    public bool IsTransitioning => pendingCleanup is not null;

    public MobilePageStage()
    {
        ClipToBounds = true;
        slotA = CreateSlot(translateA);
        slotB = CreateSlot(translateB);
        activeSlot = slotA;
        inactiveSlot = slotB;
        Children.Add(slotA);
        Children.Add(slotB);
    }

    private static Border CreateSlot(TranslateTransform transform)
    {
        var slot = new Border
        {
            ClipToBounds = true,
            IsVisible = false,
            RenderTransform = transform,
            RenderTransformOrigin = RelativePoint.TopLeft,
            BorderThickness = new Thickness(0)
        };
        MobileVisuals.BindToken(slot, Border.BackgroundProperty, "WindowBackgroundBrush");
        MobileVisuals.BindToken(slot, Border.BorderBrushProperty, "WorkspaceDividerBrush");
        return slot;
    }

    private TranslateTransform TransformFor(Border slot) => ReferenceEquals(slot, slotA) ? translateA : translateB;

    public void SetActivePadding(Thickness padding) => activeSlot.Padding = padding;

    public void Show(Control target, int direction, Thickness targetPadding, Action<Control>? onOutgoingFinished = null,
        bool retainUnderlay = false)
    {
        FinishPendingTransition();

        if (ReferenceEquals(activeSlot.Child, target))
        {
            activeSlot.Padding = targetPadding;
            activeSlot.IsVisible = true;
            activeSlot.IsHitTestVisible = true;
            activeSlot.ZIndex = 0;
            activeSlot.BorderThickness = default;
            TransformFor(activeSlot).X = 0;
            return;
        }

        var previous = activeSlot.Child;
        var topLevel = TopLevel.GetTopLevel(this);
        var width = Bounds.Width;
        var animate = direction != 0 && previous is not null && topLevel is not null && width > 1 && MobileMotion.ShouldAnimatePages;

        if (!animate)
        {
            if (ReferenceEquals(inactiveSlot.Child, target))
            {
                // The underlay stayed attached while a page was open; reveal it without re-realising its tree.
                Reveal(inactiveSlot, targetPadding, activeSlot, onOutgoingFinished);
                return;
            }
            if (retainUnderlay && previous is not null)
            {
                // Park the current page in the inactive slot so it stays attached while the next page shows.
                var underSlot = activeSlot;
                var incomingSlot = inactiveSlot;
                incomingSlot.Child = target;
                incomingSlot.Padding = targetPadding;
                incomingSlot.IsVisible = true;
                incomingSlot.IsHitTestVisible = true;
                incomingSlot.ZIndex = 0;
                incomingSlot.BorderThickness = default;
                TransformFor(incomingSlot).X = 0;
                underSlot.IsVisible = false;
                underSlot.IsHitTestVisible = false;
                underSlot.ZIndex = 0;
                underSlot.BorderThickness = default;
                TransformFor(underSlot).X = 0;
                activeSlot = incomingSlot;
                inactiveSlot = underSlot;
                return;
            }
            activeSlot.Child = target;
            activeSlot.Padding = targetPadding;
            activeSlot.IsVisible = true;
            activeSlot.IsHitTestVisible = true;
            activeSlot.ZIndex = 0;
            activeSlot.BorderThickness = default;
            TransformFor(activeSlot).X = 0;
            inactiveSlot.Child = null;
            inactiveSlot.IsVisible = false;
            inactiveSlot.IsHitTestVisible = true;
            inactiveSlot.ZIndex = 0;
            inactiveSlot.BorderThickness = default;
            TransformFor(inactiveSlot).X = 0;
            if (previous is not null) onOutgoingFinished?.Invoke(previous);
            return;
        }

        var version = ++transitionVersion;
        if (direction > 0)
        {
            // Push: keep underlying page completely stationary; slide incoming page in from right.
            var underSlot = activeSlot;
            var incomingSlot = inactiveSlot;
            underSlot.ZIndex = 0;
            underSlot.IsHitTestVisible = false;
            underSlot.BorderThickness = default;
            TransformFor(underSlot).X = 0;

            if (!ReferenceEquals(incomingSlot.Child, target)) incomingSlot.Child = target;
            incomingSlot.Padding = targetPadding;
            incomingSlot.ZIndex = 1;
            incomingSlot.IsVisible = true;
            incomingSlot.IsHitTestVisible = true;
            incomingSlot.BorderThickness = new Thickness(1, 0, 0, 0);
            var incomingTransform = TransformFor(incomingSlot);
            incomingTransform.X = width;

            activeSlot = incomingSlot;
            inactiveSlot = underSlot;

            void Complete()
            {
                incomingTransform.X = 0;
                incomingSlot.ZIndex = 0;
                incomingSlot.BorderThickness = default;
                if (retainUnderlay)
                {
                    // Keep the overview attached underneath: detaching it would drop every rendered
                    // collage and force a full re-realisation when the user returns.
                    underSlot.IsVisible = false;
                    underSlot.IsHitTestVisible = false;
                    underSlot.ZIndex = 0;
                    underSlot.BorderThickness = default;
                    TransformFor(underSlot).X = 0;
                    return;
                }
                var detached = underSlot.Child;
                underSlot.Child = null;
                underSlot.IsVisible = false;
                underSlot.IsHitTestVisible = true;
                TransformFor(underSlot).X = 0;
                if (detached is not null) onOutgoingFinished?.Invoke(detached);
            }

            pendingCleanup = Complete;
            RunSlide(topLevel!, incomingSlot, incomingTransform, width, entering: true, MobileMotion.PageEnter, version);
        }
        else
        {
            // Pop: show underlying page completely stationary underneath; slide outgoing page out to right.
            var outgoingSlot = activeSlot;
            var underSlot = inactiveSlot;

            if (!ReferenceEquals(underSlot.Child, target)) underSlot.Child = target;
            underSlot.Padding = targetPadding;
            underSlot.ZIndex = 0;
            underSlot.IsVisible = true;
            underSlot.IsHitTestVisible = true;
            underSlot.BorderThickness = default;
            TransformFor(underSlot).X = 0;

            outgoingSlot.ZIndex = 1;
            outgoingSlot.IsHitTestVisible = false;
            outgoingSlot.BorderThickness = new Thickness(1, 0, 0, 0);
            var outgoingTransform = TransformFor(outgoingSlot);
            outgoingTransform.X = 0;

            activeSlot = underSlot;
            inactiveSlot = outgoingSlot;

            void Complete()
            {
                var detached = outgoingSlot.Child;
                outgoingSlot.Child = null;
                outgoingSlot.IsVisible = false;
                outgoingSlot.IsHitTestVisible = true;
                outgoingSlot.ZIndex = 0;
                outgoingSlot.BorderThickness = default;
                outgoingTransform.X = 0;
                if (detached is not null) onOutgoingFinished?.Invoke(detached);
            }

            pendingCleanup = Complete;
            RunSlide(topLevel!, outgoingSlot, outgoingTransform, width, entering: false, MobileMotion.PagePop, version);
        }
    }

    private void Reveal(Border underSlot, Thickness targetPadding, Border outgoingSlot, Action<Control>? onOutgoingFinished)
    {
        underSlot.Padding = targetPadding;
        underSlot.IsVisible = true;
        underSlot.IsHitTestVisible = true;
        underSlot.ZIndex = 0;
        underSlot.BorderThickness = default;
        TransformFor(underSlot).X = 0;

        var detached = outgoingSlot.Child;
        outgoingSlot.Child = null;
        outgoingSlot.IsVisible = false;
        outgoingSlot.IsHitTestVisible = true;
        outgoingSlot.ZIndex = 0;
        outgoingSlot.BorderThickness = default;
        TransformFor(outgoingSlot).X = 0;

        activeSlot = underSlot;
        inactiveSlot = outgoingSlot;
        if (detached is not null) onOutgoingFinished?.Invoke(detached);
    }

    public void Clear()
    {
        FinishPendingTransition();
        slotA.Child = null;
        slotB.Child = null;
        slotA.IsVisible = false;
        slotB.IsVisible = false;
        translateA.X = 0;
        translateB.X = 0;
    }

    private void FinishPendingTransition()
    {
        transitionVersion++;
        slideLifetime?.Cancel();
        slideLifetime?.Dispose();
        slideLifetime = null;
        if (slidingVisual is { } visual)
        {
            // A direct value replaces the animation in the next compositor batch.
            visual.AnchorPoint = default;
            slidingVisual = null;
        }
        if (pendingCleanup is not { } cleanup) return;
        pendingCleanup = null;
        cleanup();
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
                var offscreen = new Vector(-1, 0);
                var animation = visual.Compositor.CreateVectorKeyFrameAnimation();
                animation.Duration = duration;
                animation.InsertKeyFrame(0f, entering ? offscreen : default);
                animation.InsertKeyFrame(1f, entering ? default : offscreen, new CubicEaseOut());

                // Swap the initial layout-independent transform and animation in the same commit.
                transform.X = 0;
                slidingVisual = visual;
                visual.AnchorPoint = offscreen;
                visual.StartAnimation(nameof(CompositionVisual.AnchorPoint), animation);
                slideLifetime = new CancellationTokenSource();
                _ = FinishComposedSlideAsync(visual.Compositor, duration, version, slideLifetime.Token);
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

    private async Task FinishComposedSlideAsync(Compositor compositor, TimeSpan duration, int version, CancellationToken token)
    {
        try
        {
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
