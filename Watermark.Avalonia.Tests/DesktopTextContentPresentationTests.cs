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

    [AvaloniaTheory]
    [InlineData(false)][InlineData(true)]
    public void HeaderCommandsAndTitle_FollowOriginalCssSizesAndStayCentered(bool empty)
    {
        using var view=Editor(empty);var window=Show(view);
        try
        {
            var header=Id(view,"text-content-header");Assert.Equal(56,header.Bounds.Height);
            foreach(var name in new[]{"取消","完成"})
            {
                var button=Named<Button>(view,name);var text=Assert.Single(button.GetVisualDescendants().OfType<TextBlock>());
                Assert.Equal(34,button.Bounds.Height);Assert.Equal(12,text.FontSize);Assert.Equal(18,text.LineHeight);Assert.Equal(name=="完成"?780:680,(int)text.FontWeight);
                var p=text.TranslatePoint(default,button)!.Value;Assert.InRange(Math.Abs(p.Y+text.Bounds.Height/2-button.Bounds.Height/2),0,.01);Assert.InRange(Math.Abs(p.X+text.Bounds.Width/2-button.Bounds.Width/2),0,.01);
                window.MouseMove(button.TranslatePoint(new Point(button.Bounds.Width/2,button.Bounds.Height/2),window)!.Value);Pump(window);
                Assert.Equal(Color.Parse("#F0F3F6"),Assert.IsAssignableFrom<ISolidColorBrush>(button.Background).Color);
                Assert.Equal(Color.Parse(name=="完成"?"#176FD1":"#344256"),Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground).Color);
                window.MouseMove(new Point(5,100));Pump(window);
                Assert.Equal(Color.Parse(name=="完成"?"#176FD1":"#627085"),Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground).Color);
            }
            var title=view.GetVisualDescendants().OfType<TextBlock>().Single(t=>t.Text=="编辑文字内容");var position=title.TranslatePoint(default,view)!.Value;
            Assert.Equal(14,title.FontSize);Assert.Equal(21,title.LineHeight);Assert.Equal(780,(int)title.FontWeight);Assert.InRange(Math.Abs(position.X+title.Bounds.Width/2-view.Bounds.Width/2),0,.01);
            var preview=Assert.IsAssignableFrom<TextBlock>(Id(view,"text-content-preview-copy"));Assert.Equal(empty?"尚未添加文字":"BEFORE",preview.Text);
            Assert.Equal(empty?13:19,preview.FontSize);Assert.Equal(empty?560:740,(int)preview.FontWeight);
        }
        finally{window.Close();}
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

    [AvaloniaTheory]
    [InlineData("single-final")]
    [InlineData("double-final")]
    [InlineData("triple-final")]
    [InlineData("leading")]
    [InlineData("interior")]
    [InlineData("crlf")]
    [InlineData("cr")]
    [InlineData("space-after-break")]
    [InlineData("break-only")]
    [InlineData("word-wrap")]
    [InlineData("long-token")]
    [InlineData("combined-narrow")]
    public async Task PreviewWrapping_MatchesOriginalLineBoxesWithoutChangingDraft(string name)
    {
        using var stream = typeof(DesktopTextContentPresentationTests).Assembly
            .GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopTextPreviewWrapBrowserBaseline.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var original = fixture.RootElement.GetProperty("cases").EnumerateArray()
            .Single(item => item.GetProperty("name").GetString() == "preview-" + name);
        var viewport = original.GetProperty("viewport");
        var source = original.GetProperty("sourceText").GetString()!;
        using var form = new TextContentEditor(new WMText { Exifs = [new() { Prefix = source, SeparatorAfter = "" }] }, fontNames: []);
        var background = new Grid();
        var root = new Grid { Children = { background } };
        var window = new Window { Width = viewport.GetProperty("width").GetDouble(), Height = viewport.GetProperty("height").GetDouble(), Content = root, UseLayoutRounding = false };
        window.Show();
        await using var dialog = new DesktopTextContentDialog(window, background, form);
        root.Children.Add(dialog);
        Pump(window);
        try
        {
            var card = Id(form, "text-content-preview");
            var copy = Assert.IsAssignableFrom<TextBlock>(Id(form, "text-content-preview-copy"));
            var cardRect = original.GetProperty("preview");
            var copySpec = original.GetProperty("copy");
            var copyRect = copySpec.GetProperty("rect");
            var position = copy.TranslatePoint(default, card)!.Value;
            var lines = copy.TextLayout.TextLines.Count;
            Assert.Equal(source, form.PreviewText);
            Assert.Equal(source, Assert.Single(form.CopyEntries()).Prefix);
            Assert.Equal(Pixels(copySpec.GetProperty("fontSize").GetString()!), copy.FontSize, 3);
            Assert.Equal(Pixels(copySpec.GetProperty("lineHeight").GetString()!), copy.LineHeight, 3);
            Assert.True(original.GetProperty("lines").GetInt32() == lines,
                $"{name}: {lines} native lines / {original.GetProperty("lines")} original lines. Card height {card.Bounds.Height:F3} / {cardRect.GetProperty("height")}.");
            Assert.InRange(Math.Abs(copy.Bounds.Height - copyRect.GetProperty("height").GetDouble()), 0, .12);
            Assert.InRange(Math.Abs(card.Bounds.Height - cardRect.GetProperty("height").GetDouble()), 0, .12);
            Assert.InRange(Math.Abs(card.Bounds.Width - cardRect.GetProperty("width").GetDouble()), 0, .5);
            Assert.Equal(copyRect.GetProperty("x").GetDouble() - cardRect.GetProperty("x").GetDouble(), position.X, 2);
            Assert.InRange(Math.Abs(position.Y - (copyRect.GetProperty("y").GetDouble() - cardRect.GetProperty("y").GetDouble())), 0, .12);
        }
        finally { await dialog.DisposeAsync(); window.Close(); }

        static double Pixels(string value) => double.Parse(value[..^2], CultureInfo.InvariantCulture);
    }

    private static TextContentEditor Editor(bool empty=false)=>new(new WMText{Exifs=empty?[]:[new(){Prefix="BEFORE",SeparatorAfter=""}]},fontNames:[]);
    private static Window Show(Control content){var window=new Window{Width=1100,Height=850,Content=content,UseLayoutRounding=false};window.Show();Pump(window);return window;}
    private static void Pump(Window window){Dispatcher.UIThread.RunJobs();window.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
    private static Control Id(Control view,string id)=>view.GetVisualDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)==id);
    private static T Named<T>(Control view,string name)where T:Control=>view.GetVisualDescendants().OfType<T>().Single(c=>AutomationProperties.GetName(c)==name);
}
