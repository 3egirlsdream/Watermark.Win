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
        private WMNativeScenePresentation Source => source;
        private int references = 1;
        private bool retired;

        private ResizeSceneArtwork Retain()
        {
            // Recording runs on the UI thread while the canvas still owns this artwork.
            Interlocked.Increment(ref references);
            return this;
        }

        private void Release()
        {
            if (Interlocked.Decrement(ref references) == 0) source.Dispose();
        }

        public void Dispose()
        {
            if (retired) return;
            retired = true;
            Release();
        }

        public void Draw(
            DrawingContext context,
            Rect surface,
            Matrix view,
            WMDesignSceneFrame effectiveFrame,
            WMSceneLiveOverrides? liveOverrides,
            Action? drawSelection)
        {
            if (drawSelection is null) DrawPass(WMSceneCompositePass.All);
            else
            {
                DrawPass(WMSceneCompositePass.BelowSelection);
                drawSelection();
                DrawPass(WMSceneCompositePass.AboveSelection);
            }

            void DrawPass(WMSceneCompositePass pass)
            {
                using (context.PushTransform(view))
                    context.Custom(new SceneCompositeOperation(surface, effectiveFrame, this, liveOverrides, pass));
            }
        }

        private sealed class SceneCompositeOperation(
            Rect bounds,
            WMDesignSceneFrame frame,
            ResizeSceneArtwork artwork,
            WMSceneLiveOverrides? liveOverrides,
            WMSceneCompositePass pass) : ICustomDrawOperation
        {
            // The compositor may replay this operation after the UI has published a newer crop.
            private ResizeSceneArtwork? lease = artwork.Retain();
            public Rect Bounds => bounds;
            public bool HitTest(Point p) => false;
            public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
            public void Dispose()
            {
                Interlocked.Exchange(ref lease, null)?.Release();
                GC.SuppressFinalize(this);
            }

            // Immediate drawing contexts can render an operation without calling Dispose.
            ~SceneCompositeOperation() => Interlocked.Exchange(ref lease, null)?.Release();

            public void Render(ImmediateDrawingContext context)
            {
                var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
                if (feature is null || lease is not { } owner) return;
                using var skia = feature.Lease();
                WMDesignSceneCompositor.Draw(
                    skia.SkCanvas,
                    skia.SkSurface,
                    frame,
                    owner.Source.Background,
                    owner.Source.Layers,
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
