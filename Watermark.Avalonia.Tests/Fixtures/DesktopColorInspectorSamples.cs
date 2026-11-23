using Watermark.Razor.Workspace;
using Watermark.Shared.Models;

namespace Watermark.Avalonia.Tests;

// Shared input data only. The browser reference still renders the original Razor.
public static class DesktopColorInspectorSamples
{
    public static readonly string[] Names=["basic-310-740","basic-340-820","basic-420-1000","closed-340-600","curves-310-740","red-340-820","green-340-820","blue-420-1000","hsl-310-740","hslblue-340-820","reference-310-740","reference-340-820","auto-340-820","noimage-340-820","disabled-340-820","modified-310-740","scrolled-310-400","short-340-400"];
    public static string Section(string name)=>name.StartsWith("closed")?"":name.StartsWith("curves")||name.StartsWith("red")||name.StartsWith("green")||name.StartsWith("blue")?"Curves":name.StartsWith("hsl")?"Hsl":"Basic";
    public static string Channel(string name)=>name.StartsWith("red")?"Red":name.StartsWith("green")?"Green":name.StartsWith("blue")?"Blue":"Rgb";
    public static bool Reference(string name)=>name.StartsWith("reference")||name.StartsWith("auto")||name.StartsWith("noimage");
    public static bool Image(string name)=>Reference(name)&&!name.StartsWith("noimage");
    public static WMWorkspaceState Create(string name)
    {
        var recipe=new WMColorRecipe{Name=Reference(name)?"参考相机风格":"桌面调整"};
        if(Reference(name)){recipe.ReferenceProfile=new(){SourceName="reference-camera-file.jpg"};recipe.ReferenceMapping.IsConfigured=true;recipe.ReferenceMapping.Enabled=true;recipe.ReferenceMapping.Strength=65;recipe.ReferenceMapping.PreserveLuminance=true;}
        if(name.StartsWith("auto"))recipe.GeneratedBaseGrade=new(){Exposure=1.25f,Contrast=18,Temperature=-12};
        if(name.StartsWith("modified")){recipe.Grade.Exposure=-1.25f;recipe.Grade.Contrast=35;recipe.Grade.Saturation=-20;}
        if(name.StartsWith("hslblue")){recipe.Grade.Hsl[WMHslBand.Blue].Hue=-25;recipe.Grade.Hsl[WMHslBand.Blue].Saturation=10;}
        recipe.Normalize();
        return new WMWorkspaceState{Mode=WMWorkspaceMode.ColorGrade,ApplyScope=WMApplyScope.Current,CurrentMediaId="media-0",ColorGradeTool=new(recipe,Enumerable.Range(0,3).Select(i=>new WMColorRecipe{Id=$"preset-{i}",Name=$"风格 {i+1}"}).ToArray(),null,new("reference-camera-file.jpg",Image(name)?"reference-fixture":null),false)};
    }
}
