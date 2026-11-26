using System.Globalization;
using Avalonia;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private static readonly IBrush snapBrush = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#FF4D67"));
    private static readonly BoxShadows desktopGuideHalo = BoxShadows.Parse("0 0 0 0.5 #B8FFFFFF");
    private bool HasDesktopDragGuides => DesktopDesignerViewport && handle is null && snapGuides.Count != 0 && CanSnap;

    private void DrawSnapGuides(DrawingContext context)
    {
        if (!CanSnap) return;
        var pen = new Pen(snapBrush, 1); var halo = new Pen(new SolidColorBrush(global::Avalonia.Media.Color.Parse("#B8FFFFFF")), 2);
        foreach (var guide in snapGuides)
        {
            var candidate = guide.Candidate; var rect = guide.Moving;
            if (candidate.Gap is { } spacing)
            {
                var vertical = candidate.Vertical; var a = spacing.First; var b = spacing.Second;
                var intervals = new[] { (Anchor(a, vertical, 0), Anchor(a, vertical, 2)), (Anchor(b, vertical, 0), Anchor(b, vertical, 2)), (Anchor(rect, vertical, 0), Anchor(rect, vertical, 2)) }.OrderBy(item => item.Item1).ToArray();
                for (var index = 0; index < 2; index++)
                    Measurement(vertical, intervals[index].Item2, intervals[index + 1].Item1, Anchor(rect, !vertical, 1));
                continue;
            }
            var other = candidate.Target?.Rectangle ?? snapContext!.Canvas;
            if (!HasDesktopDragGuides)
            {
                var start = Math.Min(Anchor(rect, !candidate.Vertical, 0), Anchor(other, !candidate.Vertical, 0));
                var end = Math.Max(Anchor(rect, !candidate.Vertical, 2), Anchor(other, !candidate.Vertical, 2));
                var from = candidate.Vertical ? new Point(candidate.Position, start) : new Point(start, candidate.Position);
                var to = candidate.Vertical ? new Point(candidate.Position, end) : new Point(end, candidate.Position);
                context.DrawLine(halo, from, to); context.DrawLine(pen, from, to);
            }
            if (candidate.Target is not null)
            {
                var aEnd = Anchor(rect, !candidate.Vertical, 2); var bStart = Anchor(other, !candidate.Vertical, 0);
                if (aEnd < bStart) Measurement(!candidate.Vertical, aEnd, bStart, candidate.Position);
                else if (Anchor(other, !candidate.Vertical, 2) < Anchor(rect, !candidate.Vertical, 0))
                    Measurement(!candidate.Vertical, Anchor(other, !candidate.Vertical, 2), Anchor(rect, !candidate.Vertical, 0), candidate.Position);
            }
        }
        void Measurement(bool horizontal, double from, double to, double cross)
        {
            if (to - from <= .1) return;
            var a = horizontal ? new Point(from, cross) : new Point(cross, from); var b = horizontal ? new Point(to, cross) : new Point(cross, to);
            context.DrawLine(halo, a, b); context.DrawLine(pen, a, b);
            var tick = horizontal ? new Vector(0, 3) : new Vector(3, 0);
            context.DrawLine(pen, a - tick, a + tick); context.DrawLine(pen, b - tick, b + tick);
            var text = new FormattedText(Math.Round(to - from, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, new Typeface(TextElement.GetFontFamily(this)), 12, snapBrush);
            var position = horizontal ? new Point((from + to - text.Width) / 2, cross - text.Height - 3) : new Point(cross + 4, (from + to - text.Height) / 2);
            context.DrawRectangle(new SolidColorBrush(global::Avalonia.Media.Color.Parse("#E6FFFFFF")), null, new Rect(position - new Vector(2, 1), new Size(text.Width + 4, text.Height + 2)), 2, 2);
            context.DrawText(text, position);
        }
    }

    private void DrawDesktopDragGuides(DrawingContext context)
    {
        var paper = snapContext!.Canvas;
        var markedEdges = new HashSet<(bool Vertical, int Edge)>();
        foreach (var guide in snapGuides)
        {
            var candidate = guide.Candidate;
            if (candidate.Gap is not null) continue;
            var vertical = candidate.Vertical;
            var span = candidate.Target?.Rectangle ?? paper;
            var start = Anchor(span, !vertical, 0);
            var length = Anchor(span, !vertical, 2) - start;
            if (candidate.Target is null) length = Math.Round(length, MidpointRounding.AwayFromZero);
            var origin = Anchor(paper, vertical, 0);
            var center = origin + Math.Floor((candidate.Position - origin) * 10 + .5) / 10;
            DrawGuide(vertical, center, start, length, 1);
        }

        foreach (var guide in snapGuides)
        {
            var candidate = guide.Candidate;
            if (candidate.Gap is not null) continue;
            var vertical = candidate.Vertical;
            var moving = guide.Moving;
            var start = Anchor(moving, !vertical, 0);
            var length = Math.Max(1, Anchor(moving, !vertical, 2) - start);
            var crossStart = Anchor(moving, vertical, 0);
            var crossLength = Math.Max(1, Anchor(moving, vertical, 2) - crossStart);
            // Moveable places the marks in a control box rooted at an integer
            // offset from the paper. Its interactive proxy is at least 1 DIP.
            var boxStart = RoundToPaper(start, Anchor(paper, !vertical, 0));
            var boxCross = RoundToPaper(crossStart, Anchor(paper, vertical, 0));
            for (var edge = 0; edge <= 2; edge += 2)
            {
                if (Math.Abs(Anchor(moving, vertical, edge) - candidate.Position) > GuideDistance
                    || !markedEdges.Add((vertical, edge))) continue;
                DrawGuide(vertical, boxCross + (edge == 0 ? 0 : crossLength), boxStart, length, 2);
            }
        }

        void DrawGuide(bool vertical, double center, double start, double length, double thickness)
        {
            var cross = center - thickness / 2;
            var bounds = vertical ? new Rect(cross, start, thickness, length) : new Rect(start, cross, length, thickness);
            // Keep the axis-aligned fill distinct from the translucent halo
            // where the group's shadow falls under its edge.
            using (context.PushRenderOptions(new RenderOptions { EdgeMode = EdgeMode.Aliased }))
                context.DrawRectangle(snapBrush, null, bounds, boxShadows: desktopGuideHalo);
        }

        static double RoundToPaper(double position, double origin) => origin + Math.Floor(position - origin + .5);
    }
}
