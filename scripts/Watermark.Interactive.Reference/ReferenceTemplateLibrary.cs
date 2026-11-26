using Watermark.Editor;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace InteractiveReference;

public sealed class ReferenceTemplateLibrary : IAsyncDisposable
{
    private const string PreviewRoute = "/template-library-preview/";
    private readonly WMNativeSurfaceBackend surfaces = new();
    private readonly WMObjectUrlRegistry urls;
    private readonly string root = Path.Combine(Path.GetTempPath(), "watermark-template-library-reference", Guid.NewGuid().ToString("N"));
    public WMTemplateLibraryService Library { get; }
    public IWMObjectUrlBackend PreviewTransport { get; }

    public ReferenceTemplateLibrary()
    {
        var metrics = new WMWorkspacePerformanceCounters();
        PreviewTransport = new WebViewPreviewTransport(surfaces);
        urls = new WMObjectUrlRegistry(PreviewTransport, metrics);
        Library = new WMTemplateLibraryService(new WatermarkHelper(), urls, metrics,
            Path.Combine(root, "templates"), Path.Combine(root, "previews"));
    }

    public async Task SeedAsync()
    {
        var store = new WMTemplateStore();
        foreach (var (id, name, color) in new[] { ("LIB-A", "01 夏日海报", "#FFD5E6EB"), ("LIB-B", "02 海岸相框", "#FFEBCBA4") })
            await store.SaveAsync(new WMCanvas
            {
                ID = id, Name = name, LayoutSchemaVersion = 2, BackgroundColor = color,
                ImageProperties = new() { Show = false },
                CanvasSizing = new() { Mode = WMCanvasSizingMode.Fixed, ReferenceWidth = 400, ReferenceHeight = 300 }
            }, Path.Combine(root, "templates"));
    }

    public Stream? OpenPreview(Guid key) => surfaces.OpenRead($"wm-native:{key:N}");

    public Task SaveDesignerAsync(WMCanvas document) => Library.UpdateFilesAsync(_ => new WMTemplateStore().SaveAsync(document, Path.Combine(root, "templates")));

    public async ValueTask DisposeAsync()
    {
        await Library.DisposeAsync();
        await urls.DisposeAsync();
    }

    private sealed class WebViewPreviewTransport(WMNativeSurfaceBackend surfaces) : IWMObjectUrlBackend
    {
        public async ValueTask<string> CreateAsync(Stream content, string mimeType, CancellationToken token)
        {
            var native = await surfaces.CreateAsync(content, mimeType, token);
            return PreviewRoute + native["wm-native:".Length..];
        }

        public ValueTask RevokeAsync(string url) => surfaces.RevokeAsync("wm-native:" + url[PreviewRoute.Length..]);
    }
}
