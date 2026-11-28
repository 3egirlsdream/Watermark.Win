using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

/// <summary>Native surface ownership for the existing poster asset catalog; no parallel staging or rendering.</summary>
public sealed class WMNativePosterAssetLibrary : IWMPosterAssetLibrary, IAsyncDisposable
{
    private readonly WMObjectUrlRegistry urls;
    private readonly WMPosterAssetLibrary library;
    private readonly string? templateDirectory;
    private readonly bool allowDefaultTemplateDirectory;
    public WMNativeSurfaceBackend Surfaces { get; } = new();
    public WMWorkspacePerformanceCounters Metrics { get; } = new();
    public WMNativePosterAssetLibrary(IWMPhotoPicker photos, string? templateDirectory = null, bool allowDefaultTemplateDirectory = true)
    {
        this.templateDirectory = templateDirectory;
        this.allowDefaultTemplateDirectory = allowDefaultTemplateDirectory;
        urls = new(Surfaces, Metrics); library = new(photos, urls, Metrics);
    }
    public Task<IReadOnlyList<WMPosterAssetReference>> ListAsync(WMPosterAssetSource source, string templateId, CancellationToken cancellationToken = default)
    {
        if (source != WMPosterAssetSource.Template) return library.ListAsync(source, templateId, cancellationToken);
        if (templateDirectory is not null) return library.ListTemplateDirectoryAsync(templateDirectory, cancellationToken);
        if (allowDefaultTemplateDirectory) return library.ListAsync(source, templateId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<WMPosterAssetReference>>([]);
    }
    public Task<IReadOnlyList<WMPosterAssetReference>> ImportFromDeviceAsync(CancellationToken cancellationToken = default)
        => library.ImportFromDeviceAsync(cancellationToken);
    public Task RememberUseAsync(WMPosterAssetReference asset, CancellationToken cancellationToken = default)
        => library.RememberUseAsync(asset, cancellationToken);
    public async ValueTask DisposeAsync()
    { try { await library.DisposeAsync().ConfigureAwait(false); } finally { await urls.DisposeAsync().ConfigureAwait(false); } }
}
