using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Watermark.Editor;
using Watermark.Razor.Components.Mac.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private ResizePresentation? resizePresentation;
    private long? presentedEditorRevision;
    private LayeredCanvasPresentation? nativePresentation;
    private NestedSideResize? nestedSideResize;

    private sealed class NestedSideResize(bool startsOutsideParent)
    {
        public bool StartsOutsideParent { get; } = startsOutsideParent;
        public Vector SizeAdjustment { get; set; }
        public Vector OriginAdjustment { get; set; }
        public bool PreviousMoveUsedAlt { get; set; }
        public (Point Position, KeyModifiers Modifiers, bool CanSnap)? LastMove { get; set; }
    }

    private sealed class LayeredCanvasPresentation : IDisposable
    {
        private readonly WMNativeScenePresentation source;

        public LayeredCanvasPresentation(WMNativeScenePresentation source)
        {
            this.source = source;
            Artwork = new ResizeSceneArtwork(source);
            Frame = source.Frame;
            HasLayersAboveSelection = source.Frame.Layers.Any(WMNativeDesignerSession.IsAboveDesktopSelection);
            HasLayersBelowBase = source.Frame.Layers.Any(WMNativeDesignerSession.IsBelowDesktopCanvasBase);
            HasBackdrop = source.Frame.Layers.Any(layer =>
                layer.IsVisible && layer.CompositeMode == WMDesignSceneCompositeMode.Backdrop);
        }

        public WMDesignSceneFrame Frame { get; }
        public bool HasLayersAboveSelection { get; }
        public bool HasLayersBelowBase { get; }
        public bool HasBackdrop { get; }
        public ResizeSceneArtwork Artwork { get; }
        public ResizeSceneArtwork PrepareArtwork() => Artwork;

        public void Dispose()
        {
            Artwork.Dispose();
            source.Dispose();
        }
    }

    private sealed class ResizePresentation(Bitmap? bitmap, WMDesignSceneFrame frame,
        IReadOnlyList<WMDesignSceneLayer> hitOrder, WMDesignSceneLayer layer)
    {
        public Bitmap? Bitmap { get; } = bitmap;
        public WMDesignSceneFrame Frame { get; } = frame;
        public IReadOnlyList<WMDesignSceneLayer> HitOrder { get; } = hitOrder;
        public WMDesignSceneLayer OriginalLayer { get; } = layer;
        public WMDesignSceneLayer Selection { get; set; } = layer;
        public LayeredCanvasPresentation? LayerPresentation { get; init; }
        public ResizeSceneArtwork? Artwork => LayerPresentation?.Artwork;
        public bool HasNativeLayeredScene => LayerPresentation is not null;
        public bool TransformArtwork { get; init; }
        public Matrix ArtworkTransform { get; set; } = Matrix.Identity;
        public Dictionary<string, WMDesignBounds> LiveBounds { get; } = new(StringComparer.Ordinal);
        public bool BorrowsBitmap { get; init; }
        public bool IsTransformGesture { get; init; }
        public bool DeferLayout { get; init; }
        public MacCanvasInteraction? DeferredResize { get; set; }
        public long? DraftRevision { get; set; }
        public bool AwaitingFrame { get; set; }
    }

    private WMDesignSceneFrame? PresentationFrame => resizePresentation?.Frame ?? frame;
    public bool HoldsWorkspaceGesturePreview => resizePresentation is { BorrowsBitmap: true, AwaitingFrame: false };

    // Defer backend re-rendering throughout the entire interactive move/rotate/resize gesture
    // whenever the retained Skia layered scene is active. One single incremental commit runs on release.
    public bool DefersLayerTransformRender =>
        resizePresentation is { HasNativeLayeredScene: true, AwaitingFrame: false };

    private WMDesignSceneLayer? SelectionLayer()
    {
        var selectedId = Editor?.SelectedControlId;
        if (resizePresentation is { } held && held.Selection.NodeId == selectedId) return held.Selection;
        return PresentationFrame?.Layers.FirstOrDefault(layer => layer.NodeId == selectedId);
    }

    private void BeginGesturePresentation(WMDesignSceneLayer layer)
    {
        if (!UsesDesktopSelectionShadow || activePointer is not { Type: not PointerType.Touch }
            || frame is not { } scene) return;

        var control = LiveControl(layer.NodeId);
        if (control is not (WMText or WMLogo or WMLine or WMContainer)) return;
        var resizing = handle is not (null or "rotate");
        // A constraint edit can move more than the selected layer. Present its
        // live shared frame rather than transforming only the selection artwork.
        if (Editor?.Draft.LayoutSchemaVersion >= WMLayoutMigration.V3SchemaVersion && handle != "rotate") return;

        if (nativePresentation is { } native)
        {
            // Retained Skia layered scene: EVERY component (container chrome + independent children,
            // whether root or nested inside any container) moves, rotates, and resizes live at 120fps!
            resizePresentation = new ResizePresentation(bitmap, scene, desktopHitOrder, layer)
            {
                LayerPresentation = native,
                TransformArtwork = true,
                IsTransformGesture = !resizing
            };
            return;
        }

        if (previewLayout is not null && bitmap is { } borrowedImage)
        {
            resizePresentation = new ResizePresentation(borrowedImage, scene, desktopHitOrder, layer)
            {
                BorrowsBitmap = true,
                DeferLayout = resizing && control is WMContainer { Style.Position: WMPosition.Static }
            };
        }
    }

    private static WMDesignBounds PreviewBoxResize(WMDesignBounds bounds, MacCanvasInteraction resize,
        Matrix inverseParentView, double viewportScale, bool constrainPosition, out bool projectedOrigin,
        (double X, double Y)? originAdjustment = null)
    {
        (double M11, double M12, double M21, double M22)? parentInverse = null;
        if (bounds.ParentId is not null)
        {
            var inverse = (M11: inverseParentView.M11 * viewportScale, M12: inverseParentView.M12 * viewportScale,
                M21: inverseParentView.M21 * viewportScale, M22: inverseParentView.M22 * viewportScale);
            const double transformTolerance = 1e-12;
            if (Math.Abs(inverse.M11 - 1) > transformTolerance || Math.Abs(inverse.M12) > transformTolerance
                || Math.Abs(inverse.M21) > transformTolerance || Math.Abs(inverse.M22 - 1) > transformTolerance)
                parentInverse = inverse;
        }
        return MacCanvasResize.PreviewSteppedResize(
            bounds, resize, viewportScale, DesktopMinimumResizeDip, out projectedOrigin, constrainPosition,
            parentInverse: parentInverse, originAdjustment: originAdjustment);
    }

    private void ApplyDeferredFlowResize(WMTemplateEditorState owner)
    {
        if (resizePresentation is not { DeferredResize: { } resize } held
            || WMControlTree.Find(owner.Draft, resize.ControlId) is not WMContainer control) return;
        var revision = owner.CurrentRevision;
        owner.Mutate("调整尺寸", () => MacCanvasResize.Apply(control, held.OriginalLayer.Bounds, resize),
            WMTemplateChangeKind.Layout, [resize.ControlId]);
        if (owner.CurrentRevision != revision) held.DraftRevision = owner.CurrentRevision;
    }

    private void CompleteResizePresentation(bool commit, long editorRevision)
    {
        if (resizePresentation is not { } held) return;
        if (!commit)
        {
            held.LiveBounds.Clear();
            held.Selection = held.OriginalLayer;
            held.ArtworkTransform = Matrix.Identity;
            ReleaseResizePresentation();
            InvalidateVisual();
            return;
        }

        if (held.HasNativeLayeredScene)
        {
            // Optimistic commit: immediately fold the final live bounds into the canvas frame so
            // hit-testing, selection, and consecutive clicks/drags work with 0ms lockout while the
            // single background convergence pass runs asynchronously.
            if (held.LiveBounds.Count > 0 && presentedEditorRevision != editorRevision)
                ApplyOptimisticBounds(held.LiveBounds);
            ReleaseResizePresentation();
            RefreshSnapGuides();
            RefreshDesktopCursor();
            InvalidateVisual();
            return;
        }

        // Legacy flat-bitmap fallback (when no layered scene is available).
        var waiting = presentedEditorRevision != editorRevision && (held.DraftRevision is { } revision && presentedEditorRevision != revision);
        if (waiting) held.AwaitingFrame = true;
        else ReleaseResizePresentation();
        InvalidateVisual();
    }

    private void ApplyOptimisticBounds(IReadOnlyDictionary<string, WMDesignBounds> overrides)
    {
        if (frame is null || overrides.Count == 0) return;
        var updatedLayers = frame.Layers
            .Select(layer => overrides.TryGetValue(layer.NodeId, out var nextBounds)
                ? layer with { Bounds = CloneBounds(nextBounds) }
                : layer)
            .ToArray();
        SetFrame(frame with { Layers = updatedLayers });
    }

    private void ReleaseResizePresentation()
    {
        var held = resizePresentation;
        resizePresentation = null;
        if (held?.LayerPresentation is { } source && !ReferenceEquals(nativePresentation, source)) source.Dispose();
        if (held is { BorrowsBitmap: false, Bitmap: { } heldBitmap } && !ReferenceEquals(bitmap, heldBitmap)) heldBitmap.Dispose();
    }

    private void SetNativePresentation(WMNativeScenePresentation? presentation)
    {
        if (!ReferenceEquals(nativePresentation, resizePresentation?.LayerPresentation)) nativePresentation?.Dispose();
        nativePresentation = presentation is null ? null : new LayeredCanvasPresentation(presentation);
    }

    private void UpdateLayerResizePresentation(ResizePresentation held, WMDesignBounds resized)
    {
        var layer = held.OriginalLayer;
        var nextBounds = CloneBounds(resized with { Transform = layer.Bounds.Transform });
        held.Selection = layer with { Bounds = nextBounds };
        if (!held.TransformArtwork) return;

        held.LiveBounds.Clear();

        var control = LiveControl(layer.NodeId);
        // When resizing a Static flow child (e.g. a sub-container inside a Flex parent),
        // reflow the parent container live so siblings (like a brand logo) and the resized
        // sub-container's own Flex position & descendants stay 100% synchronized with zero release jump.
        if (control is { Style.Position: WMPosition.Static }
            && layer.ParentId is { } parentId
            && LiveControl(parentId) is WMContainer parentContainer
            && held.Frame.Layers.FirstOrDefault(l => l.NodeId == parentId) is { } parentLayer)
        {
            ComputeLiveContainerChildBounds(
                parentContainer,
                parentLayer.Bounds,
                held.Frame,
                held.LiveBounds,
                overrideNodeId: layer.NodeId,
                overrideBounds: nextBounds);
            if (held.LiveBounds.TryGetValue(layer.NodeId, out var arrangedTarget))
            {
                nextBounds = CloneBounds(arrangedTarget);
                held.Selection = layer with { Bounds = nextBounds };
            }
            else
            {
                held.LiveBounds[layer.NodeId] = nextBounds;
                if (control is WMContainer subContainer && subContainer.Controls.Count > 0)
                    ComputeLiveContainerChildBounds(subContainer, nextBounds, held.Frame, held.LiveBounds);
            }
        }
        else
        {
            held.LiveBounds[layer.NodeId] = nextBounds;
            // Real-time Flex/Absolute child reflow when resizing a container (< 0.1ms, pure arithmetic).
            if (control is WMContainer container && container.Controls.Count > 0)
                ComputeLiveContainerChildBounds(container, nextBounds, held.Frame, held.LiveBounds);
        }

        var centerX = layer.Bounds.X + layer.Bounds.Width / 2;
        var centerY = layer.Bounds.Y + layer.Bounds.Height / 2;
        var deltaX = nextBounds.X - layer.Bounds.X + (nextBounds.Width - layer.Bounds.Width) / 2;
        var deltaY = nextBounds.Y - layer.Bounds.Y + (nextBounds.Height - layer.Bounds.Height) / 2;
        held.ArtworkTransform = Matrix.CreateTranslation(-centerX, -centerY)
            * Matrix.CreateScale(nextBounds.Width / Math.Max(.000001, layer.Bounds.Width),
                nextBounds.Height / Math.Max(.000001, layer.Bounds.Height))
            * Matrix.CreateTranslation(centerX + deltaX, centerY + deltaY);
    }

    private static void ComputeLiveContainerChildBounds(
        WMContainer container,
        WMDesignBounds containerBounds,
        WMDesignSceneFrame sceneFrame,
        Dictionary<string, WMDesignBounds> liveBounds,
        string? overrideNodeId = null,
        WMDesignBounds? overrideBounds = null)
    {
        var byId = sceneFrame.Layers.ToDictionary(l => l.NodeId, StringComparer.Ordinal);
        var shortEdge = Math.Min(sceneFrame.ContentViewport.Width > 0 ? sceneFrame.ContentViewport.Width : sceneFrame.CanvasWidth,
            sceneFrame.ContentViewport.Height > 0 ? sceneFrame.ContentViewport.Height : sceneFrame.CanvasHeight);

        var arranged = WMLayoutEngine.ArrangeContainer(
            container,
            Math.Max(1, containerBounds.Width),
            Math.Max(1, containerBounds.Height),
            shortEdge,
            control => control.ID == overrideNodeId && overrideBounds is not null
                ? new WMMeasuredSize(overrideBounds.Width, overrideBounds.Height, overrideBounds.Height)
                : byId.TryGetValue(control.ID, out var existing)
                    ? new WMMeasuredSize(existing.Bounds.Width, existing.Bounds.Height, existing.Bounds.Height)
                    : WMMeasuredSize.FromControl(control));

        foreach (var child in container.Controls)
        {
            if (arranged.Find(child.ID) is not { } node) continue;
            var existingBounds = byId.TryGetValue(child.ID, out var existing) ? existing.Bounds : null;
            var childBounds = new WMDesignBounds(
                child.ID,
                container.ID,
                child.GetType().Name,
                node.X,
                node.Y,
                node.Width,
                node.Height,
                containerBounds.Width,
                containerBounds.Height,
                CloneTransform(existingBounds?.Transform ?? child.Style.Transform),
                child.IsLocked,
                child.Enabled);
            liveBounds[child.ID] = childBounds;

            if (child is WMContainer nested && nested.Controls.Count > 0)
                ComputeLiveContainerChildBounds(nested, childBounds, sceneFrame, liveBounds);
        }
    }

    private static void UpdateLayerTransformPresentation(ResizePresentation held, WMDesignBounds transformed)
    {
        var layer = held.OriginalLayer;
        var nextBounds = CloneBounds(transformed);
        held.Selection = layer with { Bounds = nextBounds };
        if (!held.TransformArtwork) return;

        held.LiveBounds.Clear();
        held.LiveBounds[layer.NodeId] = nextBounds;

        var bounds = layer.Bounds;
        var initial = bounds.Transform ?? new WMTransform();
        var current = nextBounds.Transform ?? new WMTransform();
        var center = new Point(
            bounds.X + bounds.Width / 2 + initial.OffsetXPercent * bounds.ParentWidth / 100,
            bounds.Y + bounds.Height / 2 + initial.OffsetYPercent * bounds.ParentHeight / 100);
        var dx = (current.OffsetXPercent - initial.OffsetXPercent) * bounds.ParentWidth / 100;
        var dy = (current.OffsetYPercent - initial.OffsetYPercent) * bounds.ParentHeight / 100;
        held.ArtworkTransform = Matrix.CreateTranslation(-center.X, -center.Y)
            * Matrix.CreateScale(current.ScaleX / Math.Max(.000001, initial.ScaleX),
                current.ScaleY / Math.Max(.000001, initial.ScaleY))
            * Matrix.CreateRotation((current.Rotation - initial.Rotation) * Math.PI / 180)
            * Matrix.CreateTranslation(center.X + dx, center.Y + dy);
    }

    private static void UpdateFlowDropPresentation(
        ResizePresentation held,
        WMDesignBounds nextBounds,
        IReadOnlyDictionary<string, WMDesignBounds> flowPreviewBounds)
    {
        var layer = held.OriginalLayer;
        var cloned = CloneBounds(nextBounds);
        held.Selection = layer with { Bounds = cloned };
        if (!held.TransformArtwork) return;

        held.LiveBounds.Clear();
        foreach (var (id, bounds) in flowPreviewBounds)
            held.LiveBounds[id] = CloneBounds(bounds);
        held.LiveBounds[layer.NodeId] = cloned;
    }

    private static WMDesignBounds CloneBounds(WMDesignBounds source) =>
        source with { Transform = CloneTransform(source.Transform) };

    private static WMTransform CloneTransform(WMTransform? source) =>
        source is null
            ? new WMTransform()
            : new WMTransform
            {
                OffsetXPercent = source.OffsetXPercent,
                OffsetYPercent = source.OffsetYPercent,
                ScaleX = source.ScaleX,
                ScaleY = source.ScaleY,
                Rotation = source.Rotation
            };

    public void EndFailedPresentation()
    {
        if (resizePresentation is null || gestureEditor is not null) return;
        ReleaseResizePresentation();
        InvalidateVisual();
    }
}
