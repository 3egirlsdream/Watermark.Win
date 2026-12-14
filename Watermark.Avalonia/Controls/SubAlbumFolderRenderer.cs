using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Watermark.Avalonia.Controls;

/// <summary>
/// Purely static, zero-animation 3-card fanned/folded photo stack renderer for merged SubAlbum tiles.
/// Renders only the inner folded photographic cards (without an outer folder shell) so the cards
/// fill the square tile generously while scrolling smoothly at 60fps.
/// </summary>
internal static class SubAlbumFolderRenderer
{
    private static readonly ConditionalWeakTable<Bitmap, SKImage> BitmapImageCache = new();

    public static void DrawStaticFolder(
        DrawingContext context,
        Rect bounds,
        IImage?[] coverPixels,
        PhotoMergeGroup group,
        double cornerRadius)
    {
        if (bounds.Width <= 4 || bounds.Height <= 4) return;

        var cardCount = Math.Clamp(group.ShotCount, 2, 3);
        var bitmaps = new Bitmap?[cardCount];
        for (var i = 0; i < cardCount && i < coverPixels.Length; i++)
            bitmaps[i] = coverPixels[i] as Bitmap;

        context.Custom(new StaticCardStackDrawOperation(bounds, bitmaps, (float)cornerRadius));
    }

