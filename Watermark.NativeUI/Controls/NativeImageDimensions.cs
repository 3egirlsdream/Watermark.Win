using SkiaSharp;

namespace Watermark.Avalonia.Controls;

/// <summary>Header metadata only; editable pixels remain owned by the canonical scene.</summary>
public sealed class NativeImageDimensions
{
    private readonly Dictionary<string, (long Length, long Stamp, int Width, int Height)> entries = [];
    public (int Width, int Height) Read(string? path, int fallbackWidth, int fallbackHeight)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                var file = new FileInfo(path); var stamp = file.LastWriteTimeUtc.Ticks;
                if (entries.TryGetValue(path, out var size) && size.Length == file.Length && size.Stamp == stamp) return (size.Width, size.Height);
                using var codec = SKCodec.Create(path);
                if (codec?.Info is { Width: > 0, Height: > 0 } info)
                { if (entries.Count >= 64) entries.Clear(); entries[path] = (file.Length, stamp, info.Width, info.Height); return (info.Width, info.Height); }
            }
        }
        catch (IOException) { }
        return (Math.Max(1, fallbackWidth), Math.Max(1, fallbackHeight));
    }
}
