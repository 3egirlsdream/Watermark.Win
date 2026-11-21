using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>Edits the same monotonic control points consumed by the shared OCIO pipeline.</summary>
public sealed class ColorCurveEditor : Control
{
    private List<WMCurvePoint> points = WMCurvePoint.Identity();
    private List<WMCurvePoint>? gesture;
    private int selected = -1;
    private string channel = "RGB";
    public event Action<IReadOnlyList<WMCurvePoint>>? PointsChanged;
    public IReadOnlyList<WMCurvePoint> Points => points.Select(p => new WMCurvePoint { X = p.X, Y = p.Y }).ToArray();
    public Rect PlotBounds => new(18, 18, Math.Max(1, Bounds.Width - 36), Math.Max(1, Bounds.Height - 36));

    public ColorCurveEditor()
    {
        Focusable = true; Height = 210; MinWidth = 140; ClipToBounds = true;
        AutomationProperties.SetName(this, "RGB 曲线编辑器");
        SetPoints(WMCurvePoint.Identity(), "RGB");
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ControlAutomationPeer(this);

    protected override void OnGotFocus(GotFocusEventArgs e)
    { base.OnGotFocus(e); if (e.NavigationMethod != NavigationMethod.Tab) e.Handled = true; }

    public void SetPoints(IReadOnlyList<WMCurvePoint> value, string nextChannel)
    {
        if (channel != nextChannel) { gesture = null; selected = -1; }
        channel = nextChannel;
        var normalized = WMCurvePoint.Normalize(value);
        if (normalized.Count == 2 && normalized[0].X == 0 && normalized[0].Y == 0 && normalized[1].X == 1 && normalized[1].Y == 1)
            normalized = Enumerable.Range(0, 5).Select(i => new WMCurvePoint { X = i / 4f, Y = i / 4f }).ToList();
        points = normalized;
        AutomationProperties.SetName(this, channel + " 曲线编辑器");
        InvalidateVisual();
    }

    private Point Map(WMCurvePoint point) => new(PlotBounds.X + PlotBounds.Width * point.X, PlotBounds.Bottom - PlotBounds.Height * point.Y);

    public override void Render(DrawingContext context)
    {
        var plot = PlotBounds;
        var grid = new Pen(new SolidColorBrush(Color.Parse("#E1E5EC")), 1);
        context.DrawRectangle(Brushes.White, grid, new RoundedRect(plot, 8));
        for (var i = 1; i < 4; i++)
        {
            context.DrawLine(grid, new Point(plot.X + plot.Width * i / 4, plot.Y), new Point(plot.X + plot.Width * i / 4, plot.Bottom));
            context.DrawLine(grid, new Point(plot.X, plot.Y + plot.Height * i / 4), new Point(plot.Right, plot.Y + plot.Height * i / 4));
        }
        var brush = new SolidColorBrush(Color.Parse(channel switch { "R" => "#EF5350", "G" => "#45A86A", "B" => "#4285E8", _ => "#344054" }));
        var path = new StreamGeometry();
        using (var geometry = path.Open())
        {
            geometry.BeginFigure(Map(points[0]), false);
            for (var i = 0; i < points.Count - 1; i++)
            {
                var prior = Map(points[Math.Max(0, i - 1)]); var start = Map(points[i]);
                var end = Map(points[i + 1]); var next = Map(points[Math.Min(points.Count - 1, i + 2)]);
                var minY = Math.Min(start.Y, end.Y); var maxY = Math.Max(start.Y, end.Y);
                var first = new Point(Math.Clamp(start.X + (end.X - prior.X) / 6, start.X, end.X), Math.Clamp(start.Y + (end.Y - prior.Y) / 6, minY, maxY));
                var second = new Point(Math.Clamp(end.X - (next.X - start.X) / 6, start.X, end.X), Math.Clamp(end.Y - (next.Y - start.Y) / 6, minY, maxY));
                geometry.CubicBezierTo(first, second, end);
            }
            geometry.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(brush, 2), path);
        for (var i = 0; i < points.Count; i++)
            context.DrawEllipse(i == selected ? brush : Brushes.White, new Pen(brush, 2), Map(points[i]), 6, 6);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e); if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var position = e.GetPosition(this);
        var hit = points.Select((point, index) => (index, Distance: ((Vector)(Map(point) - position)).Length)).OrderBy(item => item.Distance).First();
        if (hit.Distance > 16) return;
        selected = hit.index; gesture = Points.ToList(); Focus(); e.Pointer.Capture(this); e.Handled = true; InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    { base.OnPointerMoved(e); if (gesture is not null) { Move(e.GetPosition(this)); e.Handled = true; } }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    { base.OnPointerReleased(e); if (gesture is null) return; Move(e.GetPosition(this)); gesture = null; e.Pointer.Capture(null); e.Handled = true; }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    { base.OnPointerCaptureLost(e); gesture = null; }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && gesture is not null)
        { points = gesture; gesture = null; Publish(); e.Handled = true; return; }
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
        if (selected < 0) selected = points.Count / 2;
        var amount = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        Move(Map(points[selected]) + new Vector(e.Key == Key.Left ? -amount : e.Key == Key.Right ? amount : 0,
            e.Key == Key.Up ? -amount : e.Key == Key.Down ? amount : 0)); e.Handled = true;
    }

    private void Move(Point position)
    {
        if (selected < 0 || selected >= points.Count) return;
        var point = points[selected];
        var minimumX = selected == 0 ? 0 : points[selected - 1].X + .02;
        var maximumX = selected == points.Count - 1 ? 1 : points[selected + 1].X - .02;
        point.X = selected == 0 ? 0 : selected == points.Count - 1 ? 1
            : (float)Math.Clamp((position.X - PlotBounds.X) / PlotBounds.Width, Math.Min(minimumX, maximumX), maximumX);
        point.Y = (float)Math.Clamp(1 - (position.Y - PlotBounds.Y) / PlotBounds.Height,
            selected == 0 ? 0 : points[selected - 1].Y, selected == points.Count - 1 ? 1 : points[selected + 1].Y);
        Publish();
    }

    private void Publish()
    {
        InvalidateVisual();
        if (selected >= 0) AutomationProperties.SetHelpText(this, $"节点 {selected + 1}：输入 {points[selected].X * 255:0}，输出 {points[selected].Y * 255:0}");
        PointsChanged?.Invoke(Points);
    }
}
