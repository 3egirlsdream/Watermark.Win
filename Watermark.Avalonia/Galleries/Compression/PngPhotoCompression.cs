using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;

namespace Watermark.Avalonia.Galleries;

internal static class PngPhotoCompression
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    private static readonly (int X, int Y, int StepX, int StepY)[] Straight = [(0, 0, 1, 1)];
    private static readonly (int X, int Y, int StepX, int StepY)[] Adam7 =
        [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];

    /// <summary>Optimizes PNG scanline filters and Deflate, keeping all other chunks verbatim.</summary>
    internal static byte[] Recompress(byte[] source, CancellationToken cancellationToken = default)
    {
        var png = source.AsSpan();
        if (png.Length < 33 || !png.StartsWith(Signature) || BinaryPrimitives.ReadInt32BigEndian(png[8..]) != 13
            || !png.Slice(12, 4).SequenceEqual("IHDR"u8))
            throw InvalidPng();
        var width = BinaryPrimitives.ReadInt32BigEndian(png[16..]);
        var height = BinaryPrimitives.ReadInt32BigEndian(png[20..]);
        var depth = png[24];
        var colorType = png[25];
        var channels = colorType switch { 0 or 3 => 1, 2 => 3, 4 => 2, 6 => 4, _ => 0 };
        var allowedDepth = colorType switch
        {
            0 => depth is 1 or 2 or 4 or 8 or 16,
            3 => depth is 1 or 2 or 4 or 8,
            _ => depth is 8 or 16
        };
        if (width <= 0 || height <= 0 || channels == 0 || !allowedDepth || png[26] != 0 || png[27] != 0 || png[28] > 1)
            throw InvalidPng();
        var interlaced = png[28] == 1;

        int first = 0, end = 0;
        using var image = new MemoryStream();
        for (var offset = 8; offset < png.Length;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (png.Length - offset < 12) throw InvalidPng();
            var length = BinaryPrimitives.ReadInt32BigEndian(png[offset..]);
            if (length < 0 || length > png.Length - offset - 12) throw InvalidPng();
            var next = offset + 12 + length;
            var type = png.Slice(offset + 4, 4);
            if (type.SequenceEqual("dSIG"u8) || type.SequenceEqual("caBX"u8)) throw new NotSupportedException();
            if (type.SequenceEqual("IDAT"u8))
            {
                if (end != 0 && end != offset) throw InvalidPng();
                if (first == 0) first = offset;
                var data = png.Slice(offset + 8, length);
                if (BinaryPrimitives.ReadUInt32BigEndian(png[(next - 4)..]) != Checksum(type, data)) throw InvalidPng();
                image.Write(data);
                end = next;
            }
            if (type.SequenceEqual("IEND"u8) && length == 0 && next == png.Length && first > 0)
                return ReplaceImageData();
            offset = next;
        }
        throw InvalidPng();

        byte[] ReplaceImageData()
        {
            image.Position = 0;
            using var inflated = new ZLibStream(image, CompressionMode.Decompress);
            using var compressed = new MemoryStream();
            using (var encoder = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
                OptimizeScanlines(inflated, encoder, width, height, channels * depth, interlaced,
                    refilter: depth >= 8 && colorType != 3, cancellationToken);
            if (compressed.Length + 12 >= end - first) return source;

            using var result = new MemoryStream();
            result.Write(source.AsSpan(0, first));
            WriteChunk(result, "IDAT"u8, compressed.GetBuffer().AsSpan(0, checked((int)compressed.Length)));
            result.Write(source.AsSpan(end));
            return result.ToArray();
        }
    }

    private static void OptimizeScanlines(Stream input, Stream output, int width, int height, int bitsPerPixel,
        bool interlaced, bool refilter, CancellationToken token)
    {
        var bytesPerPixel = (bitsPerPixel + 7) / 8;
        var stride = RowBytes(width);
        // Very wide rows can still be recompressed in bounded chunks without changing their filters.
        refilter &= stride <= 1024 * 1024;
        var row = ArrayPool<byte>.Shared.Rent((int)(refilter ? stride : Math.Min(stride, 64 * 1024)));
        var previous = refilter ? ArrayPool<byte>.Shared.Rent((int)stride) : Array.Empty<byte>();
        var filtered = refilter ? ArrayPool<byte>.Shared.Rent((int)stride) : Array.Empty<byte>();
        try
        {
            foreach (var (x, y, stepX, stepY) in interlaced ? Adam7 : Straight)
            {
                if (x >= width || y >= height) continue;
                var length = RowBytes(1 + (width - x - 1) / stepX);
                var rows = 1 + (height - y - 1) / stepY;
                if (refilter) previous.AsSpan(0, (int)length).Clear();

                for (var frameRow = 0; frameRow < rows; frameRow++)
                {
                    token.ThrowIfCancellationRequested();
                    var original = input.ReadByte();
                    if (original is < 0 or > 4) throw InvalidPng();
                    if (refilter)
                    {
                        var scanline = row.AsSpan(0, (int)length);
                        input.ReadExactly(scanline);
                        DecodeFilter(scanline, previous, bytesPerPixel, original);
                        var selected = ChooseFilter(scanline, previous, filtered, bytesPerPixel, original);
                        output.WriteByte((byte)selected);
                        output.Write(filtered.AsSpan(0, scanline.Length));
                        (row, previous) = (previous, row);
                    }
                    else
                    {
                        output.WriteByte((byte)original);
                        for (var remaining = length; remaining > 0;)
                        {
                            var chunk = row.AsSpan(0, (int)Math.Min(row.Length, remaining));
                            input.ReadExactly(chunk);
                            output.Write(chunk);
                            remaining -= chunk.Length;
                        }
                    }
                }
            }
            if (input.ReadByte() != -1) throw InvalidPng();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(row);
            if (refilter)
            {
                ArrayPool<byte>.Shared.Return(previous);
                ArrayPool<byte>.Shared.Return(filtered);
            }
        }

        long RowBytes(int pixels) => ((long)pixels * bitsPerPixel + 7) / 8;
    }

    private static void DecodeFilter(Span<byte> row, ReadOnlySpan<byte> previous, int bytesPerPixel, int filter)
    {
        if (filter == 0) return;
        for (var i = 0; i < row.Length; i++)
        {
            var leftIndex = i - bytesPerPixel;
            var left = leftIndex >= 0 ? row[leftIndex] : 0;
            var topLeft = leftIndex >= 0 ? previous[leftIndex] : 0;
            row[i] = (byte)(row[i] + Predict(filter, left, previous[i], topLeft));
        }
    }

    private static int ChooseFilter(ReadOnlySpan<byte> row, ReadOnlySpan<byte> previous, Span<byte> filtered, int bytesPerPixel,
        int original)
    {
        // Score the signed byte differences so rows with small residuals use a compact representation.
        Span<long> scores = stackalloc long[5];
        scores.Clear();
        for (var i = 0; i < row.Length; i++)
        {
            var leftIndex = i - bytesPerPixel;
            var left = leftIndex >= 0 ? row[leftIndex] : 0;
            var above = previous[i];
            var topLeft = leftIndex >= 0 ? previous[leftIndex] : 0;
            var value = row[i];
            scores[0] += Magnitude(value);
            scores[1] += Magnitude(value - left);
            scores[2] += Magnitude(value - above);
            scores[3] += Magnitude(value - ((left + above) >> 1));
            scores[4] += Magnitude(value - Paeth(left, above, topLeft));
        }
        var selected = original;
        for (var filter = 0; filter < scores.Length; filter++)
            if (scores[filter] < scores[selected]) selected = filter;

        for (var i = 0; i < row.Length; i++)
        {
            var leftIndex = i - bytesPerPixel;
            var left = leftIndex >= 0 ? row[leftIndex] : 0;
            var topLeft = leftIndex >= 0 ? previous[leftIndex] : 0;
            filtered[i] = (byte)(row[i] - Predict(selected, left, previous[i], topLeft));
        }
        return selected;

        static int Magnitude(int value) => Math.Abs((int)unchecked((sbyte)value));
    }

    private static int Predict(int filter, int left, int above, int topLeft) => filter switch
    {
        0 => 0,
        1 => left,
        2 => above,
        3 => (left + above) >> 1,
        _ => Paeth(left, above, topLeft)
    };

    private static int Paeth(int left, int above, int topLeft)
    {
        var estimate = left + above - topLeft;
        var a = Math.Abs(estimate - left);
        var b = Math.Abs(estimate - above);
        var c = Math.Abs(estimate - topLeft);
        return a <= b && a <= c ? left : b <= c ? above : topLeft;
    }

    private static InvalidDataException InvalidPng() => new("PNG 数据不完整或无法保留原有信息。");

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        output.Write(length);
        output.Write(type);
        output.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(length, Checksum(type, data));
        output.Write(length);
    }

    private static uint Checksum(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        var checksum = new System.IO.Hashing.Crc32();
        checksum.Append(type);
        checksum.Append(data);
        return checksum.GetCurrentHashAsUInt32();
    }
}
