using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Rendering;

/// <summary>
/// Holds either an 8-bit unpremultiplied sRGB RGBA upload buffer (non-RAW photos)
/// or a 16-bit IEEE-754 half-float linear Camera RGB buffer (RAW photos).
/// </summary>
public sealed record NativeColorSource(
    string Key,
    int Width,
    int Height,
    byte[]? Rgba,
    ushort[]? HalfFloatRgba = null)
{
    public bool IsHalfFloat => HalfFloatRgba is not null;

    public static unsafe NativeColorSource Capture(string key, Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var bytes = new byte[checked(size.Width * size.Height * 4)];
        fixed (byte* pointer = bytes)
            bitmap.CopyPixels(new Buffer((IntPtr)pointer, size));
        return new(key, size.Width, size.Height, bytes);
    }

    public static NativeColorSource LoadCameraLinear(string key, string linearWm16Path)
    {
        var (width, height, halfs) = WMHighPrecisionImage.ReadLinearHalfFloatRgba(linearWm16Path);
        return new(key, width, height, null, halfs);
    }

    private sealed class Buffer(IntPtr address, PixelSize size) : ILockedFramebuffer
    {
        public IntPtr Address => address;
        public PixelSize Size => size;
        public int RowBytes => checked(size.Width * 4);
        public Vector Dpi => new(96, 96);
        public PixelFormat Format => PixelFormat.Rgba8888;
        public AlphaFormat AlphaFormat => AlphaFormat.Unpremul;
        public void Dispose() { }
    }
}
