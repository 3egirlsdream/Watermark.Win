using System.Collections.Concurrent;

namespace Watermark.Razor.Workspace;

/// <summary>Native preview addresses refer to an owned byte buffer or an existing durable artifact.</summary>
public sealed class WMNativeSurfaceBackend : IWMObjectUrlBackend
{
    private sealed record Surface(byte[]? Bytes, string? Path);

    private readonly ConcurrentDictionary<string, Surface> surfaces = new(StringComparer.Ordinal);
    public int Count => surfaces.Count;

    public async ValueTask<string> CreateAsync(Stream content, string mimeType, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return Add(new Surface(buffer.ToArray(), null));
    }

    public ValueTask<string> CreateFileAsync(string path, string mimeType, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var artifact = Path.GetFullPath(path);
        if (!File.Exists(artifact)) throw new FileNotFoundException("预览文件不存在。", artifact);
        return ValueTask.FromResult(Add(new Surface(null, artifact)));
    }

    private string Add(Surface surface)
    {
        var key = $"wm-native:{Guid.NewGuid():N}";
        surfaces[key] = surface;
        return key;
    }

    public ValueTask RevokeAsync(string url)
    {
        surfaces.TryRemove(url, out _);
        return ValueTask.CompletedTask;
    }

    public bool TryGet(string url, out ReadOnlyMemory<byte> bytes)
    {
        if (surfaces.TryGetValue(url, out var surface))
        {
            if (surface.Bytes is { } buffered) { bytes = buffered; return true; }
            try { bytes = File.ReadAllBytes(surface.Path!); return true; }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        bytes = default;
        return false;
    }

    public Stream? OpenRead(string url)
    {
        if (!surfaces.TryGetValue(url, out var surface)) return null;
        if (surface.Bytes is { } bytes) return new MemoryStream(bytes, writable: false);
        try { return File.Open(surface.Path!, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
}
