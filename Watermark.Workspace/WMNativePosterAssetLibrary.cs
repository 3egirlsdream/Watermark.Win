using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

/// <summary>Native surface ownership for the existing poster asset catalog; no parallel staging or rendering.</summary>
public sealed class WMNativePosterAssetLibrary : IWMPosterAssetLibrary, IAsyncDisposable
{
    private readonly WMObjectUrlRegistry urls;
    private readonly WMPosterAssetLibrary library;
    private readonly string? templateDirectory;
    public WMNativeSurfaceBackend Surfaces { get; } = new();
    public WMWorkspacePerformanceCounters Metrics { get; } = new();
    public WMNativePosterAssetLibrary(IWMPhotoPicker photos, string? templateDirectory = null)
    {
        this.templateDirectory = templateDirectory;
        urls = new(Surfaces, Metrics); library = new(photos, urls, Metrics);
    }
    public Task<IReadOnlyList<WMPosterAssetReference>> ListAsync(WMPosterAssetSource source, string templateId, CancellationToken cancellationToken = default)
        => source == WMPosterAssetSource.Template && templateDirectory is not null
            ? library.ListTemplateDirectoryAsync(templateDirectory, cancellationToken)
            : library.ListAsync(source, templateId, cancellationToken);
    public Task<IReadOnlyList<WMPosterAssetReference>> ImportFromDeviceAsync(CancellationToken cancellationToken = default)
        => library.ImportFromDeviceAsync(cancellationToken);
    public Task RememberUseAsync(WMPosterAssetReference asset, CancellationToken cancellationToken = default)
        => library.RememberUseAsync(asset, cancellationToken);
    public async ValueTask DisposeAsync()
    { try { await library.DisposeAsync().ConfigureAwait(false); } finally { await urls.DisposeAsync().ConfigureAwait(false); } }
}
