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

    private static readonly Pen Halo = new(Brushes.White, 3);
    private static readonly Pen Outline = new(new SolidColorBrush(Color.Parse("#101010")), 2);

    static DesktopAccountFocusOutline() => AffectsRender<DesktopAccountFocusOutline>(TargetCornerRadiusProperty, InsetProperty);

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

    public override void Render(DrawingContext context)
    {
        // The control's margin reserves room for the strokes within its drawing bounds.
        var ring = new Rect(Bounds.Size).Deflate(2 + Inset);
        var radius = Math.Max(2, TargetCornerRadius.TopLeft - Inset);
        context.DrawRectangle(null, Halo, ring.Inflate(.5), radius + .5, radius + .5);
        context.DrawRectangle(null, Outline, ring, radius, radius);
    }
}
