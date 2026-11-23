using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Xunit;
namespace Watermark.Avalonia.Tests;
public sealed class NewTemplateLiveFieldTests
{
    [AvaloniaTheory]
    [InlineData(false)][InlineData(true)]
    public async Task OriginalLiveFocusAndValidationSequence_MatchesNativeGeometryColorsStrokeAndLegend(bool blank)
    {
        using var baseline=JsonDocument.Parse(typeof(NewTemplateLiveFieldTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.NewTemplateLiveFieldBaseline.json")!);
        var picker=new Picker();using var form=new NewTemplateForm((_,_)=>throw new InvalidOperationException("Field interaction must not create templates."),picker){Width=400,Margin=new(24),VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left};
        var window=new Window{Width=1280,Height=1000,Content=new StackPanel{Children={form}}};window.Show();Pump(window);var input=form.GetVisualDescendants().OfType<TextBox>().Single();input.Text=blank?"":"测试模板";Pump(window);
        var close=form.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="关闭新建模板");
        try
        {
            Check("initial");input.Focus();Pump(window);Check("filled-focus");input.Text="";Pump(window);Check("empty-focus");close.Focus();Pump(window);Check("empty-blur");input.Focus();input.Text="   ";Pump(window);Check("space-focus");close.Focus();Pump(window);Check("space-blur");input.Focus();input.Text="测试模板";Pump(window);Check("refilled-focus");close.Focus();Pump(window);Check("refilled-blur");
            Assert.Equal(0,picker.Calls);form.Dispose();await form.PendingDisposal;
        }
        finally{form.Dispose();window.Close();await form.PendingDisposal;}
        void Check(string suffix)
        {
            var sample=baseline.RootElement.GetProperty("cases").EnumerateArray().Single(c=>c.GetProperty("name").GetString()==(blank?"blank-":"")+suffix).GetProperty("elements");
            foreach(var(selector,id)in new[]{(".m-text-field","new-template-name"),(".m-text-field input","new-template-name-input"),(".m-text-field label","new-template-name-label"),(".m-text-field fieldset","new-template-name-outline"),(".m-text-field .m-text-field__details","new-template-name-details"),(".m-text-field .m-messages__message","new-template-name-error")})
            {
                var expected=sample.GetProperty(selector).EnumerateArray().ToArray();var actual=form.GetVisualDescendants().OfType<Control>().Where(c=>c.IsEffectivelyVisible&&AutomationProperties.GetAutomationId(c)==id).ToArray();Assert.Equal(expected.Length,actual.Length);
                for(var i=0;i<actual.Length;i++)
                {
                    var rect=new Rect(actual[i].TranslatePoint(default,window)!.Value,actual[i].Bounds.Size);foreach(var(axis,value)in new[]{("x",rect.X),("y",rect.Y),("width",rect.Width),("height",rect.Height)})Assert.InRange(Math.Abs(value-expected[i].GetProperty("rect").GetProperty(axis).GetDouble()),0,.02);
                    if(actual[i]is TextBlock text){Assert.Equal(expected[i].GetProperty("text").GetString(),text.Text);Assert.Equal(ParseColor(expected[i].GetProperty("color").GetString()!),((ISolidColorBrush)text.Foreground!).Color);}
                }
            }
            var sourceInput=sample.GetProperty(".m-text-field input")[0];Assert.Equal(sourceInput.GetProperty("value").GetString(),input.Text);Assert.Equal(sourceInput.GetProperty("focused").GetBoolean(),input.IsFocused);
            var error=sample.GetProperty(".m-text-field .m-messages__message");Assert.Equal(error.GetArrayLength()>0?error[0].GetProperty("text").GetString():null,AutomationProperties.GetHelpText(input));
            var outline=sample.GetProperty(".m-text-field fieldset")[0];var color=ParseColor(outline.GetProperty("borderColor").GetString()!);var thickness=double.Parse(outline.GetProperty("borderWidth").GetString()![..^2],CultureInfo.InvariantCulture);var expectedColor=OnWhite(color);
            var field=form.GetVisualDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)=="new-template-name");var point=default(Point);var nativeOutline=form.GetVisualDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)=="new-template-name-outline");
            using var target=new RenderTargetBitmap(new PixelSize(728,132),new Vector(192,192));target.Render(field);using var buffer=new MemoryStream();target.Save(buffer);using var pixels=SKBitmap.Decode(buffer.ToArray());File.WriteAllBytes(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../artifacts/test-results/live-field-"+(blank?"blank-":"")+suffix+".png")),buffer.ToArray());
            AssertPixel(point.X+200,point.Y+.5,expectedColor);AssertPixel(point.X+200,point.Y+1.5,thickness==2?expectedColor:SKColors.White);
            var legend=sample.GetProperty(".m-text-field legend")[0].GetProperty("rect");var fieldX=sample.GetProperty(".m-text-field")[0].GetProperty("rect").GetProperty("x").GetDouble();var gap=legend.GetProperty("width").GetDouble();
            if(gap>0){var left=legend.GetProperty("x").GetDouble()-fieldX;AssertPixel(point.X+left-.5,point.Y+.5,expectedColor);AssertPixel(point.X+left+.5,point.Y+.5,SKColors.White);AssertPixel(point.X+left+gap-.5,point.Y+.5,SKColors.White);AssertPixel(point.X+left+gap+.5,point.Y+.5,expectedColor);}
            void AssertPixel(double x,double y,SKColor expected){var raw=pixels.GetPixel((int)(x*2),(int)(y*2));var pixel=OnWhite(Color.FromArgb(raw.Alpha,raw.Red,raw.Green,raw.Blue));Assert.True(Math.Abs(pixel.Red-expected.Red)<=1&&Math.Abs(pixel.Green-expected.Green)<=1&&Math.Abs(pixel.Blue-expected.Blue)<=1,$"{blank}/{suffix} at {x},{y}: {pixel} expected {expected}; field {field.Bounds}, outline {nativeOutline.Bounds}, relative {nativeOutline.TranslatePoint(default,field)}");}
        }
    }
    [AvaloniaFact]
    public async Task ErrorShake_StopsOnRefillDetachAndDisposeAndRejectsOldFrames()
    {
        var picker=new Picker();using var form=new NewTemplateForm((_,_)=>throw new InvalidOperationException("No creation expected"),picker);var window=new Window{Width=400,Height=650,Content=form};window.Show();Pump(window);
        var input=form.GetVisualDescendants().OfType<TextBox>().Single();var label=(TextBlock)((Border)form.GetVisualDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)=="new-template-name-label")).Child!;
        try
        {
            input.Focus();input.Text="";Pump(window);await SawMovement();input.Text="恢复名称";Pump(window);Assert.Equal(default,label.Margin);Assert.Null(AutomationProperties.GetHelpText(input));await Tick(150);Assert.Equal(default,label.Margin);
            input.Text="";Pump(window);await SawMovement();window.Content=null;Assert.Equal(default,label.Margin);await Tick(150);Assert.Equal(default,label.Margin);window.Content=form;Pump(window);
            input.Text="恢复名称";Pump(window);input.Focus();input.Text="";Pump(window);await SawMovement();form.Dispose();Assert.Equal(default,label.Margin);await Tick(150);Assert.Equal(default,label.Margin);Assert.Equal(0,picker.Calls);
        }
        finally{form.Dispose();window.Close();await form.PendingDisposal;}
        async Task SawMovement(){var end=DateTime.UtcNow.AddSeconds(2);while(label.Margin==default&&DateTime.UtcNow<end)await Tick(20);Assert.NotEqual(default,label.Margin);}
        async Task Tick(int milliseconds){await Task.Delay(milliseconds);Pump(window);}
    }
    [AvaloniaFact]
    public async Task DesktopEscape_ClosesThePopupFirstThenCancelsTheOriginalNonPersistentDialog()
    {
        var root=Path.Combine(Path.GetTempPath(),"wm-new-escape-"+Guid.NewGuid().ToString("N"));await using var library=new WMNativeTemplateLibraryHost(root);await using var window=new NewTemplateWindow(library,new Picker());window.Show();Pump(window);
        try
        {
            var mode=window.Form.GetVisualDescendants().OfType<NativeSelect>().Single(c=>AutomationProperties.GetName(c)=="画布策略");mode.IsDropDownOpen=true;Pump(window);Escape();Assert.True(window.IsVisible);Assert.False(mode.IsDropDownOpen);Escape();Assert.False(window.IsVisible);await window.Form.PendingDisposal;Assert.Empty(Directory.Exists(library.TemplatesRoot)?Directory.EnumerateFiles(library.TemplatesRoot,"config.json",SearchOption.AllDirectories):[]);
        }
        finally{window.Close();await window.DisposeAsync();if(Directory.Exists(root))Directory.Delete(root,true);}
        void Escape(){window.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});Pump(window);}
    }
    private static Color ParseColor(string css){var values=Regex.Matches(css,@"[\d.]+").Select(m=>double.Parse(m.Value,CultureInfo.InvariantCulture)).ToArray();return Color.FromArgb(values.Length==4?(byte)Math.Round(values[3]*255):byte.MaxValue,(byte)values[0],(byte)values[1],(byte)values[2]);}
    private static SKColor OnWhite(Color color){byte Blend(byte c)=>(byte)Math.Round(c*color.A/255d+255-color.A);return new(Blend(color.R),Blend(color.G),Blend(color.B));}
    private static void Pump(Window window){Dispatcher.UIThread.RunJobs();window.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
    private sealed class Picker:IWMPhotoPicker{public int Calls;public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker){Calls++;throw new InvalidOperationException("Field interaction must not open the picker.");}}
}
