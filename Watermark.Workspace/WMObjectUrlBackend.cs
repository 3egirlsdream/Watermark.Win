namespace Watermark.Razor.Workspace;

/// <summary>Presentation resource transport; ownership and latest-wins remain in WMObjectUrlRegistry.</summary>
public interface IWMObjectUrlBackend
{
    ValueTask<string> CreateAsync(Stream content, string mimeType, CancellationToken token);

    async ValueTask<string> CreateFileAsync(string path, string mimeType, CancellationToken token)
    {
        await using var content = File.OpenRead(path);
        return await CreateAsync(content, mimeType, token).ConfigureAwait(false);
    }

    ValueTask RevokeAsync(string url);
}
