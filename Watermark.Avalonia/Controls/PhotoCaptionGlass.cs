using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>Frosts just the filename band using the tile's already leased thumbnail.</summary>
internal sealed class PhotoCaptionGlass : Panel
{
    private static readonly IBrush Tint = new SolidColorBrush(Color.FromArgb(120, 15, 18, 23));
    private readonly BottomCrop crop;

    public PhotoCaptionGlass(Image thumbnail)
    {
        crop = new BottomCrop(thumbnail) { Effect = new BlurEffect { Radius = 6 } };
        Children.Add(crop);
        Children.Add(new Border { Background = Tint });
        thumbnail.SizeChanged += (_, _) => InvalidateImage();
    }

    public void InvalidateImage() => crop.InvalidateVisual();

    private sealed class BottomCrop(Image thumbnail) : Control
    {
        public override void Render(DrawingContext context)
        {
            var frame = thumbnail.Bounds.Size;
            if (thumbnail.Source is not { Size: { Width: > 0, Height: > 0 } } image ||
                frame.Width <= 0 || frame.Height <= 0 || Bounds.Height <= 0) return;
            // Match the centered UniformToFill crop used by Image, sampling only its bottom strip.
            var scale = Math.Max(frame.Width / image.Size.Width, frame.Height / image.Size.Height);
            var height = Math.Min(Bounds.Height, frame.Height);
            var x = (image.Size.Width - frame.Width / scale) / 2;
            var y = (image.Size.Height + frame.Height / scale) / 2 - height / scale;
            context.DrawImage(image, new Rect(x, y, frame.Width / scale, height / scale),
                new Rect(0, Bounds.Height - height, Bounds.Width, height));
        }
    }
}
