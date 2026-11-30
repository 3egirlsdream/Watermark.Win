#nullable enable

using Watermark.Shared.Enums;
using Watermark.Shared.Models;

namespace Watermark.Razor.Components.Mac.Editor;

public sealed record MacCanvasSceneItem(
    string Id,
    string? ParentId,
    string Type,
    double X,
    double Y,
    double Width,
    double Height,
    double ParentWidth,
    double ParentHeight,
    double OffsetXPercent,
    double OffsetYPercent,
    double ScaleX,
    double ScaleY,
    double Rotation,
    bool Absolute,
    bool Flow,
    bool Locked,
    bool Visible,
    bool HasSurface,
    bool Backdrop,
    string ResizeMode,
    double ResizeInset,
    double ResizeFontSize,
    long BoundsVersion);

public sealed record MacCanvasInteraction(
    string ControlId,
    string Kind,
    double OffsetXPercent,
    double OffsetYPercent,
    double ScaleX,
    double ScaleY,
    double Rotation,
    double Width = 0,
    double Height = 0,
    string? Handle = null,
    double CenterDeltaX = 0,
    double CenterDeltaY = 0,
    long BoundsVersion = 0,
    bool KeepAspectRatio = true,
    double ResizeRatio = 0);

public static class MacCanvasBoundary
{
    private const double MinimumScale = 0.1;
    private const double MaximumScale = 4;

    public static MacCanvasInteraction ConstrainTransform(WMDesignBounds bounds, MacCanvasInteraction interaction)
        => ConstrainTransform(bounds, interaction, constrainRootFully: false);

    /// <summary>
    /// Constrains a V2 flow node to its complete containing box. Unlike an
    /// absolute root node, a root-level flow container may not remain only
    /// partially visible outside the canvas.
    /// </summary>
    public static MacCanvasInteraction ConstrainFlowDrag(
        WMDesignBounds bounds,
        MacCanvasInteraction interaction)
        => ConstrainTransform(bounds, interaction, constrainRootFully: true);

    private static MacCanvasInteraction ConstrainTransform(
        WMDesignBounds bounds,
        MacCanvasInteraction interaction,
        bool constrainRootFully)
    {
        ArgumentNullException.ThrowIfNull(bounds);
        ArgumentNullException.ThrowIfNull(interaction);
        if (!string.Equals(bounds.ControlId, interaction.ControlId, StringComparison.Ordinal))
            throw new ArgumentException("交互目标与边界不匹配。", nameof(interaction));
        if (bounds.ParentWidth <= 0 || bounds.ParentHeight <= 0)
            return interaction;

        var fallbackTransform = bounds.Transform ?? new WMTransform();
        var scaleX = Math.Clamp(Math.Abs(FiniteOr(interaction.ScaleX, fallbackTransform.ScaleX)), MinimumScale, MaximumScale);
        var scaleY = Math.Clamp(Math.Abs(FiniteOr(interaction.ScaleY, fallbackTransform.ScaleY)), MinimumScale, MaximumScale);
        var rotation = FiniteOr(interaction.Rotation, fallbackTransform.Rotation);
        (scaleX, scaleY) = ClampScales(bounds, scaleX, scaleY, rotation);

        var (offsetXPercent, offsetYPercent) = ClampOffsets(
            bounds,
            interaction.OffsetXPercent,
            interaction.OffsetYPercent,
            scaleX,
            scaleY,
            rotation,
            constrainRootFully);
        return interaction with
        {
            OffsetXPercent = offsetXPercent,
            OffsetYPercent = offsetYPercent,
            ScaleX = scaleX,
            ScaleY = scaleY,
            Rotation = rotation
        };
    }

    public static MacCanvasInteraction ConstrainDrag(WMDesignBounds bounds, MacCanvasInteraction interaction)
    {
        ArgumentNullException.ThrowIfNull(bounds);
        ArgumentNullException.ThrowIfNull(interaction);
        if (!string.Equals(bounds.ControlId, interaction.ControlId, StringComparison.Ordinal))
            throw new ArgumentException("交互目标与边界不匹配。", nameof(interaction));
        if (!string.Equals(interaction.Kind, "drag", StringComparison.Ordinal)
            || bounds.ParentWidth <= 0
            || bounds.ParentHeight <= 0)
            return interaction;

        return ConstrainTransform(bounds, interaction);
    }

    public static (double ScaleX, double ScaleY) ClampScales(
        WMDesignBounds bounds,
        double scaleX,
        double scaleY,
        double rotation)
    {
        ArgumentNullException.ThrowIfNull(bounds);
        if (bounds.ParentId is null || bounds.ParentWidth <= 0 || bounds.ParentHeight <= 0)
            return (scaleX, scaleY);

        var fallbackTransform = bounds.Transform ?? new WMTransform();
        scaleX = Math.Clamp(Math.Abs(FiniteOr(scaleX, fallbackTransform.ScaleX)), MinimumScale, MaximumScale);
        scaleY = Math.Clamp(Math.Abs(FiniteOr(scaleY, fallbackTransform.ScaleY)), MinimumScale, MaximumScale);
        var radians = FiniteOr(rotation, fallbackTransform.Rotation) * Math.PI / 180d;
        var cosine = Math.Abs(Math.Cos(radians));
        var sine = Math.Abs(Math.Sin(radians));
        var rotatedWidth = cosine * bounds.Width * scaleX + sine * bounds.Height * scaleY;
        var rotatedHeight = sine * bounds.Width * scaleX + cosine * bounds.Height * scaleY;
        if (rotatedWidth <= 0 || rotatedHeight <= 0)
            return (scaleX, scaleY);

        var fit = Math.Min(
            1d,
            Math.Min(bounds.ParentWidth / rotatedWidth, bounds.ParentHeight / rotatedHeight));
        if (!double.IsFinite(fit) || fit <= 0)
            return (scaleX, scaleY);

        return (
            Math.Max(MinimumScale, scaleX * fit),
            Math.Max(MinimumScale, scaleY * fit));
    }

    public static (double OffsetXPercent, double OffsetYPercent) ClampOffsets(
        WMDesignBounds bounds,
        double offsetXPercent,
        double offsetYPercent,
        double scaleX,
        double scaleY,
        double rotation,
        bool constrainRootFully = false)
    {
        ArgumentNullException.ThrowIfNull(bounds);
        if (bounds.ParentWidth <= 0 || bounds.ParentHeight <= 0)
            return (offsetXPercent, offsetYPercent);

        var fallbackTransform = bounds.Transform ?? new WMTransform();
        offsetXPercent = FiniteOr(offsetXPercent, fallbackTransform.OffsetXPercent);
        offsetYPercent = FiniteOr(offsetYPercent, fallbackTransform.OffsetYPercent);
        scaleX = Math.Abs(FiniteOr(scaleX, fallbackTransform.ScaleX));
        scaleY = Math.Abs(FiniteOr(scaleY, fallbackTransform.ScaleY));
        rotation = FiniteOr(rotation, fallbackTransform.Rotation) * Math.PI / 180d;

        var cosine = Math.Abs(Math.Cos(rotation));
        var sine = Math.Abs(Math.Sin(rotation));
        var halfWidth = (cosine * bounds.Width * scaleX + sine * bounds.Height * scaleY) / 2d;
        var halfHeight = (sine * bounds.Width * scaleX + cosine * bounds.Height * scaleY) / 2d;
        var baseCenterX = bounds.X + bounds.Width / 2d;
        var baseCenterY = bounds.Y + bounds.Height / 2d;
        var desiredCenterX = baseCenterX + bounds.ParentWidth * offsetXPercent / 100d;
        var desiredCenterY = baseCenterY + bounds.ParentHeight * offsetYPercent / 100d;
        var centerX = bounds.ParentId is null && !constrainRootFully
            ? ClampRootCenter(desiredCenterX, halfWidth, bounds.ParentWidth)
            : ClampCenter(desiredCenterX, halfWidth, bounds.ParentWidth);
        var centerY = bounds.ParentId is null && !constrainRootFully
            ? ClampRootCenter(desiredCenterY, halfHeight, bounds.ParentHeight)
            : ClampCenter(desiredCenterY, halfHeight, bounds.ParentHeight);

        return (
            (centerX - baseCenterX) / bounds.ParentWidth * 100d,
            (centerY - baseCenterY) / bounds.ParentHeight * 100d);
    }

