using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Watermark.Avalonia.Controls;

/// <summary>Frosts just the filename band using the tile's already leased thumbnail.</summary>
internal sealed class PhotoCaptionGlass : Panel
{
    private static readonly IBrush Tint = new SolidColorBrush(Color.FromArgb(128, 14, 17, 23));
    private static readonly IBrush TopEdge = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255));
    private readonly BottomCrop crop;
    private readonly Image thumbnail;
    private bool resizing;

    public PhotoCaptionGlass(Image thumbnail)
    {
        this.thumbnail = thumbnail;
        crop = new BottomCrop(thumbnail) { Effect = new BlurEffect { Radius = 6 }, IsVisible = thumbnail.Source is not null };
        Children.Add(crop);
        Children.Add(new Border
        {
            Background = Tint,
            BorderBrush = TopEdge,
            BorderThickness = new Thickness(0, 0.5, 0, 0)
        });
        thumbnail.SizeChanged += (_, _) => InvalidateImage();
    }

    public void SetResizing(bool value)
    {
        if (resizing == value) return;
        resizing = value;
        InvalidateImage();
    }

    public void InvalidateImage()
    {
        // The tint and caption stay in place during a drag. Reapply the frost to the
        // final crop once, without running a blur pass for every intermediate size.
        crop.IsVisible = !resizing && thumbnail.Source is not null;
        if (crop.IsVisible) crop.InvalidateVisual();
    }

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
