using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Watermark.Avalonia.Controls;
using Watermark.Shared.Models;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopTextFieldLibraryTests
{
    [Fact]
    public void OriginalBrowserBaseline_StillUsesUnmodifiedRazorAndHostStyles()
    {
        using var json=Baseline();var root=Repository();
        foreach(var p in json.RootElement.GetProperty("sourceSha256").EnumerateObject())Assert.Equal(p.Value.GetString(),Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root,p.Name)))).ToLowerInvariant());
    }

    [AvaloniaTheory]
    [InlineData("large")][InlineData("medium")][InlineData("short")]
    public async Task FieldLibrary_MatchesActualOriginalBrowserRowsIconsAndStableScrollbarGutter(string name)
    {
        using var json=Baseline();var sample=json.RootElement.GetProperty("cases").EnumerateArray().Single(c=>c.GetProperty("name").GetString()==name);
        var window=new Window{Width=sample.GetProperty("viewport").GetProperty("width").GetDouble(),Height=sample.GetProperty("viewport").GetProperty("height").GetDouble(),UseLayoutRounding=false};
        var background=new Grid();var root=new Grid{Children={background}};window.Content=root;window.Show();
        using var form=new TextContentEditor(new WMText{Exifs=[new(){Prefix="文字参照",SeparatorAfter=" "},new(){Key="Model",Value="CAMERA",SeparatorAfter=""}]},fontNames:[]);
        await using var dialog=new DesktopTextContentDialog(window,background,form);root.Children.Add(dialog);Pump(window);
        try
        {
            RectEqual(form,window,sample.GetProperty("editor").GetProperty("rect"));
            var rows=form.GetVisualDescendants().OfType<Border>().Where(c=>AutomationProperties.GetAutomationId(c)?.StartsWith("text-field-row-")==true).ToArray();Assert.Equal(8,rows.Length);
            var mains=rows.Select(r=>r.GetVisualDescendants().OfType<Button>().First()).ToArray();var adds=rows.Select(r=>r.GetVisualDescendants().OfType<Button>().Last()).ToArray();
            var map=new Dictionary<string,Control[]>{
                [".field-library-header"]=[Id(form,"text-field-library-header")],[".field-search"]=[Id(form,"text-field-search")],
                [".field-search input"]=[Named<TextBox>(form,"搜索照片信息")],
                [".field-categories"]=[Id(form,"text-field-categories")],[".field-categories button"]=new[]{"常用","相机与镜头","曝光","日期","位置","全部"}.Select(n=>Named<Button>(form,n)).Cast<Control>().ToArray(),
                [".field-list"]=[form.GetVisualDescendants().OfType<ScrollViewer>().Single(s=>AutomationProperties.GetName(s)=="照片信息字段")],
                [".field-row"]=rows,[".field-main"]=mains,[".field-main strong"]=mains.Select(b=>b.GetVisualDescendants().OfType<TextBlock>().First()).Cast<Control>().ToArray(),
                [".field-main small"]=mains.Select(b=>b.GetVisualDescendants().OfType<TextBlock>().Last()).Cast<Control>().ToArray(),
                [".field-add"]=adds,[".field-add .wm-icon"]=adds.Select(b=>b.GetVisualDescendants().OfType<PhosphorIcon>().Single()).Cast<Control>().ToArray()};
            var failures=new List<string>();
            foreach(var(selector,controls)in map)
            {
                var expected=sample.GetProperty("fields").GetProperty(selector).EnumerateArray().ToArray();Assert.Equal(expected.Length,controls.Length);
                for(var i=0;i<controls.Length;i++)
                {
                    var rect=new Rect(controls[i].TranslatePoint(default,window)!.Value,controls[i].Bounds.Size);var e=expected[i].GetProperty("rect");
                    foreach(var(axis,value)in new[]{("x",rect.X),("y",rect.Y),("width",rect.Width),("height",rect.Height)})if(Math.Abs(value-e.GetProperty(axis).GetDouble())>.6)failures.Add($"{selector}[{i}].{axis} {value:F4} / {e.GetProperty(axis)}");
                    if(controls[i]is TextBlock text){Assert.Equal(expected[i].GetProperty("text").GetString(),text.Text);Assert.Equal(double.Parse(expected[i].GetProperty("fontSize").GetString()![..^2]),text.FontSize);Assert.Equal(int.Parse(expected[i].GetProperty("fontWeight").GetString()!),(int)text.FontWeight);}
                }
            }
            Assert.True(failures.Count==0,string.Join(Environment.NewLine,failures));
            var searchFrame = Id(form, "text-field-search");
            var searchIcon = searchFrame.GetVisualDescendants().OfType<PhosphorIcon>().Single(icon => icon.IsEffectivelyVisible);
            Assert.Equal(new Size(16, 16), searchIcon.Bounds.Size);
            Assert.Equal(searchFrame.Bounds.Height / 2, searchIcon.TranslatePoint(new Point(8, 8), searchFrame)!.Value.Y, 3);
            Assert.Equal(global::Avalonia.Media.Color.Parse("#8995A5"), Assert.IsAssignableFrom<ISolidColorBrush>(TextElement.GetForeground(searchIcon)).Color);
        }
        finally{await dialog.DisposeAsync();window.Close();}
    }

    [AvaloniaFact]
    public void SearchClearInsertAndRetiredRows_KeepTheDraftDetachedAndUsedCountsCurrent()
    {
        var source=new WMText{Exifs=[new(){Prefix="BEFORE",SeparatorAfter=""}]};using var form=new TextContentEditor(source,fontNames:[]);var window=new Window{Width=980,Height=760,Content=form};window.Show();Pump(window);
        try
        {
            var old=form.GetVisualDescendants().OfType<Button>().First(b=>AutomationProperties.GetName(b)=="插入 "+WMTextContentFields.Name("Model"));
            var search=Named<TextBox>(form,"搜索照片信息");search.Text="unmatched-reference-field";Pump(window);Assert.True(Named<Button>(form,"清除搜索").IsVisible);Assert.Empty(FieldRows(form));
            var clear=Named<Button>(form,"清除搜索");var inputRect=new Rect(search.TranslatePoint(default,form)!.Value,search.Bounds.Size);var clearRect=new Rect(clear.TranslatePoint(default,form)!.Value,clear.Bounds.Size);Assert.True(clearRect.Left>=inputRect.Right+6.9,$"clear {clearRect} overlaps input {inputRect}");
            Click(old);Assert.Single(form.Entries);Click(Named<Button>(form,"清除搜索"));Pump(window);Assert.Equal(8,FieldRows(form).Length);
            Click(Named<Button>(form,"全部"));search.Text="LensModel";Pump(window);var row=Assert.Single(FieldRows(form));
            Assert.DoesNotContain(row.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text=="LensModel");
            Click(row.GetVisualDescendants().OfType<Button>().Last());Pump(window);Assert.Equal("LensModel",form.Entries[1].Key);Assert.Equal("BEFORE",source.Exifs[0].Prefix);Assert.Single(source.Exifs);
            Assert.Contains(form.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text=="已使用 1 次");var retired=FieldRows(form).Single().GetVisualDescendants().OfType<Button>().Last();form.Dispose();Click(retired);Assert.Equal(2,form.Entries.Count);
        }
        finally{window.Close();}
    }

    private static Border[] FieldRows(Control form)=>form.GetVisualDescendants().OfType<Border>().Where(c=>AutomationProperties.GetAutomationId(c)?.StartsWith("text-field-row-")==true).ToArray();
    private static Control Id(Control view,string id)=>view.GetVisualDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)==id);
    private static T Named<T>(Control view,string name)where T:Control=>view.GetVisualDescendants().OfType<T>().Single(c=>AutomationProperties.GetName(c)==name);
    private static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Pump(Window w){Dispatcher.UIThread.RunJobs();w.UpdateLayout();AvaloniaHeadlessPlatform.ForceRenderTimerTick();Dispatcher.UIThread.RunJobs();w.UpdateLayout();}
    private static JsonDocument Baseline()=>JsonDocument.Parse(typeof(DesktopTextFieldLibraryTests).Assembly.GetManifestResourceStream("Watermark.Avalonia.Tests.Fixtures.DesktopTextContentBrowserBaseline.json")!);
    private static string Repository(){for(var d=new DirectoryInfo(AppContext.BaseDirectory);d is not null;d=d.Parent)if(File.Exists(Path.Combine(d.FullName,"Watermark.sln")))return d.FullName;throw new DirectoryNotFoundException();}
    private static void RectEqual(Control control,Window window,JsonElement e){var r=new Rect(control.TranslatePoint(default,window)!.Value,control.Bounds.Size);foreach(var(axis,value)in new[]{("x",r.X),("y",r.Y),("width",r.Width),("height",r.Height)})Assert.InRange(Math.Abs(value-e.GetProperty(axis).GetDouble()),0,.03);}
}
