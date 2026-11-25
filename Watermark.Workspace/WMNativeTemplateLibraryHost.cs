using Watermark.Editor;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

/// <summary>Native ownership of the canonical local index, resource store and preview leases.</summary>
public sealed class WMNativeTemplateLibraryHost : IAsyncDisposable
{
    private readonly WMObjectUrlRegistry urls;
    public WMNativeSurfaceBackend Surfaces { get; } = new();
    public WMWorkspacePerformanceCounters Metrics { get; } = new();
    public WMTemplateLibraryService Library { get; }
    public WMLocalTemplateService Local { get; }
    public WMTemplateStore Store { get; } = new();
    public string TemplatesRoot { get; }

    public WMNativeTemplateLibraryHost(string? dataRoot = null, IWMWatermarkHelper? helper = null)
    {
        var root = dataRoot ?? Global.AppPath.BasePath;
        TemplatesRoot = dataRoot is null ? Global.AppPath.TemplatesFolder : Path.Combine(root, "Templates");
        urls = new WMObjectUrlRegistry(Surfaces, Metrics);
        Library = new WMTemplateLibraryService(helper ?? new WatermarkHelper(), urls, Metrics,
            TemplatesRoot, Path.Combine(root, "Cache", "template-previews"));
        Local = new WMLocalTemplateService(Store, Library, TemplatesRoot, root);
    }

    public async Task<string> ImportAsync(string configPath, bool replaceExisting = false, CancellationToken token = default)
    {
        var canvas = await WMTemplateDocument.LoadAsync(configPath, token).ConfigureAwait(false);
        var target = ConfigPath(canvas.ID);
        if (!replaceExisting && File.Exists(target)) throw new IOException("同 ID 模板已存在，请确认替换后再导入。");
        token.ThrowIfCancellationRequested();
        await SaveCoreAsync(canvas, replaceExisting, token).ConfigureAwait(false); return canvas.ID;
    }

    public Task SaveAsync(WMCanvas canvas, CancellationToken token = default) => SaveCoreAsync(canvas, true, token);

    public Task<IReadOnlyDictionary<string, string>> SaveForEditorAsync(WMCanvas canvas, CancellationToken token = default) =>
        SaveCoreAsync(canvas, true, token, retainEditorResources: true);

    private async Task<IReadOnlyDictionary<string, string>> SaveCoreAsync(
        WMCanvas canvas, bool replaceExisting, CancellationToken token, bool retainEditorResources = false)
    {
        IReadOnlyDictionary<string, string> published = new Dictionary<string, string>();
        await Library.UpdateFilesAsync(async cancellation =>
        {
            cancellation.ThrowIfCancellationRequested();
            if (!replaceExisting && File.Exists(ConfigPath(canvas.ID)))
                throw new IOException("同 ID 模板已存在，请确认替换后再导入。");
            if (retainEditorResources)
                published = await Store.SaveForEditorAsync(canvas, TemplatesRoot).ConfigureAwait(false);
            else
                await Store.SaveAsync(canvas, TemplatesRoot).ConfigureAwait(false);
            // UpdateFilesAsync refreshes the content/resource fingerprint. Explicit
            // invalidation would also replace a ready lease for an identical save.
        }, token).ConfigureAwait(false);
        return published;
    }

    public string ConfigPath(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id is "." or ".." || Path.IsPathRooted(id) || id.Contains('/') || id.Contains('\\'))
            throw new ArgumentException("模板 ID 无效。", nameof(id));
        return Path.Combine(TemplatesRoot, id, "config.json");
    }

    public async ValueTask DisposeAsync()
    { await Library.DisposeAsync().ConfigureAwait(false); await urls.DisposeAsync().ConfigureAwait(false); }
}
