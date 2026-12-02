using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopCropInspectorTests
{
    [AvaloniaTheory]
    [InlineData("default-310-740")][InlineData("default-340-820")][InlineData("default-420-1000")]
    [InlineData("short-310-400")][InlineData("modified-340-820")][InlineData("open-340-820")]
    [InlineData("open-310-600")][InlineData("open-420-600")][InlineData("no-source-340-820")]
    public async Task CropInspector_MatchesThemedOriginalBrowserGeometryAndOutput(string name)
    {
        using var json=JsonDocument.Parse(typeof(DesktopCropInspectorTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopCropInspectorBrowserBaseline.json")!);
        var sample=json.RootElement.GetProperty("cases").EnumerateArray().Single(c=>c.GetProperty("name").GetString()==name);var parts=name.Split('-');
        var modified=name.StartsWith("modified")||name.StartsWith("open")&&!name.Contains("420");
        var settings=modified?WMCropPlanner.Normalize(new WMCropSettings{QuarterTurns=1,FlipHorizontal=true,StraightenDegrees=17.2,VisibleWidth=.6,VisibleHeight=.6,AspectPreset=WMCropAspectPreset.ThreeTwo},600,400):WMCropSettings.Identity;
        var view=new CropControls();view.Present(settings,name.StartsWith("no-source")?0:600,name.StartsWith("no-source")?0:400);
        var window=new Window{Width=int.Parse(parts[^2]),Height=int.Parse(parts[^1]),Content=view};window.Show();window.UpdateLayout();
        if(name.StartsWith("open"))view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="拉直").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(20);window.UpdateLayout();
        try
        {
            var measured=new Dictionary<string,object[]>();var failures=new List<string>();
            IEnumerable<Control> Id(string id)=>view.GetVisualDescendants().OfType<Control>().Prepend(view).Where(c=>AutomationProperties.GetAutomationId(c)==id&&c.IsEffectivelyVisible);
            void Compare(string selector,string id)
            {
                var values=Id(id).Select(c=>new Rect(c.TranslatePoint(default,view)!.Value,c.Bounds.Size)).ToArray();measured[selector]=values.Select(r=>(object)new{r.X,r.Y,r.Width,r.Height}).ToArray();var expected=sample.GetProperty("rects").GetProperty(selector).EnumerateArray().ToArray();
                if(values.Length!=expected.Length){failures.Add($"{selector}: expected {expected.Length}, actual {values.Length}");return;}
                for(var i=0;i<values.Length;i++)foreach(var(axis,value)in new[]{("x",values[i].X),("y",values[i].Y),("width",values[i].Width),("height",values[i].Height)})if(!double.IsFinite(value)||Math.Abs(value-expected[i].GetProperty(axis).GetDouble())>.6)failures.Add($"{selector}[{i}].{axis}: expected {expected[i].GetProperty(axis)}, actual {value:F3}");
            }
            foreach(var(selector,id)in new[]{(".mac-mode-inspector","crop-inspector"),(".crop-inspector-layout","crop-inspector-layout"),(".inspector-scroll","crop-inspector-scroll"),(".inspector-block","crop-inspector-block"),(".block-heading","crop-block-heading"),(".block-heading small","crop-block-kicker"),(".block-heading h3","crop-block-title"),(".count-pill","crop-count-pill"),(".crop-summary","crop-summary"),(".crop-summary > span","crop-summary-label"),(".crop-summary > strong","crop-summary-dimensions"),(".crop-summary > small","crop-summary-angles"),(".wm-crop-controls","crop-tools"),(".wm-crop-geometry","crop-geometry"),(".wm-crop-geometry button","crop-geometry-button"),(".wm-crop-geometry button svg","crop-geometry-icon"),(".wm-crop-geometry button > span","crop-geometry-label"),(".wm-crop-straighten-button output","crop-angle-output"),(".wm-crop-straighten","crop-straighten"),(".wm-crop-straighten > span","crop-straighten-label"),(".mac-inspector-slider","crop-slider-group"),(".inspector-slider-range","crop-slider-range"),(".inspector-number-field","crop-number-field"),(".inspector-number-input","crop-number-input"),(".inspector-number-unit","crop-number-unit"),(".wm-crop-aspects","crop-aspects"),(".wm-crop-aspects button","crop-aspect-button"),(".wm-crop-aspect-symbol","crop-aspect-symbol"),(".wm-crop-aspects button > span:last-child","crop-aspect-label"),(".inspector-footer","crop-footer"),(".action-stack","crop-actions"),(".primary-button","crop-apply"),(".secondary-button","crop-cancel")})Compare(selector,id);
            foreach(var(selector,id)in new[]{(".crop-summary > strong","crop-summary-dimensions"),(".crop-summary > small","crop-summary-angles"),(".wm-crop-straighten-button output","crop-angle-output")})Assert.Equal(sample.GetProperty("texts").GetProperty(selector).EnumerateArray().Select(v=>v.GetString()),Id(id).OfType<TextBlock>().Select(t=>t.Text));
            Assert.Contains("rgb(67, 24, 255)",sample.GetProperty("primaryBackground").GetString());Assert.Equal(Color.Parse("#4318FF"),Assert.IsAssignableFrom<ISolidColorBrush>(((Button)Id("crop-apply").Single()).Background).Color);
            var fonts=Id("crop-angle-output").OfType<TextBlock>().Select(t=>new{t.Text,declaredWeight=(int)t.FontWeight,runs=t.TextLayout.TextLines.SelectMany(l=>l.TextRuns).OfType<global::Avalonia.Media.TextFormatting.ShapedTextRun>().Select(r=>new{family=r.GlyphRun.GlyphTypeface.FamilyName,weight=(int)r.GlyphRun.GlyphTypeface.Weight,width=r.Size.Width,advances=r.GlyphRun.GlyphInfos.Select(g=>g.GlyphAdvance).ToArray()}).ToArray()}).ToArray();
            var output=Path.Combine(Repository(),$"artifacts/test-results/native-crop-inspector-geometry-{name}.json");File.WriteAllText(output,JsonSerializer.Serialize(new{name,measured,fonts,failures}));Assert.True(failures.Count==0,string.Join(Environment.NewLine,failures));
        }
        finally{window.Close();}
    }
    [AvaloniaFact]
    public void CropInspector_FooterRemainsUsableAfterScrollAndPresentationDoesNotChangeSettings()
    {
        var view=new CropControls();var settings=WMCropSettings.Identity;view.Present(settings,600,400);var changed=0;var applied=0;var cancelled=0;view.SettingsChanged+=value=>{settings=value;changed++;};view.ApplyRequested+=()=>applied++;view.CancelRequested+=()=>cancelled++;
        var window=new Window{Width=310,Height=400,Content=view};window.Show();window.UpdateLayout();
        Button Named(string name)=>view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)==name);
        Control Id(string id)=>view.GetVisualDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)==id);
        void Click(Button button){var p=button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;window.MouseDown(p,MouseButton.Left);window.MouseUp(p,MouseButton.Left);}
        try
        {
            Click(Named("拉直"));window.UpdateLayout();Assert.True(Id("crop-straighten").IsVisible);Assert.Equal(0,changed);
            var angle=view.GetVisualDescendants().OfType<NumericUpDown>().Single();angle.Value=17.2m;Assert.Equal(17.2,settings.StraightenDegrees);var count=changed;
            for(var i=0;i<20;i++)view.Present(settings,600,400);Assert.Equal(count,changed);
            var scroll=(ScrollViewer)Id("crop-inspector-scroll");scroll.Offset=new Vector(0,120);window.UpdateLayout();
            var input=angle.GetVisualDescendants().OfType<TextBox>().Single();input.BringIntoView();Assert.True(input.Focus());window.UpdateLayout();
            Assert.All(input.GetVisualDescendants().OfType<Border>().Where(b=>b.Name=="PART_BorderElement"),border=>Assert.Equal(new Thickness(0),border.BorderThickness));
            Assert.Equal(Color.Parse("#2878E5"),Assert.IsAssignableFrom<ISolidColorBrush>(((Border)Id("crop-number-field")).BorderBrush).Color);
            var footer=Id("crop-footer");Assert.Equal(59,footer.Bounds.Height);Assert.Equal(341,footer.TranslatePoint(default,view)!.Value.Y);
            Click(Named("应用裁切"));Click(Named("取消"));Assert.Equal(1,applied);Assert.Equal(1,cancelled);
            view.ResetPresentation();window.UpdateLayout();Assert.False(Id("crop-straighten").IsVisible);Assert.Equal(0,scroll.Offset.Y);Assert.Equal(count,changed);Assert.Equal(17.2,settings.StraightenDegrees);
            var apply=Named("应用裁切");view.IsVisible=false;apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Equal(1,applied);
        }
        finally{window.Close();}
    }
    private static string Repository(){for(var d=new DirectoryInfo(AppContext.BaseDirectory);d is not null;d=d.Parent)if(File.Exists(Path.Combine(d.FullName,"Watermark.Avalonia.slnx")))return d.FullName;throw new DirectoryNotFoundException();}
}
