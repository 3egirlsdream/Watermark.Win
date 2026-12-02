using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;
using Color = Avalonia.Media.Color;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTextContentPresentationTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void DoneButton_UsesPrimaryThemeColorsInPointerStates(bool dark)
    {
        using var view = Editor();
        var window = Show(view);
        try
        {
            var button = Named<Button>(view, "完成");
            button.Transitions = null;
            var theme = dark ? ThemeVariant.Dark : ThemeVariant.Light;
            window.RequestedThemeVariant = theme;
            Pump(window);
            var presenter = Assert.Single(button.GetVisualDescendants().OfType<ContentPresenter>());
            var center = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;

            AssertColors("AccentBrush");
            window.MouseMove(center);
            Pump(window);
            Assert.True(button.IsPointerOver);
            AssertColors("AccentHoverBrush");
            window.MouseDown(center, MouseButton.Left);
            Pump(window);
            Assert.True(button.IsPressed);
            AssertColors("AccentHoverBrush");

            void AssertColors(string backgroundResource)
            {
                Assert.True(button.TryFindResource(backgroundResource, theme, out var background));
                Assert.True(button.TryFindResource("ButtonPrimaryForegroundBrush", theme, out var foreground));
                Assert.Equal(BrushColor(background), BrushColor(presenter.Background));
                Assert.Equal(BrushColor(foreground), BrushColor(presenter.Foreground));
            }
        }
        finally { window.Close(); }

        static Color BrushColor(object? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
    }

    [AvaloniaFact]
    public void PreviewRaster_ContainsOriginalDarkGradientAndCornerTagWithoutImageRendering()
    {
        using var view=Editor();var window=Show(view);
        try
        {
            var preview=Id(view,"text-content-preview");Assert.Equal(112,preview.Bounds.Height);var tag=Id(view,"text-content-preview-tag");var tagRect=new Rect(tag.TranslatePoint(default,preview)!.Value,tag.Bounds.Size);
            Assert.Equal(11,tagRect.Y,4);Assert.Equal(11,preview.Bounds.Width-tagRect.Right,4);
            using var capture=window.CaptureRenderedFrame()!;using var bytes=new MemoryStream();capture.Save(bytes);using var bitmap=SKBitmap.Decode(bytes.ToArray());
            var origin=preview.TranslatePoint(default,window)!.Value;var w=preview.Bounds.Width;var h=preview.Bounds.Height;
            foreach(var point in new[]{new Point(12,35),new Point(w/2,h-8),new Point(w-15,h-8)})
            {
                var actual=bitmap.GetPixel((int)Math.Floor(origin.X+point.X),(int)Math.Floor(origin.Y+point.Y));
                // Independent CSS 138deg projection, sampled outside the radial highlight and copy.
                var x=Math.Floor(origin.X+point.X)+.5-origin.X;var y=Math.Floor(origin.Y+point.Y)+.5-origin.Y;
                var dx=Math.Sin(138*Math.PI/180);var dy=-Math.Cos(138*Math.PI/180);
                var t=Math.Clamp(.5+((x-w/2)*dx+(y-h/2)*dy)/(Math.Abs(w*dx)+Math.Abs(h*dy)),0,1);
                var expected=new[]{59+(26-59)*t,77+(38-77)*t,97+(51-97)*t};
                var channels=new[]{actual.Red,actual.Green,actual.Blue};for(var i=0;i<3;i++)Assert.InRange(Math.Abs(channels[i]-expected[i]),0,2);
            }
            Assert.Equal("BEFORE",view.PreviewText);Assert.Equal("BEFORE",view.CopyEntries()[0].Prefix);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public void DesktopViewportAndLongDraft_KeepWrappingAndUpdatePreviewWithoutMutatingSource()
    {
        var source=new WMText{Exifs=[new(){Prefix="BEFORE",SeparatorAfter=""}]};using var view=new TextContentEditor(source,fontNames:[]);var window=Show(view);
        try
        {
            var input=Named<TextBox>(view,"自定义文字");var copy=Assert.IsAssignableFrom<TextBlock>(Id(view,"text-content-preview-copy"));
            input.Text=string.Join(' ',Enumerable.Repeat("AFTER",40));Pump(window);
            Assert.Equal(input.Text,copy.Text);Assert.True(Id(view,"text-content-preview").Bounds.Height>112);Assert.Equal("BEFORE",source.Exifs[0].Prefix);
            window.Width=900;Pump(window);Assert.Equal(18.9,copy.FontSize,4);Assert.Equal(copy.FontSize*1.45,copy.LineHeight,4);
        }
        finally{window.Close();}
    }

    private static TextContentEditor Editor(bool empty=false)=>new(new WMText{Exifs=empty?[]:[new(){Prefix="BEFORE",SeparatorAfter=""}]},fontNames:[]);
    private static Window Show(Control content){var window=new Window{Width=1100,Height=850,Content=content,UseLayoutRounding=false};window.Show();Pump(window);return window;}
    private static void Pump(Window window){Dispatcher.UIThread.RunJobs();window.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
    private static Control Id(Control view,string id)=>view.GetVisualDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)==id);
    private static T Named<T>(Control view,string name)where T:Control=>view.GetVisualDescendants().OfType<T>().Single(c=>AutomationProperties.GetName(c)==name);
}
