using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Tests;

public static class DesktopSidebarSamples
{
    public static WMWorkspaceState Create(string name)
    {
        var mode=name.StartsWith("crop")?WMWorkspaceMode.Crop:name.StartsWith("multi")?WMWorkspaceMode.MultiFrame:WMWorkspaceMode.ColorGrade;
        var reference=name.Contains("reference");var many=name=="color-reference-300-400";
        var media=Enumerable.Range(0,4).Select(i=>new WMWorkspaceMedia{Id=$"media-{i}",DisplayName=i==3?"长文件名-camera-photo-image-1234.jpg":$"camera-{i}.jpg",OriginalReference="never-read.jpg",Artifact=new WMImageArtifact{Id=$"media-{i}",FilePath="never-read.jpg"}}).ToArray();
        var presets=name.Contains("empty")?Array.Empty<WMColorRecipe>():Enumerable.Range(0,many?14:3).Select(i=>new WMColorRecipe{Id=$"preset-{i}",Name=i==2?"很长的调色风格名称用于检查省略和对齐":$"风格 {i+1}",ReferenceMapping=new WMColorReferenceMappingSettings{Enabled=i==1,Strength=65}}).ToArray();
        var state=new WMWorkspaceState{Mode=mode,Media=media,CurrentMediaId="media-0"};
        return state with{ColorGradeTool=new WMColorGradeToolState(new WMColorRecipe(),presets,name.Contains("selected")||reference?"preset-1":null,new WMColorReferenceState("reference-camera-file.jpg",reference?"reference-fixture":null),false),MultiFrameTool=state.MultiFrameTool with{Draft=state.MultiFrameTool.Draft with{Roles=new Dictionary<string,WMFrameRole?>{{"media-0",WMFrameRole.Light},{"media-1",WMFrameRole.Dark}}}}};
    }
}
