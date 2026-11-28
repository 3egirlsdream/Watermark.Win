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

    private sealed class LayeredCanvasPresentation(WMNativeScenePresentation source) : IDisposable
    {
        private readonly Lazy<ResizeSceneArtwork?> artwork = new(() => ResizeSceneArtwork.Create(source));

        public WMDesignSceneFrame Frame { get; } = source.Frame;
        public bool HasLayersAboveSelection { get; } = source.Frame.Layers.Any(WMNativeDesignerSession.IsAboveDesktopSelection);
        public bool HasLayersBelowBase { get; } = source.Frame.Layers.Any(WMNativeDesignerSession.IsBelowDesktopCanvasBase);
        public bool HasBackdrop { get; } = source.Frame.Layers.Any(layer =>
            layer.IsVisible && layer.HasSurface && layer.CompositeMode == WMDesignSceneCompositeMode.Backdrop);
        public ResizeSceneArtwork? Artwork => artwork.IsValueCreated ? artwork.Value : null;
        public ResizeSceneArtwork? PrepareArtwork() => artwork.Value;

        public void Dispose()
        {
            Artwork?.Dispose();
            source.Dispose();
        }
    }

    private sealed class ResizePresentation(Bitmap bitmap, WMDesignSceneFrame frame,
        IReadOnlyList<WMDesignSceneLayer> hitOrder, WMDesignSceneLayer layer)
    {
        public Bitmap Bitmap { get; } = bitmap;
        public WMDesignSceneFrame Frame { get; } = frame;
        public IReadOnlyList<WMDesignSceneLayer> HitOrder { get; } = hitOrder;
        public WMDesignSceneLayer OriginalLayer { get; } = layer;
        public WMDesignSceneLayer Selection { get; set; } = layer;
        public LayeredCanvasPresentation? LayerPresentation { get; init; }
        public ResizeSceneArtwork? Artwork => LayerPresentation?.Artwork;
        public bool TransformArtwork { get; init; }
        public Matrix ArtworkTransform { get; set; } = Matrix.Identity;
        public bool BorrowsBitmap { get; init; }
        public bool IsTransformGesture { get; init; }
        public bool DeferLayout { get; init; }
        public MacCanvasInteraction? DeferredResize { get; set; }
        public long? DraftRevision { get; set; }
        public bool AwaitingFrame { get; set; }
    }

    private WMDesignSceneFrame? PresentationFrame => resizePresentation?.Frame ?? frame;
    public bool HoldsWorkspaceGesturePreview => resizePresentation is { BorrowsBitmap: true, AwaitingFrame: false };
    // Translation can prepare one geometry-only frame early. Rotation defers the repaint.
    public bool DefersLayerTransformRender => resizePresentation is { IsTransformGesture: true, AwaitingFrame: false } held
        && (handle == "rotate" || held.DraftRevision is not null);

    private WMDesignSceneLayer? SelectionLayer()
    {
        var selectedId = Editor?.SelectedControlId;
        if (resizePresentation is { } held && held.Selection.NodeId == selectedId) return held.Selection;
        return PresentationFrame?.Layers.FirstOrDefault(layer => layer.NodeId == selectedId);
    }

    private void BeginGesturePresentation(WMDesignSceneLayer layer)
    {
        if (!UsesDesktopSelectionShadow || activePointer is not { Type: not PointerType.Touch }
            || bitmap is not { } image || frame is not { } scene) return;

        var control = LiveControl(layer.NodeId);
        var leafResize = control is WMText or WMLogo or WMLine;
        var containerResize = control is WMContainer;
        if (!leafResize && !containerResize) return;
        var resizing = handle is not (null or "rotate");
        if (previewLayout is not null)
        {
            // The workspace already supplies a flat preview. Keep borrowing it
            // while the pointer drives the box, then request one new preview.
            resizePresentation = new ResizePresentation(image, scene, desktopHitOrder, layer)
            {
                BorrowsBitmap = true,
                DeferLayout = resizing && control is WMContainer { Style.Position: WMPosition.Static }
            };
            return;
        }
        if (!ownsBitmap) return;
        var native = nativePresentation is { } candidate && ReferenceEquals(candidate.Frame, scene) ? candidate : null;
        if (!resizing && native is null) return;
        if (layer.HasSurface)
        {
            if (native is not null) HoldIndependentLayer();
            return;
        }

        // An ancestor owns this composite. The original shows the live box over
        // that composite until release. Keep its existing bitmap for the gesture.
        var parentId = layer.ParentId;
        while (parentId is not null && scene.Layers.FirstOrDefault(node => node.NodeId == parentId) is { } parent)
        {
            if (parent.HasSurface)
            {
                resizePresentation = new ResizePresentation(image, scene, desktopHitOrder, layer)
                {
                    LayerPresentation = native, IsTransformGesture = !resizing
                };
                return;
            }
            parentId = parent.ParentId;
        }

        if (containerResize && native is not null && layer.CompositeMode == WMDesignSceneCompositeMode.LogicalGroup)
            HoldIndependentLayer();

        void HoldIndependentLayer() => resizePresentation = new ResizePresentation(image, scene, desktopHitOrder, layer)
        {
            LayerPresentation = native, TransformArtwork = true, IsTransformGesture = !resizing
        };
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
            held.Selection = held.OriginalLayer;
            held.ArtworkTransform = Matrix.Identity;
        }
        // A final frame can be published from the transaction event before we
        // get here. The last update frame also suffices for a committed gesture.
        var waiting = presentedEditorRevision != editorRevision && (commit
            ? held.DraftRevision is { } revision && presentedEditorRevision != revision
            : !ReferenceEquals(bitmap, held.Bitmap));
        if (waiting) held.AwaitingFrame = true;
        else ReleaseResizePresentation();
        InvalidateVisual();
    }

    private void ReleaseResizePresentation()
    {
        var held = resizePresentation;
        resizePresentation = null;
        if (held?.LayerPresentation is { } source && !ReferenceEquals(nativePresentation, source)) source.Dispose();
        if (held is { BorrowsBitmap: false } && !ReferenceEquals(bitmap, held.Bitmap)) held.Bitmap.Dispose();
    }

    private void SetNativePresentation(WMNativeScenePresentation? presentation)
    {
        if (!ReferenceEquals(nativePresentation, resizePresentation?.LayerPresentation)) nativePresentation?.Dispose();
        nativePresentation = presentation is null ? null : new LayeredCanvasPresentation(presentation);
    }

    private static void UpdateLayerResizePresentation(ResizePresentation held, WMDesignBounds resized)
    {
        var layer = held.OriginalLayer;
        held.Selection = layer with { Bounds = resized with { Transform = layer.Bounds.Transform } };
        if (!held.TransformArtwork || held.LayerPresentation?.PrepareArtwork() is null) return;
        var cropped = layer.SurfaceBounds;
        var centerX = layer.HasSurface ? cropped.X + cropped.Width / 2 : layer.Bounds.X + layer.Bounds.Width / 2;
        var centerY = layer.HasSurface ? cropped.Y + cropped.Height / 2 : layer.Bounds.Y + layer.Bounds.Height / 2;
        var deltaX = resized.X - layer.Bounds.X + (resized.Width - layer.Bounds.Width) / 2;
        var deltaY = resized.Y - layer.Bounds.Y + (resized.Height - layer.Bounds.Height) / 2;
        held.ArtworkTransform = Matrix.CreateTranslation(-centerX, -centerY)
            * Matrix.CreateScale(resized.Width / Math.Max(.000001, layer.Bounds.Width),
                resized.Height / Math.Max(.000001, layer.Bounds.Height))
            * Matrix.CreateTranslation(centerX + deltaX, centerY + deltaY);
    }

    private static void UpdateLayerTransformPresentation(ResizePresentation held, WMDesignBounds transformed)
    {
        var layer = held.OriginalLayer;
        held.Selection = layer with { Bounds = transformed };
        if (!held.TransformArtwork || held.LayerPresentation?.PrepareArtwork() is null) return;

        var bounds = layer.Bounds;
        var initial = bounds.Transform;
        var current = transformed.Transform;
        var center = layer.HasSurface
            ? new Point(layer.SurfaceBounds.X + layer.SurfaceBounds.Width / 2, layer.SurfaceBounds.Y + layer.SurfaceBounds.Height / 2)
            : new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        var dx = (current.OffsetXPercent - initial.OffsetXPercent) * bounds.ParentWidth / 100;
        var dy = (current.OffsetYPercent - initial.OffsetYPercent) * bounds.ParentHeight / 100;
        held.ArtworkTransform = Matrix.CreateTranslation(-center.X, -center.Y)
            * Matrix.CreateScale(current.ScaleX / initial.ScaleX, current.ScaleY / initial.ScaleY)
            * Matrix.CreateRotation((current.Rotation - initial.Rotation) * Math.PI / 180)
            * Matrix.CreateTranslation(center.X + dx, center.Y + dy);
    }

    public void EndFailedPresentation()
    {
        // The terminal render can fail before FinishLayerGesture sets AwaitingFrame.
        if (resizePresentation is null || gestureEditor is not null) return;
        ReleaseResizePresentation();
        InvalidateVisual();
    }
}
