using Microsoft.JSInterop;
using Watermark.Razor.Workspace;

namespace Watermark.Web.Services;

public sealed class WMJavaScriptObjectUrlBackend(IJSRuntime js) : IWMObjectUrlBackend
{
    public async ValueTask<string> CreateAsync(Stream content, string mimeType, CancellationToken token)
    {
        using var reference = new DotNetStreamReference(content, leaveOpen: true);
        return await js.InvokeAsync<string>("watermarkObjectUrls.createFromStream", token, reference, mimeType);
    }

    public async ValueTask RevokeAsync(string url)
    {
        try
        {
            await js.InvokeVoidAsync("watermarkObjectUrls.revoke", url);
        }
        catch (JSDisconnectedException)
        {
        }
    }
}
