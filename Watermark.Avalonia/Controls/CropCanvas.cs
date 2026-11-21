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
    private string? sourceKey;
    private int sourceWidth = 1, sourceHeight = 1;
    private WMCropSettings settings = WMCropSettings.Identity;
    private WMCropSettings? gesture;
    private Point start;
    private Rect startRect;
    private Matrix gesturePlane;
    private Vector initialPan, pan;
    private string? handle;
    private double zoom = 1;
    public int SourceDecodeCount { get; private set; }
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
        if (key == sourceKey && width == sourceWidth && height == sourceHeight) return;
        var next = content is null ? null : new Bitmap(content);
        if (next is not null) SourceDecodeCount++;
        source?.Dispose(); source = next; sourceKey = key;
        sourceWidth = Math.Max(1, width); sourceHeight = Math.Max(1, height);
        FitView();
    }

    public void SetSettings(WMCropSettings value)
    {
        var normalized = WMCropPlanner.Normalize(value, sourceWidth, sourceHeight);
        if (settings == normalized) return;
        if (settings.QuarterTurns != normalized.QuarterTurns) FitView();
        settings = normalized; InvalidateVisual();
    }

    public void FitView() { zoom = 1; pan = default; gesture = null; InvalidateVisual(); }

    private (WMCropTransformPlan Plan, Matrix Source, Matrix Plane, Rect Selection) Layout()
    {
        var plan = WMCropPlanner.CreatePlan(settings, sourceWidth, sourceHeight);
        var pw = plan.PlaneWidth; var ph = plan.PlaneHeight;
        var angle = settings.StraightenDegrees * Math.PI / 180;
        var rotation = Matrix.CreateTranslation(-pw / 2d, -ph / 2d) * Matrix.CreateRotation(angle)
            * Matrix.CreateTranslation(pw / 2d, ph / 2d);
        var boundWidth = Math.Abs(Math.Cos(angle)) * pw + Math.Abs(Math.Sin(angle)) * ph;
        var boundHeight = Math.Abs(Math.Sin(angle)) * pw + Math.Abs(Math.Cos(angle)) * ph;
        var scale = Math.Max(.001, Math.Min(Math.Max(1, Bounds.Width - 80) / boundWidth,
            Math.Max(1, Bounds.Height - 80) / boundHeight)) * zoom;
        var view = Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(
            Bounds.Width / 2 - pw * scale / 2 + pan.X, Bounds.Height / 2 - ph * scale / 2 + pan.Y);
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
        context.FillRectangle(new SolidColorBrush(Color.Parse("#080D14")), new Rect(Bounds.Size));
        if (source is null) return;
        var layout = Layout();
        using (context.PushTransform(layout.Source)) context.DrawImage(source, new Rect(0, 0, sourceWidth, sourceHeight));
        var rect = layout.Selection;
        var shade = new SolidColorBrush(Color.FromArgb(184, 2, 7, 13));
        var all = new Rect(Bounds.Size);
        using (context.PushClip(all))
        {
            context.FillRectangle(shade, new Rect(0, 0, all.Width, Math.Max(0, rect.Top)));
            context.FillRectangle(shade, new Rect(0, Math.Max(0, rect.Bottom), all.Width, Math.Max(0, all.Height - rect.Bottom)));
            context.FillRectangle(shade, new Rect(0, rect.Top, Math.Max(0, rect.Left), rect.Height));
            context.FillRectangle(shade, new Rect(Math.Max(0, rect.Right), rect.Top, Math.Max(0, all.Width - rect.Right), rect.Height));
            context.DrawRectangle(null, new Pen(Brushes.White, 1), rect);
            var grid = new Pen(new SolidColorBrush(Color.FromArgb(209, 255, 255, 255)), 1);
            for (var i = 1; i <= 2; i++)
            {
                context.DrawLine(grid, new Point(rect.X + rect.Width * i / 3, rect.Y), new Point(rect.X + rect.Width * i / 3, rect.Bottom));
                context.DrawLine(grid, new Point(rect.X, rect.Y + rect.Height * i / 3), new Point(rect.Right, rect.Y + rect.Height * i / 3));
            }
            var handlePen = new Pen(Brushes.White, 3);
            foreach (var (name, point) in Handles(rect))
            {
                if (name.Length == 2)
                {
                    context.DrawLine(handlePen, point, point + new Vector(name.Contains('w') ? 22 : -22, 0));
                    context.DrawLine(handlePen, point, point + new Vector(0, name.Contains('n') ? 22 : -22));
                }
                else if (name is "n" or "s") context.DrawLine(handlePen, point - new Vector(10, 0), point + new Vector(10, 0));
                else context.DrawLine(handlePen, point - new Vector(0, 10), point + new Vector(0, 10));
            }
        }
    }

    private static IEnumerable<(string Name, Point Point)> Handles(Rect rect) =>
    [ ("nw", rect.TopLeft), ("ne", rect.TopRight), ("sw", rect.BottomLeft), ("se", rect.BottomRight),
      ("w", new Point(rect.Left, rect.Center.Y)), ("e", new Point(rect.Right, rect.Center.Y)),
      ("n", new Point(rect.Center.X, rect.Top)), ("s", new Point(rect.Center.X, rect.Bottom)) ];

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (source is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus(); var layout = Layout(); start = e.GetPosition(this); startRect = layout.Selection;
        var nearest = Handles(startRect).OrderBy(item => ((Vector)(item.Point - start)).Length).First();
        handle = ((Vector)(nearest.Point - start)).Length <= 13 ? nearest.Name : startRect.Contains(start) ? "move" : "pan";
        gesture = settings; gesturePlane = layout.Plane; initialPan = pan;
        e.Pointer.Capture(this); e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        if (gesture is null)
        {
            var rect = Layout().Selection;
            var nearest = Handles(rect).OrderBy(item => ((Vector)(item.Point - position)).Length).First();
            var hit = ((Vector)(nearest.Point - position)).Length <= 13 ? nearest.Name : rect.Contains(position) ? "move" : "pan";
            Cursor = new Cursor(hit switch { "nw" or "se" => StandardCursorType.TopLeftCorner,
                "ne" or "sw" => StandardCursorType.TopRightCorner, "w" or "e" => StandardCursorType.SizeWestEast,
                "n" or "s" => StandardCursorType.SizeNorthSouth, "move" => StandardCursorType.SizeAll, _ => StandardCursorType.Hand });
            return;
        }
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
    { base.OnPointerReleased(e); gesture = null; e.Pointer.Capture(null); e.Handled = true; }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    { base.OnPointerCaptureLost(e); gesture = null; }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e); if (source is null) return;
        var old = Layout().Selection.Center;
        var nextZoom = Math.Clamp(zoom * Math.Pow(1.12, e.Delta.Y), .25, 12);
        var factor = nextZoom / zoom; zoom = nextZoom;
        Publish(settings with { VisibleWidth = settings.VisibleWidth / factor, VisibleHeight = settings.VisibleHeight / factor });
        pan += (Vector)(old - Layout().Selection.Center); InvalidateVisual(); e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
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

    public void Dispose() { source?.Dispose(); source = null; sourceKey = null; gesture = null; }
}