    private sealed class StaticCardStackDrawOperation(Rect bounds, Bitmap?[] bitmaps, float cornerRadius) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => bounds.Contains(p);
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature is null) return;
            using var lease = feature.Lease();
            if (lease.CurrentOpacity <= 0) return;

            var canvas = lease.SkCanvas;
            var save = canvas.Save();
            try
            {
                var tileRect = new SKRect(
                    (float)bounds.X,
                    (float)bounds.Y,
                    (float)bounds.Right,
                    (float)bounds.Bottom);

                using (var tileClip = new SKRoundRect(tileRect, cornerRadius))
                    canvas.ClipRoundRect(tileClip, antialias: true);

                // Clean studio mat surface behind the folded cards
                using (var bgPaint = new SKPaint
                {
                    IsAntialias = true,
                    Shader = SKShader.CreateLinearGradient(
                        new SKPoint(tileRect.Left, tileRect.Top),
                        new SKPoint(tileRect.Right, tileRect.Bottom),
                        [SKColor.Parse("#F5F7FB"), SKColor.Parse("#E7EDF6")],
                        SKShaderTileMode.Clamp)
                })
                {
                    canvas.DrawRect(tileRect, bgPaint);
                }

                var w = tileRect.Width;
                var h = tileRect.Height;

                // Generous card dimensions without outer folder chrome
                var cardW = w * 0.62f;
                var cardH = h * 0.72f;
                var baseLeft = tileRect.Left + (w - cardW) * 0.5f;
                var baseTop = tileRect.Top + (h - cardH) * 0.48f;

                if (bitmaps.Length >= 3)
                {
                    // Back card (index 2) - fanned right
                    DrawStaticCard(canvas, baseLeft, baseTop, cardW, cardH, bitmaps[2], 2,
                        txPct: 0.19f, tyPct: 0.01f, rotDeg: 11.5f, scale: 0.93f);
                    // Middle card (index 1) - slight lift center-right
                    DrawStaticCard(canvas, baseLeft, baseTop, cardW, cardH, bitmaps[1], 1,
                        txPct: 0.03f, tyPct: -0.05f, rotDeg: 1.5f, scale: 0.97f);
                    // Front card (index 0) - fanned left-front
                    DrawStaticCard(canvas, baseLeft, baseTop, cardW, cardH, bitmaps[0], 0,
                        txPct: -0.12f, tyPct: 0.02f, rotDeg: -8.0f, scale: 1.00f);
                }
                else
                {
                    // 2-shot stack: balanced 2-card fan
                    DrawStaticCard(canvas, baseLeft, baseTop, cardW, cardH, bitmaps.Length > 1 ? bitmaps[1] : null, 1,
                        txPct: 0.14f, tyPct: -0.02f, rotDeg: 8.5f, scale: 0.95f);
                    DrawStaticCard(canvas, baseLeft, baseTop, cardW, cardH, bitmaps.Length > 0 ? bitmaps[0] : null, 0,
                        txPct: -0.10f, tyPct: 0.02f, rotDeg: -6.5f, scale: 1.00f);
                }
            }
            finally
            {
                canvas.RestoreToCount(save);
            }
        }

        private static void DrawStaticCard(
            SKCanvas canvas,
            float left, float top, float cardW, float cardH,
            Bitmap? bitmap,
            int slotIndex,
            float txPct, float tyPct, float rotDeg, float scale)
        {
            var save = canvas.Save();
            try
            {
                // Pivot around lower-center so cards fan out like a hand of physical prints
                var ox = left + cardW * 0.50f;
                var oy = top + cardH * 0.86f;
                canvas.Translate(ox + txPct * cardW, oy + tyPct * cardH);
                canvas.RotateDegrees(rotDeg);
                canvas.Scale(scale);
                canvas.Translate(-ox, -oy);

                var cardRect = new SKRect(left, top, left + cardW, top + cardH);
                var cardRadius = Math.Clamp(cardW * 0.075f, 4f, 9f);

                // Dual layered soft drop shadow
                var mainShadow = cardRect;
                mainShadow.Offset(0, Math.Max(2f, cardH * 0.04f));
                using (var mask = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, Math.Max(3f, cardW * 0.055f)))
                using (var shadow = new SKPaint { IsAntialias = true, MaskFilter = mask, Color = new SKColor(15, 23, 42, 46) })
                    canvas.DrawRoundRect(mainShadow, cardRadius, cardRadius, shadow);

                var contactShadow = cardRect;
                contactShadow.Offset(0, 1f);
                using (var mask = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 1.5f))
                using (var shadow = new SKPaint { IsAntialias = true, MaskFilter = mask, Color = new SKColor(15, 23, 42, 26) })
                    canvas.DrawRoundRect(contactShadow, cardRadius, cardRadius, shadow);

                // Crisp white photographic mat frame
                using (var mat = new SKPaint { Color = SKColors.White, IsAntialias = true })
                    canvas.DrawRoundRect(cardRect, cardRadius, cardRadius, mat);

                // Subtle hairline rim on white mat so overlapping white cards separate cleanly
                var rimRect = new SKRect(cardRect.Left + 0.4f, cardRect.Top + 0.4f, cardRect.Right - 0.4f, cardRect.Bottom - 0.4f);
                using (var rim = new SKPaint { Color = new SKColor(15, 23, 42, 24), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.8f })
                    canvas.DrawRoundRect(rimRect, Math.Max(1f, cardRadius - 0.4f), Math.Max(1f, cardRadius - 0.4f), rim);

                var matPad = Math.Clamp(cardW * 0.042f, 2f, 4.5f);
                var innerRect = new SKRect(cardRect.Left + matPad, cardRect.Top + matPad, cardRect.Right - matPad, cardRect.Bottom - matPad);
                if (innerRect.Width > 2 && innerRect.Height > 2)
                {
                    var innerSave = canvas.Save();
                    var innerRadius = Math.Max(2f, cardRadius - matPad * 0.65f);
                    using (var rrect = new SKRoundRect(innerRect, innerRadius))
                        canvas.ClipRoundRect(rrect, antialias: true);

                    var image = ResolveSkImage(bitmap);
                    if (image is not null)
                    {
                        DrawImageCover(canvas, image, innerRect);
                    }
                    else
                    {
                        var placeholder = FrostedFolderCard.CreateCoolArchivalPlaceholder(slotIndex);
                        placeholder.VectorRenderer?.Invoke(canvas, innerRect);
                    }
                    canvas.RestoreToCount(innerSave);
                }
            }
            finally
            {
                canvas.RestoreToCount(save);
            }
        }

        private static SKImage? ResolveSkImage(Bitmap? bitmap)
        {
            if (bitmap is null) return null;
            if (BitmapImageCache.TryGetValue(bitmap, out var cached)) return cached;
            try
            {
                var size = bitmap.PixelSize;
                if (size.Width <= 0 || size.Height <= 0) return null;
                var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                var stride = info.RowBytes;
                using var skBitmap = new SKBitmap(info);
                bitmap.CopyPixels(new PixelRect(0, 0, size.Width, size.Height), skBitmap.GetPixels(), stride * size.Height, stride);
                var img = SKImage.FromBitmap(skBitmap);
                if (img is not null) BitmapImageCache.AddOrUpdate(bitmap, img);
                return img;
            }
            catch
            {
                return null;
            }
        }

        private static void DrawImageCover(SKCanvas canvas, SKImage image, SKRect dest)
        {
            var iw = (float)image.Width;
            var ih = (float)image.Height;
            if (iw <= 0 || ih <= 0 || dest.Width <= 0 || dest.Height <= 0) return;
            var scale = Math.Max(dest.Width / iw, dest.Height / ih);
            var srcW = dest.Width / scale;
            var srcH = dest.Height / scale;
            var srcX = (iw - srcW) * 0.5f;
            var srcY = (ih - srcH) * 0.5f;
            var src = new SKRect(srcX, srcY, srcX + srcW, srcY + srcH);
            using var paint = new SKPaint { IsAntialias = true };
            canvas.DrawImage(image, src, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        }
    }
}
