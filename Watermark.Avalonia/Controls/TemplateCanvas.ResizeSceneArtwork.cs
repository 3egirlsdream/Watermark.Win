using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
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

        public static bool Supports(WMNativeScenePresentation source) =>
            HasNativePixels(source.Background) && source.Layers.Values.All(HasNativePixels);

        private static bool HasNativePixels(SKImage image) => image.ColorType is SKColorType.Bgra8888 or SKColorType.Rgba8888;

        public static ResizeSceneArtwork? Create(WMNativeScenePresentation source)
        {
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

        public void Draw(DrawingContext context, Rect surface, string selectedId, Matrix transform)
        {
            using var clip = context.PushClip(surface);
            context.DrawImage(background, surface);
            using var content = context.PushTransform(Matrix.CreateTranslation(frame.ContentViewport.X, frame.ContentViewport.Y));
            DrawChildren(null);

            void DrawChildren(string? parentId)
            {
                foreach (var layer in children[parentId])
                {
                    if (pixels.TryGetValue(layer.NodeId, out var bitmap))
                    {
                        if (layer.CompositeMode == WMDesignSceneCompositeMode.Backdrop)
                        {
                            var backdrop = layer.Bounds;
                            using var backdropPosition = context.PushTransform(LayerLocalTransform(backdrop, backdrop.X, backdrop.Y));
                            DesktopBackdropBlur.Draw(context, new Size(backdrop.Width, backdrop.Height),
                                layer.BackdropBlurRadius, layer.CornerRadius, mirrorEdges: true);
                        }
                        var bounds = layer.SurfaceBounds;
                        var rectangle = new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
                        if (layer.NodeId == selectedId)
                        {
                            using var motion = context.PushTransform(transform);
                            context.DrawImage(bitmap, rectangle);
                        }
                        else context.DrawImage(bitmap, rectangle);
                        continue;
                    }
                    if (layer.CompositeMode != WMDesignSceneCompositeMode.LogicalGroup) continue;
                    var group = layer.Bounds;
                    using var position = context.PushTransform(LayerLocalTransform(group, group.X, group.Y));
                    if (layer.Overflow == WMOverflow.Hidden)
                    {
                        using var groupClip = context.PushClip(new Rect(0, 0, group.Width, group.Height));
                        DrawChildren(layer.NodeId);
                    }
                    else DrawChildren(layer.NodeId);
                }
            }
        }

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
