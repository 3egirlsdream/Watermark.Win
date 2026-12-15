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
public sealed class ColorCurveEditor : Control, IDisposable
{
    private List<WMCurvePoint> points = WMCurvePoint.Identity();
    private List<WMCurvePoint>? gesture;
    private PhotoHistogramData? histogram;
    private int selected = -1;
    private string channel = "RGB";
    private IPointer? pointer;
    private bool disposed;
    public bool MobileStyle { get; init; }
    public bool DesktopInspectorStyle { get; init; }
    public void SetHistogram(PhotoHistogramData? data) { histogram = data; InvalidateVisual(); }
    public event Action<IReadOnlyList<WMCurvePoint>>? PointsChanged;
    internal event Action? MobileGestureStarted;
    internal event Action<bool>? MobileGestureEnded;
    internal void FinishMobileGesture() { if (MobileStyle) EndGesture(); }
    public IReadOnlyList<WMCurvePoint> Points => points.Select(p => new WMCurvePoint { X = p.X, Y = p.Y }).ToArray();
    public Rect PlotBounds => DesktopInspectorStyle
        ? new Rect((Bounds.Width - 320 * SvgScale) / 2 + 18 * SvgScale, (Bounds.Height - 240 * SvgScale) / 2 + 18 * SvgScale, 284 * SvgScale, 204 * SvgScale)
        : MobileStyle
            ? new Rect(18, 14, Math.Max(1, Bounds.Width - 36), Math.Max(1, Bounds.Height - 36))
            : new(18, 18, Math.Max(1, Bounds.Width - 36), Math.Max(1, Bounds.Height - 36));
    private double SvgScale=>Math.Max(.001,Math.Min(Bounds.Width/320,Bounds.Height/240));
    protected override Size MeasureOverride(Size availableSize)=>DesktopInspectorStyle?new Size(double.IsFinite(availableSize.Width)?availableSize.Width:320,Math.Max(214,(double.IsFinite(availableSize.Width)?availableSize.Width:320)*.75)):base.MeasureOverride(availableSize);

