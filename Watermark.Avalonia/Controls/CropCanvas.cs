using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>Interactive presentation only. WMCropPlanner supplies the exact export transform.</summary>
public sealed class CropCanvas : Control, IDisposable
{
    private Bitmap? source;
    private bool ownsSource;
    private string? sourceKey;
    private int sourceWidth = 1, sourceHeight = 1;
    private WMCropSettings settings = WMCropSettings.Identity;
    private WMCropSettings selectionFraming = WMCropSettings.Identity;
    private WMCropSettings? gesture;
    private IPointer? activePointer;
    private readonly Dictionary<int, (IPointer Pointer, Point Position)> touches = [];
    private Pinch? pinch;
    private bool disposed;
    private Point start;
    private Rect startRect;
    private Matrix gesturePlane;
    private Vector initialPan, pan;
    private string? handle;
    private double zoom = 1;
    public int SourceDecodeCount { get; private set; }
    public bool PosterAssetStyle { get; init; }
    public bool DesktopWorkspaceStyle { get; init; }
    private bool FitToSelection => PosterAssetStyle || DesktopWorkspaceStyle;
    public event Action<WMCropSettings>? SettingsChanged;
    public event Action? ApplyRequested;
    public event Action? CancelRequested;

    public CropCanvas()
    {
        Focusable = true; ClipToBounds = true;
        AutomationProperties.SetName(this, "图片裁切画布。拖动裁切框移动范围，拖动边缘和角点改变大小，拖动画布移动图片。");
    }

    public void SetSource(string? key, Stream? content, int width, int height)
    {
        if (!NeedsSource(key, width, height)) return;
        var next = content is null ? null : new Bitmap(content);
        if (next is not null) SourceDecodeCount++;
        ReplaceSource(key, next, true, width, height);
    }

    internal void PresentSharedSource(string key, Bitmap bitmap, int width, int height)
    {
        if (NeedsSource(key, width, height))
            ReplaceSource(key, bitmap, false, width, height);
    }

    private bool NeedsSource(string? key, int width, int height) =>
        !disposed && (key != sourceKey || width != sourceWidth || height != sourceHeight);

    private void ReplaceSource(string? key, Bitmap? next, bool ownsNext, int width, int height)
    {
        if (ownsSource) source?.Dispose();
        source = next;
        ownsSource = ownsNext;
        sourceKey = key;
        sourceWidth = Math.Max(1, width); sourceHeight = Math.Max(1, height);
        FitView();
    }

    public void SetSettings(WMCropSettings value)
    {
        if (disposed) return;
        var normalized = WMCropPlanner.Normalize(value, sourceWidth, sourceHeight);
        if (settings == normalized) return;
        CancelPointers();
        if (FitToSelection)
        {
            settings = normalized;
            FitView();
            return;
        }
        if (settings.QuarterTurns != normalized.QuarterTurns) FitView();
        settings = normalized; InvalidateVisual();
    }

    public void FitView()
    {
        CancelPointers(); zoom = 1; pan = default;
        if (FitToSelection) selectionFraming = settings;
        InvalidateVisual();
    }