    private static double ClampCenter(double center, double halfExtent, double parentExtent)
    {
        if (!double.IsFinite(center) || !double.IsFinite(halfExtent) || parentExtent <= 0)
            return parentExtent / 2d;
        return halfExtent * 2d >= parentExtent
            ? parentExtent / 2d
            : Math.Clamp(center, halfExtent, parentExtent - halfExtent);
    }

    private static double ClampRootCenter(double center, double halfExtent, double parentExtent)
    {
        if (!double.IsFinite(center) || !double.IsFinite(halfExtent) || parentExtent <= 0)
            return parentExtent / 2d;
        var minimumVisible = Math.Min(24d, Math.Max(0, halfExtent));
        return Math.Clamp(
            center,
            minimumVisible - halfExtent,
            parentExtent - minimumVisible + halfExtent);
    }

    private static double FiniteOr(double value, double fallback) => double.IsFinite(value) ? value : fallback;
}

public static class MacCanvasFlowLayout
{
    public sealed record DropResult(
        int Index,
        double Left,
        double Top,
        double Right,
        double Bottom);

    public static int GetDropIndex(
        WMContainer parent,
        IWMControl control,
        WMDesignBounds draggedBounds,
        MacCanvasInteraction interaction,
        IReadOnlyList<WMDesignBounds> bounds)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(draggedBounds);
        ArgumentNullException.ThrowIfNull(interaction);
        ArgumentNullException.ThrowIfNull(bounds);

        var originalIndex = parent.Controls.IndexOf(control);
        if (originalIndex < 0) return 0;

        var byId = bounds.ToDictionary(item => item.ControlId, StringComparer.Ordinal);
        var horizontal = parent.Orientation == Orientation.Horizontal;
        var parentExtent = horizontal ? draggedBounds.ParentWidth : draggedBounds.ParentHeight;
        var offsetPercent = horizontal ? interaction.OffsetXPercent : interaction.OffsetYPercent;
        var dropCenter = (horizontal ? draggedBounds.X + draggedBounds.Width / 2d : draggedBounds.Y + draggedBounds.Height / 2d)
            + parentExtent * offsetPercent / 100d;
        if (!double.IsFinite(dropCenter)) return originalIndex;

        var index = 0;
        foreach (var sibling in parent.Controls)
        {
            if (ReferenceEquals(sibling, control)) continue;
            if (!byId.TryGetValue(sibling.ID, out var siblingBounds))
                return originalIndex;

            var transform = siblingBounds.Transform ?? new WMTransform();
            var siblingCenter = horizontal
                ? siblingBounds.X + siblingBounds.Width / 2d + siblingBounds.ParentWidth * transform.OffsetXPercent / 100d
                : siblingBounds.Y + siblingBounds.Height / 2d + siblingBounds.ParentHeight * transform.OffsetYPercent / 100d;
            if (dropCenter < siblingCenter) return index;
            index++;
        }

