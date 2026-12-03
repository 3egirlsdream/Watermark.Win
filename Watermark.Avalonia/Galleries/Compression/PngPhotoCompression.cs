using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;

namespace Watermark.Avalonia.Galleries;

internal static class PngPhotoCompression
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>Recompresses the filtered scanlines directly, keeping all other chunks verbatim.</summary>
    internal static byte[] Recompress(byte[] source, CancellationToken cancellationToken = default)
    {
        var png = source.AsSpan();
        if (png.Length < 33 || !png.StartsWith(Signature) || BinaryPrimitives.ReadInt32BigEndian(png[8..]) != 13
            || !png.Slice(12, 4).SequenceEqual("IHDR"u8))
            throw InvalidPng();
        var width = BinaryPrimitives.ReadInt32BigEndian(png[16..]);
        var height = BinaryPrimitives.ReadInt32BigEndian(png[20..]);
        if (width <= 0 || height <= 0) throw InvalidPng();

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
            {
                // A 16-bit RGBA image is the upper bound, including scanline filter bytes for Adam7.
                var maximum = (ulong)height * ((ulong)width * 4 + 4) * 2;
                ulong decoded = 0;
                var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
                try
                {
                    for (int count; (count = inflated.Read(buffer)) > 0;)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        decoded += (ulong)count;
                        if (decoded > maximum) throw InvalidPng();
                        encoder.Write(buffer, 0, count);
                    }
                }
                finally { ArrayPool<byte>.Shared.Return(buffer); }
                if (decoded == 0) throw InvalidPng();
            }
            using var result = new MemoryStream();
            result.Write(source.AsSpan(0, first));
            WriteChunk(result, "IDAT"u8, compressed.GetBuffer().AsSpan(0, checked((int)compressed.Length)));
            result.Write(source.AsSpan(end));
            return result.ToArray();
        }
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
