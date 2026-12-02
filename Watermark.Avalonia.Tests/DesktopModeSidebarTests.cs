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
}
