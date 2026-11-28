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
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTemplateSidebarTests
{
    [AvaloniaTheory]
    [InlineData("cards-260-600")][InlineData("cards-300-600")][InlineData("selected-300-600")]
    [InlineData("empty-260-400")][InlineData("empty-300-600")][InlineData("missing-260-600")]
    [InlineData("many-300-300")][InlineData("many-260-600")]
    public async Task TemplateSidebar_MatchesOriginalBrowserGeometry(string name)
    {
        using var fixture=JsonDocument.Parse(typeof(DesktopTemplateSidebarTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopTemplateSidebarBrowserBaseline.json")!);
        var sample=fixture.RootElement.GetProperty("cases").EnumerateArray().Single(item=>item.GetProperty("name").GetString()==name);
        var parts=name.Split('-');using var pixels=Pixels();var view=new TemplateLibraryControls(true);view.Present(DesktopTemplateSidebarSamples.Create(name),name.StartsWith("selected")?"template-1":null,_=>name.StartsWith("missing")?null:pixels);
        var window=new Window{Width=int.Parse(parts[^2]),Height=int.Parse(parts[^1]),Content=view};window.Show();window.UpdateLayout();await Task.Delay(20);window.UpdateLayout();
        try
        {
            var measured=new Dictionary<string,Rect[]>();var failures=new List<string>();
            IEnumerable<Control> Id(string id)=>view.GetVisualDescendants().OfType<Control>().Prepend(view).Where(c=>AutomationProperties.GetAutomationId(c)==id&&c.IsEffectivelyVisible);
            void Compare(string selector,IEnumerable<Control> controls)
            {
                var values=controls.Select(c=>new Rect(c.TranslatePoint(default,view)!.Value,c.Bounds.Size)).ToArray();measured[selector]=values;var expected=sample.GetProperty("rects").GetProperty(selector).EnumerateArray().ToArray();
                if(values.Length!=expected.Length){failures.Add($"{selector}: expected {expected.Length}, actual {values.Length}");return;}
                for(var i=0;i<values.Length;i++)foreach(var(axis,value)in new[]{("x",values[i].X),("y",values[i].Y),("width",values[i].Width),("height",values[i].Height)})if(!double.IsFinite(value)||Math.Abs(value-expected[i].GetProperty(axis).GetDouble())>.6)failures.Add($"{selector}[{i}].{axis}: expected {expected[i].GetProperty(axis)}, actual {value:F3}");
            }
            foreach(var(selector,id)in new[]{(".mac-mode-sidebar","template-sidebar"),(".mode-header","template-sidebar-header"),(".mode-kicker","template-sidebar-kicker"),(".mode-header h2","template-sidebar-title"),(".icon-action","template-sidebar-create"),(".icon-action svg","template-sidebar-create-icon"),(".mode-actions","template-sidebar-actions"),(".mode-action-button","template-sidebar-action"),(".sidebar-search","template-sidebar-search"),(".sidebar-search > span","template-sidebar-search-glyph"),(".sidebar-search input","template-sidebar-input"),(".sidebar-scroll","template-sidebar-scroll"),(".asset-section","template-sidebar-asset"),(".section-title","template-sidebar-section"),(".section-title > span","template-sidebar-section-title"),(".section-title small","template-sidebar-count"),(".template-grid","template-sidebar-grid"),(".template-card","template-sidebar-card"),(".template-card-apply","template-sidebar-apply"),(".template-name","template-sidebar-name"),(".template-capability","template-sidebar-capability"),(".edit-chip","template-sidebar-edit"),(".edit-chip svg","template-sidebar-edit-icon"),(".edit-chip > span","template-sidebar-edit-text")})Compare(selector,Id(id));
            Compare(".template-card img",name.StartsWith("missing")?[]:Id("template-sidebar-preview"));
            Compare(".template-preview-placeholder",name.StartsWith("missing")?Id("template-sidebar-preview"):[]);
            Compare(".template-preview-placeholder svg",name.StartsWith("missing")?Id("template-sidebar-preview").SelectMany(c=>c.GetVisualDescendants().OfType<PhosphorIcon>()):[]);
            var output=Path.Combine(Repository(),$"artifacts/test-results/native-template-sidebar-geometry-{name}.json");File.WriteAllText(output,JsonSerializer.Serialize(new{name,measured=measured.ToDictionary(pair=>pair.Key,pair=>pair.Value.Select(r=>new{r.X,r.Y,r.Width,r.Height}).ToArray()),failures}));Assert.True(failures.Count==0,string.Join(Environment.NewLine,failures));
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void SearchPlaceholderKeepsTheOriginalForegroundWhenFocused()
    {
        var sidebar = new TemplateLibraryControls(true);
        var window = new Window { Content = sidebar, Width = 260, Height = 600 };
        window.Show();
        try
        {
            window.UpdateLayout();
            var input = sidebar.GetVisualDescendants().OfType<TextBox>().Single();
            var placeholder = input.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "PART_Watermark");
            var originalBounds = placeholder.Bounds;
            Assert.Equal("搜索模板", placeholder.Text);
            Assert.Equal("#ff757575", placeholder.Foreground?.ToString());
            Assert.Equal(1, placeholder.Opacity);
            Assert.True(input.Focus(NavigationMethod.Tab));
            window.UpdateLayout();
            Assert.True(placeholder.IsEffectivelyVisible);
            Assert.Equal("#ff757575", placeholder.Foreground?.ToString());
            Assert.Equal(1, placeholder.Opacity);
            Assert.Equal(originalBounds, placeholder.Bounds);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task TemplateSidebar_DispatchesCurrentRowsPreservesScrollAndPixels_AndRejectsStaleActions()
    {
        using var pixels=Pixels();var items=DesktopTemplateSidebarSamples.Create("many");var view=new TemplateLibraryControls(true);var events=new List<string>();WMTemplateList? applied=null,edited=null;
        view.CreateRequested+=()=>events.Add("create");view.OpenLibraryRequested+=()=>events.Add("library");view.OpenMarketRequested+=()=>events.Add("market");view.UndoDeleteRequested+=()=>events.Add("undo");view.ApplyRequested+=item=>applied=item;view.EditRequested+=item=>edited=item;
        view.Present(items,null,_=>pixels);var window=new Window{Width=300,Height=300,Content=view};window.Show();window.UpdateLayout();
        Button Named(string name)=>view.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)==name);
        void Click(Button button){var point=button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value;window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);}
        try
        {
            foreach(var name in new[]{"新建模板","我的模板","模板市场"})Click(Named(name));Assert.Equal(new[]{"create","library","market"},events);
            var edit=Named("编辑模板 00 海报模板");Click(edit);Assert.Same(items[0],edited);Assert.Null(applied);
            var apply=Named("应用模板 00 海报模板");var image=view.GetVisualDescendants().OfType<Image>().First();var scroll=view.GetVisualDescendants().OfType<ScrollViewer>().Single(c=>AutomationProperties.GetAutomationId(c)=="template-sidebar-scroll");scroll.Offset=new Vector(0,70);window.UpdateLayout();
            view.Present(items,"template-1",_=>pixels);window.UpdateLayout();Assert.Equal(70,scroll.Offset.Y);Assert.Same(image,view.GetVisualDescendants().OfType<Image>().First());Assert.Same(pixels,image.Source);Assert.Equal(global::Avalonia.Media.Stretch.UniformToFill,image.Stretch);
            var current=new WMTemplateList{ID=items[0].ID,Canvas=new WMCanvas{ID=items[0].ID,Name="当前名称",CanvasSizing=new(){Mode=WMCanvasSizingMode.Fixed}},Src=items[0].Src};var replaced=items.ToArray();replaced[0]=current;view.Present(replaced,null,_=>pixels);apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Same(current,applied);
            view.Present(items.Skip(1).ToArray(),null,_=>pixels);applied=null;edited=null;apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Null(applied);Assert.Null(edited);
            var search=view.GetVisualDescendants().OfType<TextBox>().Single();search.Text="11 ";await Task.Delay(20);window.UpdateLayout();Assert.Single(view.GetVisualDescendants().OfType<Button>(),b=>AutomationProperties.GetName(b)?.StartsWith("应用模板 ")==true);
            view.Present(items,null,_=>pixels,true);view.SetMutationBusy(true);Assert.False(Named("撤销删除").IsEnabled);view.SetMutationBusy(false);Named("撤销删除").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Equal("undo",events[^1]);
            view.IsVisible=false;Named("新建模板").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Assert.Equal("undo",events[^1]);
        }
        finally{window.Close();}
        using var saved=new MemoryStream();pixels.Save(saved);Assert.True(saved.Length>0);
    }

    [AvaloniaFact]
    public void KeyboardFocus_MatchesTheOriginalOutlineAndIsIndependentOfTheSelectedPhoto()
    {
        using var pixels = Pixels();
        var items = DesktopTemplateSidebarSamples.Create("cards-260-600");
        var view = new TemplateLibraryControls(true);
        view.Present(items, null, _ => pixels);
        view.ApplyRequested += item => view.UpdateSidebarSelection(item.ID);
        var window = new Window { Width = 260, Height = 600, Content = view };
        window.Show();
        try
        {
            var search = view.GetVisualDescendants().OfType<TextBox>().Single();
            var apply = view.GetVisualDescendants().OfType<Button>().First(button =>
                AutomationProperties.GetAutomationId(button) == "template-sidebar-apply");
            var outline = apply.GetVisualDescendants().OfType<Border>().Single(control => control.Name == "KeyboardOutline");
            Assert.False(outline.IsVisible);
            Assert.True(search.Focus());
            Press(PhysicalKey.Tab);
            Assert.True(apply.IsFocused);
            Assert.True(outline.IsEffectivelyVisible);
            Assert.Equal("#ff2f81ff", outline.BorderBrush?.ToString());
            Assert.Equal(new Thickness(2), outline.BorderThickness);
            Assert.Equal(new Point(-4, -4), outline.TranslatePoint(default, apply));
            Assert.Equal(apply.Bounds.Width + 8, outline.Bounds.Width, 4);
            Assert.Equal(apply.Bounds.Height + 8, outline.Bounds.Height, 4);

            Press(PhysicalKey.Enter);
            var card = apply.GetVisualAncestors().OfType<Border>().First(control =>
                AutomationProperties.GetAutomationId(control) == "template-sidebar-card");
            Assert.Equal("#ff3b82f6", card.BorderBrush?.ToString());
            Assert.True(outline.IsVisible);
            view.UpdateSidebarSelection(null);
            Assert.Equal("#2964748b", card.BorderBrush?.ToString());
            Assert.True(outline.IsVisible);
            Assert.True(search.Focus());
            Assert.False(outline.IsVisible);
        }
        finally { window.Close(); }

        void Press(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            window.UpdateLayout();
        }
    }

    private static Bitmap Pixels(){using var image=new SKBitmap(240,160);image.Erase(SKColors.Coral);using var bytes=image.Encode(SKEncodedImageFormat.Png,100);using var stream=new MemoryStream(bytes.ToArray());return new Bitmap(stream);}
    private static string Repository(){for(var d=new DirectoryInfo(AppContext.BaseDirectory);d is not null;d=d.Parent)if(File.Exists(Path.Combine(d.FullName,"Watermark.Avalonia.slnx")))return d.FullName;throw new DirectoryNotFoundException();}
}
