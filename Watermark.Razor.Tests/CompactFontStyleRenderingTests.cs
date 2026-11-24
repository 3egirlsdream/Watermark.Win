using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Watermark.Razor.Components;
using Watermark.Razor.Components.Compatibility;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Razor.Tests;

public sealed class CompactFontStyleRenderingTests
{
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task OriginalCard_RendersRgbColorAndEmphasisWithoutInventingSizeOrRgbaInputs(bool enabled)
    {
        var style=new WMFontStyle{Enabled=enabled,FontColor="#AbCdEf80",FontSize=2.7,FontFamily="missing-old-font.ttf",IsBold=true};var before=JsonSerializer.Serialize(style);
        await using var provider=new ServiceCollection().AddLogging().BuildServiceProvider();await using var renderer=new HtmlRenderer(provider,provider.GetRequiredService<ILoggerFactory>());
        var html=await renderer.Dispatcher.InvokeAsync(async()=>(await renderer.RenderComponentAsync<CompactFontStyleEditor>(ParameterView.FromDictionary(new Dictionary<string,object?>{{"Style",style},{"Label","字段值"},{"Fonts",new[]{"first.ttf"}}}))).ToHtmlString());html=WebUtility.HtmlDecode(html);
        Assert.Contains(enabled?"单独设置":"跟随文字组件",html);Assert.Contains("字段值",html);Assert.DoesNotContain("type=\"number\"",html);Assert.DoesNotContain("mac-color-input",html);Assert.DoesNotContain("十六进制",html);
        if(enabled){Assert.Contains("<label class=\"compact-font-style__field is-color\"",html);Assert.Contains("type=\"color\"",html);Assert.Contains("value=\"#AbCdEf\"",html);Assert.Contains("#ABCDEF",html);Assert.Contains("missing-old-font",html);Assert.Contains(WmPhosphorIconPaths.Get("text-b"),html);Assert.Contains(WmPhosphorIconPaths.Get("text-italic"),html);}else Assert.DoesNotContain("type=\"color\"",html);
        Assert.Equal(before,JsonSerializer.Serialize(style));
    }

    [Theory]
    [InlineData("#ABCDEF80","#12345680")][InlineData("#ABCDEFfF","#123456fF")][InlineData(null,"#123456ff")][InlineData("ABCDEF80","#123456ff")]
    public void OriginalRgbChange_PreservesOnlyAnExistingNineCharacterAlphaAndDoesNotChangeImportedSize(string? initial,string expected)
    {
        var style=new WMFontStyle{FontColor=initial!,FontSize=2.7,Enabled=true};var component=new CompactFontStyleEditor();typeof(CompactFontStyleEditor).GetProperty("Style")!.SetValue(component,style);
        typeof(CompactFontStyleEditor).GetMethod("ChangeColor",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(component,[new ChangeEventArgs{Value="#123456"}]);
        Assert.Equal(expected,style.FontColor);Assert.Equal(2.7,style.FontSize);
    }
}
