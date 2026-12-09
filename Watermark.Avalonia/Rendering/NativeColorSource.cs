using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Watermark.Avalonia.Rendering;

/// <summary>Copies the already decoded display bitmap into an unpremultiplied RGBA upload buffer.</summary>
public sealed record NativeColorSource(string Key, int Width, int Height, byte[] Rgba)
{
    public static unsafe NativeColorSource Capture(string key, Bitmap bitmap)
    {
        var size = bitmap.PixelSize; var bytes = new byte[checked(size.Width * size.Height * 4)];
        fixed (byte* pointer = bytes)
            bitmap.CopyPixels(new Buffer((IntPtr)pointer, size));
        return new(key, size.Width, size.Height, bytes);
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
