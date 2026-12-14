using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Watermark.Avalonia.Controls;

public sealed class PhotoHistogramData
{
    public const int BinCount = 64;
    public int[] Red { get; }
    public int[] Green { get; }
    public int[] Blue { get; }
    public int[] Luminance { get; }
    public int Peak { get; }
    public int LuminancePeak { get; }
    public byte MeanR { get; }
    public byte MeanG { get; }
    public byte MeanB { get; }
    public bool ShadowClipped { get; }
    public bool HighlightClipped { get; }

    private PhotoHistogramData(int[] red, int[] green, int[] blue, int[] luminance, int peak, int luminancePeak,
        byte meanR, byte meanG, byte meanB, bool shadowClipped, bool highlightClipped)
    {
        Red = red;
        Green = green;
        Blue = blue;
        Luminance = luminance;
        Peak = peak;
        LuminancePeak = luminancePeak;
        MeanR = meanR;
        MeanG = meanG;
        MeanB = meanB;
        ShadowClipped = shadowClipped;
        HighlightClipped = highlightClipped;
    }

    public static PhotoHistogramData? FromRgba(ReadOnlySpan<byte> rgba)
    {
        var r = new int[BinCount];
        var g = new int[BinCount];
        var b = new int[BinCount];
        var l = new int[BinCount];
        var peak = 0;
        var lPeak = 0;
        long sumR = 0, sumG = 0, sumB = 0, count = 0;
        long shadowClip = 0, highlightClip = 0;
        for (var i = 0; i + 3 < rgba.Length; i += 4)
        {
            if (rgba[i + 3] == 0) continue;
            var rv = rgba[i];
            var gv = rgba[i + 1];
            var bv = rgba[i + 2];
            var lv = (byte)((54 * rv + 183 * gv + 19 * bv) >> 8);
            var rb = ++r[rv >> 2];
            var gb = ++g[gv >> 2];
            var bb = ++b[bv >> 2];
            var lb = ++l[lv >> 2];
            if (rb > peak) peak = rb;
            if (gb > peak) peak = gb;
            if (bb > peak) peak = bb;
            if (lb > lPeak) lPeak = lb;
            sumR += rv;
            sumG += gv;
            sumB += bv;
            count++;
            if (rv <= 2 && gv <= 2 && bv <= 2) shadowClip++;
            if (rv >= 253 && gv >= 253 && bv >= 253) highlightClip++;
        }
        if (count == 0 || peak == 0) return null;
        return new PhotoHistogramData(r, g, b, l, peak, lPeak,
            (byte)(sumR / count), (byte)(sumG / count), (byte)(sumB / count),
            shadowClip * 100 >= count * 2, highlightClip * 100 >= count * 2);
    }

