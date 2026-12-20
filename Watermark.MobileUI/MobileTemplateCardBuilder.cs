using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.MobileUI;

/// <summary>Shared card projection and metadata formatting for both MobileTemplatesPage and embedded studio marketplace views.</summary>
internal static class MobileTemplateCardBuilder
{
    public static string Creator(WMZipedTemplate item) =>
        string.IsNullOrWhiteSpace(item.UserDisplayName) ? "轻影创作者" : item.UserDisplayName;

    public static string CloudName(WMZipedTemplate item) =>
        item.Name ?? item.Desc ?? "未命名模板";

    public static string Downloads(int value) =>
        value >= 10000 ? $"{value / 10000d:0.#}万" : value >= 1000 ? $"{value / 1000d:0.#}k" : value.ToString();

    public static string FeaturedRibbon(WMTemplateMarketCategory category) => category switch
    {
        WMTemplateMarketCategory.Popular => "人气精选",
        WMTemplateMarketCategory.Latest => "新作推荐",
        WMTemplateMarketCategory.Collage => "拼图精选",
        _ => "本周精选"
    };

    public static string SectionHeading(WMTemplateMarketCategory category, string? keyword) =>
        string.IsNullOrWhiteSpace(keyword)
            ? category switch
            {
                WMTemplateMarketCategory.Popular => "热门作品",
                WMTemplateMarketCategory.Latest => "最新上架",
                WMTemplateMarketCategory.Collage => "更多拼图",
                _ => "更多灵感"
            }
            : "搜索结果";

    public static MobileTemplateCardModel Local(WMTemplateList item)
    {
        var slots = WMPosterAssetSlots.OrderedPhotoSlots(item.Canvas).Count;
        var sizing = item.Canvas.CanvasSizing.Mode == WMCanvasSizingMode.FollowPrimary ? "跟随主图" : "固定画布";
        return new MobileTemplateCardModel(
            Id: item.ID,
            Title: string.IsNullOrWhiteSpace(item.Canvas.Name) ? "未命名模板" : item.Canvas.Name,
            Subtitle: $"{sizing} · {slots} 槽",
            ImageUrl: item.Src,
            IsLocal: true,
            Recommended: false,
            Downloaded: false,
            Verified: false,
            CornerTag: sizing,
            MetaRight: $"{slots} 槽",
            LocalItem: item);
    }

    public static MobileTemplateCardModel Cloud(WMZipedTemplate item, bool downloaded, bool recommended,
        bool isFeatured = false, string? featuredRibbon = null) => new(
        Id: item.WatermarkId,
        Title: CloudName(item),
        Subtitle: Creator(item),
        ImageUrl: item.Src,
        IsLocal: false,
        Recommended: recommended,
        Downloaded: downloaded,
        Verified: item.UserDisplayName == "DFM Official",
        CornerTag: !downloaded && !WMTemplateFeatureLevels.IsSupported(item.RequiredFeatureLevel) ? "需升级" : null,
        MetaRight: isFeatured || item.DownloadTimes > 0 ? Downloads(item.DownloadTimes) : null,
        IsFeatured: isFeatured,
        FeaturedRibbon: featuredRibbon,
        CloudItem: item);
}
