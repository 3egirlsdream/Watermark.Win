using Microsoft.AspNetCore.Components;
using Watermark.Razor.Workspace;

namespace InteractiveReference;

public sealed class ReferenceResources(NavigationManager navigation) : IWMResourceLibraryService
{
    public Task<IReadOnlyList<WMResourceItem>> ListAsync(WMResourceKind kind, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (new Uri(navigation.Uri).Query.Contains("empty=true", StringComparison.Ordinal))
            return Task.FromResult<IReadOnlyList<WMResourceItem>>([]);
        var count = kind == WMResourceKind.Logo ? 7 : 3;
        return Task.FromResult<IReadOnlyList<WMResourceItem>>(Enumerable.Range(0, count).Select(i =>
        {
            var name = kind == WMResourceKind.Logo ? $"图标 {i + 1}.png" : $"字体 {i + 1}.otf";
            return new WMResourceItem(name, name, kind, kind == WMResourceKind.Logo || i == 0);
        }).ToArray());
    }

    public Task<WMResourceResult> ImportAsync(WMResourceKind kind, string fileName, Stream content, CancellationToken token = default) => Unsupported();
    public Task<WMResourceResult> DownloadFontAsync(string fontName, CancellationToken token = default) => Unsupported();
    public Task<WMResourceResult> DeleteAsync(WMResourceKind kind, string id, CancellationToken token = default) => Unsupported();
    private static Task<WMResourceResult> Unsupported() => Task.FromResult(new WMResourceResult(false, "参照页使用合成资源。"));
}
