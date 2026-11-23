using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Watermark.Razor.Components.Compatibility;
using Watermark.Razor.Components.Desktop;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Razor.Tests;

public sealed class DesktopExportDirectoryRenderingTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("C:/Synthetic/Export")]
    public async Task Inspector_PassesTheActualDirectoryToTheExportPanel(string? directory)
    {
        var services = new ServiceCollection(); services.AddLogging(); services.AddWatermarkMasaBlazor();
        services.AddSingleton<IJSRuntime, NoJs>(); services.AddSingleton<IWMHapticFeedback, NoHaptics>();
        services.AddSingleton<NavigationManager, LocalNavigation>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await renderer.RenderComponentAsync<WMDesktopModeInspector>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(WMDesktopModeInspector.ExportOpen)] = true,
                [nameof(WMDesktopModeInspector.ExportDraft)] = WMExportDraft.Default with { Destination = WMExportDestinationKind.SystemPicker, DestinationDirectory = directory }
            }));
            return rendered.ToHtmlString();
        });
        Assert.DoesNotContain("ExportDraft.DestinationDirectory", html, StringComparison.Ordinal);
        if (string.IsNullOrWhiteSpace(directory))
        {
            Assert.Contains("点击选择文件夹", System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
            Assert.DoesNotContain("class=\"wm-export-selected-directory\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("已选择文件夹", System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("class=\"wm-export-selected-directory\"", html, StringComparison.Ordinal);
            Assert.Contains(directory, html, StringComparison.Ordinal);
            Assert.Contains("已选择文件夹", System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        }
    }

    private sealed class NoHaptics : IWMHapticFeedback { public void Perform() { } }
    private sealed class LocalNavigation : NavigationManager
    {
        public LocalNavigation() { Initialize("http://localhost/", "http://localhost/"); }
        protected override void NavigateToCore(string uri, bool forceLoad) { }
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult(default(TValue)!);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken token, object?[]? args) => ValueTask.FromResult(default(TValue)!);
    }
}