        return index;
    }

    /// <summary>
    /// Resolves a flow-layout drag in two phases.  The insertion index is based
    /// on the dragged component's visual center; margins are then calculated
    /// from the component's position in that new order.  Calculating a margin
    /// from the old position would make every cross-over jump by the width or
    /// height of the sibling that was crossed.
    /// </summary>
    public static DropResult ResolveDrop(
        WMContainer parent,
        IWMControl control,
        WMDesignBounds draggedBounds,
        MacCanvasInteraction interaction,
        IReadOnlyList<WMDesignBounds> bounds)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(draggedBounds);
        ArgumentNullException.ThrowIfNull(interaction);
        ArgumentNullException.ThrowIfNull(bounds);

        var index = GetDropIndex(parent, control, draggedBounds, interaction, bounds);
        var orderedControls = parent.Controls
            .Where(item => !ReferenceEquals(item, control))
            .ToList();
        index = Math.Clamp(index, 0, orderedControls.Count);
        orderedControls.Insert(index, control);

        var predicted = GetVisualPosition(parent, orderedControls, control, draggedBounds, bounds);
        var desiredX = draggedBounds.X + draggedBounds.ParentWidth * interaction.OffsetXPercent / 100d;
        var desiredY = draggedBounds.Y + draggedBounds.ParentHeight * interaction.OffsetYPercent / 100d;
        var deltaX = FiniteOr(desiredX - predicted.X, 0);
        var deltaY = FiniteOr(desiredY - predicted.Y, 0);

        var left = control.Margin.Left;
        var top = control.Margin.Top;
        var right = control.Margin.Right;
        var bottom = control.Margin.Bottom;
        ApplyHorizontalMarginOffset(ref left, ref right, deltaX, draggedBounds.ParentWidth);

        if (parent.Orientation == Orientation.Horizontal)
        {
            ApplyPairedMarginOffset(ref top, ref bottom, deltaY, draggedBounds.ParentHeight);
        }
        else if (parent.VerticalAlignment == VerticalAlignment.Center)
        {
            // In centered vertical flow, Top moves this component forward and
            // Bottom advances the following cursor back.  Moving both equally
            // preserves the surrounding siblings while adjusting this item.
            var minimumExtent = Math.Min(draggedBounds.ParentWidth, draggedBounds.ParentHeight);
            var amount = ToPercent(deltaY, minimumExtent);
            top += amount;
            bottom += amount;
        }
        else
        {
            ApplyPairedMarginOffset(ref top, ref bottom, deltaY, draggedBounds.ParentHeight);
        }

        return new DropResult(
            index,
            ClampMargin(left),
            ClampMargin(top),
            ClampMargin(right),
            ClampMargin(bottom));
    }

    /// <summary>
    /// V2 counterpart of <see cref="ResolveDrop"/>.  The first phase derives an
    /// insertion slot from Flex's visual order (including reverse directions).
    /// Only after that slot is known do we calculate the residual four-way
    /// margin, in canvas-short-edge percent.  This prevents a cross-over from
    /// being interpreted as a giant margin on the old sibling order.
    /// </summary>
    public static DropResult ResolveV2Drop(
        WMContainer parent,
        IWMControl control,
        WMDesignBounds draggedBounds,
        MacCanvasInteraction interaction,
        IReadOnlyList<WMDesignBounds> bounds,
        double canvasShortEdge)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(draggedBounds);
        ArgumentNullException.ThrowIfNull(interaction);
        ArgumentNullException.ThrowIfNull(bounds);

        var flowWithout = parent.Controls
            .Where(item => !ReferenceEquals(item, control) && item.Style.Position == WMPosition.Static)
            .ToList();
        var insertion = GetV2FlowInsertion(parent, control, draggedBounds, interaction, bounds, flowWithout);
        insertion = Math.Clamp(insertion, 0, flowWithout.Count);
        flowWithout.Insert(insertion, control);

        var byId = bounds.ToDictionary(item => item.ControlId, StringComparer.Ordinal);
        var predicted = GetV2VisualPosition(parent, flowWithout, control, draggedBounds, byId, canvasShortEdge);
        var desiredX = draggedBounds.X + draggedBounds.ParentWidth * interaction.OffsetXPercent / 100d;
        var desiredY = draggedBounds.Y + draggedBounds.ParentHeight * interaction.OffsetYPercent / 100d;
        var deltaX = FiniteOr(desiredX - predicted.X, 0);
        var deltaY = FiniteOr(desiredY - predicted.Y, 0);

        var left = control.Style.Margin.Left;
        var top = control.Style.Margin.Top;
        var right = control.Style.Margin.Right;
        var bottom = control.Style.Margin.Bottom;
        ApplyV2PairedMarginOffset(ref left, ref right, deltaX, canvasShortEdge);
        ApplyV2PairedMarginOffset(ref top, ref bottom, deltaY, canvasShortEdge);

        // WMControlTree.Move uses the full Children list. Locate the next flow
        // sibling in that list so absolute decorative nodes keep their own
        // z-index placement and never become part of the visual ordering.
        var fullWithout = parent.Controls.Where(item => !ReferenceEquals(item, control)).ToList();
        var nextFlow = insertion < flowWithout.Count - 1 ? flowWithout[insertion + 1] : null;
        var fullIndex = nextFlow is null
            ? fullWithout.Count
            : fullWithout.IndexOf(nextFlow);

        return new DropResult(
            Math.Max(0, fullIndex),
            ClampV2Margin(left),
            ClampV2Margin(top),
            ClampV2Margin(right),
            ClampV2Margin(bottom));
    }

    /// <summary>
    /// Computes the exact post-drop bounds of all flow children inside <paramref name="parent"/>
    /// using the authoritative <see cref="WMLayoutEngine.ArrangeContainer"/> solver so live drag
    /// preview matches the final released position with zero jump.
    /// </summary>
    public static Dictionary<string, WMDesignBounds> PreviewV2DropLayout(
        WMContainer parent,
        IWMControl control,
        WMDesignBounds draggedBounds,
        DropResult drop,
        IReadOnlyList<WMDesignBounds> bounds,
        double canvasShortEdge)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(draggedBounds);
        ArgumentNullException.ThrowIfNull(drop);
        ArgumentNullException.ThrowIfNull(bounds);

        var byId = bounds.ToDictionary(item => item.ControlId, StringComparer.Ordinal);
        var reordered = parent.Controls.Where(item => !ReferenceEquals(item, control)).ToList();
        var insertAt = Math.Clamp(drop.Index, 0, reordered.Count);
        reordered.Insert(insertAt, control);

        var savedMargin = control.Style.Margin;
        var probeMargin = new WMThickness(drop.Left, drop.Top, drop.Right, drop.Bottom);
        var result = new Dictionary<string, WMDesignBounds>(StringComparer.Ordinal);
        try
        {
            control.Style.Margin = probeMargin;
            var probeParent = new WMContainer
            {
                ID = parent.ID,
                Style = parent.Style
            };
            probeParent.Controls.AddRange(reordered);

            var arranged = WMLayoutEngine.ArrangeContainer(
                probeParent,
                draggedBounds.ParentWidth,
                draggedBounds.ParentHeight,
                canvasShortEdge,
                item => byId.TryGetValue(item.ID, out var rendered)
                    ? new WMMeasuredSize(rendered.Width, rendered.Height, rendered.Height)
                    : WMMeasuredSize.FromControl(item));

            foreach (var child in reordered)
            {
                if (child.Style.Position != WMPosition.Static) continue;
                if (arranged.Find(child.ID) is not { } node) continue;
                var existing = byId.GetValueOrDefault(child.ID);
                result[child.ID] = new WMDesignBounds(
                    child.ID,
                    parent.ID,
                    existing?.ControlType ?? child.GetType().Name,
                    node.X,
                    node.Y,
                    node.Width,
                    node.Height,
                    draggedBounds.ParentWidth,
                    draggedBounds.ParentHeight,
                    new WMTransform(),
                    child.IsLocked,
                    child.Enabled);
            }
        }
        finally
        {
            control.Style.Margin = savedMargin;
        }

        return result;
    }

    /// <summary>
    /// Persists the result of a direct flow drag. V2 writes only Style.Margin;
    /// legacy templates keep using their legacy margin. Keeping this operation
    /// beside drop resolution makes mobile and desktop commits identical and
    /// gives the render-affecting mutation a focused test seam.
    /// </summary>
    public static bool ApplyDrop(
        WMCanvas canvas,
        WMContainer parent,
        IWMControl control,
        DropResult drop)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(drop);

        if (!Watermark.Razor.Workspace.WMControlTree.Move(canvas, control.ID, parent.ID, drop.Index))
            return false;

        var margin = canvas.LayoutSchemaVersion >= WMLayoutMigration.V2SchemaVersion
            ? control.Style.Margin
            : control.Margin;
        margin.Left = drop.Left;
        margin.Top = drop.Top;
        margin.Right = drop.Right;
        margin.Bottom = drop.Bottom;
        return true;
    }

    private static int GetV2FlowInsertion(
        WMContainer parent,
        IWMControl control,
        WMDesignBounds draggedBounds,
        MacCanvasInteraction interaction,
        IReadOnlyList<WMDesignBounds> bounds,
        IReadOnlyList<IWMControl> flowWithout)
    {
        var byId = bounds.ToDictionary(item => item.ControlId, StringComparer.Ordinal);
        var horizontal = parent.Style.FlexDirection == Orientation.Horizontal;
        var extent = horizontal ? draggedBounds.ParentWidth : draggedBounds.ParentHeight;
        var offset = horizontal ? interaction.OffsetXPercent : interaction.OffsetYPercent;
        var center = (horizontal ? draggedBounds.X + draggedBounds.Width / 2d : draggedBounds.Y + draggedBounds.Height / 2d)
            + extent * offset / 100d;
        if (!double.IsFinite(center)) return Math.Clamp(parent.Controls.IndexOf(control), 0, flowWithout.Count);

        var visual = parent.Style.FlexReverse ? flowWithout.Reverse().ToArray() : flowWithout.ToArray();
        for (var visualIndex = 0; visualIndex < visual.Length; visualIndex++)
        {
            if (!byId.TryGetValue(visual[visualIndex].ID, out var sibling)) continue;
            var siblingCenter = horizontal ? sibling.X + sibling.Width / 2d : sibling.Y + sibling.Height / 2d;
            if (center < siblingCenter)
                return parent.Style.FlexReverse ? flowWithout.Count - visualIndex : visualIndex;
        }

        return parent.Style.FlexReverse ? 0 : flowWithout.Count;
    }

    private static (double X, double Y) GetV2VisualPosition(
        WMContainer parent,
        IReadOnlyList<IWMControl> orderedFlow,
        IWMControl target,
        WMDesignBounds parentBounds,
        IReadOnlyDictionary<string, WMDesignBounds> byId,
        double canvasShortEdge)
    {
        // Use the authoritative WMLayoutEngine solver so Padding, Gap, FlexDirection, FlexReverse,
        // JustifyContent, AlignItems, WMFlex.Fill, and overflow shrinking match final layout 100%.
        var probeParent = new WMContainer
        {
            ID = parent.ID,
            Style = parent.Style
        };
        probeParent.Controls.AddRange(orderedFlow);

        var arranged = WMLayoutEngine.ArrangeContainer(
            probeParent,
            parentBounds.ParentWidth,
            parentBounds.ParentHeight,
            canvasShortEdge,
            item => byId.TryGetValue(item.ID, out var rendered)
                ? new WMMeasuredSize(rendered.Width, rendered.Height, rendered.Height)
                : WMMeasuredSize.FromControl(item));

        return arranged.Find(target.ID) is { } node
            ? (node.X, node.Y)
            : (parentBounds.X, parentBounds.Y);
    }

    private static void ApplyV2PairedMarginOffset(ref double leading, ref double trailing, double offset, double canvasShortEdge)
    {
        if (canvasShortEdge <= 0 || !double.IsFinite(offset) || Math.Abs(offset) < 1e-9)
            return;

        // In WMLayoutEngine.ArrangeFlow, adding +d to leading and -d to trailing preserves
        // (leading + trailing) so siblings and flex justification never drift, and shifts
        // the target node by exact (+1 * d * canvasUnit) on BOTH main and cross axes.
        var raw = offset / canvasShortEdge * 100d;
        var minDelta = Math.Max(-25d - leading, trailing - 25d);
        var maxDelta = Math.Min(25d - leading, trailing + 25d);
        var amount = minDelta <= maxDelta
            ? Math.Clamp(raw, minDelta, maxDelta)
            : Math.Clamp(raw, -25d, 25d);
        leading = ClampV2Margin(leading + amount);
        trailing = ClampV2Margin(trailing - amount);
    }

    private static double ClampV2Margin(double value) => Math.Clamp(double.IsFinite(value) ? value : 0, -25, 25);

    private static (double X, double Y) GetVisualPosition(
        WMContainer parent,
        IReadOnlyList<IWMControl> controls,
        IWMControl target,
        WMDesignBounds parentBounds,
        IReadOnlyList<WMDesignBounds> bounds)
    {
        var boundsById = bounds.ToDictionary(item => item.ControlId, StringComparer.Ordinal);
        var width = parentBounds.ParentWidth;
        var height = parentBounds.ParentHeight;
        var occupyX = 0d;
        var occupyY = 0d;

        foreach (var component in controls)
        {
            var (componentWidth, componentHeight, transform) = GetMetrics(component, boundsById);
            var x = 0d;
            var y = 0d;

            if (parent.Orientation == Orientation.Horizontal)
            {
                y = parent.VerticalAlignment switch
                {
                    VerticalAlignment.Top => 0,
                    VerticalAlignment.Bottom => height - componentHeight,
                    _ => (height - componentHeight) / 2d
                };
                y += (component.Margin.Top - component.Margin.Bottom) / 100d * height;

                if (parent.HorizontalAlignment == HorizontalAlignment.Left)
                {
                    x = occupyX + width * (component.Margin.Left - component.Margin.Right) / 100d;
                    occupyX = x + componentWidth;
                }
                else if (parent.HorizontalAlignment == HorizontalAlignment.Center)
                {
                    if (occupyX == 0)
                    {
                        // This deliberately mirrors WatermarkHelper's existing
                        // layout rule so the editor's post-drop margin matches
                        // the renderer, including old templates.
                        var totalWidth = controls.Sum(item => GetMetrics(item, boundsById).Width)
                            + controls.Sum(item => (item.Margin.Left + item.Margin.Right) / 100d * parent.HeightPercent);
                        occupyX = (width - totalWidth) / 2d;
                    }
                    x = occupyX + width * (component.Margin.Left - component.Margin.Right) / 100d;
                    occupyX = x + componentWidth;
                }
                else
                {
                    if (occupyX == 0) occupyX = width;
                    x = occupyX - componentWidth - width * (component.Margin.Right - component.Margin.Left) / 100d;
                    occupyX = x;
                }
            }
            else
            {
                x = parent.HorizontalAlignment switch
                {
                    HorizontalAlignment.Left => 0,
                    HorizontalAlignment.Right => width - componentWidth,
                    _ => (width - componentWidth) / 2d
                };
                x += (component.Margin.Left - component.Margin.Right) / 100d * width;

                if (parent.VerticalAlignment == VerticalAlignment.Top)
                {
                    y = height * (component.Margin.Top - component.Margin.Bottom) / 100d;
                    occupyY = componentHeight + y;
                }
                else if (parent.VerticalAlignment == VerticalAlignment.Center)
                {
                    var minimumExtent = Math.Min(height, width);
                    if (occupyY == 0)
                    {
                        var totalHeight = controls.Sum(item => GetMetrics(item, boundsById).Height)
                            + controls.Sum(item => (item.Margin.Top - item.Margin.Bottom) / 100d * minimumExtent);
                        occupyY = (height - totalHeight) / 2d;
                    }
                    occupyY += component.Margin.Top / 100d * minimumExtent;
                    y = occupyY;
                    occupyY = y + componentHeight - minimumExtent * component.Margin.Bottom / 100d;
                }
                else
                {
                    if (occupyY == 0) occupyY = height;
                    y = occupyY - componentHeight - height * (component.Margin.Bottom - component.Margin.Top) / 100d;
                    occupyY = y;
                }
            }

            if (ReferenceEquals(component, target))
                return (
                    x + width * transform.OffsetXPercent / 100d,
                    y + height * transform.OffsetYPercent / 100d);
        }

        return (parentBounds.X, parentBounds.Y);
    }

    private static (double Width, double Height, WMTransform Transform) GetMetrics(
        IWMControl control,
        IReadOnlyDictionary<string, WMDesignBounds> bounds)
    {
        if (bounds.TryGetValue(control.ID, out var rendered))
            return (rendered.Width, rendered.Height, rendered.Transform ?? control.Transform ?? new WMTransform());
        return (control.Width, control.Height, control.Transform ?? new WMTransform());
    }

    private static void ApplyHorizontalMarginOffset(ref double left, ref double right, double offset, double extent) =>
        ApplyPairedMarginOffset(ref left, ref right, offset, extent);

    private static void ApplyPairedMarginOffset(ref double leading, ref double trailing, double offset, double extent)
    {
        var amount = ToPercent(offset, extent) / 2d;
        leading += amount;
        trailing -= amount;
    }

    private static double ToPercent(double value, double extent) =>
        extent > 0 && double.IsFinite(value) ? value / extent * 100d : 0;

    private static double ClampMargin(double value) =>
        Math.Clamp(double.IsFinite(value) ? value : 0, -100, 100);

    private static double FiniteOr(double value, double fallback) => double.IsFinite(value) ? value : fallback;
}

