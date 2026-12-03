using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;

namespace Watermark.Avalonia.Galleries;

internal static class TiffPhotoCompression
{
    private const int Uncompressed = 1, AdobeDeflate = 8, Deflate = 32946;
    private readonly record struct Tag(int Id, int Width, int Count, int ValueField, int Data)
    {
        public int Size => Width * Count;
    }
    private readonly record struct Strip(int Index, int Offset, int Size);

    // Only accept root tags whose values cannot contain additional file-relative pointers.
    // The three directory pointers below are followed explicitly and their target offsets are fixed up.
    private static readonly HashSet<int> ScalarRootTags =
    [
        254, 255, 256, 257, 258, 259, 262, 263, 264, 265, 266, 269, 270, 271, 272, 273, 274, 277, 278, 279,
        280, 281, 282, 283, 284, 285, 286, 287, 290, 291, 296, 297, 301, 305, 306, 315, 316, 317, 318, 319,
        320, 321, 332, 333, 334, 336, 337, 338, 339, 340, 341, 529, 530, 531, 532, 700, 33432, 33723, 34675
    ];

    internal static byte[] Encode(byte[] source, CancellationToken token)
    {
        if (source.Length < 8) throw InvalidTiff();
        var bigEndian = source.AsSpan().StartsWith("MM"u8);
        if (!bigEndian && !source.AsSpan().StartsWith("II"u8)) throw InvalidTiff();
        if (Read(2, 2) != 42) throw new NotSupportedException();

        var directoryOffsets = new List<(int Field, int Target)> { (4, Read(4, 4)) };
        var tags = new List<Tag>();
        var directories = new Dictionary<int, int>();
        var root = ReadDirectory(directoryOffsets[0].Target, true, 0);
        var compression = Require(root, 259);
        var method = Read(compression.Data, compression.Width);
        if (compression.Count != 1 || method is not (Uncompressed or AdobeDeflate or Deflate)
            || root.TryGetValue(266, out var fillOrder) && Read(fillOrder.Data, fillOrder.Width) != 1)
            throw new NotSupportedException();

        var offsetTag = Require(root, 273);
        var countTag = Require(root, 279);
        if (offsetTag.Count == 0 || offsetTag.Count != countTag.Count) throw InvalidTiff();
        var width = Require(root, 256);
        var height = Require(root, 257);
        var samples = root.TryGetValue(277, out var sampleTag) ? Read(sampleTag.Data, sampleTag.Width) : 1;
        var pixels = (long)Read(width.Data, width.Width) * Read(height.Data, height.Width);
        if (pixels <= 0 || samples <= 0 || pixels > long.MaxValue / samples / 8) throw InvalidTiff();
        var maxDecoded = pixels * samples * 8;
        var strips = Enumerable.Range(0, offsetTag.Count).Select(index =>
            new Strip(index, ReadElement(offsetTag, index), ReadElement(countTag, index))).OrderBy(strip => strip.Offset).ToArray();

        var start = strips[0].Offset;
        var end = start;
        foreach (var strip in strips)
        {
            if (strip.Offset < 8 || strip.Size < 1 || strip.Size > source.Length - strip.Offset) throw InvalidTiff();
            if (strip.Offset < end || strip.Offset - end > 1 || strip.Offset != end && source[end] != 0)
                throw new NotSupportedException();
            end = strip.Offset + strip.Size;
        }
        foreach (var (offset, length) in directories)
            CheckOutsideStrips(offset, length);
        foreach (var tag in tags)
            CheckOutsideStrips(tag.Data, tag.Size);

        using var output = new MemoryStream();
        output.Write(source.AsSpan(0, start));
        var newStrips = new Strip[strips.Length];
        var decoded = 0L;
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            foreach (var strip in strips)
            {
                token.ThrowIfCancellationRequested();
                var offset = checked((int)output.Position);
                using (var encoder = new ZLibStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
                {
                    if (method == Uncompressed)
                    {
                        decoded += strip.Size;
                        if (decoded > maxDecoded) throw InvalidTiff();
                        encoder.Write(source, strip.Offset, strip.Size);
                    }
                    else
                    {
                        using var original = new MemoryStream(source, strip.Offset, strip.Size, writable: false);
                        using var inflater = new ZLibStream(original, CompressionMode.Decompress);
                        for (int count; (count = inflater.Read(buffer)) > 0;)
                        {
                            token.ThrowIfCancellationRequested();
                            decoded += count;
                            if (decoded > maxDecoded) throw InvalidTiff();
                            encoder.Write(buffer, 0, count);
                        }
                    }
                }
                newStrips[strip.Index] = new(strip.Index, offset, checked((int)output.Position - offset));
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }

        if ((output.Position & 1) != (end & 1)) output.WriteByte(0);
        var delta = checked(end - (int)output.Position);
        if (delta <= 0) return source;
        output.Write(source.AsSpan(end));
        var result = output.ToArray();
        foreach (var (field, target) in directoryOffsets)
            Write(result, Shift(field), 4, Shift(target));
        foreach (var tag in tags.Where(tag => tag.Size > 4))
            Write(result, Shift(tag.ValueField), 4, Shift(tag.Data));
        foreach (var strip in newStrips)
        {
            Write(result, Shift(offsetTag.Data) + strip.Index * offsetTag.Width, offsetTag.Width, strip.Offset);
            Write(result, Shift(countTag.Data) + strip.Index * countTag.Width, countTag.Width, strip.Size);
        }
        Write(result, Shift(compression.Data), compression.Width, AdobeDeflate);
        return result;

        int Shift(int offset) => offset < end ? offset : offset - delta;
        void CheckOutsideStrips(int offset, int length)
        {
            if (offset < end && offset + length > start) throw InvalidTiff();
        }

        Dictionary<int, Tag> ReadDirectory(int offset, bool isRoot, int pointer)
        {
            token.ThrowIfCancellationRequested();
            var count = Read(offset, 2);
            var size = count * 12 + 6;
            if (offset < 8 || size > source.Length - offset || !directories.TryAdd(offset, size)) throw InvalidTiff();
            if (Read(offset + size - 4, 4) != 0) throw new NotSupportedException();
            var entries = new Dictionary<int, Tag>();
            for (var index = 0; index < count; index++)
            {
                var entry = offset + 2 + index * 12;
                var id = Read(entry, 2);
                var type = Read(entry + 2, 2);
                var elements = Read(entry + 4, 4);
                var field = entry + 8;
                var valueWidth = type switch { 1 or 2 or 6 or 7 => 1, 3 or 8 => 2, 4 or 9 or 11 or 13 => 4, 5 or 10 or 12 => 8, _ => 0 };
                if (valueWidth == 0 || elements > source.Length / valueWidth) throw InvalidTiff();
                var length = valueWidth * elements;
                var data = length > 4 ? Read(field, 4) : field;
                if (data < 8 || length > source.Length - data) throw InvalidTiff();
                var tag = new Tag(id, valueWidth, elements, field, data);
                if (!entries.TryAdd(id, tag)) throw InvalidTiff();
                tags.Add(tag);
                if ((isRoot && id is 34665 or 34853) || (pointer == 34665 && id == 40965))
                {
                    if (elements != 1 || type is not (4 or 13)) throw InvalidTiff();
                    var target = Read(data, 4);
                    directoryOffsets.Add((data, target));
                    ReadDirectory(target, false, id);
                }
                else if (type == 13 || !RecognizesTag(id, isRoot, pointer))
                    throw new NotSupportedException();
            }
            return entries;
        }

        int ReadElement(Tag tag, int index) => Read(tag.Data + index * tag.Width, tag.Width);

        int Read(int offset, int length)
        {
            if (offset < 0 || length > source.Length - offset) throw InvalidTiff();
            var bytes = source.AsSpan(offset, length);
            uint number = length switch
            {
                2 => bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(bytes) : BinaryPrimitives.ReadUInt16LittleEndian(bytes),
                4 => bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(bytes) : BinaryPrimitives.ReadUInt32LittleEndian(bytes),
                _ => throw InvalidTiff()
            };
            return number <= int.MaxValue ? (int)number : throw new NotSupportedException();
        }

        void Write(byte[] destination, int offset, int length, int number)
        {
            var bytes = destination.AsSpan(offset, length);
            if (length == 2)
            {
                if (number > ushort.MaxValue) throw new NotSupportedException();
                if (bigEndian) BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)number);
                else BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)number);
            }
            else if (bigEndian) BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)number);
            else BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)number);
        }
    }

    private static bool RecognizesTag(int id, bool isRoot, int pointer) => isRoot ? ScalarRootTags.Contains(id) : pointer switch
    {
        34853 => id is >= 0 and <= 31,
        40965 => id is 1 or 2 or 4096 or 4097 or 4098,
        34665 => id is 33434 or 33437 or 34850 or 34852 or 34855 or 34856 or >= 34864 and <= 34869
            or 36864 or 36867 or 36868 or >= 36880 and <= 36882 or >= 37121 and <= 37122 or >= 37377 and <= 37396
            or 37510 or >= 37520 and <= 37522 or 40960 or 40961 or 40962 or 40963 or 40964 or >= 41483 and <= 41495
            or 41728 or 41729 or 41730 or >= 41985 and <= 41996 or 42016 or >= 42032 and <= 42037 or 42240,
        _ => false
    };

    private static Tag Require(Dictionary<int, Tag> tags, int id) =>
        tags.TryGetValue(id, out var tag) && tag.Width is 2 or 4 && tag.Count > 0 ? tag : throw new NotSupportedException();

    private static InvalidDataException InvalidTiff() => new("TIFF 数据不完整或无法保留原有信息。");
}
