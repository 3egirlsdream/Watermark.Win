using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

/// <summary>Retains the last two prepared originals for photo comparison, template previews and adoption by the editor.</summary>
public sealed class WMGalleryPhotoPreview
{
    private readonly WMNativeWorkspaceHost host;
    private readonly WMImageImportService importer;
    private readonly IWMExecutionProfileProvider profiles;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationToken lifetime;
    private readonly List<PreparedSource> cached = new(2);

    internal WMGalleryPhotoPreview(WMNativeWorkspaceHost host, WMImageImportService importer,
        IWMExecutionProfileProvider profiles, CancellationToken lifetime)
    { this.host = host; this.importer = importer; this.profiles = profiles; this.lifetime = lifetime; }

    public async Task<T?> ReadAsync<T>(string path, long generation, WMWorkspaceTemplateEdit? edit,
        Func<WMWorkspacePreview, T?> read, CancellationToken token) where T : class
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime);
        await gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            var state = host.Controller.State;
            if (state.SessionGeneration != generation || state.SessionId is null) return null;
            var directory = host.Sessions.GetSessionDirectory(state.SessionId);
            var file = new FileInfo(path);
            var source = cached.Find(s => s.Matches(file, generation));
            if (source is null)
            {
                var version = (file.Length, file.LastWriteTimeUtc.Ticks);
                var media = await importer.ImportAsync([path], directory, profiles.GetInteractiveProfile(),
                    cancellationToken: linked.Token).ConfigureAwait(false);
                source = new PreparedSource(path, generation, version, directory, media.Single());
                if (cached.Count == 2)
                {
                    cached[0].Release();
                    cached.RemoveAt(0);
                }
            }
            else cached.Remove(source);
            cached.Add(source);
            return await host.Controller.ReadGalleryCandidateAsync(source.Media!, generation, edit, read, linked.Token).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async Task ImportAsync(string[] paths, long generation)
    {
        await gate.WaitAsync(lifetime).ConfigureAwait(false);
        try
        {
            var sources = paths.Select(path =>
            {
                var file = new FileInfo(path);
                return (IWMPhotoImportSource?)cached.Find(s => s.Matches(file, generation))
                    ?? new WMPhotoImportSource(file.Name, _ => Task.FromResult<Stream>(File.OpenRead(path)), localPath: path);
            }).ToArray();
            await host.Controller.ImportMediaAsync(sources, lifetime, generation).ConfigureAwait(false);
        }
        finally
        {
            cached.RemoveAll(s => s.Media is null);
            gate.Release();
        }
    }

    public async Task ReleaseAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { Clear(); }
        finally { gate.Release(); }
    }

    private void Clear()
    {
        foreach (var source in cached) source.Release();
        cached.Clear();
    }

    internal sealed class PreparedSource(string path, long generation, (long, long) version, string directory, WMWorkspaceMedia photo)
        : IWMPhotoImportSource
    {
        public WMWorkspaceMedia? Media { get; private set; } = photo;
        public string DisplayName => Path.GetFileName(path);
        public string LocalPath => path;
        public string? MimeType => null;
        public bool Matches(FileInfo file, long epoch) => Media is not null && generation == epoch
            && string.Equals(file.FullName, path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            && file.Exists && (file.Length, file.LastWriteTimeUtc.Ticks) == version;

        public WMWorkspaceMedia? Take(string sessionDirectory)
        {
            if (directory != sessionDirectory) return null;
            var result = Media;
            Media = null;
            return result;
        }

        public ValueTask<Stream> OpenReadAsync(CancellationToken token) => ValueTask.FromResult<Stream>(File.OpenRead(path));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask; // Owned by the enclosing gallery cache until taken.
        public void Release()
        {
            if (Media is { } media) WMImageImportService.DeleteUnpublishedStorageImports([media]);
            Media = null;
        }
    }
}
