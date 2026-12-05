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
            var originalTile = view.GetVisualDescendants().OfType<FastFileList.Tile>().First();
            Assert.Same(pixels, originalTile.Pixels);
            var offset = Math.Min(35, view.Scroller.Extent.Height - view.Scroller.Viewport.Height);
            Assert.True(offset > 0);
            view.Scroller.Offset=new Vector(0,offset);window.UpdateLayout();view.Present(media,"two",_=>pixels);window.UpdateLayout();
            Assert.Same(originalTile, view.GetVisualDescendants().OfType<FastFileList.Tile>().First());
            Assert.Same(pixels, originalTile.Pixels);
            Assert.Equal(offset,view.Scroller.Offset.Y);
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
            var position = check.TranslatePoint(default, window)!.Value;
            Assert.Null(check.FocusAdorner);
            Assert.Equal(new Size(22, 22), check.Bounds.Size);
            Assert.False(HasKeyboardOutline());

            Assert.True(check.Focus(NavigationMethod.Tab));
            window.UpdateLayout();
            Assert.True(HasKeyboardOutline());
            Assert.Equal(position, check.TranslatePoint(default, window));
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
            Assert.True(HasKeyboardOutline());

            var thumbnail = strip.GetVisualDescendants().OfType<Button>().First(button => AutomationProperties.GetAutomationId(button) == "desktop-media-open");
            Assert.True(thumbnail.Focus(NavigationMethod.Tab));
            var center = Center(check, window);
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Assert.False(HasKeyboardOutline());
            Assert.Equal(["two", "two"], toggled);
            Assert.Empty(activated);

            bool HasKeyboardOutline()
            {
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                using var frame = window.CaptureRenderedFrame()!;
                using var stream = new MemoryStream();
                frame.Save(stream);
                using var screenshot = SKBitmap.Decode(stream.ToArray());
                var pixel = screenshot.GetPixel((int)(position.X + 11), (int)(position.Y + 2));
                return pixel == new SKColor(16, 16, 16);
            }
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
        }
        finally{window.Close();}
    }

    private static WMWorkspaceMedia[] Media()=>Enumerable.Range(0,4).Select(i=>new WMWorkspaceMedia{Id=new[]{"one","two","three","four"}[i],DisplayName=$"image-{i}.jpg",OriginalReference="never-read.jpg",Artifact=new WMImageArtifact{Id=$"fixture-{i}",FilePath="never-read.jpg"},IsSelected=i%2==0}).ToArray();
    private static Bitmap Pixels(){using var bitmap=new SKBitmap(240,160);bitmap.Erase(SKColors.Coral);using var encoded=bitmap.Encode(SKEncodedImageFormat.Png,100);using var stream=new MemoryStream(encoded.ToArray());return new Bitmap(stream);}
    private static Point Center(Control control,Control root)=>control.TranslatePoint(new Point(control.Bounds.Width/2,control.Bounds.Height/2),root)!.Value;
}
