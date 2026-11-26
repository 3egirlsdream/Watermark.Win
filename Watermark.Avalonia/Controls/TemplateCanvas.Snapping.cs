using System.Diagnostics;
using Avalonia;
using Avalonia.Media;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    public static readonly StyledProperty<bool> SnappingEnabledProperty = AvaloniaProperty.Register<TemplateCanvas, bool>(nameof(SnappingEnabled), true);
    public bool SnappingEnabled { get => GetValue(SnappingEnabledProperty); set => SetValue(SnappingEnabledProperty, value); }
    public event Action? Snapped;
    private const double SnapDistance = 5, GuideDistance = 1;
    private bool snapAltPressed;
    private Matrix gestureParentView, gestureWorldView;
    private SnapContext? snapContext;
    private SnapStep? snapStep;
    private readonly List<SnapGuide> snapGuides = [];
    private string lastSnapKey = "";
    private long lastSnapTime;
    private sealed record SnapTarget(string Id, Rect Rectangle);
    private sealed record SnapContext(Rect Canvas, IReadOnlyList<SnapTarget> Targets);
    private sealed record SnapGap(Rect First, Rect Second);
    private sealed record SnapCandidate(bool Vertical, double Position, SnapTarget? Target = null, SnapGap? Gap = null, int Anchor = -1);
    private sealed record SnapMatch(SnapCandidate Candidate, int Anchor, double Offset);
    private sealed record SnapStep(IReadOnlyList<SnapCandidate> Candidates, bool[] X, bool[] Y);
    private sealed record SnapGuide(SnapCandidate Candidate, Rect Moving);
    private static readonly bool[] allSnapAnchors = [true, true, true];
    private static readonly bool[] edgeSnapAnchors = [true, false, true];

    private static Rect Rectangle(WMDesignBounds bounds, Matrix matrix)
    {
        var corners = new[] { new Point(), new Point(bounds.Width, 0), new Point(bounds.Width, bounds.Height), new Point(0, bounds.Height) }.Select(point => point.Transform(matrix)).ToArray();
        var left = corners.Min(point => point.X); var top = corners.Min(point => point.Y);
        return new Rect(left, top, corners.Max(point => point.X) - left, corners.Max(point => point.Y) - top);
    }
    private static double Anchor(Rect rect, bool vertical, int anchor) => vertical ? rect.Left + rect.Width * anchor / 2 : rect.Top + rect.Height * anchor / 2;
    private bool CanSnap => SnappingEnabled && !snapAltPressed && snapContext is not null;

    private void BeginSnapping(WMDesignBounds bounds)
    {
        ClearSnapGuides(); snapStep = null;
        var parent = frame!.Layers.FirstOrDefault(layer => layer.NodeId == bounds.ParentId);
        gestureParentView = (parent is null ? Matrix.Identity : World(parent.Bounds)) * view;
        // The original fallback for a covered parent follows the pointer directly.
        if (pendingNestedHit is not null) return;
        gestureWorldView = World(bounds) * view;
        var byId = frame.Layers.ToDictionary(layer => layer.NodeId, StringComparer.Ordinal);
        bool MovesWithSelection(WMDesignSceneLayer layer)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (seen.Add(layer.NodeId))
            {
                if (layer.NodeId == bounds.ControlId) return true;
                if (layer.ParentId is not { } id || !byId.TryGetValue(id, out var next)) break;
                layer = next;
            }
            return false;
        }
        var targets = frame.Layers.Where(layer => IsLayerVisible(layer) && !MovesWithSelection(layer))
            .Select(layer => new SnapTarget(layer.NodeId, Rectangle(layer.Bounds, World(layer.Bounds) * view))).ToArray();
        var start = new Point().Transform(view); var end = new Point(frame.CanvasWidth, frame.CanvasHeight).Transform(view);
        snapContext = new(new Rect(start, end), targets);
    }

    private List<SnapCandidate> SnapCandidates(Rect moving, bool edgeTargetsOnly = false)
    {
        var context = snapContext!;
        var visible = frame!.Layers.ToDictionary(layer => layer.NodeId, StringComparer.Ordinal);
        var targets = context.Targets.Where(target => LiveControl(target.Id) is { Enabled: true }
            && visible.TryGetValue(target.Id, out var layer) && IsLayerVisible(layer)).ToArray();
        var result = new List<SnapCandidate>(targets.Length * 6 + 6);
        foreach (var target in targets)
            for (var anchor = 0; anchor < 3; anchor++)
            {
                if (edgeTargetsOnly && !edgeSnapAnchors[anchor]) continue;
                result.Add(new(true, Anchor(target.Rectangle, true, anchor), target));
                result.Add(new(false, Anchor(target.Rectangle, false, anchor), target));
            }
        AddGapCandidates(true); AddGapCandidates(false);
        for (var anchor = 0; anchor < 3; anchor++)
        { result.Add(new(true, Anchor(context.Canvas, true, anchor))); result.Add(new(false, Anchor(context.Canvas, false, anchor))); }
        return result;

        void AddGapCandidates(bool vertical)
        {
            var start = Anchor(moving, vertical, 0); var end = Anchor(moving, vertical, 2);
            var crossStart = Anchor(moving, !vertical, 0); var crossEnd = Anchor(moving, !vertical, 2);
            var relevant = targets.Where(target => Anchor(target.Rectangle, !vertical, 0) <= crossEnd && Anchor(target.Rectangle, !vertical, 2) >= crossStart)
                .Where(target => Anchor(target.Rectangle, vertical, 2) < start + SnapDistance || Anchor(target.Rectangle, vertical, 0) > end - SnapDistance)
                .OrderBy(target => Anchor(target.Rectangle, vertical, 0)).ToArray();
            for (var first = 0; first < relevant.Length; first++)
            for (var second = first + 1; second < relevant.Length; second++)
            {
                var a = relevant[first].Rectangle; var b = relevant[second].Rectangle;
                if (Anchor(a, !vertical, 0) > Anchor(b, !vertical, 2) || Anchor(b, !vertical, 0) > Anchor(a, !vertical, 2)) continue;
                var aStart = Anchor(a, vertical, 0); var aEnd = Anchor(a, vertical, 2);
                var bStart = Anchor(b, vertical, 0); var bEnd = Anchor(b, vertical, 2);
                int anchor; double position, gap;
                if (aEnd <= start && end <= bStart) { anchor = 1; gap = (bStart - aEnd - (end - start)) / 2; position = (aEnd + bStart) / 2; }
                else if (aEnd < bStart && bEnd < start + SnapDistance) { anchor = 0; gap = bStart - aEnd; position = bEnd + gap; }
                else if (aEnd < bStart && end - SnapDistance < aStart) { anchor = 2; gap = bStart - aEnd; position = aStart - gap; }
                else continue;
                if (gap > 0 && Math.Abs(position - Anchor(moving, vertical, anchor)) <= SnapDistance + .000001)
                    result.Add(new(vertical, position, relevant[second], new(a, b), anchor));
            }
        }
    }

    private static SnapMatch? Nearest(Rect rect, IReadOnlyList<SnapCandidate> candidates, bool vertical, bool[] allowed)
    {
        SnapMatch? nearest = null;
        foreach (var candidate in candidates)
        {
            if (candidate.Vertical != vertical) continue;
            for (var anchor = 0; anchor < 3; anchor++)
            {
                if (!allowed[anchor] || candidate.Anchor >= 0 && candidate.Anchor != anchor) continue;
                var offset = candidate.Position - Anchor(rect, vertical, anchor);
                if (Math.Abs(offset) <= SnapDistance + .000001 && (nearest is null || Math.Abs(offset) < Math.Abs(nearest.Offset) - .000001))
                    nearest = new(candidate, anchor, offset);
            }
        }
        return nearest;
    }

    private Point SnapTranslation(WMDesignBounds bounds, Point delta, bool alt)
    {
        snapStep = null;
        if (!CanSnap || alt) { ClearSnapGuides(); return delta; }
        var offset = gestureParentView.Transform(delta) - gestureParentView.Transform(new Point());
        var initial = Rectangle(bounds, gestureWorldView);
        var rect = new Rect(initial.Position + (Vector)offset, initial.Size);
        var candidates = SnapCandidates(rect, edgeTargetsOnly: DesktopDesignerViewport);
        var anchors = DesktopDesignerViewport ? edgeSnapAnchors : allSnapAnchors;
        snapStep = new(candidates, anchors, anchors);
        // The desktop WebView draws guides at the current edges and computes
        // both preview and committed translation from the pointer.
        if (DesktopDesignerViewport) return delta;
        var x = Nearest(rect, candidates, true, allSnapAnchors); var y = Nearest(rect, candidates, false, allSnapAnchors);
        if (x is null && y is null) return delta;
        var inverse = gestureParentView.Invert();
        // Resolve an attracted axis from the frozen origin and target, rather
        // than adding/subtracting the latest pointer delta. The latter drifts
        // by floating-point ulps and schedules redundant geometry composites.
        var snappedOffset = new Point(x is null ? offset.X : x.Candidate.Position - Anchor(initial, true, x.Anchor),
            y is null ? offset.Y : y.Candidate.Position - Anchor(initial, false, y.Anchor));
        return snappedOffset.Transform(inverse) - new Point().Transform(inverse);
    }

    private Rect ResizeRectangle(WMDesignBounds bounds, double width, double height)
    {
        var x = handle!.Contains('w') ? bounds.Width - width : 0;
        var y = handle.Contains('n') ? bounds.Height - height : 0;
        var resized = bounds with { Width = width, Height = height };
        return Rectangle(resized, Matrix.CreateTranslation(x, y) * gestureWorldView);
    }

    private (double Width, double Height) SnapResize(WMDesignBounds bounds, double width, double height, Size minimumSize, bool ratioLocked, double inset, bool alt, bool attract = true)
    {
        snapStep = null;
        if (!CanSnap || alt) { ClearSnapGuides(); return (width, height); }
        var changesWidth = handle!.Contains('w') || handle.Contains('e'); var changesHeight = handle.Contains('n') || handle.Contains('s');
        var rect = ResizeRectangle(bounds, width, height);
        var widthProbe = ResizeRectangle(bounds, width + 1, height); var heightProbe = ResizeRectangle(bounds, width, height + 1);
        Vector Coefficients(bool vertical, int anchor) => new(changesWidth ? Anchor(widthProbe, vertical, anchor) - Anchor(rect, vertical, anchor) : 0,
            changesHeight ? Anchor(heightProbe, vertical, anchor) - Anchor(rect, vertical, anchor) : 0);
        var ratio = ratioLocked ? Math.Max(.01, bounds.Height - inset) / Math.Max(.01, bounds.Width - inset) : 0;
        bool CanChange(Vector coefficients) => ratioLocked ? Math.Abs(coefficients.X + coefficients.Y * ratio) > .000001 : coefficients.Length > .000001;
        var xAllowed = Enumerable.Range(0, 3).Select(anchor => CanChange(Coefficients(true, anchor))).ToArray();
        var yAllowed = Enumerable.Range(0, 3).Select(anchor => CanChange(Coefficients(false, anchor))).ToArray();
        var candidates = SnapCandidates(rect);
        snapStep = new(candidates, xAllowed, yAllowed);
        if (!attract) return (width, height);
        var x = Nearest(rect, candidates, true, xAllowed); var y = Nearest(rect, candidates, false, yAllowed);
        var correction = new Vector(); var attracted = false;
        if (!ratioLocked && changesWidth && changesHeight && x is not null && y is not null)
        {
            var a = Coefficients(true, x.Anchor); var b = Coefficients(false, y.Anchor); var determinant = a.X * b.Y - a.Y * b.X;
            if (Math.Abs(determinant) > .000001)
            {
                correction = new((x.Offset * b.Y - y.Offset * a.Y) / determinant, (y.Offset * a.X - x.Offset * b.X) / determinant);
                // Nearly parallel screen constraints must not turn a five-pixel
                // attraction into a large resize along the unconstrained axis.
                var handleShift = gestureWorldView.Transform((Point)correction) - gestureWorldView.Transform(new Point());
                if (((Vector)handleShift).Length > SnapDistance * 2 * Math.Sqrt(2)) CorrectOne();
                else attracted = true;
            }
            else CorrectOne();
        }
        else CorrectOne();
        if (attracted)
        {
            // Normalize far below a physical pixel before persistence. Screen
            // finite differences otherwise leave pointer-dependent ulps and
            // invalidate the shared scene while the snapped size is unchanged.
            width = changesWidth ? Math.Max(minimumSize.Width, Math.Round(width + correction.X, 9)) : width;
            height = ratioLocked ? (width - inset) * ratio + inset : changesHeight ? Math.Max(minimumSize.Height, Math.Round(height + correction.Y, 9)) : height;
            return (width, height);
        }
        return (width, height);

        void CorrectOne()
        {
            correction = new Vector();
            foreach (var match in new[] { x, y }.OfType<SnapMatch>().OrderBy(match => Math.Abs(match.Offset)))
            {
                var coefficients = Coefficients(match.Candidate.Vertical, match.Anchor);
                Vector candidate;
                if (ratioLocked)
                {
                    var change = match.Offset / (coefficients.X + coefficients.Y * ratio); candidate = new(change, change * ratio);
                }
                else candidate = coefficients * (match.Offset / (coefficients.X * coefficients.X + coefficients.Y * coefficients.Y));
                var handleShift = gestureWorldView.Transform((Point)candidate) - gestureWorldView.Transform(new Point());
                if (((Vector)handleShift).Length > SnapDistance * 2 * Math.Sqrt(2)) continue;
                correction = candidate; attracted = true; break;
            }
        }
    }

    private void ShowSnapGuides(Rect actual, bool feedback)
    {
        snapGuides.Clear();
        if (!CanSnap || snapStep is not { } step) { InvalidateVisual(); return; }
        foreach (var candidate in step.Candidates)
        {
            // Equal-spacing candidates can use the moving center even when
            // visual alignment is matching the selected layer's edges.
            var allowed = DesktopDesignerViewport && handle is null && candidate.Gap is not null
                ? allSnapAnchors : candidate.Vertical ? step.X : step.Y;
            if (!Enumerable.Range(0, 3).Any(anchor => allowed[anchor] && (candidate.Anchor < 0 || candidate.Anchor == anchor)
                && Math.Abs(Anchor(actual, candidate.Vertical, anchor) - candidate.Position) <= GuideDistance)) continue;
            if (snapGuides.Any(guide => guide.Candidate.Vertical == candidate.Vertical && Math.Abs(guide.Candidate.Position - candidate.Position) < .001
                && (guide.Candidate.Gap is null) == (candidate.Gap is null))) continue;
            snapGuides.Add(new(candidate, actual));
        }
        if (feedback && snapGuides.Count > 0)
        {
            var key = string.Join("|", snapGuides.Select(guide => (guide.Candidate.Vertical ? "x" : "y") + Math.Round(guide.Candidate.Position, 3).ToString(System.Globalization.CultureInfo.InvariantCulture)).Distinct().Order());
            if (key != lastSnapKey || Stopwatch.GetElapsedTime(lastSnapTime).TotalMilliseconds > 500)
            { lastSnapKey = key; lastSnapTime = Stopwatch.GetTimestamp(); Snapped?.Invoke(); }
        }
        InvalidateVisual();
    }
    private void RefreshSnapGuides()
    {
        if (snapGuides.Count == 0 || gestureBounds is null || frame?.Layers.FirstOrDefault(layer => layer.NodeId == gestureBounds.ControlId) is not { } layer) return;
        var bounds = resizePresentation?.Selection.Bounds ?? layer.Bounds;
        ShowSnapGuides(Rectangle(bounds, World(bounds, useOverlayBounds: resizePresentation is not null) * ViewMatrix()), feedback: false);
    }
    private void ClearSnapGuides() { snapGuides.Clear(); InvalidateVisual(); }
    private void EndSnapping() { ClearSnapGuides(); snapContext = null; snapStep = null; }
}
