using Watermark.Razor.Workspace;
using Watermark.Shared.Enums;
using Watermark.Shared.Models;

namespace Watermark.Razor.Components.Mac.Editor;

public static partial class MacCanvasTransform
{
    public static void ApplyV3Drag(WMCanvas canvas, IWMControl control, WMDesignBounds bounds,
        IReadOnlyList<WMDesignBounds> allBounds, double deltaX, double deltaY)
    {
        if (bounds.ParentWidth <= 0 || bounds.ParentHeight <= 0 || !double.IsFinite(deltaX)
            || !double.IsFinite(deltaY) || deltaX == 0 && deltaY == 0) return;

        var constraints = control.Style.Constraints ??= new WMConstraints();
        if (constraints.Wrap is { Enabled: true })
        {
            control.Style.Width = WMStyleLength.Percent(bounds.Width / bounds.ParentWidth * 100);
            control.Style.Height = WMStyleLength.Percent(bounds.Height / bounds.ParentHeight * 100);
            constraints.Wrap.Enabled = false;
            BindV3Anchor(canvas, control, bounds, allBounds, [], [], WMHorizontalAnchorMode.Left, WMVerticalAnchorMode.Top);
        }

        var transform = control.Style.Transform;
        var dx = deltaX + bounds.ParentWidth * transform.OffsetXPercent / 100;
        var dy = deltaY + bounds.ParentHeight * transform.OffsetYPercent / 100;
        var shortEdge = Math.Min(bounds.ParentWidth, bounds.ParentHeight);
        var horizontal = constraints.Horizontal;
        var vertical = constraints.Vertical;
        var horizontalChain = FindV3Chain(canvas, control.ID, Orientation.Horizontal);
        var verticalChain = FindV3Chain(canvas, control.ID, Orientation.Vertical);
        if (horizontalChain is not null) horizontalChain.Offset += dx / shortEdge * 100;
        else
        {
            var offsetX = dx / UnitExtent(horizontal.Unit, bounds.ParentWidth, shortEdge) * 100;
            horizontal.Offset += horizontal.Mode is WMHorizontalAnchorMode.Right or WMHorizontalAnchorMode.LeftOf ? -offsetX : offsetX;
            if (horizontal.Mode == WMHorizontalAnchorMode.Stretch) horizontal.EndOffset -= offsetX;
        }
        if (verticalChain is not null) verticalChain.Offset += dy / shortEdge * 100;
        else
        {
            var offsetY = dy / UnitExtent(vertical.Unit, bounds.ParentHeight, shortEdge) * 100;
            vertical.Offset += vertical.Mode is WMVerticalAnchorMode.Bottom or WMVerticalAnchorMode.Above ? -offsetY : offsetY;
            if (vertical.Mode == WMVerticalAnchorMode.Stretch) vertical.EndOffset -= offsetY;
        }
        transform.OffsetXPercent = 0;
        transform.OffsetYPercent = 0;
    }

