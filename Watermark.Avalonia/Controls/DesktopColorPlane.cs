using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

internal sealed class DesktopColorPlane : Control
{
    private static readonly IBrush Shade = new LinearGradientBrush
    {
        StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0), new GradientStop(Colors.Black, 1) }
    };
    private static readonly Pen Outline = new(Brushes.Black, 3);
    private static readonly Pen Highlight = new(Brushes.White, 1.5);
    private readonly LinearGradientBrush tint = new()
    {
        StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(1, 0, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Colors.Red, 1) }
    };
    private HsvColor hsv;
    private IPointer? pointer;
    public event Action<double, double>? UserSelected;

    public DesktopColorPlane()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public void Present(HsvColor value)
    {
        if (hsv == value) return;
        if (hsv.H != value.H) tint.GradientStops[1].Color = new HsvColor(1, value.H, 1, 1).ToRgb();
        hsv = value;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var rect = new Rect(Bounds.Size);
        context.DrawRectangle(tint, null, rect);
        context.DrawRectangle(Shade, null, rect);
        var center = new Point(hsv.S * rect.Width, (1 - hsv.V) * rect.Height);
        context.DrawEllipse(null, Outline, center, 5.5, 5.5);
        context.DrawEllipse(null, Highlight, center, 5.5, 5.5);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (pointer is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus(NavigationMethod.Pointer);
        pointer = e.Pointer;
        pointer.Capture(this);
        SelectAt(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (pointer != e.Pointer) return;
        SelectAt(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
        SelectAt(e.GetPosition(this));
        pointer = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (pointer == e.Pointer) pointer = null;
        base.OnPointerCaptureLost(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? .1 : .01;
        switch (e.Key)
        {
            case Key.Left: UserSelected?.Invoke(Math.Max(0, hsv.S - step), hsv.V); break;
            case Key.Right: UserSelected?.Invoke(Math.Min(1, hsv.S + step), hsv.V); break;
            case Key.Up: UserSelected?.Invoke(hsv.S, Math.Min(1, hsv.V + step)); break;
            case Key.Down: UserSelected?.Invoke(hsv.S, Math.Max(0, hsv.V - step)); break;
            default: return;
        }
        e.Handled = true;
    }

    private void SelectAt(Point point)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        UserSelected?.Invoke(Math.Clamp(point.X / Bounds.Width, 0, 1), 1 - Math.Clamp(point.Y / Bounds.Height, 0, 1));
    }
}
