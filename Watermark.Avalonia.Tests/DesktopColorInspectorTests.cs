using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;
public sealed class DesktopColorInspectorTests
{
    [AvaloniaTheory]
    [InlineData("basic-310-740")][InlineData("basic-340-820")][InlineData("basic-420-1000")][InlineData("closed-340-600")][InlineData("curves-310-740")][InlineData("red-340-820")][InlineData("green-340-820")][InlineData("blue-420-1000")]
    [InlineData("hsl-310-740")][InlineData("hslblue-340-820")][InlineData("reference-310-740")][InlineData("reference-340-820")][InlineData("auto-340-820")][InlineData("noimage-340-820")][InlineData("disabled-340-820")][InlineData("modified-310-740")][InlineData("scrolled-310-400")][InlineData("short-340-400")]
    public void ColorInspector_MatchesOriginalBrowserGeometry(string name)
    {
        using var json=JsonDocument.Parse(typeof(DesktopColorInspectorTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopColorInspectorBrowserBaseline.json")!);var sample=json.RootElement.GetProperty("cases").EnumerateArray().Single(c=>c.GetProperty("name").GetString()==name);
        using var bitmap=Picture();var view=new ColorGradeControls();view.Present(DesktopColorInspectorSamples.Create(name),!name.StartsWith("disabled"),DesktopColorInspectorSamples.Image(name)?bitmap:null);var parts=name.Split('-');var window=new Window{Content=view,Width=int.Parse(parts[^2]),Height=int.Parse(parts[^1])};window.Show();window.UpdateLayout();
        try
        {
            void Click(string label)=>view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)==label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var section=DesktopColorInspectorSamples.Section(name);if(section!="Basic"){Click(section==""?"基础调色":section=="Curves"?"色调曲线":"分色调整");window.UpdateLayout();}
            var channel=DesktopColorInspectorSamples.Channel(name);if(channel!="Rgb"){Click(channel[0]+" 曲线");window.UpdateLayout();}if(name.StartsWith("hslblue")){Click("蓝色 HSL");window.UpdateLayout();}
            if(name.StartsWith("scrolled")){view.GetVisualDescendants().OfType<ScrollViewer>().Single(s=>AutomationProperties.GetAutomationId(s)=="color-scroll").ScrollToEnd();window.UpdateLayout();}
            var all=view.GetVisualDescendants().OfType<Control>().Prepend(view).Where(c=>c.IsEffectivelyVisible).ToArray();IEnumerable<Control> Id(string id)=>all.Where(c=>AutomationProperties.GetAutomationId(c)==id);
            var mappings=new Dictionary<string,IEnumerable<Control>>{[".inspector-block"]=all.Where(c=>c.Classes.Contains("color-block")),[".control-card"]=all.Where(c=>c.Classes.Contains("color-card")),[".check-row"]=all.OfType<CheckBox>().Where(c=>c.Classes.Contains("color-check")),[".check-row input"]=all.OfType<CheckBox>().Where(c=>c.Classes.Contains("color-check")).SelectMany(c=>c.GetVisualDescendants().OfType<Border>().Where(b=>b.Name=="Box"))};
            foreach(var(selector,id)in new[]{(".mac-mode-inspector","color-inspector"),(".color-inspector-layout","color-layout"),(".color-inspector-scroll","color-scroll"),(".block-heading","color-reference-heading"),(".block-heading small","color-reference-kicker"),(".block-heading h3","color-reference-title"),(".reference-placeholder-card","color-placeholder"),(".metric-grid","color-metrics"),(".metric-grid > div","color-metric"),(".metric-grid strong","color-metric-value"),(".metric-grid span","color-metric-label"),(".reference-preview","color-reference-preview"),(".reference-preview img","color-reference-image"),(".reference-preview span","color-reference-name"),(".reference-actions","color-reference-actions"),(".reference-actions .m-btn","color-reference-action"),(".adjustment-section-toggle","color-section-toggle"),(".adjustment-section-toggle > span:first-child","color-section-caption"),(".adjustment-section-toggle small","color-section-kicker"),(".adjustment-section-toggle strong","color-section-title"),(".section-summary","color-section-summary"),(".section-chevron","color-section-chevron"),(".adjustment-section-panel","color-section-panel"),(".hint-line","color-hint"),(".mac-slider","color-slider"),(".mac-slider-heading","color-slider-heading"),(".mac-slider-label","color-slider-label"),(".mac-slider-baseline","color-slider-baseline"),(".mac-slider-value","color-slider-output"),(".mac-slider-control","color-slider-track"),(".curve-channel-tabs","color-channel-tabs"),(".curve-channel-tabs button","color-channel"),(".wm-mobile-master-curve","color-curve-frame"),(".wm-mobile-master-curve header","color-curve-heading"),(".wm-mobile-master-curve header strong","color-curve-title"),(".wm-mobile-master-curve header small","color-curve-description"),(".wm-mobile-master-curve header button","color-curve-reset"),(".wm-curve-graph","color-curve-graph"),(".wm-curve-graph svg","color-curve-graph"),(".hsl-band-field","color-band-field"),(".hsl-band-field > span","color-band-label"),(".hsl-band-buttons","color-bands"),(".hsl-band-buttons button","color-band"),(".hsl-band-swatch","color-band-swatch"),(".inspector-footer","color-footer"),(".action-stack","color-actions"),(".primary-button","color-apply"),(".save-recipe-button","color-save"),(".secondary-button","color-reset")})mappings[selector]=Id(id);
            var measured=new Dictionary<string,object[]>();var failures=new List<string>();
            foreach(var(selector,id)in new[]{(".primary-button","color-apply"),(".save-recipe-button","color-save"),(".secondary-button","color-reset"),(".section-summary","color-section-summary")})Assert.Equal(sample.GetProperty("texts").GetProperty(selector).EnumerateArray().Select(t=>t.GetString()),Id(id).Select(c=>c is TextBlock t?t.Text:((TextBlock)((Button)c).Content!).Text));
            var displayed=Id("color-slider-output").Cast<Border>().Select(b=>{var number=b.GetVisualDescendants().OfType<NumericUpDown>().Single();var edit=number.GetVisualDescendants().OfType<TextBox>().Single();Assert.Equal(global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,ScrollViewer.GetVerticalScrollBarVisibility(edit));Assert.Equal(global::Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,ScrollViewer.GetHorizontalScrollBarVisibility(edit));Assert.DoesNotContain(edit.GetVisualDescendants().OfType<global::Avalonia.Controls.Primitives.ScrollBar>(),bar=>bar.IsVisible);var presenter=edit.GetVisualDescendants().OfType<global::Avalonia.Controls.Presenters.TextPresenter>().Single();Assert.True(presenter.TextLayout.WidthIncludingTrailingWhitespace<=presenter.Bounds.Width+.01,$"{name} {AutomationProperties.GetName(number)}: text={edit.Text}; Number classes={string.Join(",",number.Classes)}; TextBox border={edit.BorderThickness}, margin={edit.Margin}, padding={edit.Padding}, height={edit.Height}, line={edit.LineHeight}, classes={string.Join(",",edit.Classes)}; presenter={presenter.Bounds}, textwidth={presenter.TextLayout.WidthIncludingTrailingWhitespace}");Assert.Equal(14.85,presenter.TextLayout.Height,2);var unit=((Grid)b.Child!).Children.OfType<TextBlock>().Single();return edit.Text+unit.Text;}).ToArray();Assert.Equal(sample.GetProperty("texts").GetProperty(".mac-slider-value").EnumerateArray().Select(t=>t.GetString()),displayed);
            foreach(var(selector,controls)in mappings)
            {
                var actual=controls.Select(c=>new Rect(c.TranslatePoint(default,view)!.Value,c.Bounds.Size)).ToArray();measured[selector]=actual.Select(r=>(object)new{r.X,r.Y,r.Width,r.Height}).ToArray();var expected=sample.GetProperty("rects").GetProperty(selector).EnumerateArray().ToArray();
                if(actual.Length!=expected.Length){failures.Add($"{selector}: count {actual.Length}/{expected.Length}");continue;}
                for(var i=0;i<actual.Length;i++)foreach(var(axis,v)in new[]{("x",actual[i].X),("y",actual[i].Y),("width",actual[i].Width),("height",actual[i].Height)})if(!double.IsFinite(v)||Math.Abs(v-expected[i].GetProperty(axis).GetDouble())>.6)failures.Add($"{selector}[{i}].{axis}: {v:F4} / {expected[i].GetProperty(axis)}");
            }
            File.WriteAllText(Path.Combine(Root(),$"artifacts/test-results/native-color-inspector-geometry-{name}.json"),JsonSerializer.Serialize(new{name,measured,failures}));Assert.True(failures.Count==0,string.Join(Environment.NewLine,failures));
        }
        finally{window.Close();view.Present(DesktopColorInspectorSamples.Create("basic"),true,null);Assert.Equal(240,bitmap.PixelSize.Width);}
    }
    [AvaloniaFact]
    public void ColorInspector_NumericEscapeRestoresRecipeAndFixedActionsRemainExplicit()
    {
        var view=new ColorGradeControls();var state=DesktopColorInspectorSamples.Create("basic");view.Present(state,true,null);var changes=new List<WMColorRecipe>();view.RecipeChanged+=changes.Add;var applied=0;var names=new List<string>();view.ApplyRequested+=()=>applied++;view.SavePresetRequested+=names.Add;
        var window=new Window{Content=view,Width=310,Height=400};window.Show();window.UpdateLayout();
        try
        {
            var exposure=view.GetVisualDescendants().OfType<NumericUpDown>().Single(n=>AutomationProperties.GetName(n)=="曝光");exposure.Value=1.25m;Assert.Equal(1.25f,changes[^1].Grade.Exposure);Assert.Equal(0,state.ColorGradeTool.Draft.Grade.Exposure);
            exposure.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});Assert.Equal(0,changes[^1].Grade.Exposure);Assert.Equal(2,changes.Count);
            var scroll=view.GetVisualDescendants().OfType<ScrollViewer>().Single(s=>AutomationProperties.GetAutomationId(s)=="color-scroll");scroll.ScrollToEnd();window.UpdateLayout();
            var footer=view.GetVisualDescendants().OfType<Border>().Single(c=>AutomationProperties.GetAutomationId(c)=="color-footer");Assert.Equal(103,footer.Bounds.Height);Assert.Equal(297,footer.TranslatePoint(default,view)!.Value.Y);
            Button Button(string name)=>view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)==name);
            void Click(Button b){var p=b.TranslatePoint(new Point(b.Bounds.Width/2,b.Bounds.Height/2),window)!.Value;window.MouseDown(p,MouseButton.Left);window.MouseUp(p,MouseButton.Left);}
            var apply=Button("应用到当前照片");Click(apply);Click(Button("保存调色风格"));Assert.Equal(1,applied);Assert.StartsWith("调色预设 ",Assert.Single(names));Assert.Equal(2,changes.Count);
            Click(Button("重置人工调整"));Assert.Equal(3,changes.Count);Assert.Null(changes[^1].ReferenceProfile);
            view.IsVisible=false;apply.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));Assert.Equal(1,applied);
        }
        finally{window.Close();}
    }
    [AvaloniaFact]
    public void ColorInspector_ExposureTrackUsesPointerPosition()
    {
        var view = new ColorGradeControls();
        view.Present(DesktopColorInspectorSamples.Create("basic"), true, null);
        var changes = new List<WMColorRecipe>();
        view.RecipeChanged += changes.Add;
        var window = new Window { Content = view, Width = 340, Height = 820 };
        window.Show();
        try
        {
            window.UpdateLayout();
            var exposure = view.GetVisualDescendants().OfType<Slider>().Single(slider => AutomationProperties.GetName(slider) == "曝光");
            Point At(double fraction) => exposure.TranslatePoint(new Point(exposure.Bounds.Width * fraction, exposure.Bounds.Height / 2), window)!.Value;

            window.MouseDown(At(.75), MouseButton.Left);
            Assert.InRange(Assert.Single(changes).Grade.Exposure, 2.5f, 2.7f);
            window.MouseMove(At(.25), RawInputModifiers.LeftMouseButton);
            window.MouseUp(At(.25), MouseButton.Left);
            Assert.InRange(changes[^1].Grade.Exposure, -2.7f, -2.5f);
            var count = changes.Count;
            window.MouseMove(At(.9));
            Assert.Equal(count, changes.Count);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ColorInspector_BorrowedReferenceAndCurrentPresetCommandsSurviveRefresh()
    {
        using var bitmap=Picture();var state=DesktopColorInspectorSamples.Create("auto");var view=new ColorGradeControls();view.Present(state,true,bitmap);var window=new Window{Content=view,Width=340,Height=820};window.Show();window.UpdateLayout();var changes=new List<WMColorRecipe>();view.RecipeChanged+=changes.Add;var selected=new List<string>();view.PresetSelected+=selected.Add;
        try
        {
            var image=Assert.Single(view.GetVisualDescendants().OfType<Image>());var scroll=view.GetVisualDescendants().OfType<ScrollViewer>().Single(s=>AutomationProperties.GetAutomationId(s)=="color-scroll");scroll.Offset=new Vector(0,100);window.UpdateLayout();var offset=scroll.Offset;
            view.Present(state,true,bitmap);window.UpdateLayout();Assert.Equal(offset,scroll.Offset);Assert.Same(bitmap,image.Source);Assert.Empty(changes);
            MenuItem Menu(string label)=>view.ContextMenu!.Items.OfType<MenuItem>().Single(m=>AutomationProperties.GetName(m)==label||m.Header?.ToString()==label);
            var presets=Menu("调色风格");var old=Assert.IsType<MenuItem>(presets.Items[0]);view.Present(state with{ColorGradeTool=state.ColorGradeTool with{Presets=[new WMColorRecipe{Id="new",Name="new"}]}},true,bitmap);old.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Assert.Empty(selected);
            Assert.IsType<MenuItem>(Assert.Single(presets.Items)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Assert.Equal("new",Assert.Single(selected));
            var scopes=new List<WMApplyScope>();view.ScopeChanged+=scopes.Add;Menu("调色应用范围").Items.OfType<MenuItem>().Single(m=>Equals(m.Tag,WMApplyScope.Selected)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Assert.Equal(WMApplyScope.Selected,Assert.Single(scopes));
            view.Present(state with{ApplyScope=WMApplyScope.Selected},true,bitmap);Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text=="应用到选中照片");
            var cleared=0;view.ClearReferenceRequested+=()=>cleared++;view.Present(DesktopColorInspectorSamples.Create("noimage"),true,null);Assert.Null(image.Source);Menu("清除参考风格").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Assert.Equal(1,cleared);
            view.Present(DesktopColorInspectorSamples.Create("basic"),true,null);Menu("清除参考风格").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Assert.Equal(1,cleared);Assert.Null(image.Source);Assert.Equal(240,bitmap.PixelSize.Width);Assert.Empty(changes);
        }
        finally{window.Close();}
    }
    [AvaloniaTheory]
    [InlineData("curves-310-740","RGB")][InlineData("red-340-820","R")][InlineData("green-340-820","G")][InlineData("blue-420-1000","B")]
    public void DesktopCurve_RendersOriginalBrowserBackgroundAndChannelNodes(string name,string channel)
    {
        using var json=JsonDocument.Parse(typeof(DesktopColorInspectorTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopColorInspectorBrowserBaseline.json")!);var sample=json.RootElement.GetProperty("cases").EnumerateArray().Single(c=>c.GetProperty("name").GetString()==name);var rect=sample.GetProperty("rects").GetProperty(".wm-curve-graph")[0];var width=rect.GetProperty("width").GetDouble();var height=rect.GetProperty("height").GetDouble();
        var curve=new ColorCurveEditor{DesktopInspectorStyle=true,Width=width,Height=height,MinWidth=0};curve.SetPoints(WMCurvePoint.Identity(),channel);var window=new Window{Content=curve,Width=width,Height=height};window.Show();window.UpdateLayout();
        try
        {
            using var target=new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(width),(int)Math.Ceiling(height)),new Vector(96,96));target.Render(curve);using var stream=new MemoryStream();target.Save(stream);using var pixels=SKBitmap.Decode(stream.ToArray());
            SKColor Css(string value){var numbers=System.Text.RegularExpressions.Regex.Matches(value,@"\d+").Select(m=>byte.Parse(m.Value)).ToArray();return new SKColor(numbers[0],numbers[1],numbers[2]);}
            var colors=sample.GetProperty("curveColors");Assert.Equal(Css(colors.GetProperty("background").GetString()!),pixels.GetPixel((int)(width/2),5));var center=curve.PlotBounds.Center;Assert.Equal(Css(colors.GetProperty("node").GetString()!),pixels.GetPixel((int)center.X,(int)center.Y));
            Assert.Equal(284*Math.Min(width/320,height/240),curve.PlotBounds.Width,5);Assert.Equal(204*Math.Min(width/320,height/240),curve.PlotBounds.Height,5);
        }
        finally{window.Close();}
    }
    private static Bitmap Picture(){using var pixels=new SKBitmap(240,160);pixels.Erase(SKColors.Coral);using var png=pixels.Encode(SKEncodedImageFormat.Png,100);return new Bitmap(new MemoryStream(png.ToArray()));}
    private static string Root()=>Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../.."));
}
