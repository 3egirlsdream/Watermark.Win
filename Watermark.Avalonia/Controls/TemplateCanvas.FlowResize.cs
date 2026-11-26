using Avalonia.Input;
using Avalonia.Media.Imaging;
using Watermark.Razor.Components.Mac.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private FlowResizePresentation? flowResize;
    private long? presentedEditorRevision;

    private sealed class FlowResizePresentation(Bitmap bitmap, WMDesignSceneFrame frame,
        IReadOnlyList<WMDesignSceneLayer> hitOrder, WMDesignSceneLayer layer, bool deferLayout = false)
    {
        public Bitmap Bitmap { get; } = bitmap;
        public WMDesignSceneFrame Frame { get; } = frame;
        public IReadOnlyList<WMDesignSceneLayer> HitOrder { get; } = hitOrder;
        public WMDesignSceneLayer OriginalLayer { get; } = layer;
        public WMDesignSceneLayer Selection { get; set; } = layer;
        public bool DeferLayout { get; } = deferLayout;
        public MacCanvasInteraction? DeferredResize { get; set; }
        public long? DraftRevision { get; set; }
        public bool AwaitingFrame { get; set; }
    }

    private WMDesignSceneFrame? PresentationFrame => flowResize?.Frame ?? frame;

    private WMDesignSceneLayer? SelectionLayer()
    {
        var selectedId = Editor?.SelectedControlId;
        if (flowResize is { } held && held.Selection.NodeId == selectedId) return held.Selection;
        return PresentationFrame?.Layers.FirstOrDefault(layer => layer.NodeId == selectedId);
    }

    private void BeginFlowResizePresentation(WMDesignSceneLayer layer)
    {
        if (!UsesDesktopSelectionShadow || activePointer is not { Type: not PointerType.Touch }
            || handle is null or "rotate" || bitmap is not { } image || frame is not { } scene
            || layer.HasSurface || LiveControl(layer.NodeId) is not WMContainer { Style.Position: WMPosition.Static }) return;

        if (previewLayout is not null)
        {
            // The workspace already supplies a flat preview. Keep borrowing it
            // while the pointer drives the box, then request one new preview.
            flowResize = new FlowResizePresentation(image, scene, desktopHitOrder, layer, deferLayout: true);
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
                flowResize = new FlowResizePresentation(image, scene, desktopHitOrder, layer);
                return;
            }
            parentId = parent.ParentId;
        }
    }

    private WMDesignBounds UpdateFlowResizeSelection(FlowResizePresentation held, MacCanvasInteraction resize, double viewportScale)
    {
        var resized = MacCanvasResize.PreviewFlowContainerResize(
            held.OriginalLayer.Bounds, resize, viewportScale, DesktopMinimumResizeDip);
        held.Selection = held.OriginalLayer with { Bounds = resized };
        return resized;
    }

    private void ApplyDeferredFlowResize(WMTemplateEditorState owner)
    {
        if (flowResize is not { DeferredResize: { } resize } held
            || WMControlTree.Find(owner.Draft, resize.ControlId) is not WMContainer control) return;
        var revision = owner.CurrentRevision;
        owner.Mutate("调整尺寸", () => MacCanvasResize.Apply(control, held.OriginalLayer.Bounds, resize),
            WMTemplateChangeKind.Layout, [resize.ControlId]);
        if (owner.CurrentRevision != revision) held.DraftRevision = owner.CurrentRevision;
    }

    private void CompleteFlowResizePresentation(bool commit)
    {
        if (flowResize is not { } held) return;
        if (!commit) held.Selection = held.OriginalLayer;
        var waiting = commit
            ? held.DraftRevision is { } revision && presentedEditorRevision != revision
            : !ReferenceEquals(bitmap, held.Bitmap);
        if (waiting) held.AwaitingFrame = true;
        else ReleaseFlowResizePresentation();
        InvalidateVisual();
    }

    private void ReleaseFlowResizePresentation()
    {
        var held = flowResize;
        flowResize = null;
        if (held is { DeferLayout: false } && !ReferenceEquals(bitmap, held.Bitmap)) held.Bitmap.Dispose();
    }

    public void EndFailedPresentation()
    {
        if (flowResize is not { AwaitingFrame: true }) return;
        ReleaseFlowResizePresentation();
        InvalidateVisual();
    }
}
