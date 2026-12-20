#nullable enable

using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using SkiaSharp;
using Watermark.Editor;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

/// <summary>
/// Centralizes market access and publishes validated downloads through the template library.
/// </summary>
public sealed class WMTemplateMarketplaceService : IWMTemplateMarketplaceService
{
    private const long PublicationPreviewCacheBudget = 32 * 1024 * 1024;
    private static readonly ConcurrentDictionary<string, byte> ActivePublications = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> ActiveDownloads = new(StringComparer.OrdinalIgnoreCase);
    private readonly APIHelper api;
    private readonly IWMAccountService accounts;
    private readonly Func<string, string, Task<bool>> confirm;
    private readonly Func<Task> refreshAccount;
    private readonly WMLocalTemplateService localTemplates;
    private readonly WMTemplateMarketPager marketPager;
    private readonly WMTemplateStore templateStore;
    private readonly WMTemplateLibraryService templateLibrary;
    private readonly IWMMarketTemplatePublicationApi publicationApi;
    private readonly IWMTemplateRenderer publicationRenderer;
    private readonly IWMMarketTemplateDownloadApi downloadApi;
    private readonly WMArtifactCache publicationPreviews = new();

    public WMTemplateMarketplaceService(APIHelper api, WMTemplateStore templateStore,
        WMTemplateLibraryService templateLibrary, IWMAccountService accounts,
        Func<string, string, Task<bool>> confirm, Func<Task> refreshAccount)
        : this(api, templateStore, templateLibrary, accounts, confirm, refreshAccount, api, new WMTemplateRenderer(new WatermarkHelper())) { }

    public WMTemplateMarketplaceService(APIHelper api, WMTemplateStore templateStore,
        WMTemplateLibraryService templateLibrary, IWMAccountService accounts,
        Func<string, string, Task<bool>> confirm, Func<Task> refreshAccount,
        IWMMarketTemplatePublicationApi publicationApi, IWMTemplateRenderer publicationRenderer)
        : this(api, templateStore, templateLibrary, accounts, confirm, refreshAccount, publicationApi, publicationRenderer, api) { }

    public WMTemplateMarketplaceService(APIHelper api, WMTemplateStore templateStore,
        WMTemplateLibraryService templateLibrary, IWMAccountService accounts,
        Func<string, string, Task<bool>> confirm, Func<Task> refreshAccount,
        IWMMarketTemplatePublicationApi publicationApi, IWMTemplateRenderer publicationRenderer,
        IWMMarketTemplateDownloadApi downloadApi)
    {
        this.api = api; this.accounts = accounts; this.confirm = confirm; this.refreshAccount = refreshAccount;
        this.templateStore = templateStore;
        this.templateLibrary = templateLibrary;
        this.publicationApi = publicationApi;
        this.publicationRenderer = publicationRenderer;
        this.downloadApi = downloadApi;
        localTemplates = new(templateStore, templateLibrary, templateLibrary.TemplatesRoot);
        marketPager = new(new WMTemplateMarketApiPageSource(api));
    }

