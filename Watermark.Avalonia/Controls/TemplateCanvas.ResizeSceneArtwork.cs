using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
using Watermark.Editor;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

public sealed partial class TemplateCanvas
{
    private sealed class ResizeSceneArtwork(
        Bitmap background, Dictionary<string, Bitmap> pixels, WMDesignSceneFrame frame) : IDisposable
    {
        private readonly ILookup<string?, WMDesignSceneLayer> children = frame.Layers
            .Where(layer => layer.IsVisible)
            .ToLookup(layer => layer.ParentId, StringComparer.Ordinal);

        private static bool HasNativePixels(SKImage image) => image.ColorType is SKColorType.Bgra8888 or SKColorType.Rgba8888;

        public static ResizeSceneArtwork? Create(WMNativeScenePresentation source)
        {
            if (!HasNativePixels(source.Background) || !source.Layers.Values.All(HasNativePixels)) return null;
            var background = CopyPixels(source.Background);
            if (background is null) return null;
            var layers = new Dictionary<string, Bitmap>(StringComparer.Ordinal);
            var completed = false;
            try
            {
                foreach (var (id, image) in source.Layers)
                {
                    var layer = CopyPixels(image);
                    if (layer is null) return null;
                    layers.Add(id, layer);
                }
                var artwork = new ResizeSceneArtwork(background, layers, source.Frame);
                completed = true;
                return artwork;
            }
            finally
            {
                if (!completed)
                {
                    background.Dispose();
                    foreach (var bitmap in layers.Values) bitmap.Dispose();
                }
            }
        }

        private static Bitmap? CopyPixels(SKImage image)
        {
            using var data = image.PeekPixels();
            if (data is null) return null;
            return new Bitmap(data.ColorType == SKColorType.Bgra8888 ? PixelFormat.Bgra8888 : PixelFormat.Rgba8888,
                data.AlphaType == SKAlphaType.Premul ? AlphaFormat.Premul : AlphaFormat.Unpremul,
                data.GetPixels(), new PixelSize(data.Width, data.Height), new Vector(96, 96), data.RowBytes);
        }

        public void Draw(DrawingContext context, Rect surface, Matrix view, string? selectedId, Matrix transform, Action? drawSelection)
        {
            DrawRootLayers(aboveSelection: false);
            if (drawSelection is not null)
            {
                drawSelection();
                DrawRootLayers(aboveSelection: true);
            }

            void DrawRootLayers(bool aboveSelection)
            {
                using var viewport = context.PushTransform(view);
                using var clip = context.PushClip(surface);
                var origin = frame.ContentViewport;
                using var content = context.PushTransform(Matrix.CreateTranslation(origin.X, origin.Y));
                if (!aboveSelection)
                {
                    // The desktop canvas paints negative root branches below the base image.
                    // Descendants retain their order within each branch.
                    foreach (var layer in children[null])
                        if (layer.ZIndex < 0)
                            DrawLayer(layer);
                    context.DrawImage(background, new Rect(surface.X - origin.X, surface.Y - origin.Y, surface.Width, surface.Height));
                }
                foreach (var layer in children[null])
                    if (layer.ZIndex >= 0 && (drawSelection is null || WMNativeDesignerSession.IsAboveDesktopSelection(layer) == aboveSelection))
                        DrawLayer(layer);
            }

            void DrawLayer(WMDesignSceneLayer layer)
            {
                var isMoving = layer.NodeId == selectedId && transform != Matrix.Identity;
                if (pixels.TryGetValue(layer.NodeId, out var bitmap))
                {
                    var bounds = layer.SurfaceBounds;
                    if (layer.CompositeMode == WMDesignSceneCompositeMode.Backdrop)
                    {
                        var backdrop = layer.Bounds;
                        using var backdropPosition = context.PushTransform(LayerLocalTransform(backdrop, backdrop.X, backdrop.Y));
                        // Center the raster's motion on the filter's local layout box.
                        using var backdropMotion = isMoving ? context.PushTransform(MotionInLocalBox(transform,
                            bounds.X + (bounds.Width - backdrop.Width) / 2,
                            bounds.Y + (bounds.Height - backdrop.Height) / 2)) : default;
                        DesktopBackdropBlur.Draw(context, new Size(backdrop.Width, backdrop.Height),
                            layer.BackdropBlurRadius, layer.CornerRadius, mirrorEdges: true);
                    }
                    var rectangle = new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
                    using var motion = isMoving ? context.PushTransform(transform) : default;
                    context.DrawImage(bitmap, rectangle);
                    return;
                }
                if (layer.CompositeMode != WMDesignSceneCompositeMode.LogicalGroup) return;
                var group = layer.Bounds;
                using var position = context.PushTransform(LayerLocalTransform(group, group.X, group.Y));
                using var groupMotion = isMoving
                    ? context.PushTransform(MotionInLocalBox(transform, group.X, group.Y)) : default;
                using var groupClip = layer.Overflow == WMOverflow.Hidden
                    ? context.PushClip(new Rect(0, 0, group.Width, group.Height)) : default;
                foreach (var child in children[layer.NodeId]) DrawLayer(child);
            }
        }

        // Apply the gesture inside the group's own rotation and scale.
        private static Matrix MotionInLocalBox(Matrix motion, double x, double y) =>
            Matrix.CreateTranslation(x, y) * motion * Matrix.CreateTranslation(-x, -y);

        public void Dispose()
        {
            background.Dispose();
            foreach (var layer in pixels.Values) layer.Dispose();
        }
    }

    private static Matrix LayerLocalTransform(WMDesignBounds bounds, double x, double y)
    {
        var t = bounds.Transform;
        return Matrix.CreateTranslation(-bounds.Width / 2, -bounds.Height / 2)
            * Matrix.CreateScale(t.ScaleX, t.ScaleY)
            * Matrix.CreateRotation(t.Rotation * Math.PI / 180)
            * Matrix.CreateTranslation(x + bounds.Width / 2 + t.OffsetXPercent * bounds.ParentWidth / 100,
                y + bounds.Height / 2 + t.OffsetYPercent * bounds.ParentHeight / 100);
    }
}
