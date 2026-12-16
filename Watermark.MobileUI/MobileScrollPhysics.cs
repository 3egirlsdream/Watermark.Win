using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;

namespace Watermark.MobileUI;

/// <summary>
/// Vsync-locked touch scroll inertia for mobile ScrollViewers.
/// Replaces Avalonia's DispatcherPriority.Input exponential tail (which stalls on Android's Looper.QueueIdle
/// and creeps for >1.2s down to 5 dp/s) with a monotonic viscous+Coulomb deceleration driven directly on
/// TopLevel.RequestAnimationFrame.
/// </summary>
internal static class MobileScrollPhysics
{
    public static ScrollViewer Attach(ScrollViewer scroll)
    {
        if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
        {
            scroll.BringIntoViewOnFocusChange = false;
            _ = new Controller(scroll);
        }
        return scroll;
    }

    internal static Controller AttachUnconditionally(ScrollViewer scroll) => new(scroll);

    internal sealed class Controller
    {
        private const int MaxSamples = 24;
        private const double SampleWindowMs = 95.0;
        private const double MaxIdleBeforeLiftMs = 55.0;
        private const double MinFlingSpeedDpPerSec = 95.0;
        private const double MaxFlingSpeedDpPerSec = 6800.0;
        // Viscous drag + constant Coulomb friction: smooth high-speed coast with a crisp finite-time stop.
        private const double ViscousDrag = 2.9;
        private const double CoulombFrictionDpPerSec2 = 340.0;
        private const double StopSpeedDpPerSec = 32.0;

        private readonly ScrollViewer scroll;
        private readonly (long Timestamp, double DeltaY)[] samples = new (long, double)[MaxSamples];
        private int sampleHead;
        private int sampleCount;
        private int activeGestureId = -1;
        private int inertiaGeneration;
        private bool inertiaRunning;
        private bool scrollScopeActive;
        private double velocityY;
        private double exactOffsetY;
        private double lastAppliedOffsetY;
        private TimeSpan lastFrameTime;
        private bool hasLastFrameTime;

        public bool IsInertiaRunning => inertiaRunning;

        public Controller(ScrollViewer scroll)
        {
            this.scroll = scroll;
            scroll.IsScrollInertiaEnabled = false;
            scroll.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
            scroll.AddHandler(InputElement.ScrollGestureEvent, OnScrollGesture, RoutingStrategies.Bubble, handledEventsToo: true);
            scroll.AddHandler(InputElement.ScrollGestureEndedEvent, OnScrollGestureEnded, RoutingStrategies.Bubble, handledEventsToo: true);
            scroll.DetachedFromVisualTree += (_, _) => StopInertia();
        }

        private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (IsFromNestedScrollViewer(e.Source as Visual)) return;
            if (e.Pointer.Type is PointerType.Touch or PointerType.Pen)
                StopInertia();
        }

        private void OnScrollGesture(object? sender, ScrollGestureEventArgs e)
        {
            if (IsFromNestedScrollViewer(e.Source as Visual)) return;
            if (Math.Abs(e.Delta.Y) < 1e-6) return;
            var now = Stopwatch.GetTimestamp();
            if (e.Id != activeGestureId)
            {
                StopInertia();
                activeGestureId = e.Id;
                sampleHead = 0;
                sampleCount = 0;
                SetScrollScope(true);
            }
            // Coalesce back-to-back events flushed within <3.5ms after a UI hitch so batched deltas
            // cannot produce artificial near-zero dt velocity spikes.
            if (sampleCount > 0)
            {
                var lastIdx = (sampleHead - 1 + MaxSamples) % MaxSamples;
                var prev = samples[lastIdx];
                if (Stopwatch.GetElapsedTime(prev.Timestamp, now).TotalMilliseconds < 3.5 &&
                    Math.Sign(prev.DeltaY) == Math.Sign(e.Delta.Y))
                {
                    samples[lastIdx] = (now, prev.DeltaY + e.Delta.Y);
                    return;
                }
            }
            samples[sampleHead] = (now, e.Delta.Y);
            sampleHead = (sampleHead + 1) % MaxSamples;
            if (sampleCount < MaxSamples) sampleCount++;
        }

        private void OnScrollGestureEnded(object? sender, ScrollGestureEndedEventArgs e)
        {
            if (IsFromNestedScrollViewer(e.Source as Visual)) return;
            if (e.Id != activeGestureId) return;
            activeGestureId = -1;
            var velocity = ComputeReleaseVelocity(Stopwatch.GetTimestamp());
            sampleCount = 0;
            sampleHead = 0;
            if (Math.Abs(velocity) < MinFlingSpeedDpPerSec || !CanScrollVertically())
            {
                SnapFinalOffset();
                SetScrollScope(false);
                return;
            }
            StartInertia(Math.Clamp(velocity, -MaxFlingSpeedDpPerSec, MaxFlingSpeedDpPerSec));
        }