public static partial class MacCanvasTransform
{
    private const double MinimumScale = 0.1;
    private const double MaximumScale = 4;

    public static void Apply(IWMControl control, MacCanvasInteraction interaction)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(interaction);
        if (!string.Equals(control.ID, interaction.ControlId, StringComparison.Ordinal))
            throw new ArgumentException("交互目标与控件不匹配。", nameof(interaction));

        var transform = control.Style.Position == WMPosition.Absolute
            ? control.Style.Transform
            : control.EnsureTransform();
        ApplyTo(transform, interaction);
        if (control.Style.Position != WMPosition.Absolute && control is WMContainer container)
            container.Angle = (int)Math.Round(transform.Rotation);
    }

    /// <summary>
    /// Folds <see cref="WMTransform.OffsetXPercent"/> and <see cref="WMTransform.OffsetYPercent"/>
    /// into an Absolute node's active layout anchor (<c>Left</c>/<c>Right</c>, <c>Top</c>/<c>Bottom</c>)
    /// while preserving existing <c>Right</c>-only or <c>Bottom</c>-only anchoring and keeping
    /// the visual position on canvas unchanged.
    /// </summary>
    public static bool FoldOffsetIntoAnchor(IWMControl control, WMDesignBounds? bounds = null)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (control.Style.Position != WMPosition.Absolute || control.Style.Constraints is not null) return false;
        var transform = control.Style.Transform;
        var dx = double.IsFinite(transform.OffsetXPercent) ? transform.OffsetXPercent : 0d;
        var dy = double.IsFinite(transform.OffsetYPercent) ? transform.OffsetYPercent : 0d;
        if (Math.Abs(dx) < 1e-9 && Math.Abs(dy) < 1e-9) return false;

        if (Math.Abs(dx) >= 1e-9)
        {
            if (control.Style.Right is not null && control.Style.Left is null)
            {
                control.Style.Right = WMStyleLength.Percent(Math.Clamp(control.Style.Right.Value - dx, -25, 125));
            }
            else
            {
                var baseLeft = control.Style.Left?.Value
                    ?? (bounds is { ParentWidth: > 0 } ? bounds.X / bounds.ParentWidth * 100d : 0d);
                control.Style.Left = WMStyleLength.Percent(Math.Clamp(baseLeft + dx, -25, 125));
                control.Style.Right = null;
            }
            transform.OffsetXPercent = 0;
        }

        if (Math.Abs(dy) >= 1e-9)
        {
            if (control.Style.Bottom is not null && control.Style.Top is null)
            {
                control.Style.Bottom = WMStyleLength.Percent(Math.Clamp(control.Style.Bottom.Value - dy, -25, 125));
            }
            else
            {
                var baseTop = control.Style.Top?.Value
                    ?? (bounds is { ParentHeight: > 0 } ? bounds.Y / bounds.ParentHeight * 100d : 0d);
                control.Style.Top = WMStyleLength.Percent(Math.Clamp(baseTop + dy, -25, 125));
                control.Style.Bottom = null;
            }
            transform.OffsetYPercent = 0;
        }

        return true;
    }

    /// <summary>
    /// Applies a visual transform to a V2 flow node without removing it from
    /// Flex. Its original slot remains occupied, so moving the node cannot
    /// reflow siblings or change the parent's measured size.
    /// </summary>
    public static void ApplyFlow(IWMControl control, MacCanvasInteraction interaction)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(interaction);
        if (!string.Equals(control.ID, interaction.ControlId, StringComparison.Ordinal))
            throw new ArgumentException("交互目标与控件不匹配。", nameof(interaction));

        ApplyTo(control.Style.Transform, interaction);
    }

    private static void ApplyTo(WMTransform transform, MacCanvasInteraction interaction)
    {
        transform.OffsetXPercent = ClampFinite(interaction.OffsetXPercent, transform.OffsetXPercent, -100, 100);
        transform.OffsetYPercent = ClampFinite(interaction.OffsetYPercent, transform.OffsetYPercent, -100, 100);
        transform.ScaleX = ClampFinite(interaction.ScaleX, transform.ScaleX, MinimumScale, MaximumScale);
        transform.ScaleY = ClampFinite(interaction.ScaleY, transform.ScaleY, MinimumScale, MaximumScale);
        transform.Rotation = double.IsFinite(interaction.Rotation)
            ? interaction.Rotation
            : transform.Rotation;
    }

    private static double ClampFinite(double value, double fallback, double minimum, double maximum) =>
        Math.Clamp(double.IsFinite(value) ? value : fallback, minimum, maximum);
}