    /// <summary>Changes the selected axes' references without moving or resizing the current layout box.</summary>
    public static bool BindV3Anchor(WMCanvas canvas, IWMControl control, WMDesignBounds bounds,
        IReadOnlyList<WMDesignBounds> allBounds,
        IReadOnlyList<string>? horizontalTargetIds = null,
        IReadOnlyList<string>? verticalTargetIds = null,
        WMHorizontalAnchorMode? horizontalMode = null,
        WMVerticalAnchorMode? verticalMode = null)
    {
        if (bounds.ParentWidth <= 0 || bounds.ParentHeight <= 0 || bounds.ControlId != control.ID) return false;
        var constraints = control.Style.Constraints ??= new WMConstraints();
        if (constraints.Wrap is { Enabled: true }) return false;
        var horizontal = horizontalTargetIds is not null || horizontalMode.HasValue;
        var vertical = verticalTargetIds is not null || verticalMode.HasValue;
        if (!horizontal && !vertical) return false;

        var validTargets = WMControlTree.GetValidAnchorTargets(canvas, control.ID)
            .Select(node => node.ID).ToHashSet(StringComparer.Ordinal);
        if ((horizontalTargetIds ?? []).Concat(verticalTargetIds ?? []).Any(id => !validTargets.Contains(id))) return false;

        var transform = control.Style.Transform;
        var oldHorizontal = constraints.Horizontal;
        var oldVertical = constraints.Vertical;
        if (horizontal)
            constraints.Horizontal = RebindHorizontal(oldHorizontal, bounds, allBounds,
                horizontalTargetIds ?? oldHorizontal.TargetIds, horizontalMode ?? oldHorizontal.Mode,
                bounds.X + bounds.ParentWidth * bounds.Transform.OffsetXPercent / 100, bounds.Width);
        if (vertical)
            constraints.Vertical = RebindVertical(oldVertical, bounds, allBounds,
                verticalTargetIds ?? oldVertical.TargetIds, verticalMode ?? oldVertical.Mode,
                bounds.Y + bounds.ParentHeight * bounds.Transform.OffsetYPercent / 100, bounds.Height);
        if (WMLayoutConstraintSolver.HasDependencyCycle(canvas))
        {
            constraints.Horizontal = oldHorizontal;
            constraints.Vertical = oldVertical;
            return false;
        }
        if (horizontal && FindV3Chain(canvas, control.ID, Orientation.Horizontal) is null)
        {
            if (oldHorizontal.Mode == WMHorizontalAnchorMode.Stretch && constraints.Horizontal.Mode != oldHorizontal.Mode)
                control.Style.Width = WMStyleLength.Percent(bounds.Width / bounds.ParentWidth * 100);
            transform.OffsetXPercent = 0;
        }
        if (vertical && FindV3Chain(canvas, control.ID, Orientation.Vertical) is null)
        {
            if (oldVertical.Mode == WMVerticalAnchorMode.Stretch && constraints.Vertical.Mode != oldVertical.Mode)
                control.Style.Height = WMStyleLength.Percent(bounds.Height / bounds.ParentHeight * 100);
            transform.OffsetYPercent = 0;
        }
        return true;
    }

    public static WMConstraintChain? FindV3Chain(WMCanvas canvas, string id, Orientation axis) =>
        canvas.LayoutChains.FirstOrDefault(chain => chain.Axis == axis && chain.MemberIds.Contains(id));

    internal static void ApplyV3Resize(WMCanvas canvas, IWMControl control, WMDesignBounds bounds,
        IReadOnlyList<WMDesignBounds> allBounds, double width, double height, double centerDeltaX, double centerDeltaY,
        bool changesWidth, bool changesHeight)
    {
        var constraints = control.Style.Constraints ??= new WMConstraints();
        var transform = control.Style.Transform;
        var wrap = constraints.Wrap is { Enabled: true };
        if (wrap)
        {
            constraints.Wrap!.Enabled = false;
            if (!changesWidth) control.Style.Width = WMStyleLength.Percent(bounds.Width / bounds.ParentWidth * 100);
            if (!changesHeight) control.Style.Height = WMStyleLength.Percent(bounds.Height / bounds.ParentHeight * 100);
        }

        var x = bounds.X + centerDeltaX - (width - bounds.Width) / 2 + bounds.ParentWidth * bounds.Transform.OffsetXPercent / 100;
        var y = bounds.Y + centerDeltaY - (height - bounds.Height) / 2 + bounds.ParentHeight * bounds.Transform.OffsetYPercent / 100;
        if ((changesWidth || centerDeltaX != 0 || wrap) && FindV3Chain(canvas, control.ID, Orientation.Horizontal) is null)
        {
            var horizontal = constraints.Horizontal;
            constraints.Horizontal = RebindHorizontal(horizontal, bounds, allBounds,
                wrap ? [] : horizontal.TargetIds, wrap ? WMHorizontalAnchorMode.Left : horizontal.Mode, x, width,
                preserveCompatibilityOffsets: !wrap);
            transform.OffsetXPercent = 0;
        }
        if ((changesHeight || centerDeltaY != 0 || wrap) && FindV3Chain(canvas, control.ID, Orientation.Vertical) is null)
        {
            var vertical = constraints.Vertical;
            constraints.Vertical = RebindVertical(vertical, bounds, allBounds,
                wrap ? [] : vertical.TargetIds, wrap ? WMVerticalAnchorMode.Top : vertical.Mode, y, height,
                preserveCompatibilityOffsets: !wrap);
            transform.OffsetYPercent = 0;
        }
    }

