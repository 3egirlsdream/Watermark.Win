using Watermark.Shared.Models;
namespace Watermark.Avalonia.Tests;

public static class DesktopTemplateSidebarSamples
{
    public static WMTemplateList[] Create(string name) => name.Contains("empty") ? [] : Enumerable.Range(0,name.Contains("many")?12:4).Select(i=>
    {
        var canvas = new WMCanvas { ID=$"template-{i}", Name=i==3?"03 很长的海报模板名称用于检查省略和对齐":$"{i:00} 海报模板", LayoutSchemaVersion=2, CanvasSizing=new() { Mode=i%2==0?WMCanvasSizingMode.FollowPrimary:WMCanvasSizingMode.Fixed,ReferenceWidth=400,ReferenceHeight=300 }, ImageProperties=new() { Show=i%2==0 } };
        if(i%2==0) WMPosterAssetSlots.EnsurePrimary(canvas);
        return new WMTemplateList { ID=canvas.ID,Canvas=canvas,Src=name.Contains("missing")?"":"synthetic-preview" };
    }).ToArray();
}
