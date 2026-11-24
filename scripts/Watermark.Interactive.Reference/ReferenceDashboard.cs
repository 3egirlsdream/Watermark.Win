using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace InteractiveReference;

internal sealed class ReferenceDashboard(NavigationManager navigation) : IWMAdminDashboardService
{
    private string State => QueryHelpers.ParseQuery(new Uri(navigation.Uri).Query)["state"].ToString();
    public bool IsAuthorized => State != "denied";
    public string? LastError => "合成样本暂时不可用";

    public async Task<DashboardOverview?> LoadAsync(DateTime startDate, DateTime endDate, bool forceRefresh = false, CancellationToken token = default)
    {
        if (State == "loading" || forceRefresh) await Task.Delay(TimeSpan.FromSeconds(4), token);
        if (State == "error" && !forceRefresh) return null;
        return new DashboardOverview
        {
            Range = new() { StartDate = startDate, EndDate = endDate, GeneratedAt = endDate.AddHours(10) },
            Summary = new() { TotalUsers = 1234, NewUsers = 55, ActiveVipUsers = 100, Visits = 3540, TotalTemplates = 280, NewTemplates = 18,
                TotalDownloads = 13250, TotalLikes = 702, ActiveSubscriptions = 82, NewSubscriptions = 9, PaidOrders = 12, PaidRevenue = 135.5m },
            DailySeries =
            [
                new() { Date = endDate.AddDays(-1), Visits = 100, SignUps = 3, NewTemplates = 2, PaidOrders = 1, PaidRevenue = 35.5m },
                new() { Date = endDate, Visits = 200, SignUps = 5, NewTemplates = 3, PaidOrders = 2, PaidRevenue = 100 }
            ],
            VisitPlatforms = [new() { Name = "Windows", Count = 75 }, new() { Name = "Mac", Count = 25 }],
            VisitPages = [new() { Name = "工作台", Count = 400 }, new() { Name = "模板市场", Count = 200 }],
            TemplateStates = [new() { Name = "已上架", Count = 200 }, new() { Name = "草稿", Count = 80 }],
            TemplateCanvasTypes = [new() { Name = "normal", Count = 180 }, new() { Name = "split", Count = 100 }],
            OrderStatuses = [new() { Name = "PAID", Count = 12 }],
            OrderPlans = [new() { Name = "年度会员", Count = 2, Revenue = 135.5m }],
            TopTemplates = [new() { Name = "参考模板", Author = "作者甲", State = "已上架", CanvasType = "normal",
                CreatedAt = new(2024, 12, 12), Downloads = 1000, Likes = 23 }]
        };
    }
}