public static class MacCanvasResize
{
    private const double MinimumLayoutPixels = 0.01;
    private const double MinimumFontSize = 0.1;
    private const double MaximumFontSize = 25;
    private const int ConstrainedLayoutDigits = 9;
    private const double NestedFitTolerance = 0.0001;
    private const double ResizeFeedbackThresholdDip = 3;

    public static (double Width, double Height)? FindSteppedCornerCorrection(
        WMDesignBounds bounds, MacCanvasInteraction interaction, double viewportScale)
    {
        // A corner dragged along one layout axis must keep the other size
        // and stay at the same limit as the pointer travels past the edge.
        if (IsStationaryViewportLength(interaction.Width, bounds.Width, viewportScale)
            || IsStationaryViewportLength(interaction.Height, bounds.Height, viewportScale))
            return null;

        var width = RoundViewportLength(interaction.Width, viewportScale);
        var height = RoundViewportLength(interaction.Height, viewportScale);
        var fitted = ConstrainNestedSize(bounds, interaction with { Width = width, Height = height },
            textCornerInset: null, normalizeParentLimit: true, stationaryWidth: false, stationaryHeight: false,
            preservePerpendicularSize: false);

        // The original repeats the resize once if laying out the proxy changed
        // a requested viewport length by more than three DIP.
        var widthChange = fitted.Width - width;
        var heightChange = fitted.Height - height;
        if (Math.Abs(widthChange) * viewportScale <= ResizeFeedbackThresholdDip) widthChange = 0;
        if (Math.Abs(heightChange) * viewportScale <= ResizeFeedbackThresholdDip) heightChange = 0;
        return widthChange == 0 && heightChange == 0 ? null : (widthChange, heightChange);
    }

    public static (double Width, double Height, double OriginX, double OriginY)? FindSteppedSideCorrection(
        WMDesignBounds bounds, MacCanvasInteraction interaction, double viewportScale, double minimumViewportLength,
        bool includePerpendicularAxis)
    {
        var directionX = interaction.Handle == "w" ? -1 : interaction.Handle == "e" ? 1 : 0;
        var directionY = interaction.Handle == "n" ? -1 : interaction.Handle == "s" ? 1 : 0;
        var (width, height, originX, originY) = GetSteppedSideRequest(bounds, interaction, viewportScale, minimumViewportLength);
        if (ResizeFitsParent(bounds, directionX, directionY, width, height)) return null;
        var preview = PreviewSteppedResize(bounds, interaction, viewportScale, minimumViewportLength, constrainPosition: true);
        var widthChange = directionX != 0 || includePerpendicularAxis ? preview.Width - width : 0;
        var heightChange = directionY != 0 || includePerpendicularAxis ? preview.Height - height : 0;
        if (Math.Abs(widthChange) * viewportScale <= ResizeFeedbackThresholdDip) widthChange = 0;
        if (Math.Abs(heightChange) * viewportScale <= ResizeFeedbackThresholdDip) heightChange = 0;
        if (widthChange == 0 && heightChange == 0) return null;

        // Moveable's second anchor calculation uses the translated proxy from
        // the first pass. Carry its residual translation into the final origin.
        return (widthChange, heightChange,
            originX - (preview.X - bounds.X), originY - (preview.Y - bounds.Y));
    }

    public static bool StartsInsideParent(WMDesignBounds bounds) =>
        ResizeFitsParent(bounds, 0, 0, bounds.Width, bounds.Height);

    public static (double Width, double Height, double OriginX, double OriginY) GetSteppedSideRequest(
        WMDesignBounds bounds, MacCanvasInteraction interaction, double viewportScale, double minimumViewportLength)
    {
        var directionX = interaction.Handle == "w" ? -1 : interaction.Handle == "e" ? 1 : 0;
        var directionY = interaction.Handle == "n" ? -1 : interaction.Handle == "s" ? 1 : 0;
        var minimum = minimumViewportLength / viewportScale;
        var width = Math.Max(minimum, RoundViewportLength(interaction.Width, viewportScale));
        var height = Math.Max(minimum, RoundViewportLength(interaction.Height, viewportScale));
        var (centerX, centerY) = ResizeCenterDelta(bounds, directionX, directionY, width, height);
        return (width, height, centerX - (width - bounds.Width) / 2, centerY - (height - bounds.Height) / 2);
    }

    public static WMDesignBounds PreviewSteppedResize(
        WMDesignBounds bounds, MacCanvasInteraction interaction, double viewportScale, double minimumViewportLength,
        bool constrainPosition = false, bool stepBothAxes = true,
        (double M11, double M12, double M21, double M22)? parentInverse = null) =>
        PreviewSteppedResize(bounds, interaction, viewportScale, minimumViewportLength,
            out _, constrainPosition, stepBothAxes, parentInverse);

    public static WMDesignBounds PreviewSteppedResize(
        WMDesignBounds bounds, MacCanvasInteraction interaction, double viewportScale, double minimumViewportLength,
        out bool projectedOrigin, bool constrainPosition = false, bool stepBothAxes = true,
        (double M11, double M12, double M21, double M22)? parentInverse = null,
        (double X, double Y)? originAdjustment = null)
    {
        projectedOrigin = false;
        var handle = interaction.Handle ?? string.Empty;
        var directionX = handle.Contains('w') ? -1 : handle.Contains('e') ? 1 : 0;
        var directionY = handle.Contains('n') ? -1 : handle.Contains('s') ? 1 : 0;
        // Moveable steps both box axes for containers and logos. Resizing a line preserves its thickness.
        var width = !stepBothAxes && directionX == 0 ? bounds.Width
            : Math.Max(minimumViewportLength / viewportScale, RoundViewportLength(interaction.Width, viewportScale));
        var height = !stepBothAxes && directionY == 0 ? bounds.Height
            : Math.Max(minimumViewportLength / viewportScale, RoundViewportLength(interaction.Height, viewportScale));
        var constrained = ConstrainNestedSize(bounds, interaction with { Width = width, Height = height },
            textCornerInset: null, normalizeParentLimit: true, stationaryWidth: false, stationaryHeight: false,
            preservePerpendicularSize: !stepBothAxes);
        if (!stepBothAxes)
        {
            if (directionX != 0 && constrained.Width != width)
                constrained = constrained with { Width = FitLineViewportLength(constrained.Width, viewportScale) };
            else if (directionY != 0 && constrained.Height != height)
                constrained = constrained with { Height = FitLineViewportLength(constrained.Height, viewportScale) };
        }
        var (centerX, centerY) = ResizeCenterDelta(bounds, directionX, directionY, constrained.Width, constrained.Height);
        var halfWidthChange = (constrained.Width - bounds.Width) / 2;
        var halfHeightChange = (constrained.Height - bounds.Height) / 2;
        if ((parentInverse is not null || originAdjustment is not null) && constrained.Width == width && constrained.Height == height)
        {
            // Moveable projects the live origin delta through the parent axes.
            // A size limited by the parent uses its directly calculated anchor.
            var originX = centerX - halfWidthChange + (originAdjustment?.X ?? 0);
            var originY = centerY - halfHeightChange + (originAdjustment?.Y ?? 0);
            if (parentInverse is { } projection)
                (originX, originY) = (originX * projection.M11 + originY * projection.M21,
                    originX * projection.M12 + originY * projection.M22);
            centerX = originX + halfWidthChange;
            centerY = originY + halfHeightChange;
            projectedOrigin = true;
        }
        if (constrainPosition)
        {
            var positioned = ConstrainNestedPosition(bounds, constrained with { CenterDeltaX = centerX, CenterDeltaY = centerY },
                constrained.Width, constrained.Height);
            (centerX, centerY) = (positioned.CenterDeltaX, positioned.CenterDeltaY);
        }
        return bounds with
        {
            X = bounds.X + centerX - halfWidthChange,
            Y = bounds.Y + centerY - halfHeightChange,
            Width = constrained.Width,
            Height = constrained.Height
        };
    }

