using System.Diagnostics;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Watermark.Razor.Components.Mac.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed record TemplateAnchorOffer(string TargetName, Point Position, Action Bind);

public sealed partial class TemplateCanvas
{
    public static readonly StyledProperty<bool> SnappingEnabledProperty = AvaloniaProperty.Register<TemplateCanvas, bool>(nameof(SnappingEnabled), true);
    public bool SnappingEnabled { get => GetValue(SnappingEnabledProperty); set => SetValue(SnappingEnabledProperty, value); }
    public event Action? Snapped;
    public event Action<TemplateAnchorOffer?>? AnchorOfferChanged;
    private const double SnapDistance = 5, GuideDistance = 1;
    private bool snapAltPressed;
    private Matrix gestureParentView, gestureWorldView;
    private Matrix? desktopContainerCornerView;
    private SnapContext? snapContext;
    private SnapStep? snapStep;
    private readonly List<SnapGuide> snapGuides = [];
    private (SnapMatch? Horizontal, SnapMatch? Vertical) translationMatches;
    private IDisposable? anchorOfferExpiry;
    private string lastSnapKey = "";
    private long lastSnapTime;
    private sealed record SnapTarget(string Id, Rect Rectangle);
    private sealed record SnapContext(Rect Canvas, IReadOnlyList<SnapTarget> Targets);
    private sealed record SnapGap(Rect First, Rect Second);
    private sealed record SnapCandidate(bool Vertical, double Position, SnapTarget? Target = null, SnapGap? Gap = null, int Anchor = -1);
    private sealed record SnapMatch(SnapCandidate Candidate, int Anchor, double Offset);
    private sealed record SnapStep(IReadOnlyList<SnapCandidate> Candidates, bool[] X, bool[] Y, Point? ElementLayoutOffset = null);
    private sealed record SnapGuide(SnapCandidate Candidate, Rect Moving);
    private sealed record AnchorBinding(WMDesignBounds Bounds, string? TargetId,
        WMHorizontalAnchorMode? Horizontal, WMVerticalAnchorMode? Vertical, Point Position);
    private static readonly bool[] allSnapAnchors = [true, true, true];
    private static readonly bool[] edgeSnapAnchors = [true, false, true];

    private static Rect Rectangle(WMDesignBounds bounds, Matrix matrix)
    {
        var corners = new[] { new Point(), new Point(bounds.Width, 0), new Point(bounds.Width, bounds.Height), new Point(0, bounds.Height) }.Select(point => point.Transform(matrix)).ToArray();
        var left = corners.Min(point => point.X); var top = corners.Min(point => point.Y);
        return new Rect(left, top, corners.Max(point => point.X) - left, corners.Max(point => point.Y) - top);
    }
    private static double Anchor(Rect rect, bool vertical, int anchor) => vertical ? rect.Left + rect.Width * anchor / 2 : rect.Top + rect.Height * anchor / 2;
    private bool HasSnapContext => SnappingEnabled && snapContext is not null;
    private bool CanSnap => HasSnapContext && !snapAltPressed;