        private bool IsFromNestedScrollViewer(Visual? source)
        {
            var current = source;
            while (current is not null && !ReferenceEquals(current, scroll))
            {
                if (current is ScrollViewer) return true;
                current = current.GetVisualParent();
            }
            return false;
        }

        private double ComputeReleaseVelocity(long releaseTimestamp)
        {
            if (sampleCount == 0) return 0;

            var newestIndex = (sampleHead - 1 + MaxSamples) % MaxSamples;
            var newest = samples[newestIndex];
            if (Stopwatch.GetElapsedTime(newest.Timestamp, releaseTimestamp).TotalMilliseconds > MaxIdleBeforeLiftMs)
                return 0;

            // Collect samples inside the trailing window (newest -> oldest).
            Span<(double AgeMs, double DeltaY)> recent = stackalloc (double, double)[MaxSamples];
            var count = 0;
            for (var i = 0; i < sampleCount; i++)
            {
                var idx = (newestIndex - i + MaxSamples) % MaxSamples;
                var entry = samples[idx];
                var ageMs = Stopwatch.GetElapsedTime(entry.Timestamp, newest.Timestamp).TotalMilliseconds;
                if (ageMs > SampleWindowMs) break;
                recent[count++] = (ageMs, entry.DeltaY);
            }
            if (count == 0) return 0;

            // Determine dominant drag direction from the final 45ms so an intentional direction
            // reversal before lift-off never launches inertia backwards.
            double signedSum = 0;
            for (var i = 0; i < count; i++)
            {
                if (recent[i].AgeMs > 45.0 && Math.Abs(signedSum) >= 1.5) break;
                signedSum += recent[i].DeltaY;
            }
            if (Math.Abs(signedSum) < 1.5) return 0;
            var direction = Math.Sign(signedSum);

            // Drop at most 1 trailing tiny lift-off reversal micro-jitter sample.
            var start = 0;
            if (start < count &&
                Math.Sign(recent[start].DeltaY) != direction &&
                Math.Abs(recent[start].DeltaY) < 2.5)
            {
                start++;
            }
            if (start >= count) return 0;

            // Accumulate consistent-direction drag span without quadratic polynomial overshoot.
            double rawDelta = 0;
            var oldestKeptAgeMs = recent[start].AgeMs;
            var newestKeptAgeMs = recent[start].AgeMs;
            for (var i = start; i < count; i++)
            {
                var delta = recent[i].DeltaY;
                if (Math.Sign(delta) != direction) break;
                oldestKeptAgeMs = recent[i].AgeMs;
                rawDelta += delta;
            }

            var spanSec = (oldestKeptAgeMs - newestKeptAgeMs) / 1000.0;
            if (spanSec < 0.008)
            {
                // Single or very brief burst: assume ~1 frame interval, capped conservatively.
                return Math.Clamp(rawDelta / 0.014, -MaxFlingSpeedDpPerSec * 0.5, MaxFlingSpeedDpPerSec * 0.5);
            }

            var avgSpeed = rawDelta / spanSec;
            // Emphasize recent samples without quadratic overshoot.
            var recentCutMs = Math.Min(35.0, oldestKeptAgeMs);
            double recentDelta = 0;
            var recentSpanMs = 0.0;
            for (var i = start; i < count; i++)
            {
                if (Math.Sign(recent[i].DeltaY) != direction) break;
                if (recent[i].AgeMs - newestKeptAgeMs > recentCutMs && i > start + 1) break;
                recentDelta += recent[i].DeltaY;
                recentSpanMs = recent[i].AgeMs - newestKeptAgeMs;
            }
            var recentSpeed = recentSpanMs >= 6.0 ? recentDelta / (recentSpanMs / 1000.0) : avgSpeed;
            if (spanSec >= 0.025 && Math.Abs(recentSpeed) > Math.Abs(avgSpeed) * 1.8)
                recentSpeed = Math.Sign(avgSpeed) * Math.Abs(avgSpeed) * 1.8;
            return avgSpeed * 0.45 + recentSpeed * 0.55;
        }

        private bool CanScrollVertically() => scroll.Extent.Height > scroll.Viewport.Height + 0.5;

        private void StartInertia(double initialVelocityY)
        {
            if (TopLevel.GetTopLevel(scroll) is not { } top)
            {
                SetScrollScope(false);
                return;
            }
            var gen = ++inertiaGeneration;
            inertiaRunning = true;
            velocityY = initialVelocityY;
            exactOffsetY = lastAppliedOffsetY = scroll.Offset.Y;
            hasLastFrameTime = false;
            SetScrollScope(true);
            top.RequestAnimationFrame(ts => StepInertia(top, gen, ts));
        }