    public static MacCanvasInteraction Apply(
        IWMControl control,
        WMDesignBounds bounds,
        MacCanvasInteraction interaction) => Apply(control, bounds, interaction, textCornerInset: null, normalizeParentLimit: false);

    public static MacCanvasInteraction Apply(
        IWMControl control,
        WMDesignBounds bounds,
        MacCanvasInteraction interaction,
        double? textCornerInset,
        bool normalizeParentLimit,
        double resizeViewportScale = 0,
        (double X, double Y)? projectedOrigin = null,
        WMCanvas? constraintCanvas = null,
        IReadOnlyList<WMDesignBounds>? constraintBounds = null)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(bounds);
        ArgumentNullException.ThrowIfNull(interaction);
        if (!string.Equals(control.ID, interaction.ControlId, StringComparison.Ordinal)
            || !string.Equals(bounds.ControlId, interaction.ControlId, StringComparison.Ordinal))
            throw new ArgumentException("交互目标与尺寸边界不匹配。", nameof(interaction));
        if (!string.Equals(interaction.Kind, "resize", StringComparison.Ordinal))
            throw new ArgumentException("原生尺寸策略只能处理 Resize。", nameof(interaction));
        if (bounds.ParentWidth <= 0 || bounds.ParentHeight <= 0)
            throw new ArgumentException("父坐标系尺寸无效。", nameof(bounds));

        var handle = interaction.Handle ?? string.Empty;
        var changesWidth = handle.Contains('e') || handle.Contains('w');
        var changesHeight = handle.Contains('n') || handle.Contains('s');
        var requestedWidth = Math.Max(
            MinimumLayoutPixels,
            double.IsFinite(interaction.Width) ? interaction.Width : bounds.Width);
        var requestedHeight = Math.Max(
            MinimumLayoutPixels,
            double.IsFinite(interaction.Height) ? interaction.Height : bounds.Height);
        if (control is WMLine { Orientation: Orientation.Horizontal })
            requestedHeight = bounds.Height;
        else if (control is WMLine)
            requestedWidth = bounds.Width;

        var stationaryWidth = false;
        var stationaryHeight = false;
        var lockedLogoCorner = interaction.KeepAspectRatio && changesWidth && changesHeight;
        var textWidthHandle = control is WMText && changesWidth && !changesHeight;
        if (resizeViewportScale > 0 && (control is WMContainer || control is WMLogo && !lockedLogoCorner || textWidthHandle))
        {
            stationaryWidth = IsStationaryViewportLength(requestedWidth, bounds.Width, resizeViewportScale);
            stationaryHeight = IsStationaryViewportLength(requestedHeight, bounds.Height, resizeViewportScale);
            var pixelWidth = RoundViewportLength(requestedWidth, resizeViewportScale);
            var pixelHeight = RoundViewportLength(requestedHeight, resizeViewportScale);
            if (changesWidth) requestedWidth = pixelWidth;
            if (changesHeight) requestedHeight = pixelHeight;

            // Moveable rounds the viewport box before calculating its fixed anchor.
            // Side handles preserve the saved size on the perpendicular axis.
            var (centerX, centerY) = ResizeCenterDelta(bounds,
                handle.Contains('w') ? -1 : changesWidth ? 1 : 0,
                handle.Contains('n') ? -1 : changesHeight ? 1 : 0,
                requestedWidth, requestedHeight);
            interaction = interaction with
            {
                CenterDeltaX = centerX + (requestedWidth - pixelWidth) / 2,
                CenterDeltaY = centerY + (requestedHeight - pixelHeight) / 2
            };
        }
        var appliedInteraction = ConstrainNestedSize(
            bounds,
            interaction with { Width = requestedWidth, Height = requestedHeight },
            control is WMText && changesWidth && changesHeight ? textCornerInset : null,
            normalizeParentLimit,
            stationaryWidth,
            stationaryHeight,
            preservePerpendicularSize: normalizeParentLimit && changesWidth != changesHeight && control is (WMContainer or WMLogo));
        if (normalizeParentLimit && resizeViewportScale > 0 && control is WMLine lineControl)
        {
            if (lineControl.Orientation == Orientation.Horizontal && appliedInteraction.Width != requestedWidth)
                appliedInteraction = appliedInteraction with { Width = FitLineViewportLength(appliedInteraction.Width, resizeViewportScale) };
            else if (lineControl.Orientation == Orientation.Vertical && appliedInteraction.Height != requestedHeight)
                appliedInteraction = appliedInteraction with { Height = FitLineViewportLength(appliedInteraction.Height, resizeViewportScale) };
        }
        var normalizeAnchor = normalizeParentLimit && (appliedInteraction.Width != requestedWidth || appliedInteraction.Height != requestedHeight);
        requestedWidth = appliedInteraction.Width;
        requestedHeight = appliedInteraction.Height;

        switch (control)
        {
            case WMContainer:
                if (changesWidth) SetWidth(control, requestedWidth, bounds.ParentWidth);
                if (changesHeight) SetHeight(control, requestedHeight, bounds.ParentHeight);
                break;
            case WMLogo:
            {
                // Moveable already applies the corner ratio and minimum size
                // to the live proxy. Persist those exact dimensions so the
                // authoritative frame cannot jump after pointer-up.
                if (changesWidth) SetWidth(control, requestedWidth, bounds.ParentWidth);
                if (changesHeight) SetHeight(control, requestedHeight, bounds.ParentHeight);
                break;
            }
            case WMText text:
                if (changesWidth && changesHeight)
                {
                    var ratio = double.IsFinite(appliedInteraction.ResizeRatio) && appliedInteraction.ResizeRatio > 0
                        ? appliedInteraction.ResizeRatio
                        : requestedWidth / Math.Max(bounds.Width, MinimumLayoutPixels);
                    text.FontSize = Math.Clamp(
                        text.FontSize * (double.IsFinite(ratio) ? ratio : 1d),
                        MinimumFontSize,
                        MaximumFontSize);
                    if (!text.Style.Width.IsAuto)
                        SetWidth(text, requestedWidth, bounds.ParentWidth);
                }
                else if (changesWidth)
                {
                    SetWidth(text, requestedWidth, bounds.ParentWidth);
                }
                text.Style.Height = WMStyleLength.Auto();
                break;
            case WMLine line when line.Orientation == Orientation.Horizontal:
                if (changesWidth)
                    line.LengthPercent = Math.Max(MinimumLayoutPixels, requestedWidth)
                        / bounds.ParentWidth * 100d;
                break;
            case WMLine line:
                if (changesHeight)
                    line.LengthPercent = Math.Max(MinimumLayoutPixels, requestedHeight)
                        / bounds.ParentHeight * 100d;
                break;
            default:
                throw new InvalidOperationException($"不支持调整 {control.GetType().Name} 的原生尺寸。");
        }

