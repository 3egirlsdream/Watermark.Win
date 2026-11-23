#nullable enable
using Watermark.Shared.Models;
namespace Watermark.Razor.Workspace;

/// <summary>Host-independent local template creation and recoverable deletion.</summary>
public sealed class WMLocalTemplateService
{
    private readonly WMTemplateStore templateStore;
    private readonly WMTemplateLibraryService templateLibrary;
    private readonly string templatesRoot;
    private readonly string basePath;
    private readonly object deletionGate = new();
    private readonly Dictionary<string, DeletedTemplate> pendingDeletions = new(StringComparer.Ordinal);
    public WMLocalTemplateService(WMTemplateStore templateStore, WMTemplateLibraryService templateLibrary,
        string? templatesRoot = null, string? basePath = null)
    {
        this.templateStore = templateStore; this.templateLibrary = templateLibrary;
        this.templatesRoot = Path.GetFullPath(templatesRoot ?? Global.AppPath.TemplatesFolder);
        this.basePath = basePath ?? Global.AppPath.BasePath;
    }

    public async Task<WMLocalTemplateResult> CreateLocalAsync(
        IWMPhotoImportSource source,
        string name,
        CancellationToken cancellationToken = default)
        => await CreateLocalAsync(
            new WMNewPosterTemplateOptions(
                name,
                new WMCanvasSizing { Mode = WMCanvasSizingMode.FollowPrimary },
                true,
                source),
            cancellationToken).ConfigureAwait(false);

    public async Task<WMLocalTemplateResult> CreateLocalAsync(
        WMNewPosterTemplateOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.CanvasSizing);
        if (options.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary
            && options.DefaultPrimarySource is null)
            return new WMLocalTemplateResult(
                WMTemplateMarketplaceStatus.Failed,
                Message: "跟随主图的海报必须选择默认预览图。");
        if (options.DefaultPrimarySource is not null && !options.HasPrimaryAsset)
            return new WMLocalTemplateResult(
                WMTemplateMarketplaceStatus.Failed,
                Message: "选择默认图片后需要启用主图槽。");

        var id = Guid.NewGuid().ToString("N").ToUpperInvariant();
        var extension = options.DefaultPrimarySource is null
            ? ".jpg"
            : Path.GetExtension(options.DefaultPrimarySource.DisplayName).ToLowerInvariant();
        if (extension is not ".jpg" and not ".jpeg" and not ".png" and not ".webp") extension = ".jpg";
        var stagingRoot = Path.Combine(basePath, "Cache", "template-imports");
        Directory.CreateDirectory(stagingRoot);
        var staging = Path.Combine(stagingRoot, $"{id}{extension}");
        try
        {
            if (options.DefaultPrimarySource is not null)
            {
                await using var input = await options.DefaultPrimarySource
                    .OpenReadAsync(cancellationToken)
                    .ConfigureAwait(false);
                await using var output = new FileStream(
                    staging, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            var canvas = new WMCanvas
            {
                ID = id,
                Name = string.IsNullOrWhiteSpace(options.Name)
                    ? $"我的海报 {DateTime.Now:MM-dd}"
                    : options.Name.Trim(),
                Path = options.DefaultPrimarySource is null ? string.Empty : staging,
                LayoutSchemaVersion = WMLayoutMigration.CurrentSchemaVersion,
                CanvasSizing = options.CanvasSizing.Clone()
            };
            WMPosterAssetSlots.SetPrimaryEnabled(canvas, options.HasPrimaryAsset);
            if (options.HasPrimaryAsset)
            {
                var primary = WMPosterAssetSlots.EnsurePrimary(canvas);
                primary.DefaultAssetId = options.DefaultPrimarySource is null ? null : "default";
            }
            if (options.DefaultPrimarySource is not null)
                canvas.Exif[canvas.ID] = new Dictionary<string, string>(ExifHelper.DefaultMeta);
            WMPosterTemplateMigration.SynchronizeCompatibilityProperties(canvas);
            await templateStore.SaveAsync(canvas, templatesRoot).ConfigureAwait(false);
            templateLibrary.Invalidate(id);
            return new WMLocalTemplateResult(WMTemplateMarketplaceStatus.Succeeded, id);
        }
        catch (Exception ex)
        {
            return new WMLocalTemplateResult(WMTemplateMarketplaceStatus.Failed, Message: ex.Message);
        }
        finally
        {
            TryDeleteFile(staging);
        }
    }

    public async Task<WMLocalTemplateResult> DeleteLocalAsync(string templateId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateId(templateId);
        var source = Path.Combine(templatesRoot, templateId);
        if (!Directory.Exists(source))
            return new WMLocalTemplateResult(WMTemplateMarketplaceStatus.Failed, Message: "本地模板已不存在。");
        try
        {
            var token = Guid.NewGuid().ToString("N");
            await templateLibrary.UpdateFilesAsync(_ =>
            {
                var trashRoot = Path.Combine(basePath, "Cache", "template-trash");
                Directory.CreateDirectory(trashRoot);
                var target = Path.Combine(trashRoot, $"{templateId}-{Guid.NewGuid():N}");
                Directory.Move(source, target);
                lock (deletionGate) pendingDeletions[token] = new DeletedTemplate(templateId, source, target);
                templateLibrary.Invalidate(templateId);
                return Task.CompletedTask;
            }, cancellationToken).ConfigureAwait(false);
            return new WMLocalTemplateResult(
                WMTemplateMarketplaceStatus.Succeeded,
                templateId,
                token);
        }
        catch (Exception ex)
        {
            return new WMLocalTemplateResult(WMTemplateMarketplaceStatus.Failed, Message: ex.Message);
        }
    }

    public async Task<WMLocalTemplateResult> UndoDeleteLocalAsync(
        string undoToken,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DeletedTemplate? item;
        lock (deletionGate)
        {
            if (!pendingDeletions.Remove(undoToken, out item))
                return new WMLocalTemplateResult(
                    WMTemplateMarketplaceStatus.Failed,
                    Message: "撤销操作已过期。");
        }
        try
        {
            await templateLibrary.UpdateFilesAsync(_ =>
            {
                if (!Directory.Exists(item.TrashPath))
                    throw new DirectoryNotFoundException("回收区中的模板已不存在。");
                if (Directory.Exists(item.OriginalPath)) throw new IOException("同 ID 模板已存在，请先移走新模板再恢复。");
                Directory.Move(item.TrashPath, item.OriginalPath);
                templateLibrary.Invalidate(item.TemplateId);
                return Task.CompletedTask;
            }, cancellationToken).ConfigureAwait(false);
            return new WMLocalTemplateResult(
                WMTemplateMarketplaceStatus.Succeeded,
                item.TemplateId);
        }
        catch (Exception ex)
        {
            lock (deletionGate) pendingDeletions[undoToken] = item;
            return new WMLocalTemplateResult(
                WMTemplateMarketplaceStatus.Failed,
                Message: ex.Message);
        }
    }

    private static void ValidateId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id is "." or ".." || Path.IsPathRooted(id) || id.Contains('/') || id.Contains('\\'))
            throw new ArgumentException("模板 ID 无效。", nameof(id));
    }
    private static void TryDeleteFile(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
    private sealed record DeletedTemplate(string TemplateId, string OriginalPath, string TrashPath);
}
