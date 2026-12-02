using Avalonia.Media.Imaging;
using Watermark.Razor.Workspace;

namespace Watermark.MobileUI;

/// <summary>One page owns the decoded 160px thumbnails borrowed by its media strip and category panels.</summary>
public sealed class MobileWorkspaceThumbnailCache(WMNativeWorkspaceHost host) : IDisposable
{
    private readonly Dictionary<string, Entry> images = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> failures = new(StringComparer.Ordinal);
    private bool disposed;
    public int DecodeCount { get; private set; }
    public int Count => images.Count;
    public event Action<string, bool>? Notice;
    internal bool IsFor(WMNativeWorkspaceHost owner) => ReferenceEquals(host, owner);
    public Bitmap? Get(WMWorkspaceMedia media)
    {
        if (disposed) return null;
        var url = host.Controller.GetMediaPreviewUrl(media.Id);
        if (images.TryGetValue(media.Id, out var existing))
        {
            if (url == existing.Url) return existing.Bitmap;
            existing.Bitmap.Dispose(); images.Remove(media.Id);
        }
        if (url is null || failures.GetValueOrDefault(media.Id) == url) return null;
        try
        {
            using var stream = host.Surfaces.OpenRead(url);
            if (stream is null) return null;
            var bitmap = Bitmap.DecodeToWidth(stream, 160); DecodeCount++;
            images[media.Id] = new(url, bitmap); failures.Remove(media.Id); return bitmap;
        }
        catch (Exception ex) { failures[media.Id] = url; Notice?.Invoke(ex.Message, true); return null; }
    }
    public void Prune(IReadOnlyList<WMWorkspaceMedia> media)
    {
        var active = media.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in images.Keys.Where(id => !active.Contains(id)).ToArray()) { images[id].Bitmap.Dispose(); images.Remove(id); }
        foreach (var id in failures.Keys.Where(id => !active.Contains(id)).ToArray()) failures.Remove(id);
    }
    public void Clear()
    {
        foreach (var image in images.Values) image.Bitmap.Dispose(); images.Clear(); failures.Clear();
    }
    public void Dispose() { if (disposed) return; disposed = true; Clear(); }
    private sealed record Entry(string Url, Bitmap Bitmap);
}
