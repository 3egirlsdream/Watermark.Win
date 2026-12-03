namespace Watermark.Avalonia.Galleries;

internal readonly record struct GalleryCompressionOptions(bool Lossless, double Quality, bool AimForThirdSize = false)
{
    public const int MinimumQuality = 30;
    public const int MaximumQuality = 99;
    public const int DefaultQuality = 90;

    internal static long TargetBytes(long originalBytes) => originalBytes / 3;

    internal byte[] EncodeWithQuality(int originalBytes, Func<double, byte[]> encode, CancellationToken token)
    {
        if (!AimForThirdSize) return encode(Math.Clamp(Quality, MinimumQuality, MaximumQuality));

        const int maxAttempts = 4;
        var target = TargetBytes(originalBytes);
        var quality = 68;
        var lower = MinimumQuality;
        var upper = MaximumQuality;
        byte[]? best = null;
        byte[]? smallest = null;
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var result = encode(quality);
            if (smallest is null || result.Length < smallest.Length) smallest = result;
            if (result.Length <= target)
            {
                best = result;
                lower = quality;
                if (result.Length * 20L >= target * 19L) break;
            }
            else
            {
                upper = quality;
                // Check whether the quality floor can fit before narrowing the range.
                if (quality == MinimumQuality) break;
            }

            if (upper - lower <= 1) break;
            quality = best is null ? MinimumQuality : (lower + upper) / 2;
        }
        return best ?? smallest!;
    }
}

internal sealed record GalleryCompressedCopy(string Path, long OriginalBytes, long CompressedBytes);
internal sealed record GalleryCompressionBatch(GalleryCompressedCopy[] Copies, int Unchanged, int Unsupported,
    int Failed, string? FirstError, bool Cancelled, int MissedSizeTarget);

internal static class GalleryImageCompression
{
    private enum Format { Unknown, Jpeg, Png, Webp, Tiff }

    internal static bool Supports(string path) => GetFormat(path) != Format.Unknown;
    internal static bool SupportsLowLoss(string path) => GetFormat(path) is Format.Jpeg or Format.Webp;

    internal static GalleryCompressionBatch Run(IReadOnlyList<string> paths, string? destination,
        GalleryCompressionOptions options, CancellationToken token, IProgress<int>? progress = null)
    {
        var copies = new List<GalleryCompressedCopy>();
        int unchanged = 0, unsupported = 0, failed = 0, missedSizeTarget = 0;
        string? firstError = null;
        for (var index = 0; index < paths.Count && !token.IsCancellationRequested; index++)
        {
            var path = paths[index];
            try
            {
                var copy = CreateCopy(path, destination, options, token);
                if (copy is null) unchanged++;
                else copies.Add(copy);
                if (options.AimForThirdSize && SupportsLowLoss(path)
                    && (copy is null || copy.CompressedBytes > GalleryCompressionOptions.TargetBytes(copy.OriginalBytes)))
                    missedSizeTarget++;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (NotSupportedException) { unsupported++; }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                failed++;
                firstError ??= $"「{Path.GetFileName(path)}」{error.Message}";
            }
            progress?.Report(index + 1);
        }
        return new(copies.ToArray(), unchanged, unsupported, failed, firstError, token.IsCancellationRequested, missedSizeTarget);
    }

    private static GalleryCompressedCopy? CreateCopy(string path, string? destination, GalleryCompressionOptions options,
        CancellationToken token)
    {
        var format = GetFormat(path);
        if (format == Format.Unknown) throw new NotSupportedException();

        var source = File.ReadAllBytes(path);
        token.ThrowIfCancellationRequested();
        var compressed = format switch
        {
            Format.Jpeg => JpegPhotoCompression.Encode(source, options, token),
            Format.Png => PngPhotoCompression.Recompress(source, token),
            Format.Webp => WebpPhotoCompression.Encode(source, options, token),
            Format.Tiff => TiffPhotoCompression.Encode(source, token),
            _ => throw new NotSupportedException()
        };

        if (compressed.Length >= source.Length) return null;
        var directory = destination ?? Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        // Publish with a same-directory rename so the gallery never sees a partial photo.
        var temporaryPath = Path.Combine(directory, $".wm-compress-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                output.Write(compressed);
            var lastWrite = File.GetLastWriteTimeUtc(path);
            if (lastWrite != DateTime.FromFileTimeUtc(0)) File.SetLastWriteTimeUtc(temporaryPath, lastWrite);
            for (var number = 1; ; number++)
            {
                token.ThrowIfCancellationRequested();
                var suffix = number == 1 ? " 压缩副本" : $" 压缩副本 {number}";
                var target = Path.Combine(directory, stem + suffix + extension);
                try { File.Move(temporaryPath, target); }
                catch (IOException) when (File.Exists(target) || Directory.Exists(target)) { continue; }
                return new(target, source.Length, compressed.Length);
            }
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    private static Format GetFormat(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => Format.Jpeg,
        ".png" => Format.Png,
        ".webp" => Format.Webp,
        ".tif" or ".tiff" => Format.Tiff,
        _ => Format.Unknown
    };
}