    private (WMCropTransformPlan Plan, Matrix Source, Matrix Plane, Rect Selection) Layout()
    {
        var plan = WMCropPlanner.CreatePlan(settings, sourceWidth, sourceHeight);
        var pw = plan.PlaneWidth; var ph = plan.PlaneHeight;
        var angle = settings.StraightenDegrees * Math.PI / 180;
        var rotation = Matrix.CreateTranslation(-pw / 2d, -ph / 2d) * Matrix.CreateRotation(angle)
            * Matrix.CreateTranslation(pw / 2d, ph / 2d);
        var boundWidth = Math.Abs(Math.Cos(angle)) * pw + Math.Abs(Math.Sin(angle)) * ph;
        var boundHeight = Math.Abs(Math.Sin(angle)) * pw + Math.Abs(Math.Cos(angle)) * ph;
        var focus = new Point(pw / 2d, ph / 2d);
        var insetX = 40d;
        var insetY = 40d;
        if (FitToSelection)
        {
            // Match the original cropper's selection framing. Hold this framing
            // during direct gestures so resizing does not move the handle under the pointer.
            boundWidth = Math.Max(1, selectionFraming.VisibleWidth * pw);
            boundHeight = Math.Max(1, selectionFraming.VisibleHeight * ph);
            focus = new Point(selectionFraming.CenterX * pw, selectionFraming.CenterY * ph).Transform(rotation);
            insetX = Math.Clamp(Bounds.Width * .08, 22, 48);
            insetY = Math.Clamp(Bounds.Height * .08, 24, 50);
        }
        var scale = Math.Max(.001, Math.Min(Math.Max(1, Bounds.Width - insetX * 2) / boundWidth,
            Math.Max(1, Bounds.Height - insetY * 2) / boundHeight)) * zoom;
        var view = Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(
            Bounds.Width / 2 - focus.X * scale + pan.X, Bounds.Height / 2 - focus.Y * scale + pan.Y);
        var plane = rotation * view;
        var center = new Point(settings.CenterX * pw, settings.CenterY * ph).Transform(rotation);
        var cropWidth = settings.VisibleWidth * pw; var cropHeight = settings.VisibleHeight * ph;
        var t = plan.SourceToOutput;
        // Undo only output rounding and translation to display the full image around the crop.
        // The linear transform itself comes from the same plan used by JPEG/PNG16/TIFF16.
        var image = new Matrix(t.ScaleX, t.SkewY, t.SkewX, t.ScaleY, t.TransX, t.TransY)
            * Matrix.CreateScale(cropWidth / plan.OutputWidth, cropHeight / plan.OutputHeight)
            * Matrix.CreateTranslation(center.X - cropWidth / 2, center.Y - cropHeight / 2) * view;
        center = center.Transform(view);
        return (plan, image, plane, new Rect(center.X - cropWidth * scale / 2,
            center.Y - cropHeight * scale / 2, cropWidth * scale, cropHeight * scale));
    }

