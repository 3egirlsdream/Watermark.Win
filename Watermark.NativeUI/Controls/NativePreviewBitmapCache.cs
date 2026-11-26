using Avalonia.Media.Imaging;
using Watermark.Razor.Workspace;

namespace Watermark.Avalonia.Controls;

/// <summary>Workspace and its instance editor share one decoded bitmap per published artifact.</summary>
public sealed class NativePreviewBitmapCache : IDisposable
{
    private readonly object gate = new();
    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> aliases = new(StringComparer.Ordinal);
    private readonly long budget;
    private long bytes, sequence;
    private bool disposed;
    private sealed class Entry(Bitmap bitmap, long size) { public Bitmap Bitmap=bitmap; public long Size=size, Stamp; public int Users; }
    public int DecodeCount { get; private set; }
    public int Count { get { lock(gate)return entries.Count; } }
    public long ResidentBytes { get { lock(gate)return bytes; } }
    public NativePreviewBitmapCache(long budgetBytes = 32L*1024*1024) => budget=Math.Max(0,budgetBytes);
    public Lease? Acquire(string key, Func<Stream?> open)
    {
        lock(gate)
        {
            ObjectDisposedException.ThrowIf(disposed,this);
            if(aliases.TryGetValue(key,out var alias)) key=alias;
            if(!entries.TryGetValue(key,out var entry))
            {
                using var stream=open(); if(stream is null)return null;
                var bitmap=new Bitmap(stream); entry=new(bitmap,(long)bitmap.PixelSize.Width*bitmap.PixelSize.Height*4); entries.Add(key,entry);bytes+=entry.Size;DecodeCount++;
            }
            entry.Users++;entry.Stamp=++sequence;Trim();return new Lease(this,key,entry.Bitmap);
        }
    }
    public Lease? Acquire(WMWorkspacePreview artifact) => Acquire(artifact.Fingerprint,()=>File.OpenRead(artifact.FilePath));
    public Lease? AcquirePublished(WMNativeWorkspaceHost host,WMWorkspaceState state)
    {
        if(state.PreviewUrl is not { } url)return null;
        var artifact = state.IsComparingOriginal ? null : host.Controller.GetPublishedPreviewArtifact(url, state.PreviewVersion);
        var key = artifact?.Fingerprint ?? url;
        return Acquire(key,()=>host.Surfaces.OpenRead(url));
    }
    public void AssociatePublished(Lease pixels,WMNativeWorkspaceHost host,WMWorkspaceState state)
    {
        if (state.IsComparingOriginal || state.PreviewUrl is not { } url) return;
        // A previewing state can carry the next version alongside the previous photo's URL.
        var artifact = host.Controller.GetPublishedPreviewArtifact(url, state.PreviewVersion);
        if (artifact is null) return;
        lock(gate)
        {
            if(disposed || !ReferenceEquals(pixels.Owner,this) || !entries.ContainsKey(pixels.Key) || entries.ContainsKey(artifact.Fingerprint))return;
            aliases[artifact.Fingerprint]=pixels.Key;
        }
    }
    private void Release(string key)
    {
        lock(gate){if(!entries.TryGetValue(key,out var entry))return;entry.Users--;entry.Stamp=++sequence;Trim();}
    }
    private void Trim()
    {
        foreach(var pair in entries.Where(pair=>pair.Value.Users==0).OrderBy(pair=>pair.Value.Stamp).ToArray())
        {if(!disposed&&bytes<=budget&&entries.Count<=24)break;entries.Remove(pair.Key); foreach(var alias in aliases.Where(alias=>alias.Value==pair.Key).Select(alias=>alias.Key).ToArray())aliases.Remove(alias); bytes-=pair.Value.Size;pair.Value.Bitmap.Dispose();}
    }
    public void Dispose(){lock(gate){if(disposed)return;disposed=true;Trim();}}
    public sealed class Lease : IDisposable
    {
        private NativePreviewBitmapCache? owner;private readonly string key;
        internal string Key=>key;
        internal NativePreviewBitmapCache? Owner=>owner;
        public Bitmap Bitmap {get;}
        internal Lease(NativePreviewBitmapCache owner,string key,Bitmap bitmap){this.owner=owner;this.key=key;Bitmap=bitmap;}
        public void Dispose()=>Interlocked.Exchange(ref owner,null)?.Release(key);
    }
}
