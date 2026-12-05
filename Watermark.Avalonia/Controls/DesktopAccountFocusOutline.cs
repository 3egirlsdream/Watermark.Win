using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>Draws the browser-style account focus outline without changing content alignment.</summary>
public sealed class DesktopAccountFocusOutline : Control
{
    public static readonly StyledProperty<CornerRadius> TargetCornerRadiusProperty =
        AvaloniaProperty.Register<DesktopAccountFocusOutline, CornerRadius>(nameof(TargetCornerRadius));
    public static readonly StyledProperty<double> InsetProperty =
        AvaloniaProperty.Register<DesktopAccountFocusOutline, double>(nameof(Inset));
    public static readonly StyledProperty<bool> SnapToDevicePixelsProperty =
        AvaloniaProperty.Register<DesktopAccountFocusOutline, bool>(nameof(SnapToDevicePixels));

    private static readonly Pen Halo = new(Brushes.White, 3);
    private static readonly Pen Outline = new(new SolidColorBrush(Color.Parse("#101010")), 2);

    static DesktopAccountFocusOutline() => AffectsRender<DesktopAccountFocusOutline>(
        TargetCornerRadiusProperty, InsetProperty, SnapToDevicePixelsProperty);

    public CornerRadius TargetCornerRadius
    {
        get => GetValue(TargetCornerRadiusProperty);
        set => SetValue(TargetCornerRadiusProperty, value);
    }

    public double Inset
    {
        get => GetValue(InsetProperty);
        set => SetValue(InsetProperty, value);
    }

    public bool SnapToDevicePixels
    {
        get => GetValue(SnapToDevicePixelsProperty);
        set => SetValue(SnapToDevicePixelsProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        // The control's margin reserves room for the strokes within its drawing bounds.
        var ring = new Rect(Bounds.Size).Deflate(2 + Inset);
        if (SnapToDevicePixels && TopLevel.GetTopLevel(this) is { RenderScaling: var scale } window
            && this.TranslatePoint(default, window) is { } origin)
        {
            double Snap(double edge, double offset) => Math.Round((edge + offset) * scale) / scale - offset;
            ring = new Rect(new Point(Snap(ring.Left, origin.X), Snap(ring.Top, origin.Y)),
                new Point(Snap(ring.Right, origin.X), Snap(ring.Bottom, origin.Y)));
        }
        DrawRing(context, ring, Math.Max(2, TargetCornerRadius.TopLeft - Inset));
    }

    internal static void DrawRing(DrawingContext context, Rect ring, double radius)
    {
        context.DrawRectangle(null, Halo, ring.Inflate(.5), radius + .5, radius + .5);
        context.DrawRectangle(null, Outline, ring, radius, radius);
    }
}
