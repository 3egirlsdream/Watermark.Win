using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTemplateMarketTests
{
    [AvaloniaFact]
    public async Task Market_SearchAndRefreshRetainMatchingCardsAndLatestActions()
    {
        var service = DispatchProxy.Create<IWMTemplateMarketplaceService, ReferenceMarket>();
        var fixture = (ReferenceMarket)(object)service;
        var previewLoads = 0;
        await using var view = new TemplateMarketControls(service, _ => false, () => true, (_, _) =>
        {
            previewLoads++;
            return Task.FromResult<global::Avalonia.Media.Imaging.Bitmap?>(null);
        });
        var window = new Window { Content = view, Width = 856, Height = 676 };
        view.SetDesktopViewportWidth(1040);
        window.Show();
        try
        {
            var notices = new List<(string Message, bool Error)>();
            view.Notice += (message, error) => notices.Add((message, error));
            await view.ActivateAsync(WMTemplateMarketCategory.Recommended, "");
            window.UpdateLayout();
            var first = Find(view, "market-card").First();
            var search = Assert.IsType<TextBox>(Find(view, "market-input").Single());
            search.Focus(NavigationMethod.Tab);
            search.Text = " 照片 ";
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await WaitForAsync(() => Find(view, "market-card").Count() == 3);
            Assert.Same(first, Find(view, "market-card").First());
            Assert.Equal("照片", fixture.LastQuery?.Keyword);
            Assert.True(fixture.LastQuery?.ForceRefresh);
            await WaitForAsync(() => Find(view, "market-clear").Any());
            Click(Find(view, "market-clear").OfType<Button>().Single());
            await WaitForAsync(() => Find(view, "market-card").Count() == 7);
            Assert.Empty(search.Text!);
            Assert.Empty(Find(view, "market-clear"));
            Assert.Same(search, window.FocusManager!.GetFocusedElement());
            Assert.Same(first, Find(view, "market-card").First());

            var refresh = Find(view, "market-refresh").OfType<Button>().Single();
            Click(refresh);
            await WaitForAsync(() => notices.Count > 0);
            Assert.Equal(("市场内容已刷新。", false), Assert.Single(notices));
            Assert.Same(first, Find(view, "market-card").First());
            var download = Find(first, "market-download").OfType<Button>().Single();
            download.Focus(NavigationMethod.Tab);
            view.RefreshDownloads();
            Assert.Same(download, window.FocusManager.GetFocusedElement());
            Click(download);
            await WaitForAsync(() => !download.IsEnabled);
            Assert.Same(first, Find(view, "market-card").First());
            Assert.Equal(fixture.LastSearchItems[0], fixture.Downloaded);
            Assert.Single(Find(first, "market-downloaded-badge"));
            Assert.Equal(1, previewLoads);
        }
        finally { window.Close(); }
    }

    private static IEnumerable<Control> Find(Control root, string id) => root.GetVisualDescendants().OfType<Control>()
        .Where(control => control.IsEffectivelyVisible && AutomationProperties.GetAutomationId(control) == id);

    private static void Click(Button button) => button.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    private static async Task WaitForAsync(Func<bool> predicate)
    {
        var end = DateTime.UtcNow.AddSeconds(3);
        while (!predicate() && DateTime.UtcNow < end) await Task.Delay(10);
        Assert.True(predicate());
    }

    public class ReferenceMarket : DispatchProxy
    {
        public WMTemplateMarketplaceQuery? LastQuery { get; private set; }
        public WMZipedTemplate? Downloaded { get; private set; }
        public WMZipedTemplate[] LastSearchItems { get; private set; } = [];

        protected override object Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            nameof(IWMTemplateMarketplaceService.SearchAsync) => Task.FromResult(Page((WMTemplateMarketplaceQuery)args![0]!)),
            nameof(IWMTemplateMarketplaceService.DownloadAsync) => Task.FromResult(Download((WMZipedTemplate)args![0]!)),
            _ => throw new NotSupportedException(method?.Name)
        };

        private WMTemplateMarketplacePageResult Page(WMTemplateMarketplaceQuery query)
        {
            LastQuery = query;
            if (query.Keyword == "市场动效样本")
                return new(WMTemplateMarketplaceStatus.Succeeded, [new WMZipedTemplate
                {
                    WatermarkId = "motion-fixture", Name = query.Keyword, UserDisplayName = "轻影创作者",
                    Src = "https://example.test/market-motion-stripes", Visible = true
                }]);
            var count = query.Category == WMTemplateMarketCategory.Popular ? 0 : query.Keyword.Length == 0 ? 7 : 3;
            LastSearchItems = Enumerable.Range(0, count).Select(i => new WMZipedTemplate
            {
                Name = $"照片模板 {i + 1}", WatermarkId = $"fixture-{i}", Recommend = i == 0,
                UserDisplayName = i == 0 ? "DFM Official" : "轻影创作者", DownloadTimes = 20 + i * 200,
                Src = i == 0 ? "" : "https://example.test/shared-preview.jpg", Visible = true
            }).ToArray();
            return new(WMTemplateMarketplaceStatus.Succeeded, LastSearchItems);
        }

        private WMTemplateMarketplaceResult Download(WMZipedTemplate item)
        {
            Downloaded = item;
            return new(WMTemplateMarketplaceStatus.Succeeded);
        }
    }
}
