#nullable enable
using System;
using System.Collections.Generic;

namespace Watermark.Web.Models.Admin;

public sealed class PagedResult<T>
{
    public List<T> Items { get; set; } = new();
    public int Total { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public int TotalPages => PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling((double)Total / PageSize));
}

public sealed class AdminIdentityDto
{
    public string UserId { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
}

public sealed class AdminLoginResponse
{
    public AdminIdentityDto Admin { get; set; } = new();
    public string Token { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
}

public sealed class AdminAuditLogDto
{
    public string Id { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string AdminUserId { get; set; } = string.Empty;
    public string AdminUsername { get; set; } = string.Empty;
    public string Module { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? TargetId { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
    public string? IpAddress { get; set; }
}

// --- Analytics ---
public sealed class DashboardRangeDto
{
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public DateTime GeneratedAt { get; set; }
}

public sealed class DashboardSummaryDto
{
    public int TotalUsers { get; set; }
    public int NewUsers { get; set; }
    public int ActiveVipUsers { get; set; }
    public int Visits { get; set; }
    public int TotalTemplates { get; set; }
    public int NewTemplates { get; set; }
    public long TotalDownloads { get; set; }
    public int TotalLikes { get; set; }
    public int ActiveSubscriptions { get; set; }
    public int NewSubscriptions { get; set; }
    public int PaidOrders { get; set; }
    public decimal PaidRevenue { get; set; }
}

public sealed class DashboardCountItemDto
{
    public string Name { get; set; } = string.Empty;
    public int Count { get; set; }
}

public sealed class DashboardOrderPlanDto
{
    public string Name { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal Revenue { get; set; }
}

public sealed class DashboardTopTemplateDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string CanvasType { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public int Downloads { get; set; }
    public int Likes { get; set; }
}

public sealed class AdminAppleSummaryDto
{
    public int ActiveProductionSubscriptions { get; set; }
    public int NewProductionSubscriptions { get; set; }
    public int SandboxSubscriptions { get; set; }
    public int TotalSubscriptions { get; set; }
}

public sealed class AdminPluginSummaryDto
{
    public int TotalPlugins { get; set; }
    public int ListedPlugins { get; set; }
    public int BlockedPlugins { get; set; }
    public int TotalVersions { get; set; }
    public int TotalPublishers { get; set; }
    public int VerifiedPublishers { get; set; }
    public int BlockedPublishers { get; set; }
}

public sealed class AdminRvcSummaryDto
{
    public int TotalUsers { get; set; }
    public int NewUsers { get; set; }
    public int ActiveMembers { get; set; }
    public int PaidOrders { get; set; }
    public decimal PaidRevenue { get; set; }
    public int TotalModels { get; set; }
    public int PublishedModels { get; set; }
    public int PendingJobs { get; set; }
    public int FailedJobs { get; set; }
}

public sealed class AdminCrossProductTotalsDto
{
    public int TotalAccounts { get; set; }
    public int NewAccounts { get; set; }
    public int ActivePaidUsers { get; set; }
    public int TotalPaidOrders { get; set; }
    public decimal TotalPaidRevenue { get; set; }
}

public sealed class AdminDailyTrendPointDto
{
    public DateTime Date { get; set; }
    public int WatermarkSignUps { get; set; }
    public int RvcSignUps { get; set; }
    public int Visits { get; set; }
    public int NewTemplates { get; set; }
    public int WatermarkPaidOrders { get; set; }
    public decimal WatermarkPaidRevenue { get; set; }
    public int RvcPaidOrders { get; set; }
    public decimal RvcPaidRevenue { get; set; }
    public int AppleNewSubscriptions { get; set; }
    public decimal TotalRevenue { get; set; }
}

public sealed class AdminOverviewDto
{
    public DashboardRangeDto Range { get; set; } = new();
    public DashboardSummaryDto Watermark { get; set; } = new();
    public AdminAppleSummaryDto Apple { get; set; } = new();
    public AdminPluginSummaryDto Plugins { get; set; } = new();
    public AdminRvcSummaryDto Rvc { get; set; } = new();
    public AdminCrossProductTotalsDto Totals { get; set; } = new();
    public List<AdminDailyTrendPointDto> DailySeries { get; set; } = new();
    public List<DashboardCountItemDto> VisitPlatforms { get; set; } = new();
    public List<DashboardCountItemDto> VisitPages { get; set; } = new();
    public List<DashboardCountItemDto> TemplateStates { get; set; } = new();
    public List<DashboardCountItemDto> TemplateCanvasTypes { get; set; } = new();
    public List<DashboardCountItemDto> OrderStatuses { get; set; } = new();
    public List<DashboardOrderPlanDto> OrderPlans { get; set; } = new();
    public List<DashboardOrderPlanDto> RvcOrderPlans { get; set; } = new();
    public List<DashboardTopTemplateDto> TopTemplates { get; set; } = new();
}

public sealed class AdminRevenueAnalyticsDto
{
    public DashboardRangeDto Range { get; set; } = new();
    public decimal TotalRevenue { get; set; }
    public decimal WatermarkRevenue { get; set; }
    public decimal RvcRevenue { get; set; }
    public int WatermarkTotalOrders { get; set; }
    public int WatermarkPaidOrders { get; set; }
    public decimal WatermarkConversionRate { get; set; }
    public decimal WatermarkArpu { get; set; }
    public int WatermarkRepeatBuyers { get; set; }
    public int RvcTotalOrders { get; set; }
    public int RvcPaidOrders { get; set; }
    public decimal RvcConversionRate { get; set; }
    public decimal RvcArpu { get; set; }
    public int RvcRepeatBuyers { get; set; }
    public int AppleNewProductionSubscriptions { get; set; }
    public List<DashboardOrderPlanDto> WatermarkPlans { get; set; } = new();
    public List<DashboardOrderPlanDto> RvcPlans { get; set; } = new();
    public List<AdminDailyRevenuePointDto> DailySeries { get; set; } = new();
}

public sealed class AdminDailyRevenuePointDto
{
    public DateTime Date { get; set; }
    public decimal WatermarkRevenue { get; set; }
    public int WatermarkOrders { get; set; }
    public decimal RvcRevenue { get; set; }
    public int RvcOrders { get; set; }
    public int AppleSubscriptions { get; set; }
}

public sealed class AdminUserAnalyticsDto
{
    public DashboardRangeDto Range { get; set; } = new();
    public int TotalUsers { get; set; }
    public int ActiveUsers7d { get; set; }
    public int ActiveUsers30d { get; set; }
    public int ActiveVipUsers { get; set; }
    public decimal VipPenetrationRate { get; set; }
    public int ExpiringVip7d { get; set; }
    public int ExpiringVip30d { get; set; }
    public int ExpiredVipUsers { get; set; }
    public int SubscriberDevices { get; set; }
    public int RvcTotalUsers { get; set; }
    public int RvcActiveUsers30d { get; set; }
    public int RvcActiveMembers { get; set; }
    public List<DashboardCountItemDto> CoinBuckets { get; set; } = new();
    public List<DashboardCountItemDto> LoginFrequencyBuckets { get; set; } = new();
    public List<AdminExpiringVipItemDto> UpcomingExpiringVips { get; set; } = new();
}

public sealed class AdminExpiringVipItemDto
{
    public string UserId { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public DateTime ExpireDate { get; set; }
    public int LoginTimes { get; set; }
}

// --- Domain DTOs ---
public sealed class AdminUserItemDto
{
    public string Id { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public int Coins { get; set; }
    public DateTime? ExpireDate { get; set; }
    public bool IsVipActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastLoginDate { get; set; }
    public int LoginTimes { get; set; }
}

public sealed class AdminUserDetailDto
{
    public AdminUserItemDto User { get; set; } = new();
    public int TemplateCount { get; set; }
    public int PurchasedTemplateCount { get; set; }
    public int LikeCount { get; set; }
    public int FollowingCount { get; set; }
    public int FollowerCount { get; set; }
    public int CloudStorageCount { get; set; }
    public bool IsPluginPublisher { get; set; }
    public bool PluginPublisherVerified { get; set; }
    public bool PluginPublisherBlocked { get; set; }
    public List<AdminBillItemDto> RecentBills { get; set; } = new();
    public List<AdminAppleSubscriptionItemDto> AppleSubscriptions { get; set; } = new();
}

public sealed class AdminBillItemDto
{
    public string Id { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string OutTradeNo { get; set; } = string.Empty;
    public string TradeNo { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string TradeName { get; set; } = string.Empty;
    public string TotalAmount { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Msg { get; set; } = string.Empty;
    public bool IsPaid { get; set; }
    public bool IsTest { get; set; }
}

public sealed class AdminBillsPageDto
{
    public PagedResult<AdminBillItemDto> Page { get; set; } = new();
    public int PaidCount { get; set; }
    public decimal PaidRevenue { get; set; }
}

public sealed class AdminAppleSubscriptionItemDto
{
    public string Environment { get; set; } = string.Empty;
    public string BundleId { get; set; } = string.Empty;
    public string OriginalId { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string TransactionId { get; set; } = string.Empty;
    public DateTime PurchasedUtc { get; set; }
    public DateTime SignedUtc { get; set; }
    public DateTime? ExpiresUtc { get; set; }
    public bool IsActive { get; set; }
}

public sealed class AdminTemplateItemDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Desc { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public int Recommend { get; set; }
    public int Coins { get; set; }
    public int CanvasType { get; set; }
    public int Version { get; set; }
    public string Tags { get; set; } = string.Empty;
    public int DownloadTimes { get; set; }
    public int Likes { get; set; }
    public string PreviewUrl { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public sealed class AdminVisitItemDto
{
    public string Id { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public string PageName { get; set; } = string.Empty;
    public string Platform { get; set; } = string.Empty;
    public int Count { get; set; }
}

public sealed class AdminLogItemDto
{
    public string Id { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string Device { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

public sealed class AdminClientVersionDto
{
    public string Id { get; set; } = string.Empty;
    public string Client { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Memo { get; set; } = string.Empty;
    public DateTime DateTime { get; set; }
}

public sealed class AdminClientPlatformSummaryDto
{
    public string Client { get; set; } = string.Empty;
    public int Count { get; set; }
    public string LatestVersion { get; set; } = string.Empty;
    public DateTime LatestDateTime { get; set; }
}

public sealed class AdminArticleItemDto
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string UserCreated { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }
    public string? ContentPreview { get; set; }
}

public sealed class AdminArticleDetailDto
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string ImgCode { get; set; } = string.Empty;
    public string LastEssay { get; set; } = string.Empty;
    public string NextEssay { get; set; } = string.Empty;
    public string UserCreated { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }
}

public sealed class AdminFontDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string UrlB { get; set; } = string.Empty;
}

public sealed class AdminCloudStorageItemDto
{
    public string Id { get; set; } = string.Empty;
    public string User { get; set; } = string.Empty;
    public DateTime DateTime { get; set; }
    public int ContentLength { get; set; }
    public string ContentPreview { get; set; } = string.Empty;
}

public sealed class AdminPluginItemDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string OwnerId { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public bool Listed { get; set; }
    public bool Blocked { get; set; }
    public int VersionCount { get; set; }
    public string LatestVersion { get; set; } = string.Empty;
    public DateTime? LastPublishedAt { get; set; }
}

public sealed class AdminPluginDetailDto
{
    public AdminPluginItemDto Plugin { get; set; } = new();
    public List<AdminPluginVersionDto> Versions { get; set; } = new();
    public List<AdminPluginUploadDto> RecentUploads { get; set; } = new();
}

public sealed class AdminPluginVersionDto
{
    public string Id { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public int ApiVersion { get; set; }
    public string Platform { get; set; } = string.Empty;
    public string Architecture { get; set; } = string.Empty;
    public long Size { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public DateTime PublishedAt { get; set; }
}

public sealed class AdminPluginUploadDto
{
    public string Id { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string ObjectKey { get; set; } = string.Empty;
    public long Size { get; set; }
    public DateTime ExpiresAt { get; set; }
    public bool Completed { get; set; }
}

public sealed class AdminPluginPublisherDto
{
    public string UserId { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool Verified { get; set; }
    public bool Blocked { get; set; }
    public int PluginCount { get; set; }
    public int ActiveSessions { get; set; }
}

public sealed class AdminRvcUserItemDto
{
    public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string UserType { get; set; } = string.Empty;
    public string MembershipType { get; set; } = string.Empty;
    public DateTime? MembershipExpireDate { get; set; }
    public bool IsMemberActive { get; set; }
    public bool IsStoreAdmin { get; set; }
    public string State { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? LastLoginDate { get; set; }
    public int LoginTimes { get; set; }
}

public sealed class AdminRvcBillItemDto
{
    public string Id { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string OutTradeNo { get; set; } = string.Empty;
    public string AlipayTradeNo { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string UserEmail { get; set; } = string.Empty;
    public string PlanCode { get; set; } = string.Empty;
    public string MembershipType { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

public sealed class AdminRvcBillsPageDto
{
    public PagedResult<AdminRvcBillItemDto> Page { get; set; } = new();
    public int PaidCount { get; set; }
    public decimal PaidRevenue { get; set; }
}

public sealed class AdminRvcModelItemDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Access { get; set; } = string.Empty;
    public string BuiltinFile { get; set; } = string.Empty;
    public string CurrentRevision { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public int SampleRate { get; set; }
    public bool SupportsPitch { get; set; }
    public string Recommended { get; set; } = "{}";
    public string Tags { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public string CoverUrl { get; set; } = string.Empty;
    public string PreviewUrl { get; set; } = string.Empty;
    public string PackageUrl { get; set; } = string.Empty;
    public long DownloadCount { get; set; }
    public long LikeCount { get; set; }
    public string StorageProvider { get; set; } = string.Empty;
    public long RevisionSize { get; set; }
    public int RevisionCount { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class AdminRvcRevisionItemDto
{
    public string Id { get; set; } = string.Empty;
    public string ModelId { get; set; } = string.Empty;
    public long Size { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public string CoverName { get; set; } = string.Empty;
    public string PreviewName { get; set; } = string.Empty;
    public string StorageProvider { get; set; } = string.Empty;
    public string PackageUrl { get; set; } = string.Empty;
    public string CoverUrl { get; set; } = string.Empty;
    public string PreviewUrl { get; set; } = string.Empty;
    public long ModelSize { get; set; }
    public long IndexSize { get; set; }
    public string State { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public sealed class AdminRvcJobItemDto
{
    public string Id { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string ModelId { get; set; } = string.Empty;
    public string Revision { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public sealed class AdminRvcUploadTicketDto
{
    public string Key { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public string UploadUrl { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
}

public sealed class AdminRvcUploadTokensResponse
{
    public string ModelId { get; set; } = string.Empty;
    public string Revision { get; set; } = string.Empty;
    public string UploadUrl { get; set; } = string.Empty;
    public string CdnBaseUrl { get; set; } = string.Empty;
    public AdminRvcUploadTicketDto? Package { get; set; }
    public AdminRvcUploadTicketDto? Cover { get; set; }
    public AdminRvcUploadTicketDto? Preview { get; set; }
}

public sealed class AdminRvcSelectedFilesDto
{
    public bool HasModel { get; set; }
    public string ModelName { get; set; } = string.Empty;
    public long ModelSize { get; set; }
    public string ModelExt { get; set; } = string.Empty;
    public bool HasIndex { get; set; }
    public string IndexName { get; set; } = string.Empty;
    public long IndexSize { get; set; }
    public string IndexExt { get; set; } = string.Empty;
    public string DetectedVersion { get; set; } = string.Empty;
    public long EstimatedPackageSize { get; set; }
    public bool HasCover { get; set; }
    public string CoverName { get; set; } = string.Empty;
    public long CoverSize { get; set; }
    public string CoverExt { get; set; } = string.Empty;
    public string CoverPreviewUrl { get; set; } = string.Empty;
    public bool HasPreview { get; set; }
    public string PreviewName { get; set; } = string.Empty;
    public long PreviewSize { get; set; }
    public string PreviewExt { get; set; } = string.Empty;
    public string AudioPreviewUrl { get; set; } = string.Empty;
}

public sealed class AdminRvcUploadResultDto
{
    public string PackageUrl { get; set; } = string.Empty;
    public long PackageSize { get; set; }
    public string PackageSha256 { get; set; } = string.Empty;
    public long ModelSize { get; set; }
    public long IndexSize { get; set; }
    public string ContentKeyBase64 { get; set; } = string.Empty;
    public string CoverUrl { get; set; } = string.Empty;
    public string CoverName { get; set; } = string.Empty;
    public string PreviewUrl { get; set; } = string.Empty;
    public string PreviewName { get; set; } = string.Empty;
}
