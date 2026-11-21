using System.Collections.Concurrent;

namespace Watermark.Razor.Workspace;

/// <summary>Native windows consume shared preview bytes without creating browser Blob URLs.</summary>
public sealed class WMNativeSurfaceBackend : IWMObjectUrlBackend
{
    private readonly ConcurrentDictionary<string, byte[]> surfaces = new(StringComparer.Ordinal);
    public int Count => surfaces.Count;

    public async ValueTask<string> CreateAsync(Stream content, string mimeType, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var key = $"wm-native:{Guid.NewGuid():N}";
        surfaces[key] = buffer.ToArray();
        return key;
    }

    public ValueTask RevokeAsync(string url)
    {
        surfaces.TryRemove(url, out _);
        return ValueTask.CompletedTask;
    }

    public bool TryGet(string url, out ReadOnlyMemory<byte> bytes)
    {
        if (surfaces.TryGetValue(url, out var value)) { bytes = value; return true; }
        bytes = default;
        return false;
    }

    public Stream? OpenRead(string url) => surfaces.TryGetValue(url, out var bytes)
        ? new MemoryStream(bytes, writable: false) : null;
}
