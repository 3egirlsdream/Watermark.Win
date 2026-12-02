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

    public WMNativeTemplateLibraryHost(string? dataRoot = null, IWMWatermarkHelper? helper = null, bool previewsOnDemand = false)
    {
        var root = dataRoot ?? Global.AppPath.BasePath;
        TemplatesRoot = dataRoot is null ? Global.AppPath.TemplatesFolder : Path.Combine(root, "Templates");
        urls = new WMObjectUrlRegistry(Surfaces, Metrics);
        Library = new WMTemplateLibraryService(helper ?? new WatermarkHelper(), urls, Metrics,
            TemplatesRoot, Path.Combine(root, "Cache", "template-previews"), previewsOnDemand);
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

    public async Task<string?> ImportWithConfirmationAsync(string configPath, Func<string, Task<bool>> confirmReplacement,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(confirmReplacement);
        // The confirmation refers to this parsed document. Subsequent edits to
        // the selected JSON must not change which library entry is overwritten.
        var canvas = await WMTemplateDocument.LoadAsync(configPath, token).ConfigureAwait(false);
        WMTemplateStore.EnsureSafeTemplateId(canvas.ID);
        var targetDirectory = await Library.ResolveCurrentPackageFolderAsync(canvas.ID, token).ConfigureAwait(false);
        var target = Path.GetFileName(targetDirectory);
        var expected = await FingerprintAsync(target, token).ConfigureAwait(false);
        var targetConfig = Path.Combine(targetDirectory, "config.json");
        if (!File.Exists(targetConfig) && Library.Templates.Any(item =>
                string.Equals(item.ID, canvas.ID, StringComparison.OrdinalIgnoreCase) && File.Exists(item.Path)))
            throw new IOException("这个文件夹中的模板已更换，请刷新模板库后重新导入。");
        if (File.Exists(targetConfig))
        {
            var installed = await WMTemplateDocument.LoadAsync(targetConfig, token).ConfigureAwait(false);
            if (!string.Equals(installed.ID, canvas.ID, StringComparison.OrdinalIgnoreCase))
                throw new IOException("这个文件夹中的模板已更换，请刷新模板库后重新导入。");
            if (!await confirmReplacement(canvas.Name).ConfigureAwait(false)) return null;
        }

        await Library.UpdateFilesAsync(cancellation => Store.SaveAsync(canvas, TemplatesRoot, target, async () =>
        {
            var currentDirectory = await Library.ResolveCurrentPackageFolderAsync(canvas.ID, cancellation).ConfigureAwait(false);
            if (Path.GetRelativePath(targetDirectory, currentDirectory) != "."
                || !string.Equals(expected, await FingerprintAsync(target, cancellation).ConfigureAwait(false), StringComparison.Ordinal))
                throw new IOException("导入期间本地模板已更改，请重新确认替换。");
            cancellation.ThrowIfCancellationRequested();
        }), token).ConfigureAwait(false);
        return canvas.ID;
    }

    private async Task<string?> FingerprintAsync(string folder, CancellationToken token)
    {
        var target = Path.Combine(TemplatesRoot, folder);
        if (File.Exists(target)) throw new IOException("模板保存位置被同名文件占用。");
        return Directory.Exists(target)
            ? await WMTemplateLibraryService.CreateFingerprintAsync(target, token).ConfigureAwait(false)
            : null;
    }

    public Task SaveAsync(WMCanvas canvas, CancellationToken token = default) => SaveCoreAsync(canvas, true, token);

    /// <summary>Save the current design as a separate template with the selected workspace photo and its EXIF.</summary>
    public async Task<string> SavePhotoTemplateAsync(WMCanvas draft, WMImageArtifact photo, string? name = null,
        string? sourceConfigPath = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(photo);
        token.ThrowIfCancellationRequested();

        var sourceDirectory = sourceConfigPath is null
            ? Path.GetDirectoryName(ConfigPath(draft.ID))!
            : Path.GetDirectoryName(Path.GetFullPath(sourceConfigPath))!;
        var template = Global.ReadConfig(Global.CanvasSerialize(draft));
        WMTemplateDocument.ResolveResourcePaths(template, sourceDirectory);
        template.ID = Guid.NewGuid().ToString("N").ToUpperInvariant();
        template.Name = string.IsNullOrWhiteSpace(name) ? draft.Name : name.Trim();
        template.Version = 0;
        template.Path = ResolvePhotoPath(photo);
        var showPrimary = template.HasPrimaryImage && template.ImageProperties.Show;
        WMPosterAssetSlots.EnsurePrimary(template).DefaultAssetId = "default";
        template.ImageProperties.Show = showPrimary;
        var exif = WMCanvasApplication.ReadSourceExif(photo);

        await Library.UpdateFilesAsync(
            _ => Store.SaveWithDefaultPhotoExifAsync(template, TemplatesRoot, exif, token)).ConfigureAwait(false);
        return template.ID;
    }

    private static string ResolvePhotoPath(WMImageArtifact photo)
    {
        using var source = WMImageBitmap.OpenCodec(photo.FilePath);
        if (source is not null) return photo.FilePath;

        // RAW and high-precision artifacts can already have a displayable proxy.
        if (photo.PreviewPath is { Length: > 0 } previewPath)
        {
            using var proxy = WMImageBitmap.OpenCodec(previewPath);
            if (proxy is not null) return previewPath;
        }
        throw new InvalidDataException("当前照片没有可用于模板的图片。");
    }

    public Task<IReadOnlyDictionary<string, string>> SaveForEditorAsync(WMCanvas canvas, CancellationToken token = default) =>
        SaveCoreAsync(canvas, true, token, retainEditorResources: true);

    public bool OwnsConfigPath(string configPath) => Library.FolderNameForConfig(configPath) is not null;

    public Task<IReadOnlyDictionary<string, string>> SaveForEditorAsync(WMCanvas canvas, string configPath, CancellationToken token = default)
    {
        var folder = Library.FolderNameForConfig(configPath) ?? throw new ArgumentException("配置文件不在模板库中。", nameof(configPath));
        return SaveCoreAsync(canvas, true, token, retainEditorResources: true, folderName: folder);
    }

    private async Task<IReadOnlyDictionary<string, string>> SaveCoreAsync(
        WMCanvas canvas, bool replaceExisting, CancellationToken token, bool retainEditorResources = false, string? folderName = null)
    {
        IReadOnlyDictionary<string, string> published = new Dictionary<string, string>();
        await Library.UpdateFilesAsync(async cancellation =>
        {
            cancellation.ThrowIfCancellationRequested();
            if (!replaceExisting && File.Exists(ConfigPath(canvas.ID)))
                throw new IOException("同 ID 模板已存在，请确认替换后再导入。");
            if (folderName is not null)
            {
                var saved = await WMTemplateDocument.LoadAsync(Path.Combine(TemplatesRoot, folderName, "config.json"), cancellation).ConfigureAwait(false);
                if (!string.Equals(saved.ID, canvas.ID, StringComparison.Ordinal))
                    throw new IOException("这个文件夹中的模板已更换，请重新打开后再保存。");
                published = await Store.SaveForEditorAsync(canvas, TemplatesRoot, folderName).ConfigureAwait(false);
            }
            else if (retainEditorResources)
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
