using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Watermark.Razor.Components.Mac.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private ResizePresentation? resizePresentation;
    private long? presentedEditorRevision;
    private WMNativeScenePresentation? nativePresentation;

    private sealed class ResizePresentation(Bitmap bitmap, WMDesignSceneFrame frame,
        IReadOnlyList<WMDesignSceneLayer> hitOrder, WMDesignSceneLayer layer, bool deferLayout = false)
    {
        public Bitmap Bitmap { get; } = bitmap;
        public WMDesignSceneFrame Frame { get; } = frame;
        public IReadOnlyList<WMDesignSceneLayer> HitOrder { get; } = hitOrder;
        public WMDesignSceneLayer OriginalLayer { get; } = layer;
        public WMDesignSceneLayer Selection { get; set; } = layer;
        public WMNativeScenePresentation? LayerPresentation { get; init; }
        public ResizeSceneArtwork? Artwork { get; set; }
        public Matrix ArtworkTransform { get; set; } = Matrix.Identity;
        public bool DeferLayout { get; } = deferLayout;
        public MacCanvasInteraction? DeferredResize { get; set; }
        public long? DraftRevision { get; set; }
        public bool AwaitingFrame { get; set; }
    }

    private WMDesignSceneFrame? PresentationFrame => resizePresentation?.Frame ?? frame;

    private WMDesignSceneLayer? SelectionLayer()
    {
        var selectedId = Editor?.SelectedControlId;
        if (resizePresentation is { } held && held.Selection.NodeId == selectedId) return held.Selection;
        return PresentationFrame?.Layers.FirstOrDefault(layer => layer.NodeId == selectedId);
    }

    private void BeginResizePresentation(WMDesignSceneLayer layer)
    {
        if (!UsesDesktopSelectionShadow || activePointer is not { Type: not PointerType.Touch }
            || handle is null or "rotate" || bitmap is not { } image || frame is not { } scene) return;

        var control = LiveControl(layer.NodeId);
        var textResize = control is WMText;
        if (ownsBitmap && layer.HasSurface && textResize
            && nativePresentation is { } native && ReferenceEquals(native.Frame, scene)
            && ResizeSceneArtwork.Supports(native))
        {
            resizePresentation = new ResizePresentation(image, scene, desktopHitOrder, layer) { LayerPresentation = native };
            return;
        }
        if (layer.HasSurface || !textResize && control is not WMContainer { Style.Position: WMPosition.Static }) return;

        if (previewLayout is not null && !textResize)
        {
            // The workspace already supplies a flat preview. Keep borrowing it
            // while the pointer drives the box, then request one new preview.
            resizePresentation = new ResizePresentation(image, scene, desktopHitOrder, layer, deferLayout: true);
            return;
        }
        if (!ownsBitmap) return;

        // An ancestor owns this composite. The original shows the live box over
        // that composite until release. Keep its existing bitmap for the gesture.
        var parentId = layer.ParentId;
        while (parentId is not null && scene.Layers.FirstOrDefault(node => node.NodeId == parentId) is { } parent)
        {
            if (parent.HasSurface)
            {
                resizePresentation = new ResizePresentation(image, scene, desktopHitOrder, layer);
                return;
            }
            parentId = parent.ParentId;
        }
    }

    private WMDesignBounds UpdateFlowResizeSelection(ResizePresentation held, MacCanvasInteraction resize, double viewportScale)
    {
        var resized = MacCanvasResize.PreviewFlowContainerResize(
            held.OriginalLayer.Bounds, resize, viewportScale, DesktopMinimumResizeDip);
        held.Selection = held.OriginalLayer with { Bounds = resized };
        return resized;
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

    private void CompleteResizePresentation(bool commit)
    {
        if (resizePresentation is not { } held) return;
        if (!commit)
        {
            held.Selection = held.OriginalLayer;
            held.ArtworkTransform = Matrix.Identity;
        }
        var waiting = commit
            ? held.DraftRevision is { } revision && presentedEditorRevision != revision
            : !ReferenceEquals(bitmap, held.Bitmap);
        if (waiting) held.AwaitingFrame = true;
        else ReleaseResizePresentation();
        InvalidateVisual();
    }

    private void ReleaseResizePresentation()
    {
        var held = resizePresentation;
        resizePresentation = null;
        held?.Artwork?.Dispose();
        if (held?.LayerPresentation is { } source && !ReferenceEquals(nativePresentation, source)) source.Dispose();
        if (held is { DeferLayout: false } && !ReferenceEquals(bitmap, held.Bitmap)) held.Bitmap.Dispose();
    }

    private void SetNativePresentation(WMNativeScenePresentation? presentation)
    {
        if (!ReferenceEquals(nativePresentation, resizePresentation?.LayerPresentation)) nativePresentation?.Dispose();
        nativePresentation = presentation;
    }

    private static void UpdateTextResizePresentation(ResizePresentation held, WMDesignBounds resized, MacCanvasInteraction resize)
    {
        var layer = held.OriginalLayer;
        held.Selection = layer with { Bounds = resized with { Transform = layer.Bounds.Transform } };
        if (held.LayerPresentation is not { } source) return;
        held.Artwork ??= ResizeSceneArtwork.Create(source);
        var cropped = layer.SurfaceBounds;
        var centerX = cropped.X + cropped.Width / 2;
        var centerY = cropped.Y + cropped.Height / 2;
        held.ArtworkTransform = Matrix.CreateTranslation(-centerX, -centerY)
            * Matrix.CreateScale(resized.Width / Math.Max(.000001, layer.Bounds.Width),
                resized.Height / Math.Max(.000001, layer.Bounds.Height))
            * Matrix.CreateTranslation(centerX + resize.CenterDeltaX, centerY + resize.CenterDeltaY);
    }

    public void EndFailedPresentation()
    {
        if (resizePresentation is not { AwaitingFrame: true }) return;
        ReleaseResizePresentation();
        InvalidateVisual();
    }
}
