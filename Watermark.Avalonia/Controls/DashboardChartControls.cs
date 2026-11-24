using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Watermark.Razor.Components.Dashboard;

namespace Watermark.Avalonia.Controls;

/// <summary>Native vectors using the same axis, point, bar and donut calculations as Razor.</summary>
public sealed class DashboardChartControls : Grid
{
    public DashboardPlot Plot { get; }
    public DashboardChartControls(DashboardChartType type, IReadOnlyList<string> labels, IReadOnlyList<DashboardChartSeries> series,
        string ariaLabel, string suffix = "", bool currency = false, bool narrow = false, bool desktopPresentation = false)
    {
        var metricFont = desktopPresentation ? AdminDashboardControls.DesktopMono : DashboardPlot.Mono;
        Plot = new DashboardPlot(type, labels, series, ariaLabel, suffix, currency, metricFont);
        if (!series.SelectMany(item => item.Values).Any(value => value > 0))
        {
            MinHeight = 220;
            var empty = new StackPanel { Spacing = 9, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(new PhosphorIcon("chart-line-up") { Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Center });
            empty.Children.Add(new TextBlock { Text = "当前范围暂无数据", FontSize = 12, Foreground = Brush("#999B96") });
            Children.Add(empty); AutomationProperties.SetName(this, ariaLabel + "，当前范围暂无数据"); return;
        }
        var legend = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var item in series.Where(item => type != DashboardChartType.Donut || item.Values.FirstOrDefault() > 0))
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions(type == DashboardChartType.Donut ? "7,*,Auto" : "7,Auto"), ColumnSpacing = 7,
                Margin = new Thickness(type == DashboardChartType.Donut ? 0 : 9, 4) };
            row.Children.Add(new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = Brush(item.Color), VerticalAlignment = VerticalAlignment.Center });
            var name = desktopPresentation ? new NativeCssTextBlock { FontFamily = AdminDashboardControls.DesktopSans, LineHeight = 18 } : new TextBlock();
            name.Text = item.Name; name.FontSize = 12; name.Foreground = Brush("#666963");
            name.TextTrimming = TextTrimming.CharacterEllipsis; name.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(name, 1); row.Children.Add(name);
            if (type == DashboardChartType.Donut)
            {
                row.HorizontalAlignment = HorizontalAlignment.Stretch; row.Margin = new Thickness(0, 5);
                var value = new TextBlock { Text = Plot.FormatValue(item.Values.FirstOrDefault()), FontSize = 12, FontFamily = metricFont, Foreground = Brush("#222A35"), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(value, 2); row.Children.Add(value);
            }
            legend.Children.Add(row);
        }
        if (type == DashboardChartType.Donut)
        {
            MinHeight = 220;
            ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "0.85*,*"); RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "*"); ColumnSpacing = 22;
            Plot.Width = Plot.Height = narrow ? 150 : 190; Plot.HorizontalAlignment = HorizontalAlignment.Center; Plot.VerticalAlignment = VerticalAlignment.Center; Children.Add(Plot);
            var list = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var row in legend.Children.ToArray()) { legend.Children.Remove(row); list.Children.Add(row); }
            if (narrow) Grid.SetRow(list, 1); else Grid.SetColumn(list, 1); Children.Add(list);
        }
        else
        {
            var axisTop = desktopPresentation ? 225 : -20;
            Plot.Height = 240; Children.Add(Plot);
            var axis = new Grid { Margin = new Thickness(0, axisTop, 0, 0) };
            var indexes = DashboardChartMath.LabelIndexes(labels.Count);
            for (var i = 0; i < indexes.Count; i++)
            {
                axis.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                var label = desktopPresentation ? new NativeCssTextBlock { LineHeight = 13.5 } : new TextBlock();
                label.Text = labels[indexes[i]]; label.FontSize = 9; label.FontFamily = metricFont; label.Foreground = Brush("#8B8C87");
                label.HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : i == indexes.Count - 1 ? HorizontalAlignment.Right : HorizontalAlignment.Center;
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                Grid.SetColumn(label, i); axis.Children.Add(label);
            }
            SizeChanged += (_, _) => axis.Margin = new Thickness(Bounds.Width * .06, axisTop, Bounds.Width * .032, 0);
            if (desktopPresentation)
            {
                Plot.VerticalAlignment = axis.VerticalAlignment = legend.VerticalAlignment = VerticalAlignment.Top;
                // The inline SVG adds 5px before the axis's -20px top margin.
                // Offset the legend's item margins to retain 2px above it and 8px between rows.
                legend.Margin = new Thickness(3, 236.5, 3, -4);
            }
            else
            {
                RowDefinitions = new RowDefinitions("240,Auto,Auto");
                Grid.SetRow(axis, 1); Grid.SetRow(legend, 2);
            }
            Children.Add(axis); Children.Add(legend);
        }
    }
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}

