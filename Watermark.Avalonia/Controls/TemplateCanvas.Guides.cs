using System.Globalization;
using Avalonia;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private static readonly IBrush snapBrush = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#FF4D67"));
    private static readonly BoxShadows desktopGuideHalo = BoxShadows.Parse("0 0 0 0.5 #B8FFFFFF");
    private bool HasDesktopAlignmentGuides => DesktopDesignerViewport && !MobileStyle && snapGuides.Count != 0 && CanSnap;

    private double DesktopGuidePosition(SnapCandidate candidate, double layoutOffset = 0)
    {
        // Moveable stores guideline coordinates in tenths of a DIP from the paper.
        var origin = Anchor(snapContext!.Canvas, candidate.Vertical, 0);
        return origin + Math.Floor((candidate.Position + layoutOffset - origin) * 10 + .5) / 10;
    }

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
            if (!HasDesktopAlignmentGuides)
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

    private void DrawDesktopAlignmentGuides(DrawingContext context, WMDesignBounds bounds)
    {
        var paper = snapContext!.Canvas;
        // Match the control box paint order where horizontal and vertical guides cross.
        var alignmentGuides = snapGuides.Where(guide => guide.Candidate.Gap is null)
            .OrderBy(guide => guide.Candidate.Vertical).ToArray();
        foreach (var guide in alignmentGuides)
        {
            var candidate = guide.Candidate;
            var vertical = candidate.Vertical;
            var span = candidate.Target?.Rectangle ?? paper;
            var start = Anchor(span, !vertical, 0);
            var length = Anchor(span, !vertical, 2) - start;
            if (candidate.Target is null) length = Math.Round(length, MidpointRounding.AwayFromZero);
            var elementOffset = candidate.Target is null ? null : snapStep?.ElementLayoutOffset;
            if (elementOffset is { } offset)
                start = RoundToPaper(start + (vertical ? offset.Y : offset.X), Anchor(paper, !vertical, 0));
            var center = DesktopGuidePosition(candidate, (vertical ? elementOffset?.X : elementOffset?.Y) ?? 0);
            var thickness = handle is not null && candidate.Target is not null ? 2 : 1;
            DrawGuide(vertical, center, start, length, thickness);
        }

        if (handle is { } resizeHandle)
        {
            DrawResizeMarks(resizeHandle);
            return;
        }

        var markedEdges = new HashSet<(bool Vertical, int Edge)>();
        foreach (var guide in alignmentGuides)
        {
            var candidate = guide.Candidate;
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

        void DrawResizeMarks(string resizeHandle)
        {
            // Measure the stepped preview through Moveable's integer ancestor
            // offsets before applying its transforms.
            var corners = ProjectCorners(bounds, World(bounds, roundOrigins: true, useOverlayBounds: true) * view);
            // Moveable checks the active corner and its two neighbours, or
            // three points for an edge handle. Coincident marks layer their halos.
            // Its south and west cases sample from the north-west corner as well.
            var points = resizeHandle switch
            {
                "nw" => new[] { corners[0], corners[1], corners[3] },
                "ne" => [corners[1], corners[0], corners[2]],
                "se" => [corners[2], corners[3], corners[1]],
                "sw" => [corners[3], corners[2], corners[0]],
                "n" => [corners[1], corners[0], Midpoint(corners[1], corners[0])],
                "e" => [corners[2], corners[1], Midpoint(corners[2], corners[1])],
                "s" => [corners[2], corners[0], Midpoint(corners[2], corners[0])],
                "w" => [corners[0], corners[0], corners[0]],
                _ => []
            };
            var left = corners.Min(point => point.X);
            var top = corners.Min(point => point.Y);
            var width = corners.Max(point => point.X) - left;
            var height = corners.Max(point => point.Y) - top;
            foreach (var guide in alignmentGuides)
            {
                var candidate = guide.Candidate;
                var vertical = candidate.Vertical;
                foreach (var point in points)
                {
                    var center = vertical ? point.X : point.Y;
                    if (Math.Abs(center - candidate.Position) <= GuideDistance)
                        DrawGuide(vertical, center, vertical ? top : left, vertical ? height : width, 2);
                }
            }
        }

        void DrawGuide(bool vertical, double center, double start, double length, double thickness)
        {
            var cross = center - thickness / 2;
            var bounds = vertical ? new Rect(cross, start, thickness, length) : new Rect(start, cross, length, thickness);
            context.DrawRectangle(snapBrush, null, bounds, boxShadows: desktopGuideHalo);
        }

        static Point Midpoint(Point first, Point second) => first + (second - first) / 2;
        static double RoundToPaper(double position, double origin) => origin + Math.Floor(position - origin + .5);
    }
}
