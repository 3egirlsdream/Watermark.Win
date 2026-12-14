using System.Buffers.Binary;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using SkiaSharp;
using Watermark.Avalonia.Galleries;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class GalleryThumbnailStoreMergeTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("litograph-thumb-merge-").FullName;

    [AvaloniaFact]
    public void MergedPairThumbnailUsesEmbeddedPreviewBeforeCompanionJpg()
    {
        var cacheDir = Path.Combine(root, "cache");
        var store = new GalleryThumbnailStore(cacheDir);

        // Main JPEG is solid BLUE, but its EXIF embedded JPEG thumbnail (>= 160px) is solid RED.
        var embeddedThumb = EncodeSolidJpeg(200, 150, SKColors.Red);
        var mainJpgBytes = InjectExifThumbnail(EncodeSolidJpeg(320, 240, SKColors.Blue), embeddedThumb);
        var jpgPath = Path.Combine(root, "IMG_001.JPG");
        var rawPath = Path.Combine(root, "IMG_001.ARW");
        File.WriteAllBytes(jpgPath, mainJpgBytes);
        File.WriteAllBytes(rawPath, [0x00, 0x01, 0x02, 0x03]); // Dummy unreadable RAW

        using var bitmap = store.LoadMergedPair(jpgPath, rawPath, "v1", edge: 160, CancellationToken.None);
        Assert.NotNull(bitmap);
        var pixel = SampleCenterColor(bitmap!);
        Assert.True(pixel.Red > 200 && pixel.Blue < 40, $"Expected embedded RED thumbnail, got R={pixel.Red}, G={pixel.Green}, B={pixel.Blue}");
    }

    [AvaloniaFact]
    public void MergedPairThumbnailFallsBackToCompanionJpgBeforeRawWhenNoEmbeddedThumbnail()
    {
        var cacheDir = Path.Combine(root, "cache");
        var store = new GalleryThumbnailStore(cacheDir);

        var jpgPath = Path.Combine(root, "IMG_002.JPG");
        var rawPath = Path.Combine(root, "IMG_002.ARW");
        File.WriteAllBytes(jpgPath, EncodeSolidJpeg(320, 240, SKColors.LimeGreen));
        File.WriteAllBytes(rawPath, [0x00, 0x01, 0x02, 0x03]); // Dummy unreadable RAW

        using var bitmap = store.LoadMergedPair(jpgPath, rawPath, "v2", edge: 160, CancellationToken.None);
        Assert.NotNull(bitmap);
        var pixel = SampleCenterColor(bitmap!);
        Assert.True(pixel.Green > 160 && pixel.Red < 80, $"Expected companion GREEN JPG, got R={pixel.Red}, G={pixel.Green}, B={pixel.Blue}");
    }

    [AvaloniaFact]
    public void MergedPairThumbnailFallsBackToRawEmbeddedPreviewWhenCompanionJpgIsCorrupted()
    {
        var cacheDir = Path.Combine(root, "cache");
        var store = new GalleryThumbnailStore(cacheDir);

        var jpgPath = Path.Combine(root, "IMG_003.JPG");
        var rafPath = Path.Combine(root, "IMG_003.RAF");
        File.WriteAllBytes(jpgPath, [0x11, 0x22, 0x33, 0x44]); // Corrupted JPG
        // Valid Fujifilm RAF container header with an embedded YELLOW JPEG preview at offset 96.
        var yellowPreview = EncodeSolidJpeg(240, 180, SKColors.Gold);
        var raf = new byte[96 + yellowPreview.Length];
        "FUJIFILMCCD-RAW "u8.CopyTo(raf);
        BinaryPrimitives.WriteUInt32BigEndian(raf.AsSpan(84, 4), 96u);
        BinaryPrimitives.WriteUInt32BigEndian(raf.AsSpan(88, 4), (uint)yellowPreview.Length);
        yellowPreview.CopyTo(raf.AsSpan(96));
        File.WriteAllBytes(rafPath, raf);

        using var bitmap = store.LoadMergedPair(jpgPath, rafPath, "v3", edge: 160, CancellationToken.None);
        Assert.NotNull(bitmap);
        var pixel = SampleCenterColor(bitmap!);
        Assert.True(pixel.Red > 200 && pixel.Green > 160 && pixel.Blue < 60,
            $"Expected fallback RAF embedded GOLD preview, got R={pixel.Red}, G={pixel.Green}, B={pixel.Blue}");
    }

    private static byte[] EncodeSolidJpeg(int width, int height, SKColor color)
    {
        using var bmp = new SKBitmap(width, height);
        bmp.Erase(color);
        using var data = bmp.Encode(SKEncodedImageFormat.Jpeg, 92);
        return data.ToArray();
    }

    private static byte[] InjectExifThumbnail(byte[] jpegBytes, byte[] thumbJpeg)
    {
        // Build a minimal TIFF little-endian EXIF APP1 segment containing IFD0 -> IFD1 with tags 513 (offset) & 514 (length).
        // Header (8) + IFD0 (2 + 12 + 4 = 18 -> offset 26) + IFD1 (2 + 24 + 4 = 30 -> offset 56) + thumbJpeg
        const int ifd0Offset = 8;
        const int ifd1Offset = 26;
        const int thumbOffset = 56;
        var tiff = new byte[thumbOffset + thumbJpeg.Length];
        tiff[0] = (byte)'I';
        tiff[1] = (byte)'I';
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), ifd0Offset);

        // IFD0: 1 dummy tag (Orientation = 1), next IFD = ifd1Offset
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(ifd0Offset), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(ifd0Offset + 2), 274);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(ifd0Offset + 4), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(ifd0Offset + 6), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(ifd0Offset + 10), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(ifd0Offset + 14), ifd1Offset);

        // IFD1: 2 tags (513 = JPEGInterchangeFormat, 514 = JPEGInterchangeFormatLength)
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(ifd1Offset), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(ifd1Offset + 2), 513);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(ifd1Offset + 4), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(ifd1Offset + 6), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(ifd1Offset + 10), thumbOffset);

        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(ifd1Offset + 14), 514);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(ifd1Offset + 16), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(ifd1Offset + 18), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(ifd1Offset + 22), (uint)thumbJpeg.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(ifd1Offset + 26), 0);

        thumbJpeg.CopyTo(tiff.AsSpan(thumbOffset));

        var app1PayloadLength = 2 + 6 + tiff.Length; // length field + "Exif\0\0" + tiff
        using var output = new MemoryStream(jpegBytes.Length + app1PayloadLength + 2);
        output.Write(jpegBytes, 0, 2); // SOI
        output.WriteByte(0xFF);
        output.WriteByte(0xE1);
        Span<byte> lenBytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(lenBytes, (ushort)app1PayloadLength);
        output.Write(lenBytes);
        output.Write("Exif\0\0"u8);
        output.Write(tiff);
        output.Write(jpegBytes, 2, jpegBytes.Length - 2);
        return output.ToArray();
    }

    private static SKColor SampleCenterColor(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var sk = new SKBitmap(info);
        bitmap.CopyPixels(new PixelRect(0, 0, size.Width, size.Height), sk.GetPixels(), info.RowBytes * size.Height, info.RowBytes);
        return sk.GetPixel(size.Width / 2, size.Height / 2);
    }

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch { }
    }
}
