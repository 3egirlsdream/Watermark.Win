using System.Globalization;
using Avalonia;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Watermark.Razor.Components.Mac.Editor;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private static readonly IBrush snapBrush = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#FF4D67"));
    private static readonly BoxShadows desktopGuideHalo = BoxShadows.Parse("0 0 0 0.5 #B8FFFFFF");
    private static readonly IBrush anchorBrush = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#5E8EC5"));
    private static readonly IBrush anchorLabelBackground = new SolidColorBrush(global::Avalonia.Media.Color.Parse("#E6F4F8FF"));
    private static readonly Pen anchorPen = new(anchorBrush, 1, new DashStyle([3, 3], 0));
    private static readonly Pen barrierPen = new(new SolidColorBrush(global::Avalonia.Media.Color.Parse("#6877A9DF")), 1, new DashStyle([2, 4], 0));
    private bool HasDesktopAlignmentGuides => DesktopDesignerViewport && !MobileStyle && snapGuides.Count != 0 && CanSnap;

    private void DrawV3AnchorGuides(DrawingContext context, WMDesignSceneLayer selected)
    {
        if (Editor?.Draft is not { LayoutSchemaVersion: >= WMLayoutMigration.V3SchemaVersion } canvas
            || LiveControl(selected.NodeId)?.Style.Constraints is not { } constraints
            || constraints.Wrap is { Enabled: true } || frame is null) return;
        var viewport = frame.ContentViewport;
        var layoutToView = Matrix.CreateTranslation(viewport.X, viewport.Y) * ViewMatrix();
        var bounds = selected.Bounds;
        if (handle is null && gestureBounds is { } initial && initial.ControlId == bounds.ControlId)
            bounds = initial with { X = initial.X + v3DragDelta.X, Y = initial.Y + v3DragDelta.Y };
        var box = Rectangle(bounds, World(bounds) * ViewMatrix());
        var layoutBounds = ConstraintBounds();
        var horizontal = constraints.Horizontal;
        var vertical = constraints.Vertical;
        var horizontalChain = MacCanvasTransform.FindV3Chain(canvas, selected.NodeId, Orientation.Horizontal);
        var verticalChain = MacCanvasTransform.FindV3Chain(canvas, selected.NodeId, Orientation.Vertical);
        var xTargets = horizontalChain?.ReferenceTargetIds ?? horizontal.TargetIds;
        var yTargets = verticalChain?.ReferenceTargetIds ?? vertical.TargetIds;
        var xReference = MacCanvasTransform.ResolveV3Reference(bounds, layoutBounds, xTargets);
        var yReference = MacCanvasTransform.ResolveV3Reference(bounds, layoutBounds, yTargets);
        var xRect = new Rect(xReference.X, xReference.Y, xReference.Width, xReference.Height).TransformToAABB(layoutToView);
        var yRect = new Rect(yReference.X, yReference.Y, yReference.Width, yReference.Height).TransformToAABB(layoutToView);

        if (horizontalChain is not null)
            DrawHorizontal(box.Center.X, xRect.Center.X, horizontalChain.Offset);
        else switch (horizontal.Mode)
        {
            case WMHorizontalAnchorMode.Right: DrawHorizontal(box.Right, xRect.Right, horizontal.Offset); break;
            case WMHorizontalAnchorMode.Center: DrawHorizontal(box.Center.X, xRect.Center.X, horizontal.Offset); break;
            case WMHorizontalAnchorMode.LeftOf: DrawHorizontal(box.Right, xRect.Left, horizontal.Offset); break;
            case WMHorizontalAnchorMode.RightOf: DrawHorizontal(box.Left, xRect.Right, horizontal.Offset); break;
            case WMHorizontalAnchorMode.Stretch:
                DrawHorizontal(box.Right, xRect.Right, horizontal.EndOffset);
                goto default;
            default: DrawHorizontal(box.Left, xRect.Left, horizontal.Offset); break;
        }
        if (verticalChain is not null)
            DrawVertical(box.Center.Y, yRect.Center.Y, verticalChain.Offset);
        else switch (vertical.Mode)
        {
            case WMVerticalAnchorMode.Bottom: DrawVertical(box.Bottom, yRect.Bottom, vertical.Offset); break;
            case WMVerticalAnchorMode.Center: DrawVertical(box.Center.Y, yRect.Center.Y, vertical.Offset); break;
            case WMVerticalAnchorMode.Above: DrawVertical(box.Bottom, yRect.Top, vertical.Offset); break;
            case WMVerticalAnchorMode.Below: DrawVertical(box.Top, yRect.Bottom, vertical.Offset); break;
            case WMVerticalAnchorMode.Baseline:
                var baseline = new Point(0, bounds.Y + (bounds.BaselineOffset ?? bounds.Height)).Transform(layoutToView).Y;
                DrawVertical(baseline, new Point(0, yReference.Baseline).Transform(layoutToView).Y, vertical.Offset);
                break;
            case WMVerticalAnchorMode.Stretch:
                DrawVertical(box.Bottom, yRect.Bottom, vertical.EndOffset);
                goto default;
            default: DrawVertical(box.Top, yRect.Top, vertical.Offset); break;
        }

        void DrawHorizontal(double from, double to, double percent)
        {
            if (xTargets.Count > 1) context.DrawLine(barrierPen, new Point(to, xRect.Top), new Point(to, xRect.Bottom));
            var start = new Point(from, box.Center.Y);
            var end = new Point(to, xTargets.Count == 0 ? start.Y : Math.Clamp(start.Y, xRect.Top, xRect.Bottom));
            Draw(start, end, percent, new Vector(0, -10));
        }

        void DrawVertical(double from, double to, double percent)
        {
            if (yTargets.Count > 1) context.DrawLine(barrierPen, new Point(yRect.Left, to), new Point(yRect.Right, to));
            var start = new Point(box.Center.X, from);
            var end = new Point(yTargets.Count == 0 ? start.X : Math.Clamp(start.X, yRect.Left, yRect.Right), to);
            Draw(start, end, percent, new Vector(15, 0));
        }

        void Draw(Point from, Point to, double percent, Vector gap)
        {
            if (Math.Abs(from.X - to.X) + Math.Abs(from.Y - to.Y) < 1 && percent == 0) return;
            context.DrawLine(anchorPen, from, to);
            var label = new FormattedText($"{percent:0.0}%", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(TextElement.GetFontFamily(this)), 10, anchorBrush);
            var center = from + (to - from) / 2 + gap;
            var position = center - new Vector(label.Width / 2, label.Height / 2);
            context.DrawRectangle(anchorLabelBackground, null, new Rect(position - new Vector(3, 1),
                new Size(label.Width + 6, label.Height + 2)), 4, 4);
            context.DrawText(label, position);
        }
    }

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
