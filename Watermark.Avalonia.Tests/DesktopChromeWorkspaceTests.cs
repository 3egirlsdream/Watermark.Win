using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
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

public sealed class DesktopChromeWorkspaceTests
{
    [AvaloniaTheory]
    [InlineData("rail-900")][InlineData("rail-1120")][InlineData("rail-1121")][InlineData("rail-1360")]
    [InlineData("media-empty-274-126")][InlineData("media-empty-660-126")][InlineData("media-image-274-126")][InlineData("media-image-421-220")][InlineData("media-image-660-126")][InlineData("media-stars-274-220")][InlineData("media-missing-421-96")]
    public async Task RailAndMedia_MatchEffectiveOriginalBrowserGeometry(string name)
    {
        using var stream = typeof(DesktopChromeWorkspaceTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopChromeBrowserBaseline.json")!;
        using var json = await JsonDocument.ParseAsync(stream); var sample = json.RootElement.GetProperty("cases").EnumerateArray().Single(item => item.GetProperty("name").GetString() == name);
        var rail = name.StartsWith("rail-"); using var pixels = Pixels(); Control view; double width, height;
        if (rail) { var v = new DesktopFeatureRail(); var viewport = int.Parse(name.Split('-')[1]); v.SetViewportWidth(viewport); v.Present(WMWorkspaceMode.Template, false, true); view = v; width = viewport <= 1120 ? 56 : 60; height = 430; }
        else { var v = new DesktopMediaStrip(); var parts = name.Split('-'); width = int.Parse(parts[2]); height = int.Parse(parts[3]); v.Present(name.Contains("empty") ? [] : Media(), "one", name.Contains("stars") ? new HashSet<string> { "two" } : new HashSet<string>(), _ => name.Contains("missing") ? null : pixels); view = v; }
        var window = new Window { Width = width, Height = height, Content = view }; window.Show(); window.UpdateLayout(); await Task.Delay(20); window.UpdateLayout();
        try
        {
            var failures = new List<string>(); var measured = new Dictionary<string, Rect[]>();
            IEnumerable<Control> Id(string id) => view.GetVisualDescendants().OfType<Control>().Prepend(view).Where(control => AutomationProperties.GetAutomationId(control) == id && control.IsVisible);
            void Compare(string selector, IEnumerable<Control> controls)
            {
                var actual = controls.Select(control => new Rect(control.TranslatePoint(default, view)!.Value, control.Bounds.Size)).ToArray(); measured[selector] = actual;
                var expected = sample.GetProperty("rects").GetProperty(selector).EnumerateArray().ToArray();
                if (actual.Length != expected.Length) { failures.Add($"{selector}: expected {expected.Length}, actual {actual.Length}"); return; }
                for(var i=0;i<actual.Length;i++) foreach(var (axis,value) in new[] { ("x",actual[i].X),("y",actual[i].Y),("width",actual[i].Width),("height",actual[i].Height) })
                    if(Math.Abs(value-expected[i].GetProperty(axis).GetDouble())>.6) failures.Add($"{selector}[{i}].{axis}: expected {expected[i].GetProperty(axis)}, actual {value:F3}");
            }
            if (rail)
            {
                var buttons = view.GetVisualDescendants().OfType<Button>().ToArray();
                Compare(".mac-feature-rail", [view]); Compare(".feature-button", buttons);
                Compare(".feature-button .m-btn__content", buttons.Select(button => (StackPanel)button.Content!));
                Compare(".feature-button svg", view.GetVisualDescendants().OfType<PhosphorIcon>());
                Compare(".feature-button .m-btn__content > span", buttons.Select(button => ((StackPanel)button.Content!).Children.OfType<TextBlock>().Single()));
            }
            else
            {
                Compare(".mac-media-strip", [view]); Compare(".media-strip-header", Id("desktop-media-header"));
                Compare(".media-strip-header strong", Id("desktop-media-header").Single().GetVisualDescendants().OfType<TextBlock>().Take(1));
                Compare(".media-strip-header > span", Id("desktop-media-count").Concat(Id("desktop-media-selected-count")));
                foreach(var (selector,id) in new[] { (".media-scroll","desktop-media-scroll"),(".media-empty","desktop-media-empty"),(".media-tile","desktop-media-tile"),(".media-thumb","desktop-media-thumb"),(".media-check","desktop-media-check"),(".media-check input","desktop-media-checkbox-square"),(".stack-badge","desktop-media-star") }) Compare(selector,Id(id));
                Compare(".media-thumb-placeholder svg", name.Contains("missing") ? Id("desktop-media-thumb").SelectMany(control => control.GetVisualDescendants().OfType<PhosphorIcon>()) : []);
            }
            var path=Path.Combine(Repository(),"artifacts/test-results/native-chrome-geometry-"+name+".json"); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path,JsonSerializer.Serialize(new{name,measured,failures}));
            Assert.True(failures.Count==0,string.Join(Environment.NewLine,failures));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void MediaSelection_RemainsSeparateFromCurrentImage_AndDetachedRowsCannotAct()
    {
        using var pixels=Pixels(); var media=Media(); var view=new DesktopMediaStrip(); var selected=new List<string>();var toggled=new List<string>();view.Selected+=selected.Add;view.Toggled+=toggled.Add;
        view.Present(media,"one",new HashSet<string>(),_=>pixels);var window=new Window{Width=274,Height=126,Content=view};window.Show();window.UpdateLayout();
        try
        {
            var check=view.GetVisualDescendants().OfType<CheckBox>().First(); var point=Center(check,window); window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);
            Assert.Equal(["one"],toggled);Assert.Empty(selected);
            var image=view.GetVisualDescendants().OfType<Button>().First();var imagePoint=Center(image,window)+new Vector(30,10);window.MouseDown(imagePoint,MouseButton.Left);window.MouseUp(imagePoint,MouseButton.Left);
            Assert.Equal(["one"],selected);Assert.Equal(["one"],toggled);
            var originalImage=view.GetVisualDescendants().OfType<Image>().First();
            view.Scroller.Offset=new Vector(0,35);window.UpdateLayout();view.Present(media,"two",new HashSet<string>{"two"},_=>pixels);window.UpdateLayout();
            Assert.Same(originalImage,view.GetVisualDescendants().OfType<Image>().First());Assert.Equal(35,view.Scroller.Offset.Y);Assert.Single(view.GetVisualDescendants().OfType<Border>(),b=>AutomationProperties.GetAutomationId(b)=="desktop-media-star"&&b.IsVisible);
            Assert.Single(toggled);view.Present([],null,new HashSet<string>(),_=>null);image.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));check.IsChecked=!check.IsChecked;
            Assert.Single(toggled);Assert.Single(selected);using var encoded=new MemoryStream();pixels.Save(encoded);Assert.NotEmpty(encoded.ToArray());
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void FeatureRail_ChangesModeOnceAndKeepsTheColorCapabilityGuard()
    {
        var view=new DesktopFeatureRail();var events=new List<WMWorkspaceMode>();view.ModeRequested+=events.Add;var window=new Window{Width=60,Height=430,Content=view};view.Present(WMWorkspaceMode.Template,false,true);window.Show();window.UpdateLayout();
        try
        {
            var multi=view.ModeButtons[WMWorkspaceMode.MultiFrame];var point=Center(multi,window);window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);Assert.Equal([WMWorkspaceMode.MultiFrame],events);
            Assert.False(view.ModeButtons[WMWorkspaceMode.ColorGrade].IsEnabled);view.Present(WMWorkspaceMode.MultiFrame,true,false);Assert.All(view.ModeButtons.Values,b=>Assert.False(b.IsEnabled));
            view.SetViewportWidth(1120);window.Width=56;window.UpdateLayout();Assert.All(view.ModeButtons.Values,b=>Assert.Equal(40,b.Bounds.Width));view.SetViewportWidth(1121);window.Width=60;window.UpdateLayout();Assert.All(view.ModeButtons.Values,b=>Assert.Equal(42,b.Bounds.Width));
        }
        finally{window.Close();}
    }

    private static WMWorkspaceMedia[] Media()=>Enumerable.Range(0,4).Select(i=>new WMWorkspaceMedia{Id=new[]{"one","two","three","four"}[i],DisplayName=$"image-{i}.jpg",OriginalReference="never-read.jpg",Artifact=new WMImageArtifact{Id=$"fixture-{i}",FilePath="never-read.jpg"},IsSelected=i%2==0}).ToArray();
    private static Bitmap Pixels(){using var bitmap=new SKBitmap(240,160);bitmap.Erase(SKColors.Coral);using var encoded=bitmap.Encode(SKEncodedImageFormat.Png,100);using var stream=new MemoryStream(encoded.ToArray());return new Bitmap(stream);}
    private static Point Center(Control control,Control root)=>control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),root)!.Value;
    private static string Repository(){for(var dir=new DirectoryInfo(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)if(File.Exists(Path.Combine(dir.FullName,"Watermark.sln")))return dir.FullName;throw new DirectoryNotFoundException();}
}
