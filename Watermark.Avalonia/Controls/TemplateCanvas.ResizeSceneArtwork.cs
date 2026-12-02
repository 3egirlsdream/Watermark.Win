using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Watermark.Editor;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    /// <summary>
    /// Zero-copy Skia viewport renderer backed directly by <see cref="WMDesignSceneCompositor"/>.
    /// Draws the exact same retained <see cref="SKImage"/> tree as offscreen export with zero
    /// intermediate Avalonia Bitmap copies and full per-component live overrides.
    /// </summary>
    private sealed class ResizeSceneArtwork(WMNativeScenePresentation source) : IDisposable
    {
        public WMNativeScenePresentation Source { get; } = source;

        public void Draw(
            DrawingContext context,
            Rect surface,
            Matrix view,
            WMDesignSceneFrame effectiveFrame,
            WMSceneLiveOverrides? liveOverrides,
            Action? drawSelection)
        {
            if (drawSelection is null)
            {
                using (context.PushTransform(view))
                    context.Custom(new SceneCompositeOperation(
                        surface,
                        effectiveFrame,
                        Source.Background,
                        Source.Layers,
                        liveOverrides,
                        WMSceneCompositePass.All));
                return;
            }

            using (context.PushTransform(view))
                context.Custom(new SceneCompositeOperation(
                    surface,
                    effectiveFrame,
                    Source.Background,
                    Source.Layers,
                    liveOverrides,
                    WMSceneCompositePass.BelowSelection));

            drawSelection();

            using (context.PushTransform(view))
                context.Custom(new SceneCompositeOperation(
                    surface,
                    effectiveFrame,
                    Source.Background,
                    Source.Layers,
                    liveOverrides,
                    WMSceneCompositePass.AboveSelection));
        }

        public void Dispose()
        {
            // Ownership of Source stays with LayeredCanvasPresentation.
        }

        private sealed class SceneCompositeOperation(
            Rect bounds,
            WMDesignSceneFrame frame,
            SKImage background,
            IReadOnlyDictionary<string, SKImage> layers,
            WMSceneLiveOverrides? liveOverrides,
            WMSceneCompositePass pass) : ICustomDrawOperation
        {
            public Rect Bounds => bounds;
            public bool HitTest(Point p) => false;
            public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
            public void Dispose() { }

            public void Render(ImmediateDrawingContext context)
            {
                var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
                if (feature is null) return;
                using var lease = feature.Lease();
                WMDesignSceneCompositor.Draw(
                    lease.SkCanvas,
                    lease.SkSurface,
                    frame,
                    background,
                    layers,
                    liveOverrides,
                    pass,
                    mirrorBackdropEdges: true);
            }
        }
    }

    private static Matrix LayerLocalTransform(WMDesignBounds bounds, double x, double y)
    {
        var t = bounds.Transform ?? new WMTransform();
        return Matrix.CreateTranslation(-bounds.Width / 2, -bounds.Height / 2)
            * Matrix.CreateScale(t.ScaleX, t.ScaleY)
            * Matrix.CreateRotation(t.Rotation * Math.PI / 180)
            * Matrix.CreateTranslation(x + bounds.Width / 2 + t.OffsetXPercent * bounds.ParentWidth / 100,
                y + bounds.Height / 2 + t.OffsetYPercent * bounds.ParentHeight / 100);
    }
}
