using System.Buffers.Binary;
using BitMiracle.LibJpeg.Classic;

namespace Watermark.Avalonia.Galleries;

internal static class JpegPhotoCompression
{
    internal static byte[] Encode(byte[] source, GalleryCompressionOptions options, CancellationToken token)
    {
        var (markers, progressive) = ReadMetadata(source, token);
        using var input = new MemoryStream(source, writable: false);
        using var output = new MemoryStream();
        var decoder = new jpeg_decompress_struct(new JpegErrors());
        var encoder = new jpeg_compress_struct(new JpegErrors());
        var progress = new jpeg_progress_mgr();
        progress.OnProgress += (_, _) => token.ThrowIfCancellationRequested();
        decoder.Progress = encoder.Progress = progress;
        try
        {
            decoder.jpeg_stdio_src(input);
            decoder.jpeg_read_header(true);

            var lossless = options.Lossless;
            if (lossless)
            {
                // Reuse the original quantized DCT coefficients and only change entropy coding.
                var coefficients = decoder.jpeg_read_coefficients();
                ConfigureEncoder();
                encoder.jpeg_write_coefficients(coefficients);
                WriteMetadata();
            }
            else
            {
                decoder.Out_color_space = decoder.Jpeg_color_space;
                decoder.jpeg_start_decompress();
                ConfigureEncoder();
                var quality = Math.Clamp(options.Quality, GalleryCompressionOptions.MinimumQuality,
                    GalleryCompressionOptions.MaximumQuality);
                // In the low-loss range the IJG quality curve scales its quantization tables by 200 - 2Q.
                encoder.jpeg_set_linear_quality((int)Math.Round(200 - 2 * quality), true);
                encoder.jpeg_start_compress(true);
                WriteMetadata();
                var row = new[] { new byte[checked(decoder.Output_width * decoder.Output_components)] };
                while (decoder.Output_scanline < decoder.Output_height)
                {
                    token.ThrowIfCancellationRequested();
                    decoder.jpeg_read_scanlines(row, 1);
                    encoder.jpeg_write_scanlines(row, 1);
                }
            }
            encoder.jpeg_finish_compress();
            decoder.jpeg_finish_decompress();
            return output.ToArray();
        }
        finally
        {
            encoder.jpeg_destroy();
            decoder.jpeg_destroy();
        }

        void ConfigureEncoder()
        {
            decoder.jpeg_copy_critical_parameters(encoder);
            encoder.jpeg_stdio_dest(output);
            encoder.Optimize_coding = true;
            encoder.Write_JFIF_header = encoder.Write_Adobe_marker = false;
            if (progressive) encoder.jpeg_simple_progression();
        }

        void WriteMetadata()
        {
            foreach (var (marker, offset, length) in markers)
                encoder.jpeg_write_marker(marker, source.AsSpan(offset, length).ToArray());
        }
    }

    private static (List<(byte Marker, int Offset, int Length)> Markers, bool Progressive)
        ReadMetadata(ReadOnlySpan<byte> source, CancellationToken token)
    {
        if (!source.StartsWith(new byte[] { 0xff, 0xd8 })) throw InvalidJpeg();
        var markers = new List<(byte, int, int)>();
        var offset = 2;
        var scanning = false;
        var progressive = false;
        while (offset < source.Length)
        {
            token.ThrowIfCancellationRequested();
            var prefix = scanning ? source[offset..].IndexOf((byte)0xff) : 0;
            if (prefix < 0 || source[offset + prefix] != 0xff) throw InvalidJpeg();
            offset += prefix + 1;
            while (offset < source.Length && source[offset] == 0xff) offset++;
            if (offset >= source.Length) throw InvalidJpeg();
            var marker = source[offset++];
            if (scanning && (marker == 0 || marker is >= 0xd0 and <= 0xd7)) continue;
            if (marker == 0xd9)
            {
                // Multi-picture metadata can point into a trailer using absolute offsets.
                if (offset != source.Length) throw new NotSupportedException();
                return (markers, progressive);
            }

            if (source.Length - offset < 2) throw InvalidJpeg();
            var size = BinaryPrimitives.ReadUInt16BigEndian(source[offset..]);
            if (size < 2 || size > source.Length - offset) throw InvalidJpeg();
            var payload = source.Slice(offset + 2, size - 2);
            if (marker is >= 0xe0 and <= 0xef or 0xfe)
            {
                if (marker == 0xe2 && payload.StartsWith("MPF\0"u8) || marker == 0xeb && payload.StartsWith("JP"u8))
                    throw new NotSupportedException();
                markers.Add((marker, offset + 2, payload.Length));
            }
            if (marker == 0xc2) progressive = true;
            scanning = marker == 0xda;
            offset += size;
        }
        throw InvalidJpeg();
    }

    private static InvalidDataException InvalidJpeg() => new("JPEG 数据不完整或无法保留原有信息。");

    private sealed class JpegErrors : jpeg_error_mgr
    {
        public override void error_exit() => throw InvalidJpeg();
        public override void emit_message(int level)
        {
            if (level < 0) throw InvalidJpeg();
        }
    }
}
