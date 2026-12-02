using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

/// <summary>Paints the thumb on device pixels while leaving the native track and drag target intact.</summary>
public sealed class DesktopScrollThumbFill : Border
{
    private Matrix paintTransform = Matrix.Identity;

    public DesktopScrollThumbFill()
    {
        IsHitTestVisible = false;
        RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative);
        LayoutUpdated += (_, _) => SnapToDevicePixels();
    }

    private void SnapToDevicePixels()
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0 || TopLevel.GetTopLevel(this) is not { } window
            || this.GetVisualParent()?.TranslatePoint(Bounds.Position, window) is not { } origin) return;

        var scale = window.RenderScaling;
        double Snap(double value) => Math.Round(value * scale) / scale;
        var left = Snap(origin.X);
        var top = Snap(origin.Y);
        var width = Snap(origin.X + Bounds.Width) - left;
        var height = Snap(origin.Y + Bounds.Height) - top;
        var transform = Matrix.CreateScale(width / Bounds.Width, height / Bounds.Height)
            * Matrix.CreateTranslation(left - origin.X, top - origin.Y);
        if (transform == paintTransform) return;
        paintTransform = transform;
        RenderTransform = new MatrixTransform(transform);
    }
}
