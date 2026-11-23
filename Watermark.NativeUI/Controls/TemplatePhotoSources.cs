using Watermark.Shared.Models;

namespace Watermark.Avalonia.Controls;

/// <summary>The original inspector's EXIF sources: photo slots plus an enabled primary image.</summary>
public static class TemplatePhotoSources
{
    public static IReadOnlyDictionary<string,string> Build(WMCanvas canvas)
    {
        var sources=Global.EnumerateControls(canvas)
            .Where(node=>WMPosterAssetSlots.Find(canvas,node)?.Purpose==WMPosterAssetPurpose.Photo)
            .GroupBy(node=>node.ID)
            .ToDictionary(group=>group.Key,group=>Name(group.First()),StringComparer.Ordinal);
        if(canvas.HasPrimaryImage)sources[canvas.ID]=canvas.Name??"";
        return sources;
    }
    private static string Name(IWMControl node)=>string.IsNullOrWhiteSpace(node.Name)?node switch{WMContainer=>"容器",WMLogo=>"图标",_=>"图层"}:node.Name;
}
