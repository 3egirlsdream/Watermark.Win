#nullable enable

using Masa.Blazor;
using Watermark.Shared.Models;

namespace Watermark.Razor.Workspace;

/// <summary>
/// Centralizes the market rules used by V2. Existing templates are backed up
/// until download completes so a network failure cannot destroy the local copy.
/// </summary>
public sealed class WMTemplateMarketplaceService : IWMTemplateMarketplaceService
{
    private readonly APIHelper api;
    private readonly IWMAccountService accounts;
    private readonly Func<string, string, Task<bool>> confirm;
    private readonly Func<Task> refreshAccount;
    private readonly WMLocalTemplateService localTemplates;
    private readonly WMTemplateMarketPager marketPager;

    public WMTemplateMarketplaceService(APIHelper api, IPopupService popupService, IClientInstance client,
        WMTemplateStore templateStore, WMTemplateLibraryService templateLibrary, IWMAccountService accounts)
        : this(api, templateStore, templateLibrary, accounts,
            async (title, text) => await popupService.ConfirmAsync(title, text,
                title == "删除模板" ? AlertTypes.Warning : AlertTypes.Info).ConfigureAwait(false) == true,
            client.ReLogin) { }

    public WMTemplateMarketplaceService(APIHelper api, WMTemplateStore templateStore,
        WMTemplateLibraryService templateLibrary, IWMAccountService accounts,
        Func<string, string, Task<bool>> confirm, Func<Task> refreshAccount)
    {
        this.api = api; this.accounts = accounts; this.confirm = confirm; this.refreshAccount = refreshAccount;
        localTemplates = new(templateStore, templateLibrary);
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
        var user = Global.CurrentUser;
        if (user is null || string.IsNullOrWhiteSpace(user.ID))
            return new WMTemplateMarketplaceResult(
                WMTemplateMarketplaceStatus.LoginRequired,
                "登录后才能下载市场模板。");

        var templateId = template.WatermarkId;
        if (string.IsNullOrWhiteSpace(templateId))
            return new WMTemplateMarketplaceResult(
                WMTemplateMarketplaceStatus.Failed,
                "模板标识无效。");

        var target = Path.Combine(Global.AppPath.TemplatesFolder, templateId);
        if (Directory.Exists(target))
        {
            var confirmed = await confirm(
                "确认覆盖",
                "本地已存在这个模板，是否用市场版本覆盖？").ConfigureAwait(false);
            if (confirmed != true)
                return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Cancelled);
        }

        if (!user.IsVIP)
        {
            var authorization = await api.DownloadTemplate(user.ID, templateId).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!authorization.success)
            {
                await refreshAccount().ConfigureAwait(false);
                return new WMTemplateMarketplaceResult(
                    WMTemplateMarketplaceStatus.Denied,
                    authorization.message?.content ?? "当前账号无法下载这个模板。");
            }
        }

        string? backup = null;
        try
        {
            if (Directory.Exists(target))
            {
                var backupRoot = Path.Combine(Global.AppPath.BasePath, "Cache", "market-download-backups");
                Directory.CreateDirectory(backupRoot);
                backup = Path.Combine(backupRoot, $"{templateId}-{Guid.NewGuid():N}");
                Directory.Move(target, backup);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var downloaded = await api.Download(templateId, template.UserId ?? string.Empty).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!downloaded || !Directory.Exists(target))
                throw new IOException("模板下载失败，请检查网络后重试。");

            TryDeleteDirectory(backup);
            return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Succeeded);
        }
        catch (OperationCanceledException)
        {
            RestoreBackup(target, backup);
            throw;
        }
        catch (Exception ex)
        {
            RestoreBackup(target, backup);
            return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Failed, ex.Message);
        }
    }

    public Task<WMLocalTemplateResult> CreateLocalAsync(IWMPhotoImportSource source, string name, CancellationToken cancellationToken = default)
        => localTemplates.CreateLocalAsync(source, name, cancellationToken);

    public Task<WMLocalTemplateResult> CreateLocalAsync(WMNewPosterTemplateOptions options, CancellationToken cancellationToken = default)
        => localTemplates.CreateLocalAsync(options, cancellationToken);

    public async Task<WMTemplateMarketplaceResult> UploadLocalAsync(
        WMTemplateUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var user = Global.CurrentUser;
        if (user is null || string.IsNullOrWhiteSpace(user.ID))
            return new WMTemplateMarketplaceResult(
                WMTemplateMarketplaceStatus.LoginRequired,
                "登录后才能上传模板到市场。");
        if (string.IsNullOrWhiteSpace(request.TemplateId))
            return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Failed, "模板标识无效。");
        if (string.IsNullOrWhiteSpace(request.Name))
            return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Failed, "请输入模板名称。");

        try
        {
            var ownership = await api.TemplateIsExsist(request.TemplateId, user.ID).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (ownership.Item1 && !ownership.Item2)
                return new WMTemplateMarketplaceResult(
                    WMTemplateMarketplaceStatus.Denied,
                    "该模板属于其他创作者，请另存为新模板后再上传。");
            if (ownership.Item1)
            {
                var confirmed = await confirm(
                    "确认覆盖",
                    "该模板已上传，是否用当前本地版本覆盖市场版本？").ConfigureAwait(false);
                if (confirmed != true)
                    return new WMTemplateMarketplaceResult(WMTemplateMarketplaceStatus.Cancelled);
            }

            var result = await api.UploadWatermark(
                request.TemplateId,
                request.Name.Trim(),
                Math.Max(0, request.Coins),
                request.Description?.Trim() ?? string.Empty,
                request.Tags?.Trim() ?? string.Empty).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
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
            TryDeleteFile(Path.Combine(Global.AppPath.TemplatesFolder, $"{request.TemplateId}.zip"));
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

    private static void RestoreBackup(string target, string? backup)
    {
        try
        {
            if (Directory.Exists(target)) Directory.Delete(target, true);
            if (!string.IsNullOrWhiteSpace(backup) && Directory.Exists(backup))
                Directory.Move(backup, target);
        }
        catch
        {
            // Preserve the backup for manual recovery if the atomic rename fails.
        }
    }

    private static void TryDeleteDirectory(string? path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch { }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

}
