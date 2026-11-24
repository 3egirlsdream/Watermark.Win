using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Watermark.Razor.Components;
using Watermark.Razor.Components.Compatibility;
using Watermark.Razor.Workspace;
using Xunit;

namespace Watermark.Razor.Tests;

public sealed class PosterPhotoAssignmentRenderingTests
{
    [Theory]
    [InlineData(0)][InlineData(2)]
    public async Task OriginalComponent_RendersFilledAndEmptySlotsWithBundledRegularGripsAndDoesNotReadPhotos(int filled)
    {
        var services=new ServiceCollection();services.AddLogging();services.AddWatermarkMasaBlazor();services.AddSingleton<IJSRuntime,NoJs>();services.AddSingleton<IWMPhotoPicker,NoPicker>();services.AddSingleton<NavigationManager,Navigation>();
        await using var provider=services.BuildServiceProvider();await using var renderer=new HtmlRenderer(provider,provider.GetRequiredService<ILoggerFactory>());
        var sources=Enumerable.Range(0,filled).Select(i=>(IWMPhotoImportSource)new WMPhotoImportSource($"source-{i}.png",_=>throw new InvalidOperationException("Rendering must not read photos."))).ToArray();
        var html=await renderer.Dispatcher.InvokeAsync(async()=>(await renderer.RenderComponentAsync<WMPosterPhotoAssignmentDialog>(ParameterView.FromDictionary(new Dictionary<string,object?>{{nameof(WMPosterPhotoAssignmentDialog.Sources),sources},{nameof(WMPosterPhotoAssignmentDialog.SlotCount),3}}))).ToHtmlString());
        html=WebUtility.HtmlDecode(html);Assert.Equal(3,Regex.Matches(html,"<article ").Count);Assert.Equal(3-filled,Regex.Matches(html,"poster-assignment-item is-empty").Count);Assert.Equal(filled,Regex.Matches(html,"class=\"poster-assignment-actions\"").Count);Assert.Equal(3,Regex.Matches(html,"transform:rotate\\(90deg\\)").Count);
        Assert.Contains(WmPhosphorIconPaths.Get("dots-six"),html,StringComparison.Ordinal);Assert.Contains($"已选择 {filled} / 3",html,StringComparison.Ordinal);for(var i=0;i<filled;i++)Assert.Contains($"source-{i}.png",html,StringComparison.Ordinal);
    }
    private sealed class NoPicker:IWMPhotoPicker{public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker)=>throw new InvalidOperationException("Rendering must not pick photos.");}
    private sealed class Navigation:NavigationManager{public Navigation(){Initialize("http://localhost/","http://localhost/");}protected override void NavigateToCore(string uri,bool forceLoad){}}
    private sealed class NoJs:IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier,object?[]? args)=>ValueTask.FromResult(default(TValue)!);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier,CancellationToken token,object?[]? args)=>ValueTask.FromResult(default(TValue)!);
    }
}