    public static PhotoHistogramData? FromBitmap(Bitmap? source)
    {
        if (source is null) return null;
        try
        {
            using var target = new WriteableBitmap(source.PixelSize, source.Dpi, PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            using var buffer = target.Lock();
            source.CopyPixels(buffer);
            var pixels = new byte[buffer.RowBytes * buffer.Size.Height];
            Marshal.Copy(buffer.Address, pixels, 0, pixels.Length);
            var step = Math.Max(1, Math.Min(buffer.Size.Width, buffer.Size.Height) / 160);
            var r = new int[BinCount];
            var g = new int[BinCount];
            var b = new int[BinCount];
            var l = new int[BinCount];
            var peak = 0;
            var lPeak = 0;
            long sumR = 0, sumG = 0, sumB = 0, count = 0;
            long shadowClip = 0, highlightClip = 0;
            for (var y = 0; y < buffer.Size.Height; y += step)
            {
                var row = y * buffer.RowBytes;
                for (var x = 0; x < buffer.Size.Width; x += step)
                {
                    var i = row + 4 * x;
                    if (pixels[i + 3] == 0) continue;
                    var bv = pixels[i];
                    var gv = pixels[i + 1];
                    var rv = pixels[i + 2];
                    var lv = (byte)((54 * rv + 183 * gv + 19 * bv) >> 8);
                    var rb = ++r[rv >> 2];
                    var gb = ++g[gv >> 2];
                    var bb = ++b[bv >> 2];
                    var lb = ++l[lv >> 2];
                    if (rb > peak) peak = rb;
                    if (gb > peak) peak = gb;
                    if (bb > peak) peak = bb;
                    if (lb > lPeak) lPeak = lb;
                    sumR += rv;
                    sumG += gv;
                    sumB += bv;
                    count++;
                    if (rv <= 2 && gv <= 2 && bv <= 2) shadowClip++;
                    if (rv >= 253 && gv >= 253 && bv >= 253) highlightClip++;
                }
            }
            if (count == 0 || peak == 0) return null;
            return new PhotoHistogramData(r, g, b, l, peak, lPeak,
                (byte)(sumR / count), (byte)(sumG / count), (byte)(sumB / count),
                shadowClip * 100 >= count * 2, highlightClip * 100 >= count * 2);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }
}

public sealed class PhotoHistogram : Control
{
    private static readonly IBrush[] FillBrushes =
    [
        new SolidColorBrush(Color.FromArgb(84, 219, 89, 84)),
        new SolidColorBrush(Color.FromArgb(84, 67, 177, 122)),
        new SolidColorBrush(Color.FromArgb(84, 93, 135, 226))
    ];
    private static readonly Pen[] StrokePens =
    [
        new(new SolidColorBrush(Color.FromArgb(190, 219, 89, 84)), 1.25),
        new(new SolidColorBrush(Color.FromArgb(190, 67, 177, 122)), 1.25),
        new(new SolidColorBrush(Color.FromArgb(190, 93, 135, 226)), 1.25)
    ];
    private static readonly Pen GuidePen = new(new SolidColorBrush(Color.FromArgb(28, 100, 116, 139)), 1);
    private PhotoHistogramData? data;
    public PhotoHistogramData? Data => data;
    public bool Available => data is { Peak: > 0 };

    public void SetSource(Bitmap? source)
    {
        data = PhotoHistogramData.FromBitmap(source);
        InvalidateVisual();
    }

    public void SetData(PhotoHistogramData? next)
    {
        data = next;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (data is not { Peak: > 0 } current || Bounds.Width <= 0 || Bounds.Height <= 0) return;

        // Quarter-stop tone guides (shadows / midtones / highlights)
        for (var q = 1; q <= 3; q++)
        {
            var x = Bounds.Width * q / 4;
            context.DrawLine(GuidePen, new Point(x, 4), new Point(x, Bounds.Height));
        }

        var topPad = 6.0;
        var usableHeight = Math.Max(1, Bounds.Height - topPad);
        int[][] channels = [current.Red, current.Green, current.Blue];
        for (var c = 0; c < channels.Length; c++)
        {
            var channel = channels[c];
            var fillGeometry = new StreamGeometry();
            var strokeGeometry = new StreamGeometry();
            using (var g = fillGeometry.Open())
            using (var s = strokeGeometry.Open())
            {
                g.BeginFigure(new Point(0, Bounds.Height), true);
                for (var i = 0; i < channel.Length; i++)
                {
                    var pt = new Point(i * Bounds.Width / (PhotoHistogramData.BinCount - 1), topPad + usableHeight * (1 - Math.Sqrt((double)channel[i] / current.Peak)));
                    g.LineTo(pt);
                    if (i == 0) s.BeginFigure(pt, false);
                    else s.LineTo(pt);
                }
                g.LineTo(new Point(Bounds.Width, Bounds.Height));
                g.EndFigure(true);
                s.EndFigure(false);
            }
            context.DrawGeometry(FillBrushes[c], null, fillGeometry);
            context.DrawGeometry(null, StrokePens[c], strokeGeometry);
        }
    }
}
