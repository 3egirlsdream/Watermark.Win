using Microsoft.JSInterop;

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

public sealed class WMJavaScriptObjectUrlBackend(IJSRuntime js) : IWMObjectUrlBackend
{
    public async ValueTask<string> CreateAsync(Stream content, string mimeType, CancellationToken token)
    {
        using var reference = new DotNetStreamReference(content, leaveOpen: true);
        return await js.InvokeAsync<string>("watermarkObjectUrls.createFromStream", token, reference, mimeType);
    }

    public ValueTask RevokeAsync(string url) => js.InvokeVoidAsync("watermarkObjectUrls.revoke", url);
}