    private void BeginSnapping(WMDesignBounds bounds)
    {
        ClearSnapGuides(); snapStep = null;
        desktopContainerCornerView = null;
        var parent = frame!.Layers.FirstOrDefault(layer => layer.NodeId == bounds.ParentId);
        var rootOrigin = frame.ContentViewport is { X: var ox, Y: var oy } && (ox != 0 || oy != 0)
            ? Matrix.CreateTranslation(ox, oy)
            : Matrix.Identity;
        gestureParentView = (parent is null ? rootOrigin : World(parent.Bounds)) * view;
        // The original fallback for a covered parent follows the pointer directly.
        if (pendingNestedHit is not null) return;
        gestureWorldView = World(bounds) * view;
        if (DesktopDesignerViewport && !MobileStyle && activePointer is { Type: not PointerType.Touch }
            && handle?.Length == 2 && bounds.ParentId is not null
            && LiveControl(bounds.ControlId) is WMContainer { Style.Position: WMPosition.Absolute })
            desktopContainerCornerView = World(bounds, roundOrigins: true) * view;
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
        var roundOrigins = desktopContainerCornerView.HasValue || nestedSideResize is not null;
        var flat = Editor?.Draft.LayoutSchemaVersion >= WMLayoutMigration.V3SchemaVersion;
        HashSet<string>? fixedTargets = null;
        if (flat && Editor is { } owner)
        {
            fixedTargets = WMControlTree.GetValidAnchorTargets(owner.Draft, bounds.ControlId).Select(node => node.ID).ToHashSet(StringComparer.Ordinal);
            foreach (var chain in owner.Draft.LayoutChains.Where(chain => chain.MemberIds.Contains(bounds.ControlId)))
                fixedTargets.ExceptWith(chain.MemberIds);
        }
        var targets = frame.Layers.Where(layer => IsLayerVisible(layer) && !MovesWithSelection(layer)
                && (fixedTargets is null || fixedTargets.Contains(layer.NodeId)))
            .Select(layer => new SnapTarget(layer.NodeId, Rectangle(layer.Bounds, World(layer.Bounds, roundOrigins) * view))).ToArray();
        var viewport = flat && frame.ContentViewport is { Width: > 0, Height: > 0 } content
            ? content : new WMDesignViewport(0, 0, frame.CanvasWidth, frame.CanvasHeight);
        var start = new Point(viewport.X, viewport.Y).Transform(view);
        var end = new Point(viewport.X + viewport.Width, viewport.Y + viewport.Height).Transform(view);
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

    private SnapMatch? Nearest(Rect rect, IReadOnlyList<SnapCandidate> candidates, bool vertical, bool[] allowed,
        bool usePaperSteps = false, double? elementLayoutOffset = null)
    {
        SnapMatch? nearest = null;
        foreach (var candidate in candidates)
        {
            if (candidate.Vertical != vertical) continue;
            var position = candidate.Position;
            if (usePaperSteps && candidate.Target is null)
                position = DesktopGuidePosition(candidate);
            else if (elementLayoutOffset is { } layoutOffset && candidate.Gap is null)
                position = DesktopGuidePosition(candidate, layoutOffset);
            for (var anchor = 0; anchor < 3; anchor++)
            {
                if (!allowed[anchor] || candidate.Anchor >= 0 && candidate.Anchor != anchor) continue;
                var offset = position - Anchor(rect, vertical, anchor);
                if (Math.Abs(offset) <= SnapDistance + .000001 && (nearest is null || Math.Abs(offset) < Math.Abs(nearest.Offset) - .000001))
                    nearest = new(candidate, anchor, offset);
            }
        }
        return nearest;
    }

    private Point SnapTranslation(WMDesignBounds bounds, Point delta, bool alt)
    {
        translationMatches = default;
        snapStep = null;
        if (!CanSnap || alt) { ClearSnapGuides(); return delta; }
        var offset = gestureParentView.Transform(delta) - gestureParentView.Transform(new Point());
        var initial = Rectangle(bounds, gestureWorldView);
        var rect = new Rect(initial.Position + (Vector)offset, initial.Size);
        // Enable full edge + center snapping on desktop as well as touch so dragging layers aligns crisply.
        var candidates = SnapCandidates(rect, edgeTargetsOnly: false);
        snapStep = new(candidates, allSnapAnchors, allSnapAnchors);
        var x = Nearest(rect, candidates, true, allSnapAnchors);
        var y = Nearest(rect, candidates, false, allSnapAnchors);
        translationMatches = (x, y);
        if (x is null && y is null) return delta;
        var inverse = gestureParentView.Invert();
        // Resolve an attracted axis from the frozen origin and target, rather
        // than adding/subtracting the latest pointer delta. The latter drifts
        // by floating-point ulps and schedules redundant geometry composites.
        var snappedOffset = new Point(x is null ? offset.X : x.Candidate.Position - Anchor(initial, true, x.Anchor),
            y is null ? offset.Y : y.Candidate.Position - Anchor(initial, false, y.Anchor));
        return snappedOffset.Transform(inverse) - new Point().Transform(inverse);
    }

    public bool DismissAnchorOffer()
    {
        if (anchorOfferExpiry is null) return false;
        anchorOfferExpiry.Dispose();
        anchorOfferExpiry = null;
        AnchorOfferChanged?.Invoke(null);
        return true;
    }

    private AnchorBinding? CaptureAnchorOffer(WMTemplateEditorState owner)
    {
        if (MobileStyle || owner.Draft.LayoutSchemaVersion < WMLayoutMigration.V3SchemaVersion
            || v3DragDelta == default || gestureBounds is not { } initial || snapContext is null || !CanSnap
            || LiveControl(initial.ControlId)?.Style.Constraints is not { } constraints
            || constraints.Wrap is { Enabled: true }) return null;
        var bounds = initial with { X = initial.X + v3DragDelta.X, Y = initial.Y + v3DragDelta.Y };
        var projected = Rectangle(bounds, World(bounds) * view);
        var valid = WMControlTree.GetValidAnchorTargets(owner.Draft, initial.ControlId).Select(node => node.ID).ToHashSet(StringComparer.Ordinal);
        var candidates = new[] { translationMatches.Horizontal, translationMatches.Vertical }.OfType<SnapMatch>()
            .Where(match => match.Candidate.Gap is null
                && Math.Abs(Anchor(projected, match.Candidate.Vertical, match.Anchor) - match.Candidate.Position) <= GuideDistance)
            .OrderBy(match => Math.Abs(match.Offset));
        foreach (var match in candidates)
        {
            var candidate = match.Candidate;
            var targetId = candidate.Target?.Id;
            if (targetId is not null && !valid.Contains(targetId)) continue;
            var axis = candidate.Vertical ? Orientation.Horizontal : Orientation.Vertical;
            if (MacCanvasTransform.FindV3Chain(owner.Draft, initial.ControlId, axis) is not null) continue;
            var current = candidate.Vertical ? constraints.Horizontal.TargetIds : constraints.Vertical.TargetIds;
            var targetRect = candidate.Target?.Rectangle ?? snapContext.Canvas;
            var targetAnchor = Enumerable.Range(0, 3).MinBy(index => Math.Abs(Anchor(targetRect, candidate.Vertical, index) - candidate.Position));
            WMHorizontalAnchorMode? horizontal = candidate.Vertical ? HorizontalMode(match.Anchor, targetAnchor) : null;
            WMVerticalAnchorMode? vertical = candidate.Vertical ? null : VerticalMode(match.Anchor, targetAnchor);
            var targetsAlreadyBound = targetId is null ? current.Count == 0 : current.Count == 1 && current[0] == targetId;
            if (targetsAlreadyBound && (horizontal == constraints.Horizontal.Mode || vertical == constraints.Vertical.Mode)) continue;
            var transform = new WMTransform { ScaleX = initial.Transform.ScaleX, ScaleY = initial.Transform.ScaleY, Rotation = initial.Transform.Rotation };
            var final = bounds with
            {
                X = bounds.X + initial.ParentWidth * initial.Transform.OffsetXPercent / 100,
                Y = bounds.Y + initial.ParentHeight * initial.Transform.OffsetYPercent / 100,
                Transform = transform
            };
            return new AnchorBinding(final, targetId, horizontal, vertical, projected.BottomRight + new Vector(8, 8));
        }
        return null;

        static WMHorizontalAnchorMode HorizontalMode(int moving, int target) => (moving, target) switch
        {
            (0, 2) => WMHorizontalAnchorMode.RightOf,
            (2, 0) => WMHorizontalAnchorMode.LeftOf,
            (0, _) => WMHorizontalAnchorMode.Left,
            (2, _) => WMHorizontalAnchorMode.Right,
            _ => WMHorizontalAnchorMode.Center
        };
        static WMVerticalAnchorMode VerticalMode(int moving, int target) => (moving, target) switch
        {
            (0, 2) => WMVerticalAnchorMode.Below,
            (2, 0) => WMVerticalAnchorMode.Above,
            (0, _) => WMVerticalAnchorMode.Top,
            (2, _) => WMVerticalAnchorMode.Bottom,
            _ => WMVerticalAnchorMode.Center
        };
    }

    private void PublishAnchorOffer(WMTemplateEditorState owner, AnchorBinding binding)
    {
        if (AnchorOfferChanged is null || !ReferenceEquals(Editor, owner)) return;
        DismissAnchorOffer();
        var id = binding.Bounds.ControlId;
        var revision = owner.CurrentRevision;
        var targetName = binding.TargetId is { } target && LiveControl(target) is { } node
            ? TemplateLayerCommands.DisplayName(node) : "画布";
        anchorOfferExpiry = DispatcherTimer.RunOnce(() => DismissAnchorOffer(), TimeSpan.FromSeconds(4));
        AnchorOfferChanged.Invoke(new TemplateAnchorOffer(targetName, binding.Position, Bind));

        void Bind()
        {
            if (!DismissAnchorOffer() || !ReferenceEquals(Editor, owner) || owner.IsTransactionActive
                || owner.CurrentRevision != revision || LiveControl(id) is not { IsLocked: false } control) return;
            var geometry = ConstraintBounds();
            var box = presentedEditorRevision >= revision ? geometry.FirstOrDefault(item => item.ControlId == id) ?? binding.Bounds : binding.Bounds;
            IReadOnlyList<string> targets = binding.TargetId is { } targetId ? [targetId] : [];
            owner.Mutate("建立贴靠", () => MacCanvasTransform.BindV3Anchor(owner.Draft, control, box, geometry,
                binding.Horizontal.HasValue ? targets : null, binding.Vertical.HasValue ? targets : null,
                binding.Horizontal, binding.Vertical), WMTemplateChangeKind.Layout, [id]);
        }
    }

    private Rect ResizeRectangle(WMDesignBounds bounds, double width, double height, Matrix resizeView)
    {
        var x = handle!.Contains('w') ? bounds.Width - width : 0;
        var y = handle.Contains('n') ? bounds.Height - height : 0;
        var resized = bounds with { Width = width, Height = height };
        return Rectangle(resized, Matrix.CreateTranslation(x, y) * resizeView);
    }

    private (double Width, double Height) SnapResize(WMDesignBounds bounds, double width, double height,
        Size minimumSize, bool ratioLocked, double inset, bool snapping, bool attract = true, bool desktopLine = false)
    {
        snapStep = null;
        if (!snapping) { ClearSnapGuides(); return (width, height); }
        var changesWidth = handle!.Contains('w') || handle.Contains('e'); var changesHeight = handle.Contains('n') || handle.Contains('s');
        // Moveable measures from integer layout offsets while persistence uses
        // the original fixed anchor.
        var desktopSide = nestedSideResize is not null;
        var resizeView = desktopLine || desktopSide ? World(bounds, roundOrigins: true) * view : gestureWorldView;
        var rect = ResizeRectangle(bounds, width, height, resizeView);
        var widthProbe = ResizeRectangle(bounds, width + 1, height, resizeView);
        var heightProbe = ResizeRectangle(bounds, width, height + 1, resizeView);
        Vector Coefficients(bool vertical, int anchor) => new(changesWidth ? Anchor(widthProbe, vertical, anchor) - Anchor(rect, vertical, anchor) : 0,
            changesHeight ? Anchor(heightProbe, vertical, anchor) - Anchor(rect, vertical, anchor) : 0);
        var ratio = ratioLocked ? Math.Max(.01, bounds.Height - inset) / Math.Max(.01, bounds.Width - inset) : 0;
        bool CanChange(Vector coefficients) => ratioLocked ? Math.Abs(coefficients.X + coefficients.Y * ratio) > .000001 : coefficients.Length > .000001;
        // The line's active endpoint can align with layout edges and the
        // explicit paper guides. Element centers do not attract its endpoint.
        var anchors = desktopLine ? edgeSnapAnchors : allSnapAnchors;
        var xAllowed = Enumerable.Range(0, 3).Select(anchor => anchors[anchor] && CanChange(Coefficients(true, anchor))).ToArray();
        var yAllowed = Enumerable.Range(0, 3).Select(anchor => anchors[anchor] && CanChange(Coefficients(false, anchor))).ToArray();
        var candidates = SnapCandidates(rect, edgeTargetsOnly: desktopContainerCornerView.HasValue || desktopLine || desktopSide);
        // Element guides are measured from the selected proxy's client box.
        // Align that measurement to the integer layout origin before stepping.
        Point? elementLayoutOffset = desktopLine && bounds.ParentId is not null
            ? resizeView.Transform(default(Point)) - gestureWorldView.Transform(default(Point))
            : null;
        snapStep = new(candidates, xAllowed, yAllowed, elementLayoutOffset);
        if (!attract) return (width, height);
        if (desktopContainerCornerView is { } cornerView)
            return SnapDesktopContainerCorner(bounds, width, height, minimumSize, cornerView, candidates);
        if (desktopSide)
            return SnapDesktopNestedSide(bounds, width, height, minimumSize, resizeView, candidates);
        var x = Nearest(rect, candidates, true, xAllowed, usePaperSteps: desktopLine, elementLayoutOffset: elementLayoutOffset?.X);
        var y = Nearest(rect, candidates, false, yAllowed, usePaperSteps: desktopLine, elementLayoutOffset: elementLayoutOffset?.Y);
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

    private (double Width, double Height) SnapDesktopNestedSide(WMDesignBounds bounds, double width, double height,
        Size minimum, Matrix resizeView, IReadOnlyList<SnapCandidate> candidates)
    {
        var horizontal = handle is "e" or "w";
        var sign = handle is "w" or "n" ? -1 : 1;
        var origin = new Point().Transform(resizeView);
        var fixedPoint = horizontal ? new Point(sign < 0 ? bounds.Width : 0, bounds.Height / 2)
            : new Point(bounds.Width / 2, sign < 0 ? bounds.Height : 0);
        var fixedCenter = fixedPoint.Transform(resizeView);
        var axis = (horizontal ? new Point(sign, 0) : new Point(0, sign)).Transform(resizeView) - origin;
        var crossAxis = (horizontal ? new Point(0, height) : new Point(width, 0)).Transform(resizeView) - origin;
        var movingCenter = fixedCenter + axis * (horizontal ? width : height);
        var angle = (Math.Atan2(axis.Y, axis.X) * 180 / Math.PI + 180) % 180;
        var correction = 0d;

        // The side handle checks its two endpoints and midpoint along the resize axis.
        for (var index = -1; index <= 1; index++)
        {
            var offset = ResizePointOffset(movingCenter + crossAxis * (.5 * index), candidates);
            var snapToVertical = Math.Abs(offset.Y) < Math.Abs(offset.X) && (angle <= 87 || angle >= 93);
            var change = snapToVertical ? offset.X / axis.X
                : offset.Y != 0 && angle is >= 3 and <= 177 ? offset.Y / axis.Y : 0;
            if (Math.Abs(change) > Math.Abs(correction)) correction = change;
        }
        return horizontal ? (Math.Max(minimum.Width, width + correction), height)
            : (width, Math.Max(minimum.Height, height + correction));
    }

    private Vector ResizePointOffset(Point point, IReadOnlyList<SnapCandidate> candidates)
    {
        var x = 0d;
        var y = 0d;
        var nearestX = double.PositiveInfinity;
        var nearestY = double.PositiveInfinity;
        foreach (var candidate in candidates)
        {
            var distance = DesktopGuidePosition(candidate) - (candidate.Vertical ? point.X : point.Y);
            if (Math.Abs(distance) > SnapDistance) continue;
            if (candidate.Vertical && Math.Abs(distance) < nearestX)
            {
                x = distance;
                nearestX = Math.Abs(distance);
            }
            else if (!candidate.Vertical && Math.Abs(distance) < nearestY)
            {
                y = distance;
                nearestY = Math.Abs(distance);
            }
        }
        return new Vector(x, y);
    }

    private (double Width, double Height) SnapDesktopContainerCorner(
        WMDesignBounds bounds, double width, double height, Size minimumSize,
        Matrix cornerView, IReadOnlyList<SnapCandidate> candidates)
    {
        var directionX = handle!.Contains('w') ? -1 : 1;
        var directionY = handle.Contains('n') ? -1 : 1;
        var fixedCorner = new Point(directionX < 0 ? bounds.Width : 0, directionY < 0 ? bounds.Height : 0).Transform(cornerView);
        var cornerOrigin = new Point().Transform(cornerView);
        var inverse = cornerView.Invert();
        var inverseOrigin = new Point().Transform(inverse);
        var widthChange = 0d;
        var heightChange = 0d;
        ConsiderCorner(directionX, directionY);
        ConsiderCorner(directionX, 0);
        ConsiderCorner(0, directionY);

        // Resize first considers the three moving corners and then aligns
        // the active corner using the resulting dimensions.
        var corner = Position(directionX, directionY, width + widthChange, height + heightChange);
        var correction = ResizePointOffset(corner, candidates);
        if (correction == default && widthChange == 0 && heightChange == 0) return (width, height);
        var local = ((Point)correction).Transform(inverse) - inverseOrigin;
        return (Math.Max(minimumSize.Width, Math.Round(width + widthChange + directionX * local.X, 9)),
            Math.Max(minimumSize.Height, Math.Round(height + heightChange + directionY * local.Y, 9)));

        Point Position(int x, int y, double w, double h) =>
            fixedCorner + (new Point(x * w, y * h).Transform(cornerView) - cornerOrigin);

        void ConsiderCorner(int x, int y)
        {
            var corner = Position(x, y, width, height);
            var vector = corner - fixedCorner;
            var angle = (Math.Atan2(vector.Y, vector.X) * 180 / Math.PI + 180) % 180;
            var offset = ResizePointOffset(corner, candidates);
            // Skip the guide that runs along the corner's resize direction.
            var snapToVertical = Math.Abs(offset.X) > Math.Abs(offset.Y) && (angle <= 87 || angle >= 93);
            if (!snapToVertical && (offset.Y == 0 || angle < 3 || angle > 177)) return;

            if (x != 0 && y != 0)
            {
                var localOffset = ((Point)offset).Transform(inverse) - inverseOrigin;
                if (Math.Abs(localOffset.X) > Math.Abs(widthChange)) widthChange = x * localOffset.X;
                if (Math.Abs(localOffset.Y) > Math.Abs(heightChange)) heightChange = y * localOffset.Y;
            }
            else
            {
                var scale = snapToVertical ? offset.X / vector.X : offset.Y / vector.Y;
                if (x != 0 && Math.Abs(width * scale) > Math.Abs(widthChange)) widthChange = width * scale;
                if (y != 0 && Math.Abs(height * scale) > Math.Abs(heightChange)) heightChange = height * scale;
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
    private void EndSnapping() { ClearSnapGuides(); snapContext = null; snapStep = null; translationMatches = default; }
}