        appliedInteraction = control is WMLine
            ? ResolveLineAnchorInteraction(
                bounds,
                appliedInteraction,
                requestedWidth,
                requestedHeight)
            : appliedInteraction;
        if (control.Style.Position == WMPosition.Absolute)
        {
            if (control is WMContainer or WMLogo && bounds.ParentId is not null
                && !normalizeAnchor && projectedOrigin is { } origin)
            {
                // Keep the held box's projected origin with the precise saved dimensions.
                appliedInteraction = appliedInteraction with
                {
                    CenterDeltaX = origin.X - bounds.X + (requestedWidth - bounds.Width) / 2,
                    CenterDeltaY = origin.Y - bounds.Y + (requestedHeight - bounds.Height) / 2
                };
            }
            appliedInteraction = ConstrainNestedPosition(
                bounds,
                appliedInteraction,
                requestedWidth,
                requestedHeight);
            if (constraintCanvas?.LayoutSchemaVersion >= WMLayoutMigration.V3SchemaVersion)
                MacCanvasTransform.ApplyV3Resize(constraintCanvas, control, bounds, constraintBounds ?? [],
                    requestedWidth, requestedHeight, appliedInteraction.CenterDeltaX, appliedInteraction.CenterDeltaY,
                    changesWidth, changesHeight);
            else
                ApplyAnchorPosition(control, bounds, appliedInteraction, requestedWidth, requestedHeight, normalizeAnchor);
        }

