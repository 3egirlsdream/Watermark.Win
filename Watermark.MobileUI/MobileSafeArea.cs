using Avalonia;

namespace Watermark.MobileUI;

/// <summary>Device-provided logical insets have no fixed phone-model maximum.</summary>
public static class MobileSafeArea
{
    public static double NormalizeInset(double value) => double.IsFinite(value) ? Math.Max(0, value) : 0;
    public static Thickness Normalize(Thickness value) => new(NormalizeInset(value.Left), NormalizeInset(value.Top),
        NormalizeInset(value.Right), NormalizeInset(value.Bottom));
}