    public Rect SelectionBounds => Layout().Selection;

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(new SolidColorBrush(Color.Parse(PosterAssetStyle ? "#EEF1F5" : "#080D14")), new Rect(Bounds.Size));
        if (source is null) return;
        var layout = Layout();
        using (context.PushTransform(layout.Source)) context.DrawImage(source, new Rect(0, 0, sourceWidth, sourceHeight));
        var rect = layout.Selection;
        var shade = new SolidColorBrush(Color.FromArgb(184, 2, 7, 13));
        var all = new Rect(Bounds.Size);
        using (context.PushClip(all))
        {
            context.DrawGeometry(shade, null, new GeometryGroup
            {
                FillRule = FillRule.EvenOdd, Children = { new RectangleGeometry(all), new RectangleGeometry(rect) }
            });
            context.DrawRectangle(null, new Pen(Brushes.White, 1), DesktopWorkspaceStyle ? rect.Inflate(.5) : rect);
            var grid = new Pen(new SolidColorBrush(Color.FromArgb(209, 255, 255, 255)), 1);
            for (var i = 1; i <= 2; i++)
            {
                context.DrawLine(grid, new Point(rect.X + rect.Width * i / 3, rect.Y), new Point(rect.X + rect.Width * i / 3, rect.Bottom));
                context.DrawLine(grid, new Point(rect.X, rect.Y + rect.Height * i / 3), new Point(rect.Right, rect.Y + rect.Height * i / 3));
            }
            if (DesktopWorkspaceStyle)
            {
                DrawDesktopHandles(context, rect);
                return;
            }
            var handlePen = new Pen(Brushes.White, PosterAssetStyle ? 6 : 3, lineCap: PosterAssetStyle ? PenLineCap.Round : PenLineCap.Flat);
            var corner = PosterAssetStyle ? 26 : 22;
            var edge = PosterAssetStyle ? 12 : 10;
            foreach (var (name, point) in Handles(rect))
            {
                if (name.Length == 2)
                {
                    context.DrawLine(handlePen, point, point + new Vector(name.Contains('w') ? corner : -corner, 0));
                    context.DrawLine(handlePen, point, point + new Vector(0, name.Contains('n') ? corner : -corner));
                }
                else if (name is "n" or "s") context.DrawLine(handlePen, point - new Vector(edge, 0), point + new Vector(edge, 0));
                else context.DrawLine(handlePen, point - new Vector(0, edge), point + new Vector(0, edge));
            }
        }
    }

    private static IEnumerable<(string Name, Point Point)> Handles(Rect rect) =>
    [ ("nw", rect.TopLeft), ("ne", rect.TopRight), ("sw", rect.BottomLeft), ("se", rect.BottomRight),
      ("w", new Point(rect.Left, rect.Center.Y)), ("e", new Point(rect.Right, rect.Center.Y)),
      ("n", new Point(rect.Center.X, rect.Top)), ("s", new Point(rect.Center.X, rect.Bottom)) ];

    private static void DrawDesktopHandles(DrawingContext context, Rect rect)
    {
        foreach (var (name, point) in Handles(rect))
        {
            if (name.Length == 2)
            {
                var x = name.Contains('w') ? point.X - 4 : point.X - 28;
                var y = name.Contains('n') ? point.Y - 4 : point.Y - 28;
                var horizontalY = name.Contains('n') ? point.Y - 4 : point.Y;
                var verticalX = name.Contains('w') ? point.X - 4 : point.X;
                context.DrawRectangle(Brushes.White, null, new Rect(x, horizontalY, 32, 4), 2, 2);
                context.DrawRectangle(Brushes.White, null, new Rect(verticalX, y, 4, 32), 2, 2);
            }
            else
            {
                var grip = name is "n" or "s" ? new Rect(point.X - 15, point.Y - 3, 30, 6)
                    : new Rect(point.X - 3, point.Y - 15, 6, 30);
                context.DrawRectangle(Brushes.White, null, grip, 3, 3);
            }
        }
    }

    private string HitHandle(Rect selection, Point position, PointerType pointerType)
    {
        foreach (var (name, anchor) in Handles(selection).OrderBy(item => ((Vector)(item.Point - position)).SquaredLength))
        {
            var delta = (Vector)(position - anchor);
            if (!DesktopWorkspaceStyle)
            {
                if (delta.Length <= (pointerType == PointerType.Touch ? 22 : 13)) return name;
                break;
            }
            if (name.Length == 2 && Math.Abs(delta.X) <= 22 && Math.Abs(delta.Y) <= 22) return name;
            if (name is "n" or "s" && Math.Abs(delta.Y) <= 22 && position.X >= selection.Left && position.X <= selection.Right) return name;
            if (name is "w" or "e" && Math.Abs(delta.X) <= 22 && position.Y >= selection.Top && position.Y <= selection.Bottom) return name;
        }
        return selection.Contains(position) ? "move" : "pan";
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (disposed || !IsEffectivelyEnabled || source is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Pointer.Type == PointerType.Touch)
        {
            e.PreventGestureRecognition(); e.Handled = true;
            if (touches.ContainsKey(e.Pointer.Id) || touches.Count >= 2 || activePointer is { Type: not PointerType.Touch }) return;
            touches[e.Pointer.Id] = (e.Pointer, e.GetPosition(this));
            e.Pointer.Capture(this);
            if (touches.Count == 2)
            {
                var points = touches.Values.Select(item => item.Position).ToArray();
                pinch = new(settings, zoom, pan, Layout().Selection.Center,
                    Midpoint(points[0], points[1]), Math.Max(1, ((Vector)(points[1] - points[0])).Length));
                gesture = null; activePointer = null; return;
            }
        }
        else if (activePointer is not null || touches.Count > 0) return;
        if (DesktopWorkspaceStyle && e.ClickCount == 2 && e.Pointer.Type != PointerType.Touch)
        {
            Focus();
            Publish(settings with { CenterX = .5, CenterY = .5, VisibleWidth = 1, VisibleHeight = 1 });
            FitView();
            e.Handled = true;
            return;
        }
        Focus(); StartGesture(e.Pointer, e.GetPosition(this));
        e.Pointer.Capture(this); e.PreventGestureRecognition(); e.Handled = true;
    }

    private void StartGesture(IPointer pointer, Point position, bool forcePan = false)
    {
        var layout = Layout(); start = position; startRect = layout.Selection;
        handle = forcePan ? "pan" : HitHandle(startRect, start, pointer.Type);
        gesture = settings; gesturePlane = layout.Plane; initialPan = pan;
        activePointer = pointer;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (disposed || !IsEffectivelyEnabled || source is null) return;
        var position = e.GetPosition(this);
        if (touches.TryGetValue(e.Pointer.Id, out var touch))
        {
            touches[e.Pointer.Id] = (touch.Pointer, position);
            if (pinch is not null) { UpdatePinch(); e.Handled = true; return; }
        }
        if (gesture is null)
        {
            if (e.Pointer.Type == PointerType.Touch) return;
            var hit = HitHandle(Layout().Selection, position, e.Pointer.Type);
            Cursor = new Cursor(hit switch { "nw" or "se" => StandardCursorType.TopLeftCorner,
                "ne" or "sw" => StandardCursorType.TopRightCorner, "w" or "e" => StandardCursorType.SizeWestEast,
                "n" or "s" => StandardCursorType.SizeNorthSouth, "move" => StandardCursorType.SizeAll, _ => StandardCursorType.Hand });
            return;
        }
        if (activePointer != e.Pointer) return;
        var delta = (Vector)(position - start);
        var planeDelta = (Vector)(position.Transform(gesturePlane.Invert()) - start.Transform(gesturePlane.Invert()));
        var pw = gesture.QuarterTurns % 2 == 0 ? sourceWidth : sourceHeight;
        var ph = gesture.QuarterTurns % 2 == 0 ? sourceHeight : sourceWidth;
        if (handle is "move" or "pan")
        {
            var sign = handle == "pan" ? -1 : 1;
            var next = WMCropPlanner.Normalize(gesture with { CenterX = gesture.CenterX + sign * planeDelta.X / pw,
                CenterY = gesture.CenterY + sign * planeDelta.Y / ph }, sourceWidth, sourceHeight);
            if (handle == "pan")
            {
                var before = new Point(gesture.CenterX * pw, gesture.CenterY * ph).Transform(gesturePlane);
                var after = new Point(next.CenterX * pw, next.CenterY * ph).Transform(gesturePlane);
                pan = initialPan + (Vector)(before - after);
            }
            Publish(next);
        }
        else
        {
            var west = handle!.Contains('w'); var east = handle.Contains('e');
            var north = handle.Contains('n'); var south = handle.Contains('s');
            var width = Math.Max(16, startRect.Width + (west ? -delta.X : east ? delta.X : 0));
            var height = Math.Max(16, startRect.Height + (north ? -delta.Y : south ? delta.Y : 0));
            if (gesture.AspectPreset != WMCropAspectPreset.Free)
            {
                var ratio = startRect.Width / startRect.Height;
                if ((!west && !east) || (north || south) && Math.Abs(delta.Y / startRect.Height) > Math.Abs(delta.X / startRect.Width)) width = height * ratio;
                else height = width / ratio;
            }
            var x = west ? startRect.Right - width : east ? startRect.Left : startRect.Center.X - width / 2;
            var y = north ? startRect.Bottom - height : south ? startRect.Top : startRect.Center.Y - height / 2;
            var center = new Point(x + width / 2, y + height / 2).Transform(gesturePlane.Invert());
            Publish(gesture with { CenterX = center.X / pw, CenterY = center.Y / ph,
                VisibleWidth = gesture.VisibleWidth * width / startRect.Width, VisibleHeight = gesture.VisibleHeight * height / startRect.Height });
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (activePointer != e.Pointer && !touches.ContainsKey(e.Pointer.Id)) return;
        ReleasePointer(e.Pointer);
        if (ReferenceEquals(e.Pointer.Captured, this)) e.Pointer.Capture(null);
        e.Handled = true;
    }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    { base.OnPointerCaptureLost(e); ReleasePointer(e.Pointer); }

    private void ReleasePointer(IPointer pointer)
    {
        var removed = touches.Remove(pointer.Id);
        if (activePointer == pointer) { gesture = null; activePointer = null; }
        if (!removed) return;
        pinch = null;
        // Rebase the surviving finger. Lifting a finger never moves or resizes the crop.
        if (touches.Count == 1)
        { var remaining = touches.Values.Single(); StartGesture(remaining.Pointer, remaining.Position, true); }
    }
    private static Point Midpoint(Point first, Point second) => new((first.X + second.X) / 2, (first.Y + second.Y) / 2);
    private void UpdatePinch()
    {
        if (pinch is not { } initial || touches.Count != 2) return;
        var points = touches.Values.Select(item => item.Position).ToArray();
        var midpoint = Midpoint(points[0], points[1]);
        var nextZoom = Math.Clamp(initial.Zoom * Math.Max(1, ((Vector)(points[1] - points[0])).Length) / initial.Distance, .25, 12);
        var factor = nextZoom / initial.Zoom; zoom = nextZoom;
        var viewportCenter = new Point(Bounds.Width / 2, Bounds.Height / 2);
        pan = initial.Pan * factor + (Vector)(viewportCenter - initial.Midpoint) * (factor - 1) + (Vector)(midpoint - initial.Midpoint);
        var layout = Layout(); var center = initial.SelectionCenter.Transform(layout.Plane.Invert());
        Publish(initial.Settings with { VisibleWidth = initial.Settings.VisibleWidth / factor,
            VisibleHeight = initial.Settings.VisibleHeight / factor,
            CenterX = center.X / layout.Plan.PlaneWidth, CenterY = center.Y / layout.Plan.PlaneHeight });
        pan += (Vector)(initial.SelectionCenter - Layout().Selection.Center); InvalidateVisual();
    }
    private void CancelPointers()
    {
        var pointers = touches.Values.Select(item => item.Pointer).Append(activePointer).OfType<IPointer>().Distinct().ToArray();
        touches.Clear(); activePointer = null; gesture = null; pinch = null;
        foreach (var pointer in pointers) if (ReferenceEquals(pointer.Captured, this)) pointer.Capture(null);
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    { CancelPointers(); base.OnDetachedFromVisualTree(e); }
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        if (DesktopWorkspaceStyle) FitView(); else CancelPointers();
        base.OnSizeChanged(e);
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsEffectivelyEnabledProperty && !IsEffectivelyEnabled) CancelPointers();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e); if (disposed || source is null || touches.Count > 0) return;
        var old = Layout().Selection.Center;
        var nextZoom = Math.Clamp(zoom * Math.Pow(1.12, e.Delta.Y), .25, 12);
        var factor = nextZoom / zoom; zoom = nextZoom;
        Publish(settings with { VisibleWidth = settings.VisibleWidth / factor, VisibleHeight = settings.VisibleHeight / factor });
        pan += (Vector)(old - Layout().Selection.Center); InvalidateVisual(); e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e); if (disposed) return;
        if (e.Key == Key.Enter) ApplyRequested?.Invoke();
        else if (e.Key == Key.Escape) CancelRequested?.Invoke();
        else if (e.Key == Key.F) FitView();
        else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            var layout = Layout(); var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
            var delta = new Vector(e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0,
                e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0);
            var center = (layout.Selection.Center + delta).Transform(layout.Plane.Invert());
            Publish(settings with { CenterX = center.X / layout.Plan.PlaneWidth, CenterY = center.Y / layout.Plan.PlaneHeight });
        }
        else return;
        e.Handled = true;
    }

    private void Publish(WMCropSettings next)
    { settings = WMCropPlanner.Normalize(next, sourceWidth, sourceHeight); InvalidateVisual(); SettingsChanged?.Invoke(settings); }

    public void Dispose() { if (disposed) return; disposed = true; CancelPointers(); if (ownsSource) source?.Dispose(); source = null; sourceKey = null; }
    private sealed record Pinch(WMCropSettings Settings, double Zoom, Vector Pan, Point SelectionCenter, Point Midpoint, double Distance);
}