        var appliedWidth = ResolvePixels(control.Style.Width, bounds.ParentWidth, requestedWidth);
        var appliedHeight = ResolvePixels(control.Style.Height, bounds.ParentHeight, requestedHeight);
        return appliedInteraction with
        {
            Width = appliedWidth,
            Height = appliedHeight,
            ScaleX = control.Style.Transform.ScaleX,
            ScaleY = control.Style.Transform.ScaleY,
            Rotation = control.Style.Transform.Rotation,
            OffsetXPercent = control.Style.Transform.OffsetXPercent,
            OffsetYPercent = control.Style.Transform.OffsetYPercent
        };
    }

    private static bool IsStationaryViewportLength(double requested, double initial, double scale) =>
        Math.Abs((requested - initial) * scale) < .000001;

    private static double RoundViewportLength(double length, double scale) => Math.Floor(length * scale + .5) / scale;

    private static double FitLineViewportLength(double length, double scale)
    {
        const double minimumViewportLength = 8;
        const double cssLayoutUnit = 1d / 64;
        const double midpointTolerance = 1e-9;
        // Moveable measures the live, clamped proxy again before the drag ends.
        // Keep that viewport step when it fits, retaining the precise hard edge
        // when the step would overflow or differ by less than one CSS layout unit.
        var viewportLength = length * scale;
        var step = Math.Ceiling((length - NestedFitTolerance) * scale - .5 - midpointTolerance);
        return step >= minimumViewportLength && viewportLength - step > cssLayoutUnit
            ? step / scale
            : length;
    }

    private static MacCanvasInteraction ResolveLineAnchorInteraction(
        WMDesignBounds bounds,
        MacCanvasInteraction interaction,
        double requestedWidth,
        double requestedHeight)
    {
        var handle = interaction.Handle ?? string.Empty;
        var directionX = handle.Contains('e') ? 1d : handle.Contains('w') ? -1d : 0d;
        var directionY = handle.Contains('s') ? 1d : handle.Contains('n') ? -1d : 0d;
        var (centerDeltaX, centerDeltaY) = ResizeCenterDelta(
            bounds,
            directionX,
            directionY,
            requestedWidth,
            requestedHeight);
        return interaction with
        {
            CenterDeltaX = centerDeltaX,
            CenterDeltaY = centerDeltaY
        };
    }

    private static MacCanvasInteraction ConstrainNestedSize(
        WMDesignBounds bounds,
        MacCanvasInteraction interaction,
        double? textCornerInset,
        bool normalizeParentLimit,
        bool stationaryWidth,
        bool stationaryHeight,
        bool preservePerpendicularSize)
    {
        if (bounds.ParentId is null
            || bounds.ParentWidth <= 0
            || bounds.ParentHeight <= 0)
            return interaction;

        var handle = interaction.Handle ?? string.Empty;
        var directionX = handle.Contains('e') ? 1d : handle.Contains('w') ? -1d : 0d;
        var directionY = handle.Contains('s') ? 1d : handle.Contains('n') ? -1d : 0d;
        var requestedWidth = Math.Max(MinimumLayoutPixels, interaction.Width);
        var requestedHeight = Math.Max(MinimumLayoutPixels, interaction.Height);
        if (ResizeFitsParent(
                bounds,
                directionX,
                directionY,
                requestedWidth,
                requestedHeight))
            return interaction with { Width = requestedWidth, Height = requestedHeight };

        // Rounding a stationary axis must not turn a straight drag along a
        // parent edge into a series of different clamped sizes.
        var targetWidth = stationaryWidth ? bounds.Width : requestedWidth;
        var targetHeight = stationaryHeight ? bounds.Height : requestedHeight;
        var nextWidth = targetWidth;
        var nextHeight = targetHeight;
        var progress = 1d;
        if (ResizeFitsParent(
                bounds,
                directionX,
                directionY,
                bounds.Width,
                bounds.Height))
        {
            var lower = 0d;
            var upper = 1d;
            for (var index = 0; index < 48; index++)
            {
                var candidate = (lower + upper) / 2d;
                var candidateWidth = bounds.Width + (targetWidth - bounds.Width) * candidate;
                var candidateHeight = bounds.Height + (targetHeight - bounds.Height) * candidate;
                if (ResizeFitsParent(
                        bounds,
                        directionX,
                        directionY,
                        candidateWidth,
                        candidateHeight))
                    lower = candidate;
                else
                    upper = candidate;
            }

            progress = lower;
            nextWidth = bounds.Width + (targetWidth - bounds.Width) * progress;
            nextHeight = bounds.Height + (targetHeight - bounds.Height) * progress;
        }
        else
        {
            var transform = bounds.Transform ?? new WMTransform();
            var radians = transform.Rotation * Math.PI / 180d;
            var cosine = Math.Abs(Math.Cos(radians));
            var sine = Math.Abs(Math.Sin(radians));
            var scaleX = Math.Abs(transform.ScaleX);
            var scaleY = Math.Abs(transform.ScaleY);
            var rotatedWidth = cosine * nextWidth * scaleX + sine * nextHeight * scaleY;
            var rotatedHeight = sine * nextWidth * scaleX + cosine * nextHeight * scaleY;
            var fit = Math.Min(
                1d,
                Math.Min(
                    bounds.ParentWidth / Math.Max(rotatedWidth, MinimumLayoutPixels),
                    bounds.ParentHeight / Math.Max(rotatedHeight, MinimumLayoutPixels)));
            if (preservePerpendicularSize)
            {
                // The saved perpendicular dimension still occupies this space.
                // Compute the active axis's limit and position using that size.
                if (directionX != 0)
                    nextWidth = FitActiveAxis(nextWidth, fit, bounds.ParentWidth - sine * nextHeight * scaleY,
                        bounds.ParentHeight - cosine * nextHeight * scaleY, cosine * scaleX, sine * scaleX);
                else
                    nextHeight = FitActiveAxis(nextHeight, fit, bounds.ParentWidth - cosine * nextWidth * scaleX,
                        bounds.ParentHeight - sine * nextWidth * scaleX, sine * scaleY, cosine * scaleY);
            }
            else
            {
                nextWidth = Math.Max(MinimumLayoutPixels, nextWidth * fit);
                nextHeight = Math.Max(MinimumLayoutPixels, nextHeight * fit);
            }
        }

        if (normalizeParentLimit)
        {
            // Equal parent limits must produce the same draft as the pointer continues past the edge.
            nextWidth = Math.Round(nextWidth, ConstrainedLayoutDigits);
            nextHeight = Math.Round(nextHeight, ConstrainedLayoutDigits);
        }
        var resizeRatio = interaction.ResizeRatio;
        if (textCornerInset is { } inset)
        {
            const double epsilon = .000001;
            inset = Math.Max(0, inset);
            // Refit the text content to the width that the parent actually allows.
            resizeRatio = Math.Max(epsilon, (nextWidth - inset) / Math.Max(epsilon, bounds.Width - inset));
        }
        else if (double.IsFinite(resizeRatio) && resizeRatio > 0)
            resizeRatio = 1d + (resizeRatio - 1d) * progress;
        var (centerDeltaX, centerDeltaY) = ResizeCenterDelta(
            bounds,
            directionX,
            directionY,
            nextWidth,
            nextHeight);
        return interaction with
        {
            Width = nextWidth,
            Height = nextHeight,
            CenterDeltaX = centerDeltaX,
            CenterDeltaY = centerDeltaY,
            ResizeRatio = resizeRatio
        };
    }

    private static double FitActiveAxis(double requested, double uniformFit, double remainingWidth, double remainingHeight,
        double widthPerUnit, double heightPerUnit)
    {
        const double epsilon = 1e-12;
        var widthLimit = widthPerUnit > epsilon ? remainingWidth / widthPerUnit : double.PositiveInfinity;
        var heightLimit = heightPerUnit > epsilon ? remainingHeight / heightPerUnit : double.PositiveInfinity;
        var limit = Math.Min(widthLimit, heightLimit);
        // If the fixed dimension alone exceeds its parent, a side handle
        // cannot fully repair the box. Keep the existing best-effort scale.
        var fitted = remainingWidth >= 0 && remainingHeight >= 0 && limit >= MinimumLayoutPixels
            ? Math.Min(requested, limit)
            : requested * uniformFit;
        return Math.Max(MinimumLayoutPixels, fitted);
    }

    private static MacCanvasInteraction ConstrainNestedPosition(
        WMDesignBounds bounds,
        MacCanvasInteraction interaction,
        double width,
        double height)
    {
        if (bounds.ParentId is null
            || bounds.ParentWidth <= 0
            || bounds.ParentHeight <= 0)
            return interaction;

        var transform = bounds.Transform ?? new WMTransform();
        var radians = transform.Rotation * Math.PI / 180d;
        var cosine = Math.Abs(Math.Cos(radians));
        var sine = Math.Abs(Math.Sin(radians));
        var halfWidth = (cosine * width * Math.Abs(transform.ScaleX)
            + sine * height * Math.Abs(transform.ScaleY)) / 2d;
        var halfHeight = (sine * width * Math.Abs(transform.ScaleX)
            + cosine * height * Math.Abs(transform.ScaleY)) / 2d;
        var baseCenterX = bounds.X + bounds.Width / 2d
            + bounds.ParentWidth * transform.OffsetXPercent / 100d;
        var baseCenterY = bounds.Y + bounds.Height / 2d
            + bounds.ParentHeight * transform.OffsetYPercent / 100d;
        var desiredCenterX = baseCenterX + FiniteOrZero(interaction.CenterDeltaX);
        var desiredCenterY = baseCenterY + FiniteOrZero(interaction.CenterDeltaY);
        var centerX = ClampCenter(desiredCenterX, halfWidth, bounds.ParentWidth);
        var centerY = ClampCenter(desiredCenterY, halfHeight, bounds.ParentHeight);
        return interaction with
        {
            CenterDeltaX = centerX - baseCenterX,
            CenterDeltaY = centerY - baseCenterY
        };
    }

    private static bool ResizeFitsParent(
        WMDesignBounds bounds,
        double directionX,
        double directionY,
        double width,
        double height)
    {
        var transform = bounds.Transform ?? new WMTransform();
        var (centerDeltaX, centerDeltaY) = ResizeCenterDelta(
            bounds,
            directionX,
            directionY,
            width,
            height);
        var radians = transform.Rotation * Math.PI / 180d;
        var cosine = Math.Abs(Math.Cos(radians));
        var sine = Math.Abs(Math.Sin(radians));
        var halfWidth = (cosine * width * Math.Abs(transform.ScaleX)
            + sine * height * Math.Abs(transform.ScaleY)) / 2d;
        var halfHeight = (sine * width * Math.Abs(transform.ScaleX)
            + cosine * height * Math.Abs(transform.ScaleY)) / 2d;
        var centerX = bounds.X + bounds.Width / 2d
            + bounds.ParentWidth * transform.OffsetXPercent / 100d
            + centerDeltaX;
        var centerY = bounds.Y + bounds.Height / 2d
            + bounds.ParentHeight * transform.OffsetYPercent / 100d
            + centerDeltaY;
        return centerX - halfWidth >= -NestedFitTolerance
            && centerX + halfWidth <= bounds.ParentWidth + NestedFitTolerance
            && centerY - halfHeight >= -NestedFitTolerance
            && centerY + halfHeight <= bounds.ParentHeight + NestedFitTolerance;
    }

    private static (double X, double Y) ResizeCenterDelta(
        WMDesignBounds bounds,
        double directionX,
        double directionY,
        double width,
        double height)
    {
        var transform = bounds.Transform ?? new WMTransform();
        var localX = directionX
            * (width - bounds.Width) / 2d
            * transform.ScaleX;
        var localY = directionY
            * (height - bounds.Height) / 2d
            * transform.ScaleY;
        var radians = transform.Rotation * Math.PI / 180d;
        var cosine = Math.Cos(radians);
        var sine = Math.Sin(radians);
        return (
            localX * cosine - localY * sine,
            localX * sine + localY * cosine);
    }

    private static double ClampCenter(double center, double halfExtent, double parentExtent) =>
        halfExtent * 2d >= parentExtent
            ? parentExtent / 2d
            : Math.Clamp(center, halfExtent, parentExtent - halfExtent);

    private static double FiniteOrZero(double value) => double.IsFinite(value) ? value : 0d;

    private static void ApplyAnchorPosition(
        IWMControl control,
        WMDesignBounds bounds,
        MacCanvasInteraction interaction,
        double requestedWidth,
        double requestedHeight,
        bool normalizeAnchor)
    {
        var centerDeltaX = double.IsFinite(interaction.CenterDeltaX) ? interaction.CenterDeltaX : 0;
        var centerDeltaY = double.IsFinite(interaction.CenterDeltaY) ? interaction.CenterDeltaY : 0;
        var x = bounds.X + centerDeltaX - (requestedWidth - bounds.Width) / 2d;
        var y = bounds.Y + centerDeltaY - (requestedHeight - bounds.Height) / 2d;
        if (normalizeAnchor)
        {
            x = Math.Round(x, ConstrainedLayoutDigits);
            y = Math.Round(y, ConstrainedLayoutDigits);
        }
        var preserveRight = control.Style.Right is not null && control.Style.Left is null;
        var preserveBottom = control.Style.Bottom is not null && control.Style.Top is null;
        if (preserveRight)
        {
            var right = bounds.ParentWidth - (x + requestedWidth);
            if (normalizeAnchor) right = Math.Round(right, ConstrainedLayoutDigits);
            control.Style.Right = WMStyleLength.Percent(right / bounds.ParentWidth * 100d);
            control.Style.Left = null;
        }
        else
        {
            control.Style.Left = WMStyleLength.Percent(x / bounds.ParentWidth * 100d);
            control.Style.Right = null;
        }

        if (preserveBottom)
        {
            var bottom = bounds.ParentHeight - (y + requestedHeight);
            if (normalizeAnchor) bottom = Math.Round(bottom, ConstrainedLayoutDigits);
            control.Style.Bottom = WMStyleLength.Percent(bottom / bounds.ParentHeight * 100d);
            control.Style.Top = null;
        }
        else
        {
            control.Style.Top = WMStyleLength.Percent(y / bounds.ParentHeight * 100d);
            control.Style.Bottom = null;
        }
    }

    private static void SetWidth(IWMControl control, double pixels, double parentWidth) =>
        control.Style.Width = WMStyleLength.Percent(
            Math.Max(MinimumLayoutPixels, pixels) / parentWidth * 100d);

    private static void SetHeight(IWMControl control, double pixels, double parentHeight) =>
        control.Style.Height = WMStyleLength.Percent(
            Math.Max(MinimumLayoutPixels, pixels) / parentHeight * 100d);

    private static double ResolvePixels(WMStyleLength length, double parentSize, double fallback) =>
        length.IsAuto ? fallback : parentSize * length.Value / 100d;
}
