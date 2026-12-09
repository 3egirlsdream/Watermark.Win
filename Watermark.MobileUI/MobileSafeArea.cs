using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;

namespace Watermark.MobileUI;

/// <summary>Device-provided logical insets have no fixed phone-model maximum.</summary>
public static class MobileSafeArea
{
    public static double NormalizeInset(double value) => double.IsFinite(value) ? Math.Max(0, value) : 0;
    public static Thickness Normalize(Thickness value) => new(NormalizeInset(value.Left), NormalizeInset(value.Top),
        NormalizeInset(value.Right), NormalizeInset(value.Bottom));

    public static IDisposable? Subscribe(TopLevel? topLevel, Action<Thickness> apply)
    {
        if (topLevel?.InsetsManager is not { } insets) return null;
        return Subscribe(
            insets,
            () => topLevel.RenderScaling,
            handler => topLevel.ScalingChanged += handler,
            handler => topLevel.ScalingChanged -= handler,
            handler => topLevel.LayoutUpdated += handler,
            handler => topLevel.LayoutUpdated -= handler,
            apply);
    }

    public static IDisposable Subscribe(
        IInsetsManager insets,
        Func<double> getScaling,
        Action<EventHandler> subscribeScalingChanged,
        Action<EventHandler> unsubscribeScalingChanged,
        Action<EventHandler> subscribeLayoutUpdated,
        Action<EventHandler> unsubscribeLayoutUpdated,
        Action<Thickness> apply)
    {
        ArgumentNullException.ThrowIfNull(insets);
        ArgumentNullException.ThrowIfNull(getScaling);
        ArgumentNullException.ThrowIfNull(subscribeScalingChanged);
        ArgumentNullException.ThrowIfNull(unsubscribeScalingChanged);
        ArgumentNullException.ThrowIfNull(subscribeLayoutUpdated);
        ArgumentNullException.ThrowIfNull(unsubscribeLayoutUpdated);
        ArgumentNullException.ThrowIfNull(apply);
        return new Subscription(insets, getScaling, subscribeScalingChanged, unsubscribeScalingChanged,
            subscribeLayoutUpdated, unsubscribeLayoutUpdated, apply);
    }

    private sealed class Subscription : IDisposable
    {
        private readonly IInsetsManager insets;
        private readonly Func<double> getScaling;
        private readonly Action<EventHandler> unsubscribeScalingChanged;
        private readonly Action<EventHandler> unsubscribeLayoutUpdated;
        private readonly Action<Thickness> apply;
        private double lastScaling;
        private Thickness lastApplied;
        private bool hasApplied, disposed;

        public Subscription(
            IInsetsManager insets,
            Func<double> getScaling,
            Action<EventHandler> subscribeScalingChanged,
            Action<EventHandler> unsubscribeScalingChanged,
            Action<EventHandler> subscribeLayoutUpdated,
            Action<EventHandler> unsubscribeLayoutUpdated,
            Action<Thickness> apply)
        {
            this.insets = insets;
            this.getScaling = getScaling;
            this.unsubscribeScalingChanged = unsubscribeScalingChanged;
            this.unsubscribeLayoutUpdated = unsubscribeLayoutUpdated;
            this.apply = apply;
            insets.DisplayEdgeToEdgePreference = true;
            insets.SafeAreaChanged += OnSafeAreaChanged;
            subscribeScalingChanged(OnScalingChanged);
            subscribeLayoutUpdated(OnLayoutUpdated);
            Sync(insets.SafeAreaPadding);
        }

        private void OnSafeAreaChanged(object? sender, SafeAreaChangedArgs e) => Sync(e.SafeAreaPadding);

        private void OnScalingChanged(object? sender, EventArgs e)
        {
            if (disposed) return;
            // Avalonia 12.2 on Android initializes RenderScaling to 1 until SurfaceCreated/SurfaceChanged,
            // so initial SafeAreaPadding can be divided by 1 instead of DisplayMetrics.Density without
            // AndroidInsetsManager emitting another SafeAreaChanged after scaling updates.
            Sync(insets.SafeAreaPadding);
        }

        private void OnLayoutUpdated(object? sender, EventArgs e)
        {
            if (disposed || getScaling() == lastScaling) return;
            Sync(insets.SafeAreaPadding);
        }

        private void Sync(Thickness raw)
        {
            if (disposed) return;
            lastScaling = getScaling();
            var normalized = Normalize(raw);
            if (hasApplied && normalized == lastApplied) return;
            hasApplied = true;
            lastApplied = normalized;
            apply(normalized);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            insets.SafeAreaChanged -= OnSafeAreaChanged;
            unsubscribeScalingChanged(OnScalingChanged);
            unsubscribeLayoutUpdated(OnLayoutUpdated);
        }
    }
}
