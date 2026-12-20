using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Watermark.Shared.Models;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Controls;

/// <summary>Pure-vector schematic preview thumbnails for visual style card pickers.</summary>
public static class InspectorVisualPreviews
{
    public static Control GeneratedGraphic(WMGeneratedGraphicKind kind) =>
        new SchematicCanvas((ctx, size) => DrawGeneratedGraphic(ctx, size, kind));

    public static Control Ornament(WMOrnamentStyle style) =>
        new SchematicCanvas((ctx, size) => DrawOrnament(ctx, size, style));

    public static Control LineDash(WMLineDashStyle style) =>
        new SchematicCanvas((ctx, size) => DrawLineDash(ctx, size, style));

    public static Control LineArrow(WMLineArrowStyle style, bool isStart) =>
        new SchematicCanvas((ctx, size) => DrawLineArrow(ctx, size, style, isStart));

    public static Control BorderStyle(WMBorderStyle style) =>
        new SchematicCanvas((ctx, size) => DrawBorderStyle(ctx, size, style));

    public static Control LineCap(WMLineCap cap) =>
        new SchematicCanvas((ctx, size) => DrawLineCap(ctx, size, cap));

    public static Control BlendMode(WMBlendMode mode) =>
        new SchematicCanvas((ctx, size) => DrawBlendMode(ctx, size, mode));

    public static Control Gradient(WMGradientType type, bool isMask = false) =>
        new SchematicCanvas((ctx, size) => DrawGradient(ctx, size, type, isMask));

