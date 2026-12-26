using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Avalonia.Galleries;
using Watermark.MobileUI.Platform;
using Watermark.Shared.Models;

namespace Watermark.MobileUI.Gallery;

public sealed record MobileRgbHistogram(float[] Red, float[] Green, float[] Blue, float[] Luma);

public sealed class MobileThumbnailAndMetadataService : IDisposable
{
    private const long MemoryBudget = 48L * 1024 * 1024;
    private const long DiskBudget = 128L * 1024 * 1024;
    private const int StreamingPrefix = 4 * 1024 * 1024;
    private readonly NativePreviewBitmapCache memory = new(MemoryBudget, maxEntries: 4096);
    private readonly SemaphoreSlim rawWorker = new(1);
    private readonly SemaphoreSlim metadataWorkers = new(2);
    private readonly object diskGate = new();
    private readonly ConcurrentDictionary<string, PhotoDetails> metadata = new();
    private readonly ConcurrentDictionary<string, MobileRgbHistogram> histograms = new();
    private readonly IMobileGalleryStorageService storage;
    private readonly IMobileMemoryPressureService? pressure;
    private readonly WMNativePhotoDecoder decoder = new();
    private readonly string directory;
    private long diskBytes = -1;
    private bool disposed;

    public MobileThumbnailAndMetadataService(IMobileGalleryStorageService storage, string cacheDir,
        IMobileMemoryPressureService? pressure = null)
    {
        this.storage = storage;
        this.pressure = pressure;
        directory = Path.Combine(cacheDir, "mobile-thumbnails");
        if (pressure is not null) pressure.PressureChanged += OnPressure;
    }

    private static string Fingerprint(MobilePhotoEntry entry) => FormattableString.Invariant(
        $"{entry.EntryId}|{entry.FileSize}|{entry.ModifiedUnixMs}");

    public NativePreviewBitmapCache.Lease? TryAcquireCachedThumbnail(MobilePhotoEntry entry, int edge)
    {
        if (disposed || edge <= 0) return null;
        return memory.TryAcquireCachedPhoto(Fingerprint(entry), edge);
    }

    public NativePreviewBitmapCache.Lease? TryAcquireAnyCachedThumbnail(MobilePhotoEntry entry)
    {
        if (disposed) return null;
        var key = Fingerprint(entry);
        return memory.TryAcquireCachedPhoto(key, 320)
            ?? memory.TryAcquireCachedPhoto(key, 160)
            ?? memory.TryAcquireCachedPhoto(key, 480);
    }

    public NativePreviewBitmapCache.Lease? TryAcquireBestCachedThumbnail(MobilePhotoEntry entry)
    {
        if (disposed) return null;
        var key = Fingerprint(entry);
        return memory.TryAcquireCachedPhoto(key, 1600)
            ?? memory.TryAcquireCachedPhoto(key, 480)
            ?? memory.TryAcquireCachedPhoto(key, 320)
            ?? memory.TryAcquireCachedPhoto(key, 160);
    }

    public async Task<NativePreviewBitmapCache.Lease?> GetFastCachedThumbnailAsync(MobilePhotoEntry entry, CancellationToken ct = default)
    {
        if (disposed) return null;
        if (TryAcquireBestCachedThumbnail(entry) is { } warm) return warm;
        foreach (var edge in new[] { 1600, 480, 320, 160 })
        {
            if (await GetDiskCachedThumbnailAsync(entry, edge, ct).ConfigureAwait(false) is { } disk)
                return disk;
        }
        return await GetThumbnailAsync(entry, 480, ct).ConfigureAwait(false);
    }

    public Task<NativePreviewBitmapCache.Lease?> GetDiskCachedThumbnailAsync(MobilePhotoEntry entry, int edge, CancellationToken ct = default)
    {
        if (disposed || edge <= 0) return Task.FromResult<NativePreviewBitmapCache.Lease?>(null);
        var key = Fingerprint(entry);
        if (memory.TryAcquireCachedPhoto(key, edge) is { } warm)
            return Task.FromResult<NativePreviewBitmapCache.Lease?>(warm);
        return memory.AcquireDecodedPhotoAsync(key, () => TryReadBitmap(CacheFile(key, edge)), edge, ct);
    }