public sealed class DashboardPlot : Control
{
    public static readonly FontFamily Mono = new("SFMono-Regular,Consolas,Menlo,monospace");
    public DashboardChartType Type { get; }
    public IReadOnlyList<string> Labels { get; }
    public IReadOnlyList<DashboardChartSeries> Series { get; }
    private readonly string suffix;
    private readonly bool currency;
    private readonly FontFamily metricFont;
    private readonly List<(Func<Point, bool> Contains, string Text)> hits = [];
    private int selected = -1;
    public string? SelectedValue { get; private set; }
    public DashboardPlot(DashboardChartType type, IReadOnlyList<string> labels, IReadOnlyList<DashboardChartSeries> series, string name, string suffix, bool currency, FontFamily? metricFont = null)
    {
        Type = type; Labels = labels; Series = series; this.suffix = suffix; this.currency = currency;
        this.metricFont = metricFont ?? Mono; Focusable = true;
        AutomationProperties.SetName(this, name);
        PointerPressed += (_, args) =>
        {
            // Focus can scroll a partly visible plot into view; resolve the original tap before that movement.
            var point = args.GetPosition(this); var index = hits.FindIndex(hit => hit.Contains(point));
            Focus(NavigationMethod.Pointer); Select(index, true);
        };
        PointerMoved += (_, args) => Select(hits.FindIndex(hit => hit.Contains(args.GetPosition(this))), true);
        PointerExited += (_, _) => HideTip(); LostFocus += (_, _) => HideTip();
        KeyDown += (_, args) =>
        {
            if (hits.Count == 0) return;
            var index = args.Key switch { Key.Left or Key.Up => Math.Max(0, selected - 1), Key.Right or Key.Down => Math.Min(hits.Count - 1, selected + 1), Key.Home => 0, Key.End => hits.Count - 1, _ => -1 };
            if (args.Key == Key.Escape) { HideTip(); args.Handled = true; }
            else if (index >= 0) { Select(index, true); args.Handled = true; }
        };
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { HideTip(); base.OnDetachedFromVisualTree(e); }
    private void HideTip() { ToolTip.SetIsOpen(this, false); SelectedValue = null; }
    private void Select(int index, bool open)
    {
        if (index < 0 || index >= hits.Count) { HideTip(); return; }
        selected = index; SelectedValue = hits[index].Text; ToolTip.SetTip(this, SelectedValue); AutomationProperties.SetHelpText(this, SelectedValue);
        if (open) ToolTip.SetIsOpen(this, true);
    }
    public string FormatValue(double value) => currency ? $"¥{value:N2}" : $"{value:N0}{suffix}";
    public override void Render(DrawingContext context)
    {
        base.Render(context); hits.Clear();
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        if (Type == DashboardChartType.Donut) { Donut(context); return; }
        var maximum = DashboardChartMath.Maximum(Series); var sx = Bounds.Width / 740; var sy = Bounds.Height / 240;
        Point Map(double x, double y) => new(x * sx, y * sy);
        using (context.PushTransform(Matrix.CreateScale(sx, sy)))
        {
            var pen = new Pen(Brush("#1A222A35"), 1, new DashStyle([3, 6], 0));
            for (var i = 0; i <= 4; i++)
            {
                var y = DashboardChartMath.ChartTop + DashboardChartMath.ChartHeight * i / 4;
                context.DrawLine(pen, new(44, y), new(716, y));
                var text = Text(currency ? $"¥{maximum * (4 - i) / 4:0.##}" : $"{maximum * (4 - i) / 4:0.#}", 9, "#8B8C87");
                context.DrawText(text, new(36 - text.Width, y - text.Height / 2));
            }
            context.DrawLine(new Pen(Brush("#3D222A35"), 1), new(44, 18), new(44, 206));
        }
        for (var seriesIndex = 0; seriesIndex < Series.Count; seriesIndex++)
        {
            var series = Series[seriesIndex];
            if (Type == DashboardChartType.Line && series.Values.Length > 1)
            {
                var points = series.Values.Select((_, i) => { var p = DashboardChartMath.Point(series.Values, i, Math.Max(1, maximum)); return Map(p.X, p.Y); }).ToArray();
                var geometry = new StreamGeometry();
                using (var path = geometry.Open()) { path.BeginFigure(points[0], false); foreach (var point in points.Skip(1)) path.LineTo(point); path.EndFigure(false); }
                context.DrawGeometry(null, new Pen(Brush(series.Color), 2.75, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
            }
            for (var i = 0; i < series.Values.Length; i++)
            {
                var position = DashboardChartMath.Point(series.Values, i, maximum); var point = Map(position.X, position.Y);
                var label = i < Labels.Count ? Labels[i] : (i + 1).ToString(CultureInfo.CurrentCulture);
                var tip = $"{label} · {series.Name}：{FormatValue(series.Values[i])}";
                if (Type == DashboardChartType.Bar)
                {
                    var bar = DashboardChartMath.Bar(Series, seriesIndex, i, series.Values.Length, maximum);
                    var rect = new Rect(bar.X * sx, bar.Y * sy, bar.Width * sx, bar.Height * sy);
                    context.DrawRectangle(Brush(series.Color), null, rect, 2, 2); hits.Add((rect.Contains, tip));
                }
                else
                {
                    if (series.Values.Length <= 31) context.DrawEllipse(Brush(series.Color), new Pen(Brushes.White, 1.5), point, 3.2 * sx, 3.2 * sy);
                    var hit = new Rect(point - new Vector(7, 7), new Size(14, 14)); hits.Add((hit.Contains, tip));
                }
            }
        }
    }
    private void Donut(DrawingContext context)
    {
        var segments = DashboardChartMath.BuildDonutSegments(Series); var sx = Bounds.Width / 140; var sy = Bounds.Height / 140;
        using (context.PushTransform(Matrix.CreateScale(sx, sy)))
        {
            context.DrawEllipse(null, new Pen(Brush("#E8E7E2"), 18), new Point(70, 70), 48, 48);
            foreach (var segment in segments)
            {
                var start = -segment.DashOffset / DashboardChartMath.DonutCircumference * 2 * Math.PI;
                var angle = segment.DashLength / DashboardChartMath.DonutCircumference * 2 * Math.PI;
                Point At(double a) => new(70 + Math.Sin(a) * 48, 70 - Math.Cos(a) * 48);
                var geometry = new StreamGeometry();
                using (var path = geometry.Open())
                {
                    path.BeginFigure(At(start), false);
                    if (angle >= 2 * Math.PI - .00001) path.ArcTo(At(start + Math.PI), new Size(48, 48), 0, false, SweepDirection.Clockwise);
                    path.ArcTo(At(start + angle), new Size(48, 48), 0, angle > Math.PI && angle < 2 * Math.PI - .00001, SweepDirection.Clockwise); path.EndFigure(false);
                }
                context.DrawGeometry(null, new Pen(Brush(segment.Color), 18), geometry);
                hits.Add((point =>
                {
                    var x = point.X / sx - 70; var y = point.Y / sy - 70; var radius = Math.Sqrt(x * x + y * y);
                    var a = (Math.Atan2(x, -y) + 2 * Math.PI) % (2 * Math.PI);
                    return radius is >= 39 and <= 57 && a >= start && a <= start + angle;
                }, $"{segment.Name}：{FormatValue(segment.Value)}"));
            }
            var total = segments.Sum(item => item.Value);
            var compact = currency ? $"¥{total:N0}" : total switch { >= 1000000 => $"{total / 1000000:0.#}m", >= 10000 => $"{total / 10000:0.#}w", >= 1000 => $"{total / 1000:0.#}k", _ => $"{total:0}" };
            var value = Text(compact, 18, "#222A35", FontWeight.Bold); context.DrawText(value, new(70 - value.Width / 2, 66 - value.Height));
            var caption = Text("合计", 9, "#92938E"); context.DrawText(caption, new(70 - caption.Width / 2, 84 - caption.Height));
        }
    }
    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private FormattedText Text(string text, double size, string color, FontWeight? weight = null) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(metricFont, FontStyle.Normal, weight ?? FontWeight.Normal), size, Brush(color));
}