    public async Task<WMTemplateMarketplacePageResult> SearchAsync(
        WMTemplateMarketplaceQuery query,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var result = await marketPager.QueryAsync(query, cancellationToken).ConfigureAwait(false);
            foreach (var item in result.Items)
            {
                if (string.IsNullOrWhiteSpace(item.Src)) item.Src = Global.GetSrc(item.WatermarkId);
            }
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new WMTemplateMarketplacePageResult(
                WMTemplateMarketplaceStatus.Failed,
                [],
                ex.Message);
        }
    }

    public async Task<WMTemplateMarketplacePageResult> GetFavoritesAsync(
        CancellationToken cancellationToken = default)
    {
        var userId = Global.CurrentUser?.ID;
        if (string.IsNullOrWhiteSpace(userId))
            return new WMTemplateMarketplacePageResult(
                WMTemplateMarketplaceStatus.LoginRequired,
                [],
                "登录后可同步收藏模板。");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var response = await api.GetILike(userId).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!response.success || response.data is null)
                return new WMTemplateMarketplacePageResult(
                    WMTemplateMarketplaceStatus.Failed,
                    [],
                    response.message?.content ?? "收藏列表加载失败。");
            foreach (var item in response.data) item.Src = Global.GetSrc(item.WatermarkId);
            return new WMTemplateMarketplacePageResult(
                WMTemplateMarketplaceStatus.Succeeded,
                response.data);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new WMTemplateMarketplacePageResult(
                WMTemplateMarketplaceStatus.Failed,
                [],
                ex.Message);
        }
    }

    public async Task<WMTemplateMarketplaceResult> SetFavoriteAsync(
        WMZipedTemplate template,
        bool favorite,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(template);
        var userId = Global.CurrentUser?.ID;
        if (string.IsNullOrWhiteSpace(userId))
            return new WMTemplateMarketplaceResult(
                WMTemplateMarketplaceStatus.LoginRequired,
                "登录后可收藏并同步市场模板。");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var success = favorite
                ? await api.AddILike(userId, template.WatermarkId).ConfigureAwait(false)
                : await api.DeleteILikeAsync(userId, template.WatermarkId).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return success
                ? new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded)
                : new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Failed, "收藏状态更新失败，请检查网络后重试。");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Failed, ex.Message);
        }
    }

    public async Task<WMTemplateMarketplaceResult> SetRecommendedAsync(
        WMZipedTemplate template,
        bool recommended,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(template);
        cancellationToken.ThrowIfCancellationRequested();
        if (!accounts.State.IsAuthenticated || !AdminAccessPolicy.IsAdmin(Global.CurrentUser))
            return new WMTemplateMarketplaceResult(
                WMTemplateMarketplaceStatus.Denied,
                "当前账号没有管理市场推荐的权限。");
        if (string.IsNullOrWhiteSpace(template.WatermarkId))
            return new WMTemplateMarketplaceResult(
                WMTemplateMarketplaceStatus.Failed,
                "模板标识无效。");
        if (template.Recommend == recommended)
            return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded);

        try
        {
            var response = await api.ToggleWatermarkRecommendationAsync(template.WatermarkId)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (response?.success != true)
                return new WMTemplateMarketplaceResult(
                    WMTemplateMarketplaceStatus.Failed,
                    response?.message?.content ?? "推荐状态更新失败，请稍后重试。");

            template.Recommend = recommended;
            return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Failed, ex.Message);
        }
    }

    public async Task<WMTemplateMarketplaceResult> DownloadAsync(
        WMZipedTemplate template,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(template);
        cancellationToken.ThrowIfCancellationRequested();
        var account = accounts.State;
        var userId = account.UserId;
        var storeAccess = Global.StoreMembershipExpiry is not null && account.IsVip;
        bool CanFinishDownload() => storeAccess ? Global.HasVipAccess : IsCurrentAccount(userId!);
        if (!storeAccess && (!account.IsAuthenticated || string.IsNullOrWhiteSpace(userId)))
            return new WMTemplateMarketplaceResult(
                WMTemplateMarketplaceStatus.LoginRequired,
                "登录后才能下载市场模板。");

        var templateId = template.WatermarkId;
        if (string.IsNullOrWhiteSpace(templateId))
            return new WMTemplateMarketplaceResult(
                WMTemplateMarketplaceStatus.Failed,
                "模板标识无效。");

        if (!WMTemplateFeatureLevels.IsSupported(template.RequiredFeatureLevel))
            return new WMTemplateMarketplaceResult(
                WMTemplateMarketplaceStatus.UpgradeRequired,
                "当前版本暂不支持该模板的新视觉效果，请升级到最新版后使用。");

        if (!ActiveDownloads.TryAdd(templateId, 0))
            return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Failed, "这个模板正在下载。");

        string? staging = null;
        var installed = false;
        try
        {
            WMTemplateStore.EnsureSafeTemplateId(templateId);
            var root = Path.GetFullPath(templateLibrary.TemplatesRoot);
            var target = await templateLibrary.ResolveCurrentPackageFolderAsync(templateId, cancellationToken).ConfigureAwait(false);
            var existingFingerprint = await ReadDownloadTargetAsync(target, cancellationToken).ConfigureAwait(false);
            if (existingFingerprint is not null && !await confirm(
                    "确认覆盖", "本地已存在这个模板，是否用市场版本覆盖？").ConfigureAwait(false))
                return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Cancelled);

            cancellationToken.ThrowIfCancellationRequested();
            if (!CanFinishDownload()) return ChangedDownloadAccount();
            if (!account.IsVip)
            {
                var authorization = await downloadApi.AuthorizeMarketDownloadAsync(
                    templateId, userId!, WMTemplateFeatureLevels.Current, cancellationToken).ConfigureAwait(false);
                if (!authorization.success)
                {
                    await refreshAccount().ConfigureAwait(false);
                    return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Denied,
                        authorization.message?.content ?? "当前账号无法下载这个模板。");
                }
            }

            staging = Path.Combine(root, $".{templateId}.{Guid.NewGuid():N}.tmp");
            Directory.CreateDirectory(staging);
            var archive = Path.Combine(staging, "template.zip");
            var contents = Path.Combine(staging, "contents");
            await using (var output = new FileStream(archive, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
                await downloadApi.CopyMarketArchiveAsync(templateId, output, cancellationToken).ConfigureAwait(false);
            await Task.Run(() => ZipFile.ExtractToDirectory(archive, contents), cancellationToken).ConfigureAwait(false);
            var config = Path.Combine(contents, "config.json");
            if (!File.Exists(config))
                throw new InvalidDataException("下载的模板缺少配置文件。");
            var document = await WMTemplateDocument.LoadAsync(config, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(document.ID, templateId, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("下载的模板标识与市场记录不一致。");
            var requiredLevel = WMTemplateFeatureLevels.ResolveRequiredLevel(document);
            if (!WMTemplateFeatureLevels.IsSupported(requiredLevel))
                return new WMTemplateMarketplaceResult(
                    WMTemplateMarketplaceStatus.UpgradeRequired,
                    "当前版本暂不支持该模板的新视觉效果，请升级到最新版后使用。");
            ValidateDownloadedResourcePaths(document, contents);
            var errors = WMTemplateValidator.Validate(document, contents)
                .Where(error => error.Severity == WMValidationSeverity.Error).ToArray();
            if (errors.Length > 0) throw new WMTemplateValidationException(errors);

            if (!CanFinishDownload()) return ChangedDownloadAccount();
            if (!storeAccess && !string.Equals(userId, template.UserId, StringComparison.Ordinal))
            {
                await VerifyDownloadTargetAsync(templateId, target, existingFingerprint, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (!CanFinishDownload()) return ChangedDownloadAccount();
                var registration = await downloadApi.RegisterMarketDownloadAsync(templateId, userId!, cancellationToken).ConfigureAwait(false);
                if (!registration.success)
                    throw new IOException(registration.message?.content ?? "无法更新市场下载记录。");
            }

            // Once the directory is committed, finish indexing it even if the host is closing.
            await templateLibrary.UpdateFilesAsync(async _ =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                await VerifyDownloadTargetAsync(templateId, target, existingFingerprint, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (!CanFinishDownload()) return;
                WMTemplateStore.PublishStagedDirectory(contents, target);
                installed = true;
            }).ConfigureAwait(false);
            return installed
                ? new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded)
                : ChangedDownloadAccount();
        }
        catch (OperationCanceledException) when (!installed && cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (installed)
                return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded,
                    "模板已保存，刷新本地列表时遇到问题。");
            return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Failed, ex.Message);
        }
        finally
        {
            TryDeleteDirectory(staging);
            ActiveDownloads.TryRemove(templateId, out _);
        }
    }

    private async Task VerifyDownloadTargetAsync(string templateId, string target, string? expectedFingerprint, CancellationToken token)
    {
        var currentTarget = await templateLibrary.ResolveCurrentPackageFolderAsync(templateId, token).ConfigureAwait(false);
        if (Path.GetRelativePath(target, currentTarget) != ".")
            throw new IOException("下载期间本地模板已更改，请重新确认覆盖。");
        var currentFingerprint = await ReadDownloadTargetAsync(target, token).ConfigureAwait(false);
        if (!string.Equals(expectedFingerprint, currentFingerprint, StringComparison.Ordinal))
            throw new IOException("下载期间本地模板已更改，请重新确认覆盖。");
    }

    private static async Task<string?> ReadDownloadTargetAsync(string target, CancellationToken token)
    {
        if (File.Exists(target)) throw new IOException("模板保存位置被同名文件占用。");
        return Directory.Exists(target)
            ? await WMTemplateLibraryService.CreateFingerprintAsync(target, token).ConfigureAwait(false)
            : null;
    }

    private static void ValidateDownloadedResourcePaths(WMCanvas document, string contents)
    {
        var images = Global.EnumerateControls(document).Select(control => control switch
        {
            WMLogo logo => logo.Path,
            WMContainer container => container.Path,
            _ => null
        });
        var fonts = WMTemplateFontReferences.Enumerate(document).Select(reference => reference.Read());
        foreach (var path in images.Concat(fonts))
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) continue;
            var relative = Path.GetRelativePath(contents, path);
            if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidDataException("下载的模板包含模板包之外的资源路径。");
        }
    }

    private bool IsCurrentAccount(string userId) =>
        accounts.State is { IsAuthenticated: true } current && string.Equals(current.UserId, userId, StringComparison.Ordinal);

    private static WMTemplateMarketplaceResult ChangedDownloadAccount() =>
        new(WMTemplateMarketplaceStatus.LoginRequired, "登录账号已变更，请重新下载。");

    public Task<WMLocalTemplateResult> CreateLocalAsync(IWMPhotoImportSource source, string name, CancellationToken cancellationToken = default)
        => localTemplates.CreateLocalAsync(source, name, cancellationToken);

    public Task<WMLocalTemplateResult> CreateLocalAsync(WMNewPosterTemplateOptions options, CancellationToken cancellationToken = default)
        => localTemplates.CreateLocalAsync(options, cancellationToken);

    public Task<WMTemplateMarketplaceResult> UploadLocalAsync(
        WMTemplateUploadRequest request,
        CancellationToken cancellationToken = default) => UploadLocalAsync(request, cancellationToken, null);

    public async Task<WMTemplateMarketplaceResult> UploadLocalAsync(
        WMTemplateUploadRequest request,
        CancellationToken cancellationToken,
        string? localConfigPath)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var account = accounts.State;
        var userId = account.UserId;
        if (!account.IsAuthenticated || string.IsNullOrWhiteSpace(userId))
            return new WMTemplateMarketplaceResult(
                WMTemplateMarketplaceStatus.LoginRequired,
                "登录后才能上传模板到市场。");
        if (string.IsNullOrWhiteSpace(request.Name))
            return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Failed, "请输入模板名称。");

        string? publicationKey = null;
        string? staging = null;
        try
        {
            WMTemplateStore.EnsureSafeTemplateId(request.TemplateId);
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(templateLibrary.TemplatesRoot));
            var source = Path.GetFullPath(string.IsNullOrWhiteSpace(localConfigPath)
                ? Path.Combine(root, request.TemplateId, "config.json")
                : localConfigPath);
            var directory = Path.GetDirectoryName(source);
            if (!string.Equals(Path.GetFileName(source), "config.json", StringComparison.OrdinalIgnoreCase)
                || directory is null || Path.GetDirectoryName(directory) is not { } parent
                || Path.GetRelativePath(root, parent) != ".")
                throw new InvalidDataException("请选择模板库中的模板配置。");
            if (!ActivePublications.TryAdd(request.TemplateId, 0))
                return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Failed, "这个模板正在上传，请等待发布完成。");
            publicationKey = request.TemplateId;

            var ownership = await publicationApi.InspectPublicationAsync(request.TemplateId, userId, cancellationToken).ConfigureAwait(false);
            if (ownership.Exists && !ownership.Owned)
                return new WMTemplateMarketplaceResult(
                    WMTemplateMarketplaceStatus.Denied,
                    "该模板属于其他创作者，请另存为新模板后再上传。");
            if (ownership.Exists)
            {
                var confirmed = await confirm(
                    "确认覆盖",
                    "该模板已上传，是否用当前本地版本覆盖市场版本？").ConfigureAwait(false);
                if (confirmed != true)
                    return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Cancelled);
            }

            var document = await WMTemplateDocument.LoadAsync(source, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(document.ID, request.TemplateId, StringComparison.Ordinal))
                throw new InvalidDataException("模板配置与本地模板标识不一致。");
            document.Name = request.Name.Trim();
            document.Version = checked(Math.Max(document.Version, ownership.Version) + 1);
            ResolveInstalledFonts(document);

            staging = Directory.CreateTempSubdirectory("WatermarkMarketPublication-").FullName;
            var packageDirectory = Path.Combine(staging, document.ID);
            var previewPath = Path.Combine(staging, "preview.jpg");
            var archivePath = Path.Combine(staging, "template.zip");
            if (document.PosterManifest.Kind == WMTemplateKind.Collage)
            {
                var sourceDirectory = Path.GetDirectoryName(source)!;
                var cover = Path.Combine(sourceDirectory, WMTemplateStore.CollagePreviewFile);
                if (File.Exists(cover))
                    File.Copy(cover, previewPath);
                else
                    await WritePublicationPreviewAsync(sourceDirectory, document, previewPath, cancellationToken).ConfigureAwait(false);
                await templateStore.SavePackageAsync(document, staging).ConfigureAwait(false);
            }
            else
            {
                await templateStore.SaveAsync(document, staging).ConfigureAwait(false);
                var previewDocument = await WMTemplateDocument.LoadAsync(
                    Path.Combine(packageDirectory, "config.json"), cancellationToken).ConfigureAwait(false);
                previewDocument.Exif.TryAdd(previewDocument.ID, ExifHelper.DefaultMeta);
                await WritePublicationPreviewAsync(packageDirectory, previewDocument, previewPath, cancellationToken).ConfigureAwait(false);
            }
            await Task.Run(() => ZipFile.CreateFromDirectory(packageDirectory, archivePath), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!accounts.State.IsAuthenticated || !string.Equals(accounts.State.UserId, userId, StringComparison.Ordinal))
                return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.LoginRequired, "登录账号已变更，请重新上传。");

            var requiredFeatureLevel = WMTemplateFeatureLevels.ResolveRequiredLevel(document);
            var publication = new WMMarketTemplatePublication(document.ID, userId, document.Name, document.Version,
                (int)(document.PosterManifest.Kind switch { WMTemplateKind.Collage => Watermark.Shared.Enums.CanvasType.Split, WMTemplateKind.Watermark => Watermark.Shared.Enums.CanvasType.Normal, _ => document.CanvasType }), Math.Max(0, request.Coins), request.Description?.Trim() ?? string.Empty,
                request.Tags?.Trim() ?? string.Empty, previewPath, archivePath, requiredFeatureLevel);
            var result = await publicationApi.PublishMarketTemplateAsync(publication, cancellationToken).ConfigureAwait(false);
            if (result?.success == true)
            {
                return new WMTemplateMarketplaceResult(
                    WMTemplateMarketplaceStatus.Succeeded,
                    result.data == false ? "模板已上传，但市场缓存刷新失败。" : "模板已上传到市场。");
            }

            return new WMTemplateMarketplaceResult(
                WMTemplateMarketplaceStatus.Failed,
                result?.message?.content ?? "模板上传失败，请稍后重试。");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Failed, ex.Message);
        }
        finally
        {
            TryDeleteDirectory(staging);
            if (publicationKey is not null) ActivePublications.TryRemove(publicationKey, out _);
        }
    }

    private async Task WritePublicationPreviewAsync(string packageDirectory, WMCanvas canvas, string destination, CancellationToken token)
    {
        using var content = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        content.AppendData("market-jpeg-1080-75-v1"u8);
        foreach (var path in Directory.EnumerateFiles(packageDirectory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            content.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(packageDirectory, path)));
            await using var input = File.OpenRead(path);
            content.AppendData(await SHA256.HashDataAsync(input, token).ConfigureAwait(false));
        }
        var fingerprint = Convert.ToHexString(content.GetHashAndReset());
        var cacheRoot = Path.Combine(templateLibrary.PreviewRoot, "market-publication");
        using var lease = publicationPreviews.AcquireLease(cacheRoot, fingerprint);
        try
        {
            var cached = await publicationPreviews.TryGetAsync(cacheRoot, fingerprint, token).ConfigureAwait(false);
            if (cached is not null)
            {
                File.Copy(cached.FilePath, destination);
                return;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }

        var preview = await publicationRenderer.RenderAsync(
            new WMTemplateRenderRequest(canvas, Format: SKEncodedImageFormat.Jpeg, Quality: 75) { MaximumShortSide = 1080 },
            token).ConfigureAwait(false);
        if (preview.Length == 0) throw new InvalidDataException("模板预览结果为空。");
        await File.WriteAllBytesAsync(destination, preview, token).ConfigureAwait(false);
        var finalPath = Path.Combine(cacheRoot, fingerprint + ".jpg");
        var temporary = finalPath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(cacheRoot);
            File.Copy(destination, temporary);
            File.Move(temporary, finalPath, true);
            await publicationPreviews.CommitAsync(cacheRoot, fingerprint, finalPath, PublicationPreviewCacheBudget, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void ResolveInstalledFonts(WMCanvas document)
    {
        var fontDirectory = Global.AppPath.FontFolder;
        if (string.IsNullOrWhiteSpace(fontDirectory)) return;
        foreach (var font in WMTemplateFontReferences.Enumerate(document))
        {
            var name = font.Read();
            if (string.IsNullOrWhiteSpace(name) || name == Global.DefaultFont || Path.GetFileName(name) != name)
                continue;
            var installed = Path.Combine(fontDirectory, name);
            if (File.Exists(installed)) font.Write(installed);
        }
    }

    public async Task<WMTemplateUploadDefaults?> GetUploadDefaultsAsync(
        string templateId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(templateId)) return null;
        var user = Global.CurrentUser;
        if (user is null || string.IsNullOrWhiteSpace(user.ID)) return null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await api.GetInfoById(templateId).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var template = result?.success == true ? result.data : null;
            if (template is null || !string.Equals(template.USER_ID, user.ID, StringComparison.Ordinal)) return null;
            return new WMTemplateUploadDefaults(
                template.NAME ?? string.Empty,
                template.DESC ?? string.Empty,
                Math.Max(0, template.COINS),
                template.TAGS ?? string.Empty);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Upload remains available with the local template values when its
            // previous market metadata cannot be retrieved.
            return null;
        }
    }

    public async Task<WMLocalTemplateResult> DeleteLocalAsync(
        WMTemplateList template,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(template);
        cancellationToken.ThrowIfCancellationRequested();
        var confirmed = await confirm(
            "删除模板",
            $"确定删除“{template.Canvas?.Name ?? "这个模板"}”？可在当前页面撤销。").ConfigureAwait(false);
        if (confirmed != true)
            return new WMLocalTemplateResult(WMTemplateMarketplaceStatus.Cancelled);
        return await localTemplates.DeleteLocalAsync(template.ID, cancellationToken).ConfigureAwait(false);
    }

    public Task<WMLocalTemplateResult> UndoDeleteLocalAsync(string undoToken, CancellationToken cancellationToken = default)
        => localTemplates.UndoDeleteLocalAsync(undoToken, cancellationToken);

    private static void TryDeleteDirectory(string? path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch { }
    }

}
