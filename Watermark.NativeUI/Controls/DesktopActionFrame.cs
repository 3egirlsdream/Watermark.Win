using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Watermark.Avalonia.Controls;

public sealed class DesktopActionFrame : Border
{
    public static readonly StyledProperty<BoxShadows> CssBoxShadowProperty =
        AvaloniaProperty.Register<DesktopActionFrame, BoxShadows>(nameof(CssBoxShadow));

    private TopLevel? windowsSurface;

    public BoxShadows CssBoxShadow
    {
        get => GetValue(CssBoxShadowProperty);
        set => SetValue(CssBoxShadowProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateSurface();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        SetSurface(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CssBoxShadowProperty) UpdateSurface();
    }

    private void UpdateSurface()
    {
        var root = CssBoxShadow.Count > 0 && OperatingSystem.IsWindows() ? TopLevel.GetTopLevel(this) : null;
        SetSurface(root?.TryGetPlatformHandle()?.HandleDescriptor == "HWND" ? root : null);
        UpdateShadow(null, EventArgs.Empty);
    }

    private void SetSurface(TopLevel? surface)
    {
        if (ReferenceEquals(surface, windowsSurface)) return;
        if (windowsSurface is not null) windowsSurface.ScalingChanged -= UpdateShadow;
        windowsSurface = surface;
        if (windowsSurface is not null) windowsSurface.ScalingChanged += UpdateShadow;
    }

    private void UpdateShadow(object? sender, EventArgs e)
    {
        var shadows = CssBoxShadow;
        if (windowsSurface is not { RenderScaling: var scale } || shadows.Count == 0)
        {
            BoxShadow = shadows;
            return;
        }

        var remaining = new BoxShadow[shadows.Count - 1];
        for (var index = 0; index < remaining.Length; index++)
            remaining[index] = ConvertShadow(shadows[index + 1], scale);
        BoxShadow = new BoxShadows(ConvertShadow(shadows[0], scale), remaining);
    }

    private static BoxShadow ConvertShadow(BoxShadow shadow, double scale)
    {
        // The Windows Skia backend translates the shadow after applying the device scale.
        shadow.OffsetX *= scale;
        shadow.OffsetY *= scale;
        // CSS uses half its blur radius as sigma. Skia's radius maps to .288675 * radius + .5.
        if (shadow.Blur > 0) shadow.Blur = Math.Max(.001, (shadow.Blur / 2 - .5) / .288675);
        return shadow;
    }
}
