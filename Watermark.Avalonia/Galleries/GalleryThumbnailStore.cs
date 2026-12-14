using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Galleries;

internal sealed class GalleryThumbnailStore(string directory)
{
    private readonly WMNativePhotoDecoder rawDecoder = new();
    private readonly SemaphoreSlim rawWorker = new(1);
    private const long Budget = 192L * 1024 * 1024;
    private const long PruneIntervalBytes = 8L * 1024 * 1024;
    private long bytesSincePrune = PruneIntervalBytes;
    private int pruning;

    private string CachedPath(string version, int edge)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{edge}|{version}"));
        return Path.Combine(directory, Convert.ToHexString(digest) + ".png");
    }

    internal double? ReadDisplayRatio(string path, string version, int edge)
    {
        var cached = CachedPath(version, edge);
        if (File.Exists(cached) && HeaderRatio(cached) is { } ratio) return ratio;
        // RAW thumbnails may come from a different, oriented preview inside the container.
        return WMImageImportService.IsRaw(path) ? null : HeaderRatio(path);
    }

    internal double? ReadMergedDisplayRatio(string? jpgPath, string? rawPath, string version, int edge)
    {
        var cached = CachedPath(version, edge);
        if (File.Exists(cached) && HeaderRatio(cached) is { } ratio) return ratio;
        if (!string.IsNullOrEmpty(jpgPath) && File.Exists(jpgPath) && HeaderRatio(jpgPath) is { } jpgRatio)
            return jpgRatio;
        if (!string.IsNullOrEmpty(rawPath) && File.Exists(rawPath) && !WMImageImportService.IsRaw(rawPath))
            return HeaderRatio(rawPath);
        return null;
    }

    private static double? HeaderRatio(string file)
    {
        using var codec = WMImageBitmap.OpenCodec(file);
        if (codec?.Info is not { Width: > 0, Height: > 0 } info) return null;
        return codec.EncodedOrigin is >= SKEncodedOrigin.LeftTop and <= SKEncodedOrigin.LeftBottom
            ? (double)info.Height / info.Width : (double)info.Width / info.Height;
    }

    /// <summary>
    /// Loads a thumbnail for a merged RAW+JPG pair with strict priority:
    /// 1. Embedded thumbnail (JPG EXIF/MPF or RAW container embedded preview) -> 2. Companion JPG -> 3. RAW decode.
    /// </summary>
    public Bitmap? LoadMergedPair(string? jpgPath, string? rawPath, string version, int edge, CancellationToken token,
        bool embeddedOnly = false, bool cacheOnly = false)
    {
        if (token.IsCancellationRequested) return null;
        var cached = CachedPath(version, edge);
        var fromCache = TryLoadCached(cached, version, edge, token, cacheOnly);
        if (fromCache is not null || cacheOnly || token.IsCancellationRequested)
            return fromCache;

        var hasJpg = !string.IsNullOrEmpty(jpgPath) && File.Exists(jpgPath);
        var hasRaw = !string.IsNullOrEmpty(rawPath) && File.Exists(rawPath);
        if (!hasJpg && !hasRaw) return null;
        if (!hasJpg) return Load(rawPath!, version, edge, token, embeddedOnly, cacheOnly);
        if (!hasRaw) return Load(jpgPath!, version, edge, token, embeddedOnly, cacheOnly);

        Bitmap? bitmap = null;
        byte[]? smallPreview = null;
        SKEncodedOrigin? smallOrigin = null;
        var smallEdge = 0;

        // Priority 1: Embedded thumbnail (JPG embedded preview first, then RAW embedded JPEG preview)
        bitmap = TryLoadEmbeddedPreview(jpgPath!, raw: false, edge, embeddedOnly, token, ref smallPreview, ref smallOrigin, ref smallEdge)
            ?? TryLoadEmbeddedPreview(rawPath!, raw: WMImageImportService.IsRaw(rawPath!), edge, embeddedOnly, token, ref smallPreview, ref smallOrigin, ref smallEdge);

        // Priority 2: Companion JPG full decode
        if (bitmap is null && !embeddedOnly && !token.IsCancellationRequested)
        {
            try
            {
                using var jpgStream = new FileStream(jpgPath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);
                bitmap = NativePreviewBitmapCache.DecodeThumbnail(jpgStream, edge);
            }
            catch (Exception error) when (CacheError(error)) { }
        }

        // Priority 3: RAW decode fallback
        if (bitmap is null && !embeddedOnly && !token.IsCancellationRequested)
        {
            if (WMImageImportService.IsRaw(rawPath!) && rawDecoder.CanDecode(rawPath!))
            {
                rawWorker.Wait(token);
                try { bitmap = DecodeRaw(rawPath!, edge, token); }
                finally { rawWorker.Release(); }
            }
            if (bitmap is null && !token.IsCancellationRequested)
            {
                try
                {
                    using var rawStream = new FileStream(rawPath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);
                    bitmap = NativePreviewBitmapCache.DecodeThumbnail(rawStream, edge);
                }
                catch (Exception error) when (CacheError(error)) { }
            }
            if (bitmap is null && smallPreview is not null && !token.IsCancellationRequested)
            {
                using var preview = new MemoryStream(smallPreview, writable: false);
                bitmap = NativePreviewBitmapCache.DecodeThumbnail(preview, edge, smallOrigin);
            }
        }

        try
        {
            if (bitmap is not null && !token.IsCancellationRequested) Save(cached, bitmap);
            return bitmap;
        }
        catch { bitmap?.Dispose(); throw; }
    }

    private Bitmap? TryLoadCached(string cached, string version, int edge, CancellationToken token, bool cacheOnly)
    {
        try
        {
            if (File.Exists(cached))
            {
                using var hit = new FileStream(cached, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                return new Bitmap(hit);
            }
            // Existing galleries may have a 960 px entry from the old bucket boundary.
            if (edge == 640 && !token.IsCancellationRequested)
            {
                var previous = CachedPath(version, 960);
                if (File.Exists(previous))
                {
                    using var larger = new FileStream(previous, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    if (NativePreviewBitmapCache.DecodeThumbnail(larger, edge) is { } scaled)
                    {
                        try { if (!cacheOnly && !token.IsCancellationRequested) Save(cached, scaled); }
                        catch { scaled.Dispose(); throw; }
                        return scaled;
                    }
                }
            }
        }
        catch (Exception error) when (CacheError(error)) { }
        return null;
    }

    private static Bitmap? TryLoadEmbeddedPreview(string path, bool raw, int edge, bool embeddedOnly, CancellationToken token,
        ref byte[]? smallPreview, ref SKEncodedOrigin? smallOrigin, ref int smallEdge)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);
            var index = CameraPreviewIndex.Read(file, raw);
            foreach (var image in index.Images.Distinct().OrderBy(p => p.Length))
            {
                if (token.IsCancellationRequested) return null;
                file.Position = image.Offset;
                var bytes = new byte[image.Length];
                file.ReadExactly(bytes);
                if (bytes[0] != 0xff || bytes[1] != 0xd8) continue;
                using var preview = new MemoryStream(bytes, writable: false);
                using var codec = SKCodec.Create(new SKManagedStream(preview, disposeManagedStream: false));
                if (codec is null || codec.EncodedFormat != SKEncodedImageFormat.Jpeg) continue;
                var longest = Math.Max(codec.Info.Width, codec.Info.Height);
                var orientation = image.Orientation ?? index.Orientation;
                if (longest < edge)
                {
                    if (!embeddedOnly && longest > smallEdge)
                    {
                        smallPreview = bytes;
                        smallOrigin = orientation;
                        smallEdge = longest;
                    }
                    continue;
                }
                var bitmap = NativePreviewBitmapCache.DecodeThumbnail(codec, edge, orientation);
                if (bitmap is not null) return bitmap;
            }
        }
        catch (Exception error) when (CacheError(error)) { }
        return null;
    }

    public Bitmap? Load(string path, string version, int edge, CancellationToken token, bool embeddedOnly = false,
        bool cacheOnly = false)
    {
        if (token.IsCancellationRequested) return null;
        var cached = CachedPath(version, edge);
        try
        {
            if (File.Exists(cached))
            {
                using var hit = new FileStream(cached, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                return new Bitmap(hit);
            }
            // Existing galleries may have a 960 px entry from the old bucket boundary.
            if (edge == 640 && !token.IsCancellationRequested)
            {
                var previous = CachedPath(version, 960);
                if (File.Exists(previous))
                {
                    using var larger = new FileStream(previous, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    if (NativePreviewBitmapCache.DecodeThumbnail(larger, edge) is { } scaled)
                    {
                        try { if (!cacheOnly && !token.IsCancellationRequested) Save(cached, scaled); }
                        catch { scaled.Dispose(); throw; }
                        return scaled;
                    }
                }
            }
        }
        catch (Exception error) when (CacheError(error)) { }

        if (cacheOnly || token.IsCancellationRequested) return null;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);
        var raw = WMImageImportService.IsRaw(path);
        var index = CameraPreviewIndex.Read(file, raw);
        Bitmap? bitmap = null;
        byte[]? smallPreview = null;
        SKEncodedOrigin? smallOrigin = null;
        var smallEdge = 0;
        foreach (var image in index.Images.Distinct().OrderBy(p => p.Length))
        {
            if (token.IsCancellationRequested) return null;
            file.Position = image.Offset;
            var bytes = new byte[image.Length];
            file.ReadExactly(bytes);
            if (bytes[0] != 0xff || bytes[1] != 0xd8) continue;
            using var preview = new MemoryStream(bytes, writable: false);
            using var codec = SKCodec.Create(new SKManagedStream(preview, disposeManagedStream: false));
            if (codec is null || codec.EncodedFormat != SKEncodedImageFormat.Jpeg) continue;
            var longest = Math.Max(codec.Info.Width, codec.Info.Height);
            var orientation = image.Orientation ?? index.Orientation;
            if (longest < edge)
            {
                if (!embeddedOnly && longest > smallEdge)
                {
                    smallPreview = bytes;
                    smallOrigin = orientation;
                    smallEdge = longest;
                }
                continue;
            }
            bitmap = NativePreviewBitmapCache.DecodeThumbnail(codec, edge, orientation);
            if (bitmap is not null) break;
        }
        if (bitmap is null)
        {
            if (embeddedOnly || token.IsCancellationRequested) return null;
            if (raw && rawDecoder.CanDecode(path))
            {
                rawWorker.Wait(token);
                try { bitmap = DecodeRaw(path, edge, token); }
                finally { rawWorker.Release(); }
            }
            if (bitmap is null)
            {
                if (token.IsCancellationRequested) return null;
                file.Position = 0;
                bitmap = NativePreviewBitmapCache.DecodeThumbnail(file, edge);
            }
            if (bitmap is null && smallPreview is not null)
            {
                using var preview = new MemoryStream(smallPreview, writable: false);
                bitmap = NativePreviewBitmapCache.DecodeThumbnail(preview, edge, smallOrigin);
            }
        }
        try
        {
            if (bitmap is not null && !token.IsCancellationRequested) Save(cached, bitmap);
            return bitmap;
        }
        catch { bitmap?.Dispose(); throw; }
    }

    private Bitmap? DecodeRaw(string path, int edge, CancellationToken token)
    {
        var temporary = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".wm16");
        try
        {
            var result = rawDecoder.DecodeAsync(path, temporary, new(MaxEdge: edge, IsPreview: true), token)
                .GetAwaiter().GetResult();
            if (result.Status != WMImagingResultStatus.Success) return null;
            using var reader = new WM16FileReader(temporary);
            using var pixels = WMHighPrecisionImage.ToSrgbBitmap(reader, dither: false, token);
            var longest = Math.Max(pixels.Width, pixels.Height);
            if (longest <= edge) return NativePreviewBitmapCache.CopyBgra8888Pixels(pixels);
            using var scaled = pixels.Resize(pixels.Info.WithSize(Math.Max(1, pixels.Width * edge / longest),
                Math.Max(1, pixels.Height * edge / longest)), SKFilterQuality.High);
            return scaled is null ? null : NativePreviewBitmapCache.CopyBgra8888Pixels(scaled);
        }
        finally { File.Delete(temporary); }
    }

    private void Save(string cached, Bitmap bitmap)
    {
        var temporary = cached + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            long length;
            using (var output = File.Create(temporary))
            {
                bitmap.Save(output);
                length = output.Position;
            }
            File.Move(temporary, cached, overwrite: true);
            if (Interlocked.Add(ref bytesSincePrune, length) >= PruneIntervalBytes
                && Interlocked.CompareExchange(ref pruning, 1, 0) == 0)
            {
                try
                {
                    Interlocked.Exchange(ref bytesSincePrune, 0);
                    Trim();
                }
                finally { Volatile.Write(ref pruning, 0); }
            }
        }
        catch (Exception error) when (CacheError(error)) { }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception error) when (CacheError(error)) { }
        }
    }

    private void Trim()
    {
        var files = new DirectoryInfo(directory).GetFiles("*.png").OrderBy(f => f.LastWriteTimeUtc).ToArray();
        var size = files.Sum(f => f.Length);
        foreach (var file in files)
        {
            if (size <= Budget) break;
            size -= file.Length;
            file.Delete();
        }
    }

    private static bool CacheError(Exception e) => e is IOException or UnauthorizedAccessException
        or ArgumentException or NotSupportedException or InvalidOperationException;
}
