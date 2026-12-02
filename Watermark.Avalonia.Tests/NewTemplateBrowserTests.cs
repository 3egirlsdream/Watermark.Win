using System.Text.Json;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Razor.Workspace;
using Watermark.Shared.Models;
using Xunit;
namespace Watermark.Avalonia.Tests;
public sealed class NewTemplateBrowserTests
{
    [AvaloniaTheory]
    [InlineData("follow-400")][InlineData("fixed-400")][InlineData("fixed-no-primary-400")][InlineData("fixed-portrait-400")][InlineData("picked-follow-400")][InlineData("picked-fixed-400")][InlineData("error-fixed-400")][InlineData("busy-fixed-400")][InlineData("blank-follow-400")]
    [InlineData("touch-follow-390")][InlineData("touch-fixed-390")][InlineData("touch-picked-fixed-390")][InlineData("touch-error-fixed-310")][InlineData("touch-busy-fixed-390")]
    public async Task Form_MatchesOriginalCardFieldsButtonsAndCenteredIcons(string name)
    {
        using var json=JsonDocument.Parse(typeof(NewTemplateBrowserTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.NewTemplateBrowserBaseline.json")!);var sample=json.RootElement.GetProperty("cases").EnumerateArray().Single(c=>c.GetProperty("name").GetString()==name).GetProperty("elements");
        var pending=new TaskCompletionSource<WMLocalTemplateResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<WMLocalTemplateResult> Create(WMNewPosterTemplateOptions options,CancellationToken token){if(name.Contains("busy")){token.Register(()=>pending.TrySetCanceled(token));return pending.Task;}return Task.FromResult(new WMLocalTemplateResult(WMTemplateMarketplaceStatus.Failed,Message:"模板创建失败。"));}
        var form=new NewTemplateForm(Create,new Picker(),name.StartsWith("touch")){Width=int.Parse(name.Split('-')[^1]),Margin=new(24),VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left};
        var window=new Window{Width=1280,Height=1000,Content=new StackPanel{Children={form}}};window.Show();Pump(window);
        try
        {
            var fields=form.GetVisualDescendants().OfType<NativeSelect>().ToArray();fields.Single(c=>AutomationProperties.GetName(c)=="画布策略").SelectedIndex=name.Contains("fixed")?1:0;
            form.GetVisualDescendants().OfType<TextBox>().Single().Text=name.Contains("blank")?"":"测试模板";
            fields.Single(c=>AutomationProperties.GetName(c)=="画布比例").SelectedItem=name.Contains("portrait")?"3:4":"1:1";
            form.GetVisualDescendants().OfType<ToggleSwitch>().Single().IsChecked=!name.Contains("no-primary");
            if(name.Contains("picked"))await form.ChooseAsync();
            if(name.Contains("error"))await form.CreateAsync();else if(name.Contains("busy"))_=form.CreateAsync();Pump(window);
            var measured=new Dictionary<string,object[]>();var failures=new List<string>();
            foreach(var(selector,id)in new[]{(".new-template-dialog","new-template-card"),(".template-dialog-header","new-template-header"),(".template-dialog-header small","new-template-kicker"),(".template-dialog-header h3","new-template-title"),(".dialog-close-button","new-template-close"),(".template-dialog-body","new-template-body"),(".m-text-field","new-template-name"),(".m-text-field fieldset","new-template-name-outline"),(".m-text-field label","new-template-name-label"),(".m-text-field input","new-template-name-input"),(".m-text-field .m-text-field__details","new-template-name-details"),(".wm-select","new-template-select-field"),(".wm-select__label","new-template-select-label"),(".wm-select__trigger","new-template-select"),(".inline-field","new-template-inline"),(".inline-field > span","new-template-primary-label"),(".m-input--switch","new-template-switch"),(".m-input--switch__track","new-template-switch-track"),(".m-input--switch__thumb","new-template-switch-thumb"),(".image-select-card","new-template-photo"),(".image-empty-state","new-template-photo-content"),(".image-empty-icon","new-template-photo-icon-frame"),(".image-empty-icon .wm-icon","new-template-photo-icon"),(".image-empty-state > span:not(.image-empty-icon)","new-template-photo-name"),(".image-empty-state small","new-template-photo-hint"),(".template-message","new-template-error"),(".processing-line","new-template-progress"),(".processing-line .m-progress-circular","new-template-spinner"),(".processing-line > span","new-template-progress-text"),(".template-dialog-actions","new-template-footer"),(".secondary-action","new-template-cancel"),(".primary-action","new-template-create"),(".secondary-action .m-btn__content","new-template-cancel-text"),(".primary-action .m-btn__content","new-template-create-text")})
            {
                var controls=form.GetVisualDescendants().OfType<Control>().Where(c=>c.IsEffectivelyVisible&&AutomationProperties.GetAutomationId(c)==id).ToArray();var actual=controls.Select(c=>new Rect(c.TranslatePoint(default,window)!.Value,c.Bounds.Size)).ToArray();var expected=sample.GetProperty(selector).EnumerateArray().ToArray();measured[selector]=actual.Select(r=>(object)new{r.X,r.Y,r.Width,r.Height}).ToArray();
                if(actual.Length!=expected.Length){failures.Add($"{selector}: count {actual.Length}/{expected.Length}");continue;}
                for(var i=0;i<actual.Length;i++)foreach(var(axis,value)in new[]{("x",actual[i].X),("y",actual[i].Y),("width",actual[i].Width),("height",actual[i].Height)})if(Math.Abs(value-expected[i].GetProperty("rect").GetProperty(axis).GetDouble())>.6)failures.Add($"{selector}[{i}].{axis}: {value:F4}/{expected[i].GetProperty("rect").GetProperty(axis)}");
                for(var i=0;i<controls.Length;i++)
                {
                    if(controls[i]is TextBlock text)
                    {
                        Assert.Equal(selector.EndsWith("small")&&selector.Contains("header")?expected[i].GetProperty("text").GetString()!.ToUpperInvariant():expected[i].GetProperty("text").GetString(),text.Text);
                        Assert.Equal(double.Parse(expected[i].GetProperty("fontSize").GetString()![..^2],CultureInfo.InvariantCulture),text.FontSize);Assert.Equal(expected[i].GetProperty("fontWeight").GetString(),((int)text.FontWeight).ToString());ColorMatches(expected[i].GetProperty("color").GetString()!,((ISolidColorBrush)text.Foreground!).Color);
                    }
                    if(controls[i]is NativeSelect select)Assert.Equal(expected[i].GetProperty("text").GetString(),select.SelectedItem!.ToString());
                    // Masa fills the DOM input through JS; static SSR leaves value empty even
                    // when its label reflects the bound value. Validate the native binding here,
                    // without presenting the SSR input value as a runtime browser baseline.
                    if(controls[i]is TextBox input)Assert.Equal(name.Contains("blank")?"":"测试模板",input.Text);
                    if(controls[i]is Button button&&selector is ".secondary-action"or".primary-action"or".dialog-close-button"){ColorMatches(expected[i].GetProperty("background").GetString()!,((ISolidColorBrush)button.Background!).Color);Assert.Equal(double.Parse(expected[i].GetProperty("opacity").GetString()!,CultureInfo.InvariantCulture),button.Opacity,3);}
                    if(controls[i]is Button primaryButton&&selector==".primary-action")
                    {
                        var actualShadows=primaryButton.GetVisualDescendants().OfType<ContentPresenter>().Single(p=>p.Name=="PART_ContentPresenter").BoxShadow;
                        var expectedShadows=Regex.Matches(expected[i].GetProperty("boxShadow").GetString()!,@"(rgba\([^)]+\)) ([\d.-]+)px ([\d.-]+)px ([\d.-]+)px ([\d.-]+)px");Assert.Equal(expectedShadows.Count,actualShadows.Count);
                        for(var j=0;j<expectedShadows.Count;j++){var groups=expectedShadows[j].Groups;var shadow=actualShadows[j];ColorMatches(groups[1].Value,shadow.Color);Assert.Equal(double.Parse(groups[2].Value,CultureInfo.InvariantCulture),shadow.OffsetX);Assert.Equal(double.Parse(groups[3].Value,CultureInfo.InvariantCulture),shadow.OffsetY);Assert.Equal(double.Parse(groups[4].Value,CultureInfo.InvariantCulture),shadow.Blur);Assert.Equal(double.Parse(groups[5].Value,CultureInfo.InvariantCulture),shadow.Spread);}
                    }
                }
            }
            File.WriteAllText(Path.Combine(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../..")),$"artifacts/test-results/new-template-geometry-{name}.json"),JsonSerializer.Serialize(new{name,measured,failures}));Assert.True(failures.Count==0,string.Join(Environment.NewLine,failures));
        }
        finally{form.Dispose();window.Close();await form.PendingDisposal;}
    }
    private static void Pump(Window w){global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();w.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();w.UpdateLayout();}
    private static void ColorMatches(string css,global::Avalonia.Media.Color actual)
    {
        var values=Regex.Matches(css,@"[\d.]+").Select(m=>double.Parse(m.Value,CultureInfo.InvariantCulture)).ToArray();var alpha=values.Length==4?values[3]:1;
        Assert.InRange(Math.Abs(alpha-actual.A/255d),0,.002);
        if(alpha==0)return; // Transparent black and transparent white have identical rendered pixels.
        Assert.Equal((byte)values[0],actual.R);Assert.Equal((byte)values[1],actual.G);Assert.Equal((byte)values[2],actual.B);
    }
    private sealed class Picker:IWMPhotoPicker
    {public Task<IReadOnlyList<IWMPhotoImportSource>> PickMultipleAsync(CancellationToken token=default,WMPhotoPickerPresentation presentation=WMPhotoPickerPresentation.SystemPhotoPicker)=>Task.FromResult<IReadOnlyList<IWMPhotoImportSource>>([new WMPhotoImportSource("sample-photo.jpg",_=>throw new InvalidOperationException("Geometry must not open a photo."))]);}
}
