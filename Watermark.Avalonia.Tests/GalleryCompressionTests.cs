using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BitMiracle.LibJpeg.Classic;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class GalleryCompressionTests
{
    private static readonly GalleryCompressionOptions Lossless = new(true, 90);
    private static readonly GalleryCompressionOptions LowLoss = new(false, 87.4);
    private static readonly byte[] Exif =
        [69, 120, 105, 102, 0, 0, 73, 73, 42, 0, 8, 0, 0, 0, 1, 0, 18, 1, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0, 0];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void JpegKeepsMetadataOrientationAndDimensions(bool lossless)
    {
        var icc = "ICC_PROFILE\0"u8.ToArray().Concat(new byte[] { 1, 1 })
            .Concat(JpegMetadataHelper.CreateSrgbIccProfile()).ToArray();
        var xmp = "http://ns.adobe.com/xap/1.0/\0<xmpmeta>owner</xmpmeta>"u8.ToArray();
        var iptc = "Photoshop 3.0\0IPTC dataset"u8.ToArray();
        var original = Jpeg((0xe1, Exif), (0xe1, xmp), (0xe2, icc), (0xed, iptc), (0xfe, "comment"u8.ToArray()));
        var compressed = JpegPhotoCompression.Encode(original, lossless ? Lossless : LowLoss, default);
        Assert.True(compressed.Length < original.Length);
        foreach (var data in new[] { Exif, xmp, icc, iptc, "comment"u8.ToArray() })
            Assert.True(compressed.AsSpan().IndexOf(data) >= 0);
        using var codec = SKCodec.Create(new MemoryStream(compressed));
        Assert.Equal(SKEncodedImageFormat.Jpeg, codec.EncodedFormat);
        Assert.Equal(SKEncodedOrigin.RightTop, codec.EncodedOrigin);
        Assert.Equal((263, 130), (codec.Info.Width, codec.Info.Height));
        using var before = SKBitmap.Decode(original);
        using var after = SKBitmap.Decode(compressed);
        if (lossless) Assert.Equal(before.GetPixelSpan().ToArray(), after.GetPixelSpan().ToArray());
        else Assert.False(before.GetPixelSpan().SequenceEqual(after.GetPixelSpan()));
    }

    [Fact]
    public void TargetPresetShrinksJpegToOneThirdAndReportsImagesLimitedByMetadata()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var goal = new GalleryCompressionOptions(false, 90, AimForThirdSize: true);
            var jpeg = Path.Combine(root.FullName, "photo.jpg");
            var heavy = Path.Combine(root.FullName, "heavy-metadata.jpg");
            var png = Path.Combine(root.FullName, "lossless.png");
            var largeIptc = new byte[60000];
            File.WriteAllBytes(jpeg, Jpeg((0xe1, Exif)));
            File.WriteAllBytes(heavy, Jpeg((0xe1, Exif), (0xed, largeIptc), (0xed, largeIptc)));
            File.WriteAllBytes(png, Png());

            var batch = GalleryImageCompression.Run([jpeg, heavy, png], null, goal, default);
            Assert.Equal(3, batch.Copies.Length);
            Assert.Equal(1, batch.MissedSizeTarget);
            var compact = batch.Copies[0];
            Assert.True(compact.CompressedBytes * 3 <= compact.OriginalBytes);
            var bytes = File.ReadAllBytes(compact.Path);
            Assert.True(bytes.AsSpan().IndexOf(Exif) >= 0);
            using var codec = SKCodec.Create(new MemoryStream(bytes));
            Assert.Equal(SKEncodedOrigin.RightTop, codec.EncodedOrigin);
            Assert.Equal((263, 130), (codec.Info.Width, codec.Info.Height));

            Assert.True(batch.Copies[1].CompressedBytes > batch.Copies[1].OriginalBytes / 3);
            Assert.True(File.ReadAllBytes(batch.Copies[1].Path).AsSpan().IndexOf(largeIptc) >= 0);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void TargetPresetShrinksWebpAndKeepsItsAlpha()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(256, 144, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var random = new Random(89);
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
            bitmap.SetPixel(x, y, new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), 180));
        using var pixmap = bitmap.PeekPixels();
        using var original = new MemoryStream();
        Assert.True(pixmap.Encode(original, new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 80)));

        var compressed = WebpPhotoCompression.Encode(original.ToArray(),
            new GalleryCompressionOptions(false, 90, AimForThirdSize: true), default);
        Assert.True(compressed.Length * 3 <= original.Length);
        using var codec = SKCodec.Create(new MemoryStream(compressed));
        Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        using var decoded = SKBitmap.Decode(codec);
        Assert.Equal((256, 144), (decoded.Width, decoded.Height));
        Assert.Equal(180, decoded.GetPixel(100, 50).Alpha);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PngImprovesAlreadyDeflatedGradientWhilePreservingPixelsAndMetadata(bool interlaced)
    {
        var original = Png(gradient: true, interlaced);
        var compressed = PngPhotoCompression.Recompress(original);
        Assert.True(compressed.Length * 3 < original.Length,
            $"PNG compressed from {original.Length} to {compressed.Length} bytes.");
        using var before = SKBitmap.Decode(original);
        using var after = SKBitmap.Decode(compressed);
        Assert.Equal((384, 192), (after.Width, after.Height));
        Assert.Equal(before.GetPixelSpan().ToArray(), after.GetPixelSpan().ToArray());

        var marker = original.AsSpan().IndexOf("IDAT"u8) - 4;
        Assert.True(original.AsSpan(0, marker).SequenceEqual(compressed.AsSpan(0, marker)));
        Assert.True(original.AsSpan(original.Length - 12).SequenceEqual(compressed.AsSpan(compressed.Length - 12)));
    }

    [Fact]
    public void PngKeepsPixelsChunksAndExtensionAndPublishesUniqueCopies()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var original = Png();
            var source = Path.Combine(root.FullName, "原图.PNG");
            var occupied = Path.Combine(root.FullName, "原图 压缩副本.PNG");
            var raw = Path.Combine(root.FullName, "raw.dng");
            File.WriteAllBytes(source, original);
            File.WriteAllText(occupied, "keep");
            File.SetLastWriteTimeUtc(source, new DateTime(2024, 1, 14, 5, 6, 7, DateTimeKind.Utc));
            var result = GalleryImageCompression.Run([source, raw], null, LowLoss, default);
            var copy = Assert.Single(result.Copies);
            Assert.Equal(1, result.Unsupported);
            Assert.Equal(0, result.Failed);
            Assert.Equal("原图 压缩副本 2.PNG", Path.GetFileName(copy.Path));
            Assert.Equal("keep", File.ReadAllText(occupied));
            Assert.Equal(original, File.ReadAllBytes(source));
            Assert.Equal(File.GetLastWriteTimeUtc(source), File.GetLastWriteTimeUtc(copy.Path));
            var bytes = File.ReadAllBytes(copy.Path);
            Assert.True(bytes.Length < original.Length);
            Assert.True(bytes.AsSpan().IndexOf("tEXtDescription\0Watermark compression"u8) >= 0);
            Assert.True(bytes.AsSpan().IndexOf("eXIf"u8.ToArray().Concat(Exif[6..]).ToArray()) >= 0);
            using var before = SKBitmap.Decode(original);
            using var after = SKBitmap.Decode(bytes);
            Assert.Equal((64, 48), (after.Width, after.Height));
            Assert.Equal(before.GetPixelSpan().ToArray(), after.GetPixelSpan().ToArray());
            Assert.Empty(Directory.GetFiles(root.FullName, "*.tmp"));
            var repeat = GalleryImageCompression.Run([copy.Path], null, Lossless, default);
            Assert.Equal(1, repeat.Unchanged);
            Assert.Empty(repeat.Copies);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void WebpLowLossKeepsMetadataAndAlpha()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(256, 128, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
            bitmap.SetPixel(x, y, new SKColor((byte)x, (byte)(2 * y), (byte)(x ^ y), (byte)(x < 128 ? 255 : 120)));
        using var pixmap = bitmap.PeekPixels();
        using var encoded = new MemoryStream();
        Assert.True(pixmap.Encode(encoded, new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 80)));
        var image = encoded.ToArray();
        using var extended = new MemoryStream();
        extended.Write(image.AsSpan(0, 12));
        WriteRiff(extended, "VP8X"u8, [0x18, 0, 0, 0, 255, 0, 0, 127, 0, 0]);
        extended.Write(image.AsSpan(12));
        WriteRiff(extended, "EXIF"u8, Exif);
        var source = extended.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(4), source.Length - 8);

        var compressed = WebpPhotoCompression.Encode(source, LowLoss, default);
        Assert.True(compressed.AsSpan().IndexOf(Exif) >= 0);
        Assert.True(compressed.AsSpan().IndexOf("ALPH"u8) >= 0);
        using var decoded = SKBitmap.Decode(compressed);
        Assert.Equal((256, 128), (decoded.Width, decoded.Height));
        Assert.Equal(255, decoded.GetPixel(10, 20).Alpha);
        Assert.Equal(120, decoded.GetPixel(200, 20).Alpha);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TiffKeepsSixteenBitSamplesAndRelocatesDirectoryMetadata(bool bigEndian)
    {
        const int imageOffset = 8, width = 96, height = 40;
        var samples = new byte[width * height * 2];
        for (var index = 0; index < samples.Length; index++)
            samples[index] = (byte)(index % 11);
        var directory = imageOffset + samples.Length;
        var description = "Metadata retained"u8.ToArray();
        var entries = new (int Id, int Type, int Count, int Value)[]
        {
            (256, 4, 1, width), (257, 4, 1, height), (258, 3, 1, 16), (259, 3, 1, 1),
            (262, 3, 1, 1), (270, 2, description.Length + 1, directory + 126), (273, 4, 1, imageOffset),
            (274, 3, 1, 6), (278, 4, 1, height), (279, 4, 1, samples.Length)
        };
        var original = new byte[directory + 126 + description.Length + 1];
        original[0] = original[1] = bigEndian ? (byte)'M' : (byte)'I';
        Write(original, 2, 42, 2);
        Write(original, 4, directory);
        samples.CopyTo(original, imageOffset);
        Write(original, directory, entries.Length, 2);
        for (var i = 0; i < entries.Length; i++)
        {
            var (id, type, count, value) = entries[i];
            var offset = directory + 2 + 12 * i;
            Write(original, offset, id, 2);
            Write(original, offset + 2, type, 2);
            Write(original, offset + 4, count);
            Write(original, offset + 8, value, type == 3 ? 2 : 4);
        }
        description.CopyTo(original, directory + 126);

        var compressed = TiffPhotoCompression.Encode(original, default);
        Assert.True(compressed.Length < original.Length);
        var relocated = Read(compressed, 4);
        Assert.Equal(width, Value(0));
        Assert.Equal(height, Value(1));
        Assert.Equal(16, Value(2, 2));
        Assert.Equal(8, Value(3, 2));
        Assert.Equal(6, Value(7, 2));
        Assert.True(compressed.AsSpan(Value(5), description.Length).SequenceEqual(description));
        using var segment = new MemoryStream(compressed, Value(6), Value(9));
        using var decoder = new ZLibStream(segment, CompressionMode.Decompress);
        using var pixels = new MemoryStream();
        decoder.CopyTo(pixels);
        Assert.Equal(samples, pixels.ToArray());

        int Value(int entry, int size = 4) => Read(compressed, relocated + 2 + entry * 12 + 8, size);
        int Read(byte[] source, int offset, int size = 4) => (bigEndian, size) switch
        {
            (true, 2) => BinaryPrimitives.ReadUInt16BigEndian(source.AsSpan(offset)),
            (false, 2) => BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(offset)),
            (true, _) => BinaryPrimitives.ReadInt32BigEndian(source.AsSpan(offset)),
            _ => BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(offset))
        };
        void Write(byte[] file, int offset, int value, int size = 4)
        {
            if (size == 2 && bigEndian) BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(offset), (ushort)value);
            else if (size == 2) BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(offset), (ushort)value);
            else if (bigEndian) BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(offset), value);
            else BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(offset), value);
        }
    }

    [Fact]
    public void SkipsJpegWithAnOffsetSensitivePayloadAndContinuesPastDamagedPhotos()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var multi = Path.Combine(root.FullName, "multi.jpg");
            var damaged = Path.Combine(root.FullName, "damaged.png");
            var normal = Path.Combine(root.FullName, "normal.png");
            File.WriteAllBytes(multi, Jpeg((0xe2, "MPF\0payload"u8.ToArray())));
            File.WriteAllBytes(damaged, "not PNG"u8.ToArray());
            File.WriteAllBytes(normal, Png());
            var result = GalleryImageCompression.Run([multi, damaged, normal], null, Lossless, default);
            Assert.Equal(1, result.Unsupported);
            Assert.Equal(1, result.Failed);
            Assert.Single(result.Copies);
        }
        finally { root.Delete(true); }
    }

    [AvaloniaFact]
    public async Task GalleryPhotoCommandsOpenCompressionAndRegisterTheCopy()
    {
        var root = Directory.CreateTempSubdirectory();
        var jpeg = Path.Combine(root.FullName, "qa.jpeg");
        var raw = Path.Combine(root.FullName, "qa.dng");
        var png = Path.Combine(root.FullName, "gradient.png");
        File.WriteAllBytes(jpeg, Jpeg());
        File.WriteAllBytes(raw, "raw"u8.ToArray());
        File.WriteAllBytes(png, Png(gradient: true));
        var catalog = new PhotoGalleryCatalog(Path.Combine(root.FullName, "Galleries"));
        await catalog.UpdateAsync(_ => [PhotoGallery.Create("压缩验收") with { Files = [jpeg, raw, png] }]);
        var window = new PhotoWorkspaceWindow(workingRoot: root.FullName) { Width = 1440, Height = 850 };
        window.Show();
        try
        {
            var tabStrip = window.GetVisualDescendants().OfType<TabStrip>()
                .Single(x => AutomationProperties.GetName(x) == "图库");
            await WaitUntil(() => tabStrip.Items.OfType<GalleryTab>().Any(t => t.Name == "压缩验收"));
            tabStrip.SelectedItem = tabStrip.Items.OfType<GalleryTab>().Single(t => t.Name == "压缩验收");
            var strip = window.GetVisualDescendants().OfType<DesktopMediaStrip>().Single();
            await WaitUntil(() => strip.VisibleRows.Count == 3);
            MenuItem[] FileActions(string path) => strip.CreateMediaCommands!(path).OfType<MenuItem>()
                .Single(m => Equals(m.Header, "文件操作")).Items.OfType<MenuItem>().ToArray();
            Assert.DoesNotContain(FileActions(raw), m => Equals(m.Header, "压缩图片…"));

            var command = FileActions(jpeg).Single(m => Equals(m.Header, "压缩图片…"));
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var dialog = Assert.Single(window.GetVisualDescendants().OfType<GalleryCompressionDialog>());
            window.UpdateLayout();
            await WaitUntil(() => dialog.GetVisualDescendants().OfType<NativeSelect>().Any());
            var preset = dialog.GetVisualDescendants().OfType<NativeSelect>().Single();
            var quality = dialog.GetVisualDescendants().OfType<InspectorNumericField>().Single();
            Assert.Equal(0, preset.SelectedIndex);
            Assert.False(quality.IsVisible);
            preset.SelectedIndex = 1;
            Assert.True(quality.IsVisible);
            Assert.Equal(96, quality.Track.Value);
            quality.Track.Value = 87.4;
            Assert.Equal(5, preset.SelectedIndex);
            Assert.Equal(87.4m, quality.Number.Value);
            Assert.Equal(30, quality.Track.Minimum);
            preset.SelectedIndex = 3;
            Assert.Equal(72, quality.Track.Value);
            preset.SelectedIndex = 4;
            Assert.False(quality.IsVisible);
            var submit = dialog.GetVisualDescendants().OfType<Button>()
                .Single(c => AutomationProperties.GetAutomationId(c) == "gallery-compression-start");
            submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var copy = Path.Combine(root.FullName, "qa 压缩副本.jpeg");
            await WaitUntil(() => strip.VisibleRows.Any(row => row.Id == copy));
            Assert.True(File.Exists(copy));
            Assert.True(new FileInfo(copy).Length * 3 <= new FileInfo(jpeg).Length);
            Assert.False(dialog.IsVisible);

            var pngCommand = FileActions(png).Single(m => Equals(m.Header, "压缩图片…"));
            pngCommand.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var pngDialog = Assert.Single(window.GetVisualDescendants().OfType<GalleryCompressionDialog>());
            window.UpdateLayout();
            await WaitUntil(() => pngDialog.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "无损压缩"));
            Assert.Empty(pngDialog.GetVisualDescendants().OfType<NativeSelect>());

            var pngSubmit = pngDialog.GetVisualDescendants().OfType<Button>()
                .Single(c => AutomationProperties.GetAutomationId(c) == "gallery-compression-start");
            var footer = pngSubmit.GetVisualAncestors().OfType<Border>().Single(b => b.Classes.Contains("fk-dialog-footer"));
            var frame = footer.GetVisualAncestors().OfType<Border>().Single(b => b.Classes.Contains("fk-dialog-card"));
            Assert.DoesNotContain(footer.GetVisualAncestors(), element => element is ScrollViewer);
            Assert.Equal(frame.Bounds.Width - frame.BorderThickness.Left - frame.BorderThickness.Right, footer.Bounds.Width, 3);
            var position = pngSubmit.TranslatePoint(default, footer)!.Value;
            Assert.Equal(16, footer.Bounds.Width - position.X - pngSubmit.Bounds.Width, 3);
            Assert.Equal(12, footer.Bounds.Height - position.Y - pngSubmit.Bounds.Height, 3);

            pngSubmit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var pngCopy = Path.Combine(root.FullName, "gradient 压缩副本.png");
            await WaitUntil(() => strip.VisibleRows.Any(row => row.Id == pngCopy));
            Assert.True(new FileInfo(pngCopy).Length * 3 < new FileInfo(png).Length);
        }
        finally
        {
            foreach (var dialog in window.GetVisualDescendants().OfType<GalleryCompressionDialog>().ToArray())
                dialog.RequestClose();
            await WaitUntil(() => !window.GetVisualDescendants().OfType<GalleryCompressionDialog>().Any(d => d.IsOpen));
            window.Close();
            await WaitUntil(() => !window.IsVisible);
            root.Delete(true);
        }
    }

    private static byte[] Jpeg(params (int Marker, byte[] Data)[] metadata)
    {
        using var stream = new MemoryStream();
        var encoder = new jpeg_compress_struct
        {
            Image_width = 263, Image_height = 130, Input_components = 3, In_color_space = J_COLOR_SPACE.JCS_RGB
        };
        encoder.jpeg_stdio_dest(stream);
        encoder.jpeg_set_defaults();
        encoder.jpeg_set_quality(100, true);
        encoder.jpeg_start_compress(true);
        foreach (var (marker, data) in metadata) encoder.jpeg_write_marker(marker, data);
        var random = new Random(29);
        var rows = new[] { new byte[263 * 3] };
        for (var y = 0; y < 130; y++)
        {
            random.NextBytes(rows[0]);
            encoder.jpeg_write_scanlines(rows, 1);
        }
        encoder.jpeg_finish_compress();
        encoder.jpeg_destroy();
        return stream.ToArray();
    }

    private static byte[] Png(bool gradient = false, bool interlaced = false)
    {
        var width = gradient ? 384 : 64;
        var height = gradient ? 192 : 48;
        using var stream = new MemoryStream();
        stream.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 8, (byte)(gradient ? 6 : 2), 0, 0, (byte)(interlaced ? 1 : 0) };
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4, 4), height);
        Chunk("IHDR"u8, header);
        Chunk("tEXt"u8, "Description\0Watermark compression"u8);
        Chunk("eXIf"u8, Exif.AsSpan(6));
        using var image = new MemoryStream();
        using (var writer = new ZLibStream(image, gradient ? CompressionLevel.SmallestSize : CompressionLevel.NoCompression, leaveOpen: true))
        {
            if (gradient)
            {
                (int X, int Y, int StepX, int StepY)[] passes = interlaced
                    ? [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)]
                    : [(0, 0, 1, 1)];
                Span<byte> pixel = stackalloc byte[4];
                foreach (var (startX, startY, stepX, stepY) in passes)
                for (var y = startY; y < height; y += stepY)
                {
                    writer.WriteByte(0);
                    for (var x = startX; x < width; x += stepX)
                    {
                        pixel[0] = (byte)x;
                        pixel[1] = (byte)y;
                        pixel[2] = (byte)(x + y);
                        pixel[3] = (byte)((x + 2 * y) / 4 + 64);
                        writer.Write(pixel);
                    }
                }
            }
            else
            {
                writer.Write(new byte[(width * 3 + 1) * height]);
            }
        }
        var encoded = image.ToArray();
        Chunk("IDAT"u8, encoded.AsSpan(0, encoded.Length / 2));
        Chunk("IDAT"u8, encoded.AsSpan(encoded.Length / 2));
        Chunk("IEND"u8, []);
        return stream.ToArray();

        void Chunk(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
        {
            Span<byte> length = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            stream.Write(length);
            stream.Write(type);
            stream.Write(data);
            var crc = new Crc32();
            crc.Append(type);
            crc.Append(data);
            BinaryPrimitives.WriteUInt32BigEndian(length, crc.GetCurrentHashAsUInt32());
            stream.Write(length);
        }
    }

    private static void WriteRiff(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, data.Length);
        stream.Write(type);
        stream.Write(length);
        stream.Write(data);
        if ((data.Length & 1) != 0) stream.WriteByte(0);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var n = 0; n < 150 && !condition(); n++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
        Assert.True(condition());
    }
}
