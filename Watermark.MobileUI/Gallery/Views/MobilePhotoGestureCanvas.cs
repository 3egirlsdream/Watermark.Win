using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace Watermark.MobileUI.Gallery;

internal sealed class MobilePhotoGestureCanvas : Grid
{
    private readonly List<Control> layers = [];
    private readonly MatrixTransform sharedTransform = new();
    private readonly TranslateTransform swipeTransform = new();
    private readonly Dictionary<IPointer, Point> contacts = [];
    private readonly DispatcherTimer tapTimer = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private Point pressed, lastTap;
    private Vector pan;
    private bool dragged, pinched, swiping;
    private readonly bool studio;

    public double Zoom { get; private set; } = 1;
    public event Action<int>? Swipe;
    public event Action? TappedPhoto;

    internal event Action? HoldStarted;
    internal event Action? HoldEnded;

    public MobilePhotoGestureCanvas() : this(studio: false) { }

    internal MobilePhotoGestureCanvas(bool studio)
    {
        this.studio = studio;
        Background = Brushes.Transparent;
        ClipToBounds = true;
        tapTimer.Tick += (_, _) => { tapTimer.Stop(); TappedPhoto?.Invoke(); };
        SizeChanged += (_, _) => { ClampPan(); UpdateTransform(); };
    }

    public void AddLayer(Control layer, Control? clip = null)
    {
        layers.Add(layer);
        layer.RenderTransformOrigin = RelativePoint.TopLeft;
        layer.RenderTransform = sharedTransform;
        if (clip is Border border)
        {
            border.Child = layer;
            border.RenderTransform = swipeTransform;
            Children.Add(border);
        }
        else
        {
            var host = new Border { Child = layer, RenderTransform = swipeTransform };
            Children.Add(host);
        }
        UpdateTransform();
    }

    public void Reset()
    {
        Zoom = 1;
        pan = default;
        swiping = false;
        swipeTransform.Transitions = null;
        swipeTransform.X = 0;
        tapTimer.Stop();
        UpdateTransform();
    }

    public void AnimateSwipeIn(int direction)
    {
        if (MobileMotion.ReducedMotion || direction == 0)
        {
            swipeTransform.Transitions = null;
            swipeTransform.X = 0;
            return;
        }
        swipeTransform.Transitions = null;
        swipeTransform.X = direction > 0 ? 52 : -52;
        Dispatcher.UIThread.Post(() =>
        {
            swipeTransform.Transitions = MobileMotion.TranslateTransitions(MobileMotion.Standard);
            swipeTransform.X = 0;
        }, DispatcherPriority.Render);
    }

    public void Stop() => tapTimer.Stop();

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || contacts.Count >= 2) return;
        var point = e.GetPosition(this);
        if (contacts.Count == 0)
        {
            pressed = point;
            dragged = pinched = false;
        }
        else
        {
            pinched = true;
            tapTimer.Stop();
            HoldEnded?.Invoke();
        }
        contacts[e.Pointer] = point;
        e.Pointer.Capture(this);
        if (studio)
        {
            e.PreventGestureRecognition();
            if (contacts.Count == 1) HoldStarted?.Invoke();
        }
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!contacts.TryGetValue(e.Pointer, out var old)) return;
        var current = e.GetPosition(this);
        if (!dragged && ((Vector)(current - pressed)).Length > 8)
        {
            dragged = true;
            HoldEnded?.Invoke();
        }
        if (contacts.Count == 2)
        {
            var other = contacts.First(pair => pair.Key != e.Pointer).Value;
            var oldDistance = Math.Max(1, ((Vector)(old - other)).Length);
            var oldCenter = other + (old - other) / 2;
            var currentCenter = other + (current - other) / 2;
            ZoomAt(Zoom * ((Vector)(current - other)).Length / oldDistance, oldCenter, currentCenter);
        }
        else if (Zoom > 1 && (dragged || pinched))
        {
            pan += current - old;
            ClampPan();
            UpdateTransform();
        }
        else if (!studio && Zoom < 1.01 && dragged && contacts.Count == 1)
        {
            var dx = current.X - pressed.X;
            var dy = current.Y - pressed.Y;
            if (!swiping && Math.Abs(dx) > 12 && Math.Abs(dx) > Math.Abs(dy))
            {
                swiping = true;
                swipeTransform.Transitions = null;
            }
            if (swiping)
                swipeTransform.X = dx * 0.65;
        }
        contacts[e.Pointer] = current;
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!contacts.Remove(e.Pointer)) return;
        var remaining = contacts.Count;
        HoldEnded?.Invoke();
        e.Pointer.Capture(null);
        e.Handled = true;
        if (remaining > 0 || pinched) return;
        var point = e.GetPosition(this);
        var delta = point - pressed;
        var wasSwiping = swiping;
        swiping = false;
        if (Zoom < 1.01 && Math.Abs(delta.X) > 60 && Math.Abs(delta.Y) < Math.Abs(delta.X))
        {
            tapTimer.Stop();
            swipeTransform.Transitions = null;
            swipeTransform.X = 0;
            Swipe?.Invoke(delta.X < 0 ? 1 : -1);
        }
        else
        {
            if (wasSwiping)
            {
                swipeTransform.Transitions = MobileMotion.TranslateTransitions(MobileMotion.Fast);
                swipeTransform.X = 0;
            }
            if (!dragged && ((Vector)delta).Length <= 8)
            {
                if (tapTimer.IsEnabled && ((Vector)(point - lastTap)).Length < 40)
                {
                    tapTimer.Stop();
                    if (studio) Reset(); else ZoomAt(Zoom < 1.01 ? 2.5 : 1, point, point);
                }
                else
                {
                    if (tapTimer.IsEnabled) TappedPhoto?.Invoke();
                    lastTap = point;
                    tapTimer.Stop();
                    tapTimer.Start();
                }
            }
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (contacts.Remove(e.Pointer)) HoldEnded?.Invoke();
        if (swiping)
        {
            swiping = false;
            swipeTransform.Transitions = MobileMotion.TranslateTransitions(MobileMotion.Fast);
            swipeTransform.X = 0;
        }
    }

    private void ZoomAt(double value, Point oldFocus, Point newFocus)
    {
        var next = Math.Clamp(value, 1, 4);
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        pan = (newFocus - center) - ((oldFocus - center) - pan) * (next / Zoom);
        Zoom = next;
        ClampPan();
        UpdateTransform();
    }

    private void ClampPan()
    {
        var x = Bounds.Width * (Zoom - 1) / 2;
        var y = Bounds.Height * (Zoom - 1) / 2;
        pan = new(Math.Clamp(pan.X, -x, x), Math.Clamp(pan.Y, -y, y));
    }

    private void UpdateTransform()
    {
        var translation = Matrix.CreateTranslation(Bounds.Width * (1 - Zoom) / 2 + pan.X, Bounds.Height * (1 - Zoom) / 2 + pan.Y);
        sharedTransform.Matrix = Matrix.CreateScale(Zoom, Zoom) * translation;
    }
}
