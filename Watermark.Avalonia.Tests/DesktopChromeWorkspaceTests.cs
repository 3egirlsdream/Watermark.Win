using System.Collections;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopChromeWorkspaceTests
{
    [AvaloniaTheory]
    [InlineData("rail-900")][InlineData("rail-1120")][InlineData("rail-1121")][InlineData("rail-1360")]
    [InlineData("media-empty-274-126")][InlineData("media-empty-660-126")][InlineData("media-image-274-126")][InlineData("media-image-421-220")][InlineData("media-image-660-126")][InlineData("media-stars-274-220")][InlineData("media-missing-421-96")]
    public async Task RailRetainsOriginalGeometryAndMediaFitsTheAvailableViewport(string name)
    {
        using var stream = typeof(DesktopChromeWorkspaceTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopChromeBrowserBaseline.json")!;
        using var json = await JsonDocument.ParseAsync(stream); var sample = json.RootElement.GetProperty("cases").EnumerateArray().Single(item => item.GetProperty("name").GetString() == name);
        var rail = name.StartsWith("rail-"); using var pixels = Pixels(); Control view; double width, height;
        if (rail) { var v = new DesktopFeatureRail(); var viewport = int.Parse(name.Split('-')[1]); v.SetViewportWidth(viewport); v.Present(WMWorkspaceMode.Template, false, true); view = v; width = viewport <= 1120 ? 56 : 60; height = 430; }
        else { var v = new DesktopMediaStrip(); var parts = name.Split('-'); width = int.Parse(parts[2]); height = Math.Max(220, int.Parse(parts[3])); v.Present(name.Contains("empty") ? [] : Media(), "one", _ => name.Contains("missing") ? null : pixels); view = v; }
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
                var status = Id("desktop-media-status").Single();
                var scroller = Id("desktop-media-scroll").Single();
                Assert.True(status.TranslatePoint(default, view)!.Value.Y >= scroller.TranslatePoint(default, view)!.Value.Y + scroller.Bounds.Height);
                var tiles = Id("desktop-media-tile").Select(tile => new Rect(tile.TranslatePoint(default, view)!.Value, tile.Bounds.Size)).ToArray();
                if (name.Contains("empty"))
                {
                    Assert.Empty(tiles);
                    Assert.Single(Id("desktop-media-empty"));
                }
                else
                {
                    var media = Media();
                    Assert.Equal(media.Length, tiles.Length);
                    Assert.True(tiles[0].Right < tiles[1].Left);
                    var columns = tiles.TakeWhile(tile => tile.Top == tiles[0].Top).Count();
                    for (var index = 0; index < tiles.Length; index++)
                    {
                        Assert.Equal(tiles[index % columns].X, tiles[index].X);
                        Assert.Equal(tiles[index / columns * columns].Y, tiles[index].Y);
                        Assert.InRange(Math.Abs(tiles[index].Width - tiles[index].Height), 0, 1);
                    }
                    var thumbnails = Id("desktop-media-tile").Select(tile => Assert.Single(tile.GetVisualDescendants().OfType<Image>())).ToArray();
                    Assert.All(thumbnails, thumbnail =>
                    {
                        Assert.Same(name.Contains("missing") ? null : pixels, thumbnail.Source);
                    });
                    var captions = Id("desktop-photo-name").Cast<TextBlock>().Select(label => label.Text);
                    Assert.Equal(media.Select(item => item.DisplayName), captions);
                }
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
        view.Present(media,"one",_=>pixels);var window=new Window{Width=236,Height=220,Content=view};window.Show();window.UpdateLayout();
        try
        {
            var check=view.GetVisualDescendants().OfType<CheckBox>().First(); var point=Center(check,window); window.MouseDown(point,MouseButton.Left);window.MouseUp(point,MouseButton.Left);
            Assert.Equal(["one"],toggled);Assert.Empty(selected);
            var image=view.GetVisualDescendants().OfType<Button>().First(button => AutomationProperties.GetAutomationId(button) == "desktop-media-open");var imagePoint=Center(image,window);window.MouseDown(imagePoint,MouseButton.Left);window.MouseUp(imagePoint,MouseButton.Left);
            Assert.Equal(["one"],selected);Assert.Equal(["one"],toggled);
            var originalImage=view.GetVisualDescendants().OfType<Image>().First();
            var offset = Math.Min(35, view.Scroller.Extent.Height - view.Scroller.Viewport.Height);
            Assert.True(offset > 0);
            view.Scroller.Offset=new Vector(0,offset);window.UpdateLayout();view.Present(media,"two",_=>pixels);window.UpdateLayout();
            Assert.Same(originalImage,view.GetVisualDescendants().OfType<Image>().First());Assert.Equal(offset,view.Scroller.Offset.Y);
            Assert.Equal(media[1].DisplayName, AutomationProperties.GetName(Assert.Single(view.GetVisualDescendants().OfType<Button>(), button => button.Classes.Contains("current"))));
            Assert.Single(toggled);view.Present([],null,_=>null);image.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));check.IsChecked=!check.IsChecked;
            Assert.Single(toggled);Assert.Single(selected);using var encoded=new MemoryStream();pixels.Save(encoded);Assert.NotEmpty(encoded.ToArray());
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void MediaSelectionKeyboardOutlineDoesNotMoveOrActivateThePhoto()
    {
        using var pixels = Pixels();
        var strip = new DesktopMediaStrip();
        strip.Present(Media()[..2], "one", _ => pixels);
        var toggled = new List<string>();
        var activated = new List<string>();
        strip.Toggled += toggled.Add;
        strip.Selected += activated.Add;
        var window = new Window { Content = strip, Width = 236, Height = 240 };
        window.Show();
        try
        {
            window.UpdateLayout();
            var checks = strip.GetVisualDescendants().OfType<CheckBox>().ToArray();
            var check = checks[1];
            var square = Assert.Single(check.GetVisualDescendants(), element =>
                AutomationProperties.GetAutomationId(element) == "desktop-media-checkbox-square");
            var squarePosition = square.TranslatePoint(default, window);
            Assert.Null(check.FocusAdorner);
            var outline = Assert.Single(check.GetVisualDescendants().OfType<DesktopAccountFocusOutline>());
            Assert.False(outline.IsVisible);

            Assert.True(check.Focus(NavigationMethod.Tab));
            window.UpdateLayout();
            Assert.True(outline.IsVisible);
            Assert.Equal(new Size(22, 22), outline.Bounds.Size);
            Assert.Equal(default(Point), outline.TranslatePoint(default, check));
            Assert.Equal(squarePosition, square.TranslatePoint(default, window));
            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            Assert.True(checks[0].IsFocused);
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            Assert.True(check.IsFocused);
            Assert.Empty(toggled);
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.Equal(["two"], toggled);
            Assert.Empty(activated);
            Assert.True(outline.IsVisible);

            var thumbnail = strip.GetVisualDescendants().OfType<Button>().First(button => AutomationProperties.GetAutomationId(button) == "desktop-media-open");
            Assert.True(thumbnail.Focus(NavigationMethod.Tab));
            var center = Center(check, window);
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Assert.False(outline.IsVisible);
            Assert.Equal(["two", "two"], toggled);
            Assert.Empty(activated);
        }
        finally { window.Close(); }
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

    [AvaloniaTheory]
    [InlineData(900, false)]
    [InlineData(1121, true)]
    public async Task FeatureRail_UsesOriginalTintAndRippleWithoutMovingItsContent(int viewport, bool colorAvailable)
    {
        var rail = new DesktopFeatureRail { Width = viewport <= 1120 ? 56 : 60, HorizontalAlignment = HorizontalAlignment.Left };
        rail.SetViewportWidth(viewport);
        rail.Present(WMWorkspaceMode.Template, colorAvailable, true);
        var requests = new List<WMWorkspaceMode>();
        rail.ModeRequested += mode => { requests.Add(mode); rail.Present(mode, colorAvailable, true); };
        var window = new Window { Width = viewport, Height = 280, Content = rail };
        window.Show();
        try
        {
            window.UpdateLayout();
            var crop = rail.ModeButtons[WMWorkspaceMode.Crop];
            var template = rail.ModeButtons[WMWorkspaceMode.Template];
            var color = rail.ModeButtons[WMWorkspaceMode.ColorGrade];
            var multi = rail.ModeButtons[WMWorkspaceMode.MultiFrame];
            var unchanged = rail.ModeButtons.Values.Select(Geometry).ToArray();
            window.MouseMove(new Point(180, 220));
            Assert.True(crop.Focus(NavigationMethod.Tab));
            await Feedback(crop, .12, "#5D6674");
            Assert.DoesNotContain("active", crop.Classes);

            Press(PhysicalKey.Tab);
            Assert.Same(template, window.FocusManager!.GetFocusedElement());
            await Feedback(template, .12, "#155FCF");
            Assert.Equal(Colors.White, Ink(template.Background));
            Assert.Equal(1, Ring(template).Opacity);

            Press(PhysicalKey.Tab);
            var next = colorAvailable ? color : multi;
            Assert.Same(next, window.FocusManager.GetFocusedElement());
            Assert.Equal(colorAvailable, color.IsEnabled);
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.Single(Waves(next));
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.Equal([colorAvailable ? WMWorkspaceMode.ColorGrade : WMWorkspaceMode.MultiFrame], requests);
            await Until(() => Waves(next).Count == 0 && Ring(next).Opacity == 1 && Ring(template).Opacity == 0);

            var position = Center(crop, window);
            window.MouseMove(position);
            await Feedback(crop, .04, "#182131");
            Assert.Equal(Color.Parse("#8CCBD5E1"), Ink(crop.Background));
            window.MouseDown(position, MouseButton.Left);
            Assert.Single(Waves(crop));
            Assert.Single(requests);
            window.MouseUp(position, MouseButton.Left);
            Assert.Equal(2, requests.Count);
            Assert.Equal(WMWorkspaceMode.Crop, requests[^1]);
            await Feedback(crop, .04, "#155FCF");
            await Until(() => Waves(crop).Count == 0 && Ring(crop).Opacity == 1 && Ring(next).Opacity == 0);
            Assert.Equal(Colors.White, Ink(crop.Background));
            Assert.Equal(unchanged, rail.ModeButtons.Values.Select(Geometry));
        }
        finally { window.Close(); }

        void Press(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
        }
        async Task Feedback(Button button, double amount, string foreground)
        {
            var tint = Assert.Single(button.GetVisualDescendants().OfType<Border>(), item => item.Name == "PART_InteractionTint");
            await Until(() => Math.Abs(tint.Opacity - amount) < .001 && Ink(tint.Background) == Color.Parse(foreground));
            Assert.Equal(8, tint.CornerRadius.TopLeft);
            Assert.Equal(button.Bounds.Size, tint.Bounds.Size);
            Assert.Null(button.FocusAdorner);
            Assert.Equal(1, button.Opacity);
        }
        async Task Until(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(4);
            while (!condition() && DateTime.UtcNow < deadline)
            {
                await Task.Delay(15);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            Assert.True(condition(), "Mode button feedback did not settle");
        }
        static Border Ring(Button button) =>
            Assert.Single(Assert.IsType<Grid>(button.Parent).Children.OfType<Border>(), item => item.Name == "ModeSelectionRing");
        static IList Waves(Button button)
        {
            var layers = Assert.Single(button.GetVisualDescendants().OfType<Grid>(), grid => grid.Name == "PART_InteractionLayers");
            return (IList)NativeDesignerTestAccess.Field(layers.Children[1], "waves");
        }
        static Color Ink(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
        static (Rect Button, Rect Icon, Rect Caption) Geometry(Button button) =>
            (button.Bounds, Box(Assert.Single(button.GetVisualDescendants().OfType<PhosphorIcon>()), button),
                Box(Assert.Single(button.GetVisualDescendants().OfType<TextBlock>()), button));
        static Rect Box(Control control, Button relative) => new(control.TranslatePoint(default, relative)!.Value, control.Bounds.Size);
    }

    private static WMWorkspaceMedia[] Media()=>Enumerable.Range(0,4).Select(i=>new WMWorkspaceMedia{Id=new[]{"one","two","three","four"}[i],DisplayName=$"image-{i}.jpg",OriginalReference="never-read.jpg",Artifact=new WMImageArtifact{Id=$"fixture-{i}",FilePath="never-read.jpg"},IsSelected=i%2==0}).ToArray();
    private static Bitmap Pixels(){using var bitmap=new SKBitmap(240,160);bitmap.Erase(SKColors.Coral);using var encoded=bitmap.Encode(SKEncodedImageFormat.Png,100);using var stream=new MemoryStream(encoded.ToArray());return new Bitmap(stream);}
    private static Point Center(Control control,Control root)=>control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),root)!.Value;
    private static string Repository(){for(var dir=new DirectoryInfo(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)if(File.Exists(Path.Combine(dir.FullName,"Watermark.Avalonia.slnx")))return dir.FullName;throw new DirectoryNotFoundException();}
}