    public Task<NativePreviewBitmapCache.Lease?> GetThumbnailAsync(MobilePhotoEntry entry, int edge, CancellationToken ct = default)
    {
        if (disposed || edge <= 0) return Task.FromResult<NativePreviewBitmapCache.Lease?>(null);
        var key = Fingerprint(entry);
        return memory.AcquireDecodedPhotoAsync(key, () => Load(entry, key, edge, ct), edge, ct, deferColdRead: edge <= 640);
    }

    private Bitmap? Load(MobilePhotoEntry entry, string key, int edge, CancellationToken ct)
    {
        var path = CacheFile(key, edge);
        if (TryReadBitmap(path) is { } cached) return cached;

        if (string.IsNullOrEmpty(entry.SourceUriOrPath)) return null;
        ct.ThrowIfCancellationRequested();
        var raw = MobilePhotoExtensions.IsRawExtension(entry.Extension);
        Bitmap? bitmap;
        using (var input = storage.OpenReadAsync(entry, ct).GetAwaiter().GetResult())
        {
            if (raw && !input.CanSeek)
            {
                using var prefix = ReadPrefix(input, ct);
                bitmap = EmbeddedPreview(prefix, raw: true, edge, allowSmall: false, ct);
            }
            else
            {
                bitmap = EmbeddedPreview(input, raw, edge, allowSmall: false, ct);
                if (bitmap is null && !raw) bitmap = NativePreviewBitmapCache.DecodeThumbnail(input, edge);
            }
            if (raw && bitmap is null)
            {
                try { bitmap = DecodeRaw(entry, edge, ct); }
                catch (Exception ex) when (CacheError(ex)) { }
                if (bitmap is null && input.CanSeek)
                    bitmap = EmbeddedPreview(input, raw: true, edge, allowSmall: true, ct);
            }
        }

        if (bitmap is null) return null;
        if (ct.IsCancellationRequested) { bitmap.Dispose(); return null; }
        // Cold scrolling can reuse the completed pixels even if the tile is recycled immediately after decoding.
        Save(path, bitmap);
        return bitmap;
    }