        private void StepInertia(TopLevel top, int gen, TimeSpan frameTime)
        {
            if (gen != inertiaGeneration || !inertiaRunning || !scroll.IsAttachedToVisualTree())
            {
                StopInertia();
                return;
            }
            if (Math.Abs(scroll.Offset.Y - lastAppliedOffsetY) > 2.0)
            {
                // Offset was changed externally (e.g. scroll-to-top or data reset); do not fight it.
                StopInertia();
                return;
            }

            var maxY = Math.Max(0.0, scroll.Extent.Height - scroll.Viewport.Height);
            if (maxY <= 0.5)
            {
                StopInertia();
                return;
            }

            double dt;
            if (!hasLastFrameTime)
            {
                hasLastFrameTime = true;
                lastFrameTime = frameTime;
                dt = 1.0 / 120.0;
            }
            else
            {
                dt = (frameTime - lastFrameTime).TotalSeconds;
                lastFrameTime = frameTime;
                if (!double.IsFinite(dt) || dt <= 0.0)
                {
                    top.RequestAnimationFrame(ts => StepInertia(top, gen, ts));
                    return;
                }
                dt = Math.Clamp(dt, 0.002, 0.100);
            }

            var direction = Math.Sign(velocityY);
            var speed = Math.Abs(velocityY);
            // Exact analytical integration of dv/dt = -k*v - f over dt (wall-clock accurate at any FPS).
            var decay = Math.Exp(-ViscousDrag * dt);
            var fOverK = CoulombFrictionDpPerSec2 / ViscousDrag;
            var nextSpeed = (speed + fOverK) * decay - fOverK;
            if (nextSpeed <= StopSpeedDpPerSec)
            {
                // Advance the exact final short stopping distance smoothly to a crisp rest.
                var tToZero = Math.Log((speed + fOverK) / fOverK) / ViscousDrag;
                var tRem = Math.Min(dt, tToZero);
                var remDecay = Math.Exp(-ViscousDrag * tRem);
                var remainingDist = Math.Max(0.0, ((speed + fOverK) * (1.0 - remDecay) / ViscousDrag) - fOverK * tRem);
                var finalY = Math.Clamp(exactOffsetY + direction * remainingDist, 0.0, maxY);
                ApplyOffset(finalY, snap: true);
                StopInertia();
                return;
            }

            var stepDist = Math.Max(0.0, ((speed + fOverK) * (1.0 - decay) / ViscousDrag) - fOverK * dt);
            var nextY = exactOffsetY + direction * stepDist;
            if (nextY <= 0.0 || nextY >= maxY)
            {
                ApplyOffset(Math.Clamp(nextY, 0.0, maxY), snap: true);
                StopInertia();
                return;
            }

            exactOffsetY = nextY;
            velocityY = direction * nextSpeed;
            ApplyOffset(nextY, snap: false);
            top.RequestAnimationFrame(ts => StepInertia(top, gen, ts));
        }

        private void ApplyOffset(double y, bool snap)
        {
            if (snap) y = SnapToDevicePixel(y);
            lastAppliedOffsetY = y;
            var current = scroll.Offset;
            if (Math.Abs(current.Y - y) < 1e-4) return;
            scroll.SetCurrentValue(ScrollViewer.OffsetProperty, new Vector(current.X, y));
        }

        private void SnapFinalOffset()
        {
            var current = scroll.Offset;
            var maxY = Math.Max(0.0, scroll.Extent.Height - scroll.Viewport.Height);
            var snapped = Math.Clamp(SnapToDevicePixel(current.Y), 0.0, maxY);
            if (Math.Abs(current.Y - snapped) >= 1e-4)
                scroll.SetCurrentValue(ScrollViewer.OffsetProperty, new Vector(current.X, snapped));
        }

        private double SnapToDevicePixel(double value)
        {
            var scale = TopLevel.GetTopLevel(scroll)?.RenderScaling ?? 1.0;
            if (scale <= 0 || !double.IsFinite(scale)) return value;
            return Math.Round(value * scale) / scale;
        }

        private void StopInertia()
        {
            inertiaGeneration++;
            inertiaRunning = false;
            velocityY = 0;
            hasLastFrameTime = false;
            SetScrollScope(false);
        }

        private void SetScrollScope(bool active)
        {
            if (scrollScopeActive == active) return;
            scrollScopeActive = active;
            if (active) FrostedGlassBackdrop.BeginScrollActivity();
            else FrostedGlassBackdrop.EndScrollActivity();
        }
    }
}
