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
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopModeSidebarTests
{
    [AvaloniaTheory]
    [InlineData("crop-260-600")][InlineData("crop-300-600")][InlineData("crop-300-300")]
    [InlineData("color-empty-260-600")][InlineData("color-empty-300-600")][InlineData("color-presets-260-600")][InlineData("color-selected-300-600")][InlineData("color-reference-260-600")][InlineData("color-reference-300-400")]
    [InlineData("multi-260-600")][InlineData("multi-300-260")][InlineData("multi-missing-300-600")]
    public async Task Sidebar_MatchesEffectiveOriginalBrowserGeometry(string name)
    {
        using var json=JsonDocument.Parse(typeof(DesktopModeSidebarTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopSidebarBrowserBaseline.json")!);var sample=json.RootElement.GetProperty("cases").EnumerateArray().Single(c=>c.GetProperty("name").GetString()==name);
        var parts=name.Split('-');var width=int.Parse(parts[^2]);var height=int.Parse(parts[^1]);using var pixels=Pixels();var state=DesktopSidebarSamples.Create(name);var view=new DesktopModeSidebar();view.Present(state,pixels,_=>name.Contains("missing")?null:pixels);
        var window=new Window{Width=width,Height=height,Content=view};window.Show();window.UpdateLayout();await Task.Delay(20);window.UpdateLayout();
        try
        {
            var measured=new Dictionary<string,Rect[]>();var failures=new List<string>();
            IEnumerable<Control> Id(string id)=>view.GetVisualDescendants().OfType<Control>().Prepend(view).Where(c=>AutomationProperties.GetAutomationId(c)==id&&c.IsEffectivelyVisible);
            void Compare(string selector,IEnumerable<Control> controls)
            {
                var actual=controls.Select(c=>new Rect(c.TranslatePoint(default,view)!.Value,c.Bounds.Size)).ToArray();measured[selector]=actual;var expected=sample.GetProperty("rects").GetProperty(selector).EnumerateArray().ToArray();
                if(actual.Length!=expected.Length){failures.Add($"{selector}: expected {expected.Length}, actual {actual.Length}");return;}
                for(var i=0;i<actual.Length;i++)foreach(var(axis,value)in new[]{("x",actual[i].X),("y",actual[i].Y),("width",actual[i].Width),("height",actual[i].Height)})if(Math.Abs(value-expected[i].GetProperty(axis).GetDouble())>.6)failures.Add($"{selector}[{i}].{axis}: expected {expected[i].GetProperty(axis)}, actual {value:F3}");
            }
            foreach(var(selector,id)in new[]{(".mac-mode-sidebar","desktop-mode-sidebar"),(".mode-header","sidebar-header"),(".mode-kicker","sidebar-kicker"),(".mode-header h2","sidebar-title"),(".hint-card","sidebar-hint"),(".hint-card strong","sidebar-hint-title"),(".hint-card span","sidebar-hint-text"),(".crop-shortcuts","sidebar-shortcuts"),(".crop-shortcuts > span","sidebar-shortcut-row"),(".crop-shortcuts kbd","sidebar-shortcut-key"),(".mode-actions","sidebar-actions"),(".mode-action-button","sidebar-action"),(".reference-card","sidebar-reference"),(".reference-card img","sidebar-reference-picture"),(".reference-card > div","sidebar-reference-copy"),(".reference-card strong","sidebar-reference-title"),(".reference-card span","sidebar-reference-name"),(".reference-card > small","sidebar-reference-change"),(".sidebar-scroll","sidebar-scroll"),(".asset-section","sidebar-asset"),(".section-title","sidebar-section"),(".section-title > span","sidebar-section-title"),(".section-title small","sidebar-preset-count"),(".preset-row","sidebar-preset"),(".preset-dot","sidebar-preset-dot"),(".preset-row small","sidebar-preset-detail"),(".stack-row","sidebar-frame"),(".stack-thumb","sidebar-frame-picture"),(".stack-order","sidebar-frame-order"),(".stack-name","sidebar-frame-name"),(".stack-check","sidebar-frame-check"),(".stack-check input","sidebar-frame-square")})Compare(selector,Id(id));
            Compare(".stack-thumb svg",name.Contains("missing")?Id("sidebar-frame-picture").SelectMany(c=>c.GetVisualDescendants().OfType<PhosphorIcon>()):[]);
            var report=Path.Combine(Repository(),"artifacts/test-results/native-sidebar-geometry-"+name+".json");Directory.CreateDirectory(Path.GetDirectoryName(report)!);File.WriteAllText(report,JsonSerializer.Serialize(new{name,measured,failures}));Assert.True(failures.Count==0,string.Join(Environment.NewLine,failures));
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void Sidebar_ActionsUseCurrentRowsPreserveScrollAndBorrowedImages_AndRejectStaleRows()
    {
        using var pixels=Pixels();var state=DesktopSidebarSamples.Create("color-reference-300-400");var view=new DesktopModeSidebar();var events=new List<string>();view.ChooseReferenceRequested+=()=>events.Add("reference");view.ResetColorRequested+=()=>events.Add("reset");view.PresetRequested+=id=>events.Add(id);view.FrameToggled+=id=>events.Add(id);
        view.Present(state,pixels,_=>pixels);var window=new Window{Width=300,Height=400,Content=view};window.Show();window.UpdateLayout();
        try
        {
            Button Named(string name)=>view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)==name);
            void Click(Button button){var p=button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;window.MouseDown(p,MouseButton.Left);window.MouseUp(p,MouseButton.Left);}
            Click(Named("从参考图生成风格"));Click(Named("新建空白调色"));Click(Named("重新选择调色参考图"));Assert.Equal(new[]{"reference","reset","reference"},events);
            var preset=view.GetVisualDescendants().OfType<Button>().First(b=>AutomationProperties.GetAutomationId(b)=="sidebar-preset");Click(preset);Assert.Equal("preset-0",events[^1]);
            var scroll=view.GetVisualDescendants().OfType<ScrollViewer>().Single();scroll.Offset=new Vector(0,50);window.UpdateLayout();var picture=view.GetVisualDescendants().OfType<Image>().First();view.Present(state,pixels,_=>pixels);window.UpdateLayout();Assert.Equal(50,scroll.Offset.Y);Assert.Same(picture,view.GetVisualDescendants().OfType<Image>().First());
            var multi=DesktopSidebarSamples.Create("multi-300-260");view.Present(multi,pixels,_=>pixels);window.UpdateLayout();Assert.Equal(0,scroll.Offset.Y);var frames=view.GetVisualDescendants().OfType<Button>().Where(b=>AutomationProperties.GetAutomationId(b)=="sidebar-frame").ToArray();Click(frames[1]);Assert.Equal("media-1",events[^1]);
            var count=events.Count;preset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Equal(count,events.Count);view.Present(multi with{Media=[]},pixels,_=>null);frames[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Equal(count,events.Count);
            view.Present(state,pixels,_=>pixels,false);Named("新建空白调色").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Equal(count,events.Count);using var encoded=new MemoryStream();pixels.Save(encoded);Assert.NotEmpty(encoded.ToArray());
        }
        finally{window.Close();}
    }
    private static Bitmap Pixels(){using var bitmap=new SKBitmap(240,160);bitmap.Erase(SKColors.Coral);using var bytes=bitmap.Encode(SKEncodedImageFormat.Png,100);using var stream=new MemoryStream(bytes.ToArray());return new Bitmap(stream);}
    private static string Repository(){for(var d=new DirectoryInfo(AppContext.BaseDirectory);d is not null;d=d.Parent)if(File.Exists(Path.Combine(d.FullName,"Watermark.Avalonia.slnx")))return d.FullName;throw new DirectoryNotFoundException();}
}
