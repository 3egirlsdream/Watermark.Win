using System.Buffers.Binary;
using BitMiracle.LibJpeg.Classic;

namespace Watermark.Avalonia.Galleries;

internal static class JpegPhotoCompression
{
    internal static byte[] Encode(byte[] source, GalleryCompressionOptions options, CancellationToken token)
    {
        var (markers, progressive) = ReadMetadata(source, token);
        using var input = new MemoryStream(source, writable: false);
        var decoder = new jpeg_decompress_struct(new JpegErrors());
        var progress = new jpeg_progress_mgr();
        progress.OnProgress += (_, _) => token.ThrowIfCancellationRequested();
        decoder.Progress = progress;
        try
        {
            decoder.jpeg_stdio_src(input);
            decoder.jpeg_read_header(true);

            if (options.Lossless)
            {
                // Reuse the original quantized DCT coefficients and only change entropy coding.
                var coefficients = decoder.jpeg_read_coefficients();
                var result = EncodeToMemory(encoder => encoder.jpeg_write_coefficients(coefficients));
                decoder.jpeg_finish_decompress();
                return result;
            }

            decoder.Out_color_space = decoder.Jpeg_color_space;
            decoder.jpeg_start_decompress();
            var row = new[] { new byte[checked(decoder.Output_width * decoder.Output_components)] };
            byte[] compressed;
            if (options.AimForThirdSize)
            {
                // Quality probes share the decoded scanlines, including the original JPEG color model.
                using var pixels = CreateReplayStream((long)row[0].Length * decoder.Output_height);
                for (var y = 0; y < decoder.Output_height; y++)
                {
                    DecodeRow();
                    pixels.Write(row[0]);
                }
                compressed = options.EncodeWithQuality(source.Length, quality =>
                {
                    pixels.Position = 0;
                    return EncodeRows(quality, () => pixels.ReadExactly(row[0]));
                }, token);
            }
            else
            {
                compressed = options.EncodeWithQuality(source.Length, quality => EncodeRows(quality, DecodeRow), token);
            }

            decoder.jpeg_finish_decompress();
            return compressed;

            void DecodeRow()
            {
                token.ThrowIfCancellationRequested();
                decoder.jpeg_read_scanlines(row, 1);
            }

            byte[] EncodeRows(double quality, Action readRow) =>
                EncodeToMemory(encoder =>
                {
                    // Use the usual IJG quality curve with finer steps than the integer quality API.
                    var scale = quality < 50 ? 5000 / quality : 200 - 2 * quality;
                    encoder.jpeg_set_linear_quality((int)Math.Round(scale), true);
                    encoder.jpeg_start_compress(true);
                }, encoder =>
                {
                    for (var y = 0; y < decoder.Output_height; y++)
                    {
                        token.ThrowIfCancellationRequested();
                        readRow();
                        encoder.jpeg_write_scanlines(row, 1);
                    }
                });
        }
        finally { decoder.jpeg_destroy(); }

        byte[] EncodeToMemory(Action<jpeg_compress_struct> start, Action<jpeg_compress_struct>? writePixels = null)
        {
            using var output = new MemoryStream();
            var encoder = new jpeg_compress_struct(new JpegErrors()) { Progress = progress };
            try
            {
                decoder.jpeg_copy_critical_parameters(encoder);
                encoder.jpeg_stdio_dest(output);
                encoder.Optimize_coding = true;
                encoder.Write_JFIF_header = encoder.Write_Adobe_marker = false;
                if (progressive) encoder.jpeg_simple_progression();
                start(encoder);
                foreach (var (marker, offset, length) in markers)
                    encoder.jpeg_write_marker(marker, source.AsSpan(offset, length).ToArray());
                writePixels?.Invoke(encoder);
                encoder.jpeg_finish_compress();
                return output.ToArray();
            }
            finally { encoder.jpeg_destroy(); }
        }
    }

    private static Stream CreateReplayStream(long bytes)
    {
        const int memoryThreshold = 32 * 1024 * 1024;
        if (bytes <= memoryThreshold) return new MemoryStream((int)bytes);
        return new FileStream(Path.Combine(Path.GetTempPath(), $"wm-compression-{Guid.NewGuid():N}.tmp"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 64 * 1024,
            FileOptions.DeleteOnClose | FileOptions.SequentialScan);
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
