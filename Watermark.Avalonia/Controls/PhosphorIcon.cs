using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Controls.Documents;
using Avalonia.VisualTree;
using Watermark.Razor.Components.Compatibility;

namespace Watermark.Avalonia.Controls;

public sealed class PhosphorIcon : Control
{
    private static readonly IBrush DefaultDisabledForeground = new SolidColorBrush(Color.Parse("#9AA6B5"));
    private readonly Geometry geometry;
    public IBrush? DisabledForeground { get; init; }
    static PhosphorIcon() => AffectsRender<PhosphorIcon>(TextElement.ForegroundProperty, IsEffectivelyEnabledProperty);
    public PhosphorIcon(string name) : this(name, "regular") { }
    public PhosphorIcon(string name, string weight)
    {
        geometry = Geometry.Parse(WmPhosphorIconPaths.Get(name, weight));
        Width = Height = 18;
        IsHitTestVisible = false;
    }

    public override void Render(DrawingContext context)
    {
        var brush = IsEffectivelyEnabled || this.GetVisualAncestors().OfType<Button>().FirstOrDefault()?.Classes.Contains("color-action") == true
            ? TextElement.GetForeground(this) : DisabledForeground ?? DefaultDisabledForeground;
        using (context.PushTransform(Matrix.CreateScale(Bounds.Width / 256, Bounds.Height / 256)))
            context.DrawGeometry(brush, null, geometry);
    }
}
