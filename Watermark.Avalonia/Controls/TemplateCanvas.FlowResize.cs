using Avalonia.Input;
using Avalonia.Media.Imaging;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private FlowResizePresentation? flowResize;
    private long? presentedEditorRevision;

    private sealed class FlowResizePresentation(Bitmap bitmap, WMDesignSceneFrame frame,
        IReadOnlyList<WMDesignSceneLayer> hitOrder, WMDesignSceneLayer layer)
    {
        public Bitmap Bitmap { get; } = bitmap;
        public WMDesignSceneFrame Frame { get; } = frame;
        public IReadOnlyList<WMDesignSceneLayer> HitOrder { get; } = hitOrder;
        public WMDesignSceneLayer OriginalLayer { get; } = layer;
        public WMDesignSceneLayer Selection { get; set; } = layer;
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
            || handle is null or "rotate" || !ownsBitmap || bitmap is not { } image || frame is not { } scene
            || layer.HasSurface || LiveControl(layer.NodeId) is not WMContainer { Style.Position: WMPosition.Static }) return;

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
        if (held is not null && !ReferenceEquals(bitmap, held.Bitmap)) held.Bitmap.Dispose();
    }

    public void EndFailedPresentation()
    {
        if (flowResize is not { AwaitingFrame: true }) return;
        ReleaseFlowResizePresentation();
        InvalidateVisual();
    }
}
