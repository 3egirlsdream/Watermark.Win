using System.Buffers.Binary;
using SkiaSharp;

namespace Watermark.Avalonia.Galleries;

internal static class WebpPhotoCompression
{
    private readonly record struct Chunk(uint Type, int Offset, int Length)
    {
        public ReadOnlySpan<byte> Payload(byte[] source) => source.AsSpan(Offset + 8, Length);
        public ReadOnlySpan<byte> Bytes(byte[] source) => source.AsSpan(Offset, 8 + Length + (Length & 1));
    }

    private const uint Extended = 0x58385056; // VP8X
    private const uint Lossy = 0x20385056; // VP8
    private const uint Lossless = 0x4c385056; // VP8L
    private const uint Alpha = 0x48504c41; // ALPH
    private const uint Animation = 0x4d494e41; // ANIM
    private const uint Frame = 0x464d4e41; // ANMF

    internal static byte[] Encode(byte[] source, GalleryCompressionOptions options, CancellationToken token)
    {
        var chunks = ReadChunks(source);
        if (chunks.Any(c => c.Type is Animation or Frame)) throw new NotSupportedException();
        if (chunks.Count(c => c.Type is Lossy or Lossless) != 1) throw InvalidWebp();
        var extended = chunks.SingleOrDefault(c => c.Type == Extended);
        if (extended != default && extended.Length != 10) throw InvalidWebp();

        using var input = new MemoryStream(source, writable: false);
        using var codec = SKCodec.Create(input);
        if (codec is null || codec.EncodedFormat != SKEncodedImageFormat.Webp) throw InvalidWebp();
        var alphaType = codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Unpremul;
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, alphaType, codec.Info.ColorSpace);
        using var bitmap = new SKBitmap(info);
        if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success) throw InvalidWebp();

        token.ThrowIfCancellationRequested();
        if (options.Lossless && alphaType != SKAlphaType.Opaque)
        {
            // Skia's encoder can discard color samples hidden under completely transparent pixels.
            var pixels = bitmap.GetPixelSpan();
            for (var i = 0; i < pixels.Length; i += 4)
                if (pixels[i + 3] == 0 && (pixels[i] | pixels[i + 1] | pixels[i + 2]) != 0)
                    throw new NotSupportedException();
        }

        using var pixmap = bitmap.PeekPixels();
        if (pixmap is null) throw InvalidWebp();
        if (options.Lossless) return EncodeCopy(new(SKWebpEncoderCompression.Lossless, 85));
        return options.EncodeWithQuality(source.Length,
            quality => EncodeCopy(new(SKWebpEncoderCompression.Lossy, (float)quality)), token);

        byte[] EncodeCopy(SKWebpEncoderOptions encoding)
        {
            token.ThrowIfCancellationRequested();
            using var encoded = new MemoryStream();
            if (!pixmap.Encode(encoded, encoding)) throw InvalidWebp();
            var converted = encoded.ToArray();
            var replacement = ReadChunks(converted).Where(c => c.Type is Lossy or Lossless or Alpha).ToArray();
            var hasAlpha = replacement.Any(c => c.Type == Alpha ||
                c.Type == Lossless && c.Length >= 5 && (c.Payload(converted)[4] & 0x10) != 0);

            using var output = new MemoryStream();
            output.Write(source.AsSpan(0, 12));
            if (extended == default && replacement.Any(c => c.Type == Alpha))
            {
                output.Write("VP8X"u8);
                output.Write([10, 0, 0, 0, 0x10, 0, 0, 0]);
                WriteCanvasDimension(output, info.Width);
                WriteCanvasDimension(output, info.Height);
            }

            foreach (var chunk in chunks)
            {
                switch (chunk.Type)
                {
                    case Extended:
                        var bytes = chunk.Bytes(source).ToArray();
                        bytes[8] = (byte)((bytes[8] & ~0x10) | (hasAlpha ? 0x10 : 0));
                        output.Write(bytes);
                        break;
                    case Alpha:
                        break;
                    case Lossy:
                    case Lossless:
                        foreach (var part in replacement) output.Write(part.Bytes(converted));
                        break;
                    default:
                        output.Write(chunk.Bytes(source));
                        break;
                }
            }
            BinaryPrimitives.WriteInt32LittleEndian(output.GetBuffer().AsSpan(4), checked((int)output.Length - 8));
            return output.ToArray();
        }
    }

    private static List<Chunk> ReadChunks(ReadOnlySpan<byte> source)
    {
        if (source.Length < 12 || !source.StartsWith("RIFF"u8) || !source[8..12].SequenceEqual("WEBP"u8)
            || BinaryPrimitives.ReadUInt32LittleEndian(source[4..]) != source.Length - 8)
            throw InvalidWebp();

        var chunks = new List<Chunk>();
        for (var offset = 12; offset < source.Length;)
        {
            if (source.Length - offset < 8) throw InvalidWebp();
            var type = BinaryPrimitives.ReadUInt32LittleEndian(source[offset..]);
            var length = BinaryPrimitives.ReadInt32LittleEndian(source[(offset + 4)..]);
            if (length < 0 || (long)length + (length & 1) > source.Length - offset - 8) throw InvalidWebp();
            chunks.Add(new(type, offset, length));
            offset += 8 + length + (length & 1);
        }
        if (chunks.Count(c => c.Type == Extended) > 1) throw InvalidWebp();
        return chunks;
    }

    private static void WriteCanvasDimension(Stream output, int size)
    {
        var length = size - 1;
        output.Write([(byte)length, (byte)(length >> 8), (byte)(length >> 16)]);
    }

    private static InvalidDataException InvalidWebp() => new("WebP 数据不完整或无法保留原有信息。");
}