    public ColorCurveEditor()
    {
        Focusable = true; Height = 210; MinWidth = 140; ClipToBounds = true;
        AutomationProperties.SetName(this, "RGB 曲线编辑器");
        SetPoints(WMCurvePoint.Identity(), "RGB");
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ControlAutomationPeer(this);

    protected override void OnGotFocus(FocusChangedEventArgs e)
    { base.OnGotFocus(e); if (e.NavigationMethod != NavigationMethod.Tab) e.Handled = true; }

    public void SetPoints(IReadOnlyList<WMCurvePoint> value, string nextChannel)
    {
        var normalized = WMCurvePoint.Normalize(value);
        if (normalized.Count == 2 && normalized[0].X == 0 && normalized[0].Y == 0 && normalized[1].X == 1 && normalized[1].Y == 1)
            normalized = Enumerable.Range(0, 5).Select(i => new WMCurvePoint { X = i / 4f, Y = i / 4f }).ToList();
        if (channel != nextChannel || !points.Select(p => (p.X, p.Y)).SequenceEqual(normalized.Select(p => (p.X, p.Y))))
        { EndGesture(); selected = -1; }
        channel = nextChannel;
        points = normalized;
        AutomationProperties.SetName(this, channel + " 曲线编辑器");
        InvalidateVisual();
    }

    private Point Map(WMCurvePoint point) => new(PlotBounds.X + PlotBounds.Width * point.X, PlotBounds.Bottom - PlotBounds.Height * point.Y);

    public override void Render(DrawingContext context)
    {
        if(DesktopInspectorStyle){RenderDesktopInspector(context);return;}
        var plot = PlotBounds;
        var grid = new Pen(new SolidColorBrush(Color.Parse(MobileStyle ? "#21FFFFFF" : "#E1E5EC")), MobileStyle ? .8 : 1,
            MobileStyle ? new DashStyle([3d, 3d], 0) : null);
        context.DrawRectangle(MobileStyle ? new SolidColorBrush(Color.Parse("#1B2028")) : Brushes.White,
            MobileStyle ? new Pen(new SolidColorBrush(Color.Parse("#2D3542")), 1) : grid,
            new RoundedRect(MobileStyle ? Bounds.WithX(0).WithY(0) : plot, MobileStyle ? 12 : 8));
        if (MobileStyle && histogram is { LuminancePeak: > 0 } hist)
        {
            var bins = channel switch { "R" => hist.Red, "G" => hist.Green, "B" => hist.Blue, _ => hist.Luminance };
            var peak = channel == "RGB" ? hist.LuminancePeak : hist.Peak;
            var fill = new SolidColorBrush(Color.Parse(channel switch
            {
                "R" => "#28F87171", "G" => "#284ADE80", "B" => "#2860A5FA", _ => "#1CFFFFFF"
            }));
            var hGeo = new StreamGeometry();
            using (var hg = hGeo.Open())
            {
                hg.BeginFigure(new Point(plot.X, plot.Bottom), true);
                for (var i = 0; i < bins.Length; i++)
                {
                    var x = plot.X + plot.Width * i / (bins.Length - 1);
                    var y = plot.Bottom - plot.Height * 0.82 * Math.Sqrt((double)bins[i] / Math.Max(1, peak));
                    hg.LineTo(new Point(x, y));
                }
                hg.LineTo(new Point(plot.Right, plot.Bottom));
                hg.EndFigure(true);
            }
            context.DrawGeometry(fill, null, hGeo);
        }
        for (var i = 1; i < 4; i++)
        {
            context.DrawLine(grid, new Point(plot.X + plot.Width * i / 4, plot.Y), new Point(plot.X + plot.Width * i / 4, plot.Bottom));
            context.DrawLine(grid, new Point(plot.X, plot.Y + plot.Height * i / 4), new Point(plot.Right, plot.Y + plot.Height * i / 4));
        }
        if (MobileStyle)
        {
            context.DrawLine(grid, plot.TopLeft, plot.BottomLeft); context.DrawLine(grid, plot.TopRight, plot.BottomRight);
            context.DrawLine(grid, plot.TopLeft, plot.TopRight); context.DrawLine(grid, plot.BottomLeft, plot.BottomRight);
            var diag = new Pen(new SolidColorBrush(Color.Parse("#30FFFFFF")), 1, new DashStyle([3d, 3d], 0));
            context.DrawLine(diag, new Point(plot.X, plot.Bottom), new Point(plot.Right, plot.Y));
            var labels = new SolidColorBrush(Color.Parse("#8CFFFFFF"));
            FormattedText Text(string value) => new(value, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(StudioTheme.UiFont), 9.5, labels);
            var labelY = Math.Min(Bounds.Height - 13, plot.Bottom + 7);
            context.DrawText(Text("0"), new Point(plot.X + 10, labelY));
            context.DrawText(Text("255"), new Point(Math.Max(plot.X + 24, plot.Right - 22), labelY));
        }
        var brush = new SolidColorBrush(Color.Parse(MobileStyle && channel == "RGB" ? "#F7F7F7" : channel switch { "R" => "#F87171", "G" => "#4ADE80", "B" => "#60A5FA", _ => "#344054" }));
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
        context.DrawGeometry(null, new Pen(brush, MobileStyle ? 2.2 : 2, lineCap: PenLineCap.Round), path);
        for (var i = 0; i < points.Count; i++)
        {
            var isActive = i == selected;
            var radius = MobileStyle ? (isActive ? 8.5 : 6.5) : 6.0;
            context.DrawEllipse(
                MobileStyle ? (isActive ? new SolidColorBrush(Color.Parse("#F5B324")) : new SolidColorBrush(Color.Parse("#1B2028"))) : (isActive ? brush : Brushes.White),
                new Pen(MobileStyle ? (isActive ? Brushes.White : brush) : brush, MobileStyle ? 2.4 : 2),
                Map(points[i]), radius, radius);
        }
        if (MobileStyle && selected >= 0 && selected < points.Count)
        {
            var pt = points[selected];
            var readout = new FormattedText($"入 {pt.X * 255:0} · 出 {pt.Y * 255:0}",
                System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(StudioTheme.UiFont, weight: FontWeight.SemiBold), 10, Brushes.White);
            var pill = new Rect(plot.X + 4, plot.Y + 4, readout.Width + 12, readout.Height + 6);
            context.DrawRectangle(new SolidColorBrush(Color.Parse("#B80F172A")), null, new RoundedRect(pill, 6));
            context.DrawText(readout, new Point(pill.X + 6, pill.Y + 3));
        }
    }

    private void RenderDesktopInspector(DrawingContext context)
    {
        var scale=SvgScale;var plot=PlotBounds;var ox=(Bounds.Width-320*scale)/2;var oy=(Bounds.Height-240*scale)/2;
        context.DrawRectangle(new SolidColorBrush(Color.Parse("#1B2028")),new Pen(new SolidColorBrush(Color.Parse("#2D3542")),1),new RoundedRect(new Rect(Bounds.Size),8));

        if (histogram is { LuminancePeak: > 0 } hist)
        {
            var bins = channel switch { "R" => hist.Red, "G" => hist.Green, "B" => hist.Blue, _ => hist.Luminance };
            var peak = channel == "RGB" ? hist.LuminancePeak : hist.Peak;
            var fill = new SolidColorBrush(Color.Parse(channel switch { "R" => "#22F87171", "G" => "#224ADE80", "B" => "#2260A5FA", _ => "#16FFFFFF" }));
            var hGeo = new StreamGeometry();
            using (var hg = hGeo.Open())
            {
                hg.BeginFigure(new Point(plot.X, plot.Bottom), true);
                for (var i = 0; i < bins.Length; i++)
                {
                    var x = plot.X + plot.Width * i / (bins.Length - 1);
                    var y = plot.Bottom - plot.Height * 0.84 * Math.Sqrt((double)bins[i] / Math.Max(1, peak));
                    hg.LineTo(new Point(x, y));
                }
                hg.LineTo(new Point(plot.Right, plot.Bottom));
                hg.EndFigure(true);
            }
            context.DrawGeometry(fill, null, hGeo);
        }

        var grid=new Pen(new SolidColorBrush(Color.Parse("#18FFFFFF")),.8*scale);
        for(var i=0;i<=4;i++){context.DrawLine(grid,new Point(plot.X+plot.Width*i/4,plot.Y),new Point(plot.X+plot.Width*i/4,plot.Bottom));context.DrawLine(grid,new Point(plot.X,plot.Y+plot.Height*i/4),new Point(plot.Right,plot.Y+plot.Height*i/4));}
        var diag=new Pen(new SolidColorBrush(Color.Parse("#28FFFFFF")),1*scale,new DashStyle([3d,3d],0));
        context.DrawLine(diag,new Point(plot.X,plot.Bottom),new Point(plot.Right,plot.Y));

        var line=new SolidColorBrush(Color.Parse(channel switch{"R"=>"#F87171","G"=>"#4ADE80","B"=>"#60A5FA",_=>"#F8FAFC"}));
        var path=new StreamGeometry();using(var g=path.Open()){g.BeginFigure(Map(points[0]),false);for(var i=0;i<points.Count-1;i++){var prior=Map(points[Math.Max(0,i-1)]);var start=Map(points[i]);var end=Map(points[i+1]);var next=Map(points[Math.Min(points.Count-1,i+2)]);var min=Math.Min(start.Y,end.Y);var max=Math.Max(start.Y,end.Y);g.CubicBezierTo(new Point(Math.Clamp(start.X+(end.X-prior.X)/6,start.X,end.X),Math.Clamp(start.Y+(end.Y-prior.Y)/6,min,max)),new Point(Math.Clamp(end.X-(next.X-start.X)/6,start.X,end.X),Math.Clamp(end.Y-(next.Y-start.Y)/6,min,max)),end);}g.EndFigure(false);}
        context.DrawGeometry(null,new Pen(line,2*scale,lineCap:PenLineCap.Round),path);

        var darkFill=new SolidColorBrush(Color.Parse("#1B2028"));
        var activeFill=new SolidColorBrush(Color.Parse("#3B82F6"));
        for(var i=0;i<points.Count;i++)
        {
            var isActive=i==selected;
            var r=(isActive?5.2:4.5)*scale;
            context.DrawEllipse(isActive?activeFill:darkFill,new Pen(isActive?Brushes.White:line,(isActive?2.2:2)*scale),Map(points[i]),r,r);
        }
        var labels=new SolidColorBrush(Color.Parse("#70FFFFFF"));
        foreach(var(text,x,y)in new[]{("0",24d,235d),("255",292d,235d),("0",4d,208d),("255",2d,24d)}){var t=new FormattedText(text,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface(DesktopColorTypography.Family),8.5*scale,labels);context.DrawText(t,new Point(ox+x*scale,oy+(y-9)*scale));}
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e); if (disposed || !IsEffectivelyEnabled || pointer is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var position = e.GetPosition(this);
        var hit = points.Select((point, index) => (index, Distance: ((Vector)(Map(point) - position)).Length)).OrderBy(item => item.Distance).First();
        var hitRadius = 16d;
        if (MobileStyle)
        {
            var top = TopLevel.GetTopLevel(this); var origin = top is null ? null : this.TranslatePoint(new Point(), top);
            var unit = top is null ? null : this.TranslatePoint(new Point(1, 0), top);
            var scale = origin.HasValue && unit.HasValue ? ((Vector)(unit.Value - origin.Value)).Length : 1;
            hitRadius = 26 / Math.Max(.01, scale);
        }
        if (hit.Distance > hitRadius) return;
        selected = hit.index; gesture = Points.ToList(); pointer = e.Pointer; Focus(); e.Pointer.Capture(this);
        if (MobileStyle) e.PreventGestureRecognition();
        e.Handled = true; InvalidateVisual();
        if (MobileStyle) MobileGestureStarted?.Invoke();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    { base.OnPointerMoved(e); if (gesture is not null && ReferenceEquals(pointer, e.Pointer)) { Move(e.GetPosition(this)); e.Handled = true; } }
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    { base.OnPointerReleased(e); if (gesture is null || !ReferenceEquals(pointer, e.Pointer)) return; Move(e.GetPosition(this)); EndGesture(); e.Handled = true; }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    { base.OnPointerCaptureLost(e); if (ReferenceEquals(pointer, e.Pointer))
        {
            if (MobileStyle) EndGesture();
            else { pointer = null; gesture = null; }
        } }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (disposed || !IsEffectivelyEnabled) return;
        if (e.Key == Key.Escape && gesture is not null)
        {
            points = gesture;
            var mobileTransaction = MobileStyle && MobileGestureEnded is not null;
            EndGesture(cancelled: mobileTransaction);
            if (mobileTransaction) InvalidateVisual(); else Publish();
            e.Handled = true;
            return;
        }
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
        if (selected < 0 || selected >= points.Count) selected = points.Count / 2;
        var amount = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        Move(Map(points[selected]) + new Vector(e.Key == Key.Left ? -amount : e.Key == Key.Right ? amount : 0,
            e.Key == Key.Up ? -amount : e.Key == Key.Down ? amount : 0)); e.Handled = true;
    }

    private void Move(Point position)
    {
        if (selected < 0 || selected >= points.Count) return;
        var point = points[selected];
        var prior = (point.X, point.Y);
        var minimumX = selected == 0 ? 0 : points[selected - 1].X + .02;
        var maximumX = selected == points.Count - 1 ? 1 : points[selected + 1].X - .02;
        point.X = selected == 0 ? 0 : selected == points.Count - 1 ? 1
            : (float)Math.Clamp((position.X - PlotBounds.X) / PlotBounds.Width, Math.Min(minimumX, maximumX), maximumX);
        point.Y = (float)Math.Clamp(1 - (position.Y - PlotBounds.Y) / PlotBounds.Height,
            selected == 0 ? 0 : points[selected - 1].Y, selected == points.Count - 1 ? 1 : points[selected + 1].Y);
        if (prior != (point.X, point.Y)) Publish();
    }

    private void Publish()
    {
        InvalidateVisual();
        if (selected >= 0 && selected < points.Count) AutomationProperties.SetHelpText(this, $"节点 {selected + 1}：输入 {points[selected].X * 255:0}，输出 {points[selected].Y * 255:0}");
        PointsChanged?.Invoke(Points);
    }

    private void EndGesture(bool cancelled = false)
    {
        var owner = pointer;
        pointer = null;
        gesture = null;
        if (owner?.Captured == this) owner.Capture(null);
        if (MobileStyle && owner is not null) MobileGestureEnded?.Invoke(cancelled);
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    { base.OnPropertyChanged(change); if (change.Property == IsEffectivelyEnabledProperty && !IsEffectivelyEnabled) EndGesture(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { EndGesture(); base.OnDetachedFromVisualTree(e); }
    public void Dispose() { if (disposed) return; disposed = true; EndGesture(); PointsChanged = null; }
}