    private sealed class SchematicCanvas(Action<DrawingContext, Size> draw) : Control
    {
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (Bounds.Width > 0 && Bounds.Height > 0)
                draw(context, Bounds.Size);
        }
    }

    private static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));

    private static Pen Stroke(string hex, double thickness, DashStyle? dash = null, PenLineCap cap = PenLineCap.Flat, PenLineJoin join = PenLineJoin.Round) =>
        new(B(hex), thickness, dash, cap, join);

    private static readonly IBrush InkBrush = B("#334155");
    private static readonly IBrush MutedInkBrush = B("#64748B");
    private static readonly IBrush AccentBrush = B("#2878E5");
    private static readonly IBrush SoftInkBrush = B("#94A3B8");
    private static readonly IBrush LightPaperBrush = B("#FFFFFF");
    private static readonly IBrush SubtleSurfaceBrush = B("#E2E8F0");

    private static void DrawChecker(DrawingContext ctx, Rect rect, double cell = 5)
    {
        var dark = B("#DCE3EE");
        ctx.FillRectangle(Brushes.White, rect);
        for (double y = rect.Top; y < rect.Bottom; y += cell)
        {
            var row = (int)((y - rect.Top) / cell);
            for (double x = rect.Left; x < rect.Right; x += cell)
            {
                var col = (int)((x - rect.Left) / cell);
                if (((row + col) & 1) == 0) continue;
                var w = Math.Min(cell, rect.Right - x);
                var h = Math.Min(cell, rect.Bottom - y);
                ctx.FillRectangle(dark, new Rect(x, y, w, h));
            }
        }
    }

    private static void DrawGeneratedGraphic(DrawingContext ctx, Size size, WMGeneratedGraphicKind kind)
    {
        var cx = size.Width / 2;
        var cy = size.Height / 2;
        var s = Math.Min(size.Width, size.Height);

        switch (kind)
        {
            case WMGeneratedGraphicKind.None:
            {
                var r = s * 0.28;
                var pen = Stroke("#94A3B8", 1.5, cap: PenLineCap.Round);
                ctx.DrawEllipse(null, pen, new Point(cx, cy), r, r);
                var d = r * 0.68;
                ctx.DrawLine(pen, new Point(cx - d, cy + d), new Point(cx + d, cy - d));
                break;
            }
            case WMGeneratedGraphicKind.Barcode:
            {
                double[] widths = [2, 1, 1.5, 1, 2.5, 1, 1, 2, 1.5, 1, 2, 1, 1.5];
                double gap = 1.6;
                var totalW = widths.Sum() + gap * (widths.Length - 1);
                var scale = Math.Min(1.0, (size.Width - 14) / totalW);
                var barH = Math.Min(17, size.Height * 0.50);
                var x = cx - totalW * scale / 2;
                var y = cy - barH / 2 - 2.5;
                foreach (var w in widths)
                {
                    var bw = Math.Max(0.9, w * scale);
                    ctx.FillRectangle(InkBrush, new Rect(x, y, bw, barH));
                    x += (w + gap) * scale;
                }
                // Tiny text-code hint line
                var lineW = totalW * scale * 0.68;
                ctx.FillRectangle(SoftInkBrush, new Rect(cx - lineW / 2, y + barH + 2.5, lineW, 1.8));
                break;
            }
            case WMGeneratedGraphicKind.QrCode:
            {
                var box = Math.Min(size.Width, size.Height) - 10;
                var left = cx - box / 2;
                var top = cy - box / 2;
                var unit = box / 9;
                void DrawFinder(double gx, double gy)
                {
                    var fx = left + gx * unit;
                    var fy = top + gy * unit;
                    ctx.DrawRectangle(null, Stroke("#334155", Math.Max(1.2, unit * 0.55)), new Rect(fx + unit * 0.28, fy + unit * 0.28, unit * 2.44, unit * 2.44));
                    ctx.FillRectangle(InkBrush, new Rect(fx + unit * 0.95, fy + unit * 0.95, unit * 1.1, unit * 1.1));
                }
                DrawFinder(0, 0);
                DrawFinder(6, 0);
                DrawFinder(0, 6);
                (int X, int Y)[] dots =
                [
                    (4, 1), (4, 3), (4, 4), (5, 4), (4, 6), (5, 6), (6, 4), (8, 4),
                    (6, 6), (7, 6), (8, 5), (7, 7), (8, 8), (6, 8), (5, 8), (1, 4), (3, 5)
                ];
                foreach (var (dx, dy) in dots)
                    ctx.FillRectangle(InkBrush, new Rect(left + dx * unit + 0.2, top + dy * unit + 0.2, unit * 0.85, unit * 0.85));
                break;
            }
            case WMGeneratedGraphicKind.StampFrame:
            {
                var w = Math.Min(size.Width - 14, 44);
                var h = Math.Min(size.Height - 10, 26);
                var rect = new Rect(cx - w / 2, cy - h / 2, w, h);
                Geometry stamp = new RectangleGeometry(rect, 1.5, 1.5);
                var holes = new GeometryGroup();
                for (var i = 1; i <= 4; i++)
                {
                    var hx = rect.Left + w * i / 5.0;
                    holes.Children.Add(new EllipseGeometry(new Rect(hx - 1.9, rect.Top - 1.9, 3.8, 3.8)));
                    holes.Children.Add(new EllipseGeometry(new Rect(hx - 1.9, rect.Bottom - 1.9, 3.8, 3.8)));
                }
                for (var j = 1; j <= 2; j++)
                {
                    var hy = rect.Top + h * j / 3.0;
                    holes.Children.Add(new EllipseGeometry(new Rect(rect.Left - 1.9, hy - 1.9, 3.8, 3.8)));
                    holes.Children.Add(new EllipseGeometry(new Rect(rect.Right - 1.9, hy - 1.9, 3.8, 3.8)));
                }
                var punched = new CombinedGeometry(GeometryCombineMode.Exclude, stamp, holes);
                ctx.DrawGeometry(LightPaperBrush, Stroke("#475569", 1.15), punched);
                var inner = rect.Deflate(3.8);
                ctx.DrawRectangle(null, Stroke("#94A3B8", 0.9, new DashStyle([2, 1.5], 0)), inner);
                break;
            }
            case WMGeneratedGraphicKind.PostmarkStamp:
            {
                var r = Math.Min(size.Width, size.Height) * 0.36;
                var stampCenter = new Point(cx - r * 0.35, cy);
                var pen = Stroke("#475569", 1.15);
                ctx.DrawEllipse(null, pen, stampCenter, r, r);
                ctx.DrawEllipse(null, Stroke("#64748B", 0.8), stampCenter, r * 0.7, r * 0.7);
                ctx.DrawLine(Stroke("#475569", 1.2, cap: PenLineCap.Round), new Point(stampCenter.X - r * 0.45, stampCenter.Y), new Point(stampCenter.X + r * 0.45, stampCenter.Y));
                // Wavy cancellation lines
                var wavePen = Stroke("#64748B", 1.0, cap: PenLineCap.Round);
                for (var row = -1; row <= 1; row++)
                {
                    var geo = new StreamGeometry();
                    using (var g = geo.Open())
                    {
                        var sx = stampCenter.X + r * 0.65;
                        var sy = cy + row * 4.6;
                        g.BeginFigure(new Point(sx, sy), false);
                        for (var step = 1; step <= 6; step++)
                        {
                            var px = sx + step * 3.2;
                            var py = sy + (step % 2 == 1 ? -1.8 : 1.8);
                            g.LineTo(new Point(px, py));
                        }
                    }
                    ctx.DrawGeometry(null, wavePen, geo);
                }
                break;
            }
            case WMGeneratedGraphicKind.CalendarGrid:
            {
                var w = Math.Min(size.Width - 14, 38);
                var h = Math.Min(size.Height - 8, 28);
                var rect = new Rect(cx - w / 2, cy - h / 2, w, h);
                ctx.DrawRectangle(LightPaperBrush, Stroke("#CBD5E1", 1), rect, 3, 3);
                ctx.DrawRectangle(B("#334155"), null, new Rect(rect.Left, rect.Top, w, 7), 3, 3);
                ctx.FillRectangle(B("#334155"), new Rect(rect.Left, rect.Top + 3.5, w, 3.5));
                const int cols = 5;
                const int rows = 3;
                var cellW = (w - 8) / cols;
                var cellH = (h - 11) / rows;
                for (var r = 0; r < rows; r++)
                {
                    for (var c = 0; c < cols; c++)
                    {
                        var dx = rect.Left + 4 + c * cellW + cellW / 2;
                        var dy = rect.Top + 9.5 + r * cellH + cellH / 2;
                        if (r == 1 && c == 2)
                            ctx.DrawEllipse(AccentBrush, null, new Point(dx, dy), 2.5, 2.5);
                        else
                            ctx.DrawEllipse(SoftInkBrush, null, new Point(dx, dy), 1.35, 1.35);
                    }
                }
                break;
            }
            case WMGeneratedGraphicKind.ColorSwatchBar:
            {
                string[] colors = ["#D97757", "#EAB308", "#5B8E7D", "#3B6FA0"];
                var gap = 2.5;
                var sw = Math.Min(10, (size.Width - 16 - gap * (colors.Length - 1)) / colors.Length);
                var sh = Math.Min(18, size.Height - 16);
                var totalW = sw * colors.Length + gap * (colors.Length - 1);
                var x = cx - totalW / 2;
                var y = cy - sh / 2 - 2;
                foreach (var hex in colors)
                {
                    ctx.DrawRectangle(B(hex), null, new Rect(x, y, sw, sh), 2.2, 2.2);
                    ctx.FillRectangle(SubtleSurfaceBrush, new Rect(x + 1, y + sh + 2.5, sw - 2, 1.8));
                    x += sw + gap;
                }
                break;
            }
            case WMGeneratedGraphicKind.SpiralRings:
            {
                var w = Math.Min(size.Width - 14, 42);
                var x0 = cx - w / 2;
                var pen = Stroke("#475569", 1.35, cap: PenLineCap.Round);
                for (var i = 0; i < 4; i++)
                {
                    var rx = x0 + (i + 0.5) * w / 4;
                    ctx.DrawEllipse(SubtleSurfaceBrush, Stroke("#94A3B8", 0.9), new Point(rx, cy + 5.5), 2.4, 2.4);
                    var arc = new StreamGeometry();
                    using (var g = arc.Open())
                    {
                        g.BeginFigure(new Point(rx - 2.2, cy + 4.5), false);
                        g.QuadraticBezierTo(new Point(rx, cy - 11.5), new Point(rx + 2.2, cy + 4.5));
                    }
                    ctx.DrawGeometry(null, pen, arc);
                }
                break;
            }
            case WMGeneratedGraphicKind.WashiTape:
            {
                var w = Math.Min(size.Width - 14, 42);
                var h = 13.5;
                var rect = new Rect(-w / 2, -h / 2, w, h);
                using (ctx.PushTransform(Matrix.CreateRotation(-0.14) * Matrix.CreateTranslation(cx, cy)))
                {
                    var tape = new StreamGeometry();
                    using (var g = tape.Open())
                    {
                        g.BeginFigure(new Point(rect.Left, rect.Top), true);
                        g.LineTo(new Point(rect.Right, rect.Top));
                        g.LineTo(new Point(rect.Right - 2.2, rect.Top + h * 0.35));
                        g.LineTo(new Point(rect.Right + 0.5, rect.Top + h * 0.68));
                        g.LineTo(new Point(rect.Right - 1.5, rect.Bottom));
                        g.LineTo(new Point(rect.Left + 1.5, rect.Bottom));
                        g.LineTo(new Point(rect.Left - 0.5, rect.Top + h * 0.62));
                        g.LineTo(new Point(rect.Left + 2.0, rect.Top + h * 0.30));
                        g.EndFigure(true);
                    }
                    ctx.DrawGeometry(B("#99F59E0B"), Stroke("#B45309", 0.8), tape);
                    var stripePen = Stroke("#44FFFFFF", 2.0);
                    for (var sx = rect.Left + 6; sx < rect.Right - 4; sx += 7)
                        ctx.DrawLine(stripePen, new Point(sx - 3, rect.Bottom), new Point(sx + 3, rect.Top));
                }
                break;
            }
            case WMGeneratedGraphicKind.Ornament:
            {
                DrawSparkle(ctx, new Point(cx - 3, cy), Math.Min(size.Width, size.Height) * 0.30, "#334155");
                DrawSparkle(ctx, new Point(cx + 10, cy - 6), Math.Min(size.Width, size.Height) * 0.14, "#64748B");
                break;
            }
        }
    }

    private static void DrawOrnament(DrawingContext ctx, Size size, WMOrnamentStyle style)
    {
        var cx = size.Width / 2;
        var cy = size.Height / 2;
        var s = Math.Min(size.Width, size.Height);

        switch (style)
        {
            case WMOrnamentStyle.Sparkle:
                DrawSparkle(ctx, new Point(cx - 3, cy + 1), s * 0.33, "#334155");
                DrawSparkle(ctx, new Point(cx + 10, cy - 6), s * 0.15, "#64748B");
                break;
            case WMOrnamentStyle.LeafSprig:
            {
                var stem = new StreamGeometry();
                using (var g = stem.Open())
                {
                    g.BeginFigure(new Point(cx - 12, cy + 9), false);
                    g.QuadraticBezierTo(new Point(cx - 1, cy - 1), new Point(cx + 12, cy - 9));
                }
                ctx.DrawGeometry(null, Stroke("#475569", 1.25, cap: PenLineCap.Round), stem);
                (double X, double Y, double Angle, double Len)[] leaves =
                [
                    (-6, 3, -0.9, 6.5), (-3, 1, 0.55, 6.2), (2, -3, -0.95, 6.0), (5, -4, 0.5, 5.5)
                ];
                foreach (var (lx, ly, angle, len) in leaves)
                {
                    using (ctx.PushTransform(Matrix.CreateRotation(angle) * Matrix.CreateTranslation(cx + lx, cy + ly)))
                    {
                        var leaf = new StreamGeometry();
                        using (var g = leaf.Open())
                        {
                            g.BeginFigure(new Point(0, 0), true);
                            g.QuadraticBezierTo(new Point(len * 0.5, -3.2), new Point(len, 0));
                            g.QuadraticBezierTo(new Point(len * 0.5, 3.2), new Point(0, 0));
                            g.EndFigure(true);
                        }
                        ctx.DrawGeometry(B("#64748B"), null, leaf);
                    }
                }
                break;
            }
            case WMOrnamentStyle.HeartOutline:
            {
                var hr = s * 0.30;
                var heart = new StreamGeometry();
                using (var g = heart.Open())
                {
                    g.BeginFigure(new Point(cx, cy + hr * 0.85), true);
                    g.CubicBezierTo(new Point(cx - hr * 1.45, cy - hr * 0.05), new Point(cx - hr * 0.85, cy - hr * 1.25), new Point(cx, cy - hr * 0.42));
                    g.CubicBezierTo(new Point(cx + hr * 0.85, cy - hr * 1.25), new Point(cx + hr * 1.45, cy - hr * 0.05), new Point(cx, cy + hr * 0.85));
                    g.EndFigure(true);
                }
                ctx.DrawGeometry(null, Stroke("#334155", 1.6), heart);
                break;
            }
            case WMOrnamentStyle.BokehDot:
                ctx.DrawEllipse(B("#552878E5"), null, new Point(cx - 5, cy + 1), s * 0.28, s * 0.28);
                ctx.DrawEllipse(B("#44F59E0B"), null, new Point(cx + 6, cy - 3), s * 0.22, s * 0.22);
                ctx.DrawEllipse(B("#7760A5FA"), null, new Point(cx + 3, cy + 5), s * 0.14, s * 0.14);
                break;
            case WMOrnamentStyle.SealDivider:
            {
                var pen = Stroke("#475569", 1.25, cap: PenLineCap.Round);
                ctx.DrawLine(pen, new Point(cx - 20, cy), new Point(cx - 6.5, cy));
                ctx.DrawLine(pen, new Point(cx + 6.5, cy), new Point(cx + 20, cy));
                using (ctx.PushTransform(Matrix.CreateRotation(Math.PI / 4) * Matrix.CreateTranslation(cx, cy)))
                    ctx.FillRectangle(InkBrush, new Rect(-3.6, -3.6, 7.2, 7.2));
                break;
            }
        }
    }

    private static void DrawSparkle(DrawingContext ctx, Point center, double r, string color)
    {
        var inner = r * 0.26;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(center.X, center.Y - r), true);
            g.QuadraticBezierTo(new Point(center.X + inner, center.Y - inner), new Point(center.X + r, center.Y));
            g.QuadraticBezierTo(new Point(center.X + inner, center.Y + inner), new Point(center.X, center.Y + r));
            g.QuadraticBezierTo(new Point(center.X - inner, center.Y + inner), new Point(center.X - r, center.Y));
            g.QuadraticBezierTo(new Point(center.X - inner, center.Y - inner), new Point(center.X, center.Y - r));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(B(color), null, geo);
    }

    private static void DrawLineDash(DrawingContext ctx, Size size, WMLineDashStyle style)
    {
        var x1 = 9d;
        var x2 = size.Width - 9d;
        var cy = size.Height / 2;
        switch (style)
        {
            case WMLineDashStyle.Solid:
                ctx.DrawLine(Stroke("#334155", 2.2, cap: PenLineCap.Round), new Point(x1, cy), new Point(x2, cy));
                break;
            case WMLineDashStyle.Dashed:
                ctx.DrawLine(Stroke("#334155", 2.2, new DashStyle([4.2, 2.8], 0)), new Point(x1, cy), new Point(x2, cy));
                break;
            case WMLineDashStyle.Dotted:
                ctx.DrawLine(Stroke("#334155", 2.6, new DashStyle([0.01, 2.6], 0), PenLineCap.Round), new Point(x1, cy), new Point(x2, cy));
                break;
            case WMLineDashStyle.DashDot:
                ctx.DrawLine(Stroke("#334155", 2.2, new DashStyle([4.2, 2.2, 0.2, 2.2], 0), PenLineCap.Round), new Point(x1, cy), new Point(x2, cy));
                break;
            case WMLineDashStyle.Wavy:
            {
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    var steps = 28;
                    g.BeginFigure(new Point(x1, cy), false);
                    for (var i = 1; i <= steps; i++)
                    {
                        var t = i / (double)steps;
                        var x = x1 + (x2 - x1) * t;
                        var y = cy + Math.Sin(t * Math.PI * 5) * 4.5;
                        g.LineTo(new Point(x, y));
                    }
                }
                ctx.DrawGeometry(null, Stroke("#334155", 1.9, cap: PenLineCap.Round), geo);
                break;
            }
            case WMLineDashStyle.Double:
                ctx.DrawLine(Stroke("#334155", 1.4, cap: PenLineCap.Round), new Point(x1, cy - 3), new Point(x2, cy - 3));
                ctx.DrawLine(Stroke("#334155", 1.4, cap: PenLineCap.Round), new Point(x1, cy + 3), new Point(x2, cy + 3));
                break;
        }
    }

    private static void DrawLineArrow(DrawingContext ctx, Size size, WMLineArrowStyle style, bool isStart)
    {
        var cy = size.Height / 2;
        var pad = 11d;
        var tipX = isStart ? pad : size.Width - pad;
        var tailX = isStart ? size.Width - pad : pad;
        var dir = isStart ? 1d : -1d; // points inward from tip toward line body
        var lineStart = style switch
        {
            WMLineArrowStyle.FilledArrow => tipX + dir * 7.5,
            WMLineArrowStyle.Dot => tipX + dir * 3.5,
            WMLineArrowStyle.Diamond => tipX + dir * 5.0,
            _ => tipX
        };
        ctx.DrawLine(Stroke("#334155", 2.0, cap: PenLineCap.Round), new Point(lineStart, cy), new Point(tailX, cy));

        switch (style)
        {
            case WMLineArrowStyle.OpenArrow:
            {
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(new Point(tipX + dir * 6.5, cy - 5), false);
                    g.LineTo(new Point(tipX, cy));
                    g.LineTo(new Point(tipX + dir * 6.5, cy + 5));
                }
                ctx.DrawGeometry(null, Stroke("#334155", 2.0, cap: PenLineCap.Round), geo);
                break;
            }
            case WMLineArrowStyle.FilledArrow:
            {
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(new Point(tipX, cy), true);
                    g.LineTo(new Point(tipX + dir * 9, cy - 5.2));
                    g.LineTo(new Point(tipX + dir * 9, cy + 5.2));
                    g.EndFigure(true);
                }
                ctx.DrawGeometry(InkBrush, null, geo);
                break;
            }
            case WMLineArrowStyle.Dot:
                ctx.DrawEllipse(InkBrush, null, new Point(tipX + dir * 2.5, cy), 4.0, 4.0);
                break;
            case WMLineArrowStyle.Diamond:
            {
                var center = new Point(tipX + dir * 4, cy);
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(new Point(center.X - 4.8, center.Y), true);
                    g.LineTo(new Point(center.X, center.Y - 4.8));
                    g.LineTo(new Point(center.X + 4.8, center.Y));
                    g.LineTo(new Point(center.X, center.Y + 4.8));
                    g.EndFigure(true);
                }
                ctx.DrawGeometry(InkBrush, null, geo);
                break;
            }
        }
    }

    private static void DrawBorderStyle(DrawingContext ctx, Size size, WMBorderStyle style)
    {
        var rect = new Rect(14, 9, Math.Max(12, size.Width - 28), Math.Max(10, size.Height - 18));
        var pen = style switch
        {
            WMBorderStyle.Dashed => Stroke("#334155", 2.0, new DashStyle([3.8, 2.2], 0)),
            WMBorderStyle.Dotted => Stroke("#334155", 2.2, new DashStyle([0.01, 2.4], 0), PenLineCap.Round),
            WMBorderStyle.DashDot => Stroke("#334155", 2.0, new DashStyle([3.8, 2.0, 0.2, 2.0], 0), PenLineCap.Round),
            _ => Stroke("#334155", 2.0)
        };
        ctx.DrawRectangle(LightPaperBrush, pen, rect, 4, 4);
    }

    private static void DrawLineCap(DrawingContext ctx, Size size, WMLineCap cap)
    {
        var cy = size.Height / 2;
        var endX = size.Width * 0.62;
        var penCap = cap switch
        {
            WMLineCap.Round => PenLineCap.Round,
            WMLineCap.Square => PenLineCap.Square,
            _ => PenLineCap.Flat
        };
        ctx.DrawLine(Stroke("#334155", 10, cap: penCap), new Point(6, cy), new Point(endX, cy));
        // Mathematical endpoint guide line + dot so flat/round/square extension is immediately visible
        ctx.DrawLine(Stroke("#94A3B8", 1.0, new DashStyle([2, 2], 0)), new Point(endX, 4), new Point(endX, size.Height - 4));
        ctx.DrawEllipse(Brushes.White, Stroke("#2878E5", 1.1), new Point(endX, cy), 2.1, 2.1);
    }

    private static void DrawBlendMode(DrawingContext ctx, Size size, WMBlendMode mode)
    {
        var cx = size.Width / 2;
        var cy = size.Height / 2;
        var r = Math.Min(size.Width, size.Height) * 0.34;
        var offset = r * 0.56;
        var cBase = new EllipseGeometry(new Rect(cx - offset - r, cy - r, r * 2, r * 2));
        var cBlend = new EllipseGeometry(new Rect(cx + offset - r, cy - r, r * 2, r * 2));
        var baseColor = Color.FromRgb(66, 133, 244);   // blue
        var blendColor = Color.FromRgb(244, 148, 52);  // warm orange
        var overlap = ComputeBlend(baseColor, blendColor, mode);

        ctx.DrawGeometry(new SolidColorBrush(baseColor), null, cBase);
        ctx.DrawGeometry(new SolidColorBrush(blendColor), null, cBlend);
        var intersect = new CombinedGeometry(GeometryCombineMode.Intersect, cBase, cBlend);
        ctx.DrawGeometry(new SolidColorBrush(overlap), null, intersect);
    }

    private static Color ComputeBlend(Color b, Color s, WMBlendMode mode)
    {
        static double Ch(byte v) => v / 255d;
        static byte ToByte(double v) => (byte)Math.Clamp(Math.Round(v * 255d), 0, 255);
        static double Mix(double cb, double cs, WMBlendMode m) => m switch
        {
            WMBlendMode.Multiply => cb * cs,
            WMBlendMode.Screen => 1d - (1d - cb) * (1d - cs),
            WMBlendMode.Overlay => cb < 0.5d ? 2d * cb * cs : 1d - 2d * (1d - cb) * (1d - cs),
            WMBlendMode.Darken => Math.Min(cb, cs),
            WMBlendMode.Lighten => Math.Max(cb, cs),
            _ => cs
        };
        return Color.FromRgb(
            ToByte(Mix(Ch(b.R), Ch(s.R), mode)),
            ToByte(Mix(Ch(b.G), Ch(s.G), mode)),
            ToByte(Mix(Ch(b.B), Ch(s.B), mode)));
    }

    private static void DrawGradient(DrawingContext ctx, Size size, WMGradientType type, bool isMask)
    {
        var rect = new Rect(6, 5, Math.Max(8, size.Width - 12), Math.Max(8, size.Height - 10));
        if (isMask) DrawChecker(ctx, rect, 5);
        IBrush brush = type == WMGradientType.Radial
            ? new RadialGradientBrush
            {
                Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(0.55, RelativeUnit.Relative),
                RadiusY = new RelativeScalar(0.75, RelativeUnit.Relative),
                GradientStops = isMask
                    ? [new GradientStop(Color.Parse("#CC2878E5"), 0), new GradientStop(Color.Parse("#002878E5"), 1)]
                    : [new GradientStop(Color.Parse("#2878E5"), 0), new GradientStop(Color.Parse("#DBEAFE"), 1)]
            }
            : new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
                GradientStops = isMask
                    ? [new GradientStop(Color.Parse("#CC2878E5"), 0), new GradientStop(Color.Parse("#002878E5"), 1)]
                    : [new GradientStop(Color.Parse("#2878E5"), 0), new GradientStop(Color.Parse("#DBEAFE"), 1)]
            };
        ctx.DrawRectangle(brush, Stroke("#CBD5E1", 0.9), rect, 4, 4);
    }
}
