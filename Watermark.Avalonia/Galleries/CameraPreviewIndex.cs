using System.Buffers.Binary;
using SkiaSharp;

namespace Watermark.Avalonia.Galleries;

/// <summary>Locates indexed camera JPEGs without reading the compressed primary image or RAW sensor data.</summary>
internal sealed class CameraPreviewIndex
{
    internal readonly record struct Preview(long Offset, int Length, SKEncodedOrigin? Orientation);
    internal readonly List<Preview> Images = [];
    internal SKEncodedOrigin? Orientation { get; private set; }

    private const int MaxDirectories = 32;
    private const int MaxPreviewBytes = 24 * 1024 * 1024;
    private static uint U32(ReadOnlySpan<byte> bytes, bool little = false) =>
        little ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : BinaryPrimitives.ReadUInt32BigEndian(bytes);
    private static ushort U16(ReadOnlySpan<byte> bytes, bool little = false) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);

    internal static CameraPreviewIndex Read(Stream file, bool raw)
    {
        var result = new CameraPreviewIndex();
        if (!file.CanSeek || file.Length < 16) return result;
        Span<byte> header = stackalloc byte[16];
        file.Position = 0;
        file.ReadExactly(header);
        if (header.StartsWith(new byte[] { 0xff, 0xd8, 0xff })) result.Jpeg(file);
        else if (raw && header.SequenceEqual("FUJIFILMCCD-RAW "u8) && file.Length >= 92)
        {
            file.Position = 84;
            file.ReadExactly(header[..8]);
            result.Add(U32(header), U32(header[4..]), file.Length);
        }
        else if (raw && header[4..8].SequenceEqual("ftyp"u8))
        {
            var budget = 256;
            result.CanonBoxes(file, 0, file.Length, 0, ref budget);
        }
        else if (raw) result.Tiff(file, 0, file.Length, cr2: header[8..10].SequenceEqual("CR"u8));
        return result;
    }

    private void Add(long start, uint size, long end, SKEncodedOrigin? orientation = null)
    {
        if (start > 0 && size is >= 4 and <= MaxPreviewBytes && start <= end - size && Images.Count < 64)
            Images.Add(new(start, (int)size, orientation));
    }

    private void Jpeg(Stream file)
    {
        Span<byte> segment = stackalloc byte[6];
        long offset = 2;
        for (var i = 0; i < 128 && offset < 4 * 1024 * 1024 && offset <= file.Length - 4; i++)
        {
            file.Position = offset;
            file.ReadExactly(segment[..4]);
            var marker = segment[1];
            var size = U16(segment[2..]);
            if (segment[0] != 0xff || marker is 0xda or 0xd9 || size < 2) break;
            var end = offset + 2 + size;
            if (end > file.Length) break;
            if (marker is 0xe1 or 0xe2 && size >= 8)
            {
                file.ReadExactly(segment);
                if (marker == 0xe1 && segment.SequenceEqual("Exif\0\0"u8)) Tiff(file, offset + 10, end);
                if (marker == 0xe2 && segment.StartsWith("MPF\0"u8)) Tiff(file, offset + 8, end, mpf: true);
            }
            offset = end;
        }
    }

    private void Tiff(Stream file, long start, long end, bool mpf = false, bool cr2 = false)
    {
        if (end - start < 8) return;
        Span<byte> header = stackalloc byte[8];
        file.Position = start;
        file.ReadExactly(header);
        var little = header.StartsWith("II"u8);
        if ((!little && !header.StartsWith("MM"u8)) || U16(header[2..], little) != 42) return;
        var pending = new Queue<uint>();
        var visited = new HashSet<uint>();
        pending.Enqueue(U32(header[4..], little));
        while (pending.TryDequeue(out var offset) && visited.Count < MaxDirectories)
        {
            if (offset < 8 || start + offset > end - 2 || !visited.Add(offset)) continue;
            file.Position = start + offset;
            file.ReadExactly(header[..2]);
            var count = U16(header, little);
            if (count > 1024 || file.Position + count * 12 + 4 > end) continue;
            var table = new byte[count * 12 + 4];
            file.ReadExactly(table);
            uint jpeg = 0, jpegLength = 0, strip = 0, stripLength = 0, compression = 0, photometric = 0;
            SKEncodedOrigin? orientation = null;
            for (var i = 0; i < count; i++)
            {
                var entry = table.AsSpan(i * 12, 12);
                var tag = U16(entry, little);
                var type = U16(entry[2..], little);
                var elements = U32(entry[4..], little);
                var data = U32(entry[8..], little);
                if (mpf && tag == 0xb002 && type == 7 && elements is >= 16 and <= 1024
                    && elements % 16 == 0 && start + data <= end - elements)
                {
                    file.Position = start + data;
                    var entries = new byte[elements];
                    file.ReadExactly(entries);
                    for (var m = 0; m < entries.Length; m += 16)
                    {
                        var image = entries.AsSpan(m, 16);
                        var kind = U32(image, little) & 0x07ffffff;
                        var relative = U32(image[8..], little);
                        // MPF may also index gain maps, panorama frames or the primary image.
                        if (kind is >= 0x010001 and <= 0x010005 && relative != 0)
                            Add(start + relative, U32(image[4..], little), file.Length);
                    }
                }
                if (mpf) continue;
                if (tag == 330 && type is 4 or 13 && elements is > 1 and <= 32 && start + data <= end - elements * 4)
                {
                    file.Position = start + data;
                    var offsets = new byte[elements * 4];
                    file.ReadExactly(offsets);
                    for (var o = 0; o < offsets.Length && pending.Count < MaxDirectories; o += 4) pending.Enqueue(U32(offsets.AsSpan(o), little));
                }
                if (elements != 1 || type is not (3 or 4 or 13)) continue;
                var value = type == 3 ? U16(entry[8..], little) : data;
                switch (tag)
                {
                    case 259: compression = value; break;
                    case 262: photometric = value; break;
                    case 273: strip = value; break;
                    case 274 when value is >= 1 and <= 8: orientation = (SKEncodedOrigin)value; break;
                    case 279: stripLength = value; break;
                    case 330 when pending.Count < MaxDirectories: pending.Enqueue(value); break;
                    case 513: jpeg = value; break;
                    case 514: jpegLength = value; break;
                }
            }
            if (visited.Count == 1 && !mpf) Orientation ??= orientation;
            if (jpeg != 0) Add(start + jpeg, jpegLength, end, orientation);
            if (strip != 0 && compression is 6 or 7 && (photometric is 2 or 6 || cr2 && visited.Count == 1))
                Add(start + strip, stripLength, end, orientation);
            pending.Enqueue(U32(table.AsSpan(count * 12), little));
        }
    }

    private void CanonBoxes(Stream file, long start, long end, int depth, ref int budget)
    {
        ReadOnlySpan<byte> metadataId = [0x85,0xc0,0xb6,0x87,0x82,0x0f,0x11,0xe0,0x81,0x11,0xf4,0xce,0x46,0x2b,0x6a,0x48];
        ReadOnlySpan<byte> previewId = [0xea,0xf4,0x2b,0x5e,0x1c,0x98,0x4b,0x88,0xb9,0xfb,0xb7,0xdc,0x40,0x6e,0x4d,0x16];
        Span<byte> header = stackalloc byte[32];
        while (start <= end - 8 && budget-- > 0)
        {
            file.Position = start;
            file.ReadExactly(header[..8]);
            long length = U32(header);
            var type = U32(header[4..]);
            var payload = start + 8;
            if (length == 1 && end - payload >= 8)
            {
                file.ReadExactly(header[..8]);
                length = BinaryPrimitives.ReadInt64BigEndian(header);
                payload += 8;
            }
            else if (length == 0) length = end - start;
            if (length < payload - start || length > end - start) return;
            var next = start + length;
            if (depth == 0 && type == 0x6d6f6f76) CanonBoxes(file, payload, next, 1, ref budget); // moov
            if (type == 0x75756964 && next - payload >= 16) // uuid
            {
                file.ReadExactly(header[..16]);
                if (depth == 1 && header[..16].SequenceEqual(metadataId))
                    CanonBoxes(file, payload + 16, next, 2, ref budget);
                if (depth == 0 && header[..16].SequenceEqual(previewId) && next - payload >= 48)
                {
                    file.ReadExactly(header);
                    if (header[12..16].SequenceEqual("PRVW"u8))
                        Add(payload + 48, U32(header[28..]), next);
                }
            }
            if (depth == 2 && type == 0x434d5431) Tiff(file, payload, next); // CMT1
            if (depth == 2 && type == 0x54484d42 && next - payload >= 16) // THMB
            {
                file.ReadExactly(header[..16]);
                Add(payload + 16, U32(header[8..]), next);
            }
            start = next;
        }
    }
}