    private static WMHorizontalConstraint RebindHorizontal(WMHorizontalConstraint current, WMDesignBounds bounds,
        IReadOnlyList<WMDesignBounds> allBounds, IReadOnlyList<string> targets, WMHorizontalAnchorMode mode,
        double x, double width, bool preserveCompatibilityOffsets = false)
    {
        var reference = ResolveV3Reference(bounds, allBounds, targets);
        var shortEdge = Math.Min(bounds.ParentWidth, bounds.ParentHeight);
        var unit = UnitExtent(current.Unit, bounds.ParentWidth, shortEdge);
        var left = reference.X;
        var right = reference.X + reference.Width;
        var offset = mode switch
        {
            WMHorizontalAnchorMode.Right => right - x - width,
            WMHorizontalAnchorMode.Center => x + width / 2 - left - reference.Width / 2,
            WMHorizontalAnchorMode.LeftOf => left - x - width,
            WMHorizontalAnchorMode.RightOf => x - right,
            _ => x - left
        };
        var shortOffset = preserveCompatibilityOffsets ? current.ShortEdgeOffset : 0;
        var shortEnd = preserveCompatibilityOffsets ? current.ShortEdgeEndOffset : 0;
        var fixedOffset = preserveCompatibilityOffsets ? current.FixedPixelOffset : 0;
        return new WMHorizontalConstraint
        {
            TargetIds = targets.Distinct(StringComparer.Ordinal).ToList(), Mode = mode, Unit = current.Unit,
            Offset = (offset - shortOffset * shortEdge / 100 - fixedOffset) / unit * 100,
            EndOffset = mode == WMHorizontalAnchorMode.Stretch ? (right - x - width - shortEnd * shortEdge / 100) / unit * 100 : 0,
            ShortEdgeOffset = shortOffset, ShortEdgeEndOffset = shortEnd, FixedPixelOffset = fixedOffset
        };
    }

    private static WMVerticalConstraint RebindVertical(WMVerticalConstraint current, WMDesignBounds bounds,
        IReadOnlyList<WMDesignBounds> allBounds, IReadOnlyList<string> targets, WMVerticalAnchorMode mode,
        double y, double height, bool preserveCompatibilityOffsets = false)
    {
        var reference = ResolveV3Reference(bounds, allBounds, targets);
        var shortEdge = Math.Min(bounds.ParentWidth, bounds.ParentHeight);
        var unit = UnitExtent(current.Unit, bounds.ParentHeight, shortEdge);
        var top = reference.Y;
        var bottom = reference.Y + reference.Height;
        var offset = mode switch
        {
            WMVerticalAnchorMode.Bottom => bottom - y - height,
            WMVerticalAnchorMode.Center => y + height / 2 - top - reference.Height / 2,
            WMVerticalAnchorMode.Above => top - y - height,
            WMVerticalAnchorMode.Below => y - bottom,
            WMVerticalAnchorMode.Baseline => y + (bounds.BaselineOffset ?? bounds.Height) - reference.Baseline,
            _ => y - top
        };
        var shortOffset = preserveCompatibilityOffsets ? current.ShortEdgeOffset : 0;
        var shortEnd = preserveCompatibilityOffsets ? current.ShortEdgeEndOffset : 0;
        var fixedOffset = preserveCompatibilityOffsets ? current.FixedPixelOffset : 0;
        return new WMVerticalConstraint
        {
            TargetIds = targets.Distinct(StringComparer.Ordinal).ToList(), Mode = mode, Unit = current.Unit,
            Offset = (offset - shortOffset * shortEdge / 100 - fixedOffset) / unit * 100,
            EndOffset = mode == WMVerticalAnchorMode.Stretch ? (bottom - y - height - shortEnd * shortEdge / 100) / unit * 100 : 0,
            ShortEdgeOffset = shortOffset, ShortEdgeEndOffset = shortEnd, FixedPixelOffset = fixedOffset
        };
    }

    public static (double X, double Y, double Width, double Height, double Baseline) ResolveV3Reference(
        WMDesignBounds bounds, IReadOnlyList<WMDesignBounds> allBounds, IReadOnlyList<string> targets)
    {
        var matches = allBounds.Where(candidate => targets.Contains(candidate.ControlId)).ToArray();
        if (matches.Length == 0) return (0, 0, bounds.ParentWidth, bounds.ParentHeight, bounds.ParentHeight);
        var x = matches.Min(candidate => candidate.X);
        var y = matches.Min(candidate => candidate.Y);
        return (x, y, matches.Max(candidate => candidate.X + candidate.Width) - x,
            matches.Max(candidate => candidate.Y + candidate.Height) - y,
            matches.Max(candidate => candidate.Y + (candidate.BaselineOffset ?? candidate.Height)));
    }

    private static double UnitExtent(WMConstraintOffsetUnit unit, double axis, double shortEdge) =>
        unit == WMConstraintOffsetUnit.ShortEdgePercent ? shortEdge : axis;
}