    private string CacheFile(string key, int edge)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{edge}|{key}"))));
        return Path.Combine(directory, hash + ".jpg");
    }

    private Bitmap? TryReadBitmap(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var cached = new Bitmap(stream);
            return cached;
        }
        catch (Exception ex) when (CacheError(ex))
        {
            lock (diskGate)
            {
                try { File.Delete(path); diskBytes = -1; }
                catch (Exception cleanup) when (CacheError(cleanup)) { }
            }
            return null;
        }
    }

    private static MemoryStream ReadPrefix(Stream input, CancellationToken ct)
    {
        var bytes = new byte[StreamingPrefix];
        var count = 0;
        while (count < bytes.Length)
        {
            ct.ThrowIfCancellationRequested();
            var read = input.Read(bytes, count, Math.Min(bytes.Length - count, 128 * 1024));
            if (read == 0) break;
            count += read;
        }
        return new MemoryStream(bytes, 0, count, writable: false);
    }

    private static Bitmap? EmbeddedPreview(Stream input, bool raw, int edge, bool allowSmall, CancellationToken ct)
    {
        if (!input.CanSeek) return null;
        try
        {
            var index = CameraPreviewIndex.Read(input, raw);
            foreach (var preview in index.Images.OrderByDescending(item => item.Length))
            {
                ct.ThrowIfCancellationRequested();
                using var range = new PreviewStream(input, preview.Offset, preview.Length);
                using var codec = SKCodec.Create(new SKManagedStream(range, disposeManagedStream: false));
                if (codec is null || (!allowSmall && Math.Max(codec.Info.Width, codec.Info.Height) < edge)) continue;
                if (NativePreviewBitmapCache.DecodeThumbnail(codec, edge, preview.Orientation ?? index.Orientation) is { } bitmap)
                    return bitmap;
            }
            return null;
        }
        catch (Exception ex) when (CacheError(ex)) { return null; }
        finally { input.Position = 0; }
    }

    private Bitmap? DecodeRaw(MobilePhotoEntry entry, int edge, CancellationToken ct)
    {
        rawWorker.Wait(ct);
        try
        {
            using var source = storage.AcquireLocalReadOnlyPathAsync(entry, ct).GetAwaiter().GetResult();
            var local = source.Path;
            if (!decoder.CanDecode(local)) return null;
            Directory.CreateDirectory(directory);
            var temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".wm16");
            try
            {
                var result = decoder.DecodeAsync(local, temporary, new(MaxEdge: edge, IsPreview: true), ct).GetAwaiter().GetResult();
                if (result.Status != WMImagingResultStatus.Success) return null;
                using var reader = new WM16FileReader(temporary);
                using var pixels = WMHighPrecisionImage.ToSrgbBitmap(reader, dither: false, ct);
                return NativePreviewBitmapCache.CopyBgra8888Pixels(pixels);
            }
            finally { File.Delete(temporary); }
        }
        finally { rawWorker.Release(); }
    }

    private void Save(string path, Bitmap bitmap)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".jpg";
        try
        {
            Directory.CreateDirectory(directory);
            using var pixels = CopyPixels(bitmap);
            using var image = SKImage.FromBitmap(pixels);
            using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 87);
            if (encoded is null) return;
            using (var stream = File.Create(temporary)) encoded.SaveTo(stream);
            lock (diskGate)
            {
                if (diskBytes < 0) diskBytes = CacheFiles().Sum(file => file.Length);
                var old = new FileInfo(path);
                var oldSize = old.Exists ? old.Length : 0;
                File.Move(temporary, path, overwrite: true);
                diskBytes += encoded.Size - oldSize;
                if (diskBytes > DiskBudget)
                {
                    foreach (var file in CacheFiles().OrderBy(file => file.LastWriteTimeUtc))
                    {
                        if (diskBytes <= DiskBudget) break;
                        var length = file.Length;
                        file.Delete();
                        diskBytes -= length;
                    }
                }
            }
        }
        catch (Exception ex) when (CacheError(ex)) { }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (CacheError(ex)) { }
        }
    }

    private IEnumerable<FileInfo> CacheFiles() =>
        new DirectoryInfo(directory).EnumerateFiles("*.jpg").Where(file => file.Name.Length == 68);

    public async Task<WMPhotoMetadata?> ReadMetadataAsync(MobilePhotoEntry entry, CancellationToken ct = default) =>
        (await GetDetailsAsync(entry, ct).ConfigureAwait(false)).Metadata;

    internal sealed record PhotoDetails(WMPhotoMetadata? Metadata, double? ExposureBias);

    internal async Task<PhotoDetails> GetDetailsAsync(MobilePhotoEntry entry, CancellationToken ct)
    {
        var key = Fingerprint(entry);
        if (metadata.TryGetValue(key, out var cached)) return cached;
        if (string.IsNullOrEmpty(entry.SourceUriOrPath)) return new(null, null);
        await metadataWorkers.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (metadata.TryGetValue(key, out cached)) return cached;
            var details = await Task.Run(async () =>
            {
                try
                {
                    WMMetadataReadResult result;
                    if (Path.IsPathFullyQualified(entry.SourceUriOrPath) && File.Exists(entry.SourceUriOrPath))
                    {
                        result = new WMMetadataExtractorReader().Read(entry.SourceUriOrPath);
                    }
                    else
                    {
                        using var input = await storage.OpenReadAsync(entry, ct).ConfigureAwait(false);
                        using var prefix = !input.CanSeek && MobilePhotoExtensions.IsRawExtension(entry.Extension) ? ReadPrefix(input, ct) : null;
                        result = new WMMetadataExtractorReader().Read(prefix ?? input);
                    }
                    var exifBias = result.RawTags.FirstOrDefault(tag => tag.DirectoryName.StartsWith("Exif", StringComparison.Ordinal) && tag.TagId == 0x9204)?.RawValue is { } bias
                        ? ParseExposureBias(bias) : null;
                    return new PhotoDetails(result.Metadata, exifBias ?? result.Metadata.ExposureBiasEv);
                }
                catch (Exception ex) when (CacheError(ex)) { return new PhotoDetails(null, null); }
            }, ct).ConfigureAwait(false);
            if (metadata.Count >= 4096) metadata.Clear();
            ct.ThrowIfCancellationRequested();
            metadata[key] = details;
            return details;
        }
        finally { metadataWorkers.Release(); }
    }

    private static double? ParseExposureBias(string value)
    {
        var parts = value.Split('/');
        if (!double.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out var bias)) return null;
        if (parts.Length == 1) return bias;
        return double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var divisor) && divisor != 0
            ? bias / divisor : null;
    }

    public async Task<MobileRgbHistogram?> ComputeHistogramAsync(MobilePhotoEntry entry, CancellationToken ct = default)
    {
        var key = Fingerprint(entry);
        if (histograms.TryGetValue(key, out var result)) return result;
        using var lease = await GetThumbnailAsync(entry, 512, ct).ConfigureAwait(false);
        if (lease is null) return null;
        result = await Task.Run(() => ComputeHistogram(lease.Bitmap, ct), ct).ConfigureAwait(false);
        if (histograms.Count >= 128) histograms.Clear();
        return histograms.GetOrAdd(key, result);
    }

    internal static MobileRgbHistogram ComputeHistogram(Bitmap bitmap, CancellationToken ct)
    {
        using var pixels = CopyPixels(bitmap);
        var red = new float[256];
        var green = new float[256];
        var blue = new float[256];
        var luma = new float[256];
        var step = Math.Max(1, Math.Max(pixels.Width, pixels.Height) / 512);
        for (var y = 0; y < pixels.Height; y += step)
        {
            ct.ThrowIfCancellationRequested();
            for (var x = 0; x < pixels.Width; x += step)
            {
                var pixel = pixels.GetPixel(x, y);
                if (pixel.Alpha == 0) continue;
                red[pixel.Red]++;
                green[pixel.Green]++;
                blue[pixel.Blue]++;
                luma[(int)Math.Round(0.2126 * pixel.Red + 0.7152 * pixel.Green + 0.0722 * pixel.Blue)]++;
            }
        }
        var high = Math.Max(1, Math.Max(red.Max(), Math.Max(green.Max(), blue.Max())));
        var lumaHigh = Math.Max(1, luma.Max());
        for (var i = 0; i < 256; i++)
        {
            red[i] /= high; green[i] /= high; blue[i] /= high; luma[i] /= lumaHigh;
        }
        return new(red, green, blue, luma);
    }

    private static SKBitmap CopyPixels(Bitmap bitmap)
    {
        var pixels = new SKBitmap(bitmap.PixelSize.Width, bitmap.PixelSize.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        try
        {
            using var target = new PixelBuffer(pixels);
            bitmap.CopyPixels(target);
            return pixels;
        }
        catch { pixels.Dispose(); throw; }
    }

    private sealed class PixelBuffer(SKBitmap pixels) : ILockedFramebuffer
    {
        public IntPtr Address => pixels.GetPixels();
        public PixelSize Size => new(pixels.Width, pixels.Height);
        public int RowBytes => pixels.RowBytes;
        public Vector Dpi => new(96, 96);
        public PixelFormat Format => PixelFormat.Bgra8888;
        public AlphaFormat AlphaFormat => AlphaFormat.Premul;
        public void Dispose() { }
    }

    private void OnPressure(MobileMemoryPressureLevel level)
    {
        memory.TrimTo(level == MobileMemoryPressureLevel.Critical ? 0 : MemoryBudget / 2);
        histograms.Clear();
        if (level == MobileMemoryPressureLevel.Critical) metadata.Clear();
    }

    private static bool CacheError(Exception error) => error is IOException or UnauthorizedAccessException or
        ArgumentException or NotSupportedException or InvalidOperationException;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (pressure is not null) pressure.PressureChanged -= OnPressure;
        memory.Dispose();
    }

    // A seekable JPEG slice keeps Skia inside the indexed preview without copying the surrounding RAW.
    private sealed class PreviewStream(Stream source, long start, int length) : Stream
    {
        private long position;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position
        {
            get => position;
            set { ArgumentOutOfRangeException.ThrowIfNegative(value); position = value; }
        }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            if (position >= length) return 0;
            source.Position = start + position;
            var read = source.Read(buffer[..(int)Math.Min(buffer.Length, length - position)]);
            position += read;
            return read;
        }
        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = offset + (origin switch { SeekOrigin.Begin => 0, SeekOrigin.Current => position, _ => length });
            return position;
        }
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
